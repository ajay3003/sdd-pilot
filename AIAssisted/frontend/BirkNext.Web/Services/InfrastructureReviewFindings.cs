using BirkNext.InfrastructureReview;
using BirkNext.Reviews;
using BirkNext.SourceDomains;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-15 (the Infrastructure Review redesign on the kit ReviewPage; models: GatewayReviewFindings, DependencyReviewFindings): Infrastructure
/// Review's adapter onto the shared review model. Severity (the user's mapping): the shared G-WAF firewall finding is High (it blocks); «Attention»
/// (worth a look, incl. I-ALERT «alerts described but not found in the infrastructure code») is Medium and «Not stated / not comparable» is Low —
/// both readiness limits, never «Not ready»; «Info» is Info; a stated fact («Ok») is no card (it stays in Checks › Stated facts). Identical findings
/// in several environments become one card (ReviewFindings.Merge: the titles name no environment). The «What was reviewed» diagram is built from
/// the reviewed resources: each test environment a group (Target Environment → environment → its resources, «+N more» beyond
/// <see cref="MaxPerEnvironment"/>), apps → Key Vault «reads secrets from». Production is never in the data, so never drawn.
/// </summary>
public static class InfrastructureReviewFindings
{
    public const int MaxPerEnvironment = 6;
    public const string All = InfrastructureReviewPresentation.AllEnvironments;

    public static string EnvironmentNode(string key) => $"env:{key}";
    public static string TargetNode(string name) => $"target:{name}";
    public static string ResourceNode(string environmentKey, string resourceId) => $"res:{environmentKey}:{resourceId}";
    public static string MoreNode(string environmentKey) => $"more:{environmentKey}";

    public static bool IsFirewall(InfraFinding f) => f.Id.StartsWith("firewall:", StringComparison.Ordinal) && f.Outcome == InfraOutcome.Attention;

    /// <summary>The user's severity mapping (see the class summary); null = not a card.</summary>
    public static ReviewSeverity? Severity(InfraFinding f) => IsFirewall(f) ? ReviewSeverity.High : f.Outcome switch
    {
        InfraOutcome.Attention => ReviewSeverity.Medium,
        InfraOutcome.Limit => ReviewSeverity.Low,
        InfraOutcome.Info => ReviewSeverity.Info,
        _ => null,
    };

    public static string Area(InfraFinding f) => IsFirewall(f) ? "Firewall" : InfrastructureReviewNames.Area(f.Check);

    /// <summary>The one fix per check (short; the explanation is the severity badge's tooltip).</summary>
    public static (string Fix, string? Href) Fix(InfraFinding f) => IsFirewall(f) ? (PublicRouteFirewall.Fix, null) : f.Check switch
    {
        InfraCheck.Addresses => ("Compare the address in Target Environments", InfrastructureReviewPresentation.TargetEnvironmentsHref),
        InfraCheck.Health => ("Agree a health path with the developers", null),
        InfraCheck.Transport => ("Ask the developers to state HTTPS only and TLS 1.2", null),
        InfraCheck.Identity => ("Ask the developers how the app signs in and reads secrets", null),
        InfraCheck.Drift => ("Ask the developers whether the difference is intended", null),
        InfraCheck.Secrets => ("Move the secret to Key Vault and have it rotated", null),
        InfraCheck.Environments => ("Set up the Target Environment", InfrastructureReviewPresentation.TargetEnvironmentsHref),
        InfraCheck.Alerts => (AlertDeployment.Fix, null),
        _ => ("Look at the infrastructure code", null),
    };

    /// <summary>An environment as the page writes it: short names upper case («QA», «DEV», never «Qa»); the not-tied marker is no badge.</summary>
    public static string Display(string environment) => environment.Trim().Length <= 4 ? environment.Trim().ToUpperInvariant() : environment.Trim();

    /// <summary>The cards: every finding except stated facts and the firewall's own «not read» limit (that one is coverage).</summary>
    public static IReadOnlyList<ReviewFinding> Findings(InfraReviewResult review)
    {
        var list = new List<ReviewFinding>();
        foreach (var f in review.Findings)
        {
            if (Severity(f) is not { } severity || f.Id == "firewall:limit") continue;
            var (fix, href) = Fix(f);
            list.Add(new ReviewFinding(f.Id, f.Title, severity, Area(f))
            {
                Environments = [.. f.Environments.Where(e => e != InfrastructureReviewNames.NotTied).Select(Display)],
                Fix = fix, FixHref = href,
                Tip = $"{f.Explanation} {f.WhatToDo}".Trim(),
                Nodes = [.. Nodes(review, f)],
                Evidence = [.. f.Evidence.Select(e => new ReviewEvidence(e.Fact, e.File, e.Line))],
            });
        }
        return list;
    }

    /// <summary>The diagram parts a finding concerns: its resource in each of its environments, else the environments themselves.</summary>
    public static IEnumerable<string> Nodes(InfraReviewResult review, InfraFinding f)
    {
        var envs = review.Environments.Where(e => f.Environments.Contains(e.Label, StringComparer.OrdinalIgnoreCase)).ToList();
        if (f.ResourceId is { } id && review.Resources.FirstOrDefault(r => r.Id == id) is { } resource)
        {
            foreach (var e in envs.Count > 0 ? envs : review.Environments.Where(e => resource.Environments.Contains(e.Label, StringComparer.OrdinalIgnoreCase)))
                yield return ResourceNode(e.Key, id);
            yield break;
        }
        foreach (var e in envs) yield return EnvironmentNode(e.Key);
    }

    /// <summary>What was checked: the checks that could read their facts, of all checks; what could not be read is «not checked: why».</summary>
    public static ReviewCoverage Coverage(InfraReviewResult review)
    {
        var notChecked = new List<ReviewNotChecked>();
        var unread = new HashSet<InfraCheck>();
        if (review.AnalyzerVersion < InfrastructureReviewRules.HealthAnalyzerVersion)
        {
            notChecked.Add(new(InfrastructureReviewNames.Label(InfraCheck.Health), "Analysed before health probes were read: import the code again"));
            unread.Add(InfraCheck.Health);
        }
        if (review.AlertsNotChecked is { Length: > 0 } alerts)
        {
            notChecked.Add(new(InfrastructureReviewNames.Label(InfraCheck.Alerts), alerts));
            unread.Add(InfraCheck.Alerts);
        }
        if (review.Findings.FirstOrDefault(f => f.Id == "firewall:limit") is { } firewall)
            notChecked.Add(new("Firewall of public routes", firewall.Explanation));
        foreach (var limitation in review.Limitations.Where(l => l.Contains("partly read", StringComparison.OrdinalIgnoreCase)))
            notChecked.Add(new("Some references", limitation));
        var total = Enum.GetValues<InfraCheck>().Length;
        return new ReviewCoverage(total - unread.Count, total) { Unit = "checks", NotChecked = notChecked };
    }

    /// <summary>What was detected: the infrastructure formats (evidence badges, never title words).</summary>
    public static IReadOnlyList<string> Evidence(InfraReviewResult? review) => review is null ? [] : review.Formats.Count > 0 ? review.Formats : ["Terraform"];

    /// <summary>«Terraform in shop-iac.zip · 2 environments · 14 resources»: which result this is.</summary>
    public static string? Identity(InfraReviewResult? review) => review is { State: InfraReviewStates.Reviewed }
        ? $"{string.Join(", ", Evidence(review))} in {review.ArchiveName} · {InfrastructureReviewPresentation.Plural(review.Environments.Count, "environment")} · {InfrastructureReviewPresentation.Plural(review.Resources.Count, "resource")}"
        : null;

    /// <summary>The «Environment filter» options: «All environments» and each reviewed test environment (production never).</summary>
    public static IReadOnlyList<EnvironmentPicker.Option> EnvironmentOptions(InfraReviewResult review) =>
    [
        new(All, "All environments", "all", "Every test environment the code declares"),
        .. review.Environments.Select(e => new EnvironmentPicker.Option(e.Label, Display(e.Label), Kind(e), $"Declared by {e.Basis}")),
    ];

    private static string Kind(InfraEnvironmentView e) => e.Kind switch
    {
        nameof(SourceEnvironmentKind.QA) => "qa",
        nameof(SourceEnvironmentKind.Development) => "development",
        nameof(SourceEnvironmentKind.Local) => "local",
        _ => e.Label.StartsWith("tt0", StringComparison.OrdinalIgnoreCase) || e.Label.StartsWith("at2", StringComparison.OrdinalIgnoreCase) ? "tt02" : "test",
    };

    /// <summary>The address state of a Target Environment against the environment's declared addresses: «matches», «differs» or «not compared».</summary>
    public static string AddressState(InfraReviewResult review, InfraEnvironmentView env, string target)
    {
        var rows = review.Findings.Where(f => f.Check == InfraCheck.Addresses && f.In(env.Label) && f.Subject.StartsWith($"{target} · ", StringComparison.Ordinal)).ToList();
        return rows.Any(f => f.Outcome == InfraOutcome.Attention) ? "differs" : rows.Any(f => f.Outcome == InfraOutcome.Ok) ? "matches" : "not compared";
    }

    /// <summary>
    /// «What was reviewed» for the chosen environment (or all): Target Environment → environment → its resources (those with findings first,
    /// «+N more» beyond <see cref="MaxPerEnvironment"/>), app → Key Vault «reads secrets from». Badges (HTTPS, TLS, public access, health probe)
    /// in each node's tooltip; a node is orange or red by its findings.
    /// </summary>
    public static (IReadOnlyList<Diagram.DiagramNode> Nodes, IReadOnlyList<Diagram.DiagramEdge> Edges) WhatWasReviewed(InfraReviewResult review, string? environment)
    {
        var nodes = new List<Diagram.DiagramNode>();
        var edges = new List<Diagram.DiagramEdge>();
        var cards = Findings(review);
        UiColor? ColorOf(string node) =>
            cards.Any(c => c.Nodes.Contains(node) && c.Severity is ReviewSeverity.High or ReviewSeverity.Critical) ? UiColor.Danger
            : cards.Any(c => c.Nodes.Contains(node) && c.Severity == ReviewSeverity.Medium) ? UiColor.Warning : null;
        foreach (var env in review.Environments.Where(e => environment is null or All || string.Equals(e.Label, environment, StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Order))
        {
            var envNode = EnvironmentNode(env.Key);
            var secrets = review.Findings.Count(f => f.Check == InfraCheck.Secrets && f.Outcome == InfraOutcome.Attention && f.In(env.Label));
            nodes.Add(new(envNode, Display(env.Label), "environment",
                $"{InfrastructureReviewPresentation.Plural(env.Resources, "resource")} · {InfrastructureReviewPresentation.Plural(env.Addresses, "address", "addresses")}"
                + (secrets > 0 ? $" · {InfrastructureReviewPresentation.Plural(secrets, "plain-value secret")}" : ""), ColorOf(envNode)));
            foreach (var target in env.Targets)
            {
                var state = AddressState(review, env, target);
                var id = TargetNode(target);
                if (nodes.All(n => n.Id != id))
                    nodes.Add(new(id, target, "Target Environment", $"Your Target Environment: address {state}",
                        state == "differs" ? UiColor.Warning : state == "matches" ? UiColor.Success : null));
                edges.Add(new(id, envNode, $"address {state}"));
            }
            var resources = review.Resources.Where(r => r.Environments.Contains(env.Label, StringComparer.OrdinalIgnoreCase))
                .OrderBy(r => ColorOf(ResourceNode(env.Key, r.Id)) is null ? 1 : 0).ThenBy(r => r.Group == "App" ? 0 : 1).ThenBy(r => r.NameIn(env.Label), StringComparer.OrdinalIgnoreCase).ToList();
            var shown = resources.Take(MaxPerEnvironment).ToList();
            foreach (var r in shown)
            {
                var id = ResourceNode(env.Key, r.Id);
                var tip = string.Join(" · ", new[] { r.Group, r.Type }.Concat(r.Badges));
                nodes.Add(new(id, r.NameIn(env.Label), r.Group, tip, ColorOf(id)));
                edges.Add(new(envNode, id, r.Addresses > 0 ? "exposes" : null));
            }
            if (resources.Count > shown.Count)
            {
                nodes.Add(new(MoreNode(env.Key), $"+{resources.Count - shown.Count} more", "more", "More resources of this environment: see Environments"));
                edges.Add(new(envNode, MoreNode(env.Key)));
            }
            var drawn = shown.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var link in review.Links.Where(l => drawn.Contains(l.From) && drawn.Contains(l.To)))
                edges.Add(new(ResourceNode(env.Key, link.From), ResourceNode(env.Key, link.To), link.Kind));
        }
        return (nodes, edges);
    }
}
