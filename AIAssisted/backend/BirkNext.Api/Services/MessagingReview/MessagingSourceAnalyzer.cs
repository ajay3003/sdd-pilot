using System.Text.RegularExpressions;
using System.Xml.Linq;
using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.MessagingReview;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BirkNext.Api.Services.MessagingReview;

/// <summary>
/// Messaging Review's source facts (2026-12-14): syntax-only Roslyn analysis of an uploaded archive (no compilation, nothing executed, the text is
/// never stored). Detects messaging frameworks through <see cref="Detectors"/> — Wolverine is reviewed; MassTransit, NServiceBus, the Azure
/// Service Bus SDK used directly and Azure Functions Service Bus triggers are detected only («detected, not reviewed»), so a new framework is one
/// more detector plus its reviewer. For Wolverine: routes and listeners, error policies in every common form (fluent <c>OnException</c> on the
/// options or <c>Policies</c>, attributes such as <c>[RetryNow]</c>, <c>[ScheduleRetry]</c>, <c>[MoveToErrorQueueOn]</c>, <c>[MaximumAttempts]</c>,
/// and a handler's own <c>Configure(HandlerChain)</c>), durable inbox/outbox and message store, handlers, the places that send, and a heuristic
/// for handlers that change data without reading first. Every fact names its file and line.
/// </summary>
public static class MessagingSourceAnalyzer
{
    /// <summary>2: the generic M-PBC and M-NOC facts (MessagingGenericChecks).</summary>
    public const int Version = 2;
    private const int MaxItems = 600;
    private static readonly CSharpParseOptions Parse = new(LanguageVersion.Preview);
    private static readonly string[] HandlerMethods = ["Handle", "HandleAsync", "Handles", "HandlesAsync", "Consume", "ConsumeAsync", "Consumes", "ConsumesAsync"];
    private static readonly string[] SendCalls = ["PublishAsync", "SendAsync", "ScheduleAsync", "BroadcastToTopicAsync", "SendToTopicAsync", "SendToEndpointAsync"];
    private static readonly Regex WriteCall = new(@"^(Add|AddAsync|AddRange|AddRangeAsync|Insert\w*|Update\w*|Delete\w*|Remove\w*|Save\w*|ExecuteSql\w*|ExecuteUpdate\w*|ExecuteDelete\w*|Mark\w*|Append\w*|Store\w*|Upsert\w*|Increment\w*|Create\w*Async|Register\w*Async|Link\w*Async)$", RegexOptions.Compiled);
    private static readonly Regex GuardCall = new(@"^(Exists\w*|Any|AnyAsync|Find|FindAsync|FirstOrDefault\w*|SingleOrDefault\w*|Get\w*By\w*|Contains\w*|TryAdd\w*|IsProcessed\w*|AlreadyHandled\w*|WasProcessed\w*|HasBeenProcessed\w*|Idempot\w*|Dedup\w*|Upsert\w*|Merge\w*)$", RegexOptions.Compiled);
    private static readonly string[] BusTypes = ["IMessageBus", "IMessageContext", "MessageContext", "IDbContextOutbox"];

    internal sealed record Project(string Name, string Dir, string Path, string Content, List<string> Packages, List<string> References, bool IsTest);
    internal sealed record Code(string Path, CompilationUnitSyntax Root, Project? Project, HashSet<string> BusNames);

    /// <summary>Source Analysis' capture step over one archive. Never throws; null only when the archive cannot be read at all.</summary>
    public static MessagingSourceEvidence? Extract(string name, byte[] bytes)
    {
        try
        {
            var (archive, files, error) = SourceArchiveReader.Read(name, bytes);
            if (error is not null || archive is null) return new MessagingSourceEvidence { AnalyzerVersion = Version, Limitations = [error ?? "The archive could not be read."] };
            return Analyze(files);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException)) { return new MessagingSourceEvidence { AnalyzerVersion = Version, Limitations = [$"Messaging Review could not analyse the archive ({e.GetType().Name})."] }; }
    }

    public static MessagingSourceEvidence Analyze(IReadOnlyList<SourceFile> files)
    {
        var projects = Projects(files);
        var code = files.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Select(f =>
            {
                var tree = CSharpSyntaxTree.ParseText(WolverineSourceAnalyzer.BlankPrimaryConstructors(f.Content), Parse, f.Path);
                return new Code(f.Path, tree.GetCompilationUnitRoot(), Owner(projects, f.Path), BusNamesOf(f.Content));
            })
            .Where(c => c.Project is null || !c.Project.IsTest)
            .ToList();
        var context = new Context(projects, code, Settings(files));
        var frameworks = Detectors.Select(d => d.Detect(context)).OfType<MessagingFrameworkFact>().ToList();
        var services = new List<MessagingServiceFacts>();
        var limitations = new List<string>();
        if (frameworks.Any(f => f.Kind == MessagingFrameworkKind.Wolverine))
            services = WolverineReviewer.Review(context, limitations);
        foreach (var f in frameworks.Where(f => f.Support == MessagingFrameworkSupport.DetectedNotReviewed))
            limitations.Add($"{f.Name} is {MessagingReviewText.DetectedNotReviewed}: its routes, handlers and policies are not read.");
        // 2026-12-15: the generic checks, whatever framework sends or listens (M-PBC, M-NOC).
        var contents = files.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).GroupBy(f => f.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Content, StringComparer.Ordinal);
        var (consumers, computed) = MessagingGenericChecks.Consumers(context);
        return new MessagingSourceEvidence
        {
            AnalyzerVersion = Version, Frameworks = frameworks, Broker = Broker(context, frameworks), Services = services, Limitations = limitations,
            PublishBeforeCommit = MessagingGenericChecks.PublishBeforeCommit(context, contents),
            DeclaredEntities = MessagingGenericChecks.DeclaredEntities(context, files, consumers),
            ConsumerNames = consumers.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(400).ToList(),
            ComputedConsumers = computed,
        };
    }

    // ── Shared context ──────────────────────────────────────────────────────────────────────────────────────────────

    internal sealed class Context(List<Project> projects, List<Code> code, Dictionary<string, Dictionary<string, (string Value, MessagingEvidenceRef Where)>> settings)
    {
        public List<Project> Projects { get; } = projects;
        public List<Code> Code { get; } = code;
        /// <summary>Non-secret string values of each project directory's base appsettings.json («A:B:C»), used only to resolve entity names.</summary>
        public Dictionary<string, Dictionary<string, (string Value, MessagingEvidenceRef Where)>> Settings { get; } = settings;
        public IEnumerable<Project> Production => Projects.Where(p => !p.IsTest);
        public bool HasPackage(string prefix) => Production.Any(p => p.Packages.Any(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
        public bool HasUsing(string ns) => Code.Any(c => c.Root.Usings.Any(u => u.Name?.ToString() is { } n && (n == ns || n.StartsWith(ns + ".", StringComparison.Ordinal))));
        public IEnumerable<InvocationExpressionSyntax> Invocations => Code.SelectMany(c => c.Root.DescendantNodes().OfType<InvocationExpressionSyntax>());
    }

    internal static MessagingEvidenceRef Where(SyntaxNode node, string? note = null) =>
        new(node.SyntaxTree.FilePath, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1, note);

    internal static MessagingEvidenceRef PackageWhere(Project p, string prefix)
    {
        var at = p.Content.IndexOf($"\"{prefix}", StringComparison.OrdinalIgnoreCase);
        return new(p.Path, at < 0 ? 1 : p.Content[..at].Count(c => c == '\n') + 1);
    }

    internal static string? Invoked(InvocationExpressionSyntax i) => i.Expression switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        SimpleNameSyntax s => s.Identifier.ValueText,
        _ => null,
    };

    internal static string Short(string text, int max = 100)
    {
        var flat = string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
        return flat.Length <= max ? flat : flat[..max] + "…";
    }

    internal static string SimpleType(string type)
    {
        var t = type.Trim().TrimEnd('?');
        var generic = t.IndexOf('<');
        if (generic > 0) t = t[..generic];
        return t.Split('.').Last();
    }

    // ── Projects ────────────────────────────────────────────────────────────────────────────────────────────────────

    private static List<Project> Projects(IReadOnlyList<SourceFile> files)
    {
        var result = new List<Project>();
        foreach (var file in files.Where(f => f.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
        {
            XDocument xml;
            try { xml = XDocument.Parse(file.Content); } catch (System.Xml.XmlException) { continue; }
            var dir = file.Path.Contains('/') ? file.Path[..(file.Path.LastIndexOf('/') + 1)] : "";
            var packages = xml.Descendants().Where(e => e.Name.LocalName == "PackageReference" && e.Attribute("Include") is not null).Select(e => e.Attribute("Include")!.Value).ToList();
            var references = xml.Descendants().Where(e => e.Name.LocalName == "ProjectReference" && e.Attribute("Include") is not null)
                .Select(e => Normalize(dir + e.Attribute("Include")!.Value.Replace('\\', '/'))).ToList();
            var isTest = packages.Any(p => p.Equals("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase))
                || file.Path.Split('/').Any(s => s.Equals("tests", StringComparison.OrdinalIgnoreCase) || s.Equals("test", StringComparison.OrdinalIgnoreCase));
            result.Add(new Project(System.IO.Path.GetFileNameWithoutExtension(file.Path), dir, file.Path, file.Content, packages, references, isTest));
        }
        return result;
    }

    private static string Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Split('/'))
        {
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (part is not ("." or "")) parts.Add(part);
        }
        return string.Join('/', parts);
    }

    private static Project? Owner(List<Project> projects, string path) =>
        projects.Where(p => path.StartsWith(p.Dir, StringComparison.Ordinal)).OrderByDescending(p => p.Dir.Length).FirstOrDefault();

    internal static List<Project> Closure(Project root, List<Project> projects)
    {
        var seen = new List<Project>();
        var queue = new Queue<Project>([root]);
        while (queue.TryDequeue(out var p))
        {
            if (seen.Contains(p)) continue;
            seen.Add(p);
            foreach (var reference in p.References)
                if (projects.FirstOrDefault(x => x.Path == reference) is { } found) queue.Enqueue(found);
        }
        return seen;
    }

    private static readonly Regex SecretKey = new("(connectionstring|key|secret|password|token|sas|credential|pwd)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SecretValue = new("(sharedaccesskey|accountkey|password=|pwd=|sig=|secret=)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static Dictionary<string, Dictionary<string, (string Value, MessagingEvidenceRef Where)>> Settings(IReadOnlyList<SourceFile> files)
    {
        var result = new Dictionary<string, Dictionary<string, (string, MessagingEvidenceRef)>>(StringComparer.Ordinal);
        foreach (var file in files.Where(f => System.IO.Path.GetFileName(f.Path).Equals("appsettings.json", StringComparison.OrdinalIgnoreCase)))
        {
            var dir = file.Path.Contains('/') ? file.Path[..(file.Path.LastIndexOf('/') + 1)] : "";
            var values = new Dictionary<string, (string, MessagingEvidenceRef)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(file.Content, new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true });
                void Walk(System.Text.Json.JsonElement e, string prefix)
                {
                    if (e.ValueKind == System.Text.Json.JsonValueKind.Object) foreach (var p in e.EnumerateObject()) Walk(p.Value, prefix.Length == 0 ? p.Name : $"{prefix}:{p.Name}");
                    else if (e.ValueKind == System.Text.Json.JsonValueKind.String && e.GetString() is { Length: > 0 and <= 200 } v && !SecretKey.IsMatch(prefix) && !SecretValue.IsMatch(v))
                    {
                        var key = prefix.Split(':').Last();
                        var at = file.Content.IndexOf($"\"{key}\"", StringComparison.Ordinal);
                        values[prefix] = (v, new MessagingEvidenceRef(file.Path, at < 0 ? 1 : file.Content[..at].Count(c => c == '\n') + 1));
                    }
                }
                Walk(doc.RootElement, "");
            }
            catch (System.Text.Json.JsonException) { continue; }
            result[dir] = values;
        }
        return result;
    }

    /// <summary>Names declared with a bus type anywhere in the file (fields, parameters, primary constructors): <c>IMessageBus bus</c> → «bus».</summary>
    private static HashSet<string> BusNamesOf(string content)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(content, @"\b(?:IMessageBus|IMessageContext|MessageContext|IDbContextOutbox(?:<[^>]+>)?)\s+([A-Za-z_]\w*)\b"))
            names.Add(m.Groups[1].Value);
        return names;
    }

    // ── Framework detection (one detector per framework) ───────────────────────────────────────────────────────────

    /// <summary>A messaging framework detector. <see cref="Reviewed"/> = Messaging Review reads its routes, handlers and policies.</summary>
    internal interface IMessagingFrameworkDetector
    {
        MessagingFrameworkKind Kind { get; }
        bool Reviewed { get; }
        MessagingFrameworkFact? Detect(Context context);
    }

    /// <summary>Package prefixes, namespaces and code markers that show a framework. A new framework is one more entry (plus a reviewer).</summary>
    private sealed record MarkerDetector(MessagingFrameworkKind Kind, string Name, bool Reviewed, string[] Packages, string[] Namespaces, Func<Context, List<MessagingEvidenceRef>>? Code = null)
        : IMessagingFrameworkDetector
    {
        public MessagingFrameworkFact? Detect(Context context)
        {
            var evidence = new List<MessagingEvidenceRef>();
            var basis = new List<string>();
            foreach (var p in context.Production)
                foreach (var prefix in Packages)
                    if (p.Packages.FirstOrDefault(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) is { } package)
                    {
                        evidence.Add(PackageWhere(p, package));
                        basis.Add($"package {package} in {p.Name}");
                    }
            foreach (var ns in Namespaces)
                foreach (var c in context.Code.Where(c => c.Root.Usings.Any(u => u.Name?.ToString() is { } n && (n == ns || n.StartsWith(ns + ".", StringComparison.Ordinal)))).Take(3))
                {
                    evidence.Add(Where(c.Root.Usings.First(u => u.Name?.ToString() is { } n && (n == ns || n.StartsWith(ns + ".", StringComparison.Ordinal)))));
                    basis.Add($"using {ns}");
                }
            var marks = Code?.Invoke(context) ?? [];
            evidence.AddRange(marks);
            if (marks.Count > 0) basis.Add(marks[0].Note ?? "code marker");
            if (evidence.Count == 0) return null;
            return new(Kind, Name, Reviewed ? MessagingFrameworkSupport.Reviewed : MessagingFrameworkSupport.DetectedNotReviewed,
                string.Join("; ", basis.Distinct().Take(4)), evidence.DistinctBy(e => e.Display).Take(6).ToList());
        }
    }

    internal static readonly IReadOnlyList<IMessagingFrameworkDetector> Detectors =
    [
        new MarkerDetector(MessagingFrameworkKind.Wolverine, "Wolverine", true, ["WolverineFx"], ["Wolverine"],
            c => c.Invocations.Where(i => Invoked(i) is { } n && (n == "UseWolverine" || Regex.IsMatch(n, @"^(Add|Use)\w*Wolverine$"))).Take(3).Select(i => Where(i, $"{Invoked(i)} called")).ToList()),
        new MarkerDetector(MessagingFrameworkKind.MassTransit, "MassTransit", false, ["MassTransit"], ["MassTransit"]),
        new MarkerDetector(MessagingFrameworkKind.NServiceBus, "NServiceBus", false, ["NServiceBus"], ["NServiceBus"]),
        // The SDK used directly: a ServiceBusClient, sender or processor in the application's own code (Wolverine's transport brings the
        // package transitively and is not this).
        new MarkerDetector(MessagingFrameworkKind.AzureServiceBusSdk, "Azure Service Bus SDK", false, [], [],
            c => c.Code.SelectMany(x => x.Root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
                .Where(o => SimpleType(o.Type.ToString()) is "ServiceBusClient" or "ServiceBusProcessor" or "ServiceBusSender")
                .Concat<SyntaxNode>(c.Invocations.Where(i => Invoked(i) is "CreateSender" or "CreateProcessor" or "CreateReceiver" or "CreateSessionProcessor"))
                .Take(3).Select(n => Where(n, "Azure.Messaging.ServiceBus client in application code")).ToList()),
        new MarkerDetector(MessagingFrameworkKind.AzureFunctionsServiceBus, "Azure Functions Service Bus trigger", false,
            ["Microsoft.Azure.Functions.Worker.Extensions.ServiceBus", "Microsoft.Azure.WebJobs.Extensions.ServiceBus"], [],
            c => c.Code.SelectMany(x => x.Root.DescendantNodes().OfType<AttributeSyntax>()).Where(a => SimpleType(a.Name.ToString()) is "ServiceBusTrigger" or "ServiceBusTriggerAttribute")
                .Take(3).Select(a => Where(a, "[ServiceBusTrigger]")).ToList()),
    ];

    private static string? Broker(Context context, List<MessagingFrameworkFact> frameworks)
    {
        if (frameworks.Count == 0) return null;
        var names = context.Invocations.Select(Invoked).OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (context.HasPackage("WolverineFx.AzureServiceBus") || names.Any(n => n.Contains("AzureServiceBus", StringComparison.Ordinal))
            || frameworks.Any(f => f.Kind is MessagingFrameworkKind.AzureServiceBusSdk or MessagingFrameworkKind.AzureFunctionsServiceBus))
            return "Azure Service Bus";
        if (context.HasPackage("WolverineFx.RabbitMQ") || names.Any(n => n.Contains("Rabbit", StringComparison.Ordinal))) return "RabbitMQ";
        if (frameworks.Any(f => f.Kind == MessagingFrameworkKind.Wolverine)) return "Local queues";
        return null;
    }

    // ── Wolverine reviewer ──────────────────────────────────────────────────────────────────────────────────────────

    internal static class WolverineReviewer
    {
        public static List<MessagingServiceFacts> Review(Context context, List<string> limitations)
        {
            var applications = context.Production.Where(p => context.Code.Any(c => c.Project == p && System.IO.Path.GetFileName(c.Path) == "Program.cs")).ToList();
            var claimed = new HashSet<Project>();
            var result = new List<MessagingServiceFacts>();
            foreach (var app in applications.OrderBy(a => a.Path, StringComparer.Ordinal))
            {
                var closure = Closure(app, context.Projects).Where(p => !p.IsTest).ToList();
                var facts = Service(context, ServiceName(app), app, closure);
                if (facts is null) continue;
                foreach (var p in closure) claimed.Add(p);
                result.Add(facts);
            }
            // Wolverine code in a project no application references (a library-only archive): its own «service».
            foreach (var p in context.Production.Where(p => !claimed.Contains(p) && !applications.Contains(p)))
                if (Service(context, p.Name, p, [p]) is { } facts && (facts.Handlers.Count > 0 || facts.Endpoints.Count > 0 || facts.Rules.Count > 0)) result.Add(facts);
            if (result.Count == 0) limitations.Add("Wolverine is referenced, but no analysed application registers it or declares a handler.");
            return result.Take(60).ToList();
        }

        /// <summary>«TjenesteService» for «TjenesteService/src/M2LB.TjenesteService.Api/…»; the project's own name otherwise.</summary>
        internal static string ServiceName(Project app)
        {
            var segments = app.Path.Split('/');
            var src = Array.FindIndex(segments, s => s.Equals("src", StringComparison.OrdinalIgnoreCase));
            return src > 0 ? segments[src - 1] : app.Name;
        }

        private static MessagingServiceFacts? Service(Context context, string name, Project app, List<Project> closure)
        {
            var code = context.Code.Where(c => c.Project is not null && closure.Contains(c.Project)).ToList();
            if (code.Count == 0) return null;
            var usesWolverine = closure.Any(p => p.Packages.Any(x => x.StartsWith("WolverineFx", StringComparison.OrdinalIgnoreCase)))
                || code.Any(c => c.Root.Usings.Any(u => u.Name?.ToString() is { } n && (n == "Wolverine" || n.StartsWith("Wolverine.", StringComparison.Ordinal))));
            var invocations = code.SelectMany(c => c.Root.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToList();
            var registrations = invocations.Where(i => Invoked(i) is { } n && (n == "UseWolverine" || Regex.IsMatch(n, @"^(Add|Use)\w*Wolverine$"))).ToList();
            var declared = context.Code.SelectMany(c => c.Root.DescendantNodes().OfType<MethodDeclarationSyntax>()).ToList();
            var unresolved = registrations.Select(Invoked).OfType<string>().Where(n => n != "UseWolverine" && declared.All(m => m.Identifier.ValueText != n)).Distinct().ToList();
            if (!usesWolverine && registrations.Count == 0) return null;

            var settings = new Dictionary<string, (string Value, MessagingEvidenceRef Where)>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in closure) if (context.Settings.TryGetValue(p.Dir, out var values)) foreach (var (k, v) in values) settings.TryAdd(k, v);
            var b = new ServiceBuilder(name, context, code, settings);

            // Configuration bodies: the lambdas given to registrations, methods that take WolverineOptions, and analysed wrapper methods.
            var bodies = new List<SyntaxNode>();
            bodies.AddRange(registrations.SelectMany(r => r.ArgumentList.Arguments).Select(a => a.Expression).OfType<LambdaExpressionSyntax>().Select(l => (SyntaxNode)l.Body));
            bodies.AddRange(code.SelectMany(c => c.Root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
                .Where(m => m.ParameterList.Parameters.Any(p => p.Type is not null && SimpleType(p.Type.ToString()) == "WolverineOptions") && m.Body is not null || m.ExpressionBody is not null
                    && m.ParameterList.Parameters.Any(p => p.Type is not null && SimpleType(p.Type.ToString()) == "WolverineOptions"))
                .Select(m => (SyntaxNode?)m.Body ?? m.ExpressionBody!));
            bodies.AddRange(declared.Where(m => registrations.Any(r => Invoked(r) == m.Identifier.ValueText) && m.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => Invoked(i) == "UseWolverine"))
                .Where(m => code.Any(c => c.Root.SyntaxTree == m.SyntaxTree)).Select(m => (SyntaxNode?)m.Body ?? m.ExpressionBody!).OfType<SyntaxNode>());
            foreach (var body in bodies.Distinct()) b.Walk(body);
            b.Handlers();
            b.SendSites();

            var wrapperPackages = unresolved.Count == 0 ? [] : closure.SelectMany(p => p.Packages)
                .Where(id => !id.StartsWith("WolverineFx", StringComparison.OrdinalIgnoreCase) && !id.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase)
                    && !id.StartsWith("System.", StringComparison.OrdinalIgnoreCase) && !id.StartsWith("Azure.", StringComparison.OrdinalIgnoreCase) && !id.StartsWith("JasperFx", StringComparison.OrdinalIgnoreCase)
                    && (id.Contains("Common", StringComparison.OrdinalIgnoreCase) || id.Contains("Messaging", StringComparison.OrdinalIgnoreCase))
                    && !context.Projects.Any(x => x.Name.Equals(id, StringComparison.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return new MessagingServiceFacts
            {
                Service = name, Project = app.Name, UsesWolverine = usesWolverine,
                Endpoints = b.Endpoints.Take(MaxItems).ToList(), Handlers = b.HandlerFacts.Take(MaxItems).ToList(), SendSites = b.Sends.Take(MaxItems).ToList(),
                Rules = b.Rules, Durability = b.Durability(), UnresolvedRegistrations = unresolved, WrapperPackages = wrapperPackages,
                DefaultTimeout = b.DefaultTimeout, RegistrationEvidence = registrations.Take(4).Select(r => Where(r, Invoked(r))).ToList(),
            };
        }
    }

    // ── One service ─────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Link(string Name, List<TypeSyntax> TypeArguments, List<ArgumentSyntax> Arguments, SyntaxNode Node);

    /// <summary>a.B&lt;T&gt;(x).C(y) → [a?, B&lt;T&gt;(x), C(y)], innermost first; members without a call (Policies, Discovery) are links without arguments.</summary>
    private static List<Link> Chain(ExpressionSyntax expression)
    {
        var links = new List<Link>();
        ExpressionSyntax? current = expression;
        while (current is not null)
        {
            switch (current)
            {
                case InvocationExpressionSyntax invocation when invocation.Expression is MemberAccessExpressionSyntax m:
                    links.Add(new Link(m.Name.Identifier.ValueText, m.Name is GenericNameSyntax g ? g.TypeArgumentList.Arguments.ToList() : [], invocation.ArgumentList.Arguments.ToList(), invocation));
                    current = m.Expression;
                    break;
                case InvocationExpressionSyntax invocation when invocation.Expression is SimpleNameSyntax s:
                    links.Add(new Link(s.Identifier.ValueText, s is GenericNameSyntax g2 ? g2.TypeArgumentList.Arguments.ToList() : [], invocation.ArgumentList.Arguments.ToList(), invocation));
                    current = null;
                    break;
                case MemberAccessExpressionSyntax member:
                    links.Add(new Link(member.Name.Identifier.ValueText, [], [], member));
                    current = member.Expression;
                    break;
                case IdentifierNameSyntax id:
                    links.Add(new Link(id.Identifier.ValueText, [], [], id));
                    current = null;
                    break;
                default:
                    current = null;
                    break;
            }
        }
        links.Reverse();
        return links;
    }

    private sealed class ServiceBuilder(string service, Context context, List<Code> code, Dictionary<string, (string Value, MessagingEvidenceRef Where)> settings)
    {
        public readonly List<MessagingEndpointFact> Endpoints = [];
        public readonly List<MessagingPolicyRule> Rules = [];
        public readonly List<MessagingHandlerFact> HandlerFacts = [];
        public readonly List<MessagingSendSite> Sends = [];
        public string? DefaultTimeout;
        private string? _store;
        private bool _outboxAll, _inboxAll, _durableLocal, _ef, _autoTx;
        private readonly List<MessagingEvidenceRef> _durabilityEvidence = [];
        private readonly HashSet<string> _includedTypes = new(StringComparer.Ordinal);

        public MessagingDurability Durability() => new()
        {
            MessageStore = _store, DurableOutboxAll = _outboxAll, DurableInboxAll = _inboxAll, DurableLocalQueues = _durableLocal, EfTransactions = _ef,
            AutoApplyTransactions = _autoTx, Evidence = _durabilityEvidence.Take(8).ToList(),
        };

        public void Walk(SyntaxNode body)
        {
            foreach (var statement in body.DescendantNodesAndSelf().OfType<ExpressionStatementSyntax>())
            {
                if (statement.Ancestors().OfType<LambdaExpressionSyntax>().Any(l => body.Contains(l) && l != body.Parent && !l.Body.Equals(body))
                    && statement.Ancestors().OfType<LambdaExpressionSyntax>().First().Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax owner } && Invoked(owner) is not ("Publish" or "ConfigureListeners" or "ConfigureSenders"))
                    continue;
                Statement(statement.Expression, Condition(statement, body));
            }
            if (body is ExpressionSyntax expression) Statement(expression, null);
        }

        private static string? Condition(SyntaxNode node, SyntaxNode body)
        {
            var conditions = node.Ancestors().TakeWhile(a => a != body).OfType<IfStatementSyntax>().Select(i => $"when {Short(i.Condition.ToString(), 70)}").Reverse().ToList();
            return conditions.Count == 0 ? null : string.Join("; ", conditions);
        }

        private void Statement(ExpressionSyntax expression, string? condition)
        {
            if (expression is AssignmentExpressionSyntax assignment)
            {
                var left = assignment.Left.ToString();
                if (left.EndsWith("DefaultExecutionTimeout", StringComparison.Ordinal) || left.EndsWith("ExecutionTimeout", StringComparison.Ordinal))
                    DefaultTimeout = Duration(assignment.Right);
                return;
            }
            var links = Chain(expression);
            for (var i = 0; i < links.Count; i++)
            {
                var link = links[i];
                var rest = links.Skip(i + 1).ToList();
                switch (link.Name)
                {
                    case "PublishMessage" or "PublishAllMessages":
                        Publish(link.TypeArguments.FirstOrDefault()?.ToString(), rest, condition, expression);
                        return;
                    case "Publish" when link.Arguments.FirstOrDefault()?.Expression is LambdaExpressionSyntax { Body: ExpressionSyntax inner }:
                    {
                        var innerLinks = Chain(inner);
                        var message = innerLinks.FirstOrDefault(l => l.Name is "Message" or "MessagesImplementing")?.TypeArguments.FirstOrDefault()?.ToString();
                        Publish(message, innerLinks, condition, expression);
                        return;
                    }
                    case "ListenToAzureServiceBusQueue" or "ListenToAzureServiceBusSubscription" or "ListenToRabbitQueue" or "LocalQueue" or "LocalQueueFor" or "ListenAtPort":
                        Listen(link, rest, condition, expression);
                        return;
                    case "OnException" or "OnAnyException" or "OnExceptionOfType":
                        Rules.Add(Rule("service", link, rest, "fluent", expression));
                        return;
                    case "PersistMessagesWithSqlServer" or "PersistMessagesWithPostgresql" or "UseEntityFrameworkCoreWolverineManagedMigrations":
                        _store ??= link.Name.Contains("Postgres", StringComparison.Ordinal) ? "PostgreSQL" : "SQL Server";
                        _durabilityEvidence.Add(Where(expression, $"{link.Name}{(condition is null ? "" : $" ({condition})")}"));
                        return;
                    case "UseEntityFrameworkCoreTransactions":
                        _ef = true; _durabilityEvidence.Add(Where(expression, link.Name)); return;
                    case "AutoApplyTransactions":
                        _autoTx = true; _durabilityEvidence.Add(Where(expression, link.Name)); return;
                    case "UseDurableOutboxOnAllSendingEndpoints":
                        _outboxAll = true; _durabilityEvidence.Add(Where(expression, link.Name)); return;
                    case "UseDurableInboxOnAllListeners":
                        _inboxAll = true; _durabilityEvidence.Add(Where(expression, link.Name)); return;
                    case "UseDurableLocalQueues":
                        _durableLocal = true; _durabilityEvidence.Add(Where(expression, link.Name)); return;
                    case "IncludeAssembly":
                        if (link.Arguments.FirstOrDefault()?.Expression is MemberAccessExpressionSyntax { Expression: TypeOfExpressionSyntax typeOf }) _includedTypes.Add(SimpleType(typeOf.Type.ToString()));
                        return;
                }
            }
        }

        private void Publish(string? message, List<Link> rest, string? condition, ExpressionSyntax at)
        {
            var target = rest.FirstOrDefault(l => l.Name is "ToAzureServiceBusQueue" or "ToAzureServiceBusTopic" or "ToLocalQueue" or "ToRabbitQueue" or "ToRabbitExchange" or "ToRabbitTopic");
            if (target is null) return;
            var type = target.Name switch
            {
                "ToAzureServiceBusTopic" or "ToRabbitTopic" or "ToRabbitExchange" => MessagingEndpointType.Topic,
                "ToLocalQueue" => MessagingEndpointType.LocalQueue,
                _ => MessagingEndpointType.Queue,
            };
            var (name, source) = Resolve(target.Arguments.FirstOrDefault()?.Expression);
            var options = rest.Select(l => l.Name).ToList();
            Endpoints.Add(new MessagingEndpointFact
            {
                Id = $"{service}|send|{type}|{name ?? Short(target.Arguments.FirstOrDefault()?.ToString() ?? "", 60)}|{message}",
                Direction = MessagingDirection.Send, Type = type, Expression = Short(target.Arguments.FirstOrDefault()?.ToString() ?? "(not in source)", 80),
                Name = name, NameSource = source, MessageType = message, MessageTypeBasis = message is null ? null : "PublishMessage<T>",
                Condition = condition, DurableOutbox = options.Contains("UseDurableOutbox"),
                Concurrency = options.Contains("SendInline") ? "Inline" : options.Contains("BufferedInMemory") ? "Buffered" : null,
                Expiration = rest.FirstOrDefault(l => l.Name is "DeliverWithin" or "MessageExpiration")?.Arguments.FirstOrDefault()?.Expression is { } d ? Duration(d) : null,
                Evidence = Where(at),
            });
        }

        private void Listen(Link link, List<Link> rest, string? condition, ExpressionSyntax at)
        {
            var type = link.Name switch
            {
                "ListenToAzureServiceBusSubscription" => MessagingEndpointType.Subscription,
                "LocalQueue" or "LocalQueueFor" => MessagingEndpointType.LocalQueue,
                _ => MessagingEndpointType.Queue,
            };
            var (name, source) = link.Name == "LocalQueueFor" ? (link.TypeArguments.FirstOrDefault() is { } t ? SimpleType(t.ToString()).ToLowerInvariant() : null, "LocalQueueFor<T>")
                : Resolve(link.Arguments.FirstOrDefault()?.Expression);
            var topic = rest.FirstOrDefault(l => l.Name == "FromTopic") is { } from ? Resolve(from.Arguments.FirstOrDefault()?.Expression).Name ?? Short(from.Arguments.FirstOrDefault()?.ToString() ?? "", 60) : null;
            var defaultType = rest.FirstOrDefault(l => l.Name == "DefaultIncomingMessage")?.TypeArguments.FirstOrDefault()?.ToString()
                ?? (link.Name == "LocalQueueFor" ? link.TypeArguments.FirstOrDefault()?.ToString() : null);
            var mapper = rest.FirstOrDefault(l => l.Name == "InteropWith")?.Arguments.FirstOrDefault()?.Expression is ObjectCreationExpressionSyntax created ? created.Type.ToString() : null;
            var mapped = mapper is null ? null : MapperMessageType(mapper);
            var names = rest.Select(l => l.Name).ToList();
            var parallel = rest.FirstOrDefault(l => l.Name == "MaximumParallelMessages")?.Arguments.FirstOrDefault()?.ToString();
            var concurrency = names.Contains("Sequential") ? "Sequential" : parallel is not null ? $"Parallel ({parallel})" : names.Contains("ProcessInline") ? "Inline"
                : names.Contains("BufferedInMemory") ? "Buffered" : null;
            var deadLetter = names.Contains("DisableDeadLetterQueueing") ? "Disabled"
                : rest.FirstOrDefault(l => l.Name is "ConfigureDeadLetterQueue" or "DeadLetterQueueing") is { } dlq ? (Resolve(dlq.Arguments.FirstOrDefault()?.Expression).Name ?? "Configured") : null;
            Endpoints.Add(new MessagingEndpointFact
            {
                Id = $"{service}|listen|{type}|{topic}/{name ?? Short(link.Arguments.FirstOrDefault()?.ToString() ?? "", 60)}",
                Direction = MessagingDirection.Listen, Type = type, Expression = Short(link.Arguments.FirstOrDefault()?.ToString() ?? link.Name, 80),
                Name = name, NameSource = source, Topic = topic,
                MessageType = defaultType ?? mapped,
                MessageTypeBasis = defaultType is not null ? (link.Name == "LocalQueueFor" ? "LocalQueueFor<T>" : "DefaultIncomingMessage<T>") : mapped is not null ? $"{mapper}.MapIncomingToEnvelope" : null,
                Condition = condition, Concurrency = concurrency, DurableInbox = names.Contains("UseDurableInbox"), DeadLetter = deadLetter,
                Expiration = rest.FirstOrDefault(l => l.Name is "MessageExpiration" or "DeliverWithin")?.Arguments.FirstOrDefault()?.Expression is { } d ? Duration(d) : null,
                Evidence = Where(at),
            });
        }

        private string? MapperMessageType(string mapper)
        {
            var simple = SimpleType(mapper);
            var type = context.Code.SelectMany(c => c.Root.DescendantNodes().OfType<ClassDeclarationSyntax>()).FirstOrDefault(t => t.Identifier.ValueText == simple);
            var method = type?.Members.OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.ValueText == "MapIncomingToEnvelope");
            var assignment = method?.DescendantNodes().OfType<AssignmentExpressionSyntax>().FirstOrDefault(a => a.Left is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "MessageType" });
            return assignment?.Right.DescendantNodesAndSelf().OfType<TypeOfExpressionSyntax>().FirstOrDefault()?.Type.ToString();
        }

        /// <summary>OnException&lt;T&gt;(filter).RetryWithCooldown(…).Then.MoveToErrorQueue(): the declared actions, attempts and what happens last.</summary>
        private static MessagingPolicyRule Rule(string scope, Link link, List<Link> rest, string source, SyntaxNode at)
        {
            var actions = new List<string>();
            var cooldowns = new List<string>();
            int retries = 0;
            bool computed = false, unbounded = false;
            string? final = null;
            foreach (var action in rest)
            {
                if (action.Name is "Then" or "And" or "Or" or "Policies" || action.Node is IdentifierNameSyntax) continue;
                var args = action.Arguments.Select(a => a.Expression).ToList();
                actions.Add(args.Count == 0 ? action.Name : $"{action.Name}({string.Join(", ", args.Select(a => Duration(a) ?? Short(a.ToString(), 30)))})");
                switch (action.Name)
                {
                    case "RetryOnce": retries += 1; break;
                    case "RetryTwice": retries += 2; break;
                    case "RetryTimes":
                        if (args.FirstOrDefault() is LiteralExpressionSyntax { Token.Value: int n }) retries += n; else computed = true;
                        break;
                    case "RetryWithCooldown" or "ScheduleRetry":
                        if (args.Count == 1 && Duration(args[0]) is null) { computed = true; cooldowns.Add($"(from {Short(args[0].ToString(), 50)})"); }
                        else { retries += args.Count; cooldowns.AddRange(args.Select(a => Duration(a) ?? Short(a.ToString(), 20))); }
                        break;
                    case "ScheduleRetryIndefinitely":
                        unbounded = true; cooldowns.AddRange(args.Select(a => Duration(a) ?? Short(a.ToString(), 20))); break;
                    case "Requeue":
                        if (args.FirstOrDefault() is LiteralExpressionSyntax { Token.Value: int max }) { retries += Math.Max(0, max - 1); final = "Requeue"; }
                        else { unbounded = true; final = "Requeue"; }
                        break;
                    case "PauseThenRequeue":
                        unbounded = true; final = "Requeue"; if (args.FirstOrDefault() is { } pause) cooldowns.Add(Duration(pause) ?? Short(pause.ToString(), 20)); break;
                    case "MoveToErrorQueue" or "MoveToDeadLetterQueue":
                        final = "DeadLetter"; break;
                    case "Discard":
                        final = "Discard"; break;
                }
            }
            var anyRetry = retries > 0 || computed || unbounded;
            return new MessagingPolicyRule
            {
                Scope = scope,
                ExceptionType = link.TypeArguments.FirstOrDefault() is { } t ? SimpleType(t.ToString()) : link.Name == "OnAnyException" ? "Any exception" : "Exception",
                Filter = link.Arguments.FirstOrDefault()?.Expression is { } filter ? Short(filter.ToString(), 90) : null,
                Actions = actions, Cooldowns = cooldowns,
                MaxAttempts = unbounded || computed ? null : anyRetry ? retries + 1 : final is not null ? 1 : null,
                Unbounded = unbounded, FinalAction = final, Source = source, Evidence = Where(at),
            };
        }

        /// <summary>«100ms», «2s», «5m» for 100.Milliseconds(), 2.Seconds(), TimeSpan.FromMinutes(5); null for anything else.</summary>
        internal static string? Duration(ExpressionSyntax? e)
        {
            switch (e)
            {
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } inv when m.Expression is LiteralExpressionSyntax lit:
                    return Unit(m.Name.Identifier.ValueText) is { } u ? $"{lit.Token.ValueText}{u}" : null;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "TimeSpan" } } m2 } inv2
                    when inv2.ArgumentList.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax arg && m2.Name.Identifier.ValueText.StartsWith("From", StringComparison.Ordinal):
                    return Unit(m2.Name.Identifier.ValueText[4..]) is { } u2 ? $"{arg.Token.ValueText}{u2}" : null;
                default: return null;
            }
            static string? Unit(string name) => name switch
            {
                "Milliseconds" => "ms", "Seconds" => "s", "Minutes" => "m", "Hours" => "h", _ => null,
            };
        }

        /// <summary>A literal, constant, field or property default, base appsettings.json value, or a «?? default» — never a deployment value.</summary>
        private (string? Name, string? Source) Resolve(ExpressionSyntax? expression, int depth = 0)
        {
            if (depth > 4) return (null, null);
            switch (expression)
            {
                case null: return (null, null);
                case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression):
                    return (literal.Token.ValueText, $"literal ({Where(literal).Short})");
                case PostfixUnaryExpressionSyntax suppressed when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression): return Resolve(suppressed.Operand, depth);
                case ParenthesizedExpressionSyntax parenthesized: return Resolve(parenthesized.Expression, depth);
                case ElementAccessExpressionSyntax access when access.ArgumentList.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax key:
                    return settings.TryGetValue(key.Token.ValueText, out var set)
                        ? (set.Value, $"appsettings.json {key.Token.ValueText} ({set.Where.Short}; deployment settings may override)")
                        : (null, $"configuration {key.Token.ValueText} (value not in source)");
                case BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression):
                {
                    var left = Resolve(coalesce.Left, depth + 1);
                    if (left.Name is not null) return left;
                    var right = Resolve(coalesce.Right, depth + 1);
                    return right.Name is null ? left : (right.Name, $"default {right.Source} when {(left.Source ?? "the configuration value").Replace(" (value not in source)", "")} is not set");
                }
                case IdentifierNameSyntax identifier:
                {
                    var name = identifier.Identifier.ValueText;
                    var declarator = code.Where(c => c.Root.SyntaxTree == expression.SyntaxTree).Concat(code).SelectMany(c => c.Root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
                        .FirstOrDefault(v => v.Identifier.ValueText == name && v.Initializer is not null);
                    if (declarator?.Initializer is { } init) return Resolve(init.Value, depth + 1);
                    return PropertyDefault(name, depth);
                }
                case MemberAccessExpressionSyntax member: return PropertyDefault(member.Name.Identifier.ValueText, depth);
                default: return (null, null);
            }
        }

        private (string? Name, string? Source) PropertyDefault(string name, int depth)
        {
            var property = context.Code.SelectMany(c => c.Root.DescendantNodes().OfType<PropertyDeclarationSyntax>()).FirstOrDefault(p => p.Identifier.ValueText == name && p.Initializer is not null);
            if (property?.Initializer?.Value is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
                return (literal.Token.ValueText, $"default of {property.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText}.{name} ({Where(literal).Short}; configuration may override)");
            var field = context.Code.SelectMany(c => c.Root.DescendantNodes().OfType<FieldDeclarationSyntax>()).SelectMany(f => f.Declaration.Variables)
                .FirstOrDefault(v => v.Identifier.ValueText == name && v.Initializer is not null);
            return field?.Initializer is { } init && depth < 4 ? Resolve(init.Value, depth + 1) : (null, null);
        }

        // ── Handlers ────────────────────────────────────────────────────────────────────────────────────────────────

        public void Handlers()
        {
            var listenTypes = Endpoints.Where(e => e.MessageType is not null).Select(e => SimpleType(e.MessageType!)).ToHashSet(StringComparer.Ordinal);
            foreach (var c in code)
            {
                var usesWolverine = c.Root.Usings.Any(u => u.Name?.ToString() is { } n && (n == "Wolverine" || n.StartsWith("Wolverine.", StringComparison.Ordinal)));
                foreach (var type in c.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                {
                    var name = type.Identifier.ValueText;
                    var attributes = type.AttributeLists.SelectMany(a => a.Attributes).ToList();
                    var marked = attributes.Any(a => SimpleType(a.Name.ToString()) is "WolverineHandler" or "WolverineHandlerAttribute")
                        || type.BaseList?.Types.Any(t => SimpleType(t.Type.ToString()) == "IWolverineHandler") == true;
                    if (!marked && !name.EndsWith("Handler", StringComparison.Ordinal) && !name.EndsWith("Consumer", StringComparison.Ordinal)) continue;
                    foreach (var method in type.Members.OfType<MethodDeclarationSyntax>().Where(m => HandlerMethods.Contains(m.Identifier.ValueText)
                                 && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.ParameterList.Parameters.Count > 0))
                    {
                        var message = SimpleType(method.ParameterList.Parameters[0].Type?.ToString() ?? "");
                        if (!marked && !usesWolverine && !listenTypes.Contains(message) && !_includedTypes.Contains(name)) continue;
                        HandlerFacts.Add(Handler(type, method, message, attributes));
                    }
                }
            }
        }

        private MessagingHandlerFact Handler(ClassDeclarationSyntax type, MethodDeclarationSyntax method, string message, List<AttributeSyntax> classAttributes)
        {
            var attributes = classAttributes.Concat(method.AttributeLists.SelectMany(a => a.Attributes)).ToList();
            var rules = new List<MessagingPolicyRule>();
            string? timeout = null;
            foreach (var a in attributes)
            {
                var args = a.ArgumentList?.Arguments.Select(x => x.Expression).ToList() ?? [];
                var exception = args.FirstOrDefault() is TypeOfExpressionSyntax typeOf ? SimpleType(typeOf.Type.ToString()) : "Exception";
                var numbers = args.OfType<LiteralExpressionSyntax>().Where(l => l.Token.Value is int).Select(l => (int)l.Token.Value!).ToList();
                switch (SimpleType(a.Name.ToString()).Replace("Attribute", ""))
                {
                    case "RetryNow":
                        rules.Add(new MessagingPolicyRule { Scope = "handler", ExceptionType = exception, Actions = [$"RetryNow({string.Join(", ", numbers.Select(n => $"{n}ms"))})"],
                            Cooldowns = numbers.Select(n => $"{n}ms").ToList(), MaxAttempts = numbers.Count + 1, Source = "attribute", Evidence = Where(a, $"[{a}]") });
                        break;
                    case "ScheduleRetry":
                        rules.Add(new MessagingPolicyRule { Scope = "handler", ExceptionType = exception, Actions = [$"ScheduleRetry({string.Join(", ", numbers.Select(n => $"{n}s"))})"],
                            Cooldowns = numbers.Select(n => $"{n}s").ToList(), MaxAttempts = numbers.Count + 1, Source = "attribute", Evidence = Where(a, $"[{a}]") });
                        break;
                    case "MoveToErrorQueueOn":
                        rules.Add(new MessagingPolicyRule { Scope = "handler", ExceptionType = exception, Actions = ["MoveToErrorQueue"], MaxAttempts = 1, FinalAction = "DeadLetter",
                            Source = "attribute", Evidence = Where(a, $"[{a}]") });
                        break;
                    case "RequeueOn":
                        rules.Add(new MessagingPolicyRule { Scope = "handler", ExceptionType = exception, Actions = [$"Requeue{(numbers.Count > 0 ? $"({numbers[0]})" : "")}"],
                            MaxAttempts = numbers.Count > 0 ? numbers[0] : null, Unbounded = numbers.Count == 0, FinalAction = "Requeue", Source = "attribute", Evidence = Where(a, $"[{a}]") });
                        break;
                    case "MaximumAttempts" when numbers.Count > 0:
                        rules.Add(new MessagingPolicyRule { Scope = "handler", ExceptionType = "Any exception", Actions = [$"MaximumAttempts({numbers[0]})"], MaxAttempts = numbers[0],
                            Source = "attribute", Evidence = Where(a, $"[{a}]") });
                        break;
                    case "MessageTimeout" or "DeliverWithin" when numbers.Count > 0:
                        timeout = $"{numbers[0]}s";
                        break;
                }
            }
            // A handler's own static Configure(HandlerChain chain): chain.OnException<T>()…, chain.Failures.MaximumAttempts = n.
            foreach (var configure in type.Members.OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.ValueText == "Configure" && m.Modifiers.Any(SyntaxKind.StaticKeyword)
                         && m.ParameterList.Parameters.Any(p => p.Type is not null && SimpleType(p.Type.ToString()) is "HandlerChain" or "IChain")))
            {
                foreach (var statement in configure.DescendantNodes().OfType<ExpressionStatementSyntax>())
                {
                    if (statement.Expression is AssignmentExpressionSyntax assign)
                    {
                        if (assign.Left.ToString().EndsWith("MaximumAttempts", StringComparison.Ordinal) && assign.Right is LiteralExpressionSyntax { Token.Value: int max })
                            rules.Add(new MessagingPolicyRule { Scope = "handler", ExceptionType = "Any exception", Actions = [$"MaximumAttempts = {max}"], MaxAttempts = max, Source = "Configure", Evidence = Where(assign) });
                        if (assign.Left.ToString().EndsWith("ExecutionTimeoutInSeconds", StringComparison.Ordinal)) timeout = $"{assign.Right}s";
                        continue;
                    }
                    var links = Chain(statement.Expression);
                    var at = links.FindIndex(l => l.Name is "OnException" or "OnAnyException" or "OnExceptionOfType");
                    if (at >= 0) rules.Add(Rule("handler", links[at], links.Skip(at + 1).ToList(), "Configure", statement.Expression));
                }
            }
            var invoked = method.DescendantNodes().OfType<InvocationExpressionSyntax>().Select(i => (Name: Invoked(i), Node: i)).Where(x => x.Name is not null).ToList();
            var writes = invoked.Where(x => WriteCall.IsMatch(x.Name!) && !SendCalls.Contains(x.Name)).Select(x => x.Name!).Distinct().ToList();
            var guards = invoked.Where(x => GuardCall.IsMatch(x.Name!)).Select(x => x.Name!).Distinct().ToList();
            var sends = invoked.Where(x => SendCalls.Contains(x.Name) && IsBus(x.Node)).Select(x => MessageOf(x.Node)).Distinct().ToList();
            var transactional = classAttributes.Concat(method.AttributeLists.SelectMany(a => a.Attributes)).Any(a => SimpleType(a.Name.ToString()) is "Transactional" or "TransactionalAttribute");
            return new MessagingHandlerFact
            {
                Id = $"{service}|{type.Identifier.ValueText}.{method.Identifier.ValueText}({message})", Service = service, Class = type.Identifier.ValueText,
                Method = method.Identifier.ValueText, MessageType = message,
                Transactional = transactional || _autoTx, TransactionalBasis = transactional ? "[Transactional]" : _autoTx ? "AutoApplyTransactions" : null,
                Rules = rules, Timeout = timeout, WritesData = writes.Count > 0, HasIdempotencyGuard = guards.Count > 0, WriteCalls = writes, GuardCalls = guards, Sends = sends,
                Evidence = Where(method),
            };
        }

        private bool IsBus(InvocationExpressionSyntax call)
        {
            if (call.Expression is not MemberAccessExpressionSyntax member) return false;
            var receiver = member.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } m => m.Name.Identifier.ValueText,
                _ => null,
            };
            var file = code.FirstOrDefault(c => c.Root.SyntaxTree == call.SyntaxTree);
            return receiver is not null && file is not null && file.BusNames.Contains(receiver);
        }

        private static string MessageOf(InvocationExpressionSyntax call)
        {
            var arg = call.ArgumentList.Arguments.FirstOrDefault()?.Expression;
            switch (arg)
            {
                case ObjectCreationExpressionSyntax created: return SimpleType(created.Type.ToString());
                case IdentifierNameSyntax id:
                {
                    var method = call.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
                    var local = method?.DescendantNodes().OfType<VariableDeclaratorSyntax>().FirstOrDefault(v => v.Identifier.ValueText == id.Identifier.ValueText);
                    if (local?.Initializer?.Value is ObjectCreationExpressionSyntax made) return SimpleType(made.Type.ToString());
                    if (local?.Parent is VariableDeclarationSyntax { Type: { IsVar: false } declared }) return SimpleType(declared.ToString());
                    var parameter = method?.ParameterList.Parameters.FirstOrDefault(p => p.Identifier.ValueText == id.Identifier.ValueText);
                    if (parameter?.Type is { } pt) return SimpleType(pt.ToString());
                    // A foreach variable over new T(…) items, or anything else: say it is not resolved.
                    return "(type not resolved)";
                }
                default: return "(type not resolved)";
            }
        }

        // ── Places that send ────────────────────────────────────────────────────────────────────────────────────────

        public void SendSites()
        {
            var handlerMethods = HandlerFacts.Select(h => (h.Class, h.Method)).ToHashSet();
            foreach (var c in code)
            foreach (var call in c.Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => SendCalls.Contains(Invoked(i)) && IsBus(i)))
            {
                var method = call.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
                var type = call.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
                if (method is null || type is null) continue;
                var methodName = method is MethodDeclarationSyntax md ? md.Identifier.ValueText : type.Identifier.ValueText;
                var invoked = method.DescendantNodes().OfType<InvocationExpressionSyntax>().Select(Invoked).OfType<string>().ToList();
                var database = invoked.Where(n => WriteCall.IsMatch(n) && !SendCalls.Contains(n)).Distinct().ToList();
                var inHandler = handlerMethods.Contains((type.Identifier.ValueText, methodName));
                var classTransactional = type.AttributeLists.SelectMany(a => a.Attributes).Any(a => SimpleType(a.Name.ToString()) is "Transactional" or "TransactionalAttribute");
                var outboxCall = invoked.Any(n => n is "SaveChangesAndFlushMessagesAsync" or "FlushOutgoingMessagesAsync")
                    || c.Root.DescendantNodes().OfType<GenericNameSyntax>().Any(g => g.Identifier.ValueText == "IDbContextOutbox");
                Sends.Add(new MessagingSendSite
                {
                    Service = service, Class = type.Identifier.ValueText, Method = methodName, MessageType = MessageOf(call), Call = Invoked(call)!,
                    InHandler = inHandler, ChangesDatabase = database.Count > 0, DatabaseCalls = database,
                    Transactional = (inHandler && (classTransactional || _autoTx)) || outboxCall,
                    Evidence = Where(call),
                });
            }
        }
    }
}
