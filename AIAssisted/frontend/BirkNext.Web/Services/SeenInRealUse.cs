using BirkNext.LocalHttpsProxy;

namespace BirkNext.Web.Services;

/// <summary>
/// API Quality Review's verdicts on calls the app really made (captured by the Local HTTPS proxy and shown as facts in Endpoint Discovery's
/// call inspector). Security, performance, personal data (GDPR), data protection, database load and reachability. Calls resent by the
/// tester and BirkNext's own probes/diagnostics are never counted. Each finding names the calls it is based on.
/// </summary>
public static class SeenInRealUse
{
    public const string Security = "Security";
    public const string Performance = "Performance";
    public const string PersonalData = "Personal data (GDPR)";
    public const string DataProtection = "Data protection";
    public const string DatabaseLoad = "Database load";
    public const string Reachability = "Reachability";

    public static readonly string[] Categories = [Reachability, Security, PersonalData, DataProtection, Performance, DatabaseLoad];

    public enum Severity { High, Medium, Low, Good }

    public sealed record Finding(string Category, Severity Severity, string Title, string Endpoint, string What, string Advice, List<string> Evidence, List<string> CallIds)
    {
        public string Source => "Seen in real use";
    }

    public sealed record Report(DateTimeOffset GeneratedAt, int CallsCounted, int CallsExcluded, int Endpoints, bool SessionActive, bool ValuesShown, List<Finding> Findings)
    {
        /// <summary>2026-12-10: of <see cref="CallsExcluded"/>, the app's own files (.wasm, scripts, fonts, appsettings, pages) — not calls you or BirkNext resent.</summary>
        public int FilesExcluded { get; init; }
        /// <summary>Findings of a severity as the list shows them: one per finding (category, title), however many endpoints it is on (2026-12-07:
        /// the «low» tile said 8 next to two findings — «Security headers missing» on 7 endpoints counted 7 times).</summary>
        public int Count(Severity s) => Findings.Where(f => f.Severity == s).Select(f => (f.Category, f.Title)).Distinct().Count();

        /// <summary>How many endpoint occurrences the findings of a severity have (the tile's tooltip).</summary>
        public int Occurrences(Severity s) => Findings.Count(f => f.Severity == s);
        public IEnumerable<Finding> In(string category) => Findings.Where(f => f.Category == category);
        public static Report Empty(bool sessionActive) => new(DateTimeOffset.UtcNow, 0, 0, 0, sessionActive, false, []);
    }

    private static string EndpointOf(ObservedCall c) =>
        $"{c.Method} {c.Host}{(c.Port is 443 or 80 ? "" : $":{c.Port}")}{c.Path}{(c.GraphQlOperationName is { } op ? $" · {op}" : "")}";

    public static bool Counts(ObservedCall c) =>
        !c.Resent && c.Provenance is not (RequestProvenance.DiscoveryProbe or RequestProvenance.BirkNextDiagnostic) && IsApiCall(c);

    /// <summary>
    /// 2026-12-07 (user: «Looks BUGGY» — «198 calls · 104 endpoints» while Endpoint Discovery listed 7 API operations): only the app's API calls are
    /// judged and counted. Static files (<c>_framework/*.wasm</c>, scripts, styles, images), configuration (<c>appsettings*.json</c>), sign-in
    /// callbacks and page documents (HTML) are traffic, not endpoints; Endpoint Discovery lists them under Shared / background.
    /// </summary>
    public static bool IsApiCall(ObservedCall c)
    {
        if (c.GraphQlOperationType != GraphQlOperationType.None) return true;
        if (NetworkEvidencePolicy.Classify(c.Path, c.Provenance) != NetworkResourceKind.Unknown) return false;
        var type = c.ResponseHeaders.FirstOrDefault(h => h.Name.Equals("content-type", StringComparison.OrdinalIgnoreCase))?.Value ?? "";
        return !type.Contains("text/html", StringComparison.OrdinalIgnoreCase);
    }

    public static Report Build(ObservedCallsSnapshot snapshot, int singleRequestMs = 1500, int averageMs = 500, long payloadWarningBytes = 1024 * 1024)
    {
        var all = snapshot.Calls;
        var calls = all.Where(Counts).ToList();
        var findings = new List<Finding>();
        var byEndpoint = calls.GroupBy(EndpointOf).ToList();

        foreach (var g in byEndpoint)
        {
            var endpoint = g.Key;
            var list = g.OrderBy(c => c.ObservedAt).ToList();
            List<string> Ids(IEnumerable<ObservedCall> cs) => cs.Select(c => c.Id).Distinct().ToList();

            // ── reachability ──────────────────────────────────────────────────────────────────────────────
            foreach (var kind in list.Where(c => c.AnsweredBy is not null).GroupBy(c => c.AnsweredBy!.Kind))
            {
                var first = kind.First().AnsweredBy!;
                var (sev, title) = kind.Key switch
                {
                    "Blocked" => (Severity.High, $"Blocked by firewall ({first.Who})"),
                    "GatewayError" => (Severity.High, "Gateway could not reach the API"),
                    _ => (Severity.Medium, "Answer did not come from the API"),
                };
                findings.Add(new(Reachability, sev, title, endpoint,
                    $"{kind.Count()} of {list.Count} calls were answered by {first.Who}, not by the API.", first.Hint,
                    first.Evidence.Concat(kind.SelectMany(c => c.AnsweredBy!.References).Distinct().Take(5)).ToList(), Ids(kind)));
            }

            // ── security ──────────────────────────────────────────────────────────────────────────────────
            var secretInUrl = list.Where(c => c.QueryParameters.Any(q => q.Masked && q.Value.Contains("secret", StringComparison.Ordinal))).ToList();
            if (secretInUrl.Count > 0)
                findings.Add(new(Security, Severity.High, "Secret in the URL", endpoint,
                    "A token, key or password is sent in the address. URLs end up in logs, browser history and proxies.",
                    "Send secrets in a header (Authorization) or the body, never in the query string.",
                    secretInUrl.SelectMany(c => c.QueryParameters.Where(q => q.Masked).Select(q => $"Query parameter “{q.Name}”")).Distinct().ToList(), Ids(secretInUrl)));
            var secretFields = list.Where(c => c.SecretFieldPaths.Count > 0).ToList();
            if (secretFields.Count > 0)
                findings.Add(new(Security, Severity.High, "Secret-looking fields in the response", endpoint,
                    "The answer contains fields named like passwords, tokens or keys.",
                    "Remove secrets from API responses. If the field is not secret, rename it.",
                    secretFields.SelectMany(c => c.SecretFieldPaths).Distinct().Take(10).ToList(), Ids(secretFields)));
            var leaks = list.Where(c => c.LeakIndicators.Count > 0).ToList();
            if (leaks.Count > 0)
                findings.Add(new(Security, Severity.Medium, "Technical details leaked", endpoint,
                    "Stack traces, SQL, file paths or internal names appear in the answer.",
                    "Return a plain error (problem+json) and log the details on the server.",
                    leaks.SelectMany(c => c.LeakIndicators).Distinct().Take(8).ToList(), Ids(leaks)));
            var ok = list.Where(c => c.StatusCode is >= 200 and < 300).ToList();
            var cors = ok.Where(c => Header(c, "access-control-allow-origin") == "*" && Header(c, "access-control-allow-credentials")?.Equals("true", StringComparison.OrdinalIgnoreCase) == true).ToList();
            if (cors.Count > 0)
                findings.Add(new(Security, Severity.High, "CORS allows any site with credentials", endpoint,
                    "Access-Control-Allow-Origin is * together with credentials.", "Allow only the app's own origins.", ["Access-Control-Allow-Origin: *", "Access-Control-Allow-Credentials: true"], Ids(cors)));
            var noSniff = ok.Where(c => Header(c, "x-content-type-options") is null).ToList();
            var noHsts = ok.Where(c => Header(c, "strict-transport-security") is null).ToList();
            if (noSniff.Count > 0 || noHsts.Count > 0)
                findings.Add(new(Security, Severity.Low, "Security headers missing", endpoint,
                    "Some protective headers were not sent with successful answers.", "Add X-Content-Type-Options: nosniff and Strict-Transport-Security at the gateway or in the API.",
                    [.. noSniff.Count > 0 ? ["X-Content-Type-Options missing"] : Array.Empty<string>(), .. noHsts.Count > 0 ? ["Strict-Transport-Security missing"] : Array.Empty<string>()], Ids(noSniff.Concat(noHsts))));
            var disclosure = list.Where(c => Header(c, "x-powered-by") is not null || Header(c, "x-aspnet-version") is not null || (Header(c, "server") is { } s && s.Any(char.IsDigit))).ToList();
            if (disclosure.Count > 0)
                findings.Add(new(Security, Severity.Low, "Server software and version disclosed", endpoint,
                    "Headers tell which software and version runs the API.", "Remove X-Powered-By/X-AspNet-Version and version numbers from Server.",
                    disclosure.SelectMany(c => c.ResponseHeaders.Where(h => h.Name.ToLowerInvariant() is "server" or "x-powered-by" or "x-aspnet-version").Select(h => $"{h.Name}: {h.Value}")).Distinct().Take(4).ToList(), Ids(disclosure)));
            var badCookies = list.Where(c => c.Cookies.Any(k => !k.Deletion && (!k.Secure || !k.HttpOnly))).ToList();
            if (badCookies.Count > 0)
                findings.Add(new(Security, Severity.Medium, "Cookie without Secure or HttpOnly", endpoint,
                    "A cookie can be read by scripts or sent over plain HTTP.", "Set Secure and HttpOnly on session and sign-in cookies.",
                    badCookies.SelectMany(c => c.Cookies.Where(k => !k.Secure || !k.HttpOnly).Select(k => $"{k.Name}: {(k.Secure ? "" : "no Secure ")}{(k.HttpOnly ? "" : "no HttpOnly")}".Trim())).Distinct().ToList(), Ids(badCookies)));
            var anonymousPersonal = ok.Where(c => !c.BearerSent && c.PersonalData.Any(p => p.Location != "URL")).ToList();
            if (anonymousPersonal.Count > 0)
                findings.Add(new(Security, Severity.High, "Personal data returned without sign-in", endpoint,
                    "The API answered with personal data to a call that carried no sign-in.", "Require authentication on this endpoint and check it in Authorization checks.",
                    anonymousPersonal.SelectMany(c => c.PersonalData.Select(p => p.Kind)).Distinct().ToList(), Ids(anonymousPersonal)));

            // ── personal data (GDPR) ──────────────────────────────────────────────────────────────────────
            var inUrl = list.Where(c => c.PersonalData.Any(p => p.Location == "URL")).ToList();
            if (inUrl.Count > 0)
                findings.Add(new(PersonalData, Severity.High, "Personal data in the URL", endpoint,
                    "Identity numbers, names or e-mail addresses are part of the address, so they end up in logs and browser history.",
                    "Send them in the body of a POST, or use an opaque id.",
                    inUrl.SelectMany(c => c.PersonalData.Where(p => p.Location == "URL").Select(p => $"{p.Kind}{(p.FieldPath is { } f ? $" ({f})" : "")}")).Distinct().ToList(), Ids(inUrl)));
            var special = list.Where(c => c.PersonalData.Any(p => p.SpecialCategory)).ToList();
            if (special.Count > 0)
                findings.Add(new(PersonalData, Severity.Medium, "Special category data (GDPR art. 9/10)", endpoint,
                    "Health, ethnicity, religion, convictions or similar data is sent.", "Confirm a legal basis, minimise the fields and limit who can call this endpoint.",
                    special.SelectMany(c => c.PersonalData.Where(p => p.SpecialCategory).Select(p => $"{p.Kind} in {p.Location}{(p.FieldPath is { } f ? $" ({f})" : "")}")).Distinct().Take(10).ToList(), Ids(special)));
            var cacheable = ok.Where(c => c.PersonalData.Any(p => p.Location != "URL") && IsCacheable(c)).ToList();
            if (cacheable.Count > 0)
                findings.Add(new(PersonalData, Severity.Medium, "Personal data may be cached", endpoint,
                    "Answers with personal data do not forbid caching, so browsers or proxies may keep a copy.", "Send Cache-Control: no-store on answers with personal data.",
                    cacheable.Select(c => $"Cache-Control: {Header(c, "cache-control") ?? "not set"}").Distinct().ToList(), Ids(cacheable)));
            var personalClear = list.Where(c => c.PersonalData.Any(p => p.Location == "Response body")).ToList();
            if (personalClear.Count > 0)
                findings.Add(new(PersonalData, Severity.Low, "Personal data in the answer", endpoint,
                    "Check that every personal field is needed on the page that calls this endpoint (data minimisation).", "Remove fields the page does not show, or mask them.",
                    personalClear.SelectMany(c => c.PersonalData.Where(p => p.Location == "Response body").Select(p => $"{p.Kind}{(p.FieldPath is { } f ? $" ({f})" : "")}")).Distinct().Take(12).ToList(), Ids(personalClear)));

            // ── data protection (how the app protects fields) ─────────────────────────────────────────────
            var clear = list.SelectMany(c => c.FieldProtections.Where(p => p.Protection == FieldProtection.Clear && p.Kind is not null && p.Location == "Response body").Select(p => (c, p))).ToList();
            if (clear.Count > 0)
                findings.Add(new(DataProtection, Severity.Medium, "Sensitive fields sent in clear text", endpoint,
                    "These personal fields are readable in the answer. Masking rules (e.g. US 52747) may require them masked for some users.",
                    "Compare the same call by users with and without access (Compare calls in Endpoint Discovery).",
                    clear.Select(x => $"{x.p.FieldPath} ({x.p.Kind})").Distinct().Take(12).ToList(), Ids(clear.Select(x => x.c))));
            var protectedFields = list.SelectMany(c => c.FieldProtections.Where(p => p.Protection is FieldProtection.MaskedByApp or FieldProtection.HashedByApp or FieldProtection.PseudonymisedId).Select(p => (c, p))).ToList();
            if (protectedFields.Count > 0)
                findings.Add(new(DataProtection, Severity.Good, "Fields protected by the app", endpoint,
                    "The app masks, hashes or replaces these fields with opaque ids.", "Keep it that way; check that the unmasked value is not sent elsewhere.",
                    protectedFields.Select(x => $"{x.p.FieldPath}: {CallInspection.Protection(x.p.Protection).Label}").Distinct().Take(12).ToList(), Ids(protectedFields.Select(x => x.c))));

            // ── performance ───────────────────────────────────────────────────────────────────────────────
            if (CallInspection.Stats(list) is { } stats)
            {
                var slow = list.Where(c => c.Timing.TotalMs > singleRequestMs).ToList();
                if (slow.Count > 0)
                    findings.Add(new(Performance, slow.Count * 2 >= list.Count ? Severity.High : Severity.Medium, "Slow answers", endpoint,
                        $"{slow.Count} of {list.Count} calls took longer than {singleRequestMs} ms (slowest {CallInspection.Ms(stats.Max)}, 95% under {CallInspection.Ms(stats.P95)}).",
                        stats.AvgWait > stats.Avg * 0.6 ? "Most of the time is server wait: look at database queries and calls to other services." : "Much of the time is transfer: reduce the payload or compress it.",
                        [$"Average {CallInspection.Ms(stats.Avg)}", $"Median {CallInspection.Ms(stats.Median)}", $"Server wait (avg) {CallInspection.Ms(stats.AvgWait)}"], Ids(slow)));
                else if (list.Count >= 2 && stats.Avg > averageMs)
                    findings.Add(new(Performance, Severity.Low, "Average above target", endpoint,
                        $"Average {CallInspection.Ms(stats.Avg)} is above the {averageMs} ms target.", "Check server wait and payload size.", [$"Median {CallInspection.Ms(stats.Median)}"], Ids(list)));
                var errors = list.Where(c => c.StatusCode >= 500).ToList();
                if (errors.Count > 0)
                    findings.Add(new(Performance, Severity.High, "Server errors", endpoint,
                        $"{errors.Count} of {list.Count} calls failed with a server error.", "Look up the time in the API log; attach the call (.har) to a bug.",
                        errors.Select(c => $"{c.StatusCode} {c.ReasonPhrase}").Distinct().ToList(), Ids(errors)));
                var gqlErrors = list.Where(c => c.GraphQl is { ErrorCount: > 0 }).ToList();
                if (gqlErrors.Count > 0)
                    findings.Add(new(Performance, Severity.Medium, "GraphQL errors", endpoint,
                        $"{gqlErrors.Count} of {list.Count} calls returned GraphQL errors.", "Check the error codes; authorization errors belong in Authorization checks.",
                        gqlErrors.SelectMany(c => c.GraphQl!.ErrorCodes).Distinct().DefaultIfEmpty("no code").ToList(), Ids(gqlErrors)));
                var big = list.Where(c => (c.Sizes.ResponseBodyDecodedBytes ?? c.Sizes.ResponseBodyWireBytes) > payloadWarningBytes).ToList();
                if (big.Count > 0)
                    findings.Add(new(Performance, Severity.Medium, "Large answers", endpoint,
                        $"Answers up to {CallInspection.Bytes(big.Max(c => c.Sizes.ResponseBodyDecodedBytes ?? c.Sizes.ResponseBodyWireBytes))} (limit {CallInspection.Bytes(payloadWarningBytes)}).",
                        "Return only the fields the page needs and page long lists.", [], Ids(big)));
                var uncompressed = list.Where(c => c.Sizes.ContentEncoding is null && c.Sizes.ResponseBodyWireBytes > 10 * 1024 && c.ResponseBody?.Kind is ObservedBodyKind.Json or ObservedBodyKind.Text).ToList();
                if (uncompressed.Count > 0)
                    findings.Add(new(Performance, Severity.Low, "Not compressed", endpoint,
                        "Text answers over 10 KB are sent without compression.", "Enable gzip or Brotli at the gateway or in the API.", [], Ids(uncompressed)));
            }

            // ── database load ─────────────────────────────────────────────────────────────────────────────
            var unbounded = list.Where(c => c.ResponseShape is { LargestArrayCount: >= 200, PagingParameters.Count: 0 }).ToList();
            if (unbounded.Count > 0)
                findings.Add(new(DatabaseLoad, Severity.Medium, "Long list without paging", endpoint,
                    $"Lists of up to {unbounded.Max(c => c.ResponseShape!.LargestArrayCount)} items are returned without any paging parameter. The database reads everything on every call.",
                    "Add paging (page/size, first/after) with a sensible maximum.",
                    unbounded.Select(c => c.ResponseShape!.LargestArrayPath ?? "list").Distinct().ToList(), Ids(unbounded)));
            var slowWait = list.Where(c => c.Timing.WaitMs > singleRequestMs).ToList();
            if (slowWait.Count > 0)
                findings.Add(new(DatabaseLoad, Severity.Medium, "Slow server work", endpoint,
                    $"The server worked over {singleRequestMs} ms before answering in {slowWait.Count} call(s): often a slow or missing-index query.",
                    "Profile the query behind this endpoint.", [$"Longest server wait {CallInspection.Ms(slowWait.Max(c => c.Timing.WaitMs))}"], Ids(slowWait)));
            var deep = list.Where(c => c.GraphQlOperationType != GraphQlOperationType.None && c.ResponseShape is { MaxDepth: > 8 }).ToList();
            if (deep.Count > 0)
                findings.Add(new(DatabaseLoad, Severity.Low, "Deeply nested GraphQL query", endpoint,
                    $"Answers nest {deep.Max(c => c.ResponseShape!.MaxDepth)} levels deep: each level can be another round of database reads.",
                    "Limit query depth and use data loaders (batching).", [], Ids(deep)));
            var repeated = Bursts(list.Where(c => c.Method is "GET" || c.GraphQlOperationType == GraphQlOperationType.Query).ToList(), 8);
            if (repeated.Count > 0)
                findings.Add(new(DatabaseLoad, Severity.Medium, "Many identical calls at once (N+1)", endpoint,
                    $"{repeated.Count} calls within 2 seconds. The page probably asks once per item instead of once for the list.",
                    "Fetch the items in one call, or cache the answer on the page.", [], Ids(repeated)));
            var writes = Bursts(list.Where(c => c.Method is "POST" or "PUT" or "PATCH" or "DELETE" && c.GraphQlOperationType != GraphQlOperationType.Query).ToList(), 5);
            if (writes.Count > 0)
                findings.Add(new(DatabaseLoad, Severity.Medium, "Burst of writes", endpoint,
                    $"{writes.Count} writes within 2 seconds.", "Batch the writes or debounce the action that sends them.", [], Ids(writes)));
            var totals = list.Where(c => c.ResponseShape?.DeclaredTotals.Any(t => t.Total > t.ListCount) == true && c.ResponseShape.PagingParameters.Count == 0).ToList();
            if (totals.Count > 0)
                findings.Add(new(DatabaseLoad, Severity.Low, "Declared total larger than the list", endpoint,
                    "The answer says more items exist than it returned, but no paging was sent. The user may never see the rest.",
                    "Check that the page offers “show more” or paging, and that the total is correct.",
                    totals.SelectMany(c => c.ResponseShape!.DeclaredTotals.Where(t => t.Total > t.ListCount).Select(t => $"{t.TotalPath} = {t.Total}, {t.ListPath} has {t.ListCount}")).Distinct().Take(5).ToList(), Ids(totals)));
        }

        var ordered = findings.OrderBy(f => f.Severity).ThenBy(f => Array.IndexOf(Categories, f.Category)).ThenBy(f => f.Endpoint, StringComparer.Ordinal).ToList();
        return new Report(DateTimeOffset.UtcNow, calls.Count, all.Count - calls.Count, byEndpoint.Count, snapshot.SessionActive, snapshot.ShowValues, ordered)
            { FilesExcluded = all.Count(c => !c.Resent && c.Provenance is not (RequestProvenance.DiscoveryProbe or RequestProvenance.BirkNextDiagnostic) && !IsApiCall(c)) };
    }

    private static List<ObservedCall> Bursts(List<ObservedCall> calls, int threshold)
    {
        var sorted = calls.OrderBy(c => c.ObservedAt).ToList();
        for (int i = 0, j = 0; j < sorted.Count; j++)
        {
            while (sorted[j].ObservedAt - sorted[i].ObservedAt > TimeSpan.FromSeconds(2)) i++;
            if (j - i + 1 >= threshold)
            {
                var end = j;
                while (end + 1 < sorted.Count && sorted[end + 1].ObservedAt - sorted[i].ObservedAt <= TimeSpan.FromSeconds(2)) end++;
                return sorted.GetRange(i, end - i + 1);
            }
        }
        return [];
    }

    private static string? Header(ObservedCall c, string name) =>
        c.ResponseHeaders.FirstOrDefault(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    private static bool IsCacheable(ObservedCall c)
    {
        var cc = Header(c, "cache-control")?.ToLowerInvariant() ?? "";
        return !cc.Contains("no-store") && !cc.Contains("private");
    }

    public static string SeverityLabel(Severity s) => s switch { Severity.High => "High", Severity.Medium => "Medium", Severity.Low => "Low", _ => "Good" };
}
