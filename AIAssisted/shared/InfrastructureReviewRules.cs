using System.Text.RegularExpressions;
using BirkNext.SourceDomains;

namespace BirkNext.InfrastructureReview;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-14: Infrastructure Review's rules. Input: the snapshot's Infrastructure and Configuration evidence (Source Analysis read the Terraform;
// nothing here reads a .tf file) and the Target Environments the page sends. Output: one finding per fact, each with file:line, a plain
// explanation and what to do. Pure: no I/O, no network.
//   1. InfrastructureProduction.Hide first (idempotent): nothing production reaches a finding.
//   2. Only QA, test (TT02 …) and development environments are reviewed; staging, local and unknown environments are hidden and counted.
//   3. Target Environments of type Production, RC, Local, Custom or with a production-looking name are never compared, never named.
//   4. «Not stated in Terraform» is a Limit. Only what Terraform states is Ok — the status is never greener than the details.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

public static class InfrastructureReviewRules
{
    /// <summary>v6 of the Infrastructure analyzer reads health check paths, probes and HTTPS-only for storage; earlier analyses do not have them.</summary>
    public const int HealthAnalyzerVersion = InfrastructureAutomationText.HealthAnalyzerVersion;

    private static readonly string[] AppTypes = ["azurerm_linux_web_app", "azurerm_windows_web_app", "azurerm_linux_function_app", "azurerm_windows_function_app",
        "azurerm_app_service", "azurerm_function_app", "azurerm_container_app", "azurerm_linux_web_app_slot", "azurerm_windows_web_app_slot"];
    private static readonly string[] HttpsTypes = ["azurerm_linux_web_app", "azurerm_windows_web_app", "azurerm_linux_function_app", "azurerm_windows_function_app",
        "azurerm_app_service", "azurerm_function_app", "azurerm_linux_web_app_slot", "azurerm_windows_web_app_slot"];
    private static readonly string[] TlsKeys = ["minimum_tls_version", "min_tls_version", "site_config.minimum_tls_version", "ssl_minimal_tls_version_enforced",
        "min_tls_version_enforced", "tls_version"];
    private static readonly string[] HttpsKeys = ["https_only", "https_traffic_only_enabled", "enable_https_traffic_only"];

    /// <summary>Whether a resource type is an app that answers HTTP (web app, function app, container app).</summary>
    public static bool IsApp(InfrastructureResource r) => r.Kind == "resource" && AppTypes.Contains(r.ResourceType, StringComparer.Ordinal);

    // ── Environments ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The environments Infrastructure Review shows: QA, test (TT02, AT22 …) and development — never production or an unknown one.</summary>
    public static bool Reviewed(SourceEnvironmentLabel? e) =>
        e is { Kind: SourceEnvironmentKind.QA or SourceEnvironmentKind.Test or SourceEnvironmentKind.Development } && !InfrastructureProduction.Marked(e.Raw);

    /// <summary>Display order: QA, TT02/AT22, other test, development.</summary>
    public static int Order(SourceEnvironmentLabel e) => e.Kind switch
    {
        SourceEnvironmentKind.QA => 0,
        SourceEnvironmentKind.Test => Regex.IsMatch(e.Raw, @"^(tt|at)\d{2}$", RegexOptions.IgnoreCase) ? 1 : 2,
        SourceEnvironmentKind.Development => 3,
        _ => 9,
    };

    public static string Label(SourceEnvironmentLabel e) => e.Raw.Length == 0 ? SourceDomainText.Label(e)
        : e.Raw.Length <= 4 ? e.Raw.ToUpperInvariant() : char.ToUpperInvariant(e.Raw[0]) + e.Raw[1..];

    public static string Key(SourceEnvironmentLabel e) => $"{e.Kind}-{e.Raw}".ToLowerInvariant();

    /// <summary>Where a resource belongs: its environment folder, the environments whose variable files name it or its addresses, an environment its
    /// own name states (inferred), else nowhere in particular (null). Never guessed further.</summary>
    public static IReadOnlyList<(SourceEnvironmentLabel? Env, string? Name, string Basis)> Memberships(InfrastructureResource r)
    {
        var found = new List<(SourceEnvironmentLabel?, string?, string)>();
        if (r.Environment is { } folder) found.Add((folder, r.DeclaredName, "environment folder"));
        foreach (var n in r.EnvironmentNames) found.Add((n.Environment, n.Name, n.Basis));
        foreach (var s in r.EnvironmentSettings.Where(s => r.EnvironmentNames.All(n => n.Environment != s.Environment)))
            found.Add((s.Environment, r.DeclaredName, s.Basis));
        if (found.Count == 0 && SourceEnvironments.FromName(r.DeclaredName) is { } named) found.Add((named, r.DeclaredName, "resource name (inferred)"));
        if (found.Count == 0) found.Add((null, r.DeclaredName, "declared once"));
        return [.. found.DistinctBy(f => f.Item1 is null ? "" : Key(f.Item1))];
    }

    /// <summary>The Target Environment type as Infrastructure Review compares it: QA, Test, Development; anything else (Production, RC, Local, Custom,
    /// unknown) is never compared. A production-looking name or URL is never compared either.</summary>
    public static SourceEnvironmentKind? TargetKind(InfraTargetInput t)
    {
        if (InfrastructureProduction.Marked(t.Name) || InfrastructureProduction.Marked(t.Id) || InfrastructureProduction.Marked(t.FrontendUrl) || InfrastructureProduction.Marked(t.ApiUrl)) return null;
        SourceEnvironmentKind? byType = (t.EnvironmentType ?? "").Trim().ToLowerInvariant() switch
        {
            "qa" => SourceEnvironmentKind.QA,
            "test" => SourceEnvironmentKind.Test,
            "development" or "dev" => SourceEnvironmentKind.Development,
            _ => null,
        };
        if (byType is null) return null;
        var byName = SourceEnvironments.FromName(t.Name);
        return byName is { Kind: SourceEnvironmentKind.QA or SourceEnvironmentKind.Test or SourceEnvironmentKind.Development } ? byName.Kind : byType;
    }

    /// <summary>Whether a Target Environment is this environment: same kind, and a name token (e.g. «Shop TT02») must name this one.</summary>
    public static bool Matches(InfraTargetInput t, SourceEnvironmentLabel env)
    {
        if (TargetKind(t) is not { } kind || kind != env.Kind) return false;
        var byName = SourceEnvironments.FromName(t.Name);
        if (byName is null || byName.Kind != env.Kind) return true;
        // «Shop TT02» is TT02, not every test environment; «Shop Test» is a test environment that is not TT02/AT22.
        return env.Kind != SourceEnvironmentKind.Test || string.Equals(byName.Raw, env.Raw, StringComparison.OrdinalIgnoreCase) || Order(byName) == 2 && Order(env) == 2;
    }

    // ── Build ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Address(string Resource, string Key, string? Value, bool Computed, bool Derived, bool Api, string File, int Line, string Basis)
    {
        public string? Host => Computed || Value is null ? null : InfrastructureReviewRules.Host(Value);
    }

    private sealed record Env(SourceEnvironmentLabel Label, string Basis, List<string> Files)
    {
        public string Text => InfrastructureReviewRules.Label(Label);
    }

    /// <summary>The review. <paramref name="infrastructure"/> and <paramref name="configuration"/> are the snapshot's evidence (production is removed here
    /// again, idempotent); <paramref name="targets"/> are the page's Target Environments.</summary>
    /// <param name="alerts">2026-12-15 (I-ALERT): the alert definitions of the analysed app repositories; null = not compared.</param>
    public static InfraReviewResult Build(InfrastructureEvidence? infrastructure, ConfigurationEvidence? configuration, IReadOnlyList<InfraTargetInput>? targets,
        IReadOnlyList<AlertDefinitionSource>? alerts = null)
    {
        if (infrastructure is null || infrastructure.Resources.Count == 0 && infrastructure.Variables.Count == 0)
            return new() { State = InfraReviewStates.NoTerraform, StateReason = "No Terraform in this source. Import the project with its infrastructure (Prosjektkilder › Infrastruktur)." };
        if (infrastructure.AnalyzerVersion < InfrastructureAutomationText.AddressAnalyzerVersion)
            return new() { State = InfraReviewStates.NeedsReanalysis, AnalyzerVersion = infrastructure.AnalyzerVersion,
                StateReason = "This Terraform was analysed before addresses per environment were read. Import the ZIP again in Prosjektkilder." };

        var i = InfrastructureProduction.Hide(infrastructure);
        var resources = i.Resources.Where(r => r.Kind == "resource").ToList();

        // Environments: those Terraform names (variable files, folders, workspaces) and those resources belong to. Only QA/test/dev are kept.
        var all = new Dictionary<string, Env>(StringComparer.Ordinal);
        void Add(SourceEnvironmentLabel e, string basis, IEnumerable<string> files)
        {
            if (e.Kind == SourceEnvironmentKind.Default) return;
            if (!all.TryGetValue(Key(e), out var env)) all[Key(e)] = env = new(e, basis, []);
            env.Files.AddRange(files.Where(f => !env.Files.Contains(f)));
        }
        foreach (var e in i.Environments) Add(e.Label, e.Basis, e.Files);
        var membership = resources.ToDictionary(r => r.Id, r => Memberships(r), StringComparer.Ordinal);
        foreach (var m in membership.Values.SelectMany(x => x)) if (m.Env is { } e) Add(e, m.Basis, []);
        var envs = all.Values.Where(e => Reviewed(e.Label)).OrderBy(e => Order(e.Label)).ThenBy(e => e.Text, StringComparer.OrdinalIgnoreCase).ToList();
        var hiddenEnvironments = all.Values.Count(e => !Reviewed(e.Label));

        // A resource is reviewed in the reviewed environments it belongs to; one that belongs to no environment is shared («not tied»); one that
        // belongs only to hidden environments is left out.
        List<string> EnvsOf(InfrastructureResource r)
        {
            var m = membership[r.Id];
            if (m.All(x => x.Env is null)) return [InfrastructureReviewNames.NotTied];
            return [.. m.Where(x => x.Env is { } e && Reviewed(e)).Select(x => Label(x.Env!)).Distinct(StringComparer.OrdinalIgnoreCase)];
        }
        string NameIn(InfrastructureResource r, SourceEnvironmentLabel? env) =>
            (env is not null ? r.EnvironmentNames.FirstOrDefault(n => n.Environment == env)?.Name : null) ?? r.DeclaredName ?? $"{r.LogicalName} (name computed)";
        var reviewed = resources.Where(r => EnvsOf(r).Count > 0).ToList();

        var validTargets = new List<InfraTargetInput>();
        var hiddenTargets = 0;
        foreach (var t in targets ?? [])
            if (TargetKind(t) is null) hiddenTargets++; else validTargets.Add(t);

        var findings = new List<InfraFinding>();
        var addressesByEnv = envs.ToDictionary(e => e.Text, e => Addresses(reviewed, e.Label, NameIn).ToList(), StringComparer.OrdinalIgnoreCase);
        var targetsByEnv = envs.ToDictionary(e => e.Text, e => validTargets.Where(t => Matches(t, e.Label)).ToList(), StringComparer.OrdinalIgnoreCase);

        findings.AddRange(AddressFindings(envs, addressesByEnv, targetsByEnv));
        findings.AddRange(HealthFindings(reviewed, EnvsOf, r => NameIn(r, null), i.AnalyzerVersion, validTargets, envs));
        findings.AddRange(TransportFindings(reviewed, EnvsOf, r => NameIn(r, null)));
        findings.AddRange(IdentityFindings(i, reviewed, EnvsOf, r => NameIn(r, null)));
        findings.AddRange(DriftFindings(i, reviewed, envs));
        var driftNote = envs.Count < 2 ? "Only one test environment declared: nothing to compare" : null;
        findings.AddRange(SecretFindings(i, configuration));
        findings.AddRange(EnvironmentFindings(envs, targetsByEnv, validTargets));
        findings.AddRange(FirewallFindings(PublicRouteFirewall.Analyze(infrastructure)));
        var alerting = AlertDeployment.Analyze(alerts, i);
        findings.AddRange(alerting.Findings);

        var views = envs.Select(e => new InfraEnvironmentView(Key(e.Label), e.Text, e.Label.Kind.ToString(), Order(e.Label), e.Basis, [.. e.Files.Where(f => !InfrastructureProduction.Marked(f))],
            reviewed.Count(r => EnvsOf(r).Contains(e.Text, StringComparer.OrdinalIgnoreCase)), addressesByEnv[e.Text].Count(a => !a.Computed),
            [.. targetsByEnv[e.Text].Select(t => t.Name)], true)).ToList();

        var limitations = new List<string>();
        if (i.AnalyzerVersion < HealthAnalyzerVersion) limitations.Add("This Terraform was analysed before health probes were read: import the ZIP again to check them.");
        if (i.Status == SourceDomainStatus.Partial || i.UnresolvedReferences.Count > 0) limitations.Add("Terraform was partly read: some references could not be followed, so some facts may be missing.");
        limitations.Add("Declared in Terraform is not proof that a resource exists, answers or is permitted. BirkNext contacts nothing.");

        return new InfraReviewResult
        {
            State = InfraReviewStates.Reviewed, AnalyzerVersion = i.AnalyzerVersion, Environments = views,
            Findings = [.. findings.OrderBy(f => f.Check).ThenBy(f => Rank(f.Outcome)).ThenBy(f => f.Subject, StringComparer.OrdinalIgnoreCase)],
            ProductionHidden = i.ProductionHidden, HiddenEnvironments = hiddenEnvironments, HiddenTargets = hiddenTargets, Limitations = limitations,
            Resilience = ResilienceFacts(reviewed, EnvsOf, r => NameIn(r, null), i.AnalyzerVersion),
            Formats = [.. i.Formats.Select(f => f.ToString()).Distinct()],
            Resources = [.. reviewed.Select(r => ResourceView(r, EnvsOf(r), NameIn(r, null)))],
            Links = [.. Links(i, reviewed).Distinct()],
            DriftNote = driftNote, AlertsNotChecked = alerting.NotChecked, AlertDefinitions = alerting.Definitions,
        };
    }

    /// <summary>2026-12-15 (G-WAF, shared with Gateway Review): an internet-facing route without its own firewall policy is Attention under
    /// «HTTPS, TLS and public access»; a route whose gateway or firewall facts could not be read is a Limit, never a pass.</summary>
    public static IEnumerable<InfraFinding> FirewallFindings(PublicRouteFirewallResult result)
    {
        foreach (var f in result.Findings)
            yield return new InfraFinding
            {
                Id = $"firewall:{f.Id}", Check = InfraCheck.Transport, Environments = f.Environments.Count > 0 ? f.Environments : [InfrastructureReviewNames.NotTied],
                Subject = f.Subject, Outcome = InfraOutcome.Attention, State = "No own firewall policy", Title = f.Title,
                Explanation = $"{f.Reason} {PublicRouteFirewall.Tip}", WhatToDo = PublicRouteFirewall.Fix,
                Declared = [.. f.Evidence.Select(e => e.Text)], Evidence = [.. f.Evidence.Select(e => new InfraEvidence(e.File, e.Line, e.Text))],
            };
        if (result.Limit is { } limit && result.State != PublicRouteFirewallStates.NothingPublic)
            yield return new InfraFinding
            {
                Id = "firewall:limit", Check = InfraCheck.Transport, Environments = [InfrastructureReviewNames.NotTied], Subject = "Firewall of public routes",
                Outcome = InfraOutcome.Limit, State = InfrastructureReviewNames.NotStated, Title = "Firewall of public routes not read",
                Explanation = limit, WhatToDo = "Import the source that holds the gateway and its firewall policies.",
            };
    }

    // ── «What was reviewed» (2026-12-15) ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>The diagram group of a resource: what a tester calls it.</summary>
    public static string Group(InfrastructureResource r) => IsApp(r) ? "App" : AlertDeployment.IsAlert(r) ? "Monitoring" : r.Category switch
    {
        InfrastructureCategory.SecretStore => "Key Vault",
        InfrastructureCategory.Storage => "Storage",
        InfrastructureCategory.Identity or InfrastructureCategory.AccessControl => "Identity",
        InfrastructureCategory.Networking or InfrastructureCategory.Dns or InfrastructureCategory.ApiGateway => "Network",
        InfrastructureCategory.Database or InfrastructureCategory.Cache => "Database",
        InfrastructureCategory.Messaging => "Messaging",
        InfrastructureCategory.Observability => "Monitoring",
        InfrastructureCategory.Compute => "App",
        _ => "Other",
    };

    /// <summary>One reviewed resource as the diagram draws it, with the badges the checks read (HTTPS only, TLS, public access, health probe).</summary>
    private static InfraResourceView ResourceView(InfrastructureResource r, List<string> environments, string name)
    {
        var badges = new List<string>();
        var https = r.Settings.FirstOrDefault(s => HttpsKeys.Contains(s.Key, StringComparer.Ordinal));
        var insecure = r.Settings.FirstOrDefault(s => s.Key == "ingress.allow_insecure_connections");
        if (https is not null && Literal(https)) badges.Add(https.Value == "true" ? "HTTPS only" : "HTTP allowed");
        else if (insecure is not null && Literal(insecure)) badges.Add(insecure.Value == "false" ? "HTTPS only" : "HTTP allowed");
        if (r.Settings.FirstOrDefault(s => TlsKeys.Contains(s.Key, StringComparer.Ordinal)) is { } tls && Literal(tls) && TlsVersion(tls.Value) is { } v) badges.Add($"TLS {Tls(v)}");
        if (r.Settings.FirstOrDefault(s => s.Key is "public_network_access_enabled" or "public_network_access") is { } pub && Literal(pub))
            badges.Add(pub.Value == "false" || pub.Value.Equals("Disabled", StringComparison.OrdinalIgnoreCase) ? "Private" : "Public");
        if (r.Settings.FirstOrDefault(s => HealthKey(s.Key)) is { } probe) badges.Add($"Health probe {(probe.Resolved ? probe.Value : "(computed)")}");
        return new InfraResourceView(r.Id, name, r.ResourceType, Group(r), environments)
        {
            Badges = badges, Addresses = r.Settings.Count(s => s.Area == "Address"), NamesByEnvironment = NamesByEnvironment(r),
        };
    }

    /// <summary>«reads secrets from»: an app whose identity has a role on a Key Vault (both reviewed).</summary>
    private static IEnumerable<InfraLink> Links(InfrastructureEvidence i, List<InfrastructureResource> reviewed)
    {
        var ids = reviewed.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var vaults = reviewed.Where(r => r.Category == InfrastructureCategory.SecretStore).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var a in i.AccessAssignments)
            if (a.PrincipalReference is { } from && a.ScopeReference is { } to && ids.Contains(from) && vaults.Contains(to) && from != to)
                yield return new InfraLink(from, to, "reads secrets from");
    }

    private static int Rank(InfraOutcome o) => o switch { InfraOutcome.Attention => 0, InfraOutcome.Limit => 1, InfraOutcome.Ok => 2, _ => 3 };

    private static InfraEvidence Ev(InfrastructureResource r, string fact) => new(r.File, r.Line, fact);

    /// <summary>A host from a URL or a bare host name, lower case («https://Shop-QA.example.test/x» → «shop-qa.example.test»).</summary>
    public static string? Host(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (Uri.TryCreate(v.Contains("://", StringComparison.Ordinal) ? v : "https://" + v, UriKind.Absolute, out var u) && u.Host.Length > 0)
            return u.Host.TrimEnd('.').ToLowerInvariant();
        return null;
    }

    // ── 1. Addresses ─────────────────────────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<Address> Addresses(IEnumerable<InfrastructureResource> resources, SourceEnvironmentLabel env, Func<InfrastructureResource, SourceEnvironmentLabel?, string> nameIn)
    {
        foreach (var r in resources.Where(r => Memberships(r).Any(m => m.Env == env || m.Env is null && r.EnvironmentNames.Count == 0 && r.EnvironmentSettings.Count == 0)))
        {
            var name = nameIn(r, env);
            var api = InfrastructureIdentity.Kind(r) == InfrastructureResourceKind.ApiGateway || Regex.IsMatch(name, @"(^|[-_.])api([-_.]|$)", RegexOptions.IgnoreCase);
            foreach (var s in r.Settings.Where(s => s.Area == "Address"))
            {
                var perEnv = r.EnvironmentSettings.Where(x => x.Key == s.Key).ToList();
                if (perEnv.FirstOrDefault(x => x.Environment == env) is { } mine)
                    yield return new(name, s.Key, mine.Value, false, false, api, r.File, r.Line, mine.Basis);
                else if (perEnv.Count == 0)
                {
                    var computed = s.Value.StartsWith("computed: ", StringComparison.Ordinal) || !s.Resolved;
                    yield return new(name, s.Key, computed ? s.Value.Replace("computed: ", "") : s.Value, computed, false, api, r.File, r.Line, "declared in Terraform");
                }
            }
            // Azure's default host name for a web/function app with a plain name: derived, never declared.
            var plain = Regex.IsMatch(name, @"^[a-z0-9][a-z0-9\-]{1,58}$", RegexOptions.IgnoreCase) ? name : null;
            if (plain is not null && HttpsTypes.Contains(r.ResourceType, StringComparer.Ordinal))
                yield return new(name, "default host name", $"https://{plain}.azurewebsites.net", false, true, api, r.File, r.Line, "derived from the declared name");
        }
    }

    private static IEnumerable<InfraFinding> AddressFindings(List<Env> envs, Dictionary<string, List<Address>> addresses, Dictionary<string, List<InfraTargetInput>> targets)
    {
        foreach (var env in envs)
            foreach (var t in targets[env.Text])
                foreach (var (field, label, configured, api) in new[] { ("frontend", "Frontend URL", t.FrontendUrl, false), ("api", "API base URL", t.ApiUrl, true) })
                {
                    var literal = addresses[env.Text].Where(a => a.Host is not null).ToList();
                    var preferred = literal.Where(a => a.Api == api).ToList();
                    var pool = preferred.Count > 0 ? preferred : literal;
                    var declared = pool.Select(a => a.Value!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var evidence = pool.Select(a => new InfraEvidence(a.File, a.Line, $"{a.Resource} · {a.Key} = {a.Value} ({a.Basis})"))
                        .Concat(addresses[env.Text].Where(a => a.Computed).Select(a => new InfraEvidence(a.File, a.Line, $"{a.Resource} · {a.Key}: computed"))).Take(6).ToList();
                    var configuredHost = Host(configured);
                    var subject = $"{t.Name} · {label}";
                    InfraFinding F(InfraOutcome o, string state, string title, string why, string todo) => new()
                    {
                        Id = $"addresses:{Key(env.Label)}:{t.Id}:{field}", Check = InfraCheck.Addresses, Environments = [env.Text], Subject = subject, Target = t.Name, Outcome = o, State = state,
                        Title = title, Explanation = why, WhatToDo = todo, Configured = string.IsNullOrWhiteSpace(configured) ? null : configured, Declared = declared, Evidence = evidence,
                    };
                    if (pool.Count == 0)
                        yield return addresses[env.Text].Any(a => a.Computed)
                            ? F(InfraOutcome.Limit, "Computed only", "Address computed by the code", $"Terraform builds {env.Text}'s addresses from expressions BirkNext does not evaluate, so the {label} of {t.Name} cannot be compared.",
                                "Open the deployed resource in the Azure portal (or ask the developers) and compare the address by hand.")
                            : F(InfraOutcome.Limit, InfrastructureReviewNames.NotStated, "No address declared", $"Terraform declares no host name or URL for {env.Text}, so the {label} of {t.Name} cannot be compared.",
                                "Check the address with the developers; it may be set in the portal or in a module BirkNext could not read.");
                    else if (configuredHost is null)
                        yield return F(InfraOutcome.Limit, "Missing", $"{t.Name} has no {label}", $"Terraform declares {string.Join(", ", declared.Take(3))} for {env.Text}, but {t.Name} has no {label}, so tests do not know where to go.",
                            $"Set the {label} in System Settings › Target Environments (or use «Use as QA URL…» in Source Analysis › Infrastructure).");
                    else if (pool.Any(a => a.Host == configuredHost))
                        yield return F(InfraOutcome.Ok, "Matches", $"{t.Name}: {label} matches Terraform", $"The configured {label} {configured} is the address Terraform declares for {env.Text}.",
                            "Nothing to do. The testplan case «QA-adressene svarer» checks that it answers.");
                    else
                        yield return F(InfraOutcome.Attention, "Differs", $"{t.Name}: {label} differs from Terraform", $"{t.Name} uses {configured}, but Terraform declares {string.Join(", ", declared.Take(3))} for {env.Text}. Tests may run against the wrong place.",
                            "Find out which address is right before you test, then correct the Target Environment or tell the developers. Nothing is changed for you.");
                }
    }

    // ── Resilience (known gaps 2026-12-14) ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Platforms in front of the apps whose request timeout Terraform may state, with the setting that holds it.</summary>
    private static readonly Dictionary<string, (string Platform, string? Key)> TimeoutPlatforms = new(StringComparer.Ordinal)
    {
        ["azurerm_cdn_frontdoor_profile"] = ("Front Door", "response_timeout_seconds"),
        ["azurerm_frontdoor"] = ("Front Door (classic)", "backend_pools_settings.backend_pools_send_receive_timeout_seconds"),
        ["azurerm_application_gateway"] = ("Application Gateway", "backend_http_settings.request_timeout"),
        // API Management sets its forward-request timeout in policy XML, which is not read.
        ["azurerm_api_management"] = ("API Management", null),
    };

    /// <summary>Resources that probe the health of what they send traffic to (apps probe themselves).</summary>
    private static readonly Dictionary<string, string> ProbingPlatforms = new(StringComparer.Ordinal)
    {
        ["azurerm_application_gateway"] = "Application Gateway",
        ["azurerm_cdn_frontdoor_origin_group"] = "Front Door",
        ["azurerm_frontdoor"] = "Front Door (classic)",
    };

    private static string AppPlatform(InfrastructureResource r) => r.ResourceType.Contains("container_app", StringComparison.Ordinal) ? "Container App"
        : r.ResourceType.Contains("function_app", StringComparison.Ordinal) ? "Function App" : "App Service";

    /// <summary>
    /// What Terraform states about health probes (apps, Application Gateway, Front Door origin groups) and platform request timeouts (Front Door,
    /// Application Gateway, API Management), per reviewed resource. A probe or timeout Terraform does not state is «Not stated in Terraform» (a
    /// limit); an analysis older than the reader is «Not read». Values only as Source Analysis stored them; nothing is parsed here.
    /// </summary>
    private static List<InfraResilienceFact> ResilienceFacts(List<InfrastructureResource> reviewed, Func<InfrastructureResource, List<string>> envsOf,
        Func<InfrastructureResource, string> name, int analyzerVersion)
    {
        var facts = new List<InfraResilienceFact>();
        foreach (var r in reviewed)
        {
            var app = IsApp(r);
            var prober = ProbingPlatforms.TryGetValue(r.ResourceType, out var probingPlatform);
            if (app || prober)
            {
                var platform = app ? AppPlatform(r) : probingPlatform!;
                var paths = r.Settings.Where(s => s.Area == "Health" && s.Key.EndsWith("path", StringComparison.Ordinal)).Select(s => s.Resolved ? s.Value : "(computed)").Distinct().ToList();
                var (interval, meaning, key) = ProbeInterval(r);
                // Apps and Front Door health probes were read from v6 on; Application Gateway probes from v7.
                var read = analyzerVersion >= (r.ResourceType == "azurerm_application_gateway" ? InfrastructureAutomationText.PlatformTimeoutAnalyzerVersion : HealthAnalyzerVersion);
                facts.Add(new(name(r), r.ResourceType, platform, InfraResilienceFact.HealthKind, envsOf(r),
                    paths.Count > 0 ? InfraResilienceFact.Declared : read ? InfraResilienceFact.NotStated : InfraResilienceFact.NotRead)
                {
                    Paths = paths, Interval = interval, IntervalMeaning = meaning, Setting = key, Evidence = Ev(r, r.ResourceType), NamesByEnvironment = NamesByEnvironment(r),
                });
            }
            if (TimeoutPlatforms.TryGetValue(r.ResourceType, out var timeoutPlatform))
            {
                var setting = timeoutPlatform.Key is { } k ? r.Settings.FirstOrDefault(s => s.Key == k) : null;
                var value = setting is { Resolved: true } && double.TryParse(setting.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds > 0
                    ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;
                var read = timeoutPlatform.Key is null || analyzerVersion >= InfrastructureAutomationText.PlatformTimeoutAnalyzerVersion;
                facts.Add(new(name(r), r.ResourceType, timeoutPlatform.Platform, InfraResilienceFact.TimeoutKind, envsOf(r),
                    value is not null ? InfraResilienceFact.Declared : read ? InfraResilienceFact.NotStated : InfraResilienceFact.NotRead)
                {
                    Timeout = value,
                    Setting = timeoutPlatform.Key ?? "set in API Management policies, which BirkNext does not read",
                    Evidence = Ev(r, setting is null ? r.ResourceType : $"{timeoutPlatform.Key} = {setting.Value}"), NamesByEnvironment = NamesByEnvironment(r),
                });
            }
        }
        return facts;
    }

    /// <summary>The resource's name per reviewed environment («app-shop-qa» in QA), as its variable files resolve it.</summary>
    private static Dictionary<string, string> NamesByEnvironment(InfrastructureResource r) =>
        r.EnvironmentNames.Where(n => Reviewed(n.Environment)).GroupBy(n => Label(n.Environment), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The probe interval Terraform states, what it means, and its setting: seconds between probes (Application Gateway, Front Door,
    /// Container Apps), or App Service's minutes before an unhealthy instance is removed.</summary>
    private static (TimeSpan? Interval, string? Meaning, string? Key) ProbeInterval(InfrastructureResource r)
    {
        foreach (var s in r.Settings.Where(s => s.Area == "Health" && s.Resolved))
        {
            if (!double.TryParse(s.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) || n <= 0) continue;
            if (s.Key.EndsWith("health_check_eviction_time_in_min", StringComparison.Ordinal)) return (TimeSpan.FromMinutes(n), "before an unhealthy instance is removed", s.Key);
            if (s.Key.EndsWith(".interval", StringComparison.Ordinal) || s.Key.EndsWith("interval_in_seconds", StringComparison.Ordinal) || s.Key.EndsWith("interval_seconds", StringComparison.Ordinal))
                return (TimeSpan.FromSeconds(n), "between probes", s.Key);
        }
        return (null, null, null);
    }

    // ── 2. Health probes ─────────────────────────────────────────────────────────────────────────────────────────────────

    private static bool HealthKey(string key) => key.Contains("health_check", StringComparison.Ordinal) && key.EndsWith("path", StringComparison.Ordinal)
        || key.Contains("_probe.", StringComparison.Ordinal) && key.EndsWith(".path", StringComparison.Ordinal);

    private static IEnumerable<InfraFinding> HealthFindings(List<InfrastructureResource> reviewed, Func<InfrastructureResource, List<string>> envsOf, Func<InfrastructureResource, string> name,
        int analyzerVersion, List<InfraTargetInput> targets, List<Env> envs)
    {
        foreach (var r in reviewed.Where(IsApp))
        {
            var probes = r.Settings.Where(s => HealthKey(s.Key)).ToList();
            var id = $"health:{r.Id}";
            var environments = envsOf(r);
            if (probes.Count > 0)
            {
                var paths = probes.Select(p => p.Resolved ? p.Value : "(computed)").Distinct().ToList();
                // A Target Environment of the same environment with a health endpoint on another path is worth a look.
                var other = targets.Where(t => envs.Any(e => environments.Contains(e.Text, StringComparer.OrdinalIgnoreCase) && Matches(t, e.Label)) && !string.IsNullOrWhiteSpace(t.HealthEndpoint))
                    .Where(t => !paths.Any(p => p.StartsWith('/') && (t.HealthEndpoint!.EndsWith(p, StringComparison.OrdinalIgnoreCase) || PathOf(t.HealthEndpoint) == p))).ToList();
                yield return new InfraFinding
                {
                    Id = id, ResourceId = r.Id, Check = InfraCheck.Health, Environments = environments, Subject = name(r), Outcome = other.Count > 0 ? InfraOutcome.Attention : InfraOutcome.Ok,
                    State = other.Count > 0 ? "Differs" : "Declared", Title = $"{name(r)}: health probe {string.Join(", ", paths)}",
                    Explanation = other.Count > 0
                        ? $"Terraform probes {string.Join(", ", paths)}, but {string.Join(", ", other.Select(t => $"{t.Name} uses {t.HealthEndpoint}"))}."
                        : $"Azure checks {string.Join(", ", paths)} to decide whether {name(r)} is healthy. Declared is not proof that it answers.",
                    WhatToDo = other.Count > 0 ? "Use the probed path as the Target Environment's health endpoint, or ask the developers which one is right."
                        : "Run «Helseendepunktene svarer» in «Infrastruktur røyktest i QA»: open the path on the QA address and expect 200.",
                    Configured = other.FirstOrDefault()?.HealthEndpoint, Declared = paths,
                    Evidence = [.. probes.Select(p => Ev(r, $"{p.Key} = {p.Value}"))],
                };
            }
            else if (analyzerVersion < HealthAnalyzerVersion)
                yield return new InfraFinding
                {
                    Id = id, ResourceId = r.Id, Check = InfraCheck.Health, Environments = environments, Subject = name(r), Outcome = InfraOutcome.Limit, State = "Not read",
                    Title = $"{name(r)}: health probe not read", Explanation = "This Terraform was analysed before BirkNext read health probes.",
                    WhatToDo = "Import the Terraform ZIP again in Prosjektkilder.", Evidence = [Ev(r, r.ResourceType)],
                };
            else
                yield return new InfraFinding
                {
                    Id = id, ResourceId = r.Id, Check = InfraCheck.Health, Environments = environments, Subject = name(r), Outcome = InfraOutcome.Limit, State = InfrastructureReviewNames.NotStated,
                    Title = $"{name(r)}: no health probe in Terraform",
                    Explanation = $"Terraform does not declare a health check path for {name(r)}. Azure then cannot take an unhealthy instance out of rotation, and testers have no agreed path to check.",
                    WhatToDo = "Ask the developers which health endpoint the app has; test it by hand in QA («Helseendepunktene svarer»).", Evidence = [Ev(r, r.ResourceType)],
                };
        }
    }

    private static string? PathOf(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.AbsolutePath : url;

    // ── 3. HTTPS, TLS, public access ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A TLS version as a number (1.0, 1.1, 1.2, 1.3) from «1.2», «TLS1_2», «Tls12»; null when not a literal version.</summary>
    public static decimal? TlsVersion(string? value)
    {
        var m = Regex.Match(value ?? "", @"^(?:tls)?\s*v?(1)[._]?([0-3])$", RegexOptions.IgnoreCase);
        return m.Success ? decimal.Parse($"{m.Groups[1].Value}.{m.Groups[2].Value}", System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    private static string Tls(decimal? version) => version?.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) ?? "";

    private static bool Literal(InfrastructureSetting s) => s.Resolved && !s.Value.StartsWith('(') && !s.Value.StartsWith('[') && !s.Value.StartsWith('→');

    private static IEnumerable<InfraFinding> TransportFindings(List<InfrastructureResource> reviewed, Func<InfrastructureResource, List<string>> envsOf, Func<InfrastructureResource, string> name)
    {
        foreach (var r in reviewed)
        {
            var n = name(r);
            InfraFinding F(string key, InfraOutcome o, string state, string title, string why, string todo, InfrastructureSetting? s) => new()
            {
                Id = $"transport:{key}:{r.Id}", ResourceId = r.Id, Check = InfraCheck.Transport, Environments = envsOf(r), Subject = n, Outcome = o, State = state, Title = title, Explanation = why, WhatToDo = todo,
                Declared = s is null ? [] : [s.Value], Evidence = [Ev(r, s is null ? r.ResourceType : $"{s.Key} = {s.Value}")],
            };

            // HTTPS only: apps (https_only) and storage (https_traffic_only_enabled); container apps say it with ingress.allow_insecure_connections.
            var https = r.Settings.FirstOrDefault(s => HttpsKeys.Contains(s.Key, StringComparer.Ordinal));
            var insecure = r.Settings.FirstOrDefault(s => s.Key == "ingress.allow_insecure_connections");
            if (https is not null)
                yield return !Literal(https) ? F("https", InfraOutcome.Limit, "Computed", $"{n}: HTTPS only is set from an expression", $"{https.Key} = {https.Value}: BirkNext does not evaluate it.", "Check in the Azure portal that only HTTPS is accepted.", https)
                    : https.Value == "true" ? F("https", InfraOutcome.Ok, "HTTPS only", $"{n}: only HTTPS is accepted", "Terraform turns plain HTTP off: a call to http:// is redirected or refused.", "Nothing to do. «HTTPS er påkrevd» checks it in QA.", https)
                    : F("https", InfraOutcome.Attention, "HTTP allowed", $"{n}: plain HTTP is allowed", $"{https.Key} = {https.Value}: the app also answers on http://, so data can travel unencrypted.", "Tell the developers; test that http:// redirects to https:// in QA.", https);
            else if (insecure is not null && Literal(insecure))
                yield return insecure.Value == "false" ? F("https", InfraOutcome.Ok, "HTTPS only", $"{n}: only HTTPS is accepted", "The container app's ingress refuses insecure connections.", "Nothing to do.", insecure)
                    : F("https", InfraOutcome.Attention, "HTTP allowed", $"{n}: plain HTTP is allowed", "The container app's ingress allows insecure connections.", "Tell the developers; test that http:// is refused in QA.", insecure);
            else if (HttpsTypes.Contains(r.ResourceType, StringComparer.Ordinal))
                yield return F("https", InfraOutcome.Limit, InfrastructureReviewNames.NotStated, $"{n}: HTTPS only not stated", "Terraform does not set https_only. Azure's default for an App Service is to answer on plain HTTP too.",
                    "Test that http:// redirects to https:// in QA («HTTPS er påkrevd»), and ask the developers to set https_only = true.", null);

            var tls = r.Settings.FirstOrDefault(s => TlsKeys.Contains(s.Key, StringComparer.Ordinal));
            if (tls is not null)
            {
                var version = Literal(tls) ? TlsVersion(tls.Value) : null;
                yield return version is null ? F("tls", InfraOutcome.Limit, "Computed", $"{n}: TLS minimum is not a plain value", $"{tls.Key} = {tls.Value}: BirkNext cannot read the version.", "Check the minimum TLS version in the Azure portal.", tls)
                    : version >= 1.2m ? F("tls", InfraOutcome.Ok, $"TLS {Tls(version)}+", $"{n}: TLS {Tls(version)} or newer", $"Connections with TLS older than {Tls(version)} are refused.", "Nothing to do.", tls)
                    : F("tls", InfraOutcome.Attention, $"TLS {Tls(version)} allowed", $"{n}: old TLS {Tls(version)} is accepted", $"{tls.Key} = {tls.Value}: TLS 1.0 and 1.1 are outdated and can be broken.", "Tell the developers to set the minimum to 1.2.", tls);
            }
            else if (IsApp(r) || r.Category is InfrastructureCategory.Storage or InfrastructureCategory.Database or InfrastructureCategory.Cache)
                yield return F("tls", InfraOutcome.Limit, InfrastructureReviewNames.NotStated, $"{n}: TLS minimum not stated", "Terraform does not set the minimum TLS version, so the platform default applies (which depends on the resource and its age).",
                    "Ask the developers to set the minimum TLS version explicitly (1.2).", null);

            // Public network access: only where Terraform states it; it tells the tester how to reach the resource.
            var pub = r.Settings.FirstOrDefault(s => s.Key is "public_network_access_enabled" or "public_network_access");
            if (pub is not null && Literal(pub))
            {
                var closed = pub.Value == "false" || pub.Value.Equals("Disabled", StringComparison.OrdinalIgnoreCase);
                yield return closed
                    ? F("public", InfraOutcome.Info, "Closed to the internet", $"{n}: only reachable on the private network", $"{n} only answers inside its private network.", "Test from the office network or VPN, or it will not answer.", pub)
                    : F("public", InfraOutcome.Info, "Open to the internet", $"{n}: reachable from the internet", $"{n} answers on the public internet{(r.Settings.Any(s => s.Key == "ip_restriction.rules") ? ", limited by IP restrictions" : "")}.",
                        "Nothing to do for testing; access is decided by sign-in and any IP restrictions.", pub);
            }
        }
    }

    // ── 4. Identity and Key Vault access ─────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<InfraFinding> IdentityFindings(InfrastructureEvidence i, List<InfrastructureResource> reviewed, Func<InfrastructureResource, List<string>> envsOf, Func<InfrastructureResource, string> name)
    {
        var byId = i.Resources.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var reviewedIds = reviewed.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var r in reviewed.Where(IsApp))
        {
            var identity = r.Settings.FirstOrDefault(s => s.Key == "identity.type") ?? r.Settings.FirstOrDefault(s => s.Key == "identity block");
            var roles = i.AccessAssignments.Where(a => a.PrincipalReference == r.Id).ToList();
            yield return identity is null
                ? new InfraFinding
                {
                    Id = $"identity:{r.Id}", ResourceId = r.Id, Check = InfraCheck.Identity, Environments = envsOf(r), Subject = name(r), Outcome = InfraOutcome.Limit, State = InfrastructureReviewNames.NotStated,
                    Title = $"{name(r)}: no managed identity in Terraform",
                    Explanation = $"Terraform gives {name(r)} no managed identity, so it signs in to other services some other way (a key or a connection string), or not at all.",
                    WhatToDo = "Ask the developers how the app reaches Key Vault, the database and messaging in QA.", Evidence = [Ev(r, r.ResourceType)],
                }
                : new InfraFinding
                {
                    Id = $"identity:{r.Id}", ResourceId = r.Id, Check = InfraCheck.Identity, Environments = envsOf(r), Subject = name(r), Outcome = InfraOutcome.Ok, State = "Managed identity",
                    Title = $"{name(r)}: {(identity.Key == "identity.type" ? identity.Value : "managed")} identity",
                    Explanation = roles.Count == 0 ? $"{name(r)} signs in to other services as itself. No role assignment for it is declared in Terraform."
                        : $"{name(r)} signs in to other services as itself and may act as {string.Join(", ", roles.Select(a => a.Role ?? "an unresolved role").Distinct())}. Declared is not effective permission.",
                    WhatToDo = "Nothing to do. If the app cannot reach a service in QA, compare with these role assignments.",
                    Declared = [.. roles.Select(a => a.Role ?? "unresolved role")], Evidence = [Ev(r, $"{identity.Key} = {identity.Value}"), .. roles.Take(4).Select(a => byId.TryGetValue(a.ResourceId, out var x) ? Ev(x, a.Role ?? x.ResourceType) : new InfraEvidence("", 0, a.Role ?? ""))],
                };
        }
        foreach (var kv in reviewed.Where(r => r.Category == InfrastructureCategory.SecretStore && r.ResourceType.EndsWith("key_vault", StringComparison.Ordinal)))
        {
            var access = i.AccessAssignments.Where(a => a.ScopeReference == kv.Id).ToList();
            string Who(AccessAssignment a) => a.PrincipalReference is { } p && byId.TryGetValue(p, out var pr) ? name(pr) : a.PrincipalReference ?? "an unresolved principal";
            var rbac = kv.Settings.FirstOrDefault(s => s.Key is "enable_rbac_authorization" or "rbac_authorization_enabled");
            yield return access.Count == 0
                ? new InfraFinding
                {
                    Id = $"keyvault:{kv.Id}", ResourceId = kv.Id, Check = InfraCheck.Identity, Environments = envsOf(kv), Subject = name(kv), Outcome = InfraOutcome.Limit, State = InfrastructureReviewNames.NotStated,
                    Title = $"{name(kv)}: no access declared", Explanation = $"Terraform declares no role assignment or access policy on {name(kv)}, so it does not show who may read its secrets. Secret values are never shown.",
                    WhatToDo = "Ask the developers how the apps read this Key Vault in QA (access may be granted outside this Terraform).",
                    Evidence = [Ev(kv, rbac is null ? kv.ResourceType : $"{rbac.Key} = {rbac.Value}")],
                }
                : new InfraFinding
                {
                    Id = $"keyvault:{kv.Id}", ResourceId = kv.Id, Check = InfraCheck.Identity, Environments = envsOf(kv), Subject = name(kv), Outcome = InfraOutcome.Ok, State = "Access declared",
                    Title = $"{name(kv)}: {string.Join(", ", access.Select(Who).Distinct())} may read secrets",
                    Explanation = $"Terraform grants {string.Join("; ", access.Select(a => $"{Who(a)} ({a.Role ?? "unresolved role"})").Distinct())}. Declared is not effective permission; secret values are never shown.",
                    WhatToDo = "Nothing to do. If an app gets «access denied» from Key Vault in QA, compare with this list.",
                    Declared = [.. access.Select(a => a.Role ?? "unresolved role").Distinct()],
                    Evidence = [.. access.Take(4).Select(a => byId.TryGetValue(a.ResourceId, out var x) ? Ev(x, $"{a.Role} → {Who(a)}") : Ev(kv, a.Role ?? "access"))],
                };
        }
    }

    // ── 5. Drift between QA and the other test environments ───────────────────────────────────────────────────────────

    /// <summary>A value with the environment's own name written as «{env}», so «app-shop-qa» and «app-shop-tt02» read the same.</summary>
    public static string Neutral(string value, SourceEnvironmentLabel env) =>
        env.Raw.Length == 0 ? value : Regex.Replace(value, $@"(?<![A-Za-z0-9]){Regex.Escape(env.Raw)}(?![A-Za-z0-9])", "{env}", RegexOptions.IgnoreCase);

    /// <summary>2026-12-15 (TT02 wording fix): QA (else the first test environment) compared with EVERY other test environment the code declares
    /// (development included). With only one test environment nothing is compared and no finding is made (the page says so in one muted line).
    /// Environments are named only when the code declares them.</summary>
    private static IEnumerable<InfraFinding> DriftFindings(InfrastructureEvidence i, List<InfrastructureResource> reviewed, List<Env> envs)
    {
        if (envs.Count < 2) yield break;
        var qa = envs.FirstOrDefault(e => e.Label.Kind == SourceEnvironmentKind.QA) ?? envs[0];
        foreach (var other in envs.Where(e => e != qa))
            foreach (var f in DriftPair(i, reviewed, qa, other, envs.Count > 2)) yield return f;
    }

    private static IEnumerable<InfraFinding> DriftPair(InfrastructureEvidence i, List<InfrastructureResource> reviewed, Env qa, Env test, bool many)
    {
        var pair = new[] { qa.Text, test.Text };
        var suffix = many ? $":{Key(test.Label)}" : "";
        var differences = 0;
        foreach (var v in i.Variables)
        {
            var a = v.Values.FirstOrDefault(x => x.Environment == qa.Label);
            var b = v.Values.FirstOrDefault(x => x.Environment == test.Label);
            if (a is null && b is null) continue;
            InfraFinding F(InfraOutcome o, string state, string title, string why, string todo, IReadOnlyList<string> declared) => new()
            {
                Id = $"drift:variable:{v.Name}{suffix}", Check = InfraCheck.Drift, Environments = pair, Subject = v.Name, Outcome = o, State = state, Title = title, Explanation = why, WhatToDo = todo, Declared = declared,
                Evidence = [.. new[] { a, b }.OfType<InfrastructureVariableValue>().Select(x => new InfraEvidence(x.File, x.Line, $"{v.Name} ({Label(x.Environment)}): {(x.SafeValue is null ? x.State : x.SafeValue)}"))],
            };
            if (a is null || b is null)
            {
                differences++;
                var only = a is null ? test.Text : qa.Text;
                yield return F(InfraOutcome.Attention, $"Only in {only}", $"{v.Name} is set only in {only}", $"{only}'s variable file sets {v.Name}; the other uses the default. The two environments may behave differently.",
                    $"Ask the developers whether the difference is intended before you compare test results between {qa.Text} and {test.Text}.", []);
            }
            else if (a.SafeValue is null || b.SafeValue is null)
            {
                if (a.State != b.State) { differences++; yield return F(InfraOutcome.Limit, "Not comparable", $"{v.Name} cannot be compared", "One of the values is hidden (sensitive) or computed, so BirkNext cannot compare them. Values are never shown.", "Compare it in the pipeline's variable groups or ask the developers.", []); }
            }
            else if (!string.Equals(Neutral(a.SafeValue, qa.Label), Neutral(b.SafeValue, test.Label), StringComparison.OrdinalIgnoreCase))
            {
                differences++;
                yield return F(InfraOutcome.Attention, "Differs", $"{v.Name} differs: {a.SafeValue} in {qa.Text}, {b.SafeValue} in {test.Text}",
                    $"Once the environment's own name is left out, {v.Name} is not the same in {qa.Text} and {test.Text}.",
                    "Ask the developers whether the difference is intended (for example a smaller SKU in test) before you compare results between the environments.", [a.SafeValue, b.SafeValue]);
            }
        }
        // Resources declared for one of them only.
        foreach (var r in reviewed)
        {
            var m = Memberships(r).Select(x => x.Env).OfType<SourceEnvironmentLabel>().ToList();
            var inQa = m.Contains(qa.Label);
            var inTest = m.Contains(test.Label);
            if (inQa == inTest || m.Count == 0) continue;
            differences++;
            var only = inQa ? qa.Text : test.Text;
            yield return new InfraFinding
            {
                Id = $"drift:resource:{r.Id}{suffix}", ResourceId = r.Id, Check = InfraCheck.Drift, Environments = pair, Subject = r.DeclaredName ?? r.LogicalName, Outcome = InfraOutcome.Attention, State = $"Only in {only}",
                Title = $"{r.CategoryDetail} {r.DeclaredName ?? r.LogicalName} is declared only for {only}", Explanation = $"The code declares it for {only} but not for {(inQa ? test.Text : qa.Text)}.",
                WhatToDo = "Ask the developers whether the other environment should have it too.", Evidence = [Ev(r, r.ResourceType)],
            };
        }
        if (differences == 0)
            yield return new InfraFinding
            {
                Id = $"drift:same{suffix}", Check = InfraCheck.Drift, Environments = pair, Subject = $"{qa.Text} and {test.Text}", Outcome = InfraOutcome.Ok, State = "Same",
                Title = $"{qa.Text} and {test.Text} are declared the same way", Explanation = $"Apart from their own names, the code sets {qa.Text} and {test.Text} up alike.",
                WhatToDo = "Nothing to do.", Evidence = [.. qa.Files.Concat(test.Files).Where(f => !InfrastructureProduction.Marked(f)).Take(4).Select(f => new InfraEvidence(f, 0, "variable file"))],
            };
    }

    // ── 6. Secrets written as plain values (key name only) ───────────────────────────────────────────────────────────────

    private static IEnumerable<InfraFinding> SecretFindings(InfrastructureEvidence i, ConfigurationEvidence? configuration)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        InfraFinding F(string key, string file, int line, SourceEnvironmentLabel? env, string where) => new()
        {
            Id = $"secret:{file}:{line}:{key}", Check = InfraCheck.Secrets, Environments = [env is { } e && Reviewed(e) ? Label(e) : InfrastructureReviewNames.NotTied], Subject = key,
            Outcome = InfraOutcome.Attention, State = "Plain value", Title = $"{key} is written as a plain value in {where}",
            Explanation = $"A password, key or connection string is written in {file} in clear text. Anyone with the source can read it. The value is not shown here.",
            WhatToDo = "Tell the developers: move it to Key Vault or the pipeline's secret variables, and have the secret rotated.",
            Evidence = [new(file, line, $"{key} (value not shown)")],
        };
        bool Hidden(SourceEnvironmentLabel? env, string file) => env is { } e && (InfrastructureProduction.IsProduction(e) || e.Kind is SourceEnvironmentKind.Custom && !Reviewed(e))
            || InfrastructureProduction.Marked(file) || InfrastructureProduction.MarkedSettingsFile(file);
        foreach (var entry in configuration?.Entries ?? [])
        {
            var plain = entry.ValueKind == ConfigurationValueKind.Secret
                || entry.ValueKind == ConfigurationValueKind.ConnectionString && entry.Sensitivity == ConfigurationSensitivity.Sensitive;
            if (!plain || Hidden(entry.Environment, entry.File) || InfrastructureProduction.Marked(entry.Key)) continue;
            if (seen.Add($"{entry.File}:{entry.Line}:{entry.Key}"))
                yield return F(entry.Key, entry.File, entry.Line, entry.Environment, entry.Technology.Length > 0 ? entry.Technology : "a settings file");
        }
        // A sensitive Terraform variable with a value written as its default.
        foreach (var v in i.Variables.Where(v => v.Sensitive && v.DefaultState == "redacted"))
            if (!Hidden(null, v.File) && seen.Add($"{v.File}:{v.Line}:{v.Name}"))
                yield return F(v.Name, v.File, v.Line, null, "a Terraform variable default");
    }

    // ── 7. Environments on one side only ─────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<InfraFinding> EnvironmentFindings(List<Env> envs, Dictionary<string, List<InfraTargetInput>> targetsByEnv, List<InfraTargetInput> targets)
    {
        foreach (var e in envs)
        {
            var matched = targetsByEnv[e.Text];
            var evidence = e.Files.Where(f => !InfrastructureProduction.Marked(f)).Take(3).Select(f => new InfraEvidence(f, 0, $"{e.Text} ({e.Basis})")).ToList();
            yield return matched.Count > 0
                ? new InfraFinding
                {
                    Id = $"environment:{Key(e.Label)}", Check = InfraCheck.Environments, Environments = [e.Text], Subject = e.Text, Outcome = InfraOutcome.Ok, State = "Both",
                    Title = $"{e.Text}: in Terraform and in Target Environments ({string.Join(", ", matched.Select(t => t.Name))})",
                    Explanation = $"Terraform declares {e.Text} ({e.Basis}) and a Target Environment of the same kind exists.", WhatToDo = "Nothing to do.", Evidence = evidence,
                }
                : new InfraFinding
                {
                    Id = $"environment:{Key(e.Label)}", Check = InfraCheck.Environments, Environments = [e.Text], Subject = e.Text, Outcome = InfraOutcome.Limit, State = "No Target Environment",
                    Title = $"{e.Text} is in Terraform but not in Target Environments",
                    Explanation = $"Terraform declares {e.Text} ({e.Basis}), but no Target Environment of that kind is set up, so its addresses cannot be compared or tested.",
                    WhatToDo = $"Add a Target Environment for {e.Text} in System Settings › Target Environments if you test there.", Evidence = evidence,
                };
        }
        foreach (var t in targets.Where(t => !envs.Any(e => Matches(t, e.Label))))
            yield return new InfraFinding
            {
                Id = $"environment:target:{t.Id}", Check = InfraCheck.Environments, Environments = [t.Name], Subject = t.Name, Outcome = InfraOutcome.Limit, State = "Not in Terraform",
                Title = $"{t.Name} has no environment in Terraform", Configured = t.FrontendUrl ?? t.ApiUrl,
                Explanation = $"The Target Environment {t.Name} ({t.EnvironmentType}) has no matching environment in the imported Terraform, so nothing can be compared for it.",
                WhatToDo = "Import the Terraform that declares it, or check that the Target Environment's type and name say which environment it is (for example «Shop QA»).",
            };
    }

    // ── Story closure hook ───────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly Regex IacFile = new(@"\.(tf|tfvars|bicep|bicepparam)$|(^|/)(terraform|infra|infrastructure|iac)/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The infrastructure files of the evidence (non-production): what a story must touch to need the smoke test.</summary>
    public static IReadOnlySet<string> Files(InfrastructureEvidence? evidence)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (evidence is null) return set;
        var i = InfrastructureProduction.Hide(evidence);
        foreach (var f in i.Resources.Select(r => r.File).Concat(i.Modules.Select(m => m.File)).Concat(i.Variables.Select(v => v.File)).Concat(i.Variables.SelectMany(v => v.Values.Select(x => x.File)))
                     .Concat(i.Environments.SelectMany(e => e.Files)).Concat(i.Outputs.Select(o => o.File)).Concat(i.Providers.Select(p => p.File)).Concat(i.Backends.Select(b => b.File)))
            if (!string.IsNullOrWhiteSpace(f)) set.Add(Normalize(f));
        return set;
    }

    private static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');

    /// <summary>Does a story that changes <paramref name="changedPaths"/> touch the infrastructure? A file the Terraform evidence holds, or an
    /// infrastructure-as-code file by its type or folder. Production files never count and are never named.</summary>
    public static InfraStoryImpactResult StoryImpact(InfrastructureEvidence? evidence, IReadOnlyList<string>? changedPaths)
    {
        var known = Files(evidence);
        var hits = new List<string>();
        foreach (var raw in changedPaths ?? [])
        {
            var p = Normalize(raw);
            if (p.Length == 0 || InfrastructureProduction.Marked(p)) continue;
            if (known.Contains(p) || known.Any(k => p.EndsWith("/" + k, StringComparison.OrdinalIgnoreCase) || k.EndsWith("/" + p, StringComparison.OrdinalIgnoreCase)) || IacFile.IsMatch(p)) hits.Add(p);
        }
        if (hits.Count == 0) return new(false, [], null);
        var reasons = new List<string> { $"changes infrastructure ({string.Join(", ", hits.Take(3))}{(hits.Count > 3 ? $" and {hits.Count - 3} more" : "")})" };
        return new(true, reasons, $"Run «{InfrastructureReviewNames.SmokePlanName}» (Infrastructure Review › Testplan) before closing the story.");
    }
}
