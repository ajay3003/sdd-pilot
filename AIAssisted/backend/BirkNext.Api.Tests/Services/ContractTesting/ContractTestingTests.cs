using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BirkNext.Api.Data;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.ContractAnalysis;
using BirkNext.Api.Services.ContractTesting;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.TestData;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.ContractTesting;
using BirkNext.ExecutionEvidence;
using BirkNext.SourceDomains;
using BirkNext.TestData;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BirkNext.Api.Tests.Services.ContractTesting;

/// <summary>
/// The REST contract-driven workflow end to end against a synthetic loopback API: import (YAML upload, URL, unchanged re-import, new version),
/// stable operation identity, draft generation, the Test Data picker (compatible datasets, missing required values), pinned binding,
/// readiness (contract, Test Data, environment, authentication), a run through Execution Evidence with operation/Test Data/definition
/// references, the latest result per test, and the impact of a new contract version. The server's observations are the oracle.
/// </summary>
public sealed class ContractTestingTests : IAsyncLifetime
{
    private LoopbackHttpTestServer _server = null!;
    private readonly ConcurrentQueue<(string Method, string PathAndQuery, string Body, string? Authorization)> _seen = new();
    private ServiceProvider _services = null!;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-cdt-" + Guid.NewGuid().ToString("N"));
    private AuthoredTestDataStore _authored = null!;
    private TestDataRegistryStore _registry = null!;
    private TestDataCatalog _catalog = null!;

    public const string V1Yaml = """
        openapi: 3.0.3
        info:
          title: Synthetic Children API
          version: "1.0"
        paths:
          /children/{id}:
            get:
              operationId: getChild
              parameters:
                - name: id
                  in: path
                  required: true
                  schema:
                    type: integer
              responses:
                "200":
                  description: ok
                  content:
                    application/json:
                      schema:
                        $ref: "#/components/schemas/Child"
                "404":
                  description: missing
          /children:
            get:
              parameters:
                - name: status
                  in: query
                  required: true
                  schema:
                    type: string
                    enum:
                      - active
                      - inactive
              responses:
                "200":
                  description: ok
                  content:
                    application/json:
                      schema:
                        type: array
                        items:
                          $ref: "#/components/schemas/Child"
                "400":
                  description: bad
            post:
              requestBody:
                required: true
                content:
                  application/json:
                    schema:
                      $ref: "#/components/schemas/NewChild"
              responses:
                "201":
                  description: created
                  content:
                    application/json:
                      schema:
                        $ref: "#/components/schemas/Child"
                "400":
                  description: bad
          /admin/reports:
            get:
              security:
                - bearer: []
              responses:
                "200":
                  description: ok
        components:
          securitySchemes:
            bearer:
              type: http
              scheme: bearer
          schemas:
            Child:
              type: object
              required:
                - id
                - name
              properties:
                id:
                  type: integer
                name:
                  type: string
                age:
                  type: integer
            NewChild:
              type: object
              required:
                - name
                - age
              properties:
                name:
                  type: string
                age:
                  type: integer
                nickname:
                  type: string
        """;

    [Fact]
    public void A_field_added_to_a_type_only_ever_returned_is_compatible_even_when_required()
    {
        // Found by the Contract Testing workflow test: v2 of a REST contract added a required field to a response-only type, and Changes called it
        // "Potentially breaking" while its own impact analysis said "no evidence of impact" - the server sends more, consumers are unaffected.
        SourceContract Contract() => new()
        {
            Operations =
            [
                new("GET /children/{id}", "get", "/children/{id}", ["id"]) { ResponseSchemas = new() { ["200"] = "Child" } },
                new("POST /children", "post", "/children", []) { RequestSchema = "NewChild", ResponseSchemas = new() { ["201"] = "Child" } },
            ],
        };
        SourceEvidenceChange Change(ContractChangeClass kind, string member) =>
            new(SourceEvidenceDomain.Contracts, SourceEvidenceChangeKind.Added, "Field", $"contract|{member}", member, member, kind);
        var changes = ContractTestRules.WithDirection(
        [
            Change(ContractChangeClass.FieldAddedRequired, "Child.fullName"), Change(ContractChangeClass.FieldRemoved, "Child.name"),
            Change(ContractChangeClass.FieldAddedRequired, "NewChild.birthYear"), Change(ContractChangeClass.FieldAddedOptional, "NewChild.note"),
            Change(ContractChangeClass.FieldRemoved, "NewChild.legacy"), Change(ContractChangeClass.FieldAddedRequired, "Address.zip"),
        ], Contract(), Contract());

        changes.Select(c => (c.Name, c.CompatibilityConcern)).Should().Equal(
            ("Child.fullName", ContractCompatibilityConcern.PotentiallyCompatible), ("Child.name", ContractCompatibilityConcern.PotentiallyBreaking),
            ("NewChild.birthYear", ContractCompatibilityConcern.PotentiallyBreaking), ("NewChild.note", ContractCompatibilityConcern.PotentiallyCompatible),
            ("NewChild.legacy", ContractCompatibilityConcern.NeedsReview), ("Address.zip", (ContractCompatibilityConcern?)null));
    }

    /// <summary>v2: GET /children gains a required query parameter, NewChild a required field, Child loses age, /admin/reports is removed.</summary>
    public const string V2Json = """
        { "openapi": "3.0.3", "info": { "title": "Synthetic Children API", "version": "2.0" },
          "paths": {
            "/children/{id}": { "get": { "operationId": "getChild", "parameters": [ { "name": "id", "in": "path", "required": true, "schema": { "type": "integer" } } ],
              "responses": { "200": { "description": "ok", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Child" } } } }, "404": { "description": "missing" } } } },
            "/children": {
              "get": { "parameters": [ { "name": "status", "in": "query", "required": true, "schema": { "type": "string", "enum": ["active", "inactive"] } },
                                       { "name": "school", "in": "query", "required": true, "schema": { "type": "string" } } ],
                "responses": { "200": { "description": "ok", "content": { "application/json": { "schema": { "type": "array", "items": { "$ref": "#/components/schemas/Child" } } } } }, "400": { "description": "bad" } } },
              "post": { "requestBody": { "required": true, "content": { "application/json": { "schema": { "$ref": "#/components/schemas/NewChild" } } } },
                "responses": { "201": { "description": "created", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Child" } } } }, "400": { "description": "bad" } } } } },
          "components": { "schemas": {
            "Child": { "type": "object", "required": ["id", "name"], "properties": { "id": { "type": "integer" }, "name": { "type": "string" } } },
            "NewChild": { "type": "object", "required": ["name", "age", "birthYear"], "properties": { "name": { "type": "string" }, "age": { "type": "integer" }, "nickname": { "type": "string" }, "birthYear": { "type": "integer" } } } } } }
        """;

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _server = new LoopbackHttpTestServer(Handle);
        _server.Start();
        _authored = new AuthoredTestDataStore(_dir);
        _registry = new TestDataRegistryStore(_dir, NullLogger<TestDataRegistryStore>.Instance);
        _catalog = new TestDataCatalog([new AuthoredTestDataProvider(_authored)], null, _registry);
        var services = new ServiceCollection();
        var db = $"cdt-{Guid.NewGuid():N}";
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(db));
        services.AddLogging();
        services.AddScoped<ExecutionEvidenceStore>();
        services.AddTransient<EvidenceCaptureHandler>();
        services.AddHttpClient(ExecutionRunService.ClientName).ConfigurePrimaryHttpMessageHandler(ExecutionRunService.CreatePrimaryHandler).AddHttpMessageHandler<EvidenceCaptureHandler>();
        services.AddSingleton<IApiEnvironmentSafetyPolicy>(ApiEnvironmentSafetyPolicy.Default);
        services.AddSingleton<ExecutionRunService>();
        services.AddSingleton<IContractSourceFetcher>(new ContractSourceFetcher(new HttpClient(ContractSourcePolicy.CreateHandler())));
        services.AddSingleton(_authored);
        services.AddSingleton(_catalog);
        services.AddScoped<ContractRegistryService>();
        services.AddScoped<ContractTestService>();
        services.AddScoped<IExecutionContractValidator, ContractCallValidator>();
        _services = services.BuildServiceProvider();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _server.StopAsync();
        await _services.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private async Task Handle(HttpListenerContext c)
    {
        var path = c.Request.Url!.AbsolutePath;
        string body;
        using (var reader = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = await reader.ReadToEndAsync();
        if (path != "/openapi.yaml") _seen.Enqueue((c.Request.HttpMethod, c.Request.Url.PathAndQuery, body, c.Request.Headers["Authorization"]));
        async Task Send(int status, string text, string type = "application/json")
        {
            c.Response.StatusCode = status; c.Response.ContentType = type;
            var bytes = Encoding.UTF8.GetBytes(text);
            c.Response.ContentLength64 = bytes.Length;
            await c.Response.OutputStream.WriteAsync(bytes);
            c.Response.Close();
        }
        var query = c.Request.QueryString;
        switch (path)
        {
            case "/openapi.yaml": await Send(200, V1Yaml, "application/yaml"); break;
            case "/children/7": await Send(200, """{"id":7,"name":"Testbarn"}"""); break;
            case "/children/8": await Send(200, """{"id":8,"name":"Testbarn"}"""); break;
            case "/children" when c.Request.HttpMethod == "GET":
                if (query["status"] is "active" or "inactive") await Send(200, """[{"id":7,"name":"Testbarn"}]"""); else await Send(400, """{"error":"status is required"}""");
                break;
            case "/children" when c.Request.HttpMethod == "POST":
                var json = JsonNode.Parse(body.Length == 0 ? "{}" : body) as JsonObject;
                if (json?["name"] is not null && json["age"] is JsonValue age && age.TryGetValue<int>(out _)) await Send(201, """{"id":8,"name":"Testbarn"}""");
                else await Send(400, """{"error":"name and a numeric age are required"}""");
                break;
            case "/admin/reports": await Send(401, """{"error":"unauthorized"}"""); break;
            case "/graphql": await Send(200, GraphQlAnswer(body)); break;
            default: await Send(404, """{"error":"no route"}"""); break;
        }
    }

    public const string GraphQlV1 = """
        "A registered child"
        type Child { id: ID! name: String! age: Int status: Status }
        enum Status { ACTIVE INACTIVE }
        input NewChildInput { name: String! age: Int! nickname: String }
        type Query { child(id: ID!): Child children(status: Status): [Child!]! forbiddenReport: String }
        type Mutation { createChild(input: NewChildInput!): Child! }
        """;

    /// <summary>v2: NewChildInput gains a required birthYear, Status loses INACTIVE, Child loses age, forbiddenReport is removed.</summary>
    public const string GraphQlV2 = """
        type Child { id: ID! name: String! status: Status }
        enum Status { ACTIVE }
        input NewChildInput { name: String! age: Int! nickname: String birthYear: Int! }
        type Query { child(id: ID!): Child children(status: Status): [Child!]! }
        type Mutation { createChild(input: NewChildInput!): Child! }
        """;

    /// <summary>A minimal synthetic GraphQL server: validates required variables the way a real server does (errors with HTTP 200).</summary>
    private static string GraphQlAnswer(string body)
    {
        var request = JsonNode.Parse(body)!.AsObject();
        var query = request["query"]?.GetValue<string>() ?? "";
        var variables = request["variables"] as JsonObject ?? [];
        static string Error(string message, string? code = null) =>
            new JsonObject { ["errors"] = new JsonArray(new JsonObject { ["message"] = message, ["extensions"] = code is null ? null : new JsonObject { ["code"] = code } }) }.ToJsonString();
        if (query.Contains("forbiddenReport", StringComparison.Ordinal)) return """{"data":{"forbiddenReport":null},"errors":[{"message":"Forbidden","path":["forbiddenReport"],"extensions":{"code":"FORBIDDEN"}}]}""";
        if (query.StartsWith("mutation", StringComparison.Ordinal))
            return variables["input"] is JsonObject input && input["name"] is JsonValue && input["age"] is JsonValue age && age.GetValueKind() == JsonValueKind.Number
                ? """{"data":{"createChild":{"id":"8","name":"Testbarn","age":7,"status":"ACTIVE"}}}""" : Error("Variable \"$input\" got invalid value; field \"name\" or \"age\" of required type was not provided.", "BAD_USER_INPUT");
        if (query.Contains("child(id:", StringComparison.Ordinal))
            return variables["id"] is JsonValue ? """{"data":{"child":{"id":"7","name":"Testbarn","age":7,"status":"ACTIVE"}}}""" : Error("Variable \"$id\" of required type \"ID!\" was not provided.");
        if (query.Contains("children", StringComparison.Ordinal)) return """{"data":{"children":[{"id":"7","name":"Testbarn","age":7,"status":"ACTIVE"}]}}""";
        return Error("Unknown operation.");
    }

    private T Scoped<T>(IServiceScope scope) where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    private ContractTestEnvironment Local => new() { EnvironmentId = "local-synthetic", TargetUrl = _server.Url("/"), EnvironmentType = "Local" };

    private void Dataset(string alias, params TestDataTypedEntry[] members)
    {
        var (outcome, _) = _authored.Create(new TestDataResourceDraft
        {
            Alias = alias, Label = alias, Content = new() { Kind = TestDataResourceKind.Dataset, Members = [.. members.Select(m => new TestDataDatasetMember(m.Name, null, m))] },
        });
        outcome.Should().Be(AuthoredTestDataStore.Outcome.Saved);
        var asset = _catalog.Assets().Single(a => a.Alias == alias);
        _registry.SetLifecycle(new TestDataLifecycleRecord { AssetId = asset.Id, ApprovedFingerprint = TestDataCatalog.ApprovalFingerprint(asset), ApprovedAt = DateTimeOffset.UtcNow });
    }

    private async Task<ExecutionRunDetail> WaitAsync(Guid runId)
    {
        for (var i = 0; i < 600 && ExecutionRunService.IsRunning(runId); i++) await Task.Delay(50);
        using var scope = _services.CreateScope();
        return (await Scoped<ExecutionEvidenceStore>(scope).GetAsync(runId, new(Take: 200), default))!;
    }

    [Fact]
    public async Task Import_creates_immutable_versions_with_stable_operation_identity_and_never_duplicates()
    {
        using var scope = _services.CreateScope();
        var registry = Scoped<ContractRegistryService>(scope);

        var v1 = await registry.ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default);
        v1.Imported.Should().BeTrue(v1.Message); v1.Key.Should().Be("synthetic-children-api"); v1.Version.Should().Be(1);
        var detail = (await registry.GetAsync("synthetic-children-api", null, default))!;
        detail.Document.Operations.Select(o => o.Name).Should().BeEquivalentTo(["GET /children/{id}", "GET /children", "POST /children", "GET /admin/reports"]);
        detail.Versions.Single().Format.Should().Be("yaml");
        detail.Document.Operations.Single(o => o.Name == "POST /children").RequestSchema.Should().Be("NewChild");
        detail.Document.Operations.Single(o => o.Name == "GET /children/{id}").ResponseSchemas["200"].Should().Be("Child");

        (await registry.ImportAsync(new() { FileName = "again.yaml", Content = V1Yaml }, default)).Unchanged.Should().BeTrue("the identical document is already the latest version");
        var byUrl = await registry.ImportAsync(new() { Url = _server.Url("/openapi.yaml") }, default);
        byUrl.Unchanged.Should().BeTrue(byUrl.Message);
        (await registry.ImportAsync(new() { Url = "http://169.254.169.254/openapi.yaml" }, default)).Problems.Should().ContainSingle(p => p.Contains("forbidden address"));
        (await registry.ImportAsync(new() { FileName = "x.json", Content = """{"hello":"world"}""" }, default)).Imported.Should().BeFalse();

        var v2 = await registry.ImportAsync(new() { ContractKey = "synthetic-children-api", FileName = "children-v2.json", Content = V2Json }, default);
        v2.Version.Should().Be(2);
        (await registry.DocumentAsync("synthetic-children-api", 1, default))!.Operations.Should().HaveCount(4, "version 1 is never rewritten");
        (await registry.DocumentAsync("synthetic-children-api", 2, default))!.Operations.Should().HaveCount(3);
        (await registry.ListAsync(default)).Should().ContainSingle().Which.LatestVersion.Should().Be(2);
    }

    [Fact]
    public async Task The_full_REST_workflow_import_generate_bind_ready_run_evidence_and_contract_change_impact()
    {
        using var scope = _services.CreateScope();
        var registry = Scoped<ContractRegistryService>(scope);
        var tests = Scoped<ContractTestService>(scope);
        (await registry.ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default)).Imported.Should().BeTrue();
        const string key = "synthetic-children-api";

        // Draft generation: positive per operation, negative where a required query parameter or body field can be omitted. Idempotent.
        var (created, _) = await tests.GenerateAsync(key, null, null, default);
        created.Select(t => (t.Operation, t.Kind)).Should().BeEquivalentTo(new[]
        {
            ("GET /children/{id}", ContractTestKind.Positive), ("GET /children", ContractTestKind.Positive), ("GET /children", ContractTestKind.MissingRequiredInput),
            ("POST /children", ContractTestKind.Positive), ("POST /children", ContractTestKind.MissingRequiredInput), ("GET /admin/reports", ContractTestKind.Positive),
        });
        (await tests.GenerateAsync(key, null, null, default)).Created.Should().BeEmpty("generating twice never duplicates");
        var post = created.Single(t => t.Operation == "POST /children" && t.Kind == ContractTestKind.Positive);
        post.Inputs.Where(i => i.Required).Select(i => i.Name).Should().BeEquivalentTo(["name", "age"]);
        post.Template.Assertions.Should().Contain(a => a.Kind == AssertionKind.StatusCode && a.Expected == "201");
        post.Template.Assertions.Should().Contain(a => a.Kind == AssertionKind.JsonPath && a.Target == "$.name", "required properties of the documented 201 schema");
        var getOne = created.Single(t => t.Operation == "GET /children/{id}");
        getOne.Template.Path.Should().Be("/children/{{dataset.id}}");

        // Readiness before Test Data: the required values are listed as missing.
        var before = (await tests.ListAsync(key, Local, default)).Single(v => v.Test.Id == post.Id);
        before.Readiness.State.Should().Be(ContractTestReadinessState.NotReady);
        before.Readiness.MissingValues.Should().BeEquivalentTo(["name", "age"]);

        // Picker: the complete dataset is compatible; the one without age is offered with "age" missing; an unapproved one says so.
        Dataset("children-complete", new("id", TestDataPrimitive.Int32, "7"), new("status", TestDataPrimitive.String, "active"),
            new("name", TestDataPrimitive.String, "Testbarn"), new("age", TestDataPrimitive.Int32, "7"));
        Dataset("children-no-age", new("id", TestDataPrimitive.Int32, "7"), new("name", TestDataPrimitive.String, "Testbarn"));
        _authored.Create(new TestDataResourceDraft { Alias = "children-draft", Content = new() { Kind = TestDataResourceKind.KeyValue, Entries = [new("name", TestDataPrimitive.String, "X")] } });
        var options = await tests.DatasetOptionsAsync(post.Id, "local-synthetic", default);
        options.First().Should().Match<ContractDatasetOption>(o => o.Alias == "children-complete" && o.Compatible && o.ApprovedVersion == 1);
        options.Single(o => o.Alias == "children-no-age").MissingRequired.Should().Equal("age");
        options.Single(o => o.Alias == "children-draft").Problem.Should().Contain("No approved version");

        (await tests.BindAsync(post.Id, new("children-draft", 1), default)).Error.Should().Contain("approved version");
        foreach (var t in created) (await tests.BindAsync(t.Id, new("children-complete", 1), default)).Error.Should().BeNull();

        var views = await tests.ListAsync(key, Local, default);
        views.Where(v => v.Test.Operation != "GET /admin/reports").Should().OnlyContain(v => v.Readiness.State == ContractTestReadinessState.Ready);
        views.Single(v => v.Test.Operation == "GET /admin/reports").Readiness.Items.Should().Contain(i => i.Area == "Authentication" && i.State == ReadinessItemState.Blocked);
        (await tests.ListAsync(key, Local with { EnvironmentType = "Production", IsProduction = true }, default))
            .Should().OnlyContain(v => v.Readiness.State == ContractTestReadinessState.Blocked, "the API safety policy refuses production");

        // Run without confirming data-changing calls: POSTs are recorded as Blocked and never reach the target; /admin is not run at all.
        var all = created.Select(t => t.Id).ToList();
        var first = await tests.RunAsync(new() { TestIds = all, Environment = Local }, default);
        first.NotRun.Should().ContainSingle(n => n.Contains("GET /admin/reports"));
        var run1 = await WaitAsync(first.Run!.RunId!.Value);
        run1.Calls.Where(c => c.Definition.Method == "POST").Should().OnlyContain(c => c.State == ExecutionState.Blocked);
        _seen.Should().NotContain(s => s.Method == "POST");

        var second = await tests.RunAsync(new() { TestIds = all, Environment = Local, ConfirmMutatingCalls = true }, default);
        var run2 = await WaitAsync(second.Run!.RunId!.Value);
        run2.Run.ContractRefs.Should().Equal("synthetic-children-api@v1");
        run2.Calls.Should().HaveCount(5).And.OnlyContain(c => c.State == ExecutionState.Passed, string.Join("; ", run2.Calls.Select(c => $"{c.Definition.Name}: {c.State} {c.Reason}")));
        var postCall = run2.Calls.Single(c => c.Definition.Name == post.Name);
        postCall.Definition.OperationRef.Should().Be("synthetic-children-api@v1#POST /children");
        postCall.Definition.TestDataRefs.Should().Equal("children-complete@v1");
        postCall.Definition.DefinitionVersion.Should().Be(ContractIdentity.DefinitionRef(post.Id, 2));
        _seen.Should().Contain(s => s.Method == "POST" && s.Body.Contains("\"age\":7", StringComparison.Ordinal), "numbers from Test Data stay JSON numbers");
        _seen.Should().Contain(s => s.PathAndQuery == "/children/7");
        _seen.Should().Contain(s => s.Method == "GET" && s.PathAndQuery == "/children", "the negative test omits the required status parameter");
        _seen.Should().OnlyContain(s => s.Authorization == null);

        // The latest result per test is read back from Execution Evidence.
        var afterRun = await tests.ListAsync(key, Local, default);
        afterRun.Single(v => v.Test.Id == post.Id).Last.Should().Match<ContractTestLastResult>(l => l.RunId == run2.Run.RunId && l.State == ExecutionState.Passed && l.HttpStatus == 201);

        // A new contract version: the impact per test, readiness follows it, and regeneration surfaces the newly required value.
        (await registry.ImportAsync(new() { ContractKey = key, FileName = "v2.json", Content = V2Json }, default)).Version.Should().Be(2);
        var impacted = (await tests.ListAsync(key, Local, default)).ToDictionary(v => (v.Test.Operation, v.Test.Kind));
        impacted[("GET /admin/reports", ContractTestKind.Positive)].Impact!.Level.Should().Be(ContractTestImpactLevel.Definite);
        impacted[("GET /children", ContractTestKind.Positive)].Impact!.Level.Should().Be(ContractTestImpactLevel.Definite);
        impacted[("GET /children", ContractTestKind.Positive)].Impact!.Reasons.Should().Contain(r => r.StartsWith("Definite") && r.Contains("input school is not sent"));
        impacted[("POST /children", ContractTestKind.Positive)].Impact!.Level.Should().Be(ContractTestImpactLevel.Definite);
        impacted[("POST /children", ContractTestKind.Positive)].Impact!.Reasons.Should().Contain(r => r.Contains("NewChild.birthYear") && r.Contains("does not send birthYear"));
        impacted[("GET /children/{id}", ContractTestKind.Positive)].Impact!.Level.Should().Be(ContractTestImpactLevel.NoEvidence, "only an optional, unasserted response field was removed");
        impacted[("GET /children", ContractTestKind.MissingRequiredInput)].Impact!.Level.Should().Be(ContractTestImpactLevel.NoEvidence, "status is still required and 400 still documented: the negative test stays valid");
        impacted[("GET /children", ContractTestKind.MissingRequiredInput)].Impact!.Reasons.Should().Contain(r => r.Contains("stays invalid"));
        impacted[("POST /children", ContractTestKind.MissingRequiredInput)].Impact!.Level.Should().Be(ContractTestImpactLevel.NoEvidence);
        impacted[("POST /children", ContractTestKind.Positive)].Readiness.State.Should().Be(ContractTestReadinessState.NotReady);
        impacted[("GET /admin/reports", ContractTestKind.Positive)].Readiness.State.Should().Be(ContractTestReadinessState.Blocked);

        var diff = (await tests.DiffAsync(key, 1, 2, default))!;
        diff.Changes.Select(c => c.ContractChange).Should().Contain([ContractChangeClass.OperationRemoved, ContractChangeClass.ParameterAddedRequired, ContractChangeClass.FieldAddedRequired, ContractChangeClass.FieldRemoved]);
        diff.Impacts.Should().HaveCount(6);
        // Direction decides what a field change means for consumers: NewChild is only ever a request body, Child only ever a response.
        diff.Changes.Single(c => c.ContractChange == ContractChangeClass.FieldAddedRequired && c.Key.EndsWith("NewChild.birthYear"))
            .CompatibilityConcern.Should().Be(ContractCompatibilityConcern.PotentiallyBreaking, "callers must now send birthYear");
        diff.Changes.Single(c => c.ContractChange == ContractChangeClass.FieldRemoved && c.Key.EndsWith("Child.age"))
            .CompatibilityConcern.Should().Be(ContractCompatibilityConcern.PotentiallyBreaking, "consumers no longer receive age");

        var getChildren = impacted[("GET /children", ContractTestKind.Positive)].Test;
        var proposal = (await tests.MigrationAsync(getChildren.Id, default))!;
        proposal.Proposed.ContractVersion.Should().Be(2);
        proposal.Proposed.Template.Query.Should().ContainKey("school");
        proposal.Differences.Should().Contain(d => d.StartsWith("Query:")).And.Contain(d => d.StartsWith("Contract version: v1 → v2"));
        proposal.Notes.Should().Contain(n => n.Contains("lacks school"));
        (await tests.GetAsync(getChildren.Id, Local, default))!.Test.ContractVersion.Should().Be(1, "a proposal changes nothing until it is applied");
        var applied = await tests.ApplyMigrationAsync(getChildren.Id, getChildren.Revision, default);
        applied.Saved.Should().BeTrue(applied.Message);
        applied.Test!.ContractVersion.Should().Be(2);
        (await tests.RevisionAsync(getChildren.Id, getChildren.Revision, default))!.ContractVersion.Should().Be(1, "the old revision stays bound to v1");
        var regenerated = await tests.RegenerateAsync(impacted[("POST /children", ContractTestKind.Positive)].Test.Id, default);
        regenerated.Test!.ContractVersion.Should().Be(2);
        regenerated.Test.Binding.Should().Be(new ContractTestDataBinding("children-complete", 1), "the pinned Test Data is kept");
        var afterRegen = (await tests.GetAsync(regenerated.Test.Id, Local, default))!;
        afterRegen.Readiness.State.Should().Be(ContractTestReadinessState.NotReady);
        afterRegen.Readiness.MissingValues.Should().Equal("birthYear");
        (await tests.RegenerateAsync(impacted[("GET /admin/reports", ContractTestKind.Positive)].Test.Id, default)).Error.Should().Contain("does not exist in v2");
    }

    [Fact]
    public async Task The_GraphQL_workflow_reuses_the_registry_tests_Test_Data_and_evidence_with_GraphQL_semantics()
    {
        using var scope = _services.CreateScope();
        var registry = Scoped<ContractRegistryService>(scope);
        var tests = Scoped<ContractTestService>(scope);
        var imported = await registry.ImportAsync(new() { Name = "Synthetic Children GraphQL", FileName = "children.graphql", Content = GraphQlV1 }, default);
        imported.Imported.Should().BeTrue(imported.Message);
        const string key = "synthetic-children-graphql";
        var detail = (await registry.GetAsync(key, null, default))!;
        detail.Contract.Protocol.Should().Be(ApiContractProtocol.GraphQl);
        detail.Document.Operations.Select(o => o.Name).Should().BeEquivalentTo(["query child", "query children", "query forbiddenReport", "mutation createChild"]);
        detail.Document.Operations.Single(o => o.Name == "query child").ParameterDetails.Single().Should().Match<ContractParameter>(p => p.Type == "ID!" && p.Required);
        (await registry.ImportAsync(new() { ContractKey = key, FileName = "rest.yaml", Content = V1Yaml }, default)).Problems.Should().ContainSingle(p => p.Contains("GraphQL contract"));
        (await registry.ImportAsync(new() { FileName = "ops.graphql", Content = "query Child($id: ID!) { child(id: $id) { id } }" }, default)).Problems.Should().ContainSingle(p => p.Contains("operations document"));

        var (created, skipped) = await tests.GenerateAsync(key, null, null, default);
        created.Select(t => (t.Operation, t.Kind)).Should().BeEquivalentTo(new[]
        {
            ("query child", ContractTestKind.Positive), ("query child", ContractTestKind.MissingRequiredInput), ("query children", ContractTestKind.Positive),
            ("query forbiddenReport", ContractTestKind.Positive), ("mutation createChild", ContractTestKind.Positive), ("mutation createChild", ContractTestKind.MissingRequiredInput),
        }, "a nullable argument (children's status) gives no negative test");
        var child = created.Single(t => t.Operation == "query child" && t.Kind == ContractTestKind.Positive);
        child.Template.GraphQlQuery.Should().Be("query Child($id: ID!) { child(id: $id) { id name age status } }");
        child.Template.Assertions.Select(a => (a.Kind, a.Target)).Should().Contain([(AssertionKind.GraphQlErrorCount, null), (AssertionKind.GraphQlDataPath, "child.id"), (AssertionKind.GraphQlDataPath, "child.name")]);
        var create = created.Single(t => t.Operation == "mutation createChild" && t.Kind == ContractTestKind.Positive);
        create.Inputs.Select(i => (i.Name, i.Required)).Should().BeEquivalentTo([("name", true), ("age", true), ("nickname", false)], "input object fields are the inputs; nullability decides required");
        created.Single(t => t.Operation == "mutation createChild" && t.Kind == ContractTestKind.MissingRequiredInput).Template.GraphQlVariablesJson.Should().Be("""{"input":{"age":"{{dataset.age}}","nickname":"{{dataset.nickname}}"}}""");

        Dataset("gql-children", new("id", TestDataPrimitive.String, "7"), new("name", TestDataPrimitive.String, "Testbarn"), new("age", TestDataPrimitive.Int32, "7"),
            new("status", TestDataPrimitive.Enum, "ACTIVE") { EnumValues = ["ACTIVE", "INACTIVE"] });
        foreach (var t in created) (await tests.BindAsync(t.Id, new("gql-children", 1), default)).Error.Should().BeNull();
        var views = await tests.ListAsync(key, Local, default);
        views.Should().OnlyContain(v => v.Readiness.State == ContractTestReadinessState.Ready, string.Join("; ", views.SelectMany(v => v.Readiness.Items.Where(i => i.State != ReadinessItemState.Ok)).Select(i => i.Text)));

        var unconfirmed = await WaitAsync((await tests.RunAsync(new() { TestIds = [.. created.Select(t => t.Id)], Environment = Local }, default)).Run!.RunId!.Value);
        unconfirmed.Calls.Where(c => c.Definition.GraphQlQuery!.StartsWith("mutation", StringComparison.Ordinal)).Should().OnlyContain(c => c.State == ExecutionState.Blocked, "a mutation changes data");
        _seen.Should().NotContain(s => s.Body.Contains("mutation", StringComparison.Ordinal));

        var run = await WaitAsync((await tests.RunAsync(new() { TestIds = [.. created.Select(t => t.Id)], Environment = Local, ConfirmMutatingCalls = true }, default)).Run!.RunId!.Value);
        string State(string op, ContractTestKind kind) => run.Calls.Single(c => c.Definition.Name == created.Single(t => t.Operation == op && t.Kind == kind).Name).State.ToString();
        State("query child", ContractTestKind.Positive).Should().Be("Passed");
        State("query child", ContractTestKind.MissingRequiredInput).Should().Be("Passed", "the server's GraphQL error for the missing variable is the expected outcome");
        State("query children", ContractTestKind.Positive).Should().Be("Passed");
        State("mutation createChild", ContractTestKind.Positive).Should().Be("Passed");
        State("mutation createChild", ContractTestKind.MissingRequiredInput).Should().Be("Passed");
        var forbidden = run.Calls.Single(c => c.Definition.Name.StartsWith("query forbiddenReport", StringComparison.Ordinal));
        forbidden.State.Should().Be(ExecutionState.Failed, "HTTP 200 with GraphQL errors is not a pass");
        forbidden.Attempts[^1].Response!.StatusCode.Should().Be(200);
        forbidden.Attempts[^1].Response!.GraphQlErrorCodes.Should().Equal("FORBIDDEN");
        var mutation = run.Calls.Single(c => c.Definition.Name == create.Name);
        mutation.Definition.OperationRef.Should().Be("synthetic-children-graphql@v1#mutation createChild");
        mutation.Definition.TestDataRefs.Should().Equal("gql-children@v1");
        _seen.Should().Contain(s => s.Body.Contains("\"input\":{\"name\":\"Testbarn\",\"age\":7}", StringComparison.Ordinal), "typed values; the optional nickname without a value is left out");

        (await registry.ImportAsync(new() { ContractKey = key, FileName = "children-v2.graphql", Content = GraphQlV2 }, default)).Version.Should().Be(2);
        var impact = (await tests.ListAsync(key, Local, default)).Where(v => v.Test.Kind == ContractTestKind.Positive).ToDictionary(v => v.Test.Operation, v => v.Impact!);
        impact["query forbiddenReport"].Level.Should().Be(ContractTestImpactLevel.Definite);
        impact["mutation createChild"].Level.Should().Be(ContractTestImpactLevel.Definite);
        impact["mutation createChild"].Reasons.Should().Contain(r => r.Contains("NewChildInput.birthYear"));
        impact["query children"].Level.Should().Be(ContractTestImpactLevel.Definite, "its document selects Child.age, which v2 removed");
        impact["query children"].Reasons.Should().Contain(r => r.StartsWith("No evidence") && r.Contains("Status.INACTIVE") && r.Contains("does not use it"), "the bound status ACTIVE is still allowed");
        impact["query child"].Level.Should().Be(ContractTestImpactLevel.Definite, "the query document selects the removed age");
        impact["query child"].Reasons.Should().Contain(r => r.Contains("the query document selects it"));
    }

    [Fact]
    public async Task A_GraphQL_introspection_result_imports_through_the_same_mapping_as_SDL()
    {
        const string introspection = """
            { "data": { "__schema": { "queryType": { "name": "Query" }, "mutationType": null, "subscriptionType": null, "directives": [],
              "types": [
                { "kind": "OBJECT", "name": "Query", "description": null, "fields": [
                  { "name": "ping", "description": null, "args": [ { "name": "echo", "description": null, "defaultValue": null,
                      "type": { "kind": "NON_NULL", "name": null, "ofType": { "kind": "SCALAR", "name": "String", "ofType": null } } } ],
                    "type": { "kind": "SCALAR", "name": "String", "ofType": null }, "isDeprecated": false, "deprecationReason": null } ],
                  "inputFields": null, "interfaces": [], "enumValues": null, "possibleTypes": null },
                { "kind": "SCALAR", "name": "String", "description": null, "fields": null, "inputFields": null, "interfaces": null, "enumValues": null, "possibleTypes": null } ] } } }
            """;
        using var scope = _services.CreateScope();
        var result = await Scoped<ContractRegistryService>(scope).ImportAsync(new() { Name = "Ping", FileName = "schema.json", Content = introspection }, default);
        result.Imported.Should().BeTrue(result.Message);
        var detail = (await Scoped<ContractRegistryService>(scope).GetAsync(result.Key!, null, default))!;
        detail.Versions.Single().Format.Should().Be("introspection");
        detail.Document.Operations.Single().Should().Match<ContractOperation>(o => o.Name == "query ping" && o.ParameterDetails.Single().Type == "String!" && o.ResultType == "String");
    }

    [Fact]
    public async Task Contract_validation_fails_an_invalid_response_and_never_sends_an_invalid_enforced_request()
    {
        const string strict = """
            { "openapi": "3.0.3", "info": { "title": "Strict Children API", "version": "1" }, "paths": {
              "/children/{id}": { "get": { "parameters": [ { "name": "id", "in": "path", "required": true, "schema": { "type": "integer" } } ],
                "responses": { "200": { "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Child" } } } } } } },
              "/children": { "post": { "requestBody": { "required": true, "content": { "application/json": { "schema": { "$ref": "#/components/schemas/NewChild" } } } },
                "responses": { "201": { "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Child" } } } }, "400": { "description": "bad" } } } } },
              "components": { "schemas": {
                "Child": { "type": "object", "required": ["id", "name", "age"], "properties": { "id": { "type": "integer" }, "name": { "type": "string" }, "age": { "type": "integer" } } },
                "NewChild": { "type": "object", "required": ["name", "age"], "properties": { "name": { "type": "string" }, "age": { "type": "integer", "minimum": 0 } } } } } }
            """;
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "strict.json", Content = strict }, default)).Imported.Should().BeTrue();
        var tests = Scoped<ContractTestService>(scope);
        var (created, _) = await tests.GenerateAsync("strict-children-api", null, null, default);
        var get = created.Single(t => t.Operation == "GET /children/{id}");
        var post = created.Single(t => t.Operation == "POST /children" && t.Kind == ContractTestKind.Positive);
        Dataset("strict-ok", new("id", TestDataPrimitive.Int32, "7"), new("name", TestDataPrimitive.String, "Testbarn"), new("age", TestDataPrimitive.Int32, "7"));
        Dataset("strict-bad", new("name", TestDataPrimitive.String, "Testbarn"), new("age", TestDataPrimitive.Int32, "-3"));
        (await tests.BindAsync(get.Id, new("strict-ok", 1), default)).Error.Should().BeNull();
        (await tests.BindAsync(post.Id, new("strict-bad", 1), default)).Error.Should().BeNull();

        var run = await WaitAsync((await tests.RunAsync(new() { TestIds = [get.Id, post.Id], Environment = Local, ConfirmMutatingCalls = true }, default)).Run!.RunId!.Value);
        var getCall = run.Calls.Single(c => c.Definition.Method == "GET");
        getCall.State.Should().Be(ExecutionState.Failed, "the synthetic API omits the required age");
        getCall.Assertions.Single(a => a.Kind == AssertionKind.ContractSchema).Outcome.Should().Be(AssertionOutcome.Failed);
        getCall.Assertions.Single(a => a.Kind == AssertionKind.StatusCode).Outcome.Should().Be(AssertionOutcome.Passed, "schema validity and the other assertions are judged separately");
        getCall.ContractValidation.Select(r => (r.Direction, r.State)).Should().Equal(("Request", ContractValidationState.Valid), ("Response", ContractValidationState.Invalid));
        getCall.ContractValidation[1].Findings.Should().ContainSingle(f => f.InstancePath == "$.age" && f.Keyword == "required" && f.SchemaPath == "#/components/schemas/Child/required");
        var postCall = run.Calls.Single(c => c.Definition.Method == "POST");
        postCall.State.Should().Be(ExecutionState.Blocked);
        postCall.Attempts.Should().BeEmpty("an invalid request is not sent under Enforce");
        postCall.Reason.Should().Contain("violates the contract").And.Contain("$.body.age");
        _seen.Should().NotContain(s => s.Method == "POST");
    }

    [Fact]
    public async Task Hostile_contract_documents_and_URLs_are_refused_with_a_reason_and_never_fetched()
    {
        using var scope = _services.CreateScope();
        var registry = Scoped<ContractRegistryService>(scope);
        var huge = V1Yaml + "\n# " + new string('x', ContractRegistryService.MaxDocumentBytes);
        (await registry.ImportAsync(new() { FileName = "huge.yaml", Content = huge }, default)).Message.Should().Contain("larger than 5 MB");
        var deepJson = "{\"openapi\":\"3.0.3\",\"x\":" + new string('[', 200) + new string(']', 200) + "}";
        (await registry.ImportAsync(new() { FileName = "deep.json", Content = deepJson }, default)).Message.Should().Contain("JSON is not valid");
        (await registry.ImportAsync(new() { FileName = "bad.yaml", Content = "openapi: 3.0.3\npaths: [unterminated" }, default)).Message.Should().Contain("not closed on line 2");
        foreach (var url in new[] { "file:///C:/Windows/win.ini", "http://user:pass@localhost/openapi.json", "http://198.51.100.7/openapi.json", "gopher://localhost/x" })
            (await registry.ImportAsync(new() { FileName = "", Url = url }, default)).Imported.Should().BeFalse(url);
        _seen.Should().BeEmpty("no refused source is ever requested");
        (await registry.ListAsync(default)).Should().BeEmpty();
    }

    [Fact]
    public async Task Coverage_counts_only_execution_evidence_of_the_exact_contract_version()
    {
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default)).Imported.Should().BeTrue();
        var tests = Scoped<ContractTestService>(scope);
        var before = (await tests.CoverageAsync("synthetic-children-api", null, default))!.Metrics.ToDictionary(m => m.Id);
        before["operations-executed"].Should().Match<ContractCoverageMetric>(m => m.Numerator == 0 && m.Denominator == 4 && m.NotAssessed == 4);
        before["documented-responses-observed"].Should().Match<ContractCoverageMetric>(m => m.Numerator == 0 && m.Denominator == 7 && m.NotAssessed == 7);

        var test = (await tests.GenerateAsync("synthetic-children-api", null, ["GET /children/{id}"], default)).Created.Single();
        Dataset("cov-data", new TestDataTypedEntry("id", TestDataPrimitive.Int32, "7"));
        (await tests.BindAsync(test.Id, new("cov-data", 1), default)).Error.Should().BeNull();
        var withTest = (await tests.CoverageAsync("synthetic-children-api", 1, default))!.Metrics.ToDictionary(m => m.Id);
        withTest["operations-with-tests"].Numerator.Should().Be(1);
        withTest["operations-executed"].Numerator.Should().Be(0, "a stored test is not execution evidence");

        var run = await WaitAsync((await tests.RunAsync(new() { TestIds = [test.Id], Environment = Local }, default)).Run!.RunId!.Value);
        run.Calls.Single().State.Should().Be(ExecutionState.Passed);
        var report = (await tests.CoverageAsync("synthetic-children-api", 1, default))!;
        report.Version.Should().Be(1);
        var m = report.Metrics.ToDictionary(x => x.Id);
        m["operations-executed"].Should().Match<ContractCoverageMetric>(x => x.Numerator == 1 && x.Denominator == 4 && x.NotAssessed == 3 && x.Scope.Contains("synthetic-children-api@v1"));
        m["operations-passing"].Numerator.Should().Be(1);
        m["documented-responses-observed"].Should().Match<ContractCoverageMetric>(x => x.Numerator == 1 && x.Denominator == 7 && x.NotAssessed == 5);
        m["responses-valid"].Should().Match<ContractCoverageMetric>(x => x.Numerator == 1 && x.Denominator == 1 && x.NotAssessed == 0);
        m["assertions-passed"].Numerator.Should().Be(m["assertions-passed"].Denominator).And.BeGreaterThan(0);

        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { ContractKey = "synthetic-children-api", FileName = "children-v2.json", Content = V2Json }, default)).Imported.Should().BeTrue();
        (await tests.CoverageAsync("synthetic-children-api", 2, default))!.Metrics.Single(x => x.Id == "operations-executed").Numerator
            .Should().Be(0, "evidence of v1 never counts for v2");
    }

    [Fact]
    public async Task Retention_archives_by_default_and_deletes_only_unreferenced_versions_after_confirmation()
    {
        using var scope = _services.CreateScope();
        var registry = Scoped<ContractRegistryService>(scope);
        var tests = Scoped<ContractTestService>(scope);
        const string key = "synthetic-children-api";
        (await registry.ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default)).Imported.Should().BeTrue();
        var test = (await tests.GenerateAsync(key, null, ["GET /children/{id}"], default)).Created.Single();
        Dataset("ret-data", new TestDataTypedEntry("id", TestDataPrimitive.Int32, "7"));
        await tests.BindAsync(test.Id, new("ret-data", 1), default);
        await WaitAsync((await tests.RunAsync(new() { TestIds = [test.Id], Environment = Local }, default)).Run!.RunId!.Value);
        (await registry.ImportAsync(new() { ContractKey = key, FileName = "children-v2.json", Content = V2Json }, default)).Imported.Should().BeTrue();
        (await registry.ImportAsync(new() { ContractKey = key, FileName = "children-v3.yaml", Content = V1Yaml.Replace("version: \"1.0\"", "version: \"3.0\"") }, default)).Imported.Should().BeTrue();

        var retention = (await registry.RetentionAsync(key, default))!;
        retention.Lifecycle.Should().Be(ContractLifecycle.Active);
        var v = retention.Versions.ToDictionary(x => x.Version);
        v[1].Deletable.Should().BeFalse();
        v[1].References.Should().Contain(r => r.Contains("test revision")).And.Contain(r => r.Contains("execution record"));
        v[2].Deletable.Should().BeTrue();
        v[3].Should().Match<ContractVersionRetention>(x => x.Latest && !x.Deletable);
        retention.ContractDeletable.Should().BeFalse();

        (await registry.SetHiddenAsync(key, 3, true, default)).Should().Contain("latest");
        (await registry.SetHiddenAsync(key, 2, true, default)).Should().BeNull();
        (await registry.GetAsync(key, null, default))!.Versions.Single(x => x.Version == 2).Hidden.Should().BeTrue();
        (await registry.DeleteVersionAsync(key, 2, "synthetic", default)).Should().Contain("Confirm");
        (await registry.DeleteVersionAsync(key, 1, key, default)).Should().Contain("is kept");
        (await registry.DeleteContractAsync(key, key, default)).Should().Contain("archive it instead");
        (await registry.DeleteVersionAsync(key, 2, key, default)).Should().BeNull();
        (await registry.RetentionAsync(key, default))!.Versions.Select(x => x.Version).Should().Equal(3, 1);
        (await tests.RevisionsAsync(test.Id, default)).Should().NotBeEmpty("referenced history is never deleted");

        (await registry.SetLifecycleAsync(key, ContractLifecycle.Deprecated, default)).Should().BeNull();
        (await tests.GetAsync(test.Id, Local, default))!.Readiness.Items.Should().Contain(i => i.Area == "Contract" && i.State == ReadinessItemState.Warning);
        (await registry.SetLifecycleAsync(key, ContractLifecycle.Archived, default)).Should().BeNull();
        (await registry.ListAsync(default)).Single(c => c.Key == key).Lifecycle.Should().Be(ContractLifecycle.Archived);
        (await tests.GetAsync(test.Id, Local, default))!.Readiness.State.Should().Be(ContractTestReadinessState.Blocked);
        (await tests.RunAsync(new() { TestIds = [test.Id], Environment = Local }, default)).Run.Should().BeNull("an archived contract's tests never run");
        (await tests.GenerateAsync(key, null, null, default)).Skipped.Should().ContainSingle(s => s.Contains("archived"));
        (await registry.ImportAsync(new() { ContractKey = key, FileName = "children-v4.json", Content = V2Json.Replace("\"2.0\"", "\"4.0\"") }, default)).Imported.Should().BeFalse();

        (await registry.ImportAsync(new() { FileName = "disposable.yaml", Content = V1Yaml.Replace("Synthetic Children API", "Disposable API") }, default)).Imported.Should().BeTrue();
        (await registry.RetentionAsync("disposable-api", default))!.ContractDeletable.Should().BeTrue();
        (await registry.DeleteContractAsync("disposable-api", "disposable-api", default)).Should().BeNull();
        (await registry.ListAsync(default)).Should().NotContain(c => c.Key == "disposable-api");
    }

    [Fact]
    public async Task Tests_are_edited_as_immutable_revisions_and_history_keeps_what_each_run_used()
    {
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default)).Imported.Should().BeTrue();
        var tests = Scoped<ContractTestService>(scope);
        var test = (await tests.GenerateAsync("synthetic-children-api", null, ["GET /children/{id}"], default)).Created.Single();
        test.Revision.Should().Be(1);
        test.ReviewState.Should().Be(ContractTestReviewState.Draft);

        var edited = test.Template with
        {
            TimeoutMs = 5000,
            Assertions = [.. test.Template.Assertions, new("name", AssertionKind.JsonPath, AssertionOperator.Equals, "$.name", "Testbarn"), new("body", AssertionKind.BodyText, AssertionOperator.Contains, null, "Testbarn")],
        };
        var saved = await tests.UpdateAsync(test.Id, new() { ExpectedRevision = 1, Name = "Child 7 is Testbarn", Description = "Checks the name.", Template = edited, ReviewState = ContractTestReviewState.Reviewed, ChangeNote = "Name assertion" }, default);
        saved.Saved.Should().BeTrue(string.Join("; ", saved.Problems)); saved.Test!.Revision.Should().Be(2);
        (await tests.UpdateAsync(test.Id, new() { ExpectedRevision = 1, Name = "Stale edit", Template = edited }, default)).Conflict.Should().BeTrue("a concurrent edit from revision 1 never overwrites revision 2");
        var bad = await tests.UpdateAsync(test.Id, new() { ExpectedRevision = 2, Name = "x", Template = edited with { Headers = new(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = "Bearer abcdefghijklmnop" }, TimeoutMs = 10 } }, default);
        bad.Saved.Should().BeFalse();
        bad.Problems.Should().Contain(p => p.Contains("credential header")).And.Contain(p => p.Contains("Timeout"));
        (await tests.UpdateAsync(test.Id, new() { ExpectedRevision = 2, Name = "x", Template = edited with { Query = new() { ["token"] = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2lnbmF0dXJl" } } }, default))
            .Problems.Should().Contain(p => p.Contains("credential-like value"));

        Dataset("rev-data", new TestDataTypedEntry("id", TestDataPrimitive.Int32, "7"));
        (await tests.BindAsync(test.Id, new("rev-data", 1), default)).Test!.Revision.Should().Be(3);
        var run = await WaitAsync((await tests.RunAsync(new() { TestIds = [test.Id], Environment = Local }, default)).Run!.RunId!.Value);
        var call = run.Calls.Single();
        call.State.Should().Be(ExecutionState.Passed, string.Join("; ", call.Assertions.Select(a => $"{a.Id}:{a.Outcome} {a.Explanation}")));
        call.Definition.DefinitionVersion.Should().Be(ContractIdentity.DefinitionRef(test.Id, 3));
        call.Assertions.Select(a => a.Id).Should().Contain(["name", "body", "contract"]);

        var r4 = await tests.UpdateAsync(test.Id, new() { ExpectedRevision = 3, Name = "Child 7 renamed", Template = edited with { Assertions = [new("status", AssertionKind.StatusCode, AssertionOperator.Equals, null, "200")] } }, default);
        r4.Test!.Revision.Should().Be(4);
        using (var evidenceScope = _services.CreateScope())
        {
            var historic = await Scoped<ExecutionEvidenceStore>(evidenceScope).CallAsync(run.Run.RunId, call.CallId, default);
            historic!.Definition.Assertions.Select(a => a.Id).Should().Contain(["name", "body"], "an edit never changes a historical execution");
        }
        (await tests.RevisionsAsync(test.Id, default)).Select(r => r.Revision).Should().Equal(4, 3, 2, 1);
        var diff = (await tests.CompareAsync(test.Id, 1, 4, default))!.Differences;
        diff.Should().Contain(d => d.StartsWith("Name:")).And.Contain(d => d.StartsWith("Test Data: none → rev-data@v1")).And.Contain(d => d.StartsWith("Assertion removed: contract"));
        var reverted = await tests.RevertAsync(test.Id, 2, 4, default);
        reverted.Test!.Should().Match<ContractTestDefinition>(t => t.Revision == 5 && t.Name == "Child 7 is Testbarn" && t.ReviewState == ContractTestReviewState.Reviewed);
        (await tests.RevisionAsync(test.Id, 4, default))!.Name.Should().Be("Child 7 renamed", "revert adds a revision; it never rewrites one");
        var (copy, _) = await tests.DuplicateAsync(test.Id, default);
        copy!.Should().Match<ContractTestDefinition>(c => c.Id != test.Id && c.Revision == 1 && c.ReviewState == ContractTestReviewState.Draft && c.Name == "Copy of Child 7 is Testbarn");

        await tests.UpdateAsync(test.Id, new() { ExpectedRevision = 5, Name = reverted.Test.Name, Template = reverted.Test.Template, ReviewState = ContractTestReviewState.Retired }, default);
        (await tests.GetAsync(test.Id, Local, default))!.Readiness.State.Should().Be(ContractTestReadinessState.Blocked);
        (await tests.RunAsync(new() { TestIds = [test.Id], Environment = Local }, default)).Run.Should().BeNull("a retired test never runs");
    }

    [Fact]
    public async Task Negative_proposals_for_a_whole_body_input_replace_the_body_instead_of_failing()
    {
        // Regression (found on the real M2LB archive): a request body without an object schema is templated as one placeholder
        // ({{dataset.body}}); proposing negatives parsed that template as a JSON object and threw, failing Generate Suite and Propose negatives.
        const string doc = """
            { "openapi": "3.0.3", "info": { "title": "Whole Body API", "version": "1" }, "paths": {
              "/notes": { "post": {
                "requestBody": { "required": true, "content": { "application/json": { "schema": { "type": "string", "maxLength": 10 } } } },
                "responses": { "202": { "description": "accepted" }, "400": { "description": "bad" } } } } } }
            """;
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "whole.json", Content = doc }, default)).Imported.Should().BeTrue();
        var tests = Scoped<ContractTestService>(scope);
        var (proposals, _) = await tests.ProposeNegativesAsync("whole-body-api", "POST /notes", default);
        proposals.Should().NotBeEmpty();
        proposals.Single(p => p.Kind == ContractTestKind.NullNotAllowed && p.Variant == "body").Template.Body.Should().Be("null", "the whole body is replaced by the literal");
        proposals.Where(p => p.Kind == ContractTestKind.InvalidType && p.Variant == "body").Should().OnlyContain(p => p.Template.Body == "12345");
        proposals.Should().OnlyContain(p => p.Template.Body == null || !p.Template.Body.Contains("{{dataset.body}}") || p.Kind == ContractTestKind.InvalidContentType || p.Kind == ContractTestKind.MissingAuthentication,
            "a variant of the body input never keeps the unresolved placeholder");
    }

    [Fact]
    public async Task Negative_proposals_cover_many_variants_with_contract_derived_or_unconfigured_expectations()
    {
        const string doc = """
            { "openapi": "3.0.3", "info": { "title": "Negative Children API", "version": "1" }, "paths": {
              "/children": { "post": { "security": [ { "bearer": [] } ],
                "requestBody": { "required": true, "content": { "application/json": { "schema": { "$ref": "#/components/schemas/NewChild" } } } },
                "responses": { "201": { "description": "created" }, "400": { "description": "bad" }, "415": { "description": "media" } } } } },
              "components": { "securitySchemes": { "bearer": { "type": "http", "scheme": "bearer" } }, "schemas": {
                "NewChild": { "type": "object", "required": ["name", "age"], "properties": {
                  "name": { "type": "string", "maxLength": 20 }, "age": { "type": "integer", "minimum": 0, "maximum": 18 },
                  "status": { "type": "string", "enum": ["ACTIVE", "INACTIVE"], "nullable": true } } } } } }
            """;
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "neg.json", Content = doc }, default)).Imported.Should().BeTrue();
        var tests = Scoped<ContractTestService>(scope);
        var (proposals, _) = await tests.ProposeNegativesAsync("negative-children-api", "POST /children", default);
        proposals.Select(p => (p.Kind, p.Variant)).Should().Contain(new[]
        {
            (ContractTestKind.InvalidType, "age"), (ContractTestKind.InvalidType, "name"), (ContractTestKind.InvalidEnum, "status"), (ContractTestKind.NullNotAllowed, "name"),
            (ContractTestKind.EmptyValue, "name"), (ContractTestKind.BoundaryViolation, "age"), (ContractTestKind.BoundaryViolation, "name"), (ContractTestKind.InvalidContentType, ""),
            (ContractTestKind.InvalidShape, ""), (ContractTestKind.MissingAuthentication, ""), (ContractTestKind.UnsupportedMethod, "GET"),
        });
        proposals.Should().NotContain(p => p.Kind == ContractTestKind.NullNotAllowed && p.Variant == "status", "status is nullable");
        proposals.Should().OnlyContain(p => p.ReviewState == ContractTestReviewState.Draft && p.Template.ContractCheck == ContractCheckMode.Record);
        var typeAge = proposals.Single(p => p.Kind == ContractTestKind.InvalidType && p.Variant == "age");
        typeAge.Template.Body.Should().Contain("\"age\":\"not-a-number\"").And.Contain("{{dataset.name}}");
        typeAge.Template.Assertions.Should().ContainSingle(a => a.Kind == AssertionKind.StatusCode && a.Expected == "400", "only the documented 400 (422 is not documented)");
        proposals.Single(p => p.Kind == ContractTestKind.BoundaryViolation && p.Variant == "age").Template.Body.Should().Contain("\"age\":19");
        proposals.Single(p => p.Kind == ContractTestKind.InvalidContentType).Template.Assertions.Single().Expected.Should().Be("415,400");
        var noAuth = proposals.Single(p => p.Kind == ContractTestKind.MissingAuthentication);
        noAuth.WithoutAuthentication.Should().BeTrue();
        noAuth.Template.Assertions.Should().BeEmpty("401/403 are not documented: the outcome is not inferred");
        noAuth.Template.ExpectedOutcome.Should().StartWith("Needs configuration");
        (await tests.ProposeNegativesAsync("negative-children-api", "POST /children", default)).Created.Should().BeEmpty("a second request never duplicates proposals");

        Dataset("neg-data", new("name", TestDataPrimitive.String, "Testbarn"), new("age", TestDataPrimitive.Int32, "7"));
        foreach (var p in new[] { typeAge, noAuth }) (await tests.BindAsync(p.Id, new("neg-data", 1), default)).Error.Should().BeNull();
        var views = (await tests.ListAsync("negative-children-api", Local, default)).ToDictionary(v => v.Test.Id);
        views[noAuth.Id].Readiness.Items.Should().Contain(i => i.Area == "Expected outcome" && i.State == ReadinessItemState.Missing);
        views[noAuth.Id].Readiness.State.Should().Be(ContractTestReadinessState.NotReady);
        views[typeAge.Id].Readiness.Items.Should().Contain(i => i.Area == "Authentication" && i.State == ReadinessItemState.Blocked, "the variant still needs the operation's authentication");

        _seen.Clear();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { Name = "Negative GraphQL", FileName = "g.graphql", Content = GraphQlV1 }, default)).Imported.Should().BeTrue();
        var (gqlProposals, _) = await tests.ProposeNegativesAsync("negative-graphql", "mutation createChild", default);
        gqlProposals.Select(p => (p.Kind, p.Variant)).Should().Contain(new[]
        {
            (ContractTestKind.NullNotAllowed, "name"), (ContractTestKind.NullNotAllowed, "age"), (ContractTestKind.InvalidType, "age"), (ContractTestKind.UnknownInputField, "input"), (ContractTestKind.InvalidSelection, ""),
        });
        var gqlType = gqlProposals.Single(p => p.Kind == ContractTestKind.InvalidType && p.Variant == "age");
        gqlType.Template.GraphQlVariablesJson.Should().Contain("\"age\":\"not-a-number\"");
        gqlType.Template.Assertions.Should().Contain(a => a.Kind == AssertionKind.GraphQlErrorCount && a.Operator == AssertionOperator.GreaterThan);
        Dataset("neg-gql", new("name", TestDataPrimitive.String, "Testbarn"), new("age", TestDataPrimitive.Int32, "7"));
        (await tests.BindAsync(gqlType.Id, new("neg-gql", 1), default)).Error.Should().BeNull();
        var run = await WaitAsync((await tests.RunAsync(new() { TestIds = [gqlType.Id], Environment = Local, ConfirmMutatingCalls = true }, default)).Run!.RunId!.Value);
        var call = run.Calls.Single();
        call.State.Should().Be(ExecutionState.Passed, "the server rejected the wrong type with a GraphQL error, as expected");
        call.ContractValidation.Should().Contain(r => r.Direction == "Request" && r.State == ContractValidationState.Invalid, "the deliberately invalid request is recorded, not blocked");
        _seen.Should().ContainSingle(s => s.Body.Contains("not-a-number"));
    }

    [Theory]
    [InlineData("//evil.example.test")]
    [InlineData("http://evil.example.test/api")]
    [InlineData("api")]
    [InlineData("/api?x=1")]
    [InlineData("/api\\x")]
    public async Task A_base_path_is_only_ever_a_path_inside_the_Target_Environment(string basePath)
    {
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default)).Imported.Should().BeTrue();
        var (created, _) = await Scoped<ContractTestService>(scope).GenerateAsync("synthetic-children-api", null, ["GET /admin/reports"], default);
        var result = await Scoped<ContractTestService>(scope).RunAsync(new() { TestIds = [created[0].Id], Environment = Local, BasePath = basePath }, default);
        result.Run.Should().BeNull();
        result.NotRun.Should().ContainSingle().Which.Should().Contain("path inside the Target Environment");
        _seen.Should().BeEmpty();
    }

    [Fact]
    public async Task A_valid_base_path_prefixes_every_call_path()
    {
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default)).Imported.Should().BeTrue();
        var (created, _) = await Scoped<ContractTestService>(scope).GenerateAsync("synthetic-children-api", null, ["GET /children/{id}"], default);
        Dataset("ids", new TestDataTypedEntry("id", TestDataPrimitive.Int32, "7"));
        (await Scoped<ContractTestService>(scope).BindAsync(created[0].Id, new("ids", 1), default)).Error.Should().BeNull();
        var result = await Scoped<ContractTestService>(scope).RunAsync(new() { TestIds = [created[0].Id], Environment = Local, BasePath = "/api/" }, default);
        var run = await WaitAsync(result.Run!.RunId!.Value);
        run.Calls.Single().Definition.Path.Should().Be("/api/children/7");
        _seen.Should().ContainSingle(s => s.PathAndQuery == "/api/children/7");
    }

    [Fact]
    public void Materialize_keeps_types_escapes_path_values_and_drops_only_optional_inputs()
    {
        var contract = new SourceContract
        {
            Id = "c", Name = "c", Type = SourceContractType.OpenApi,
            Types = [new("NewChild", "object", [new("name", "string", true), new("age", "integer", true), new("nickname", "string", false)])],
        };
        var op = new ContractOperation("POST /schools/{code}/children", "POST", "/schools/{code}/children", ["code", "tag"])
        {
            ParameterDetails = [new("code", "path", true, "string"), new("tag", "query", false, "string"), new("Authorization", "header", true, "string")],
            RequestContentTypes = ["application/json"], RequestBodyRequired = true, RequestSchema = "NewChild", ResponseCodes = ["201", "422"], Detailed = true,
        };
        var tests = ContractTestRules.Generate(contract, "c", 1, op, DateTimeOffset.UnixEpoch);
        tests.Should().HaveCount(2);
        tests[0].Inputs.Select(i => i.Name).Should().NotContain("Authorization", "credential headers are never test inputs");
        tests[1].Template.Assertions.Single().Expected.Should().Be("422", "the documented client error is expected");

        var values = new Dictionary<string, TestDataTypedEntry>
        {
            ["code"] = new("code", TestDataPrimitive.String, "a b/c"), ["name"] = new("name", TestDataPrimitive.String, "Testbarn"), ["age"] = new("age", TestDataPrimitive.Int32, "7"),
        };
        var (call, missing) = ContractTestRules.Materialize(tests[0], values);
        missing.Should().BeEmpty();
        call!.Path.Should().Be("/schools/a%20b%2Fc/children");
        call.Query.Should().BeEmpty("the optional tag has no value");
        JsonNode.Parse(call.Body!)!.ToJsonString().Should().Be("""{"name":"Testbarn","age":7}""");

        var (none, gaps) = ContractTestRules.Materialize(tests[0], new Dictionary<string, TestDataTypedEntry> { ["code"] = values["code"] });
        none.Should().BeNull("a required value is never replaced by a default");
        gaps.Should().BeEquivalentTo(["name", "age"]);
    }

    private void DatasetRows(string alias, params TestDataDatasetRow[] rows)
    {
        var (outcome, _) = _authored.Create(new TestDataResourceDraft { Alias = alias, Label = alias, Content = new() { Kind = TestDataResourceKind.Dataset, Rows = [.. rows] } });
        outcome.Should().Be(AuthoredTestDataStore.Outcome.Saved);
        var asset = _catalog.Assets().Single(a => a.Alias == alias);
        _registry.SetLifecycle(new TestDataLifecycleRecord { AssetId = asset.Id, ApprovedFingerprint = TestDataCatalog.ApprovalFingerprint(asset), ApprovedAt = DateTimeOffset.UtcNow });
    }

    private static TestDataDatasetRow ChildRow(int i) => new($"r-{i:D3}",
        [new("name", TestDataPrimitive.String, $"Barn {i}"), i == 13 ? new("age", TestDataPrimitive.Null, null) : new("age", TestDataPrimitive.Int32, (i % 18).ToString(CultureInfo.InvariantCulture))]);

    [Fact]
    public async Task A_data_driven_test_runs_once_per_row_and_sends_each_rows_own_typed_values()
    {
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default)).Imported.Should().BeTrue();
        var tests = Scoped<ContractTestService>(scope);
        var post = (await tests.GenerateAsync("synthetic-children-api", null, ["POST /children"], default)).Created.Single(t => t.Kind == ContractTestKind.Positive);
        DatasetRows("children-rows", [.. Enumerable.Range(1, 25).Select(ChildRow)]);
        (await tests.DatasetOptionsAsync(post.Id, "local-synthetic", default)).Single(o => o.Alias == "children-rows").Should()
            .Match<ContractDatasetOption>(o => o.Compatible && o.Rows == 25);
        (await tests.BindAsync(post.Id, new("children-rows", 1), default)).Error.Should().BeNull();
        var view = (await tests.ListAsync("synthetic-children-api", Local, default)).Single(v => v.Test.Id == post.Id);
        view.Readiness.Items.Should().Contain(i => i.Area == "Test Data" && i.Text.Contains("in each of its 25 rows"));

        var run = await WaitAsync((await tests.RunAsync(new() { TestIds = [post.Id], Environment = Local, ConfirmMutatingCalls = true }, default)).Run!.RunId!.Value);
        run.Calls.Should().HaveCount(25);
        run.Run.Definitions.Should().Be(1);
        run.Run.DatasetRows.Should().Be(25);
        run.Calls.Select(c => c.Definition.DatasetRow).Should().OnlyHaveUniqueItems().And.Contain("children-rows@v1#r-001").And.Contain("children-rows@v1#r-025");
        // Oracle: the body the server received for each row carries that row's values with their JSON types.
        var posts = _seen.Where(s => s.Method == "POST").Select(s => JsonNode.Parse(s.Body)!.AsObject()).ToList();
        posts.Should().HaveCount(24, "r-013 (age = null) violates the enforced contract and is never sent");
        posts.Should().NotContain(b => b["name"]!.GetValue<string>() == "Barn 13");
        for (var i = 1; i <= 25; i++)
        {
            if (i == 13) continue;
            var body = posts.Single(b => b["name"]!.GetValue<string>() == $"Barn {i}");
            body["age"]!.GetValueKind().Should().Be(JsonValueKind.Number);
            body["age"]!.GetValue<int>().Should().Be(i % 18);
        }
        var first = run.Calls.Single(c => c.Definition.DatasetRow == "children-rows@v1#r-001");
        first.State.Should().Be(ExecutionState.Passed);
        first.Definition.ResolvedValues.Should().ContainEquivalentOf(new ResolvedValue("age", "Int32", "row r-001 of children-rows@v1", "1"));
        first.Definition.ResolvedValues.Should().ContainEquivalentOf(new ResolvedValue("name", "String", "row r-001 of children-rows@v1", "Barn 1"));
        var invalid = run.Calls.Single(c => c.Definition.DatasetRow == "children-rows@v1#r-013");
        invalid.State.Should().Be(ExecutionState.Blocked);
        invalid.Reason.Should().Contain("violates the contract");
        invalid.Definition.ResolvedValues.Should().ContainEquivalentOf(new ResolvedValue("age", "Null", "row r-013 of children-rows@v1", "null"));
        run.Run.Counts.Passed.Should().Be(24);

        // Selected rows only; and a row limit lists what was not run instead of dropping it.
        _seen.Clear();
        var selected = await WaitAsync((await tests.RunAsync(new() { TestIds = [post.Id], Environment = Local, ConfirmMutatingCalls = true, RowIds = ["r-002", "r-020"] }, default)).Run!.RunId!.Value);
        selected.Calls.Select(c => c.Definition.DatasetRow).Should().Equal("children-rows@v1#r-002", "children-rows@v1#r-020");
        _seen.Should().HaveCount(2);
        var limited = await tests.RunAsync(new() { TestIds = [post.Id], Environment = Local, ConfirmMutatingCalls = true, MaxExecutions = 5 }, default);
        limited.NotRun.Should().HaveCount(20).And.OnlyContain(n => n.Contains("over the run's limit of 5"));
        (await WaitAsync(limited.Run!.RunId!.Value)).Calls.Should().HaveCount(5);

        // Stop on the first failure: r-013 is blocked by the contract check, r-014..r-025 are Skipped and never sent.
        _seen.Clear();
        var stop = await WaitAsync((await tests.RunAsync(new() { TestIds = [post.Id], Environment = Local, ConfirmMutatingCalls = true, StopOnFirstFailure = true }, default)).Run!.RunId!.Value);
        stop.Run.StopOnFirstFailure.Should().BeTrue();
        stop.Calls.Take(12).Should().OnlyContain(c => c.State == ExecutionState.Passed);
        stop.Calls[12].State.Should().Be(ExecutionState.Blocked);
        stop.Calls.Skip(13).Should().OnlyContain(c => c.State == ExecutionState.Skipped && c.Attempts.Count == 0 && c.Reason!.Contains("stops at the first failure"));
        _seen.Should().HaveCount(12);
    }

    [Fact]
    public async Task A_row_without_a_required_value_makes_the_test_not_ready_instead_of_sending_a_default()
    {
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default)).Imported.Should().BeTrue();
        var tests = Scoped<ContractTestService>(scope);
        var post = (await tests.GenerateAsync("synthetic-children-api", null, ["POST /children"], default)).Created.Single(t => t.Kind == ContractTestKind.Positive);
        DatasetRows("children-gap", ChildRow(1), new TestDataDatasetRow("r-x", [new("name", TestDataPrimitive.String, "Uten alder")]));
        (await tests.BindAsync(post.Id, new("children-gap", 1), default)).Error.Should().BeNull();
        var view = (await tests.ListAsync("synthetic-children-api", Local, default)).Single(v => v.Test.Id == post.Id);
        view.Readiness.State.Should().Be(ContractTestReadinessState.NotReady);
        view.Readiness.Items.Should().Contain(i => i.Area == "Test Data" && i.Text.Contains("in at least one of its 2 rows: age"));
        (await tests.RunAsync(new() { TestIds = [post.Id], Environment = Local, ConfirmMutatingCalls = true }, default)).Run.Should().BeNull();
        _seen.Should().BeEmpty();
    }

    private async Task<(ContractTestService Tests, ContractTestDefinition Post, ContractTestDefinition Get)> ChainSetupAsync(IServiceScope scope)
    {
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { FileName = "children.yaml", Content = V1Yaml }, default)).Imported.Should().BeTrue();
        var tests = Scoped<ContractTestService>(scope);
        var created = (await tests.GenerateAsync("synthetic-children-api", null, ["POST /children", "GET /children/{id}"], default)).Created;
        var post = created.Single(t => t.Operation == "POST /children" && t.Kind == ContractTestKind.Positive);
        var get = created.Single(t => t.Operation == "GET /children/{id}" && t.Kind == ContractTestKind.Positive);
        Dataset("chain-new-child", new("name", TestDataPrimitive.String, "Testbarn"), new("age", TestDataPrimitive.Int32, "7"));
        (await tests.BindAsync(post.Id, new("chain-new-child", 1), default)).Error.Should().BeNull();
        return (tests, post, get);
    }

    private static ContractChainSave CreateThenRead(Guid post, Guid get, string path = "$.id") => new()
    {
        Name = "Create then read",
        Steps =
        [
            new() { StepId = "create", TestId = post, Extract = [new("childId", OutputSource.JsonBody, path, "Integer")] },
            new() { StepId = "read", TestId = get, Inputs = [new("id", "create", "childId")] },
        ],
    };

    [Fact]
    public async Task A_chain_passes_a_typed_output_of_one_call_to_the_next_and_records_the_dependency()
    {
        using var scope = _services.CreateScope();
        var (tests, post, get) = await ChainSetupAsync(scope);
        var saved = await tests.SaveChainAsync(null, CreateThenRead(post.Id, get.Id), default);
        saved.Problems.Should().BeEmpty();
        var started = await tests.RunChainAsync(saved.Chain!.Id, new() { Environment = Local, ConfirmMutatingCalls = true }, default);
        started.NotRun.Should().BeEmpty();
        var run = await WaitAsync(started.Run!.RunId!.Value);
        run.Run.ChainRef.Should().Be(ContractIdentity.ChainRef(saved.Chain.Id, 1));
        run.Calls.Should().HaveCount(2).And.OnlyContain(c => c.State == ExecutionState.Passed, string.Join("; ", run.Calls.Select(c => $"{c.Definition.Name}: {c.State} {c.Reason}")));
        var create = run.Calls.Single(c => c.Definition.StepId == "create");
        create.Outputs.Should().ContainSingle().Which.Should().Be(new ExtractedOutput("childId", OutputSource.JsonBody, "$.id", "Integer", true, "8", null));
        var read = run.Calls.Single(c => c.Definition.StepId == "read");
        read.Definition.DependsOn.Should().Equal("create");
        read.Definition.Path.Should().Be("/children/{{steps.create.childId}}", "the stored definition keeps the dependency; the request shows what was sent");
        read.Attempts.Single().Request!.Url.Should().EndWith("/children/8");
        read.Definition.ResolvedValues.Should().ContainEquivalentOf(new ResolvedValue("steps.create.childId", "Integer", "step create → childId", "8"));
        _seen.Select(s => (s.Method, s.PathAndQuery)).Should().Equal(("POST", "/children"), ("GET", "/children/8"));
    }

    [Fact]
    public async Task A_failed_or_blocked_upstream_step_blocks_its_dependents_and_no_output_is_invented()
    {
        using var scope = _services.CreateScope();
        var (tests, post, get) = await ChainSetupAsync(scope);
        var chain = (await tests.SaveChainAsync(null, CreateThenRead(post.Id, get.Id), default)).Chain!;
        // Mutations not confirmed: the create step is Blocked, so the read step is Blocked too; nothing is sent.
        var unconfirmed = await WaitAsync((await tests.RunChainAsync(chain.Id, new() { Environment = Local }, default)).Run!.RunId!.Value);
        unconfirmed.Calls.Should().OnlyContain(c => c.State == ExecutionState.Blocked);
        unconfirmed.Calls.Single(c => c.Definition.StepId == "read").Reason.Should().Contain("depends on step create, which ended Blocked");
        _seen.Should().BeEmpty();

        // An output path that is not in the response fails the step (never an empty value), and its dependent is not sent.
        var broken = (await tests.SaveChainAsync(chain.Id, CreateThenRead(post.Id, get.Id, "$.missing") with { ExpectedRevision = 1 }, default)).Chain!;
        broken.Revision.Should().Be(2);
        var run = await WaitAsync((await tests.RunChainAsync(chain.Id, new() { Environment = Local, ConfirmMutatingCalls = true }, default)).Run!.RunId!.Value);
        run.Run.ChainRef.Should().EndWith("@r2");
        var create = run.Calls.Single(c => c.Definition.StepId == "create");
        create.State.Should().Be(ExecutionState.Failed);
        create.Reason.Should().Contain("Output childId could not be extracted");
        run.Calls.Single(c => c.Definition.StepId == "read").State.Should().Be(ExecutionState.Blocked);
        _seen.Should().ContainSingle(s => s.Method == "POST").And.NotContain(s => s.Method == "GET");

        (await tests.SaveChainAsync(chain.Id, CreateThenRead(post.Id, get.Id) with { ExpectedRevision = 1 }, default)).Conflict.Should().BeTrue("r2 exists");
        (await tests.ChainAsync(chain.Id, 1, default))!.Steps[0].Extract[0].Path.Should().Be("$.id", "earlier revisions are immutable");
    }

    [Fact]
    public async Task Chains_with_cycles_unknown_outputs_or_credential_outputs_are_refused()
    {
        using var scope = _services.CreateScope();
        var (tests, post, get) = await ChainSetupAsync(scope);
        var cycle = new ContractChainSave
        {
            Name = "Cycle",
            Steps =
            [
                new() { StepId = "a", TestId = post.Id, Extract = [new("x", OutputSource.JsonBody, "$.id")], DependsOn = ["b"] },
                new() { StepId = "b", TestId = get.Id, Extract = [new("y", OutputSource.JsonBody, "$.id")], Inputs = [new("id", "a", "x")] },
            ],
        };
        (await tests.SaveChainAsync(null, cycle, default)).Problems.Should().ContainSingle(p => p.Contains("cycle: a → b → a"));
        var bad = new ContractChainSave
        {
            Name = "Bad",
            Steps =
            [
                new() { StepId = "a", TestId = post.Id, Extract = [new("accessToken", OutputSource.JsonBody, "$.token"), new("auth", OutputSource.Header, "Authorization")] },
                new() { StepId = "b", TestId = get.Id, Inputs = [new("id", "a", "nope"), new("unknownInput", "a", "accessToken")] },
            ],
        };
        var problems = (await tests.SaveChainAsync(null, bad, default)).Problems;
        problems.Should().Contain(p => p.Contains("never extracted")).And.Contain(p => p.Contains("provides no output nope")).And.Contain(p => p.Contains("no input unknownInput"));
        (await tests.ChainsAsync(default)).Should().BeEmpty("nothing invalid is saved");
    }

    [Fact]
    public async Task A_GraphQL_chain_hands_the_created_id_to_the_next_query_as_its_declared_type()
    {
        using var scope = _services.CreateScope();
        (await Scoped<ContractRegistryService>(scope).ImportAsync(new() { Name = "Chain GraphQL", FileName = "g.graphql", Content = GraphQlV1 }, default)).Imported.Should().BeTrue();
        var tests = Scoped<ContractTestService>(scope);
        var created = (await tests.GenerateAsync("chain-graphql", null, ["mutation createChild", "query child"], default)).Created;
        var create = created.Single(t => t.Operation == "mutation createChild" && t.Kind == ContractTestKind.Positive);
        var child = created.Single(t => t.Operation == "query child" && t.Kind == ContractTestKind.Positive);
        Dataset("chain-gql-child", new("name", TestDataPrimitive.String, "Testbarn"), new("age", TestDataPrimitive.Int32, "7"));
        (await tests.BindAsync(create.Id, new("chain-gql-child", 1), default)).Error.Should().BeNull();
        var chain = (await tests.SaveChainAsync(null, new ContractChainSave
        {
            Name = "GraphQL create then read",
            Steps =
            [
                new() { StepId = "create", TestId = create.Id, Extract = [new("childId", OutputSource.GraphQlData, "createChild.id", "String")] },
                new() { StepId = "read", TestId = child.Id, Inputs = [new("id", "create", "childId")] },
            ],
        }, default)).Chain!;
        _seen.Clear();
        var run = await WaitAsync((await tests.RunChainAsync(chain.Id, new() { Environment = Local, ConfirmMutatingCalls = true }, default)).Run!.RunId!.Value);
        run.Calls.Should().OnlyContain(c => c.State == ExecutionState.Passed, string.Join("; ", run.Calls.Select(c => $"{c.Definition.Name}: {c.State} {c.Reason}")));
        var query = JsonNode.Parse(_seen.Last().Body)!["variables"]!["id"]!;
        query.GetValueKind().Should().Be(JsonValueKind.String, "a GraphQL ID extracted as a string is sent as a string");
        query.GetValue<string>().Should().Be("8");
    }
}
