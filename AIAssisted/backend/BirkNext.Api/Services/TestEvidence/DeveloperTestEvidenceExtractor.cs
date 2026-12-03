using BirkNext.TestEvidence;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BirkNext.Api.Services.TestEvidence;

/// <summary>
/// Developer Test Coverage Review (2026-12-02): how a developer test verifies, read from its syntax by a catalog of known libraries
/// (<see cref="DeveloperTestEvidenceRules.Libraries"/>). Deterministic and offline; imported code is parsed, never compiled or executed.
/// <list type="bullet">
/// <item>A library's patterns count only in a test project that references the library (Shouldly's <c>ShouldBe</c> in a project without Shouldly is
///   not Shouldly). xUnit's <c>Assert</c> counts in every xUnit project.</item>
/// <item>Checks are read from the test method's own body. Test doubles and hosts are read from the method (scope Method) and from the rest of its
///   class — fields, constructor, helpers, base type (scope Class: whether THIS test uses it is not confirmed).</item>
/// <item>What the catalog does not know stays unknown: an assertion-like helper is recorded as <see cref="DevCheckKind.Custom"/> (a call, not proof).</item>
/// </list>
/// </summary>
public static class DeveloperTestEvidenceExtractor
{
    private const int MaxPerTest = 40;
    private const int MaxDetail = 160;

    private static readonly HashSet<string> XunitAssertEquality = new(StringComparer.Ordinal) { "Equal", "NotEqual", "StrictEqual", "NotStrictEqual", "Same", "NotSame", "Matches", "DoesNotMatch", "StartsWith", "EndsWith", "IsType", "IsNotType", "IsAssignableFrom", "Equivalent" };
    private static readonly HashSet<string> XunitAssertCollection = new(StringComparer.Ordinal) { "Single", "Empty", "NotEmpty", "Collection", "All", "Distinct", "InRange", "NotInRange" };
    private static readonly HashSet<string> XunitAssertMembership = new(StringComparer.Ordinal) { "Contains", "DoesNotContain", "Subset", "Superset", "ProperSubset", "ProperSuperset" };
    private static readonly HashSet<string> XunitAssertException = new(StringComparer.Ordinal) { "Throws", "ThrowsAsync", "ThrowsAny", "ThrowsAnyAsync", "ThrowsException", "ThrowsExceptionAsync" };

    public static SourceTestVerification Extract(MethodDeclarationSyntax method, TypeDeclarationSyntax type, IReadOnlyCollection<string> packages, bool complete, string? originalSource = null)
    {
        var has = (string prefix) => packages.Any(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        var libs = new Libs(Shouldly: has("Shouldly"), Fluent: has("FluentAssertions") || has("AwesomeAssertions"), MsTest: has("MSTest"), NUnit: has("NUnit"),
            Bunit: has("bunit"), NSubstitute: has("NSubstitute"), Moq: has("Moq"), FakeItEasy: has("FakeItEasy"), WireMock: has("WireMock.Net"), MockHttp: has("RichardSzalay.MockHttp"),
            Testcontainers: has("Testcontainers"));
        SyntaxNode? body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
        var checks = new List<DevRecognizedCheck>();
        var doubles = new List<DevRecognizedDouble>();
        if (body is not null)
        {
            foreach (var invocation in body.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                if (checks.Count >= MaxPerTest) break;
                checks.AddRange(Checks(invocation, libs));
            }
            checks.AddRange(Boundaries(body));
            doubles.AddRange(Doubles(body, libs, DevEvidenceScope.Method));
        }
        // The rest of the class: everything but the other test methods (their doubles belong to them).
        foreach (var member in type.Members.Where(m => m != method && !(m is MethodDeclarationSyntax other && IsTest(other))))
            doubles.AddRange(Doubles(member, libs, DevEvidenceScope.Class));
        foreach (var baseType in type.BaseList?.Types ?? [])
            if (Host(baseType.Type.ToString(), libs) is { } host) doubles.Add(host with { Scope = DevEvidenceScope.Class, Line = LineOf(baseType) });
        // Primary-constructor fixtures (class X(SkoleWebApplicationFactory factory)): the bundled parser predates primary constructors, so the discovery
        // blanks them before parsing; their parameter types are read from the original text of exactly this class's declaration.
        foreach (var (typeName, line) in PrimaryConstructorTypes(originalSource, type.Identifier.ValueText))
            if (Host(typeName, libs) is { } host) doubles.Add(host with { Scope = DevEvidenceScope.Class, Line = line });

        return new SourceTestVerification
        {
            RuleVersion = DeveloperTestEvidenceRules.Version, Complete = complete,
            Checks = [.. checks.DistinctBy(c => (c.Kind, c.Line, c.Detail)).Take(MaxPerTest)],
            Doubles = [.. doubles.DistinctBy(d => (d.Kind, d.Target, d.Scope, d.Line)).OrderBy(d => d.Scope).ThenBy(d => d.Line).Take(MaxPerTest)],
            DeclaredEndToEnd = DeclaredEndToEnd(method, type),
            ClassDescription = ClassDescription(type),
        };
    }

    /// <summary>The developers' description of the (outermost) test class: its XML <c>&lt;summary&gt;</c> as plain text — <c>&lt;see cref="X"/&gt;</c>
    /// becomes X, other tags are dropped — bounded. Quoted as written; null when there is none.</summary>
    internal static string? ClassDescription(TypeDeclarationSyntax type)
    {
        var outer = type.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Last();
        var doc = outer.GetLeadingTrivia().Select(t => t.GetStructure()).OfType<DocumentationCommentTriviaSyntax>().FirstOrDefault();
        var summary = doc?.Content.OfType<XmlElementSyntax>().FirstOrDefault(e => e.StartTag.Name.ToString() == "summary");
        if (summary is null) return null;
        var text = new System.Text.StringBuilder();
        foreach (var node in summary.Content)
        {
            switch (node)
            {
                case XmlTextSyntax t: foreach (var token in t.TextTokens) text.Append(token.ValueText); break;
                case XmlEmptyElementSyntax e: text.Append(' ').Append(e.Attributes.OfType<XmlCrefAttributeSyntax>().FirstOrDefault()?.Cref.ToString().Split('.')[^1]
                    ?? e.Attributes.OfType<XmlNameAttributeSyntax>().FirstOrDefault()?.Identifier.ToString() ?? "").Append(' '); break;
                case XmlElementSyntax inner: text.Append(' ').Append(string.Concat(inner.Content.OfType<XmlTextSyntax>().SelectMany(x => x.TextTokens).Select(x => x.ValueText))).Append(' '); break;
            }
        }
        var clean = System.Text.RegularExpressions.Regex.Replace(text.ToString(), @"\s+", " ").Trim();
        return clean.Length == 0 ? null : Bound(clean, 400);
    }

    private sealed record Libs(bool Shouldly, bool Fluent, bool MsTest, bool NUnit, bool Bunit, bool NSubstitute, bool Moq, bool FakeItEasy, bool WireMock, bool MockHttp, bool Testcontainers);

    private static bool IsTest(MethodDeclarationSyntax m) => m.AttributeLists.SelectMany(a => a.Attributes).Any(a => Name(a.Name.ToString()) is "Fact" or "Theory" or "TestMethod" or "Test" or "TestCase");

    private static string Name(string attribute)
    {
        var n = attribute.Split('.')[^1];
        return n.EndsWith("Attribute", StringComparison.Ordinal) ? n[..^"Attribute".Length] : n;
    }

    private static IEnumerable<DevRecognizedCheck> Checks(InvocationExpressionSyntax invocation, Libs libs)
    {
        // An unqualified helper (AssertReportIsValid(…), a static import): a call that looks like an assertion, recorded as such — never as proof.
        if (invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: var helper }
            && (helper.StartsWith("Assert", StringComparison.Ordinal) || helper.StartsWith("Verify", StringComparison.Ordinal) || helper.StartsWith("Expect", StringComparison.Ordinal)))
        {
            yield return new(DevCheckKind.Custom, "A-CUSTOM", "ukjent", LineOf(invocation), Detail(invocation));
            yield break;
        }
        if (invocation.Expression is not MemberAccessExpressionSyntax access) yield break;
        var name = access.Name.Identifier.ValueText;
        var receiver = access.Expression.ToString();
        var line = LineOf(invocation);
        var text = Detail(invocation);
        var args = invocation.ArgumentList.Arguments;
        var mentionsStatus = text.Contains("HttpStatusCode.", StringComparison.Ordinal) || text.Contains("StatusCode", StringComparison.Ordinal);
        var mentionsAccess = text.Contains("HttpStatusCode.Forbidden", StringComparison.Ordinal) || text.Contains("HttpStatusCode.Unauthorized", StringComparison.Ordinal);

        DevCheckKind? kind = null; string? rule = null; string? library = null;
        // xUnit / MSTest Assert.X(…)
        if (receiver is "Assert" or "Xunit.Assert" or "CollectionAssert" or "StringAssert")
        {
            library = libs.MsTest && receiver != "Xunit.Assert" ? "xUnit/MSTest" : "xUnit";
            if (name is "True" or "False" or "IsTrue" or "IsFalse")
            {
                var literal = args.FirstOrDefault()?.Expression;
                var trivial = literal is LiteralExpressionSyntax l && (l.IsKind(SyntaxKind.TrueLiteralExpression) && name is "True" or "IsTrue" || l.IsKind(SyntaxKind.FalseLiteralExpression) && name is "False" or "IsFalse");
                (kind, rule) = trivial ? (DevCheckKind.Trivial, "A-XUNIT-TRIVIAL") : (DevCheckKind.Boolean, "A-XUNIT-BOOL");
            }
            else if (name is "Null" or "NotNull" or "IsNull" or "IsNotNull") (kind, rule) = (DevCheckKind.Null, "A-XUNIT-NULL");
            else if (XunitAssertException.Contains(name)) (kind, rule) = (DevCheckKind.Exception, "A-XUNIT-THROWS");
            else if (XunitAssertCollection.Contains(name)) (kind, rule) = (DevCheckKind.Collection, "A-XUNIT-COLLECTION");
            else if (XunitAssertMembership.Contains(name)) (kind, rule) = (DevCheckKind.Membership, "A-XUNIT-CONTAINS");
            else if (XunitAssertEquality.Contains(name) || name is "AreEqual" or "AreNotEqual" or "AreSame") (kind, rule) = (DevCheckKind.Equality, "A-XUNIT-EQ");
            else if (name == "That" && libs.NUnit) (kind, rule, library) = (DevCheckKind.Equality, "A-NUNIT-THAT", "NUnit");
        }
        // Shouldly: x.ShouldBe(…), Should.Throw(…)
        else if (libs.Shouldly && (name.StartsWith("Should", StringComparison.Ordinal) || receiver == "Should"))
        {
            library = "Shouldly";
            if (receiver == "Should" || name.StartsWith("ShouldThrow", StringComparison.Ordinal) || name.StartsWith("ShouldNotThrow", StringComparison.Ordinal)) (kind, rule) = (DevCheckKind.Exception, "A-SHOULDLY-THROW");
            else if (name is "ShouldBeTrue" or "ShouldBeFalse")
                (kind, rule) = access.Expression is LiteralExpressionSyntax l && (l.IsKind(SyntaxKind.TrueLiteralExpression) && name == "ShouldBeTrue" || l.IsKind(SyntaxKind.FalseLiteralExpression) && name == "ShouldBeFalse")
                    ? (DevCheckKind.Trivial, "A-SHOULDLY-TRIVIAL") : (DevCheckKind.Boolean, "A-SHOULDLY-BOOL");
            else if (name is "ShouldBeNull" or "ShouldNotBeNull") (kind, rule) = (DevCheckKind.Null, "A-SHOULDLY-NULL");
            else if (name is "ShouldBeEmpty" or "ShouldNotBeEmpty" or "ShouldHaveSingleItem" or "ShouldAllBe" or "ShouldBeUnique" || name.StartsWith("ShouldBeInOrder", StringComparison.Ordinal))
                (kind, rule) = (DevCheckKind.Collection, "A-SHOULDLY-COLLECTION");
            else if (name.StartsWith("ShouldContain", StringComparison.Ordinal) || name.StartsWith("ShouldNotContain", StringComparison.Ordinal) || name is "ShouldBeSubsetOf" or "ShouldBeOneOf" or "ShouldNotBeOneOf")
                (kind, rule) = (DevCheckKind.Membership, "A-SHOULDLY-CONTAINS");
            else if (name.StartsWith("Should", StringComparison.Ordinal)) (kind, rule) = (DevCheckKind.Equality, "A-SHOULDLY-EQ");
        }
        // FluentAssertions / AwesomeAssertions: x.Should().Be(…)
        else if (libs.Fluent && access.Expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Should" } })
        {
            library = "FluentAssertions";
            (kind, rule) = name switch
            {
                "BeTrue" or "BeFalse" => (DevCheckKind.Boolean, "A-FLUENT-BOOL"),
                "BeNull" or "NotBeNull" => (DevCheckKind.Null, "A-FLUENT-NULL"),
                "Throw" or "ThrowAsync" or "ThrowExactly" or "ThrowExactlyAsync" or "NotThrow" or "NotThrowAsync" => (DevCheckKind.Exception, "A-FLUENT-THROW"),
                "HaveCount" or "BeEmpty" or "NotBeEmpty" or "ContainSingle" or "OnlyContain" or "AllSatisfy" or "HaveCountGreaterThan" or "HaveCountLessThan" or "BeInAscendingOrder" or "BeInDescendingOrder" => (DevCheckKind.Collection, "A-FLUENT-COLLECTION"),
                "Contain" or "NotContain" or "BeSubsetOf" or "ContainKey" or "ContainEquivalentOf" or "BeOneOf" => (DevCheckKind.Membership, "A-FLUENT-CONTAINS"),
                "HaveStatusCode" or "BeSuccessful" or "HaveError" or "HaveClientError" or "HaveServerError" => (DevCheckKind.HttpStatus, "A-FLUENT-HTTP"),
                _ => (DevCheckKind.Equality, "A-FLUENT-EQ"),
            };
        }
        // bUnit: rendered markup checks.
        else if (libs.Bunit && name is "MarkupMatches" or "WaitForAssertion" or "WaitForElement" or "WaitForState") (kind, rule, library) = (DevCheckKind.Ui, "A-BUNIT-UI", "bUnit");
        // Anything that looks like an assertion helper but is not in the catalog: a call, never proof.
        else if (name.StartsWith("Assert", StringComparison.Ordinal) || name.StartsWith("Verify", StringComparison.Ordinal) || name.StartsWith("Expect", StringComparison.Ordinal) || name.StartsWith("Ensure", StringComparison.Ordinal) && name != "EnsureSuccessStatusCode")
            (kind, rule, library) = (DevCheckKind.Custom, "A-CUSTOM", "ukjent");
        else if (name == "EnsureSuccessStatusCode") (kind, rule, library) = (DevCheckKind.HttpStatus, "A-HTTP-ENSURE", ".NET");
        if (kind is not { } k) yield break;

        // A comparison of a status code is an HTTP-status check, not a check of the result (so DEV-006 can see «status only»).
        if (k == DevCheckKind.Equality && mentionsStatus) yield return new(DevCheckKind.HttpStatus, "A-HTTP-STATUS", library!, line, text);
        else
        {
            yield return new(k, rule!, library!, line, text);
            if (k is not (DevCheckKind.Custom or DevCheckKind.HttpStatus or DevCheckKind.Trivial) && mentionsStatus) yield return new(DevCheckKind.HttpStatus, "A-HTTP-STATUS", library!, line, text);
        }
        if (mentionsAccess) yield return new(DevCheckKind.Authorization, "A-HTTP-ACCESS", library!, line, text);
        // A check on rendered markup (bUnit Find/FindAll/Markup/TextContent) is a UI check too.
        if (libs.Bunit && k is not DevCheckKind.Ui && (receiver.Contains(".Find(", StringComparison.Ordinal) || receiver.Contains(".FindAll(", StringComparison.Ordinal)
                || receiver.Contains(".Markup", StringComparison.Ordinal) || receiver.Contains(".TextContent", StringComparison.Ordinal)))
            yield return new(DevCheckKind.Ui, "A-BUNIT-UI", "bUnit", line, text);
    }

    private static readonly string[] StorageTypes = ["BlobContainerClient", "BlobClient", "BlobServiceClient", "GetBlobsAsync", "DownloadContentAsync", "TableClient", "QueueClient", "SqlConnection", "SqlCommand"];
    private static readonly string[] MessagingTypes = ["ServiceBusClient", "ServiceBusSender", "ServiceBusReceiver", "ServiceBusProcessor", "EventProcessorClient", "IMessageBus", "ITestHarness", "IPublishEndpoint"];

    /// <summary>Azure Event Hubs clients by their naming pattern (EventHub…Client) — recognised in imported tests, never used here (the API keeps
    /// exactly one Event Hubs send path; an architecture test checks that no other file names the producer type).</summary>
    private static bool IsEventHubClient(string name) => name.StartsWith("EventHub", StringComparison.Ordinal) && name.EndsWith("Client", StringComparison.Ordinal);

    /// <summary>What the test body reaches directly: storage, messaging and GraphQL (identifiers and request text in the body — never helpers).</summary>
    private static IEnumerable<DevRecognizedCheck> Boundaries(SyntaxNode body)
    {
        foreach (var id in body.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            var n = id.Identifier.ValueText;
            if (StorageTypes.Contains(n) || n.EndsWith("DbContext", StringComparison.Ordinal) && n.Length > "DbContext".Length)
                yield return new(DevCheckKind.Storage, "B-STORAGE", ".NET/Azure SDK", LineOf(id), n);
            else if (MessagingTypes.Contains(n) || IsEventHubClient(n)) yield return new(DevCheckKind.Messaging, "B-MESSAGING", ".NET/Azure SDK", LineOf(id), n);
        }
        foreach (var literal in body.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)))
        {
            var v = literal.Token.ValueText.TrimStart();
            // A SQL statement the test runs against its database (a count or read in the test body).
            if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^(SELECT\b[\s\S]*\bFROM\b|INSERT\s+INTO\b|UPDATE\s+\S+\s+SET\b|DELETE\s+FROM\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                yield return new(DevCheckKind.Storage, "B-SQL", "SQL", LineOf(literal), Bound(v, 60));
                continue;
            }
            if (v.Contains("/graphql", StringComparison.OrdinalIgnoreCase) || v.StartsWith("query ", StringComparison.Ordinal) || v.StartsWith("query{", StringComparison.Ordinal)
                || v.StartsWith("{ query", StringComparison.Ordinal) || v.StartsWith("mutation ", StringComparison.Ordinal))
                yield return new(DevCheckKind.GraphQl, "B-GRAPHQL", "GraphQL", LineOf(literal), Bound(literal.Token.ValueText, 60));
        }
    }

    private static IEnumerable<DevRecognizedDouble> Doubles(SyntaxNode node, Libs libs, DevEvidenceScope scope)
    {
        foreach (var n in node.DescendantNodesAndSelf())
        {
            switch (n)
            {
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "Substitute" }, Name: GenericNameSyntax g } } when libs.NSubstitute && g.Identifier.ValueText is "For" or "ForPartsOf":
                    yield return new(DevDoubleKind.Substitute, "D-NSUBSTITUTE", "NSubstitute", g.TypeArgumentList.Arguments.FirstOrDefault()?.ToString(), scope, LineOf(n));
                    break;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "A" }, Name: GenericNameSyntax { Identifier.ValueText: "Fake" } f } } when libs.FakeItEasy:
                    yield return new(DevDoubleKind.Fake, "D-FAKEITEASY", "FakeItEasy", f.TypeArgumentList.Arguments.FirstOrDefault()?.ToString(), scope, LineOf(n));
                    break;
                case ObjectCreationExpressionSyntax creation:
                {
                    var typeName = creation.Type.ToString();
                    var simple = creation.Type is GenericNameSyntax gn ? gn.Identifier.ValueText : typeName.Split('.')[^1];
                    if (libs.Moq && simple == "Mock" && creation.Type is GenericNameSyntax mock)
                        yield return new(DevDoubleKind.MockObject, "D-MOQ", "Moq", mock.TypeArgumentList.Arguments.FirstOrDefault()?.ToString(), scope, LineOf(n));
                    else if (libs.MockHttp && simple == "MockHttpMessageHandler")
                        yield return new(DevDoubleKind.HttpStub, "D-MOCKHTTP", "MockHttp", null, scope, LineOf(n));
                    else if (Host(typeName, libs) is { } host) yield return host with { Scope = scope, Line = LineOf(n) };
                    // A hand-written test double registered or created by name: Mock*/Fake*/Stub* types.
                    else if (simple.Length > 4 && (simple.StartsWith("Mock", StringComparison.Ordinal) || simple.StartsWith("Fake", StringComparison.Ordinal) || simple.StartsWith("Stub", StringComparison.Ordinal)) && char.IsUpper(simple[4]))
                        yield return new(DevDoubleKind.Fake, "D-HANDWRITTEN", "egen testdobbel", simple, scope, LineOf(n));
                    break;
                }
                // A fixture or host named by a constructor parameter or a field/property type (xUnit injects fixtures through constructors).
                case ParameterSyntax { Type: { } pt } when Host(pt.ToString(), libs) is { } byParameter:
                    yield return byParameter with { Scope = scope, Line = LineOf(n) };
                    break;
                case VariableDeclarationSyntax { Type: { } vt } when n.Parent is FieldDeclarationSyntax && Host(vt.ToString(), libs) is { } byField:
                    yield return byField with { Scope = scope, Line = LineOf(n) };
                    break;
                case PropertyDeclarationSyntax { Type: { } prt } when Host(prt.ToString(), libs) is { } byProperty:
                    yield return byProperty with { Scope = scope, Line = LineOf(n) };
                    break;
                case IdentifierNameSyntax id when libs.WireMock && id.Identifier.ValueText == "WireMockServer":
                    yield return new(DevDoubleKind.HttpStub, "D-WIREMOCK", "WireMock.Net", null, scope, LineOf(n));
                    break;
                case InvocationExpressionSyntax { Expression: GenericNameSyntax or MemberAccessExpressionSyntax } render when libs.Bunit
                    && (render.Expression is GenericNameSyntax { Identifier.ValueText: "Render" or "RenderComponent" } || render.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.ValueText: "Render" or "RenderComponent" } }):
                    yield return new(DevDoubleKind.ComponentHost, "H-BUNIT", "bUnit", null, scope, LineOf(n));
                    break;
            }
        }
    }

    /// <summary>The parameter types of a primary constructor of the named class, record or struct in the original source (generic arguments kept
    /// together). Empty when there is none or the text is not available.</summary>
    internal static List<(string Type, int Line)> PrimaryConstructorTypes(string? source, string typeName)
    {
        var result = new List<(string, int)>();
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(typeName)) return result;
        var match = System.Text.RegularExpressions.Regex.Match(source, $@"\b(?:class|record|struct)\s+{System.Text.RegularExpressions.Regex.Escape(typeName)}\s*(?:<[^>()]*>)?\s*\(",
            System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(200));
        if (!match.Success) return result;
        var line = source[..match.Index].Count(c => c == '\n') + 1;
        var depth = 0; var start = match.Index + match.Length; var parts = new List<string>();
        for (var i = start; i < source.Length; i++)
        {
            var c = source[i];
            if (c is '<' or '(' or '[') depth++;
            else if (c is '>' or ']' || c == ')' && depth > 0) depth--;
            else if (c == ')' && depth == 0) { parts.Add(source[start..i]); break; }
            else if (c == ',' && depth == 0) { parts.Add(source[start..i]); start = i + 1; }
        }
        foreach (var part in parts)
        {
            var p = System.Text.RegularExpressions.Regex.Replace(part, @"\s+", " ").Trim();
            var cut = p.LastIndexOf(' ');
            if (cut > 0) result.Add((p[..cut].Trim(), line));
        }
        return result;
    }

    /// <summary>A test host, component host, emulator or container named by a type (base type, constructor fixture, object creation).</summary>
    private static DevRecognizedDouble? Host(string typeName, Libs libs)
    {
        var simple = typeName.Split('<')[0].Split('.')[^1];
        if (simple == "WebApplicationFactory" || simple.EndsWith("WebFactory", StringComparison.Ordinal) || simple.EndsWith("WebApplicationFactory", StringComparison.Ordinal))
            return new(DevDoubleKind.TestHost, "H-WEBAPPFACTORY", "Mvc.Testing", simple, DevEvidenceScope.Method, 0);
        if (libs.Bunit && simple is "BunitContext" or "TestContext" or "TestContextWrapper" or "BunitTestContext")
            return new(DevDoubleKind.ComponentHost, "H-BUNIT", "bUnit", simple, DevEvidenceScope.Method, 0);
        if (simple.Contains("Azurite", StringComparison.OrdinalIgnoreCase) || simple.Contains("Emulator", StringComparison.OrdinalIgnoreCase))
            return new(DevDoubleKind.Emulator, "H-EMULATOR", "emulator", simple, DevEvidenceScope.Method, 0);
        if (simple.EndsWith("ContainerFixture", StringComparison.Ordinal) || libs.Testcontainers && simple.EndsWith("Container", StringComparison.Ordinal))
            return new(DevDoubleKind.Container, "H-CONTAINER", "Testcontainers", simple, DevEvidenceScope.Method, 0);
        return null;
    }

    /// <summary>Why a test is declared end-to-end: its method or class name (EndToEnd / E2E as a word part) or a comment on or in it that says so
    /// («TEST-E-01», «end-to-end», «e2e»). A label only.</summary>
    private static string? DeclaredEndToEnd(MethodDeclarationSyntax method, TypeDeclarationSyntax type)
    {
        static bool Named(string n) => n.Contains("EndToEnd", StringComparison.Ordinal) || n.Contains("E2E", StringComparison.Ordinal);
        if (Named(method.Identifier.ValueText)) return $"metodenavnet {method.Identifier.ValueText}";
        foreach (var trivia in method.DescendantTrivia().Concat(method.GetLeadingTrivia()))
        {
            if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && !trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)) continue;
            var text = trivia.ToString();
            if (System.Text.RegularExpressions.Regex.IsMatch(text, @"TEST-E-\d+|\bend-to-end\b|\be2e\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return $"kommentaren «{Bound(text.TrimStart('/', '*', ' '), 80)}»";
        }
        return Named(type.Identifier.ValueText) ? $"klassenavnet {type.Identifier.ValueText}" : null;
    }

    private static int LineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    /// <summary>The call as written, one line, bounded, with the same secret redaction as every other source label (the UI escapes it).</summary>
    private static string Detail(SyntaxNode node)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(node.ToString(), @"\s+", " ");
        text = BirkNext.Api.Services.LocalHttpsProxy.SensitiveDataRedactor.RedactText(BirkNext.Api.Services.DependencyReview.DependencyEvidenceRedaction.Redact(text));
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(?i)(SECRET_SENTINEL\w*|(?:password|clientsecret|accesskey|sharedaccesskey|token)[_=][^/\s""]+)", "[redacted]");
        return Bound(text, MaxDetail);
    }
    private static string Bound(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}
