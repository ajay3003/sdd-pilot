using System.Text.RegularExpressions;
using BirkNext.SourceArchitecture;
using BirkNext.SourceDomains;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>What a fact on the «Per environment» view is about (one folding group each).</summary>
public enum InfraSection { Addresses, Apps, MessagingAndData, Access, Reachability, Secrets }

/// <summary>Declared: a literal in Terraform. Computed: built from an expression we do not evaluate (shown with the expression).
/// Derived: the provider's default host name for a declared name (not declared, never contacted).</summary>
public enum InfraValueState { Declared, Computed, Derived }

/// <summary>Which Target Environment field an address could fill.</summary>
public enum InfraAddressUse { None, Frontend, Api }

/// <summary>How a configured Target Environment value compares with what Terraform declares for that environment.</summary>
public enum InfraCompareState { Matches, Differs, NotConfigured, OnlyComputed, NothingDeclared }

/// <summary>One fact of one environment: a name or value with where it is declared (file:line) and what it means for a tester.</summary>
public sealed record InfraFact(InfraSection Section, string Name, string Kind, string? Value, InfraValueState State, string File, int Line,
    string? ResourceId = null, string? Note = null, InfraAddressUse Use = InfraAddressUse.None, string? Basis = null)
{
    /// <summary>What the page shows as the value: the literal, «Computed: …» with the expression, or the derived host.</summary>
    public string Display => State == InfraValueState.Computed ? $"Computed: {Value}" : Value ?? "";
    public string Location => File.Length == 0 ? "" : Line > 0 ? $"{File}:{Line}" : File;
    /// <summary>An absolute URL the page may offer for a Target Environment (declared or derived literals only).</summary>
    public string? Url => State == InfraValueState.Computed || Value is null || Value.Contains(' ') ? null
        : Uri.TryCreate(Value, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? Value
        : Regex.IsMatch(Value, @"^[A-Za-z0-9][A-Za-z0-9.\-]*\.[A-Za-z]{2,}$") ? $"https://{Value}" : null;
}

/// <summary>One environment of the «Per environment» view (QA first), or «Not tied to an environment».</summary>
public sealed record InfraEnvironmentGroup(string Key, string Label, SourceEnvironmentLabel? Environment, int Order, string Basis, IReadOnlyList<InfraFact> Facts)
{
    public IEnumerable<InfraFact> In(InfraSection section) => Facts.Where(f => f.Section == section);
    public int Count(InfraSection section) => Facts.Count(f => f.Section == section);
    public bool Tied => Environment is not null;
}

/// <summary>One configured Target Environment field compared with this environment's declared addresses (the shared comparer decides).</summary>
public sealed record InfraTargetComparison(string TargetId, string TargetName, string Field, string FieldLabel, string? Configured, IReadOnlyList<string> Declared,
    InfraCompareState State, string Detail);

/// <summary>
/// 2026-12-14 (Infrastructure overhaul; user: «Show QA related information, URLs, other details etc.»): turns the stored Terraform evidence into
/// the «Per environment» view — QA first, then TT02/test, then the others, and «Not tied to an environment» last. Production is never here:
/// the evidence passes <see cref="InfrastructureProduction.Hide(InfrastructureEvidence)"/> first (the API already applied it; it is idempotent).
/// Everything is «Declared in Terraform»: declared is not proof that it exists, answers or is permitted. Nothing is contacted.
/// </summary>
public static class InfrastructureEnvironmentPresentation
{
    public const string NotTiedKey = "not-tied";
    public const string NotTiedLabel = "Not tied to an environment";
    public const string Declared = "Declared in Terraform";
    public const string DeclaredTooltip = "Found in the imported Terraform. Declared is not proof that it exists, answers or is permitted; BirkNext never contacts it.";

    private static readonly string[] AppTypes = ["azurerm_linux_web_app", "azurerm_windows_web_app", "azurerm_linux_function_app", "azurerm_windows_function_app", "azurerm_app_service", "azurerm_function_app"];

    /// <summary>Display order: QA, TT02/test, staging, development, local, others; production never appears (it is removed before).</summary>
    public static int Order(SourceEnvironmentLabel? e) => e is null ? 99 : e.Kind switch
    {
        SourceEnvironmentKind.QA => 0,
        SourceEnvironmentKind.Test => Regex.IsMatch(e.Raw, @"^(tt|at)\d{2}$", RegexOptions.IgnoreCase) ? 1 : 2,
        SourceEnvironmentKind.Staging => 3,
        SourceEnvironmentKind.Development => 4,
        SourceEnvironmentKind.Local => 5,
        _ => 6,
    };

    public static string Label(SourceEnvironmentLabel e) => e.Raw.Length == 0 ? SourceDomainText.Label(e)
        : e.Raw.Length <= 4 ? e.Raw.ToUpperInvariant() : char.ToUpperInvariant(e.Raw[0]) + e.Raw[1..];

    public static string Key(SourceEnvironmentLabel e) => $"{e.Kind}-{e.Raw}".ToLowerInvariant();

    private static readonly Regex SecretShape = new(
        @"(accountkey|sharedaccesskey|sharedaccesssignature|password|pwd|sig|secret|token|apikey|client_secret)\s*=|-----BEGIN|\beyJ[A-Za-z0-9_\-]{8,}\.",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex LongOpaque = new(@"^[A-Za-z0-9+/=_\-]{32,}$");
    private static readonly Regex Guid = new(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$");

    public const string Masked = "[masked: looks like a secret]";

    /// <summary>Masks anything shaped like a secret (key=, SAS signature, token, private key, long opaque string). Names stay; values never show.</summary>
    public static string? Mask(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var v = value.Trim();
        if (Guid.IsMatch(v)) return value;
        if (SecretShape.IsMatch(v)) return Masked;
        if (LongOpaque.IsMatch(v) && v.Any(char.IsDigit) && v.Any(char.IsLetter) && !v.Contains('-')) return Masked;
        return value;
    }

    /// <summary>The environments and their facts, QA first. Production is removed first by the shared rule.</summary>
    public static IReadOnlyList<InfraEnvironmentGroup> Groups(InfrastructureEvidence evidence)
    {
        var i = InfrastructureProduction.Hide(evidence);
        var groups = new Dictionary<string, (SourceEnvironmentLabel? Env, string Basis, List<InfraFact> Facts)>(StringComparer.Ordinal);
        void Ensure(SourceEnvironmentLabel? env, string basis)
        {
            var key = env is null ? NotTiedKey : Key(env);
            if (!groups.ContainsKey(key)) groups[key] = (env, basis, []);
        }
        foreach (var e in i.Environments.Where(e => e.Label.Kind != SourceEnvironmentKind.Default)) Ensure(e.Label, e.Basis);

        var byId = i.Resources.ToDictionary(r => r.Id, StringComparer.Ordinal);
        string? ResourceGroup(InfrastructureResource r, SourceEnvironmentLabel? env) =>
            i.Dependencies.Where(d => d.FromId == r.Id && byId.TryGetValue(d.ToId, out var t) && t.ResourceType == "azurerm_resource_group")
                .Select(d => NameIn(byId[d.ToId], env)).FirstOrDefault(n => n is not null);

        foreach (var r in i.Resources.Where(r => r.Kind == "resource"))
            foreach (var (env, name, basis) in Memberships(r))
            {
                Ensure(env, basis);
                groups[env is null ? NotTiedKey : Key(env)].Facts.AddRange(Facts(i, r, env, name, basis, ResourceGroup(r, env)));
            }

        // Access: a declared assignment belongs where its scope is deployed (else where the assignment itself is).
        foreach (var a in i.AccessAssignments)
        {
            var owner = a.ScopeReference is { } s && byId.TryGetValue(s, out var scoped) ? scoped : byId.GetValueOrDefault(a.ResourceId);
            var envs = owner is null ? [(null, "", "")] : Memberships(owner).ToList();
            foreach (var (env, _, basis) in envs)
            {
                Ensure(env, basis);
                var who = a.PrincipalReference is { } p ? Short(byId.TryGetValue(p, out var pr) ? NameIn(pr, env) ?? pr.LogicalName : p) : "Not resolved";
                var where = a.ScopeReference is { } sc ? Short(byId.TryGetValue(sc, out var sr) ? NameIn(sr, env) ?? sr.LogicalName : sc) : "Not resolved";
                var assignment = byId.GetValueOrDefault(a.ResourceId);
                groups[env is null ? NotTiedKey : Key(env)].Facts.Add(new(InfraSection.Access, $"{who} may act as {a.Role ?? "an unresolved role"}", "Role assignment",
                    $"on {where}", InfraValueState.Declared, assignment?.File ?? "", assignment?.Line ?? 0, a.ResourceId, a.RuntimeState));
            }
        }

        // Address-like outputs are computed by Terraform at apply time: shown with what they read, never as a URL.
        foreach (var o in i.Outputs.Where(o => !o.Sensitive && Regex.IsMatch(o.Name, "(url|uri|fqdn|host|hostname|endpoint)$", RegexOptions.IgnoreCase)))
        {
            Ensure(null, "");
            groups[NotTiedKey].Facts.Add(new(InfraSection.Addresses, o.Name, "Output", o.References.Count == 0 ? "(expression)" : string.Join(", ", o.References.Select(Short)),
                InfraValueState.Computed, o.File, o.Line, Note: "Known only after Terraform runs; open the deployed resource to read it."));
        }

        return [.. groups.Select(g => new InfraEnvironmentGroup(g.Key, g.Value.Env is { } env ? Label(env) : NotTiedLabel, g.Value.Env, Order(g.Value.Env), g.Value.Basis,
                g.Value.Facts.DistinctBy(f => (f.Section, f.Name, f.Kind, f.Value, f.Location)).ToList()))
            .OrderBy(g => g.Order).ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Where a resource belongs: its environment folder, the environments whose tfvars name it or its addresses, an environment its
    /// own name states (inferred), else «Not tied to an environment». Never guessed further.</summary>
    public static IEnumerable<(SourceEnvironmentLabel? Env, string? Name, string Basis)> Memberships(InfrastructureResource r)
    {
        var found = new List<(SourceEnvironmentLabel?, string?, string)>();
        if (r.Environment is { } folder) found.Add((folder, r.DeclaredName, "environment folder"));
        foreach (var n in r.EnvironmentNames) found.Add((n.Environment, n.Name, n.Basis));
        foreach (var s in r.EnvironmentSettings.Where(s => r.EnvironmentNames.All(n => n.Environment != s.Environment)))
            found.Add((s.Environment, r.DeclaredName, s.Basis));
        if (found.Count == 0 && SourceEnvironments.FromName(r.DeclaredName) is { } named) found.Add((named, r.DeclaredName, "resource name (inferred)"));
        if (found.Count == 0) found.Add((null, r.DeclaredName, "declared once"));
        return found.DistinctBy(f => f.Item1 is null ? "" : Key(f.Item1));
    }

    private static string? NameIn(InfrastructureResource r, SourceEnvironmentLabel? env) =>
        env is not null && r.EnvironmentNames.FirstOrDefault(n => n.Environment == env) is { } n ? n.Name : r.DeclaredName;

    private static string Short(string id) => id.Contains('/') ? id[(id.LastIndexOf('/') + 1)..] : id;

    private static IEnumerable<InfraFact> Facts(InfrastructureEvidence i, InfrastructureResource r, SourceEnvironmentLabel? env, string? envName, string basis, string? resourceGroup)
    {
        var name = Mask(envName ?? r.DeclaredName) ?? $"{r.LogicalName} (name computed)";
        var kind = InfrastructureIdentity.Kind(r);
        var isApi = kind == InfrastructureResourceKind.ApiGateway || Regex.IsMatch(name, @"(^|[-_.])api([-_.]|$)", RegexOptions.IgnoreCase);
        var use = isApi ? InfraAddressUse.Api : InfraAddressUse.Frontend;

        // Addresses: per-environment literals first; a setting that varies per environment is never shown with another environment's value.
        foreach (var s in r.Settings.Where(s => s.Area == "Address"))
        {
            var perEnv = r.EnvironmentSettings.Where(x => x.Key == s.Key).ToList();
            if (env is not null && perEnv.FirstOrDefault(x => x.Environment == env) is { } mine)
                yield return new(InfraSection.Addresses, name, $"{r.CategoryDetail} · {s.Key}", Mask(mine.Value), InfraValueState.Declared, r.File, r.Line, r.Id, Basis: mine.Basis, Use: use);
            else if (perEnv.Count == 0 || env is null)
            {
                var computed = s.Value.StartsWith("computed: ", StringComparison.Ordinal);
                yield return new(InfraSection.Addresses, name, $"{r.CategoryDetail} · {s.Key}", Mask(computed ? s.Value["computed: ".Length..] : s.Value),
                    computed ? InfraValueState.Computed : InfraValueState.Declared, r.File, r.Line, r.Id,
                    computed ? "Built from an expression; BirkNext does not evaluate it." : null, computed ? InfraAddressUse.None : use, basis);
            }
        }
        // App Service / Functions / API Management default host names, when the name is a plain literal.
        var plain = envName is { } n0 && Regex.IsMatch(n0, @"^[a-z0-9][a-z0-9\-]{1,58}$", RegexOptions.IgnoreCase) ? n0 : null;
        if (plain is not null && AppTypes.Contains(r.ResourceType))
            yield return new(InfraSection.Addresses, name, $"{r.CategoryDetail} · default host name", $"https://{plain}.azurewebsites.net", InfraValueState.Derived, r.File, r.Line, r.Id,
                "Derived: Azure's default host name for this name. Not declared; a custom domain or access restriction may apply.", use, basis);
        if (plain is not null && r.ResourceType == "azurerm_api_management")
            yield return new(InfraSection.Addresses, name, "API Management gateway", $"https://{plain}.azure-api.net", InfraValueState.Derived, r.File, r.Line, r.Id,
                "Derived: the default gateway host for this name. Not declared.", InfraAddressUse.Api, basis);

        var where = resourceGroup is null ? null : $"Resource group {resourceGroup}";
        switch (r.Category)
        {
            case InfrastructureCategory.Compute or InfrastructureCategory.ApiGateway:
                yield return new(InfraSection.Apps, name, r.CategoryDetail, where, InfraValueState.Declared, r.File, r.Line, r.Id, Basis: basis);
                break;
            case InfrastructureCategory.Messaging or InfrastructureCategory.Database or InfrastructureCategory.Storage or InfrastructureCategory.Cache:
                yield return new(InfraSection.MessagingAndData, name, r.CategoryDetail, where, InfraValueState.Declared, r.File, r.Line, r.Id, Basis: basis);
                break;
            case InfrastructureCategory.SecretStore:
                yield return new(InfraSection.Secrets, name, r.CategoryDetail, "Name only: values are never read", InfraValueState.Declared, r.File, r.Line, r.Id, Basis: basis);
                break;
            case InfrastructureCategory.Identity:
                yield return new(InfraSection.Access, name, r.CategoryDetail, "Managed identity", InfraValueState.Declared, r.File, r.Line, r.Id, Basis: basis);
                break;
        }
        if (r.Settings.FirstOrDefault(s => s.Key == "identity.type") is { } identity)
            yield return new(InfraSection.Access, name, "Identity", $"{identity.Value} identity", InfraValueState.Declared, r.File, r.Line, r.Id,
                "The app signs in to other services as itself; what it may do is in its role assignments.");

        foreach (var fact in Reachability(r, name)) yield return fact;
    }

    /// <summary>Settings that limit who can reach a resource, each with one plain line of what it means for a tester.</summary>
    private static IEnumerable<InfraFact> Reachability(InfrastructureResource r, string name)
    {
        InfraFact F(string kind, string value, string note) => new(InfraSection.Reachability, name, kind, value, InfraValueState.Declared, r.File, r.Line, r.Id, note);
        foreach (var s in r.Settings)
        {
            if (s.Key is "public_network_access_enabled" && s.Value == "false" || s.Key == "public_network_access" && s.Value.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                yield return F("Public network access off", s.Value, $"{name} only answers inside its private network: test from the office network or VPN, or it will not answer.");
            else if (s.Key == "ip_restriction.rules")
                yield return F("IP restrictions", $"{s.Value} rule(s)", $"{name} may only answer from listed networks, e.g. the office network or VPN.");
            else if (s.Key.EndsWith("ip_restriction_default_action", StringComparison.Ordinal) && s.Value == "Deny")
                yield return F("IP restrictions", "Deny by default", $"{name} refuses everyone not explicitly allowed.");
            else if (s.Key is "virtual_network_subnet_id" or "vnet_route_all_enabled" && s.Value != "false")
                yield return F("VNet integration", "Declared", $"{name} reaches other services through a virtual network (outbound).");
            else if (s.Key == "ingress.external_enabled" && s.Value == "false")
                yield return F("Internal ingress only", "false", $"{name} is reachable only inside its container environment, not from your browser.");
            else if (s.Key == "internal_load_balancer_enabled" && s.Value == "true")
                yield return F("Internal load balancer", "true", "Apps here are reachable only on the private network.");
            else if (s.Key is "network_rules.default_action" or "network_acls.default_action" && s.Value == "Deny")
                yield return F("Network rules", "Deny by default", $"{name} only accepts listed networks and services.");
        }
        if (r.ResourceType == "azurerm_private_endpoint")
            yield return F("Private endpoint", "Declared", "A service is reached through a private address: from outside the network it may not answer.");
    }

    /// <summary>The headline and count tags from the same numbers (the headline never says more than the tags).</summary>
    public static (string Headline, CheckState Status, IReadOnlyList<StatusCount> Counts) Summary(InfrastructureEvidence evidence, IReadOnlyList<InfraEnvironmentGroup> groups)
    {
        var i = InfrastructureProduction.Hide(evidence);
        var resources = i.Resources.Count(r => r.Kind == "resource");
        var environments = groups.Count(g => g.Tied);
        var addresses = groups.Sum(g => g.In(InfraSection.Addresses).Count(f => f.State != InfraValueState.Computed));
        var computed = groups.Sum(g => g.In(InfraSection.Addresses).Count(f => f.State == InfraValueState.Computed));
        var qa = groups.FirstOrDefault(g => g.Environment?.Kind == SourceEnvironmentKind.QA);
        var partial = i.Status == SourceDomainStatus.Partial || i.UnresolvedReferences.Count > 0;
        var headline = resources == 0
            ? "Terraform declares no resources in this source"
            : $"{resources} resource{(resources == 1 ? "" : "s")} declared in Terraform, {environments} environment{(environments == 1 ? "" : "s")}"
              + (qa is null ? " — no QA environment found" : $" — QA: {qa.In(InfraSection.Addresses).Count(f => f.State != InfraValueState.Computed)} address(es)")
              + (partial ? " · partly read" : "");
        var counts = new List<StatusCount>
        {
            new($"{resources} resources", CheckState.Info, DeclaredTooltip, "sd-infra-count-resources"),
            new($"{environments} environments", CheckState.Info, "Environments named by tfvars, folders, workspaces or resource names. Production is not shown.", "sd-infra-count-environments"),
            new($"{addresses} addresses", CheckState.Info, "Host names and URLs declared in Terraform, or derived from a declared name.", "sd-infra-count-addresses"),
        };
        if (computed > 0) counts.Add(new($"{computed} computed", CheckState.NotRun, "Addresses built from expressions; BirkNext does not evaluate them.", "sd-infra-count-computed"));
        if (i.UnresolvedReferences.Count > 0) counts.Add(new($"{i.UnresolvedReferences.Count} unresolved", CheckState.Warning, "References that could not be followed statically.", "sd-infra-count-unresolved"));
        if (i.ProductionHidden > 0) counts.Add(new($"{i.ProductionHidden} hidden", CheckState.Info, InfrastructureProduction.HiddenNote(i.ProductionHidden), "sd-infra-count-hidden"));
        return (headline, partial ? CheckState.Warning : CheckState.Info, counts);
    }

    /// <summary>The Target Environments that are this environment: by type (QA, Test, Development, Local, RC = staging) or by a name token
    /// (e.g. «Shop TT02»). Production targets are never compared.</summary>
    public static IEnumerable<TargetEnvironment> TargetsFor(InfraEnvironmentGroup group, IEnumerable<TargetEnvironment> targets)
    {
        if (group.Environment is not { } env) yield break;
        foreach (var t in targets)
        {
            if (t.EnvironmentType == FrontendEnvironmentType.Production || InfrastructureProduction.Marked(t.Name)) continue;
            var byType = t.EnvironmentType switch
            {
                FrontendEnvironmentType.QA => SourceEnvironmentKind.QA, FrontendEnvironmentType.Test => SourceEnvironmentKind.Test,
                FrontendEnvironmentType.Development => SourceEnvironmentKind.Development, FrontendEnvironmentType.Local => SourceEnvironmentKind.Local,
                FrontendEnvironmentType.RC => SourceEnvironmentKind.Staging, _ => (SourceEnvironmentKind?)null,
            };
            var byName = SourceEnvironments.FromName(t.Name);
            if ((byName?.Kind ?? byType) != env.Kind) continue;
            // «Shop TT02» is the TT02 group, not every test group; a Test-type target without a name token matches any test group.
            if (byName is not null && Order(byName) != Order(env)) continue;
            yield return t;
        }
    }

    /// <summary>Configured Frontend URL and REST base URL of each matching Target Environment against the declared addresses, by the shared
    /// comparer (<see cref="SourceInfrastructureComparer.Evaluate"/>: same host normalization as Integrations). Read-only.</summary>
    public static IReadOnlyList<InfraTargetComparison> Compare(InfraEnvironmentGroup group, IEnumerable<TargetEnvironment> targets)
    {
        var result = new List<InfraTargetComparison>();
        var addresses = group.In(InfraSection.Addresses).ToList();
        foreach (var t in TargetsFor(group, targets))
            foreach (var (field, label, configured, use) in new[] { ("frontend", "Frontend URL", t.FrontendBaseUrl, InfraAddressUse.Frontend), ("api", "API base URL", t.RestBaseUrl, InfraAddressUse.Api) })
            {
                var literal = addresses.Where(a => a.Url is not null).ToList();
                var preferred = literal.Where(a => a.Use == use).ToList();
                var pool = preferred.Count > 0 ? preferred : literal;
                var candidates = pool.Select(a => new SourceResourceCandidate(a.ResourceId ?? "", a.Url!, InfrastructureResourceKind.Unknown, a.Kind, group.Environment,
                    a.Basis ?? Declared, a.File, a.Line, a.State == InfraValueState.Derived ? ArchitectureEvidenceState.Inferred : ArchitectureEvidenceState.Confirmed)).ToList();
                var evaluated = SourceInfrastructureComparer.Evaluate(new SourceInfrastructureComparison { Field = label, ConfiguredValue = configured, Candidates = candidates });
                var hasConfigured = !string.IsNullOrWhiteSpace(configured);
                var state = candidates.Count == 0 ? addresses.Any(a => a.State == InfraValueState.Computed) ? InfraCompareState.OnlyComputed : InfraCompareState.NothingDeclared
                    : !hasConfigured ? InfraCompareState.NotConfigured
                    : evaluated.State == SourceComparisonState.Matches ? InfraCompareState.Matches : InfraCompareState.Differs;
                var detail = state switch
                {
                    InfraCompareState.Matches => $"The configured {label} matches what Terraform declares for {group.Label}.",
                    InfraCompareState.Differs => $"Configured and declared differ. Check which one is right before you test; nothing is changed for you.",
                    InfraCompareState.NotConfigured => $"{t.Name} has no {label}. You can use a declared address below; it asks first.",
                    InfraCompareState.OnlyComputed => "Terraform computes these addresses, so they cannot be compared. Open the deployed resource to read them.",
                    _ => $"Terraform declares no address for {group.Label}.",
                };
                result.Add(new(t.Id, t.Name, field, label, configured, candidates.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), state, detail));
            }
        return result;
    }

    public static string Label(InfraCompareState s) => s switch
    {
        InfraCompareState.Matches => "Matches", InfraCompareState.Differs => "Differs", InfraCompareState.NotConfigured => "Not configured",
        InfraCompareState.OnlyComputed => "Computed only", _ => "Nothing declared",
    };

    public static CheckState Status(InfraCompareState s) => s switch
    {
        InfraCompareState.Matches => CheckState.Passed, InfraCompareState.Differs => CheckState.Warning, _ => CheckState.Info,
    };

    // ── Deep links: the twelve views before the overhaul map onto four tabs plus the group they open ─────────────────────────────
    public static readonly (string Key, string Text)[] TabKeys = [("environments", "Per environment"), ("resources", "Resources"), ("access", "Access & network"), ("evidence", "Evidence & changes")];

    /// <summary>The tab and the group to open for a «tab» value: a new key, an old view name («Identity & RBAC») or its old slug («identity»).</summary>
    public static (string Tab, string? Group) Resolve(string? value)
    {
        var v = (value ?? "").Trim().ToLowerInvariant().Replace("%20", " ");
        return v switch
        {
            "environments" or "per environment" or "overview" or "" => ("environments", null),
            "resources" => ("resources", "resources"),
            "dependencies" => ("resources", "dependencies"),
            "messaging" => ("resources", "messaging"),
            "datastores" => ("resources", "datastores"),
            "observability" => ("resources", "observability"),
            "access" or "access & network" => ("access", "assignments"),
            "identity" or "identity & rbac" => ("access", "assignments"),
            "networking" => ("access", "network"),
            "evidence" or "evidence & changes" => ("evidence", "sources"),
            "variables" => ("evidence", "variables"),
            "automation" or "automation & checks" => ("evidence", "automation"),
            "changes" => ("evidence", "changes"),
            _ => ("environments", null),
        };
    }
}
