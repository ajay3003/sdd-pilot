using System.Text.RegularExpressions;

namespace BirkNext.SourceDomains;

// ── «Don't show production infrastructure» (user decision, 2026-12-14) ───────────────────────────────────────────────────────
// The ONE rule that removes production from Infrastructure evidence before anybody sees it. The backend applies it at read time to every
// snapshot it sends (the stored analysis stays complete and nothing is re-analysed); the page applies the same rule again, which changes
// nothing on evidence that was already filtered. There is no switch to reveal production.
//   Production = an environment Terraform or its name marks as production (prod, production, prd, live), and anything whose name, file path,
//   variables or settings carry such a marker. Ambiguous markers (a token that starts or ends with «prod»/«prd», e.g. «prod01», «appprod»,
//   «nonprod», «product») count as production: when we cannot tell, it is hidden. «preprod»/«staging» are not production.

public static class InfrastructureProduction
{
    /// <summary>The one plain line the page shows.</summary>
    public const string Notice = "Production is not shown.";
    public const string NoticeTooltip = "BirkNext never shows production infrastructure. Production environments, and anything whose name, file path, variables or settings may belong to production, are removed before the page gets the analysis.";

    public static string HiddenNote(int count) => count == 1
        ? "1 resource hidden because it may belong to production."
        : $"{count} resources hidden because they may belong to production.";

    private static readonly HashSet<string> Exact = new(StringComparer.Ordinal) { "prod", "production", "prd", "live", "prods", "productions" };
    private static readonly HashSet<string> NotProduction = new(StringComparer.Ordinal) { "preprod", "preprd", "preproduction" };

    /// <summary>Whether a text (a name, path, value or expression) carries a production marker, ambiguous ones included.</summary>
    public static bool Marked(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var token in Regex.Split(text.ToLowerInvariant(), "[^a-z0-9]+"))
        {
            if (token.Length < 3 || NotProduction.Contains(token)) continue;
            if (Exact.Contains(token)) return true;
            var letters = token.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            if (Exact.Contains(letters)) return true;
            if (token.StartsWith("prod", StringComparison.Ordinal) || token.StartsWith("prd", StringComparison.Ordinal)) return true;
            if (letters.EndsWith("prod", StringComparison.Ordinal) || letters.EndsWith("prd", StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>Whether an environment is production (its normalized kind or its raw label).</summary>
    public static bool IsProduction(SourceEnvironmentLabel? environment) =>
        environment is { } e && (e.Kind == SourceEnvironmentKind.Production || Marked(e.Raw));

    private static bool Any(params string?[] texts) => texts.Any(Marked);

    /// <summary>The evidence domains with production removed from Infrastructure and from the Terraform variable files the Configuration domain
    /// also reads (a prod.tfvars value is infrastructure, wherever it is listed). Null stays null.</summary>
    public static SourceEvidenceDomainsSnapshot? Hide(SourceEvidenceDomainsSnapshot? evidence)
    {
        if (evidence is null) return null;
        static bool Terraform(string? technologyOrPath) => technologyOrPath is { } t
            && (t.StartsWith("Terraform", StringComparison.Ordinal) || t.EndsWith(".tf", StringComparison.OrdinalIgnoreCase) || t.EndsWith(".tfvars", StringComparison.OrdinalIgnoreCase));
        var c = evidence.Configuration;
        var files = c.Files.Where(f => !(Terraform(f.Technology) && (IsProduction(f.Environment) || Marked(f.Path)))).ToList();
        var configuration = c with
        {
            Files = files,
            Entries = [.. c.Entries.Where(x => !(Terraform(x.Technology) && (IsProduction(x.Environment) || Marked(x.File))))],
            Conflicts = [.. c.Conflicts.Where(x => !x.Files.Any(f => Terraform(f) && Marked(f)))],
        };
        var values = evidence.ConfigurationValues is { } v
            ? v with { Values = [.. v.Values.Where(x => !((x.EvidenceKind == SourceConfigurationEvidenceKind.InfrastructureAsCode || Terraform(x.Artifact))
                && (x.Environment == SourceEnvironmentRole.Production || Any(x.Value, x.Artifact, x.Location, x.Basis, x.Scope))))] }
            : null;
        // File role examples name files; a production Terraform file is not named (the count stays: it is a count, not a detail).
        var roles = evidence.FileRoles.Select(r => r.Role is SourceFileRole.InfrastructureAsCode or SourceFileRole.Configuration
            ? r with { Examples = [.. r.Examples.Where(x => !(Terraform(x) && Marked(x)))] } : r).ToList();
        // Cross-domain: no production environment mapping, and no link to or from a production infrastructure declaration.
        var infrastructure = Hide(evidence.Infrastructure);
        var kept = infrastructure.Resources.Select(r => r.Id).Concat(infrastructure.Modules.Select(m => m.Id)).ToHashSet(StringComparer.Ordinal);
        var removed = evidence.Infrastructure.Resources.Select(r => r.Id).Concat(evidence.Infrastructure.Modules.Select(m => m.Id)).Where(id => !kept.Contains(id)).ToHashSet(StringComparer.Ordinal);
        var x = evidence.CrossDomain;
        var crossDomain = x with
        {
            EnvironmentMappings = [.. x.EnvironmentMappings.Where(m => m.Kind != SourceEnvironmentKind.Production && !m.RawLabels.Any(Marked))
                .Select(m => m with { ConfigurationFiles = [.. m.ConfigurationFiles.Where(f => !Marked(f))], InfrastructureFiles = [.. m.InfrastructureFiles.Where(f => !Marked(f))] })],
            Links = [.. x.Links.Where(l => !removed.Contains(l.FromId) && !(l.ToId is { } to && removed.Contains(to))
                && !(Any(l.FromLabel, l.ToLabel, l.Basis) && (kept.Contains(l.FromId) || (l.ToId is { } t && kept.Contains(t)))))],
        };
        return evidence with { Infrastructure = infrastructure, Configuration = configuration, ConfigurationValues = values, FileRoles = roles, CrossDomain = crossDomain };
    }

    /// <summary>
    /// Infrastructure evidence without production: production resources and every fact about them (dependencies, access, endpoint wiring),
    /// production environments and their variable files, values and names, and every other item that carries a production marker. A kept
    /// resource keeps its non-production names and addresses only. Idempotent.
    /// </summary>
    public static InfrastructureEvidence Hide(InfrastructureEvidence e)
    {
        if (e.ProductionFiltered) return e;

        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var resources = new List<InfrastructureResource>();
        foreach (var r in e.Resources)
        {
            var otherEnvironments = r.EnvironmentNames.Any(n => !IsProduction(n.Environment)) || r.EnvironmentSettings.Any(s => !IsProduction(s.Environment));
            var onlyProduction = !otherEnvironments && (r.EnvironmentNames.Count > 0 || r.EnvironmentSettings.Count > 0);
            // Built from a production variable (var.prod_subnet_id …): it may belong to production.
            var productionVariable = r.Settings.Any(s => Marked(s.Value) && s.Value.Contains("var.", StringComparison.Ordinal));
            if (IsProduction(r.Environment) || onlyProduction || productionVariable || Any(r.Id, r.File, r.LogicalName, r.ModulePath)
                || (Marked(r.DeclaredName) && !otherEnvironments))
            {
                hidden.Add(r.Id);
                continue;
            }
            // Deployed to QA/test as well: its default (production-looking) name goes, its other environments' names stay.
            resources.Add(Marked(r.DeclaredName) ? r with { DeclaredName = null, DeclaredNameResolved = false } : r);
        }
        var resourceCount = hidden.Count;
        foreach (var m in e.Modules.Where(m => Any(m.Id, m.Name, m.Source, m.File, m.ResolvedPath, m.DeploymentName))) hidden.Add(m.Id);
        // A kept resource never points at a hidden one: settings that reference production are dropped.
        bool Gone(string? text) => text is not null && (Marked(text) || hidden.Any(h => text.Contains(h, StringComparison.Ordinal)));
        resources = [.. resources.Select(r => r with
        {
            Settings = [.. r.Settings.Where(s => !Gone(s.Key) && !Gone(s.Value))],
            TagKeys = [.. r.TagKeys.Where(t => !Marked(t))],
            EnvironmentNames = [.. r.EnvironmentNames.Where(n => !IsProduction(n.Environment) && !Any(n.Name, n.Basis))],
            EnvironmentSettings = [.. r.EnvironmentSettings.Where(s => !IsProduction(s.Environment) && !Any(s.Value, s.Basis))],
            InstanceExpression = Marked(r.InstanceExpression) ? "(expression mentions production; not shown)" : r.InstanceExpression,
        })];

        var modules = e.Modules.Where(m => !hidden.Contains(m.Id)).Select(m => m with { Inputs = [.. m.Inputs.Where(i => !Marked(i))] }).ToList();

        var variables = e.Variables.Where(v => !Any(v.Name, v.File)).Select(v =>
        {
            var marked = Marked(v.SafeDefault);
            return v with
            {
                SafeDefault = marked ? null : v.SafeDefault,
                DefaultState = marked ? "redacted" : v.DefaultState,
                Values = [.. v.Values.Where(x => !IsProduction(x.Environment) && !Any(x.File, x.SafeValue))],
            };
        }).ToList();

        var scripts = e.Scripts.Where(s => !Any(s.Id, s.Path)).Select(s => s with
        {
            Inputs = [.. s.Inputs.Where(i => !Marked(i.Value))],
            Outputs = [.. s.Outputs.Where(o => !Marked(o.Path))],
            CliArguments = [.. s.CliArguments.Where(a => !Marked(a))],
            EnvironmentVariables = [.. s.EnvironmentVariables.Where(v => !Marked(v.Name))],
            LocalIncludes = [.. s.LocalIncludes.Where(i => !Marked(i))],
            Capabilities = [.. s.Capabilities.Where(c => !Marked(c.Detail))],
        }).ToList();
        var scriptIds = scripts.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);

        return e with
        {
            ProductionFiltered = true,
            ProductionHidden = resourceCount,
            Resources = resources,
            Modules = modules,
            Variables = variables,
            Locals = [.. e.Locals.Where(l => !Marked(l))],
            Outputs = [.. e.Outputs.Where(o => !Any(o.Name, o.File) && !o.References.Any(Gone))],
            Providers = [.. e.Providers.Where(p => !Marked(p.File))],
            Backends = [.. e.Backends.Where(b => !Marked(b.File))],
            Dependencies = [.. e.Dependencies.Where(d => !hidden.Contains(d.FromId) && !hidden.Contains(d.ToId) && !Any(d.FromId, d.ToId, d.File))],
            Environments = [.. e.Environments.Where(x => !IsProduction(x.Label)).Select(x => x with { Files = [.. x.Files.Where(f => !Marked(f))] })],
            AccessAssignments = [.. e.AccessAssignments.Where(a => !hidden.Contains(a.ResourceId) && !Gone(a.ResourceId) && !Gone(a.Role) && !Gone(a.ScopeReference) && !Gone(a.PrincipalReference))],
            EndpointInjections = [.. e.EndpointInjections.Where(i => !hidden.Contains(i.FromId) && !hidden.Contains(i.ToId) && !Any(i.FromId, i.ToId, i.Key, i.File))],
            UnresolvedReferences = [.. e.UnresolvedReferences.Where(u => !Marked(u))],
            Diagnostics = [.. e.Diagnostics.Where(d => !Any(d.File, d.Message))],
            Limitations = [.. e.Limitations.Where(l => !Marked(l))],
            RequiredVersions = [.. e.RequiredVersions.Where(r => !Any(r.Directory, r.File))],
            LockedProviders = [.. e.LockedProviders.Where(l => !Any(l.Directory, l.File))],
            RemoteStates = [.. e.RemoteStates.Where(r => !Any(r.Id, r.Name, r.UsedBy, r.SourceLayer, r.StateLocation, r.File))
                .Select(r => r with { ReferencedOutputs = [.. r.ReferencedOutputs.Where(o => !Marked(o))], OutputsNotDeclared = [.. r.OutputsNotDeclared.Where(o => !Marked(o))] })],
            ExcludedFiles = [.. e.ExcludedFiles.Where(x => !Marked(x.Path))],
            Scripts = scripts,
            OtherScripts = [.. e.OtherScripts.Where(o => !Marked(o.Path))],
            Checks = [.. e.Checks.Where(c => !Marked(c.Name)).Select(c => c with { Implementations = [.. c.Implementations.Where(scriptIds.Contains)] }).Where(c => c.Implementations.Count > 0 || e.Checks.First(o => o.Id == c.Id).Implementations.Count == 0)],
            GeneratedArtifacts = [.. e.GeneratedArtifacts.Where(a => !Any(a.Name, a.PathTemplate) && (a.GeneratedBy.Length == 0 || scriptIds.Contains(a.GeneratedBy) || !e.Scripts.Any(s => s.Id == a.GeneratedBy)))],
            ScriptRelationships = [.. e.ScriptRelationships.Where(r => scriptIds.Contains(r.ScriptId) && !Marked(r.Target))],
            ScriptInvocations = [.. e.ScriptInvocations.Where(i => scriptIds.Contains(i.ScriptId) && !Any(i.Reference, i.Pipeline, i.Stage, i.Job, i.Step, i.File, i.Trigger))],
        };
    }
}
