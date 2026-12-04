using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// Turns one captured exchange into the <see cref="ObservedCall"/> Endpoint Discovery's call inspector shows. Runs on the session's
/// background queue, never on the relay path. Masking rules:
/// <list type="bullet">
/// <item>Credential headers (Authorization, Cookie, Set-Cookie values, API keys) and secret-named fields (password, token, secret …) and
/// JWT-shaped strings are ALWAYS masked, whatever the switch says.</item>
/// <item>With "Show real values" off, bodies show their structure only: every value is replaced by its type (‹text›, ‹number› …) and
/// query values are hidden. With it on, values are shown as sent and received (secrets still masked).</item>
/// </list>
/// Personal data, secret paths and leak indicators are detected on the raw text, which is discarded afterwards; only kinds, paths and
/// indicator names are kept, so API Quality Review can judge a call without ever holding its values.
/// </summary>
internal static partial class ObservedCallBuilder
{
    public const int MaxRequestCaptureBytes = 64 * 1024;
    public const int MaxResponseCaptureBytes = 512 * 1024;
    /// <summary>Upper bound for the decompressed body (a compressed capture can expand a lot).</summary>
    private const int MaxDecodedBytes = 4 * 1024 * 1024;
    /// <summary>Upper bound for one body view, so a huge response cannot flood the page.</summary>
    public const int MaxViewChars = 96 * 1024;
    public const string SecretMask = "•••••• secret";
    public const string HiddenValue = "‹hidden›";

    public const string LocationUrl = "URL";
    public const string LocationRequestBody = "Request body";
    public const string LocationResponseBody = "Response body";

    /// <summary>A body the inspector keeps a copy of: data formats (JSON, XML, text, forms, GraphQL), never pages, scripts, styles or binaries.</summary>
    /// <summary>How much of a response body to keep: API bodies up to the view limit; a small sniff of an error page, only to tell who answered.</summary>
    public static int ResponseCaptureLimit(string? contentType, int statusCode) =>
        IsInspectable(contentType) ? MaxResponseCaptureBytes : statusCode >= 400 ? GatewayAnswerDetector.SniffBytes : 0;

    private static byte[] Sniff(BodyTap tap, string? encoding)
    {
        if (tap.Captured.IsEmpty) return [];
        var (bytes, _) = Decode(tap.Captured, tap.Complete && !tap.Truncated, encoding);
        return bytes is null ? [] : bytes.AsSpan(0, Math.Min(bytes.Length, GatewayAnswerDetector.SniffBytes)).ToArray();
    }

    private static bool LooksLikeApiCall(ProxyExchange exchange, HttpHead request, string path) =>
        exchange.GraphQlOperationType != GraphQlOperationType.None
        || path.Contains("/api/", StringComparison.OrdinalIgnoreCase) || path.Contains("graphql", StringComparison.OrdinalIgnoreCase)
        || (request.Header("Accept") ?? "").Contains("json", StringComparison.OrdinalIgnoreCase)
        || (request.Header("Content-Type") ?? "").Contains("json", StringComparison.OrdinalIgnoreCase);

    public static bool IsInspectable(string? contentType)
    {
        var ct = Simplify(contentType);
        if (ct is null || ct is "text/html" or "application/xhtml+xml" or "text/css" or "text/javascript" or "application/javascript" or "application/ecmascript") return false;
        return ct.Contains("json", StringComparison.Ordinal) || ct.Contains("xml", StringComparison.Ordinal) || ct.StartsWith("text/", StringComparison.Ordinal)
            || ct is "application/x-www-form-urlencoded" or "application/graphql";
    }

    public static ObservedCall Build(ProxyExchange exchange, ExchangeCapture capture, bool showValues, bool bearerSent, DateTimeOffset observedAt, string id)
    {
        var findings = new PersonalDataFindings();
        var secretPaths = new List<string>();
        var request = capture.RequestHead;
        var response = capture.ResponseHead;

        var (path, query) = SplitTarget(request.Target);
        var queryFields = QueryFields(query, showValues, findings);
        foreach (var kind in PersonalDataDetector.KindsInText(SafeUnescape(path))) findings.Add(kind, LocationUrl, null);

        // Request body (+ GraphQL operation and variables).
        var protections = new FieldProtectionLog();
        var requestBody = RenderBody(capture.RequestBody, request.Header("Content-Type"), request.Header("Content-Encoding"), showValues, LocationRequestBody, findings, secretPaths, protections, out var requestText, out _, out var requestRoot, out _);
        string? graphQlQuery = null;
        ObservedBody? graphQlVariables = null;
        if (exchange.GraphQlOperationType != GraphQlOperationType.None)
            (graphQlQuery, graphQlVariables) = GraphQlRequest(requestText, exchange.GraphQlDocument, showValues);

        // Response body (+ GraphQL result, leak indicators).
        ObservedBody? responseBody = null;
        string? responseText = null;
        long? decodedBytes = null;
        JsonElement? responseRoot = null;
        ObservedDataShape? responseShape = null;
        if (response is not null)
            responseBody = RenderBody(capture.ResponseBody, response.Header("Content-Type"), response.Header("Content-Encoding"), showValues, LocationResponseBody, findings, secretPaths, protections, out responseText, out decodedBytes, out responseRoot, out responseShape);
        if (responseShape is not null)
            responseShape = responseShape with { PagingParameters = PagingParameters(queryFields, requestRoot, exchange.GraphQlDocument) };
        ObservedGraphQlResult? graphQl = null;
        if (exchange.GraphQlOperationType != GraphQlOperationType.None && responseRoot is { ValueKind: JsonValueKind.Object } root)
            graphQl = GraphQlResult(root, showValues);
        var leaks = string.IsNullOrEmpty(responseText) ? [] : ApiQuality.JsonBodyInspector.LeakIndicators(responseText);

        var contentEncoding = response?.Header("Content-Encoding") is { Length: > 0 } enc && !enc.Equals("identity", StringComparison.OrdinalIgnoreCase) ? enc.Trim().ToLowerInvariant() : null;
        var responseBytes = capture.ResponseBody.TotalBytes;
        return new ObservedCall
        {
            Id = id,
            ObservedAt = observedAt,
            ValuesShown = showValues,
            Provenance = exchange.Provenance,
            Method = request.Method.ToUpperInvariant(),
            Host = exchange.Host,
            Port = exchange.Port,
            Path = NormalizedPath(path),
            Url = BuildUrl(exchange.Host, exchange.Port, path, queryFields),
            HttpVersion = request.StartLine.Split(' ', 3) is { Length: 3 } parts ? parts[2] : "HTTP/1.1",
            QueryParameters = queryFields,
            RequestHeaders = request.Headers.Where(h => !h.Key.Equals(NetworkEvidencePolicy.ProvenanceHeader, StringComparison.OrdinalIgnoreCase))
                .Select(h => MaskHeader(h.Key, h.Value, showValues)).ToList(),
            RequestBody = requestBody,
            BearerSent = bearerSent,
            GraphQlOperationType = exchange.GraphQlOperationType,
            GraphQlOperationName = exchange.GraphQlOperationName,
            GraphQlQuery = graphQlQuery,
            GraphQlVariables = graphQlVariables,
            PagePath = Uri.TryCreate(exchange.Referer, UriKind.Absolute, out var referer) ? referer.AbsolutePath : null,
            StatusCode = exchange.StatusCode,
            ReasonPhrase = response?.StartLine.Split(' ', 3) is { Length: 3 } status ? status[2] : null,
            ResponseHeaders = response?.Headers.Select(h => MaskHeader(h.Key, h.Value, showValues)).ToList() ?? [],
            ResponseBody = responseBody,
            GraphQl = graphQl,
            Timing = new ObservedCallTiming
            {
                ConnectionReused = capture.ConnectionReused, ConnectMs = capture.ConnectMs, SendMs = capture.SendMs,
                WaitMs = capture.WaitMs, DownloadMs = capture.DownloadMs, TotalMs = exchange.DurationMs,
            },
            Sizes = new ObservedCallSizes
            {
                RequestHeaderBytes = request.Raw.Length,
                RequestBodyBytes = capture.RequestBody.TotalBytes,
                ResponseHeaderBytes = response?.Raw.Length ?? 0,
                ResponseBodyWireBytes = responseBytes,
                ResponseBodyDecodedBytes = contentEncoding is null ? responseBytes : decodedBytes,
                DeclaredContentLength = response?.ContentLength,
                ContentEncoding = contentEncoding,
                Chunked = response?.IsChunked == true,
            },
            LeakIndicators = leaks,
            SecretFieldPaths = secretPaths.Distinct(StringComparer.Ordinal).Take(50).ToList(),
            PersonalData = findings.ToList(),
            FieldProtections = protections.ToList(),
            ResponseShape = responseShape,
            Cookies = exchange.Cookies.ToList(),
            AnsweredBy = GatewayAnswerDetector.Detect(response, exchange.StatusCode, LooksLikeApiCall(exchange, request, path),
                Sniff(capture.ResponseBody, response?.Header("Content-Encoding")), apiBody: responseRoot is not null),
        };
    }

    // ── database-load evidence ────────────────────────────────────────────────────────────────────────────────

    private static readonly HashSet<string> PagingNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "page", "pagesize", "page_size", "pagenumber", "pageindex", "limit", "offset", "skip", "take", "top", "$top", "$skip", "first", "last",
        "after", "before", "cursor", "size", "per_page", "perpage", "maxresults", "count",
    };

    /// <summary>Paging parameters the request sent: query names, top-level JSON body or GraphQL variable names, and GraphQL arguments.</summary>
    private static List<string> PagingParameters(List<ObservedField> query, JsonElement? requestRoot, string? graphQlDocument)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in query) if (PagingNames.Contains(q.Name)) names.Add(q.Name);
        void Keys(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object) return;
            foreach (var p in element.EnumerateObject())
            {
                if (PagingNames.Contains(p.Name)) names.Add(p.Name);
                if (p.Name is "variables" or "paging" or "pagination") Keys(p.Value);
            }
        }
        if (requestRoot is { } root) Keys(root);
        if (!string.IsNullOrEmpty(graphQlDocument))
            foreach (Match m in GraphQlArgument().Matches(graphQlDocument))
                if (PagingNames.Contains(m.Groups[1].Value)) names.Add(m.Groups[1].Value);
        return names.ToList();
    }

    [GeneratedRegex(@"[(,\s]([A-Za-z_]\w*)\s*:")]
    private static partial Regex GraphQlArgument();

    // ── how the app protected a value ─────────────────────────────────────────────────────────────────────────

    /// <summary>How the application treated one value. Null for a non-personal, unprotected value without a value (nothing to say).</summary>
    internal static FieldProtection? ProtectionOf(string? raw, string? fieldKind)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fieldKind is null ? null : FieldProtection.Empty;
        var value = raw.Trim();
        if (AppMasked().IsMatch(value) || AppMaskWord().IsMatch(value)) return FieldProtection.MaskedByApp;
        if (AppHash().IsMatch(value)) return FieldProtection.HashedByApp;
        if (fieldKind is not null && fieldKind != PersonalDataDetector.Gender && Guid.TryParse(value, out _)) return FieldProtection.PseudonymisedId;
        return FieldProtection.Clear;
    }

    [GeneratedRegex(@"\*{3,}|•{3,}|#{3,}|X{4,}|x{4,}")]
    private static partial Regex AppMasked();

    [GeneratedRegex(@"^[\[<(]?(redacted|masked|anonymi[sz]ed|anonymisert|skjult|hidden|removed|sensitive)[\]>)]?$", RegexOptions.IgnoreCase)]
    private static partial Regex AppMaskWord();

    [GeneratedRegex(@"^([a-fA-F0-9]{32}|[a-fA-F0-9]{40}|[a-fA-F0-9]{64}|[a-fA-F0-9]{128}|\$2[aby]\$\d{2}\$.{53}|[A-Za-z0-9+/]{43}=)$")]
    private static partial Regex AppHash();

    // ── headers and query ─────────────────────────────────────────────────────────────────────────────────────

    internal static ObservedField MaskHeader(string name, string value, bool showValues)
    {
        if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase))
        {
            var space = value.IndexOf(' ');
            return new(name, space > 0 ? $"{value[..space]} {SecretMask}" : SecretMask, true);
        }
        if (name.Equals("Cookie", StringComparison.OrdinalIgnoreCase))
            return new(name, string.Join("; ", value.Split(';').Select(c => c.Split('=', 2)[0].Trim()).Where(n => n.Length > 0).Select(n => $"{n}=••••••")), true);
        if (name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
        {
            var parts = value.Split(';', 2);
            var cookieName = parts[0].Split('=', 2)[0].Trim();
            return new(name, $"{cookieName}=••••••{(parts.Length > 1 ? ";" + parts[1] : "")}", true);
        }
        if (SensitiveDataRedactor.IsSensitiveHeader(name)) return new(name, SecretMask, true);
        if (name.Equals("Referer", StringComparison.OrdinalIgnoreCase) || name.Equals("Location", StringComparison.OrdinalIgnoreCase))
        {
            var q = value.IndexOf('?');
            if (q >= 0 && !showValues) return new(name, value[..q] + "?" + HiddenValue, true);
        }
        var redacted = SensitiveDataRedactor.RedactText(value);
        return new(name, redacted, !string.Equals(redacted, value, StringComparison.Ordinal));
    }

    private static List<ObservedField> QueryFields(string? query, bool showValues, PersonalDataFindings findings)
    {
        var fields = new List<ObservedField>();
        if (string.IsNullOrEmpty(query)) return fields;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries).Take(100))
        {
            var kv = pair.Split('=', 2);
            var name = SafeUnescape(kv[0]);
            var value = kv.Length > 1 ? SafeUnescape(kv[1]) : "";
            if (PersonalDataDetector.KindOfValue(name, value) is { } kind) findings.Add(kind, LocationUrl, $"?{name}");
            if (IsSecretName(name) || LooksLikeCredential(value)) fields.Add(new(name, SecretMask, true));
            else if (!showValues && value.Length > 0) fields.Add(new(name, HiddenValue, true));
            else fields.Add(new(name, value));
        }
        return fields;
    }

    private static string BuildUrl(string host, int port, string path, List<ObservedField> query)
    {
        var origin = port == 443 ? $"https://{host}" : $"https://{host}:{port}";
        return query.Count == 0 ? origin + path : $"{origin}{path}?{string.Join("&", query.Select(q => $"{q.Name}={q.Value}"))}";
    }

    private static (string Path, string? Query) SplitTarget(string target)
    {
        var hash = target.IndexOf('#');
        if (hash >= 0) target = target[..hash];
        var q = target.IndexOf('?');
        return q < 0 ? (target.Length == 0 ? "/" : target, null) : (q == 0 ? "/" : target[..q], target[(q + 1)..]);
    }

    /// <summary>The same path normalization the network registry uses, so a call can be found from its endpoint row.</summary>
    internal static string NormalizedPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return "/";
        if (path.Length > 1) path = path.TrimEnd('/');
        return path.Length == 0 ? "/" : path;
    }

    private static string SafeUnescape(string value)
    {
        try { return Uri.UnescapeDataString(value.Replace('+', ' ')); } catch (UriFormatException) { return value; }
    }

    // ── bodies ────────────────────────────────────────────────────────────────────────────────────────────────

    private static ObservedBody? RenderBody(BodyTap tap, string? contentType, string? contentEncoding, bool showValues, string location,
        PersonalDataFindings findings, List<string> secretPaths, FieldProtectionLog protections, out string? text, out long? decodedBytes, out JsonElement? root, out ObservedDataShape? shape)
    {
        text = null; decodedBytes = null; root = null; shape = null;
        var mediaType = Simplify(contentType);
        if (tap.TotalBytes == 0) return null;
        if (tap.Limit == 0 || !IsInspectable(contentType))
            return new ObservedBody { Kind = ObservedBodyKind.NotCaptured, MediaType = mediaType, Note = NotCapturedNote(mediaType) };

        var (bytes, complete) = Decode(tap.Captured, tap.Complete && !tap.Truncated, contentEncoding);
        if (bytes is null)
            return new ObservedBody { Kind = ObservedBodyKind.NotCaptured, MediaType = mediaType, Note = $"Compressed with “{contentEncoding}”, which BirkNext cannot unpack. Size and timing are shown." };
        if (complete) decodedBytes = bytes.Length;
        text = Encoding.UTF8.GetString(bytes).TrimStart('﻿');
        var truncatedNote = complete ? null : $"Only the first {ObservedFormat.Bytes(tap.Limit)} are kept, so this view is incomplete.";

        if (IsJson(mediaType) || (mediaType is null && text.TrimStart() is { Length: > 0 } t && t[0] is '{' or '['))
        {
            if (complete)
            {
                try
                {
                    using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 128 });
                    var view = new JsonView(showValues, location, findings, secretPaths) { Protections = protections };
                    view.Write(document.RootElement, "", null, 0);
                    root = document.RootElement.Clone();
                    shape = new ObservedDataShape { MaxDepth = view.MaxDepth, LargestArrayCount = view.LargestArrayCount, LargestArrayPath = view.LargestArrayPath, DeclaredTotals = view.DeclaredTotals };
                    return new ObservedBody
                    {
                        Kind = ObservedBodyKind.Json, MediaType = mediaType, Text = view.Result, ValuesShown = showValues, Truncated = view.Truncated, JsonValid = true,
                        TopLevelCount = document.RootElement.ValueKind switch { JsonValueKind.Array => document.RootElement.GetArrayLength(), JsonValueKind.Object => document.RootElement.EnumerateObject().Count(), _ => null },
                        ValueCount = view.Values,
                        Note = view.Truncated ? $"The view shows the first {MaxViewChars / 1024} KB. Download the response to see all of it." : null,
                    };
                }
                catch (JsonException)
                {
                    foreach (var kind in PersonalDataDetector.KindsInText(text)) findings.Add(kind, location, null);
                    var invalidView = showValues ? Cap(SensitiveDataRedactor.RedactText(text), out var cut) : null;
                    return new ObservedBody
                    {
                        Kind = ObservedBodyKind.Text, MediaType = mediaType, JsonValid = false, ValuesShown = showValues,
                        Text = invalidView, Truncated = invalidView is not null && text.Length > MaxViewChars,
                        Note = "The server says this is JSON, but it is not valid JSON.",
                    };
                }
            }
            foreach (var kind in PersonalDataDetector.KindsInText(text)) findings.Add(kind, location, null);
            return new ObservedBody
            {
                Kind = ObservedBodyKind.Json, MediaType = mediaType, ValuesShown = showValues, Truncated = true,
                Text = showValues ? Cap(SensitiveDataRedactor.RedactText(text), out _) : null,
                Note = truncatedNote + (showValues ? "" : " Its structure cannot be shown from part of it."),
            };
        }

        if (mediaType == "application/x-www-form-urlencoded")
        {
            var fields = QueryFields(text, showValues, new PersonalDataFindings());
            foreach (var kind in PersonalDataDetector.KindsInText(SafeUnescape(text))) findings.Add(kind, location, null);
            return new ObservedBody
            {
                Kind = ObservedBodyKind.Text, MediaType = mediaType, ValuesShown = showValues, Truncated = !complete, Note = truncatedNote,
                Text = string.Join("\n", fields.Select(f => $"{f.Name} = {f.Value}")), TopLevelCount = fields.Count,
            };
        }

        foreach (var kind in PersonalDataDetector.KindsInText(text)) findings.Add(kind, location, null);
        var lines = text.Count(c => c == '\n') + 1;
        return new ObservedBody
        {
            Kind = ObservedBodyKind.Text, MediaType = mediaType, ValuesShown = showValues, Truncated = !complete || (showValues && text.Length > MaxViewChars),
            Text = showValues ? Cap(SensitiveDataRedactor.RedactText(text), out _) : null,
            Note = showValues ? truncatedNote : $"Text content, {lines} line{(lines == 1 ? "" : "s")}. Turn on “Show real values” to see it.",
        };
    }

    private static string NotCapturedNote(string? mediaType) => mediaType switch
    {
        "text/html" or "application/xhtml+xml" => "Web page (HTML). Its content is not kept; size and timing are shown.",
        "text/css" => "Style sheet. Its content is not kept; size and timing are shown.",
        "text/javascript" or "application/javascript" or "application/ecmascript" => "Script file. Its content is not kept; size and timing are shown.",
        { } m when m.StartsWith("image/", StringComparison.Ordinal) => "Image. Not shown; size and timing are shown.",
        { } m when m.StartsWith("font/", StringComparison.Ordinal) => "Font file. Not shown; size and timing are shown.",
        null => "Content without a declared type. Not shown; size and timing are shown.",
        _ => $"Binary content ({mediaType}). Not shown; size and timing are shown.",
    };

    private static string Cap(string text, out bool cut)
    {
        cut = text.Length > MaxViewChars;
        return cut ? text[..MaxViewChars] : text;
    }

    /// <summary>Decompresses a captured body. Returns null bytes for an encoding BirkNext cannot unpack; Complete=false for a partial result.</summary>
    internal static (byte[]? Bytes, bool Complete) Decode(ReadOnlySpan<byte> raw, bool rawComplete, string? encoding)
    {
        var enc = encoding?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(enc) || enc == "identity") return (raw.ToArray(), rawComplete);
        var input = raw.ToArray();
        byte[]? result = Inflate(input, enc, out var ok);
        if (result is null && enc == "deflate") result = Inflate(input, "raw-deflate", out ok);
        if (result is null) return (null, false);
        return (result, rawComplete && ok && result.Length < MaxDecodedBytes);
    }

    private static byte[]? Inflate(byte[] input, string encoding, out bool complete)
    {
        complete = false;
        using var source = new MemoryStream(input);
        Stream? stream = encoding switch
        {
            "gzip" or "x-gzip" => new GZipStream(source, CompressionMode.Decompress),
            "br" => new BrotliStream(source, CompressionMode.Decompress),
            "deflate" => new ZLibStream(source, CompressionMode.Decompress),
            "raw-deflate" => new DeflateStream(source, CompressionMode.Decompress),
            _ => null,
        };
        if (stream is null) return null;
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        try
        {
            using (stream)
            {
                int read;
                while (output.Length < MaxDecodedBytes && (read = stream.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, read);
            }
            complete = true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException)
        {
            // A body cut at the capture limit ends mid-stream: what was unpacked so far is still useful.
            if (output.Length == 0) return encoding == "deflate" ? null : [];
        }
        return output.ToArray();
    }

    // ── GraphQL ───────────────────────────────────────────────────────────────────────────────────────────────

    private static (string? Query, ObservedBody? Variables) GraphQlRequest(string? requestText, string? normalizedDocument, bool showValues)
    {
        string? query = null;
        ObservedBody? variables = null;
        if (!string.IsNullOrEmpty(requestText))
        {
            try
            {
                using var document = JsonDocument.Parse(requestText);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (showValues && root.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String)
                        query = SensitiveDataRedactor.RedactText(q.GetString());
                    if (root.TryGetProperty("variables", out var v) && v.ValueKind == JsonValueKind.Object)
                    {
                        var view = new JsonView(showValues, LocationRequestBody, new PersonalDataFindings(), []);
                        view.Write(v, "variables", null, 0);
                        variables = new ObservedBody { Kind = ObservedBodyKind.Json, MediaType = "application/json", Text = view.Result, ValuesShown = showValues, Truncated = view.Truncated, JsonValid = true, ValueCount = view.Values };
                    }
                }
            }
            catch (JsonException) { }
        }
        return (query ?? normalizedDocument, variables);
    }

    private static ObservedGraphQlResult GraphQlResult(JsonElement root, bool showValues)
    {
        var hasData = root.TryGetProperty("data", out var data) && data.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
        var errors = root.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Array ? e : default;
        var count = errors.ValueKind == JsonValueKind.Array ? errors.GetArrayLength() : 0;
        var messages = new List<string>();
        if (showValues && count > 0)
            foreach (var error in errors.EnumerateArray().Take(10))
                if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String && m.GetString() is { } message)
                    messages.Add(SensitiveDataRedactor.RedactText(message.Length > 300 ? message[..300] + "…" : message));
        return new ObservedGraphQlResult(hasData, count, BirkNext.RuntimeSecurity.GraphQlErrorCodeReader.Codes(root), messages);
    }

    // ── secrets ───────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly HashSet<string> SecretNames = new(StringComparer.Ordinal)
    {
        "password", "passord", "passwd", "pwd", "secret", "clientsecret", "token", "accesstoken", "refreshtoken", "idtoken", "apikey", "apitoken",
        "authorization", "privatekey", "sessionid", "sessiontoken", "cookie", "otp", "pincode", "sastoken", "connectionstring", "accountkey", "sharedaccesskey",
    };

    internal static bool IsSecretName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        var key = new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        return SecretNames.Contains(key) || key.EndsWith("password", StringComparison.Ordinal) || key.EndsWith("secret", StringComparison.Ordinal)
            || (key.EndsWith("token", StringComparison.Ordinal) && key != "tokentype");
    }

    internal static bool LooksLikeCredential(string? value) =>
        !string.IsNullOrEmpty(value) && (JwtValue().IsMatch(value) || value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"^eyJ[A-Za-z0-9_-]{6,}\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*$")]
    private static partial Regex JwtValue();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}([T ][\d:.]+(Z|[+-]\d{2}:?\d{2})?)?$")]
    private static partial Regex IsoDate();

    private static bool IsJson(string? mediaType) => mediaType is not null && (mediaType.Contains("json", StringComparison.Ordinal));

    private static string? Simplify(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return null;
        var semicolon = contentType.IndexOf(';');
        return (semicolon >= 0 ? contentType[..semicolon] : contentType).Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Writes a JSON document as an indented view. Values on: real values (secrets masked). Values off: each value becomes its type and an
    /// array shows its first item with the count. The whole document is always walked, so personal data and secrets are found even in parts
    /// the view does not show.
    /// </summary>
    private sealed class JsonView(bool showValues, string location, PersonalDataFindings findings, List<string> secretPaths)
    {
        private readonly StringBuilder _text = new();
        public bool Truncated { get; private set; }
        public int Values { get; private set; }
        public string Result => Truncated ? _text + "\n… (the view stops here)" : _text.ToString();

        private void Emit(bool emit, string value)
        {
            if (!emit) return;
            if (_text.Length + value.Length > MaxViewChars) { Truncated = true; return; }
            _text.Append(value);
        }

        private void Indent(bool emit, int level) => Emit(emit, new string(' ', level * 2));

        public void Write(JsonElement element, string path, string? name, int indent, bool emit = true)
        {
            emit &= !Truncated;
            Track(element, path, indent + 1);
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                {
                    var properties = element.EnumerateObject().ToList();
                    if (properties.Count == 0) { Emit(emit, "{}"); return; }
                    TrackDeclaredTotals(properties, path);
                    Emit(emit, "{\n");
                    for (var i = 0; i < properties.Count; i++)
                    {
                        var p = properties[i];
                        Indent(emit, indent + 1);
                        Emit(emit, JsonSerializer.Serialize(p.Name) + ": ");
                        Write(p.Value, path.Length == 0 ? p.Name : $"{path}.{p.Name}", p.Name, indent + 1, emit);
                        Emit(emit, i < properties.Count - 1 ? ",\n" : "\n");
                    }
                    Indent(emit, indent);
                    Emit(emit, "}");
                    return;
                }
                case JsonValueKind.Array:
                {
                    var count = element.GetArrayLength();
                    if (count == 0) { Emit(emit, "[]"); return; }
                    var itemPath = path + "[]";
                    Emit(emit, showValues ? "[\n" : $"[  // {count} item{(count == 1 ? "" : "s")}{(count > 1 ? ", first shown" : "")}\n");
                    var index = 0;
                    foreach (var item in element.EnumerateArray())
                    {
                        var shown = emit && (showValues || index == 0);
                        if (shown) Indent(true, indent + 1);
                        Write(item, itemPath, name, indent + 1, shown);
                        if (shown) Emit(true, showValues && index < count - 1 ? ",\n" : "\n");
                        index++;
                    }
                    Indent(emit, indent);
                    Emit(emit, "]");
                    return;
                }
                default:
                    WriteValue(element, path, name, emit);
                    return;
            }
        }

        private void WriteValue(JsonElement element, string path, string? name, bool emit)
        {
            Values++;
            var raw = element.ValueKind switch
            {
                JsonValueKind.String => element.GetString(),
                JsonValueKind.Null => null,
                _ => element.GetRawText(),
            };
            if (!string.IsNullOrEmpty(raw) && (IsSecretName(name) || (element.ValueKind == JsonValueKind.String && LooksLikeCredential(raw))))
            {
                if (secretPaths.Count < 200) secretPaths.Add(path);
                Emit(emit, $"\"{SecretMask}\"");
                return;
            }
            var fieldKind = PersonalDataDetector.KindOfField(name);
            var protection = ProtectionOf(raw, fieldKind);
            var valueKind = protection == FieldProtection.Clear ? PersonalDataDetector.KindOfValue(name, raw) : null;
            if (valueKind is not null) findings.Add(valueKind, location, path);   // personal data in clear text only
            if (protection is { } p && (fieldKind is not null || valueKind is not null || p is FieldProtection.MaskedByApp or FieldProtection.HashedByApp))
                Protections.Add(location, path, valueKind ?? fieldKind, p);
            Emit(emit, showValues ? element.GetRawText() : Placeholder(element));
        }

        public FieldProtectionLog Protections { get; init; } = new();
        public List<ObservedDeclaredTotal> DeclaredTotals { get; } = [];

        private static readonly HashSet<string> TotalNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "total", "totalcount", "total_count", "totalitems", "totalelements", "totalhits", "totalresults", "totalrecords", "count", "antall", "totalt", "totaltantall",
        };

        /// <summary>A numeric total next to a list in the same object (REST page objects, GraphQL connections with edges/nodes).</summary>
        private void TrackDeclaredTotals(List<JsonProperty> properties, string path)
        {
            if (DeclaredTotals.Count >= 20) return;
            var total = properties.FirstOrDefault(p => TotalNames.Contains(p.Name) && p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out _));
            if (total.Value.ValueKind != JsonValueKind.Number) return;
            var list = properties.FirstOrDefault(p => p.Value.ValueKind == JsonValueKind.Array);
            if (list.Value.ValueKind != JsonValueKind.Array) return;
            string Join(string name) => path.Length == 0 ? name : $"{path}.{name}";
            DeclaredTotals.Add(new ObservedDeclaredTotal(Join(total.Name), total.Value.GetInt64(), Join(list.Name), list.Value.GetArrayLength()));
        }
        public int MaxDepth { get; private set; }
        public int LargestArrayCount { get; private set; }
        public string? LargestArrayPath { get; private set; }

        private void Track(JsonElement element, string path, int depth)
        {
            if (depth > MaxDepth) MaxDepth = depth;
            if (element.ValueKind == JsonValueKind.Array && element.GetArrayLength() > LargestArrayCount)
            {
                LargestArrayCount = element.GetArrayLength();
                LargestArrayPath = path.Length == 0 ? "(top level)" : path;
            }
        }

        private static string Placeholder(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.String when element.GetString() is not { Length: > 0 } => "‹empty text›",
            JsonValueKind.String when IsoDate().IsMatch(element.GetString()!) => "‹date›",
            JsonValueKind.String when Guid.TryParse(element.GetString(), out _) => "‹id›",
            JsonValueKind.String => "‹text›",
            JsonValueKind.Number => "‹number›",
            JsonValueKind.True or JsonValueKind.False => "‹true/false›",
            _ => "null",
        };
    }
}

/// <summary>Human-readable sizes for notes the backend writes (the UI formats its own).</summary>
internal static class ObservedFormat
{
    public static string Bytes(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024d * 1024):0.#} MB" : bytes >= 1024 ? $"{bytes / 1024d:0.#} KB" : $"{bytes} B";
}
