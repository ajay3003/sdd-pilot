using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.MessagingReview;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static BirkNext.Api.Services.MessagingReview.MessagingSourceAnalyzer;

namespace BirkNext.Api.Services.MessagingReview;

/// <summary>
/// 2026-12-15 (user-approved checks from the SCIM adapter findings): Messaging Review's GENERIC source facts, read in every analysed service whatever
/// framework sends or listens (syntax only, nothing executed, the text is never stored):
/// <list type="bullet">
/// <item><b>M-PBC «Publish before commit»</b>: a method that publishes (a Service Bus sender, an event publisher, a Wolverine bus) and then saves or
/// commits its data (SaveChanges, Commit) in the same method, with no transactional outbox for that publisher (an outbox-named publisher or an
/// implementation that writes to an outbox table, IDbContextOutbox or SaveChangesAndFlushMessagesAsync, or a Wolverine bus in an application with a
/// message store and a durable outbox / transactions).</item>
/// <item><b>M-NOC «No consumer»</b>: topics and subscriptions declared outside the code (a Service Bus emulator config, Aspire AddServiceBusTopic /
/// AddServiceBusSubscription) and whether a listener, processor, receiver or trigger in the analysed code consumes them. A consumer whose name is
/// decided at run time is recorded as computed: the source set is then partial and the finding says so.</item>
/// </list>
/// </summary>
internal static class MessagingGenericChecks
{
    private static readonly HashSet<string> PublishCalls = new(StringComparer.Ordinal)
        { "PublishAsync", "SendAsync", "SendMessageAsync", "SendMessagesAsync", "ScheduleMessageAsync", "ScheduleAsync", "Publish", "Send" };
    private static readonly HashSet<string> SaveCalls = new(StringComparer.Ordinal)
        { "SaveChanges", "SaveChangesAsync", "Commit", "CommitAsync", "CommitTransaction", "CommitTransactionAsync" };
    private static readonly HashSet<string> OutboxCalls = new(StringComparer.Ordinal)
        { "SaveChangesAndFlushMessagesAsync", "FlushOutgoingMessagesAsync", "EnrollDbContextInTransaction" };
    private static readonly HashSet<string> WolverineBus = new(StringComparer.Ordinal) { "IMessageBus", "IMessageContext", "MessageContext" };
    private static readonly Regex PublisherType = new(@"^(?:I?\w*(?:Publisher|EventBus|MessageBus)|IBus|ServiceBusSender|IMessageContext|MessageContext|IPublishEndpoint|ISendEndpoint)$", RegexOptions.Compiled);
    private static readonly Regex Declaration = new(@"\b([A-Z]\w*)(?:<[^<>;()]*>)?\??\s+(_?[A-Za-z]\w*)\s*[,;)=]", RegexOptions.Compiled);
    private static readonly Regex SenderLocal = new(@"\b(_?[A-Za-z]\w*)\s*=\s*(?:await\s+)?[\w.]*\bCreateSender\s*\(", RegexOptions.Compiled);
    private static readonly HashSet<string> ConsumerCalls = new(StringComparer.Ordinal)
    {
        "CreateProcessor", "CreateSessionProcessor", "CreateReceiver", "CreateSessionReceiver", "AcceptNextSessionAsync", "AcceptSessionAsync",
        "ListenToAzureServiceBusQueue", "ListenToAzureServiceBusSubscription", "FromTopic", "ReceiveEndpoint", "SubscriptionEndpoint",
    };

    // ── M-PBC ───────────────────────────────────────────────────────────────────────────────────────────────────────

    public static List<MessagingPublishBeforeCommit> PublishBeforeCommit(Context context, IReadOnlyDictionary<string, string> contents)
    {
        var constants = Constants(context);
        var outboxApps = OutboxProjects(context);
        var result = new List<MessagingPublishBeforeCommit>();
        foreach (var file in context.Code)
        {
            if (!contents.TryGetValue(file.Path, out var text)) continue;
            var publishers = Publishers(text);
            if (publishers.Count == 0) continue;
            foreach (var method in file.Root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
            {
                var calls = method.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
                if (calls.Any(c => Invoked(c) is { } n && OutboxCalls.Contains(n))) continue;
                var saves = calls.Where(c => Invoked(c) is { } n && SaveCalls.Contains(n)).ToList();
                if (saves.Count == 0) continue;
                var early = new List<(InvocationExpressionSyntax Call, string Type)>();
                foreach (var call in calls.Where(c => Invoked(c) is { } n && PublishCalls.Contains(n)))
                {
                    if (Receiver(call) is not { } receiver || !publishers.TryGetValue(receiver, out var type)) continue;
                    if (type.Contains("Outbox", StringComparison.OrdinalIgnoreCase) || ImplementedWithOutbox(context, contents, type)) continue;
                    if (WolverineBus.Contains(type) && file.Project is { } p && outboxApps.Contains(p)) continue;
                    if (saves.Any(s => s.SpanStart > call.SpanStart)) early.Add((call, type));
                }
                if (early.Count == 0) continue;
                var save = saves.First(s => s.SpanStart > early[0].Call.SpanStart);
                var owner = method.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
                result.Add(new MessagingPublishBeforeCommit
                {
                    Service = ServiceOf(context, file.Project),
                    Class = owner?.Identifier.ValueText ?? "",
                    Method = method is MethodDeclarationSyntax md ? md.Identifier.ValueText : owner?.Identifier.ValueText ?? "",
                    Publisher = early[0].Type,
                    Destination = early.Select(e => Resolve(e.Call.ArgumentList.Arguments.FirstOrDefault()?.Expression, constants)).FirstOrDefault(d => d is not null),
                    InTransaction = calls.Any(c => Invoked(c) is "BeginTransaction" or "BeginTransactionAsync"),
                    Publishes = [.. early.Select(e => Where(e.Call, "publish"))],
                    Save = Where(save, Invoked(save)),
                });
                if (result.Count >= 200) return result;
            }
        }
        return result;
    }

    /// <summary>Names declared with a publisher type in the file (fields, parameters, primary constructors), and senders made with CreateSender.</summary>
    private static Dictionary<string, string> Publishers(string text)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in Declaration.Matches(text))
            if (PublisherType.IsMatch(m.Groups[1].Value) && m.Groups[1].Value is not ("Task" or "ValueTask")) names.TryAdd(m.Groups[2].Value, m.Groups[1].Value);
        foreach (Match m in SenderLocal.Matches(text)) names.TryAdd(m.Groups[1].Value, "ServiceBusSender");
        return names;
    }

    private static string? Receiver(InvocationExpressionSyntax call) => call.Expression is MemberAccessExpressionSyntax member ? member.Expression switch
    {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } m => m.Name.Identifier.ValueText,
        _ => null,
    } : null;

    /// <summary>An implementation of the publisher interface in the analysed code that writes to an outbox (an outbox table or store).</summary>
    private static bool ImplementedWithOutbox(Context context, IReadOnlyDictionary<string, string> contents, string type) =>
        context.Code.SelectMany(c => c.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            .Where(c => c.BaseList?.Types.Any(t => SimpleType(t.Type.ToString()) == type) == true)
            .Any(c => c.ToString().Contains("Outbox", StringComparison.OrdinalIgnoreCase));

    /// <summary>Projects in an application that keeps outgoing Wolverine messages in a durable outbox (a message store plus a durable outbox or transactions).</summary>
    private static HashSet<Project> OutboxProjects(Context context)
    {
        var result = new HashSet<Project>();
        foreach (var app in context.Production.Where(p => context.Code.Any(c => c.Project == p && System.IO.Path.GetFileName(c.Path) == "Program.cs")))
        {
            var closure = Closure(app, context.Projects);
            var names = context.Code.Where(c => c.Project is not null && closure.Contains(c.Project))
                .SelectMany(c => c.Root.DescendantNodes().OfType<InvocationExpressionSyntax>()).Select(Invoked).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var store = names.Any(n => n.StartsWith("PersistMessagesWith", StringComparison.Ordinal));
            var outbox = names.Contains("UseDurableOutboxOnAllSendingEndpoints") || names.Contains("UseEntityFrameworkCoreTransactions") || names.Contains("AutoApplyTransactions");
            if (store && outbox) foreach (var p in closure) result.Add(p);
        }
        return result;
    }

    private static string ServiceOf(Context context, Project? project)
    {
        if (project is null) return "";
        var app = context.Production.Where(p => context.Code.Any(c => c.Project == p && System.IO.Path.GetFileName(c.Path) == "Program.cs"))
            .FirstOrDefault(a => a == project || Closure(a, context.Projects).Contains(project));
        return WolverineReviewer.ServiceName(app ?? project);
    }

    // ── Names: literals, constants, base settings ───────────────────────────────────────────────────────────────────

    /// <summary>Field and property names with one string literal initializer across the analysed code («EntraUsers» → «entra.brukere»).</summary>
    private static Dictionary<string, string> Constants(Context context)
    {
        var values = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void Add(string name, ExpressionSyntax? value)
        {
            if (value is LiteralExpressionSyntax l && l.IsKind(SyntaxKind.StringLiteralExpression))
                (values.TryGetValue(name, out var set) ? set : values[name] = new HashSet<string>(StringComparer.Ordinal)).Add(l.Token.ValueText);
        }
        foreach (var c in context.Code)
        {
            foreach (var v in c.Root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Where(v => v.Parent?.Parent is FieldDeclarationSyntax)) Add(v.Identifier.ValueText, v.Initializer?.Value);
            foreach (var p in c.Root.DescendantNodes().OfType<PropertyDeclarationSyntax>()) Add(p.Identifier.ValueText, p.Initializer?.Value ?? p.ExpressionBody?.Expression);
        }
        return values.Where(kv => kv.Value.Count == 1).ToDictionary(kv => kv.Key, kv => kv.Value.First(), StringComparer.Ordinal);
    }

    private static string? Resolve(ExpressionSyntax? expression, Dictionary<string, string> constants) => expression switch
    {
        LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression) => l.Token.ValueText,
        IdentifierNameSyntax id => constants.GetValueOrDefault(id.Identifier.ValueText),
        MemberAccessExpressionSyntax m => constants.GetValueOrDefault(m.Name.Identifier.ValueText),
        PostfixUnaryExpressionSyntax { Operand: var o } => Resolve(o, constants),
        _ => null,
    };

    // ── M-NOC ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The consumers in the analysed code: resolved names (with where) and the consumers whose names are decided at run time.</summary>
    public static (List<(string Name, MessagingEvidenceRef Where)> Names, List<MessagingEvidenceRef> Computed) Consumers(Context context)
    {
        var constants = Constants(context);
        var names = new List<(string, MessagingEvidenceRef)>();
        var computed = new List<MessagingEvidenceRef>();
        foreach (var call in context.Invocations.Where(i => Invoked(i) is { } n && ConsumerCalls.Contains(n)))
        {
            var args = call.ArgumentList.Arguments.Where(a => a.NameColon is null || a.NameColon.Name.Identifier.ValueText is "topicName" or "subscriptionName" or "queueName")
                .Select(a => a.Expression).Where(e => e is not (ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or LambdaExpressionSyntax)).ToList();
            if (args.Count == 0) continue;
            var resolved = args.Select(a => Resolve(a, constants)).ToList();
            foreach (var r in resolved.OfType<string>()) names.Add((r, Where(call, Invoked(call))));
            if (resolved.Any(r => r is null)) computed.Add(Where(call, $"{Invoked(call)}: name decided at run time"));
        }
        foreach (var attribute in context.Code.SelectMany(c => c.Root.DescendantNodes().OfType<AttributeSyntax>())
                     .Where(a => SimpleType(a.Name.ToString()) is "ServiceBusTrigger" or "ServiceBusTriggerAttribute"))
            foreach (var arg in attribute.ArgumentList?.Arguments.Where(a => a.NameEquals is null) ?? [])
            {
                var text = arg.Expression is LiteralExpressionSyntax l ? l.Token.ValueText : Resolve(arg.Expression, constants);
                if (text is null) { computed.Add(Where(attribute, "[ServiceBusTrigger]: name decided at run time")); continue; }
                // %Setting% names a setting: decided at run time.
                if (text.StartsWith('%')) computed.Add(Where(attribute, "[ServiceBusTrigger]: name from a setting"));
                else names.Add((text, Where(attribute, "[ServiceBusTrigger]")));
            }
        return (names, computed.Take(60).ToList());
    }

    /// <summary>Every string literal of the analysed code and every string value of its appsettings files: a declared name written there may be
    /// read by a consumer whose name is computed (generous, so a consumer is never reported missing because its name lives in settings).</summary>
    private static HashSet<string> KnownStrings(Context context, IReadOnlyList<SourceFile> files)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in context.Code.SelectMany(c => c.Root.DescendantTokens()).Where(t => t.IsKind(SyntaxKind.StringLiteralToken))) known.Add(l.ValueText);
        foreach (var f in files.Where(f => System.IO.Path.GetFileName(f.Path).StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) && f.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !IsTestPath(f.Path)))
            foreach (Match m in Regex.Matches(f.Content, "\"([^\"\\\\]{1,200})\"")) known.Add(m.Groups[1].Value);
        return known;
    }

    private static bool IsTestPath(string path) =>
        path.Split('/').Any(s => s.Equals("tests", StringComparison.OrdinalIgnoreCase) || s.Equals("test", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
            || s.EndsWith("E2ETests", StringComparison.OrdinalIgnoreCase) || s.Equals("TestResources", StringComparison.OrdinalIgnoreCase));

    /// <summary>Topics, subscriptions and queues declared in Service Bus emulator configs and Aspire, each with its consumer (or none).</summary>
    public static List<MessagingDeclaredEntity> DeclaredEntities(Context context, IReadOnlyList<SourceFile> files, List<(string Name, MessagingEvidenceRef Where)> consumers)
    {
        var declared = new List<MessagingDeclaredEntity>();
        foreach (var file in files.Where(f => f.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !IsTestPath(f.Path)
                     && f.Content.Contains("\"Namespaces\"", StringComparison.Ordinal) && (f.Content.Contains("\"Topics\"", StringComparison.Ordinal) || f.Content.Contains("\"Queues\"", StringComparison.Ordinal))))
            declared.AddRange(EmulatorConfig(file));
        foreach (var call in context.Invocations.Where(i => Invoked(i) is "AddServiceBusTopic" or "AddServiceBusSubscription" or "AddServiceBusQueue"))
        {
            var literal = call.ArgumentList.Arguments.Select(a => a.Expression).OfType<LiteralExpressionSyntax>().LastOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression));
            if (literal is null) continue;
            var type = Invoked(call) switch { "AddServiceBusTopic" => MessagingEndpointType.Topic, "AddServiceBusSubscription" => MessagingEndpointType.Subscription, _ => MessagingEndpointType.Queue };
            var topic = type == MessagingEndpointType.Subscription && call.Expression is MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax parent } && Invoked(parent) == "AddServiceBusTopic"
                ? parent.ArgumentList.Arguments.Select(a => a.Expression).OfType<LiteralExpressionSyntax>().LastOrDefault()?.Token.ValueText : null;
            declared.Add(new MessagingDeclaredEntity { Type = type, Name = literal.Token.ValueText, Topic = topic, Source = "Aspire", Evidence = Where(call, Invoked(call)) });
        }
        var known = KnownStrings(context, files);
        var byName = consumers.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Where, StringComparer.OrdinalIgnoreCase);
        var subscribedTopics = declared.Where(d => d.Type == MessagingEndpointType.Subscription && d.Topic is not null).Select(d => d.Topic!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. declared
            // A topic with subscriptions is judged by its subscriptions; a queue is not part of M-NOC.
            .Where(d => d.Type == MessagingEndpointType.Subscription || d.Type == MessagingEndpointType.Topic && !subscribedTopics.Contains(d.Name))
            .Select(d => d with
            {
                ConsumedBy = byName.GetValueOrDefault(d.Name)
                    ?? (d.Type == MessagingEndpointType.Subscription && known.Contains(d.Name) ? new MessagingEvidenceRef("", 0, "named in the analysed code or settings") : null),
            })
            .DistinctBy(d => (d.Type, d.Display.ToLowerInvariant()))
            .Take(400)];
    }

    /// <summary>The Service Bus emulator format: UserConfig.Namespaces[].Queues[] and .Topics[].Subscriptions[], each «Name» with its line.</summary>
    private static IEnumerable<MessagingDeclaredEntity> EmulatorConfig(SourceFile file)
    {
        var found = new List<MessagingDeclaredEntity>();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(file.Content, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException) { return found; }
        using (doc)
        {
            var cursor = 0;
            int Line(string name)
            {
                var m = new Regex("\"Name\"\\s*:\\s*\"" + Regex.Escape(name) + "\"").Match(file.Content, Math.Min(cursor, file.Content.Length));
                if (!m.Success) return 1;
                cursor = m.Index + m.Length;
                return file.Content[..m.Index].Count(c => c == '\n') + 1;
            }
            static string? NameOf(JsonElement e) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            static IEnumerable<JsonElement> Items(JsonElement e, string property) =>
                e.ValueKind == JsonValueKind.Object && e.TryGetProperty(property, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];
            var root = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("UserConfig", out var user) ? user : doc.RootElement;
            foreach (var ns in Items(root, "Namespaces"))
            {
                if (NameOf(ns) is { } nsName) Line(nsName);
                foreach (var q in Items(ns, "Queues"))
                    if (NameOf(q) is { } name) found.Add(new() { Type = MessagingEndpointType.Queue, Name = name, Source = "emulator config", Evidence = new(file.Path, Line(name)) });
                foreach (var t in Items(ns, "Topics"))
                {
                    if (NameOf(t) is not { } topic) continue;
                    found.Add(new() { Type = MessagingEndpointType.Topic, Name = topic, Source = "emulator config", Evidence = new(file.Path, Line(topic)) });
                    foreach (var s in Items(t, "Subscriptions"))
                        if (NameOf(s) is { } sub)
                            found.Add(new() { Type = MessagingEndpointType.Subscription, Name = sub, Topic = topic, Source = "emulator config", Evidence = new(file.Path, Line(sub)) });
                }
            }
        }
        return found;
    }
}
