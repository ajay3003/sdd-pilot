using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Resilience;

namespace BirkNext.Api.Services.Resilience;

/// <summary>
/// 2026-12-14 (Resilience overview): reads HttpClient resilience between services from the imported source while the archive is in memory
/// (Source Analysis never stores the archive). Per <c>AddHttpClient</c> registration: Microsoft.Extensions.Http.Resilience
/// (<c>AddStandardResilienceHandler</c> with its options lambda, <c>.Configure(...)</c> or a configuration section; <c>AddResilienceHandler</c>
/// with AddRetry / AddTimeout / AddCircuitBreaker / AddHedging / AddFallback in their order), Polly v7 (<c>AddPolicyHandler</c>,
/// <c>AddTransientHttpErrorPolicy</c>, WaitAndRetry, CircuitBreaker, Timeout, Wrap) and HttpClient.Timeout. Values read from options classes are
/// resolved per environment (appsettings.json, then appsettings.{Environment}.json, then the property's initializer). The called service is
/// matched by the base address configuration key or host. The standard handler's defaults are never guessed: they are gaps. Production
/// environments are left out (counted). Pure: no I/O; never fails the import.
/// </summary>
public static partial class HttpResilienceSourceAnalyzer
{
    public static HttpResilienceEvidence? Analyze(IqrSourceArchiveReader.Workspace workspace)
    {
        try { return Analyze(workspace.Files, workspace.ConfigurationFiles ?? []); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException or RegexMatchTimeoutException or IndexOutOfRangeException or OverflowException) { return null; }
    }

    // ── Model while parsing ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>An expression from the source, evaluated per environment later.</summary>
    private sealed record Expr(string Text, Code File, int Index);

    private enum StrategyKind { Retry, Timeout, CircuitBreaker, Hedging, Fallback }

    /// <summary>One strategy of a pipeline, outer first. Props are the option assignments («MaxRetryAttempts» → expr).</summary>
    private sealed record Strategy(StrategyKind Kind, Dictionary<string, Expr> Props, ResilienceEvidence Evidence, string? Note = null, bool RateLimitOnly = false,
        List<TimeSpanSeq>? Sequence = null);

    /// <summary>Polly v7 sleep durations that follow a rule: base^attempt in a unit, a constant, or an explicit list.</summary>
    private sealed record TimeSpanSeq(string Kind, double Base, string Unit, List<Expr>? Items = null);

    private sealed record Code(string Path, string Text, string Raw, string Service);

    private sealed class Registration
    {
        public required Code File { get; init; }
        public required int Index { get; init; }
        public required string Name { get; init; }
        public required string? NameExpression { get; init; }
        public required bool Typed { get; init; }
        public string? ConfigureBody { get; set; }
        public bool StandardHandler { get; set; }
        public Expr? StandardSection { get; set; }
        public Dictionary<string, Expr> Standard { get; } = new(StringComparer.Ordinal);
        public List<Strategy> Strategies { get; } = [];
        public List<ResilienceEvidence> Evidence { get; } = [];
        public List<string> Notes { get; } = [];
        public Expr? ClientTimeout { get; set; }
        public Expr? BaseAddress { get; set; }
        public bool Hedging { get; set; }
    }

    // ── Entry ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static HttpResilienceEvidence? Analyze(IReadOnlyList<SourceFile> files, IReadOnlyList<SourceFile> configuration)
    {
        var projects = files.Where(f => f.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && !IsTest(f.Path)).Select(f => Norm(f.Path)).ToList();
        var serviceOf = ServiceResolver(projects);
        var code = files.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !IsTest(f.Path))
            .Select(f => new Code(Norm(f.Path), Strip(f.Content), f.Content, serviceOf(Norm(f.Path)))).ToList();
        if (!code.Any(c => c.Text.Contains("AddHttpClient", StringComparison.Ordinal))) return null;

        var config = Configuration(configuration.Where(f => !IsTest(f.Path)).ToList(), serviceOf, out var productionHidden);
        var environments = config.Values.SelectMany(c => c.Overlays.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(ResilienceOverviewBuilder.Order).ThenBy(e => e, StringComparer.OrdinalIgnoreCase).Append(ResilienceText.Default).ToList();
        var services = code.Select(c => c.Service).Concat(projects.Select(serviceOf)).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        var limitations = new List<string>();

        var registrations = new List<Registration>();
        foreach (var file in code) registrations.AddRange(Registrations(file, code));
        var unresolved = registrations.Count(r => r.Name.Length == 0);
        if (unresolved > 0) limitations.Add($"{unresolved} HttpClient registration{(unresolved == 1 ? "" : "s")} use a name BirkNext could not resolve; shown by the expression.");
        foreach (var other in code.Where(c => Regex.IsMatch(c.Text, @"\bAddResiliencePipeline\s*(<[^>]*>)?\s*\(")).Select(c => c.Path).Take(5))
            limitations.Add($"{other}: AddResiliencePipeline (outside HttpClient) is not part of the HTTP layer and is not read.");
        var direct = code.Count(c => Regex.IsMatch(c.Text, @"\bnew\s+HttpClient\s*\("));
        if (direct > 0) limitations.Add($"{direct} file{(direct == 1 ? "" : "s")} create an HttpClient directly (new HttpClient()); those calls are not read.");

        var facts = new List<ResilienceFact>();
        foreach (var r in registrations)
        {
            var methods = Methods(r, code, out var idempotency);
            var cfg = config.GetValueOrDefault(r.File.Service) ?? ServiceConfig.Empty;
            foreach (var env in environments)
                facts.Add(Fact(r, env, cfg, code, services, methods, idempotency));
        }
        return new HttpResilienceEvidence { Services = services, Environments = environments, Facts = facts, ProductionHidden = productionHidden, Limitations = limitations };
    }

    // ── Registrations ─────────────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly Regex AddHttpClientRx = new(@"\bAddHttpClient\s*(?:<(?<g>[^<>()]*(?:<[^<>()]*>)?[^<>()]*)>)?\s*\(", RegexOptions.Compiled);

    private static IEnumerable<Registration> Registrations(Code file, IReadOnlyList<Code> code)
    {
        foreach (Match m in AddHttpClientRx.Matches(file.Text))
        {
            // The method's own declaration («static IHttpClientBuilder AddHttpClient(this …») is not a registration.
            var before = file.Text[Math.Max(0, m.Index - 60)..m.Index];
            if (Regex.IsMatch(before, @"(IHttpClientBuilder|IServiceCollection|void)\s+$")) continue;
            var open = m.Index + m.Length - 1;
            var close = Close(file.Text, open);
            if (close < 0) continue;
            var args = Args(file.Text[(open + 1)..close]);
            var generic = m.Groups["g"].Success ? m.Groups["g"].Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList() : [];
            string name; string? expression = null; var typed = false;
            var nameArg = args.FirstOrDefault(a => !a.Contains("=>", StringComparison.Ordinal));
            if (generic.Count > 0 && (nameArg is null || args.Count == 0)) { name = Simple(generic[^1]); typed = true; }
            else if (nameArg is { } a)
            {
                expression = a.Trim();
                name = Literal(expression) ?? ResolveString(expression, file, Scoped(code, file.Service), m.Index) ?? "";
                if (generic.Count > 0 && name.Length == 0) { name = Simple(generic[^1]); typed = true; }
            }
            else continue; // AddHttpClient(): the default client, no name, nothing to map.

            var r = new Registration { File = file, Index = m.Index, Name = name, NameExpression = name.Length == 0 ? expression : null, Typed = typed };
            r.Evidence.Add(new(file.Path, LineOf(file.Text, m.Index), typed ? $"AddHttpClient<{string.Join(", ", generic)}>" : $"AddHttpClient({expression})"));
            r.ConfigureBody = args.FirstOrDefault(x => x.Contains("=>", StringComparison.Ordinal));
            if (r.ConfigureBody is { } body) ReadClientSettings(r, body, file, file.Text.IndexOf(body, open, StringComparison.Ordinal));

            // The fluent chain after the call, then statements on a variable that holds the builder.
            var calls = Chain(file.Text, close + 1);
            var statementStart = file.Text.LastIndexOfAny([';', '{', '}'], Math.Max(0, m.Index - 1)) + 1;
            if (Regex.Match(file.Text[statementStart..m.Index], @"^\s*(?:var|IHttpClientBuilder)\s+(\w+)\s*=") is { Success: true } assigned)
            {
                var variable = assigned.Groups[1].Value;
                foreach (Match use in Regex.Matches(file.Text[close..], $@"\b{Regex.Escape(variable)}(?=\s*\.\s*\w+\s*(?:<[^>]*>)?\s*\()"))
                    calls.AddRange(Chain(file.Text, close + use.Index + use.Length));
            }
            Apply(r, calls, file, code, 0);
            yield return r;
        }
    }

    private sealed record Call(string Name, string Args, int Index);

    /// <summary>«.Method(args).Other(args)…» starting at <paramref name="at"/> (whitespace allowed between).</summary>
    private static List<Call> Chain(string text, int at)
    {
        var list = new List<Call>();
        var i = at;
        while (true)
        {
            var m = Regex.Match(text[i..Math.Min(text.Length, i + 400)], @"^\s*\.\s*(\w+)\s*(?:<[^<>()]*(?:<[^<>()]*>)?[^<>()]*>)?\s*\(");
            if (!m.Success) break;
            var open = i + m.Length - 1;
            var close = Close(text, open);
            if (close < 0) break;
            list.Add(new(m.Groups[1].Value, text[(open + 1)..close], i + m.Index));
            i = close + 1;
        }
        return list;
    }

    private static void Apply(Registration r, List<Call> calls, Code file, IReadOnlyList<Code> code, int depth)
    {
        foreach (var call in calls)
        {
            var line = LineOf(file.Text, call.Index);
            switch (call.Name)
            {
                case "AddStandardResilienceHandler" or "AddStandardHedgingHandler":
                    r.StandardHandler = true;
                    r.Hedging |= call.Name == "AddStandardHedgingHandler";
                    r.Evidence.Add(new(file.Path, line, call.Name + (call.Args.Trim().Length == 0 ? "()" : "(…)")));
                    if (call.Args.Contains("=>", StringComparison.Ordinal)) ReadStandard(r, call.Args, file, call.Index);
                    else if (call.Args.Trim().Length > 0) r.StandardSection = new(call.Args.Trim(), file, call.Index);
                    break;
                case "Configure" when r.StandardHandler:
                    ReadStandard(r, call.Args, file, call.Index);
                    break;
                case "AddResilienceHandler":
                    r.Evidence.Add(new(file.Path, line, $"AddResilienceHandler({Args(call.Args).FirstOrDefault()?.Trim()})"));
                    ReadPipeline(r, call.Args, file, call.Index);
                    break;
                case "AddPolicyHandler" or "AddTransientHttpErrorPolicy":
                    r.Evidence.Add(new(file.Path, line, call.Name + "(…)"));
                    ReadPolly(r, call.Args, file, code, call.Index, 0);
                    break;
                case "AddPolicyHandlerFromRegistry":
                    r.Evidence.Add(new(file.Path, line, call.Name + "(…)"));
                    r.Notes.Add("A Polly policy from a registry is used; its settings are not read.");
                    break;
                case "ConfigureHttpClient":
                    ReadClientSettings(r, call.Args, file, call.Index);
                    break;
                default:
                    // A project's own extension method on IHttpClientBuilder (AddBirkResiliencePipeline()): read its body once.
                    if (depth < 2 && Extension(call.Name, code) is { } ext)
                    {
                        r.Evidence.Add(new(file.Path, line, call.Name + "()"));
                        var inner = new List<Call>();
                        foreach (Match use in Regex.Matches(ext.Body, $@"\b{Regex.Escape(ext.Parameter)}(?=\s*\.\s*\w+\s*(?:<[^>]*>)?\s*\()"))
                            inner.AddRange(Chain(ext.File.Text, ext.BodyStart + use.Index + use.Length));
                        Apply(r, inner, ext.File, code, depth + 1);
                    }
                    break;
            }
        }
    }

    private sealed record ExtensionMethod(Code File, string Parameter, string Body, int BodyStart);

    private static ExtensionMethod? Extension(string name, IReadOnlyList<Code> code)
    {
        foreach (var file in code)
        {
            var m = Regex.Match(file.Text, $@"static\s+IHttpClientBuilder\s+{Regex.Escape(name)}\s*\(\s*this\s+IHttpClientBuilder\s+(\w+)[^)]*\)\s*(\{{|=>)");
            if (!m.Success) continue;
            var start = m.Index + m.Length - (m.Groups[2].Value == "{" ? 1 : 2);
            var end = m.Groups[2].Value == "{" ? Close(file.Text, start) : file.Text.IndexOf(';', start);
            if (end < 0) continue;
            return new(file, m.Groups[1].Value, file.Text[start..end], start);
        }
        return null;
    }

    // ── Settings readers ──────────────────────────────────────────────────────────────────────────────────────────────────

    private static void ReadClientSettings(Registration r, string body, Code file, int at)
    {
        at = Math.Max(0, at);
        foreach (Match m in Regex.Matches(body, @"\b(?<owner>\w+)\s*\.\s*Timeout\s*=\s*(?<v>[^;,}]+)"))
        {
            if (m.Groups["owner"].Value is "AttemptTimeout" or "TotalRequestTimeout" or "Endpoint" or "Hedging") continue;
            r.ClientTimeout = new(m.Groups["v"].Value.Trim(), file, at + m.Index);
            r.Evidence.Add(new(file.Path, LineOf(file.Text, at + m.Index), $"HttpClient.Timeout = {m.Groups["v"].Value.Trim()}"));
        }
        if (Regex.Match(body, @"BaseAddress\s*=\s*new\s+Uri\s*\(") is { Success: true } b)
        {
            var open = b.Index + b.Length - 1;
            var close = Close(body, open);
            if (close > 0) r.BaseAddress = new(body[(open + 1)..close].Trim(), file, at + b.Index);
        }
    }

    private static readonly Regex StandardAssignment = new(@"\b\w+\s*\.\s*(Retry|AttemptTimeout|TotalRequestTimeout|CircuitBreaker|Hedging|Endpoint\s*\.\s*Timeout)\s*\.\s*(\w+)\s*=\s*([^;]+);", RegexOptions.Compiled);

    private static void ReadStandard(Registration r, string lambda, Code file, int at)
    {
        // An expression-bodied lambda («o => o.Retry.MaxRetryAttempts = 2») has no closing semicolon: add one.
        foreach (Match m in StandardAssignment.Matches(lambda.TrimEnd() + ";"))
        {
            var key = $"{Regex.Replace(m.Groups[1].Value, @"\s", "")}.{m.Groups[2].Value}";
            if (m.Groups[2].Value == "ShouldHandle") { r.Notes.Add("The standard handler's retry decides itself which answers to retry (ShouldHandle)."); continue; }
            r.Standard[key] = new(m.Groups[3].Value.Trim(), file, at + m.Index);
        }
    }

    private static void ReadPipeline(Registration r, string args, Code file, int at)
    {
        var lambda = Args(args).FirstOrDefault(a => a.Contains("=>", StringComparison.Ordinal)) ?? args;
        var offset = args.IndexOf(lambda, StringComparison.Ordinal);
        foreach (Match m in Regex.Matches(lambda, @"\.\s*(AddRetry|AddTimeout|AddCircuitBreaker|AddHedging|AddFallback)\s*(?:<[^>]*>)?\s*\("))
        {
            var open = m.Index + m.Length - 1;
            var close = Close(lambda, open);
            if (close < 0) continue;
            var inner = lambda[(open + 1)..close];
            var index = at + Math.Max(0, offset) + m.Index;
            var evidence = new ResilienceEvidence(file.Path, LineOf(file.Text, Math.Min(index, file.Text.Length - 1)), m.Groups[1].Value);
            var props = Initializer(inner, file, index);
            switch (m.Groups[1].Value)
            {
                case "AddRetry":
                    var should = Regex.Match(inner, @"ShouldHandle\s*=").Success ? inner : "";
                    var only429 = should.Length > 0 && Regex.IsMatch(should, @"TooManyRequests|\b429\b") && !Regex.IsMatch(should, @">=\s*500|\bException\b|Transient|IsSuccessStatusCode|5\d\d");
                    r.Strategies.Add(new(StrategyKind.Retry, props, evidence, should.Length > 0 && !only429 ? "custom ShouldHandle" : null, only429));
                    break;
                case "AddTimeout":
                    if (props.Count == 0) props["Timeout"] = new(inner.Trim(), file, index);
                    r.Strategies.Add(new(StrategyKind.Timeout, props, evidence));
                    break;
                case "AddCircuitBreaker": r.Strategies.Add(new(StrategyKind.CircuitBreaker, props, evidence)); break;
                case "AddHedging": r.Hedging = true; r.Strategies.Add(new(StrategyKind.Hedging, props, evidence)); break;
                default: r.Strategies.Add(new(StrategyKind.Fallback, props, evidence)); break;
            }
        }
    }

    /// <summary>«new X { A = 1, B = y }» or «new() { … }» → A, B; nothing when the argument is not an initializer.</summary>
    private static Dictionary<string, Expr> Initializer(string text, Code file, int at)
    {
        var result = new Dictionary<string, Expr>(StringComparer.Ordinal);
        var brace = text.IndexOf('{');
        if (brace < 0 || !Regex.IsMatch(text[..brace], @"^\s*new\b")) return result;
        var close = Close(text, brace);
        if (close < 0) return result;
        foreach (var part in Args(text[(brace + 1)..close]))
            if (Regex.Match(part, @"^\s*(\w+)\s*=\s*(.+)$", RegexOptions.Singleline) is { Success: true } a)
                result[a.Groups[1].Value] = new(a.Groups[2].Value.Trim(), file, at);
        return result;
    }

    // ── Polly v7 ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static void ReadPolly(Registration r, string expression, Code file, IReadOnlyList<Code> code, int at, int depth)
    {
        var text = expression;
        // A policy held in a field or variable, or returned by a method: read its definition (same file first, then the service).
        var id = Regex.Match(text.Trim(), @"^(?:\(\s*\w+\s*,\s*\w+\s*\)\s*=>\s*)?(\w+)\s*(\(\s*\))?$");
        if (id.Success && depth < 3)
        {
            var name = id.Groups[1].Value;
            foreach (var f in new[] { file }.Concat(code.Where(c => c.Service == file.Service && c != file)))
            {
                var def = Regex.Match(f.Text, $@"\b{Regex.Escape(name)}\s*\([^()]*\)\s*(=>|\{{)");
                if (def.Success)
                {
                    var start = def.Index + def.Length - (def.Groups[1].Value == "{" ? 1 : 0);
                    var end = def.Groups[1].Value == "{" ? Close(f.Text, start - 0) : f.Text.IndexOf(';', start);
                    if (def.Groups[1].Value == "{") start = def.Index + def.Length - 1;
                    if (end > start) { ReadPolly(r, f.Text[start..end], f, code, start, depth + 1); return; }
                }
                var field = Regex.Match(f.Text, $@"\b{Regex.Escape(name)}\s*=\s*([^;]+);");
                if (field.Success) { ReadPolly(r, field.Groups[1].Value, f, code, field.Index, depth + 1); return; }
            }
        }
        if (Regex.IsMatch(text, @"request\s*\.\s*Method|HttpMethod\.(Get|Post)"))
            r.Notes.Add("The Polly policy is chosen per request (for example by HTTP method).");

        foreach (Match m in Regex.Matches(text, @"\b(WaitAndRetryAsync|WaitAndRetry|RetryAsync|Retry|RetryForeverAsync|WaitAndRetryForeverAsync|CircuitBreakerAsync|AdvancedCircuitBreakerAsync|TimeoutAsync|FallbackAsync)\s*(?:<[^>]*>)?\s*\("))
        {
            var open = m.Index + m.Length - 1;
            var close = Close(text, open);
            if (close < 0) continue;
            var args = Args(text[(open + 1)..close]).Select(a => a.Trim()).ToList();
            var index = Math.Min(file.Text.Length - 1, Math.Max(0, at + m.Index));
            var evidence = new ResilienceEvidence(file.Path, LineOf(file.Text, index), m.Groups[1].Value);
            Expr E(string s) => new(s, file, index);
            switch (m.Groups[1].Value)
            {
                case "WaitAndRetryAsync" or "WaitAndRetry":
                {
                    var props = new Dictionary<string, Expr>(StringComparer.Ordinal);
                    List<TimeSpanSeq>? seq = null;
                    if (args.Count > 0 && Regex.IsMatch(args[0], @"^(new\b|\[)|Backoff\.") )
                    {
                        var backoff = Regex.Match(args[0], @"Backoff\.(\w+)\s*\((.*)\)", RegexOptions.Singleline);
                        if (backoff.Success)
                        {
                            var bargs = Args(backoff.Groups[2].Value).Select(x => x.Trim()).ToList();
                            var count = bargs.FirstOrDefault(x => x.StartsWith("retryCount", StringComparison.Ordinal))?.Split(':').Last().Trim() ?? bargs.ElementAtOrDefault(1);
                            if (count is not null) props["MaxRetryAttempts"] = E(count);
                            props["Delay"] = E(bargs.ElementAtOrDefault(0) ?? "");
                            props["BackoffType"] = E(backoff.Groups[1].Value.Contains("Linear") ? "DelayBackoffType.Linear" : backoff.Groups[1].Value.Contains("Constant") ? "DelayBackoffType.Constant" : "DelayBackoffType.Exponential");
                            if (backoff.Groups[1].Value.Contains("Jitter", StringComparison.Ordinal)) props["UseJitter"] = E("true");
                        }
                        else
                        {
                            var items = Regex.Matches(args[0], @"TimeSpan\.From\w+\s*\([^()]*\)").Select(x => E(x.Value)).ToList();
                            props["MaxRetryAttempts"] = E(items.Count.ToString(CultureInfo.InvariantCulture));
                            seq = [new("Explicit", 0, "", items)];
                        }
                    }
                    else
                    {
                        if (args.Count > 0) props["MaxRetryAttempts"] = E(args[0]);
                        var provider = args.ElementAtOrDefault(1) ?? "";
                        var pow = Regex.Match(provider, @"TimeSpan\.From(Seconds|Milliseconds|Minutes)\s*\(\s*Math\.Pow\(\s*([\d.]+)\s*,\s*\w+\s*\)\s*\)");
                        var constant = Regex.Match(provider, @"^[\w\s(),]*=>\s*(TimeSpan\.From\w+\s*\([^()]*\))\s*$");
                        if (pow.Success) seq = [new("Power", double.Parse(pow.Groups[2].Value, CultureInfo.InvariantCulture), pow.Groups[1].Value)];
                        else if (constant.Success) { props["Delay"] = E(constant.Groups[1].Value); props["BackoffType"] = E("DelayBackoffType.Constant"); }
                        else if (provider.Length > 0) props["DelayGenerator"] = E(provider);
                        else { props["Delay"] = E("TimeSpan.Zero"); props["BackoffType"] = E("DelayBackoffType.Constant"); }
                    }
                    r.Strategies.Add(new(StrategyKind.Retry, props, evidence, Sequence: seq));
                    break;
                }
                case "RetryAsync" or "Retry":
                    r.Strategies.Add(new(StrategyKind.Retry, new(StringComparer.Ordinal)
                    {
                        ["MaxRetryAttempts"] = E(args.FirstOrDefault(a => !a.Contains("=>", StringComparison.Ordinal)) ?? "1"),
                        ["Delay"] = E("TimeSpan.Zero"), ["BackoffType"] = E("DelayBackoffType.Constant"),
                    }, evidence));
                    break;
                case "RetryForeverAsync" or "WaitAndRetryForeverAsync":
                    r.Strategies.Add(new(StrategyKind.Retry, new(StringComparer.Ordinal) { ["MaxRetryAttempts"] = E("forever") }, evidence, "retries forever"));
                    break;
                case "CircuitBreakerAsync":
                    r.Strategies.Add(new(StrategyKind.CircuitBreaker, new(StringComparer.Ordinal)
                    {
                        ["ConsecutiveFailures"] = E(args.ElementAtOrDefault(0) ?? ""), ["BreakDuration"] = E(args.ElementAtOrDefault(1) ?? ""),
                    }, evidence));
                    break;
                case "AdvancedCircuitBreakerAsync":
                    r.Strategies.Add(new(StrategyKind.CircuitBreaker, new(StringComparer.Ordinal)
                    {
                        ["FailureRatio"] = E(args.ElementAtOrDefault(0) ?? ""), ["SamplingDuration"] = E(args.ElementAtOrDefault(1) ?? ""),
                        ["MinimumThroughput"] = E(args.ElementAtOrDefault(2) ?? ""), ["BreakDuration"] = E(args.ElementAtOrDefault(3) ?? ""),
                    }, evidence));
                    break;
                case "TimeoutAsync":
                {
                    var arg = args.FirstOrDefault(a => !a.Contains("=>", StringComparison.Ordinal) && !a.Contains("TimeoutStrategy", StringComparison.Ordinal)) ?? "";
                    // Polly v7: an int is seconds.
                    if (Regex.IsMatch(arg, @"^\d+$")) arg = $"TimeSpan.FromSeconds({arg})";
                    r.Strategies.Add(new(StrategyKind.Timeout, new(StringComparer.Ordinal) { ["Timeout"] = E(arg) }, evidence));
                    break;
                }
                default:
                    r.Strategies.Add(new(StrategyKind.Fallback, new(StringComparer.Ordinal), evidence));
                    break;
            }
        }
    }

    // ── One fact per environment ──────────────────────────────────────────────────────────────────────────────────────────

    private static ResilienceFact Fact(Registration r, string env, ServiceConfig cfg, IReadOnlyList<Code> code, IReadOnlyList<string> services,
        IReadOnlyList<string> methods, bool idempotency)
    {
        var gaps = new List<ResilienceGap>();
        var notes = new List<string>(r.Notes);
        var evidence = new List<ResilienceEvidence>(r.Evidence);
        var ctx = new Ctx(env, cfg, Scoped(code, r.File.Service), evidence);

        TimeSpan? attempt = null, total = null, client = null;
        int? retries = null;
        ResilienceBackoff? backoff = null;
        ResilienceCircuitBreaker? breaker = null;
        ResilienceHedging? hedging = null;
        string? fallback = null;

        if (r.ClientTimeout is { } ct)
        {
            var v = Time(ct, ctx);
            if (v.Value is { } t && t != System.Threading.Timeout.InfiniteTimeSpan) client = t;
            else if (v.Value is null) notes.Add($"HttpClient.Timeout = {ct.Text}: {v.Gap}");
            else notes.Add("HttpClient.Timeout is infinite.");
        }

        if (r.StandardHandler)
        {
            // AddStandardResilienceHandler(section): the options come from configuration.
            if (r.StandardSection is { } sec && Section(sec, ctx) is { } section)
                foreach (var (key, path) in new[] { ("Retry.MaxRetryAttempts", "Retry:MaxRetryAttempts"), ("Retry.Delay", "Retry:Delay"), ("Retry.BackoffType", "Retry:BackoffType"),
                             ("Retry.UseJitter", "Retry:UseJitter"), ("Retry.MaxDelay", "Retry:MaxDelay"), ("AttemptTimeout.Timeout", "AttemptTimeout:Timeout"),
                             ("TotalRequestTimeout.Timeout", "TotalRequestTimeout:Timeout"), ("CircuitBreaker.FailureRatio", "CircuitBreaker:FailureRatio"),
                             ("CircuitBreaker.MinimumThroughput", "CircuitBreaker:MinimumThroughput"), ("CircuitBreaker.SamplingDuration", "CircuitBreaker:SamplingDuration"),
                             ("CircuitBreaker.BreakDuration", "CircuitBreaker:BreakDuration") })
                    if (!r.Standard.ContainsKey(key) && cfg.Get(env, $"{section}:{path}") is not null)
                        r.Standard[key] = new($"configuration[\"{section}:{path}\"]", sec.File, sec.Index);

            Expr? S(string key) => r.Standard.GetValueOrDefault(key);

            if (S("Retry.MaxRetryAttempts") is { } mr) { var v = Int(mr, ctx); retries = v.Value; if (v.Value is null) gaps.Add(new(ResilienceAspect.Retries, v.Gap!)); }
            else gaps.Add(new(ResilienceAspect.Retries, ResilienceText.StandardDefaults));
            backoff = Backoff(S("Retry.BackoffType"), S("Retry.Delay"), S("Retry.MaxDelay"), S("Retry.UseJitter"), ctx, gaps, ResilienceText.StandardDefaults);
            if (S("AttemptTimeout.Timeout") is { } at) { var v = Time(at, ctx); attempt = v.Value; if (v.Value is null) gaps.Add(new(ResilienceAspect.AttemptTimeout, v.Gap!)); }
            else gaps.Add(new(ResilienceAspect.AttemptTimeout, ResilienceText.StandardDefaults));
            if (S("TotalRequestTimeout.Timeout") is { } tt) { var v = Time(tt, ctx); total = v.Value; if (v.Value is null) gaps.Add(new(ResilienceAspect.TotalTimeout, v.Gap!)); }
            else gaps.Add(new(ResilienceAspect.TotalTimeout, ResilienceText.StandardDefaults));
            var cbKeys = new[] { "CircuitBreaker.FailureRatio", "CircuitBreaker.MinimumThroughput", "CircuitBreaker.SamplingDuration", "CircuitBreaker.BreakDuration" };
            if (cbKeys.Any(k => S(k) is not null))
                breaker = new(Dbl(S(cbKeys[0]), ctx), Int(S(cbKeys[1]), ctx).Value, Time(S(cbKeys[2]), ctx).Value, Time(S(cbKeys[3]), ctx).Value);
            else gaps.Add(new(ResilienceAspect.CircuitBreaker, ResilienceText.StandardDefaults));
            if (r.Hedging)
            {
                hedging = new(Int(S("Hedging.MaxHedgedAttempts"), ctx).Value, Time(S("Hedging.Delay"), ctx).Value);
                if (hedging.MaxHedgedAttempts is null) gaps.Add(new(ResilienceAspect.Hedging, ResilienceText.StandardDefaults));
            }
        }

        // A pipeline (AddResilienceHandler / Polly v7), outer first: a timeout before the first retry covers the whole call, after it one try.
        var seenRetry = false;
        foreach (var s in r.Strategies)
        {
            switch (s.Kind)
            {
                case StrategyKind.Retry when s.RateLimitOnly:
                {
                    var n = Int(s.Props.GetValueOrDefault("MaxRetryAttempts"), ctx).Value;
                    notes.Add($"A separate retry for 429 (Too Many Requests) only{(n is { } x ? $": {x}×" : "")}; it is not counted for a slow or down service.");
                    break;
                }
                case StrategyKind.Retry:
                {
                    if (seenRetry) { notes.Add("A second retry strategy is configured; only the first is counted."); break; }
                    seenRetry = true;
                    if (s.Note == "retries forever") { gaps.Add(new(ResilienceAspect.Retries, "retries forever")); break; }
                    if (s.Props.GetValueOrDefault("MaxRetryAttempts") is { } mr) { var v = Int(mr, ctx); retries = v.Value; if (v.Value is null) gaps.Add(new(ResilienceAspect.Retries, v.Gap!)); }
                    else gaps.Add(new(ResilienceAspect.Retries, "not set (Polly's default, not shown)"));
                    if (s.Sequence is { Count: > 0 } seq) backoff = Sequence(seq[0], retries, ctx);
                    else if (s.Props.ContainsKey("DelayGenerator")) gaps.Add(new(ResilienceAspect.Backoff, "a custom delay rule"));
                    else backoff = Backoff(s.Props.GetValueOrDefault("BackoffType"), s.Props.GetValueOrDefault("Delay"), s.Props.GetValueOrDefault("MaxDelay"),
                        s.Props.GetValueOrDefault("UseJitter"), ctx, gaps, "not set (Polly's default, not shown)");
                    if (s.Note is { } note) notes.Add(note == "custom ShouldHandle" ? "The retry decides itself which answers to retry (ShouldHandle)." : note);
                    break;
                }
                case StrategyKind.Timeout:
                {
                    var v = Time(s.Props.GetValueOrDefault("Timeout"), ctx);
                    var aspect = seenRetry ? ResilienceAspect.AttemptTimeout : ResilienceAspect.TotalTimeout;
                    if (v.Value is { } t) { if (seenRetry) attempt = t; else total = t; }
                    else gaps.Add(new(aspect, v.Gap!));
                    break;
                }
                case StrategyKind.CircuitBreaker:
                    breaker = new(Dbl(s.Props.GetValueOrDefault("FailureRatio"), ctx), Int(s.Props.GetValueOrDefault("MinimumThroughput"), ctx).Value,
                        Time(s.Props.GetValueOrDefault("SamplingDuration"), ctx).Value, Time(s.Props.GetValueOrDefault("BreakDuration"), ctx).Value,
                        Int(s.Props.GetValueOrDefault("ConsecutiveFailures"), ctx).Value);
                    break;
                case StrategyKind.Hedging:
                    hedging = new(Int(s.Props.GetValueOrDefault("MaxHedgedAttempts"), ctx).Value, Time(s.Props.GetValueOrDefault("Delay"), ctx).Value);
                    break;
                case StrategyKind.Fallback:
                    fallback = "a fallback is configured (Polly)";
                    break;
            }
        }

        // The base address: configuration key and value in this environment, then the service it points at.
        var (addressKey, address) = Address(r, ctx);
        var target = MapService(r.Name.Length > 0 ? r.Name : r.NameExpression ?? "", addressKey, address, services, r.File.Service);
        var display = target ?? (r.Name.Length > 0 ? r.Name : r.NameExpression ?? "HttpClient");
        return new ResilienceFact
        {
            Layer = ResilienceLayer.Http,
            Service = r.File.Service,
            Dependency = display,
            DependencyService = target,
            Mechanism = $"HttpClient «{(r.Name.Length > 0 ? r.Name : r.NameExpression)}»",
            Environment = env,
            AddressKey = addressKey,
            Address = address is { } a && !BirkNext.SourceDomains.InfrastructureProduction.Marked(a) ? a : null,
            AttemptTimeout = attempt,
            TotalTimeout = total,
            ClientTimeout = client,
            Retries = retries,
            Backoff = backoff,
            CircuitBreaker = breaker,
            Hedging = hedging,
            Fallback = fallback,
            StandardHandler = r.StandardHandler,
            Gaps = gaps.DistinctBy(g => g.Aspect).ToList(),
            Methods = methods,
            IdempotencyKey = idempotency,
            Notes = notes.Distinct().ToList(),
            Evidence = evidence.DistinctBy(e => e.Text + e.Fact).ToList(),
        };
    }

    private static ResilienceBackoff? Backoff(Expr? type, Expr? delay, Expr? max, Expr? jitter, Ctx ctx, List<ResilienceGap> gaps, string missing)
    {
        ResilienceBackoffKind? kind = type is null ? null : Enum(type.Text) switch
        {
            "Exponential" => ResilienceBackoffKind.Exponential,
            "Linear" => ResilienceBackoffKind.Linear,
            "Constant" => ResilienceBackoffKind.Constant,
            _ => null,
        };
        var d = Time(delay, ctx);
        if (type is null || kind is null || d.Value is null)
            gaps.Add(new(ResilienceAspect.Backoff, type is null || delay is null ? missing : kind is null ? $"backoff type {type.Text} not read" : d.Gap!));
        if (type is null && delay is null) return null;
        return new(kind, d.Value, Time(max, ctx).Value, Bool(jitter, ctx));
    }

    private static ResilienceBackoff? Sequence(TimeSpanSeq seq, int? retries, Ctx ctx)
    {
        if (seq.Kind == "Explicit") return new(ResilienceBackoffKind.Explicit, null, Delays: [.. (seq.Items ?? []).Select(i => Time(i, ctx).Value ?? TimeSpan.Zero)]);
        if (retries is not { } n) return new(ResilienceBackoffKind.Explicit, null);
        TimeSpan Unit(double v) => seq.Unit switch { "Milliseconds" => TimeSpan.FromMilliseconds(v), "Minutes" => TimeSpan.FromMinutes(v), _ => TimeSpan.FromSeconds(v) };
        return new(ResilienceBackoffKind.Explicit, null, Delays: [.. Enumerable.Range(1, Math.Min(n, 20)).Select(i => Unit(Math.Pow(seq.Base, i)))]);
    }

    // ── Evaluation ────────────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Ctx(string Environment, ServiceConfig Config, IReadOnlyList<Code> Code, List<ResilienceEvidence> Evidence);

    /// <summary>The same service's files first: several services may each have their own «ResilienceOptions».</summary>
    private static IReadOnlyList<Code> Scoped(IReadOnlyList<Code> code, string service) =>
        [.. code.Where(c => c.Service == service), .. code.Where(c => c.Service != service)];

    private sealed record Val<T>(T? Value, string? Gap) where T : struct;

    private static Val<int> Int(Expr? e, Ctx ctx)
    {
        if (e is null) return new(null, "not set");
        var text = Evaluate(e, ctx, out var gap);
        return text is not null && int.TryParse(text.TrimEnd('L', 'l'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? new(v, null) : new(null, gap ?? $"{e.Text} not read");
    }

    private static double? Dbl(Expr? e, Ctx ctx)
    {
        if (e is null) return null;
        var text = Evaluate(e, ctx, out _);
        return text is not null && double.TryParse(text.TrimEnd('d', 'D', 'f', 'F', 'm', 'M'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static bool? Bool(Expr? e, Ctx ctx) => e is null ? null : Evaluate(e, ctx, out _) is { } t && bool.TryParse(t, out var b) ? b : null;

    private static Val<TimeSpan> Time(Expr? e, Ctx ctx)
    {
        if (e is null) return new(null, "not set");
        var text = e.Text.Trim();
        if (text is "TimeSpan.Zero") return new(TimeSpan.Zero, null);
        if (text.Contains("InfiniteTimeSpan", StringComparison.Ordinal)) return new(System.Threading.Timeout.InfiniteTimeSpan, null);
        var from = Regex.Match(text, @"^TimeSpan\.From(Milliseconds|Seconds|Minutes|Hours)\s*\((.+)\)$", RegexOptions.Singleline);
        if (from.Success)
        {
            var inner = Evaluate(e with { Text = from.Groups[2].Value }, ctx, out var gap);
            if (inner is null || !double.TryParse(inner.TrimEnd('d', 'D', 'L', 'f'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return new(null, gap ?? $"{text} not read");
            return new(from.Groups[1].Value switch
            {
                "Milliseconds" => TimeSpan.FromMilliseconds(n), "Minutes" => TimeSpan.FromMinutes(n), "Hours" => TimeSpan.FromHours(n), _ => TimeSpan.FromSeconds(n),
            }, null);
        }
        var ctor = Regex.Match(text, @"^new\s+TimeSpan\s*\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)$");
        if (ctor.Success) return new(new TimeSpan(int.Parse(ctor.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(ctor.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(ctor.Groups[3].Value, CultureInfo.InvariantCulture)), null);
        var value = Evaluate(e, ctx, out var g);
        if (value is null) return new(null, g ?? $"{text} not read");
        if (TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var ts) && value.Contains(':')) return new(ts, null);
        if (value.StartsWith("TimeSpan.", StringComparison.Ordinal) && value != text) return Time(e with { Text = value }, ctx);
        return new(null, $"{text} not read as a time");
    }

    /// <summary>A literal, a constant, configuration or an options property, as text; null with the reason when it can't be read.</summary>
    private static string? Evaluate(Expr e, Ctx ctx, out string? gap, int depth = 0)
    {
        gap = null;
        var text = e.Text.Trim();
        if (depth > 4) { gap = $"{text} not read"; return null; }
        if (Regex.IsMatch(text, @"^-?\d+(\.\d+)?[dDfFmMlL]?$") || text is "true" or "false") return text;
        if (text.StartsWith("TimeSpan.", StringComparison.Ordinal) || text.StartsWith("new TimeSpan", StringComparison.Ordinal)) return text;
        if (Literal(text) is { } literal) return literal;
        if (text.StartsWith("DelayBackoffType.", StringComparison.Ordinal)) return text;
        // configuration["A:B"] / configuration.GetValue<int>("A:B", 5)
        var cfgIndex = Regex.Match(text, @"\[\s*""([^""]+)""\s*\]$|GetValue<[^>]+>\(\s*""([^""]+)""\s*(?:,\s*([^)]+))?\)");
        if (cfgIndex.Success)
        {
            var key = cfgIndex.Groups[1].Success ? cfgIndex.Groups[1].Value : cfgIndex.Groups[2].Value;
            var section = Regex.Match(text, @"GetSection\(\s*""([^""]+)""\s*\)");
            if (section.Success && cfgIndex.Groups[1].Success) key = $"{section.Groups[1].Value}:{key}";
            if (ctx.Config.Get(ctx.Environment, key) is { } found) { ctx.Evidence.Add(found.Evidence); return found.Value; }
            if (cfgIndex.Groups[3].Success) return Evaluate(e with { Text = cfgIndex.Groups[3].Value }, ctx, out gap, depth + 1);
            gap = $"from configuration {key}, not set";
            return null;
        }
        // x ?? fallback
        var coalesce = text.IndexOf("??", StringComparison.Ordinal);
        if (coalesce > 0)
        {
            var first = Evaluate(e with { Text = text[..coalesce] }, ctx, out var g1, depth + 1);
            if (first is not null) return first;
            var second = Evaluate(e with { Text = text[(coalesce + 2)..] }, ctx, out gap, depth + 1);
            if (second is null) gap = g1;
            return second;
        }
        // opts.MaxRetries — an options object bound to configuration; Class.Constant.
        var member = Regex.Match(text, @"^(\w+)\s*\.\s*(\w+)$");
        if (member.Success)
        {
            var (owner, prop) = (member.Groups[1].Value, member.Groups[2].Value);
            if (OptionsClass(owner, e.File) is { } cls)
            {
                var section = SectionOf(cls, ctx.Code);
                if (ctx.Config.Get(ctx.Environment, $"{section}:{prop}") is { } found) { ctx.Evidence.Add(found.Evidence); return found.Value; }
                if (PropertyDefault(cls, prop, ctx.Code) is { } init) return Evaluate(e with { Text = init }, ctx, out gap, depth + 1);
                gap = $"from configuration {section}:{prop}, not set";
                return null;
            }
            if (Constant(owner, prop, ctx.Code) is { } constant) return Evaluate(e with { Text = constant }, ctx, out gap, depth + 1);
        }
        gap = $"{(text.Length > 60 ? text[..60] + "…" : text)} not read";
        return null;
    }

    /// <summary>The options class a variable holds: «var opts = ….GetRequiredService&lt;IOptions&lt;T&gt;&gt;().Value», «IOptions&lt;T&gt; opts», «Get&lt;T&gt;()», «new T()».</summary>
    private static string? OptionsClass(string variable, Code file)
    {
        var v = Regex.Escape(variable);
        var m = Regex.Match(file.Text, $@"\b{v}\s*=\s*[^;]*?IOptions(?:Monitor|Snapshot)?<(\w+)>");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(file.Text, $@"\bIOptions(?:Monitor|Snapshot)?<(\w+)>\s+{v}\b");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(file.Text, $@"\b{v}\s*=\s*[^;]*?\.Get<(\w+)>\s*\(");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(file.Text, $@"\b(\w+Options|\w+Settings)\s+{v}\s*[=;,)]");
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string SectionOf(string cls, IReadOnlyList<Code> code)
    {
        var c = Regex.Escape(cls);
        foreach (var file in code)
        {
            if (Regex.Match(file.Text, $@"class\s+{c}\b[\s\S]*?const\s+string\s+\w*Section\w*\s*=\s*""([^""]+)""") is { Success: true } konst
                && konst.Value.IndexOf("class ", 6, StringComparison.Ordinal) < 0) return konst.Groups[1].Value;
            if (Regex.Match(file.Text, $@"(?:Configure|AddOptions)<{c}>\s*\([^;]*?(?:GetSection\(\s*""([^""]+)""|BindConfiguration\(\s*""([^""]+)"")") is { Success: true } bind)
                return bind.Groups[1].Success ? bind.Groups[1].Value : bind.Groups[2].Value;
        }
        return Regex.Replace(cls, "(Options|Settings|Configuration)$", "");
    }

    private static string? PropertyDefault(string cls, string prop, IReadOnlyList<Code> code)
    {
        foreach (var file in code.Where(f => Regex.IsMatch(f.Text, $@"class\s+{Regex.Escape(cls)}\b")))
            if (Regex.Match(file.Text, $@"\b{Regex.Escape(prop)}\s*\{{\s*get;\s*(?:set|init);\s*\}}\s*=\s*([^;]+);") is { Success: true } m) return m.Groups[1].Value.Trim();
        return null;
    }

    private static string? Constant(string cls, string member, IReadOnlyList<Code> code)
    {
        foreach (var file in code.Where(f => Regex.IsMatch(f.Text, $@"(class|record|struct)\s+{Regex.Escape(cls)}\b")))
            if (Regex.Match(file.Text, $@"\b(?:const|static\s+readonly)\s+[\w.]+\s+{Regex.Escape(member)}\s*=\s*([^;]+);") is { Success: true } m) return m.Groups[1].Value.Trim();
        return null;
    }

    private static string? ResolveString(string expression, Code file, IReadOnlyList<Code> code, int at)
    {
        var member = Regex.Match(expression, @"^(\w+)\s*\.\s*(\w+)$");
        if (member.Success && Constant(member.Groups[1].Value, member.Groups[2].Value, code) is { } c) return Literal(c);
        if (Regex.IsMatch(expression, @"^\w+$"))
        {
            var local = Regex.Matches(file.Text[..at], $@"\b(?:var|string|const\s+string)\s+{Regex.Escape(expression)}\s*=\s*([^;]+);").LastOrDefault();
            if (local is not null && Literal(local.Groups[1].Value.Trim()) is { } l) return l;
            if (Regex.Match(file.Text, $@"\bconst\s+string\s+{Regex.Escape(expression)}\s*=\s*([^;]+);") is { Success: true } k) return Literal(k.Groups[1].Value.Trim());
        }
        return null;
    }

    private static string? Section(Expr sec, Ctx ctx) =>
        Regex.Match(sec.Text, @"GetSection\(\s*""([^""]+)""\s*\)") is { Success: true } m ? m.Groups[1].Value
        : Regex.Match(sec.Text, @"GetSection\(\s*(\w+\.\w+)\s*\)") is { Success: true } k && k.Groups[1].Value.Split('.') is [var c, var p] && Constant(c, p, ctx.Code) is { } v ? Literal(v) : null;

    // ── Base address and the called service ───────────────────────────────────────────────────────────────────────────────

    private static (string? Key, string? Value) Address(Registration r, Ctx ctx)
    {
        var name = r.Name;
        if (r.BaseAddress is { } b)
        {
            var text = b.Text;
            // «new Uri(baseUrl)» with «var baseUrl = configuration["X:BaseUrl"] ?? "…";» just before.
            if (Regex.IsMatch(text, @"^\w+$") && Regex.Matches(b.File.Text[..Math.Min(b.Index + 400, b.File.Text.Length)], $@"\bvar\s+{Regex.Escape(text)}\s*=\s*([^;]+);").LastOrDefault() is { } local)
                text = local.Groups[1].Value.Trim();
            if (Regex.Match(text, @"\[\s*""([^""]+)""\s*\]") is { Success: true } idx)
            {
                var key = idx.Groups[1].Value;
                var fallback = Regex.Match(text, @"\?\?\s*""([^""]+)""");
                return (key, ctx.Config.Get(ctx.Environment, key)?.Value ?? (fallback.Success ? fallback.Groups[1].Value : null));
            }
            if (Regex.Match(text, @"(\w+)\s*\.\s*(\w+)") is { Success: true } m && OptionsClass(m.Groups[1].Value, b.File) is { } cls)
            {
                var key = $"{SectionOf(cls, ctx.Code)}:{m.Groups[2].Value}";
                return (key, ctx.Config.Get(ctx.Environment, key)?.Value);
            }
            if (Literal(text) is { } lit) return (null, lit);
        }
        if (name.Length == 0) return (null, null);
        foreach (var key in new[] { $"{name}:BaseUrl", $"{name}:BaseAddress", $"{name}:Url", $"DownstreamApis:{name}:BaseUrl", $"Services:{name}:BaseUrl" })
            if (ctx.Config.Get(ctx.Environment, key) is { } v) return (key, v.Value);
        return (null, null);
    }

    private static readonly string[] Suffixes = ["httpclient", "client", "klient", "api", "module", "http"];

    /// <summary>The service of the source a client calls: its name or configuration section («PersonApi» → PersonService), else the host.</summary>
    public static string? MapService(string name, string? key, string? address, IReadOnlyList<string> services, string self)
    {
        string N(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");
        var others = services.Where(s => !s.Equals(self, StringComparison.OrdinalIgnoreCase)).ToList();
        IEnumerable<string> Forms(string raw)
        {
            var n = N(Regex.Replace(raw, @"^I(?=[A-Z])", ""));
            yield return n;
            var changed = true;
            while (changed && n.Length > 0)
            {
                changed = false;
                foreach (var s in Suffixes)
                    if (n.EndsWith(s, StringComparison.Ordinal) && n.Length > s.Length) { n = n[..^s.Length]; changed = true; yield return n; }
            }
        }
        // The client's name, then every part of its base address key («Services:Stock:BaseUrl» → Services, Stock).
        foreach (var raw in new[] { name }.Concat(key?.Split(':') ?? []).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var form in Forms(raw))
            {
                var exact = others.Where(s => N(s) == form || N(s) == form + "service").ToList();
                if (exact.Count == 1) return exact[0];
            }
        if (address is { } a && Uri.TryCreate(a.Replace("https+http://", "https://"), UriKind.Absolute, out var uri))
            foreach (var token in Regex.Split(uri.Host.ToLowerInvariant(), "[-.]").Where(t => t.Length >= 4))
            {
                var byHost = others.Where(s => N(s) == token + "service" || N(s) == token).ToList();
                if (byHost.Count == 1) return byHost[0];
            }
        return null;
    }

    /// <summary>HTTP methods on the client (files of the same service that use its name or type) and whether they send an Idempotency-Key.</summary>
    private static IReadOnlyList<string> Methods(Registration r, IReadOnlyList<Code> code, out bool idempotency)
    {
        var markers = new List<string>();
        if (r.Name.Length > 0) markers.Add($"\"{r.Name}\"");
        if (r.Typed && r.Name.Length > 0) markers.Add($"class {r.Name}");
        foreach (var c in code.Where(c => c.Service == r.File.Service))
            if (r.Name.Length > 0 && Regex.Match(c.Text, $@"const\s+string\s+(\w+)\s*=\s*""{Regex.Escape(r.Name)}""") is { Success: true } k) markers.Add(k.Groups[1].Value);
        // Other files of the service that use the client; the registration file too when the typed client's class is declared in it.
        var files = code.Where(c => c.Service == r.File.Service && markers.Any(m => c.Raw.Contains(m, StringComparison.Ordinal))
            && (c != r.File || (r.Typed && r.Name.Length > 0 && c.Raw.Contains($"class {r.Name}", StringComparison.Ordinal)))).ToList();
        var methods = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var f in files)
        {
            if (Regex.IsMatch(f.Text, @"\b(PostAsync|PostAsJsonAsync|PostForAppAsync|PostForUserAsync)\b|HttpMethod\.Post\b|HttpMethod\s*=\s*""POST""")) methods.Add("POST");
            if (Regex.IsMatch(f.Text, @"\b(PutAsync|PutAsJsonAsync|PutForAppAsync)\b|HttpMethod\.Put\b")) methods.Add("PUT");
            if (Regex.IsMatch(f.Text, @"\b(PatchAsync|PatchAsJsonAsync)\b|HttpMethod\.Patch\b")) methods.Add("PATCH");
            if (Regex.IsMatch(f.Text, @"\b(DeleteAsync|DeleteForAppAsync)\b|HttpMethod\.Delete\b")) methods.Add("DELETE");
            if (Regex.IsMatch(f.Text, @"\b(GetAsync|GetFromJsonAsync|GetStringAsync|GetForAppAsync)\b|HttpMethod\.Get\b")) methods.Add("GET");
        }
        idempotency = files.Any(f => f.Raw.Contains("Idempotency-Key", StringComparison.OrdinalIgnoreCase));
        return [.. methods];
    }

    // ── Configuration (appsettings per service and environment) ───────────────────────────────────────────────────────────

    private sealed record ConfigValue(string Value, ResilienceEvidence Evidence);

    private sealed class ServiceConfig
    {
        public static readonly ServiceConfig Empty = new();
        public Dictionary<string, ConfigValue> Base { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Dictionary<string, ConfigValue>> Overlays { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ConfigValue? Get(string environment, string key) =>
            (Overlays.TryGetValue(environment, out var overlay) && overlay.TryGetValue(key, out var v) ? v : null) ?? Base.GetValueOrDefault(key);
    }

    private static Dictionary<string, ServiceConfig> Configuration(IReadOnlyList<SourceFile> files, Func<string, string> serviceOf, out int productionHidden)
    {
        productionHidden = 0;
        var result = new Dictionary<string, ServiceConfig>(StringComparer.OrdinalIgnoreCase);
        // Host projects (Api, Worker, Web) first, so their values win when a service has several appsettings.json.
        foreach (var file in files.Where(f => Regex.IsMatch(System.IO.Path.GetFileName(f.Path), @"^appsettings(\.[^.]+)?\.json$", RegexOptions.IgnoreCase))
                     .OrderBy(f => Regex.IsMatch(f.Path, @"\.(Api|Worker|Web|Host)/", RegexOptions.IgnoreCase) ? 0 : 1).ThenBy(f => f.Path, StringComparer.Ordinal))
        {
            var path = Norm(file.Path);
            var env = Regex.Match(System.IO.Path.GetFileName(path), @"^appsettings\.([^.]+)\.json$", RegexOptions.IgnoreCase) is { Success: true } m ? EnvironmentName(m.Groups[1].Value) : null;
            if (env is not null && ResilienceProduction.Hidden(env)) { productionHidden++; continue; }
            var service = serviceOf(path);
            if (!result.TryGetValue(service, out var cfg)) result[service] = cfg = new ServiceConfig();
            var target = env is null ? cfg.Base : cfg.Overlays.TryGetValue(env, out var o) ? o : cfg.Overlays[env] = new(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value, line) in Flatten(file.Content))
                target.TryAdd(key, new(value, new(path, line, $"{key} = {(value.Length > 80 ? value[..80] + "…" : value)}")));
        }
        return result;
    }

    /// <summary>«Qa» → QA, «tt02» → TT02, «development» → Development; others keep their own spelling.</summary>
    public static string EnvironmentName(string raw) => raw.ToLowerInvariant() switch
    {
        "qa" => "QA",
        "tt02" => "TT02",
        "dev" => "Dev",
        "development" => "Development",
        "local" => "Local",
        "test" => "Test",
        _ => raw,
    };

    /// <summary>Every leaf as «A:B:C» = value, with an approximate line (the first «"C"» after the parent's position).</summary>
    private static List<(string Key, string Value, int Line)> Flatten(string json)
    {
        var results = new List<(string, string, int)>();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var cursor = 0;
            void Walk(JsonElement e, string prefix)
            {
                switch (e.ValueKind)
                {
                    case JsonValueKind.Object:
                        foreach (var p in e.EnumerateObject())
                        {
                            var found = json.IndexOf($"\"{p.Name}\"", cursor, StringComparison.Ordinal);
                            if (found >= 0) cursor = found + p.Name.Length + 2;
                            Walk(p.Value, prefix.Length == 0 ? p.Name : $"{prefix}:{p.Name}");
                        }
                        break;
                    case JsonValueKind.Array:
                        var i = 0;
                        foreach (var item in e.EnumerateArray()) Walk(item, $"{prefix}:{i++}");
                        break;
                    default:
                        if (prefix.Length == 0 || results.Count >= 5000) break;
                        var value = e.ValueKind switch { JsonValueKind.String => e.GetString() ?? "", JsonValueKind.Null => "", _ => e.GetRawText() };
                        results.Add((prefix, value, LineOf(json, cursor)));
                        break;
                }
            }
            Walk(doc.RootElement, "");
        }
        catch (JsonException) { }
        return results;
    }

    // ── Services ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly HashSet<string> Layers = new(StringComparer.OrdinalIgnoreCase)
        { "Api", "Web", "Worker", "Host", "Infrastructure", "Application", "Domain", "Core", "Contracts", "Functions", "Shared", "Common", "Data", "Persistence" };

    /// <summary>
    /// A file's service: with two or more top-level folders holding projects (a repository of services, like M2LB), the top-level folder;
    /// otherwise the nearest project's name without its layer («Shop.Orders.Api» → «Orders»).
    /// </summary>
    private static Func<string, string> ServiceResolver(IReadOnlyList<string> projects)
    {
        var tops = projects.Where(p => p.Contains('/')).Select(p => p[..p.IndexOf('/')]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (tops.Count >= 2) return path => path.Contains('/') ? path[..path.IndexOf('/')] : "";
        var dirs = projects.Select(p => (Dir: p.Contains('/') ? p[..p.LastIndexOf('/')] : "", Name: System.IO.Path.GetFileNameWithoutExtension(p))).OrderByDescending(p => p.Dir.Length).ToList();
        return path =>
        {
            var project = dirs.FirstOrDefault(d => d.Dir.Length == 0 || path.StartsWith(d.Dir + "/", StringComparison.OrdinalIgnoreCase));
            return project.Name is { Length: > 0 } n ? ProjectService(n) : tops.FirstOrDefault() ?? "Source";
        };
    }

    public static string ProjectService(string project)
    {
        var parts = project.Split('.').ToList();
        while (parts.Count > 1 && Layers.Contains(parts[^1])) parts.RemoveAt(parts.Count - 1);
        if (parts.Count > 1) parts.RemoveAt(0);
        return string.Join('.', parts);
    }

    // ── Text helpers ──────────────────────────────────────────────────────────────────────────────────────────────────────

    private static bool IsTest(string path) =>
        Regex.IsMatch(Norm(path), @"(^|/)(tests?|[^/]*\.(Tests?|UnitTests|IntegrationTests|ContractTests|Specs))(/|$)", RegexOptions.IgnoreCase);

    private static string Norm(string path) => path.Replace('\\', '/').TrimStart('/');

    private static string Simple(string type) => Regex.Replace(type.Trim(), @"^.*\.", "");

    private static string? Literal(string text) => Regex.Match(text.Trim(), @"^@?""((?:[^""\\]|\\.)*)""$") is { Success: true } m ? m.Groups[1].Value : null;

    private static string Enum(string text) => text.Contains('.') ? text[(text.LastIndexOf('.') + 1)..].Trim() : text.Trim();

    private static int LineOf(string text, int index) => 1 + text.AsSpan(0, Math.Clamp(index, 0, text.Length)).Count('\n');

    /// <summary>The index of the bracket closing the one at <paramref name="open"/> ( «(» or «{» ), strings skipped; -1 when unbalanced.</summary>
    private static int Close(string text, int open)
    {
        if (open < 0 || open >= text.Length) return -1;
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"') { i = SkipString(text, i); continue; }
            if (c is '(' or '{' or '[') depth++;
            else if (c is ')' or '}' or ']') { depth--; if (depth == 0) return i; }
        }
        return -1;
    }

    private static int SkipString(string text, int i)
    {
        var verbatim = i > 0 && text[i - 1] == '@';
        for (var j = i + 1; j < text.Length; j++)
        {
            if (verbatim) { if (text[j] == '"') { if (j + 1 < text.Length && text[j + 1] == '"') { j++; continue; } return j; } }
            else if (text[j] == '\\') j++;
            else if (text[j] == '"') return j;
        }
        return text.Length - 1;
    }

    /// <summary>Top-level comma-separated arguments. «&lt;» counts as a bracket only in a generic type («IOptions&lt;T&gt;»), never in «a &lt; b» or «=&gt;».</summary>
    private static List<string> Args(string text)
    {
        var list = new List<string>();
        var depth = 0;
        var angle = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"') { i = SkipString(text, i); continue; }
            if (c is '(' or '{' or '[') depth++;
            else if (c is ')' or '}' or ']') depth = Math.Max(0, depth - 1);
            else if (c == '<' && i > 0 && char.IsLetterOrDigit(text[i - 1]) && i + 1 < text.Length && char.IsLetter(text[i + 1])) angle++;
            else if (c == '>' && angle > 0 && text[i - 1] != '=' && (i + 1 >= text.Length || text[i + 1] != '=')) angle--;
            else if (c == ',' && depth == 0 && angle == 0) { list.Add(text[start..i]); start = i + 1; }
        }
        if (text[start..].Trim().Length > 0) list.Add(text[start..]);
        return list;
    }

    /// <summary>Comments replaced by spaces (newlines kept, so lines and indexes stay); string literals untouched.</summary>
    private static string Strip(string text)
    {
        var sb = new StringBuilder(text);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '"') { i = SkipString(text, i); continue; }
            if (text[i] == '\'' && i + 2 < text.Length) { var end = text.IndexOf('\'', i + 1 + (text[i + 1] == '\\' ? 2 : 1)); if (end > i && end - i <= 8) { i = end; continue; } }
            if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                var end = text.IndexOf('\n', i);
                end = end < 0 ? text.Length : end;
                for (var j = i; j < end; j++) sb[j] = ' ';
                i = end;
            }
            else if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? text.Length : end + 2;
                for (var j = i; j < end; j++) if (sb[j] != '\n') sb[j] = ' ';
                i = end - 1;
            }
        }
        return sb.ToString();
    }
}
