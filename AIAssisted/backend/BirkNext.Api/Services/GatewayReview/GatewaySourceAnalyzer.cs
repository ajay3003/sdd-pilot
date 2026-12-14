using System.Text;
using System.Text.Json;
using Path = System.IO.Path;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.GatewayReview;

namespace BirkNext.Api.Services.GatewayReview;

/// <summary>
/// 2026-12-14 (Gateway Review): reads the project's reverse proxy from the imported source while the archive is in memory (Source Analysis never
/// stores the archive). YARP: the project that calls <c>.AddReverseProxy()</c>, its <c>appsettings*.json</c> ReverseProxy section (routes and clusters,
/// merged per environment like .NET configuration: the base file, then the environment's file) and its code (authorization, correlation, security
/// headers, CORS, rate limiting, timeouts). Every fact keeps file:line. Production and environments it cannot place are never kept — only counted.
/// Azure API Management (Terraform / Bicep) and nginx are detected and reported «detected, not reviewed». Pure: no I/O.
/// </summary>
public static class GatewaySourceAnalyzer
{
    /// <summary>Never fails the import: a source it cannot read gives no gateway evidence.</summary>
    public static GatewaySourceEvidence? Analyze(IqrSourceArchiveReader.Workspace workspace)
    {
        try { return Analyze(workspace.Files, workspace.ConfigurationFiles ?? [], workspace.EvidenceFiles ?? [], workspace.AllPaths ?? []); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException or RegexMatchTimeoutException or IndexOutOfRangeException) { return null; }
    }

    /// <summary>The gateway of the source; without one, evidence with no gateway (and any «detected, not reviewed» API Management or nginx).</summary>
    public static GatewaySourceEvidence? Analyze(IReadOnlyList<SourceFile> code, IReadOnlyList<SourceFile> configuration, IReadOnlyList<SourceFile> evidence, IReadOnlyList<string> allPaths)
    {
        var notReviewed = DetectOthers(code, evidence, allPaths);
        var proxyFile = code.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !IsTest(f.Path) && Regex.IsMatch(Strip(f.Content), @"\.AddReverseProxy\s*\("))
            .OrderBy(f => f.Path.Length).FirstOrDefault();
        // No YARP: the evidence still says the source was read (Gateway null), so «no gateway» differs from a snapshot analysed before Gateway Review.
        if (proxyFile is null)
            return new(GatewaySourceEvidence.CurrentVersion, null, notReviewed, [], [], 0, new GatewayCodeFacts(), [.. notReviewed.SelectMany(n => n.Evidence.Select(e => Dir(e.File))).Distinct()]);

        var projectFile = code.Where(f => f.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && Norm(proxyFile.Path).StartsWith(Dir(f.Path) + "/", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Path.Length).FirstOrDefault();
        var projectDir = projectFile is null ? Dir(proxyFile.Path) : Dir(projectFile.Path);
        var projectName = projectFile is null ? LastSegment(projectDir) : Path.GetFileNameWithoutExtension(projectFile.Path);
        bool InProject(string path) => projectDir.Length == 0 || Norm(path).StartsWith(projectDir + "/", StringComparison.OrdinalIgnoreCase);

        var proxyText = Strip(proxyFile.Content);
        var reverseProxyAt = Regex.Match(proxyText, @"\.AddReverseProxy\s*\(");
        var sectionMatch = Regex.Match(proxyText, @"LoadFromConfig\s*\([^;]*?GetSection\(\s*""([^""]+)""");
        var section = sectionMatch.Success ? sectionMatch.Groups[1].Value : "ReverseProxy";
        var detection = new GatewayDetection(GatewayKind.Yarp, DisplayName(projectName), true, projectDir,
            [new(Norm(proxyFile.Path), LineOf(proxyFile.Content, reverseProxyAt.Index), "AddReverseProxy() (YARP)")]);

        // Configuration: appsettings.json is the base; appsettings.{Env}.json overrides it for that environment.
        var files = configuration.Where(f => InProject(f.Path) && !IsTest(f.Path) && Regex.IsMatch(Path.GetFileName(f.Path), @"^appsettings(\.[^.]+)?\.json$", RegexOptions.IgnoreCase))
            .Select(f => (File: f, Env: EnvironmentOf(Path.GetFileName(f.Path)), Values: Flatten(f.Content, Norm(f.Path)))).ToList();
        var baseValues = files.Where(f => f.Env is null).Select(f => f.Values).FirstOrDefault() ?? new(StringComparer.OrdinalIgnoreCase);
        var overlays = files.Where(f => f.Env is not null).ToList();
        var hidden = overlays.Count(f => !GatewayEnvironments.Visible(f.Env));
        var visible = overlays.Where(f => GatewayEnvironments.Visible(f.Env)).OrderBy(f => GatewayEnvironments.Order(f.Env)).ThenBy(f => f.Env, StringComparer.OrdinalIgnoreCase).ToList();

        var codeFiles = code.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && InProject(f.Path) && !IsTest(f.Path)).ToList();
        var codeFacts = CodeFacts(codeFiles, baseValues, projectFile, section);

        var routes = new List<GatewayRoute>();
        var environments = new List<string>();
        if (visible.Count == 0)
        {
            // No environment file: the base configuration is all there is. Shown as «Default» — unless the source has only production overlays,
            // when the base is what production runs and stays hidden with them.
            if (hidden == 0 && baseValues.Count > 0) { environments.Add("Default"); routes.AddRange(Routes(baseValues, section, "Default")); }
        }
        else
            foreach (var overlay in visible)
            {
                var merged = new Dictionary<string, Entry>(baseValues, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in overlay.Values) merged[kv.Key] = kv.Value;
                environments.Add(overlay.Env!);
                routes.AddRange(Routes(merged, section, overlay.Env!));
            }

        var paths = new List<string> { projectDir };
        return new(GatewaySourceEvidence.CurrentVersion, detection, notReviewed, routes, environments, hidden, codeFacts, [.. paths.Where(p => p.Length > 0).Distinct()]);
    }

    // ── Routes and clusters ────────────────────────────────────────────────────────────────────────────────────────────────

    internal static IReadOnlyList<GatewayRoute> Routes(IReadOnlyDictionary<string, Entry> values, string section, string environment)
    {
        var routesPrefix = section + ":Routes:";
        var ids = values.Keys.Where(k => k.StartsWith(routesPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[routesPrefix.Length..].Split(':')[0]).Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var list = new List<GatewayRoute>();
        foreach (var key in ids)
        {
            var p = routesPrefix + key + ":";
            Entry? Get(string name) => values.TryGetValue(p + name, out var e) ? e : null;
            List<Entry> Items(string name) => [.. values.Where(kv => kv.Key.StartsWith(p + name + ":", StringComparison.OrdinalIgnoreCase) && int.TryParse(kv.Key[(p.Length + name.Length + 1)..], out _))
                .OrderBy(kv => int.Parse(kv.Key[(p.Length + name.Length + 1)..])).Select(kv => kv.Value).Where(e => e.Value is not null)];
            var routeId = int.TryParse(key, out _) && Get("RouteId") is { Value: { Length: > 0 } rid } ? rid : key;
            var start = values.TryGetValue(routesPrefix + key, out var s) ? s : Get("ClusterId") ?? Get("Match:Path");
            var evidence = new List<GatewayEvidence>();
            void Ev(Entry? e, string fact) { if (e is { } x) evidence.Add(new(x.File, x.Line, fact)); }
            Ev(start, $"Route {routeId}");
            var path = Get("Match:Path"); Ev(path, $"Match.Path {path?.Value}");
            var policy = Get("AuthorizationPolicy"); Ev(policy, $"AuthorizationPolicy {policy?.Value}");
            var clusterId = Get("ClusterId")?.Value;
            var c = section + ":Clusters:" + clusterId + ":";
            Entry? C(string name) => clusterId is null ? null : values.TryGetValue(c + name, out var e) ? e : null;
            var destinations = clusterId is null ? [] : values.Where(kv => kv.Key.StartsWith(c + "Destinations:", StringComparison.OrdinalIgnoreCase) && kv.Key.EndsWith(":Address", StringComparison.OrdinalIgnoreCase) && kv.Value.Value is { Length: > 0 })
                .Select(kv => new GatewayDestination(kv.Key[(c.Length + "Destinations:".Length)..^":Address".Length], kv.Value.Value!, new(kv.Value.File, kv.Value.Line, $"Destination {kv.Value.Value}"))).ToList();
            var routeTimeout = Get("Timeout");
            var timeoutPolicy = Get("TimeoutPolicy");
            var activity = C("HttpRequest:ActivityTimeout");
            var timeout = routeTimeout ?? timeoutPolicy ?? activity;
            Ev(timeout, $"Timeout {timeout?.Value}");
            if (activity is not null && !ReferenceEquals(activity, timeout)) Ev(activity, $"ActivityTimeout {activity.Value}");
            var active = True(C("HealthCheck:Active:Enabled"));
            var passive = True(C("HealthCheck:Passive:Enabled"));
            Ev(C("HealthCheck:Active:Enabled"), "Active health check");
            var health = active || passive || C("HealthCheck:Active:Path") is not null
                ? new GatewayHealthCheck(active, passive, C("HealthCheck:Active:Path")?.Value, C("HealthCheck:Active:Interval")?.Value, C("HealthCheck:Active:Policy")?.Value ?? C("HealthCheck:Passive:Policy")?.Value)
                : null;
            var transforms = Transforms(values, p + "Transforms:");
            var cors = Get("CorsPolicy"); Ev(cors, $"CorsPolicy {cors?.Value}");
            var rate = Get("RateLimiterPolicy"); Ev(rate, $"RateLimiterPolicy {rate?.Value}");
            var size = Get("MaxRequestBodySize");
            list.Add(new GatewayRoute
            {
                RouteId = routeId, Environment = environment, Path = path?.Value, ClusterId = clusterId,
                Methods = [.. Items("Match:Methods").Select(e => e.Value!.ToUpperInvariant())],
                Hosts = [.. Items("Match:Hosts").Select(e => e.Value!)],
                Destinations = destinations, AuthorizationPolicy = Blank(policy?.Value), CorsPolicy = Blank(cors?.Value), RateLimiterPolicy = Blank(rate?.Value),
                Timeout = Blank(timeout?.Value), RouteTimeout = Blank(routeTimeout?.Value), TimeoutPolicy = Blank(timeoutPolicy?.Value),
                ActivityTimeout = Blank(activity?.Value), Order = int.TryParse(Get("Order")?.Value, out var order) ? order : null,
                MaxRequestBodySize = long.TryParse(size?.Value, out var max) ? max : null, Transforms = transforms, Health = health,
                SessionAffinity = True(C("SessionAffinity:Enabled")) ? C("SessionAffinity:Policy")?.Value ?? "Enabled" : null,
                LoadBalancing = Blank(C("LoadBalancingPolicy")?.Value), Evidence = evidence,
            });
        }
        return list;
    }

    private static IReadOnlyList<GatewayTransform> Transforms(IReadOnlyDictionary<string, Entry> values, string prefix)
    {
        var groups = values.Where(kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && kv.Value.Value is not null)
            .Select(kv => (Parts: kv.Key[prefix.Length..].Split(':'), kv.Value)).Where(x => x.Parts.Length == 2 && int.TryParse(x.Parts[0], out _))
            .GroupBy(x => int.Parse(x.Parts[0])).OrderBy(g => g.Key);
        var list = new List<GatewayTransform>();
        foreach (var g in groups)
        {
            var parts = g.Select(x => (Key: x.Parts[1], x.Value)).ToList();
            var text = string.Join(", ", parts.Select(x => $"{x.Key}={x.Value.Value}"));
            var first = parts[0];
            var all = text.ToLowerInvariant();
            var kind = all.Contains("correlation") || all.Contains("request-id") || all.Contains("traceparent") || all.Contains("trace-id") ? GatewayTransformKind.Correlation
                : all.Contains("forwarded") ? GatewayTransformKind.Forwarded
                : first.Key.StartsWith("Path", StringComparison.OrdinalIgnoreCase) ? GatewayTransformKind.Path
                : first.Key.Contains("Header", StringComparison.OrdinalIgnoreCase) ? GatewayTransformKind.Header
                : GatewayTransformKind.Other;
            list.Add(new(kind, text, new(first.Value.File, first.Value.Line, $"Transform {text}")));
        }
        return list;
    }

    // ── Code facts ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly string[] SecurityHeaderNames = ["Strict-Transport-Security", "X-Content-Type-Options", "X-Frame-Options", "Content-Security-Policy", "Referrer-Policy", "Permissions-Policy"];

    internal static GatewayCodeFacts CodeFacts(IReadOnlyList<SourceFile> files, IReadOnlyDictionary<string, Entry> baseValues, SourceFile? projectFile, string section)
    {
        var evidence = new List<GatewayEvidence>();
        var policies = new List<string>();
        var cors = new List<GatewayCorsPolicy>();
        var rate = new List<string>();
        var timeouts = new List<string>();
        var headers = new List<string>();
        string? correlation = null, defaultTimeout = null;
        bool fallback = false, forwarded = false, returned = false, replaces = false;
        foreach (var f in files)
        {
            var text = Strip(f.Content);
            var path = Norm(f.Path);
            void Ev(int index, string fact) => evidence.Add(new(path, LineOf(f.Content, index), fact));

            if (Regex.Match(text, @"FallbackPolicy\s*=") is { Success: true } fb) { fallback = true; Ev(fb.Index, "FallbackPolicy set"); }
            if (Regex.Match(text, @"MapReverseProxy\s*\([^;]*?\)\s*\.\s*RequireAuthorization\s*\(") is { Success: true } ra) { fallback = true; Ev(ra.Index, "MapReverseProxy().RequireAuthorization(): every route needs sign-in"); }

            foreach (Match auth in Regex.Matches(text, @"AddAuthorization(Builder)?\s*\("))
                foreach (Match p in Regex.Matches(Window(text, auth.Index, 2500), @"AddPolicy\(\s*""([^""]+)"""))
                { policies.Add(p.Groups[1].Value); Ev(auth.Index + p.Index, $"Authorization policy {p.Groups[1].Value}"); }

            foreach (Match add in Regex.Matches(text, @"AddCors\s*\("))
            {
                var window = Window(text, add.Index, 2000);
                foreach (Match p in Regex.Matches(window, @"Add(Default)?Policy\(\s*(""([^""]+)"")?"))
                {
                    var name = p.Groups[1].Success ? "Default" : p.Groups[3].Success ? p.Groups[3].Value : "Default";
                    var body = window[p.Index..];
                    var next = Regex.Match(body[1..], @"Add(Default)?Policy\(");
                    if (next.Success) body = body[..(next.Index + 1)];
                    var configOrigins = baseValues.Where(kv => kv.Key.Contains("Cors", StringComparison.OrdinalIgnoreCase) && kv.Key.Contains("Origin", StringComparison.OrdinalIgnoreCase) && kv.Value.Value is not null)
                        .Select(kv => kv.Value.Value!).ToList();
                    var any = body.Contains("AllowAnyOrigin", StringComparison.Ordinal) || Regex.IsMatch(body, @"SetIsOriginAllowed\(\s*_?\w*\s*=>\s*true") || body.Contains("\"*\"", StringComparison.Ordinal)
                        || (body.Contains("WithOrigins", StringComparison.Ordinal) && configOrigins.Contains("*"));
                    var credentials = body.Contains("AllowCredentials", StringComparison.Ordinal);
                    cors.Add(new(name, any, credentials, body.Contains("WithOrigins", StringComparison.Ordinal) ? configOrigins : [], new(path, LineOf(f.Content, add.Index + p.Index), $"CORS policy {name}")));
                }
            }

            foreach (Match m in Regex.Matches(text, @"Add(FixedWindow|SlidingWindow|TokenBucket|Concurrency)Limiter\(\s*""([^""]+)"""))
            { rate.Add(m.Groups[2].Value); Ev(m.Index, $"Rate limiter {m.Groups[2].Value}"); }

            if (Regex.Match(text, @"AddRequestTimeouts\s*\(") is { Success: true } rt)
            {
                var window = Window(text, rt.Index, 1500);
                foreach (Match m in Regex.Matches(window, @"AddPolicy\(\s*""([^""]+)""")) timeouts.Add(m.Groups[1].Value);
                if (Regex.Match(window, @"DefaultPolicy\s*=[\s\S]*?Timeout\s*=\s*([^,;}\r\n]+)") is { Success: true } dp)
                { defaultTimeout = Trim(dp.Groups[1].Value, 80); Ev(rt.Index, $"Request timeouts: default {defaultTimeout}"); }
            }

            foreach (var h in SecurityHeaderNames)
                if (text.Contains($"\"{h}\"", StringComparison.OrdinalIgnoreCase) && !headers.Contains(h, StringComparer.OrdinalIgnoreCase))
                { headers.Add(h); Ev(text.IndexOf($"\"{h}\"", StringComparison.OrdinalIgnoreCase), $"Security header {h}"); }
            if (Regex.Match(text, @"\.UseHsts\s*\(") is { Success: true } hsts && !headers.Contains("Strict-Transport-Security"))
            { headers.Add("Strict-Transport-Security"); Ev(hsts.Index, "UseHsts()"); }

            if (Regex.Match(f.Content, @"""((?:X-)?(?:Correlation|Request)-?I[dD]|X-Trace-?I[dD])""", RegexOptions.IgnoreCase) is { Success: true } ch)
            {
                correlation ??= ch.Groups[1].Value;
                evidence.Add(new(path, LineOf(f.Content, ch.Index), $"Correlation header {ch.Groups[1].Value}"));
            }
            var isTransform = Regex.IsMatch(text, @":\s*RequestTransform\b") || Regex.IsMatch(text, @"RequestTransforms\.Add") || Regex.IsMatch(text, @"\.AddRequestTransform\s*\(");
            if (isTransform && text.Contains("Correlation", StringComparison.OrdinalIgnoreCase))
            {
                forwarded = true;
                if (text.Contains("TraceIdentifier", StringComparison.Ordinal) || text.Contains("Guid.NewGuid", StringComparison.Ordinal)) replaces = true;
            }
            if (Regex.Match(text, @"AddTransforms\s*\([^;]*?Correlation") is { Success: true } at) { forwarded = true; Ev(at.Index, "Correlation transform added to every route"); }
            if (text.Contains("Correlation", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(text, @"Response\.Headers|OnStarting\s*\("))
                returned = true;
        }

        // A scheme per name in configuration («AzureAd:Schemes:person») becomes a policy of the same name when the code builds policies in a loop.
        if (files.Any(f => Regex.IsMatch(Strip(f.Content), @"AddPolicy\(\s*[A-Za-z_]")))
            foreach (var k in baseValues.Keys)
                if (Regex.Match(k, @"^[^:]+:Schemes:([^:]+):", RegexOptions.IgnoreCase) is { Success: true } m && !policies.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase))
                    policies.Add(m.Groups[1].Value);

        var packages = new List<string>();
        if (projectFile is not null)
        {
            foreach (Match m in Regex.Matches(projectFile.Content, @"<PackageReference\s+Include=""([^""]+)""")) packages.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(projectFile.Content, @"<ProjectReference\s+Include=""([^""]+)""")) packages.Add(Path.GetFileNameWithoutExtension(m.Groups[1].Value.Replace('\\', '/')));
        }
        return new GatewayCodeFacts
        {
            Policies = [.. policies.Distinct(StringComparer.OrdinalIgnoreCase)], FallbackRequiresSignIn = fallback, CorrelationHeader = correlation,
            CorrelationReturned = returned, CorrelationForwarded = forwarded, CorrelationReplacesCaller = replaces, DefaultTimeout = defaultTimeout,
            SecurityHeaders = headers, CorsPolicies = cors, RateLimiterPolicies = [.. rate.Distinct()], TimeoutPolicies = [.. timeouts.Distinct()],
            Packages = [.. packages.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)], Evidence = evidence,
        };
    }

    // ── Other gateways: detected, not reviewed ─────────────────────────────────────────────────────────────────────────────

    internal static IReadOnlyList<GatewayDetection> DetectOthers(IReadOnlyList<SourceFile> code, IReadOnlyList<SourceFile> evidence, IReadOnlyList<string> allPaths)
    {
        var list = new List<GatewayDetection>();
        var apim = evidence.Select(f => (f, m: Regex.Match(f.Content, @"resource\s+""azurerm_api_management(_api)?""|Microsoft\.ApiManagement/service"))).FirstOrDefault(x => x.m.Success);
        if (apim.f is not null)
            list.Add(new(GatewayKind.AzureApiManagement, "Azure API Management", false, Dir(apim.f.Path), [new(Norm(apim.f.Path), LineOf(apim.f.Content, apim.m.Index), "Azure API Management resource")],
                "Detected, not reviewed: Gateway Review reads YARP today. API Management policies (Terraform / policy XML) are not read yet."));
        var nginx = allPaths.Select(Norm).FirstOrDefault(p => Path.GetFileName(p).Equals("nginx.conf", StringComparison.OrdinalIgnoreCase)
            && (p.Contains("gateway", StringComparison.OrdinalIgnoreCase) || p.Contains("proxy", StringComparison.OrdinalIgnoreCase)));
        if (nginx is not null)
            list.Add(new(GatewayKind.Nginx, "nginx", false, Dir(nginx), [new(nginx, 0, "nginx configuration in a gateway/proxy folder")],
                "Detected, not reviewed: Gateway Review reads YARP today. nginx configuration is not read yet."));
        return list;
    }

    // ── JSON with lines ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One configuration value and where it is. Value null = an object or array (its start line).</summary>
    public sealed record Entry(string? Value, string File, int Line);

    /// <summary>Flattens JSON like .NET configuration («ReverseProxy:Routes:r1:Match:Path»; array items by index) with the 1-based line of every
    /// value. Comments and trailing commas are allowed (appsettings files have them). Unreadable JSON gives an empty dictionary.</summary>
    public static Dictionary<string, Entry> Flatten(string content, string file)
    {
        var result = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        var bytes = Encoding.UTF8.GetBytes(content);
        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < bytes.Length; i++) if (bytes[i] == (byte)'\n') lineStarts.Add(i + 1);
        int Line(long index) { var n = lineStarts.BinarySearch((int)index); return (n >= 0 ? n : ~n - 1) + 1; }
        try
        {
            var reader = new Utf8JsonReader(bytes.AsSpan(start), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var segments = new List<string>();
            var containers = new Stack<(bool Array, int Index)>();
            string? name = null;
            string Next()
            {
                var top = containers.Pop();
                string s;
                if (top.Array) { s = top.Index.ToString(System.Globalization.CultureInfo.InvariantCulture); top.Index++; } else s = name ?? "";
                containers.Push(top);
                name = null;
                return s;
            }
            while (reader.Read())
            {
                var at = Line(reader.TokenStartIndex + start);
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName: name = reader.GetString(); break;
                    case JsonTokenType.StartObject or JsonTokenType.StartArray:
                        if (containers.Count > 0) { segments.Add(Next()); result[string.Join(':', segments)] = new(null, file, at); }
                        containers.Push((reader.TokenType == JsonTokenType.StartArray, 0));
                        break;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        containers.Pop();
                        if (containers.Count > 0 && segments.Count > 0) segments.RemoveAt(segments.Count - 1);
                        break;
                    default:
                        if (containers.Count == 0) break;
                        var key = string.Join(':', segments.Append(Next()));
                        var value = reader.TokenType switch
                        {
                            JsonTokenType.String => reader.GetString(),
                            JsonTokenType.True => "true",
                            JsonTokenType.False => "false",
                            JsonTokenType.Null => null,
                            _ => Encoding.UTF8.GetString(reader.ValueSpan),
                        };
                        result[key] = new(value ?? "", file, at);
                        break;
                }
            }
        }
        catch (JsonException) { return new(StringComparer.OrdinalIgnoreCase); }
        return result;
    }

    // ── Helpers ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>«appsettings.Qa.json» → «Qa»; «appsettings.json» → null.</summary>
    internal static string? EnvironmentOf(string fileName) =>
        Regex.Match(fileName, @"^appsettings\.(.+)\.json$", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>«M2LB.Proxy.Api» → «M2LB Proxy»: the project name without a technical suffix.</summary>
    internal static string DisplayName(string projectName)
    {
        var parts = projectName.Split('.', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (parts.Count > 1 && parts[^1] is "Api" or "Host" or "Web" or "Server" or "App" or "Service") parts.RemoveAt(parts.Count - 1);
        return string.Join(' ', parts);
    }

    private static bool True(Entry? e) => string.Equals(e?.Value, "true", StringComparison.OrdinalIgnoreCase);
    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Trim(string s, int max) { s = s.Trim(); return s.Length > max ? s[..max] + "…" : s; }
    private static string Norm(string p) => p.Replace('\\', '/').TrimStart('/');
    private static string Dir(string p) { var n = Norm(p); var i = n.LastIndexOf('/'); return i < 0 ? "" : n[..i]; }
    private static string LastSegment(string dir) => dir.Length == 0 ? "Gateway" : dir[(dir.LastIndexOf('/') + 1)..];
    private static bool IsTest(string p) => Regex.IsMatch(Norm(p), @"(^|/)(tests?|[^/]*\.Tests?|[^/]*\.IntegrationTests|[^/]*\.Integration)(/|$)", RegexOptions.IgnoreCase);
    private static string Window(string text, int index, int length) => text.Substring(index, Math.Min(length, text.Length - index));

    /// <summary>The text with // and /* */ comments blanked (same length, so indexes keep their lines).</summary>
    internal static string Strip(string text)
    {
        var sb = new StringBuilder(text);
        foreach (Match m in Regex.Matches(text, @"//[^\n]*|/\*[\s\S]*?\*/|""(?:\\.|[^""\\])*"""))
        {
            if (m.Value.StartsWith('"')) continue;
            for (var i = m.Index; i < m.Index + m.Length; i++) if (sb[i] != '\n') sb[i] = ' ';
        }
        return sb.ToString();
    }

    internal static int LineOf(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < Math.Min(index, text.Length); i++) if (text[i] == '\n') line++;
        return line;
    }
}
