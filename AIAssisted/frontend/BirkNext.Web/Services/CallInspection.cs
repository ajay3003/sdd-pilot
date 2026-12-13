using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Web.Services;

/// <summary>
/// Plain-language presentation of a captured call for the Endpoint Discovery call inspector: what the status means, headers grouped by
/// purpose, timing phases, per-endpoint statistics, field-by-field comparison of two calls, and downloads (HAR, cURL, bodies).
/// Facts only; verdicts belong to API Quality Review → Seen in real use.
/// </summary>
public static class CallInspection
{
    // ── GraphQL query layout ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 2026-12-07 (user: Endpoint Discovery noise — the captured query was one endless line): indents a GraphQL document by its braces,
    /// one selection per line. Arguments, strings and variables stay as written; a query that is already laid out is left alone.
    /// </summary>
    public static string PrettyGraphQl(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Count(c => c == '\n') >= 3) return query;
        var lines = new List<string>();
        var line = new StringBuilder();
        var depth = 0; var paren = 0;
        void Flush() { var t = line.ToString().Trim(); if (t.Length > 0) lines.Add(new string(' ', depth * 2) + t); line.Clear(); }
        for (var i = 0; i < query.Length; i++)
        {
            var ch = query[i];
            if (ch == '"')
            {   // a string literal is copied unchanged, escapes included
                var start = i++;
                while (i < query.Length && query[i] != '"') { if (query[i] == '\\') i++; i++; }
                line.Append(query, start, Math.Min(i, query.Length - 1) - start + 1);
                continue;
            }
            if (paren > 0 || ch is '(' or ')')
            {
                if (ch == '(') paren++; else if (ch == ')') paren--;
                if (char.IsWhiteSpace(ch)) { if (line.Length > 0 && line[^1] is not (' ' or '(')) line.Append(' '); }
                else if (ch == ',') line.Append(", ");
                else { if (line.Length > 1 && line[^1] == ' ' && line[^2] == ' ') line.Length--; line.Append(ch); }
                continue;
            }
            switch (ch)
            {
                case '{': line.Append(line.Length > 0 && line[^1] != ' ' ? " {" : "{"); Flush(); depth++; break;
                case '}': Flush(); depth = Math.Max(0, depth - 1); line.Append('}'); Flush(); break;
                case ',': case '\r': case '\n': case '\t': case ' ':
                    if (depth == 0) { if (line.Length > 0 && line[^1] != ' ') line.Append(' '); break; }
                    // inside a selection set: a new field starts a new line, unless the next token belongs to this one («a: b», «@include», «on Type»)
                    var k = i; while (k + 1 < query.Length && (char.IsWhiteSpace(query[k + 1]) || query[k + 1] == ',')) k++;
                    var next = k + 1 < query.Length ? query[k + 1] : '\0';
                    var last = line.Length > 0 ? line[^1] : '\0';
                    i = k;
                    if (next is '{' or '}' or '(' or '\0') break;
                    if (next is ':' or '@' || last is ':' || line.ToString().TrimEnd() is "..." or "... on" || line.ToString().EndsWith(" on", StringComparison.Ordinal)
                        || (next == 'o' && query.AsSpan(k + 1).StartsWith("on ") && line.ToString().TrimEnd() == "..."))
                    { line.Append(' '); break; }
                    Flush(); break;
                default: line.Append(ch); break;
            }
        }
        Flush();
        return string.Join('\n', lines).Replace(" :", ":", StringComparison.Ordinal);
    }

    // ── status ────────────────────────────────────────────────────────────────────────────────────────────────

    public enum Tone { Good, Info, Warn, Bad, Neutral }

    public static Tone StatusTone(int status) => status switch
    {
        >= 200 and < 300 => Tone.Good,
        >= 300 and < 400 => Tone.Info,
        401 or 403 => Tone.Warn,
        >= 400 and < 500 => Tone.Warn,
        >= 500 => Tone.Bad,
        _ => Tone.Neutral,
    };

    /// <summary>2026-12-13 (status honesty): the tone of a whole answer — the HTTP status, lowered when a 2xx GraphQL answer carries errors
    /// (Warn) or no data (Neutral), so a green «200 OK» never sits above «N errors» or «No data returned».</summary>
    public static Tone ResponseTone(ObservedCall c)
    {
        var tone = StatusTone(c.StatusCode);
        if (tone != Tone.Good || c.GraphQl is not { } g) return tone;
        return g.ErrorCount > 0 ? Tone.Warn : !g.HasData ? Tone.Neutral : Tone.Good;
    }

    /// <summary>The GraphQL result tag: «N errors» (red), «No errors» green only when data came back; with no data it is neutral.</summary>
    public static (string Text, BirkNext.Ui.UiColor Color) GraphQlTag(ObservedGraphQlResult g) =>
        g.ErrorCount > 0 ? ($"{g.ErrorCount} error{(g.ErrorCount == 1 ? "" : "s")}", BirkNext.Ui.UiColor.Danger)
        : g.HasData ? ("No errors", BirkNext.Ui.UiColor.Success)
        : ("No errors · no data", BirkNext.Ui.UiColor.Neutral);

    /// <summary>2026-12-07 («OK OK: …»): the meaning without its own label when that label is the server's reason phrase already shown beside it.</summary>
    public static string StatusMeaning(int status, string? reason)
    {
        var meaning = StatusMeaning(status);
        var colon = meaning.IndexOf(": ", StringComparison.Ordinal);
        return colon > 0 && !string.IsNullOrWhiteSpace(reason) && string.Equals(meaning[..colon], reason.Trim(), StringComparison.OrdinalIgnoreCase)
            ? char.ToUpperInvariant(meaning[colon + 2]) + meaning[(colon + 3)..] : meaning;
    }

    public static string StatusMeaning(int status) => status switch
    {
        200 => "OK: the server answered with what was asked for.",
        201 => "Created: something new was saved.",
        202 => "Accepted: the server will finish the work later.",
        204 => "No content: done, nothing to send back.",
        301 or 308 => "Moved permanently: the address has changed.",
        302 or 303 or 307 => "Redirect: the browser was sent somewhere else.",
        304 => "Not modified: the browser reused its cached copy.",
        400 => "Bad request: the server did not accept what was sent.",
        401 => "Not signed in: the server wants a valid sign-in.",
        403 => "Forbidden: signed in, but not allowed to do this (or stopped by a firewall).",
        404 => "Not found: nothing at this address.",
        405 => "Method not allowed at this address.",
        409 => "Conflict: the data changed in the meantime.",
        413 => "Too large: the request was bigger than the server accepts.",
        415 => "Unsupported format.",
        422 => "Validation failed: the server understood but rejected the data.",
        429 => "Too many requests: the server is rate limiting.",
        500 => "Server error: something broke on the server.",
        502 => "Bad gateway: something in front of the API got no valid answer from it.",
        503 => "Unavailable: the service is down or overloaded.",
        504 => "Gateway timeout: the API did not answer in time.",
        >= 200 and < 300 => "Success.",
        >= 300 and < 400 => "Redirect.",
        >= 400 and < 500 => "The request was refused.",
        >= 500 => "The server failed.",
        _ => "No answer was recorded.",
    };

    public static string Summary(ObservedCall c)
    {
        var what = c.GraphQlOperationType != GraphQlOperationType.None
            ? $"GraphQL {c.GraphQlOperationType.ToString().ToLowerInvariant()} {c.GraphQlOperationName ?? "(unnamed)"}"
            : $"{c.Method} {c.Path}";
        var items = c.ResponseShape?.LargestArrayCount is > 0 and var n ? $" with a list of {n} item{(n == 1 ? "" : "s")}" : "";
        var size = Bytes(c.Sizes.ResponseBodyDecodedBytes ?? c.Sizes.ResponseBodyWireBytes);
        var gql = c.GraphQl is { ErrorCount: > 0 } g ? $", but with {g.ErrorCount} GraphQL error{(g.ErrorCount == 1 ? "" : "s")}" : "";
        var who = c.AnsweredBy is { } a ? $" {a.Summary} ({a.Who})." : "";
        return $"{what} answered {c.StatusCode} {c.ReasonPhrase} in {Ms(c.Timing.TotalMs)}{items} ({size}){gql}.{who}";
    }

    // ── headers grouped by purpose ───────────────────────────────────────────────────────────────────────────

    public sealed record HeaderGroup(string Key, string Title, string Help, List<ObservedField> Headers);

    private static readonly (string Key, string Title, string Help, Func<string, bool> Match)[] Groups =
    [
        ("auth", "Sign-in & identity", "Who is calling. Credentials are always masked.",
            n => n is "authorization" or "proxy-authorization" or "x-api-key" or "ocp-apim-subscription-key" or "www-authenticate" || n.Contains("token") || n.Contains("auth")),
        ("cookies", "Cookies", "Cookie names and attributes. Values are never shown.", n => n is "cookie" or "set-cookie"),
        ("content", "Content", "What the body is and how it is packed.",
            n => n.StartsWith("content-") || n is "accept" or "accept-encoding" or "accept-language" or "transfer-encoding"),
        ("caching", "Caching", "Whether browsers and proxies may keep a copy. Personal data should not be cached.",
            n => n is "cache-control" or "pragma" or "expires" or "etag" or "last-modified" or "age" or "vary" or "if-none-match" or "if-modified-since"),
        ("security", "Security", "Protection the browser is told to apply.",
            n => n is "strict-transport-security" or "x-content-type-options" or "x-frame-options" or "content-security-policy" or "referrer-policy"
                 or "permissions-policy" or "cross-origin-opener-policy" or "cross-origin-resource-policy" or "cross-origin-embedder-policy" or "x-xss-protection"),
        ("cors", "Cross-origin (CORS)", "Which other sites may call this API from a browser.", n => n.StartsWith("access-control-") || n is "origin"),
        ("tracing", "Tracing & infrastructure", "Ids and servers in the path. Give these to developers or the platform team.",
            n => n is "server" or "x-powered-by" or "x-aspnet-version" or "via" or "x-azure-ref" or "x-msedge-ref" or "cf-ray" or "traceparent" or "tracestate"
                 || n.Contains("request-id") || n.Contains("correlation") || n.StartsWith("x-ms-") || n.StartsWith("x-amz")),
        ("navigation", "Page & client", "Where the call came from.", n => n is "referer" or "user-agent" or "host" or "sec-fetch-site" or "sec-fetch-mode" or "sec-fetch-dest" || n.StartsWith("sec-ch-")),
    ];

    public static List<HeaderGroup> GroupHeaders(IEnumerable<ObservedField> headers)
    {
        var result = Groups.Select(g => new HeaderGroup(g.Key, g.Title, g.Help, [])).ToList();
        var other = new HeaderGroup("other", "Other", "Headers without a common purpose.", []);
        foreach (var h in headers)
        {
            var n = h.Name.ToLowerInvariant();
            var index = Array.FindIndex(Groups, g => g.Match(n));
            (index >= 0 ? result[index] : other).Headers.Add(h);
        }
        result.Add(other);
        return result.Where(g => g.Headers.Count > 0).ToList();
    }

    // ── timing ────────────────────────────────────────────────────────────────────────────────────────────────

    public sealed record Phase(string Key, string Label, string Help, double Ms);

    public static List<Phase> Phases(ObservedCallTiming t)
    {
        var list = new List<Phase>();
        if (!t.ConnectionReused && t.ConnectMs is > 0 and var c) list.Add(new("connect", "Connect & TLS", "Opening a new secure connection to the server.", c));
        if (t.SendMs is > 0 and var s) list.Add(new("send", "Send", "Sending the request.", s));
        if (t.WaitMs is { } w) list.Add(new("wait", "Server wait", "Time to first byte: the server working (database, other services). Usually the part to fix.", w));
        if (t.DownloadMs is { } d) list.Add(new("download", "Download", "Receiving the answer. Grows with size.", d));
        return list;
    }

    public static string Throughput(ObservedCall c) =>
        c.Timing.DownloadMs is > 0 and var d && c.Sizes.ResponseBodyWireBytes > 0 ? $"{Bytes((long)(c.Sizes.ResponseBodyWireBytes / (d / 1000.0)))}/s" : "—";

    public sealed record EndpointStats(int Calls, double Min, double Avg, double Median, double P90, double P95, double Max, double AvgWait, double ErrorRate, long AvgBytes);

    public static EndpointStats? Stats(IReadOnlyList<ObservedCall> calls)
    {
        var real = calls.Where(c => !c.Resent).ToList();
        if (real.Count == 0) return null;
        var totals = real.Select(c => c.Timing.TotalMs).OrderBy(x => x).ToList();
        return new EndpointStats(real.Count, totals[0], totals.Average(), Percentile(totals, 50), Percentile(totals, 90), Percentile(totals, 95), totals[^1],
            real.Select(c => c.Timing.WaitMs ?? 0).Average(), real.Count(c => c.StatusCode >= 400) / (double)real.Count,
            (long)real.Average(c => c.Sizes.ResponseBodyDecodedBytes ?? c.Sizes.ResponseBodyWireBytes));
    }

    /// <summary>The shared rule (<see cref="ObservedLatency"/>), the same one Performance Test Review uses.</summary>
    public static double Percentile(IReadOnlyList<double> sorted, double p) => ObservedLatency.Percentile(sorted, p);

    // ── data protection labels ───────────────────────────────────────────────────────────────────────────────

    public static (string Label, Tone Tone, string Help) Protection(FieldProtection p) => p switch
    {
        FieldProtection.Clear => ("Clear text", Tone.Warn, "Sent as readable text."),
        FieldProtection.MaskedByApp => ("Masked by app", Tone.Good, "The app hid part of the value (e.g. 123456*****)."),
        FieldProtection.HashedByApp => ("Hashed by app", Tone.Good, "The app sent a one-way hash, not the value."),
        FieldProtection.PseudonymisedId => ("Opaque id", Tone.Good, "An id that does not reveal the person."),
        FieldProtection.Empty => ("Empty", Tone.Neutral, "The field was present but empty."),
        _ => (p.ToString(), Tone.Neutral, ""),
    };

    public static string PersonalKind(string kind) => kind == "National identity number" ? "National identity number (fødselsnummer / D-nummer)" : kind;

    // ── compare two calls field by field ─────────────────────────────────────────────────────────────────────

    public enum DiffKind { OnlyInA, OnlyInB, ValueDiffers, ProtectionDiffers, CountDiffers }

    public sealed record FieldDiff(DiffKind Kind, string Path, string? A, string? B);

    public sealed record CallComparison(List<(string Label, string A, string B)> Facts, List<FieldDiff> Fields, int SameFields, bool BodiesCompared, string? Note);

    /// <summary>2026-12-13 (status honesty): what a comparison may claim. Same = status and every body field compared and equal; SameNotCompared
    /// = nothing differs in what could be compared, but the bodies (or their values) were not compared; Differs = something differs.</summary>
    public enum CompareVerdict { Same, SameNotCompared, Differs }

    /// <summary>The verdict from the facts shown (<paramref name="shownFacts"/>) and the field differences of the same comparison.</summary>
    public static CompareVerdict Verdict(CallComparison cmp, int shownFacts) =>
        shownFacts + cmp.Fields.Count > 0 ? CompareVerdict.Differs
        : !cmp.BodiesCompared || cmp.Note is not null ? CompareVerdict.SameNotCompared
        : CompareVerdict.Same;

    public static CallComparison Compare(ObservedCall a, ObservedCall b)
    {
        var facts = new List<(string, string, string)>();
        void Fact(string label, string x, string y) { if (x != y) facts.Add((label, x, y)); }
        Fact("Status", $"{a.StatusCode} {a.ReasonPhrase}", $"{b.StatusCode} {b.ReasonPhrase}");
        Fact("Signed in as", a.SignedInAs ?? "not signed in", b.SignedInAs ?? "not signed in");
        Fact("Roles", string.Join(", ", a.SignedInRoles), string.Join(", ", b.SignedInRoles));
        Fact("Scopes", string.Join(", ", a.SignedInScopes), string.Join(", ", b.SignedInScopes));
        Fact("URL", a.Url, b.Url);
        Fact("Response size", Bytes(a.Sizes.ResponseBodyDecodedBytes ?? a.Sizes.ResponseBodyWireBytes), Bytes(b.Sizes.ResponseBodyDecodedBytes ?? b.Sizes.ResponseBodyWireBytes));
        Fact("Largest list", a.ResponseShape?.LargestArrayCount.ToString(CultureInfo.InvariantCulture) ?? "—", b.ResponseShape?.LargestArrayCount.ToString(CultureInfo.InvariantCulture) ?? "—");
        Fact("GraphQL errors", (a.GraphQl?.ErrorCount ?? 0).ToString(CultureInfo.InvariantCulture), (b.GraphQl?.ErrorCount ?? 0).ToString(CultureInfo.InvariantCulture));
        Fact("Who answered", a.AnsweredBy?.Summary ?? "the API", b.AnsweredBy?.Summary ?? "the API");

        var fa = Flatten(a.ResponseBody);
        var fb = Flatten(b.ResponseBody);
        var diffs = new List<FieldDiff>();
        var same = 0;
        // What was asked differs too (the same search by BirkId and by name): request fields first, marked «request».
        if (Flatten(a.GraphQlVariables ?? a.RequestBody) is { } ra && Flatten(b.GraphQlVariables ?? b.RequestBody) is { } rb)
            foreach (var path in ra.Keys.Union(rb.Keys).Where(p => !p.StartsWith("$.query", StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal))
            {
                var inA = ra.TryGetValue(path, out var va);
                var inB = rb.TryGetValue(path, out var vb);
                var shown = "request " + path;
                if (!inA) diffs.Add(new(DiffKind.OnlyInB, shown, null, vb));
                else if (!inB) diffs.Add(new(DiffKind.OnlyInA, shown, va, null));
                else if (va != vb) diffs.Add(new(DiffKind.ValueDiffers, shown, va, vb));
            }
        if (fa is null || fb is null)
            return new(facts, diffs, 0, false, "Field comparison needs a JSON response in both calls.");
        foreach (var path in fa.Keys.Union(fb.Keys).OrderBy(p => p, StringComparer.Ordinal))
        {
            var inA = fa.TryGetValue(path, out var va);
            var inB = fb.TryGetValue(path, out var vb);
            if (!inA) diffs.Add(new(DiffKind.OnlyInB, path, null, vb));
            else if (!inB) diffs.Add(new(DiffKind.OnlyInA, path, va, null));
            else if (path.EndsWith("[]", StringComparison.Ordinal) && va != vb) diffs.Add(new(DiffKind.CountDiffers, path, va, vb));
            else if (va != vb) diffs.Add(new(DiffKind.ValueDiffers, path, va, vb));
            else same++;
        }
        var pa = a.FieldProtections.Where(p => p.Location.Contains("Response", StringComparison.Ordinal)).ToDictionary(p => p.FieldPath, p => p.Protection, StringComparer.Ordinal);
        foreach (var p in b.FieldProtections.Where(p => p.Location.Contains("Response", StringComparison.Ordinal)))
            if (pa.TryGetValue(p.FieldPath, out var protA) && protA != p.Protection)
                diffs.Add(new(DiffKind.ProtectionDiffers, p.FieldPath, Protection(protA).Label, Protection(p.Protection).Label));
        var note = a.ValuesShown != b.ValuesShown ? "One call has real values and the other only structure, so values are not compared." : null;
        if (note is not null) diffs.RemoveAll(d => d.Kind == DiffKind.ValueDiffers);
        return new(facts, diffs, same, true, note);
    }

    private static readonly Regex BarePlaceholder = new("(?<=[:\\[,]\\s*)‹[^›]*›", RegexOptions.Compiled);

    /// <summary>JSON path → value (or "N items" for arrays). Structure views (‹text›, // comments) are read leniently.</summary>
    public static Dictionary<string, string>? Flatten(ObservedBody? body)
    {
        if (body is not { Kind: ObservedBodyKind.Json, Text: { Length: > 0 } text }) return null;
        var lenient = BarePlaceholder.Replace(text, m => JsonSerializer.Serialize(m.Value));
        JsonNode? root;
        try { root = JsonNode.Parse(lenient, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException) { return null; }
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        Walk(root, "$", map);
        return map;
    }

    private static void Walk(JsonNode? node, string path, Dictionary<string, string> map)
    {
        if (map.Count > 4000) return;
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o) Walk(v, $"{path}.{k}", map);
                break;
            case JsonArray a:
                map[$"{path}[]"] = $"{a.Count} items";
                foreach (var item in a.Take(50)) Walk(item, $"{path}[]", map);
                break;
            case null:
                map.TryAdd(path, "null");
                break;
            default:
                map.TryAdd(path, node.ToJsonString().Trim('"'));
                break;
        }
    }

    // ── downloads ─────────────────────────────────────────────────────────────────────────────────────────────

    public static string FileStem(ObservedCall c)
    {
        var name = c.GraphQlOperationName ?? c.Path.Trim('/').Replace('/', '-');
        name = Regex.Replace(name, "[^A-Za-z0-9._-]+", "-").Trim('-');
        return $"{c.Method.ToLowerInvariant()}-{(name.Length == 0 ? "root" : name[..Math.Min(name.Length, 60)])}-{c.ObservedAt.ToLocalTime():HHmmss}";
    }

    public static string BodyExtension(ObservedBody? body) => body?.Kind == ObservedBodyKind.Json ? ".json" : ".txt";

    /// <summary>The call as cURL. Credentials stay masked: the tester pastes their own token in place of the dots.</summary>
    public static string Curl(ObservedCall c)
    {
        var sb = new StringBuilder("curl");
        if (c.Method != "GET") sb.Append(" -X ").Append(c.Method);
        sb.Append(' ').Append(Quote(c.Url));
        foreach (var h in c.RequestHeaders)
        {
            var n = h.Name.ToLowerInvariant();
            if (n is "host" or "content-length" or "connection" or "accept-encoding" || n.StartsWith("sec-", StringComparison.Ordinal)) continue;
            var value = n == "authorization" && h.Value.StartsWith("Bearer", StringComparison.OrdinalIgnoreCase) ? "Bearer •••" : h.Value;
            sb.Append(" \\\n  -H ").Append(Quote($"{h.Name}: {value}"));
        }
        if (c.RequestBody is { Text: { Length: > 0 } body }) sb.Append(" \\\n  --data-raw ").Append(Quote(body));
        return sb.ToString();
    }

    private static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    /// <summary>HAR 1.2 of the given calls, importable in browser dev tools and Postman. Masked values stay masked.</summary>
    public static string Har(IEnumerable<ObservedCall> calls)
    {
        var entries = new JsonArray();
        foreach (var c in calls)
        {
            var request = new JsonObject
            {
                ["method"] = c.Method, ["url"] = c.Url, ["httpVersion"] = c.HttpVersion,
                ["headers"] = Pairs(c.RequestHeaders), ["queryString"] = Pairs(c.QueryParameters), ["cookies"] = new JsonArray(),
                ["headersSize"] = c.Sizes.RequestHeaderBytes, ["bodySize"] = c.Sizes.RequestBodyBytes,
            };
            if (c.RequestBody is { Text: { } rt })
                request["postData"] = new JsonObject { ["mimeType"] = c.RequestBody.MediaType ?? "application/octet-stream", ["text"] = rt };
            var t = c.Timing;
            entries.Add(new JsonObject
            {
                ["startedDateTime"] = c.ObservedAt.ToString("o", CultureInfo.InvariantCulture),
                ["time"] = t.TotalMs,
                ["request"] = request,
                ["response"] = new JsonObject
                {
                    ["status"] = c.StatusCode, ["statusText"] = c.ReasonPhrase ?? "", ["httpVersion"] = c.HttpVersion,
                    ["headers"] = Pairs(c.ResponseHeaders), ["cookies"] = new JsonArray(), ["redirectURL"] = "",
                    ["headersSize"] = c.Sizes.ResponseHeaderBytes, ["bodySize"] = c.Sizes.ResponseBodyWireBytes,
                    ["content"] = new JsonObject
                    {
                        ["size"] = c.Sizes.ResponseBodyDecodedBytes ?? c.Sizes.ResponseBodyWireBytes,
                        ["mimeType"] = c.ResponseBody?.MediaType ?? "",
                        ["text"] = c.ResponseBody?.Text ?? "",
                    },
                },
                ["cache"] = new JsonObject(),
                ["timings"] = new JsonObject
                {
                    ["connect"] = t.ConnectionReused ? -1 : t.ConnectMs ?? -1, ["send"] = t.SendMs ?? 0, ["wait"] = t.WaitMs ?? 0, ["receive"] = t.DownloadMs ?? 0,
                },
                ["comment"] = $"BirkNext call inspector{(c.ValuesShown ? "" : " (structure only: values replaced by types)")}{(c.Resent ? "; resent by the tester" : "")}. Credentials masked.",
            });
        }
        var har = new JsonObject { ["log"] = new JsonObject { ["version"] = "1.2", ["creator"] = new JsonObject { ["name"] = "BirkNext", ["version"] = "1" }, ["entries"] = entries } };
        return har.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    private static JsonArray Pairs(IEnumerable<ObservedField> fields) =>
        new(fields.Select(f => (JsonNode)new JsonObject { ["name"] = f.Name, ["value"] = f.Value }).ToArray());

    // ── formatting ────────────────────────────────────────────────────────────────────────────────────────────

    public static string Bytes(long? bytes) => bytes switch
    {
        null => "—",
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.##} MB",
    };

    public static string Ms(double? ms) => ms switch
    {
        null => "—",
        < 1 => "<1 ms",
        < 1000 => $"{ms:0} ms",
        _ => $"{ms / 1000:0.00} s",
    };
}
