using System.Globalization;
using BirkNext.ContractTesting;
using BirkNext.ExecutionEvidence;
using BirkNext.Readiness;
using BirkNext.SourceDomains;
using BirkNext.Ui;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Contract Testing: import by URL, the operations explorer, draft generation, readiness with missing Test Data values, the dataset picker and
/// pinned binding, running only selected tests (data-changing calls need the explicit confirmation), the latest result linking to Execution
/// Results, and the version comparison with per-test impact. Opening the page never runs anything.
/// </summary>
[Collection(BirkNext.Web.Tests.ProcessCultureCollection.Name)]
public sealed class ContractTestingPageTests : BunitContext
{
    private static readonly Guid GetTest = Guid.NewGuid(), PostTest = Guid.NewGuid(), Run = Guid.NewGuid(), Call = Guid.NewGuid();

    private sealed class Api : IContractTestingApiService
    {
        public List<string> Log { get; } = [];
        public ContractImportRequest? Imported { get; private set; }
        public ContractTestRunRequest? Ran { get; private set; }
        public ContractTestBindRequest? Bound { get; private set; }
        public ContractTestEnvironment? Environment { get; private set; }
        public bool HasContract { get; set; } = true;
        public bool Bind { get; set; }
        public bool GraphQl { get; set; }
        public bool PostReady { get; set; }
        public bool SourceBacked { get; set; }
        public bool LegacySha { get; set; }
        public bool Executed { get; set; } = true;

        private static readonly ApiContractSummary GqlSummary = new(Guid.NewGuid(), "children-graphql", "Children GraphQL", ApiContractProtocol.GraphQl, 1, 2, 1, DateTimeOffset.UtcNow);
        private static readonly SourceContract GqlDocument = new()
        {
            Id = "children-graphql", Name = "Children GraphQL", Type = SourceContractType.GraphQlSchema,
            Operations =
            [
                new("query child", "query", null, ["id"]) { OperationId = "child", ParameterDetails = [new("id", "argument", true, "ID!")], ResultType = "Child", Detailed = true },
                new("mutation createChild", "mutation", null, ["input"]) { OperationId = "createChild", ParameterDetails = [new("input", "argument", true, "NewChildInput!")], ResultType = "Child!", Detailed = true },
            ],
        };
        private static readonly ContractTestView GqlTest = new(new ContractTestDefinition
        {
            Id = Guid.NewGuid(), ContractKey = "children-graphql", ContractVersion = 1, Operation = "mutation createChild", Name = "mutation createChild — returns data without GraphQL errors",
            Template = new() { Protocol = ExecutionProtocol.GraphQl, Method = "POST", Path = "/graphql", GraphQlQuery = "mutation CreateChild($input: NewChildInput!) { createChild(input: $input) { id name } }",
                GraphQlVariablesJson = """{"input":{"name":"{{dataset.name}}"}}""", ExpectedOutcome = "HTTP 200 with data and no GraphQL errors" },
            Inputs = [new("name", "input input", true, "String!")], Rationale = "An HTTP 200 that carries GraphQL errors fails.",
        }, new(ContractTestReadinessState.NotReady, [new("Test Data", ReadinessItemState.Missing, "Select a dataset that provides name.")], ["name"]), null, null);

        private static readonly ApiContractSummary Summary = new(Guid.NewGuid(), "children-api", "Children API", ApiContractProtocol.Rest, 2, 3, 2, DateTimeOffset.UtcNow);
        private static SourceContract Document(int v) => new()
        {
            Id = "children-api", Name = "Children API", Type = SourceContractType.OpenApi,
            Operations =
            [
                new("GET /children/{id}", "GET", "/children/{id}", ["id"]) { ParameterDetails = [new("id", "path", true, "integer")], ResponseCodes = ["200", "404"], ResponseSchemas = new() { ["200"] = "Child" }, Detailed = true },
                new("POST /children", "POST", "/children", []) { RequestContentTypes = ["application/json"], RequestBodyRequired = true, RequestSchema = "NewChild", ResponseCodes = ["201", "400"], Detailed = true },
                new("GET /admin/reports", "GET", "/admin/reports", []) { Security = ["bearer (bearer)"], ResponseCodes = ["200"], Detailed = true },
            ],
        };
        private static ApiContractVersionInfo Info(int v) => new(v, new string('a', 64), v == 1 ? ContractVersionSource.Upload : ContractVersionSource.Url, v == 1 ? "children.yaml" : "http://localhost:5288/openapi.json",
            v == 1 ? "yaml" : "json", DateTimeOffset.UtcNow, 3, $"{v}.0", DomainSupport.Partial, ["YAML OpenAPI read by the subset reader; $ref chains are not resolved."]);

        private ContractTestView Get => new(new ContractTestDefinition
        {
            Id = GetTest, ContractKey = "children-api", ContractVersion = 1, Operation = "GET /children/{id}", Name = "GET /children/{id} — succeeds with valid data", Kind = ContractTestKind.Positive,
            Template = new() { Method = "GET", Path = "/children/{{dataset.id}}", ExpectedOutcome = "HTTP 200", Assertions = [new("status", AssertionKind.StatusCode, AssertionOperator.In, null, "200")] },
            Inputs = [new("id", "path", true, "integer")], Revision = 2,
            Binding = Bind ? new("children-complete", 1) : null, Rationale = "Sends every required value from the bound Test Data and expects HTTP 200.",
        }, new(Bind ? ContractTestReadinessState.Ready : ContractTestReadinessState.NotReady,
            [new("Contract", ReadinessItemState.Ok, "Generated from v1."), Bind ? new("Test Data", ReadinessItemState.Ok, "children-complete@v1 provides every required value.") : new("Test Data", ReadinessItemState.Missing, "Select a dataset that provides id.")],
            Bind ? [] : ["id"]),
            new(GetTest, "GET /children/{id} — succeeds with valid data", "GET /children/{id}", 1, 2, ContractTestImpactLevel.Potential, ["Potential impact: response type Child.age (field removed); it was required."]),
            Bind ? new(Run, Call, ExecutionState.Passed, 200, DateTimeOffset.UtcNow, "contract-test:x@r2", "children-api@v1#GET /children/{id}", ["children-complete@v1"]) : null);

        private ContractTestView Post => new(new ContractTestDefinition
        {
            Id = PostTest, ContractKey = "children-api", ContractVersion = 2, Operation = "POST /children", Name = "POST /children — succeeds with valid data", Kind = ContractTestKind.Positive,
            Template = new() { Method = "POST", Path = "/children", Body = """{"name":"{{dataset.name}}"}""", ExpectedOutcome = "HTTP 201" }, Inputs = [new("name", "body", true, "string")],
        }, PostReady ? new(ContractTestReadinessState.Ready, [new("Contract", ReadinessItemState.Ok, "Generated from v2.")], [])
            : new(ContractTestReadinessState.Blocked, [new("Target Environment", ReadinessItemState.Blocked, "Production is refused.")], []), null, null);

        public Task<(IReadOnlyList<ApiContractSummary>? Contracts, string? Error)> ContractsAsync(CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<ApiContractSummary>?, string?)>((HasContract ? [GraphQl ? GqlSummary : Summary] : [], null));
        public Task<(ApiContractDetail? Detail, string? Error)> ContractAsync(string key, int? version, CancellationToken ct = default)
        {
            Log.Add($"contract {key} {version}");
            var v = version ?? 2;
            if (GraphQl) return Task.FromResult<(ApiContractDetail?, string?)>((new(GqlSummary, [Info(1) with { Format = "graphql" }], 1, GqlDocument), null));
            if (LegacySha) return Task.FromResult<(ApiContractDetail?, string?)>((new(Summary with { IdentityState = "NeedsReview" }, [Info(2) with { Sha256 = "legacy" }, Info(1)], v, Document(v)), null));
            var latest = SourceBacked ? Info(2) with { Source = ContractVersionSource.SourceSnapshot, SourceSnapshotId = Guid.Parse("33333333-3333-3333-3333-333333333333"), SourcePath = "openapi:Children/autodoc/openapi.yaml", HasDocument = false } : Info(2);
            return Task.FromResult<(ApiContractDetail?, string?)>((new(Summary, [latest, Info(1)], v, Document(v)), null));
        }
        public Task<(ContractImportResult? Result, string? Error)> ImportAsync(ContractImportRequest request, CancellationToken ct = default)
        {
            Imported = request; HasContract = true;
            return Task.FromResult<(ContractImportResult?, string?)>((new(true, false, "children-api", 1, "Imported Children API as version 1 (3 operations).", []), null));
        }
        public SourceContractImportRequest? SourceImport { get; private set; }
        public Task<(IReadOnlyList<SourceContractCandidate>? Candidates, string? Error)> SourceContractsAsync(CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<SourceContractCandidate>?, string?)>(([
                new(Guid.Parse("11111111-1111-1111-1111-111111111111"), DateTimeOffset.UtcNow, "children-source.zip", "c0ffee1", "openapi:api/children.yaml", "Children API", "OpenApi", "api/children.yaml", 4, null)
                    { Module = "api", HasDocument = true },
                new(Guid.Parse("22222222-2222-2222-2222-222222222222"), DateTimeOffset.UtcNow, "children-source.zip", "c0ffee0", "graphql:schema.graphql", "Schema", "GraphQlSchema", "schema.graphql", 3, "schema@v1")
                    { Module = "(root)", State = SourceContractCandidateState.UpToDate, ContractKey = "schema", ContractVersion = 1 },
                new(Guid.Parse("11111111-1111-1111-1111-111111111111"), DateTimeOffset.UtcNow, "children-source.zip", "c0ffee1", "openapi:api/schools.yaml", "Schools API", "OpenApi", "api/schools.yaml", 2, null)
                    { Module = "api", State = SourceContractCandidateState.Changed, ContractKey = "schools-api", ContractVersion = 1 }, .. ExtraSources], null));
        /// <summary>2026-12-11: more source files (client copies, a service schema with operations) for the Contract checks filter and static section.</summary>
        public List<SourceContractCandidate> ExtraSources { get; } = [];
        // Project scope, identity review, bulk binding, project coverage, chain suggestions.
        public List<string?> ProjectQueries { get; } = [];
        public bool Projects { get; set; }
        public bool ReviewCandidate { get; set; }
        public ContractIdentityDecisionRequest? Decision { get; private set; }
        public BulkBindingRequest? Previewed { get; private set; }
        public BulkBindingApplyRequest? Applied { get; private set; }
        public bool Executed2 { get; set; }
        public ContractChainSave? Approved { get; private set; }
        public string? AcceptedSuggestion { get; private set; }
        public Task<(IReadOnlyList<ContractProject>? Projects, string? Error)> ProjectsAsync(CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<ContractProject>?, string?)>((Projects ? [new("m2lb", "M2LB + M2LB-language", ["m2lb", "m2lb-language"], 2, 1, Guid.Parse("11111111-1111-1111-1111-111111111111"), DateTimeOffset.UtcNow),
                new("other", "Other", ["other"], 1, 0, null, null)] : [], null));
        public Task<(IReadOnlyList<ApiContractSummary>? Contracts, string? Error)> ProjectContractsAsync(string? project, CancellationToken ct = default)
        {
            ProjectQueries.Add(project);
            return Task.FromResult<(IReadOnlyList<ApiContractSummary>?, string?)>((HasContract ? [(GraphQl ? GqlSummary : Summary) with { ProjectKey = "m2lb", Module = "Children" }] : [], null));
        }
        public async Task<(IReadOnlyList<SourceContractCandidate>? Candidates, string? Error)> ProjectSourceContractsAsync(string? project, CancellationToken ct = default)
        {
            var (list, error) = await SourceContractsAsync(ct);
            if (!ReviewCandidate) return (list, error);
            return ([.. list!, new(Guid.Parse("11111111-1111-1111-1111-111111111111"), DateTimeOffset.UtcNow, "children-source.zip", "c0ffee1", "openapi:ChildrenService/openapi.yaml", "Children API",
                "OpenApi", "ChildrenService/openapi.yaml", 5, null)
            {
                Module = "ChildrenService", State = SourceContractCandidateState.NeedsReview, Identity = ContractIdentityClassification.MovedChanged, ContractKey = "children-api",
                Candidates = [new("children-api", "Children API", 2, "openapi:Children/openapi.yaml", false, true, 4, 4, 5, 0.8, ["same project (m2lb) and protocol (Rest)", "4 of 5 operations also in children-api@v2"])],
            }], null);
        }
        public Task<(ContractImportResult? Result, string? Error)> DecideIdentityAsync(ContractIdentityDecisionRequest request, CancellationToken ct = default)
        {
            Decision = request;
            return Task.FromResult<(ContractImportResult?, string?)>((new(true, false, "children-api", 3, "Imported Children API as version 3.", []), null));
        }
        public Task<(BulkBindingPreview? Preview, string? Error)> PreviewBindingsAsync(BulkBindingRequest request, CancellationToken ct = default)
        {
            Previewed = request;
            return Task.FromResult<(BulkBindingPreview?, string?)>((new(request.Environment.EnvironmentId, "Local", "http://localhost:5288", true, null,
            [
                new("children-api", "Children API", ApiContractProtocol.Rest, "Children", null, [new("/v1", "Declared server", "https://api.example.test/v1")], EndpointEvidenceState.Candidate, "/v1", null,
                    request.Authentication, ["bearer"], "api-credential:local-synthetic:ClientCredentials:v1", BulkBindingStatus.Applicable, []),
                new("schools-api", "Schools API", ApiContractProtocol.Rest, "Schools", null, [], EndpointEvidenceState.Unresolved, null, null, request.Authentication, [], "none",
                    BulkBindingStatus.NeedsReview, ["No saved path and no declared server path: the environment root would be used. Confirm or enter a path."]),
                new("other-api", "Other", ApiContractProtocol.Rest, null, null, [], EndpointEvidenceState.Unresolved, null, null, request.Authentication, [], "", BulkBindingStatus.Blocked, ["This contract belongs to project other, not to the selected project."]),
            ], ["Token audience and scopes are not validated by BirkNext's credential resolver."]), null));
        }
        public Task<(BulkBindingApplyResult? Result, string? Error)> ApplyBindingsAsync(BulkBindingApplyRequest request, CancellationToken ct = default)
        {
            Applied = request;
            return Task.FromResult<(BulkBindingApplyResult?, string?)>((new([.. request.Items.Select(i => new BulkBindingApplyRow(i.Key, BulkBindingStatus.Applied, "Applied.", null))]), null));
        }
        private static ContractCoverageReport Cov(int tested, int executed, int verified) => new("children-api", 2, ApiContractProtocol.Rest,
        [
            new("operations-with-tests", "Operations with a stored test", tested, 3, "3 operation(s)", 0, "Stored") { Group = CoverageGroup.Definition },
            new("operations-executed", "Operations executed", executed, 3, "3 operation(s)", 3 - executed, "Execution Evidence"),
            new("operations-passing", "Operations whose latest results all passed", executed, 3, "3 operation(s)", 3 - executed, "Execution Evidence") { Group = CoverageGroup.Verification },
            new("operations-verified", "Operations verified", verified, 3, "3 operation(s)", 3 - verified, "Execution Evidence") { Group = CoverageGroup.Verification },
        ], DateTimeOffset.UtcNow);
        public Task<(ProjectCoverageReport? Report, string? Error)> ProjectCoverageAsync(string projectKey, ContractTestEnvironment? environment, CancellationToken ct = default)
        {
            var contracts = new List<ProjectCoverageContract>
            {
                new("children-api", "Children API", ApiContractProtocol.Rest, "Children", 2, Cov(3, Executed2 ? 1 : 0, Executed2 ? 1 : 0)) { Tests = 5, TestsOnOlderVersions = 2, History = [new(1, 3, 2, 2, DateTimeOffset.UtcNow)] },
                new("schools-api", "Schools API", ApiContractProtocol.Rest, "Schools", 1, Cov(1, 0, 0) with { Key = "schools-api" }) { Tests = 1 },
            };
            var totals = contracts.SelectMany(c => c.Coverage.Metrics).GroupBy(m => m.Id).Select(g => new ProjectCoverageTotal(g.Key, g.First().Label, g.First().Group, g.Sum(m => m.Numerator), g.Sum(m => m.Denominator), g.Sum(m => m.NotAssessed))).ToList();
            return Task.FromResult<(ProjectCoverageReport?, string?)>((new(projectKey, "M2LB + M2LB-language", ["m2lb", "m2lb-language"], null, contracts, totals, DateTimeOffset.UtcNow, ["Current coverage counts each contract once."]), null));
        }
        private static readonly ChainSuggestion Suggestion = new("sugg-1", "Create then read: POST /children → GET /children/{id}",
            [new("step1", "POST /children", PostTest, true, [new OutputExtraction("id", OutputSource.JsonBody, "$.id", "Integer")], []), new("step2", "GET /children/{id}", GetTest, false, [], [new ContractChainInput("id", "step1", "id")])],
            ["POST /children documents a 201 response of type Child with field \"id\" (integer)"], "High", [], true, true, null);
        public Task<(IReadOnlyList<ChainSuggestion>? Suggestions, string? Error)> ChainSuggestionsAsync(string key, ContractTestEnvironment? environment, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<ChainSuggestion>?, string?)>(([AcceptedSuggestion is null ? Suggestion : Suggestion with { AcceptedChainId = Chains[0].Id.ToString("D") }], null));
        public Task<(ContractChainSaveResult? Result, string? Error)> AcceptChainSuggestionAsync(string key, string suggestionId, CancellationToken ct = default)
        {
            AcceptedSuggestion = suggestionId;
            var chain = new ContractTestChain { Id = Guid.NewGuid(), Name = Suggestion.Purpose, Revision = 1, State = ContractChainState.Draft, SuggestionId = suggestionId,
                Steps = [new() { StepId = "step1", TestId = PostTest }, new() { StepId = "step2", TestId = GetTest, Inputs = [new("id", "step1", "id")] }] };
            Chains.Add(chain);
            return Task.FromResult<(ContractChainSaveResult?, string?)>((new(chain, []), null));
        }
        public SourceContractBulkImportRequest? Bulk { get; private set; }
        public List<SourceContractBulkImportRequest> BulkCalls { get; } = [];
        public Task<(SourceContractBulkImportResult? Result, string? Error)> ImportFromSourceBulkAsync(SourceContractBulkImportRequest request, CancellationToken ct = default)
        {
            Bulk = request; BulkCalls.Add(request); HasContract = true;
            return Task.FromResult<(SourceContractBulkImportResult?, string?)>((new([
                new("openapi:api/children.yaml", "api/children.yaml", "Children API", BulkImportOutcome.Imported, "children-api", 1, "Imported.") { TestsCreated = 6, DataBound = 2, DataNeedsReview = 1, DataNoInputs = 1 },
                new("openapi:api/schools.yaml", "api/schools.yaml", "Schools API", BulkImportOutcome.NewVersion, "schools-api", 2, "Imported as version 2.") { TestsCreated = 1, DataBound = 1 }]), null));
        }
        public Task<(ContractImportResult? Result, string? Error)> ImportFromSourceAsync(SourceContractImportRequest request, CancellationToken ct = default)
        {
            SourceImport = request; HasContract = true;
            return Task.FromResult<(ContractImportResult?, string?)>((new(true, false, "children-api", 1, "Imported Children API from source snapshot as version 1 (4 operations).", []), null));
        }
        public Task<(ContractVersionDiff? Diff, string? Error)> DiffAsync(string key, int from, int to, CancellationToken ct = default)
        {
            Log.Add($"diff {from} {to}");
            return Task.FromResult<(ContractVersionDiff?, string?)>((new(key, from, to,
                [new(SourceEvidenceDomain.Contracts, SourceEvidenceChangeKind.Removed, "Operation", "children-api|GET /admin/reports", "Children API", "GET /admin/reports", ContractChangeClass.OperationRemoved),
                 new(SourceEvidenceDomain.Contracts, SourceEvidenceChangeKind.Added, "Operation detail", "children-api|GET /children|param:query.school", "Children API", "GET /children: required query parameter school added", ContractChangeClass.ParameterAddedRequired)],
                [new(GetTest, "GET /children/{id} — succeeds with valid data", "GET /children/{id}", 1, 2, ContractTestImpactLevel.Potential, ["Potential impact: response type Child.age (field removed)."]),
                 new(Guid.NewGuid(), "GET /admin/reports — succeeds with valid data", "GET /admin/reports", 1, 2, ContractTestImpactLevel.Definite, ["Definite impact: Operation: GET /admin/reports no longer exists in v2."])]), null));
        }
        public Task<(int Created, IReadOnlyList<string> Skipped, string? Error)> GenerateAsync(string key, int? version, IReadOnlyList<string>? operations, CancellationToken ct = default)
        {
            Log.Add($"generate {version} {(operations is null ? "all" : string.Join(",", operations))}");
            return Task.FromResult<(int, IReadOnlyList<string>, string?)>((4, [], null));
        }
        public Task<(ContractTestDataReport? Report, string? Error)> GenerateTestDataAsync(string key, int? version, IReadOnlyList<string>? operations, CancellationToken ct = default)
        {
            Log.Add($"data {version}");
            return Task.FromResult<(ContractTestDataReport?, string?)>((new ContractTestDataReport(key, version ?? 2, 20261109,
            [
                new() { Operation = "POST /children", ContractRef = $"{key}@v2", State = ContractTestDataState.Bound, Dataset = "gen-children-api-v2-post-children@v1", Approved = true, Created = true,
                    Validation = "Valid", Summary = "gen-children-api-v2-post-children@v1 generated from the contract, validated (Valid), approved and pinned to 3 test(s).",
                    Values = [new("age", "body", true, BirkNext.TestData.TestDataPrimitive.Int32, "1", GeneratedValueOrigin.SyntheticRule, GeneratedValueCertainty.Certain, "lowest valid value (declared minimum)")] },
                new() { Operation = "GET /children/{id}", ContractRef = $"{key}@v2", State = ContractTestDataState.NeedsReview, Dataset = "gen-children-api-v2-get-children-id@v1",
                    Validation = "Valid", Summary = "Confirm id in gen-children-api-v2-get-children-id@v1, then approve and pin it.",
                    Values = [new("id", "path", true, BirkNext.TestData.TestDataPrimitive.Int32, "42", GeneratedValueOrigin.SyntheticRule, GeneratedValueCertainty.NeedsReview, "seeded integer 1–99",
                        "Path parameter: id must identify an existing record in the target.")] },
                new() { Operation = "GET /admin/reports", ContractRef = $"{key}@v2", State = ContractTestDataState.NoInputs, Summary = "The operation needs no input values." },
            ]), null));
        }
        public Task<(int Created, IReadOnlyList<string> Skipped, string? Error)> ProposeNegativesAsync(string key, string operation, CancellationToken ct = default)
        {
            Log.Add($"propose {operation}");
            return Task.FromResult<(int, IReadOnlyList<string>, string?)>((7, [], null));
        }
        public Task<(IReadOnlyList<ContractTestView>? Tests, string? Error)> TestsAsync(string key, ContractTestEnvironment? environment, CancellationToken ct = default)
        {
            Environment = environment;
            return Task.FromResult<(IReadOnlyList<ContractTestView>?, string?)>((GraphQl ? [GqlTest] : [Get, Post], null));
        }
        public Task<(IReadOnlyList<ContractDatasetOption>? Options, string? Error)> DatasetsAsync(Guid testId, string? environmentId, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<ContractDatasetOption>?, string?)>(([
                new("children-complete", "Complete children", "Dataset", 1, 2, true, ["age", "id", "name"], [], [], null, null),
                new("children-no-id", null, "Key-value collection", 3, 3, false, ["name"], ["id"], [], "local-synthetic", null),
                new("children-draft", null, "Dataset", null, 1, false, ["id"], [], [], null, "No approved version: approve it in Test Data first."),
            ], null));
        public Task<string?> BindAsync(Guid testId, ContractTestBindRequest request, CancellationToken ct = default) { Bound = request; Bind = true; return Task.FromResult<string?>(null); }
        public Task<string?> RegenerateAsync(Guid testId, CancellationToken ct = default) { Log.Add($"regenerate {testId}"); return Task.FromResult<string?>(null); }
        public Task<string?> DeleteAsync(Guid testId, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public List<ContractEndpointBindingSave> Bindings { get; } = [];
        public List<ApiServiceCredentialSave> Credentials { get; } = [];
        public Task<(ContractBindingResponse? Binding, string? Error)> BindingAsync(string key, string environmentId, CancellationToken ct = default) =>
            Task.FromResult<(ContractBindingResponse?, string?)>((new(Bindings.LastOrDefault() is { } b ? new(key, b.EnvironmentId, b.BasePath, b.GraphQlPath, b.Authentication, DateTimeOffset.UtcNow) : null,
                [new("https://api.example.test/v1", "/v1")]), null));
        public Task<string?> SaveBindingAsync(string key, ContractEndpointBindingSave save, CancellationToken ct = default) { Bindings.Add(save); return Task.FromResult<string?>(null); }
        public Task<(ApiServiceCredentialView? Credential, string? Error)> CredentialAsync(string environmentId, CancellationToken ct = default) =>
            Task.FromResult<(ApiServiceCredentialView?, string?)>((Credentials.LastOrDefault() is { } c ? new(environmentId, c.Kind, $"api-credential:{environmentId}:{c.Kind}:v{Credentials.Count}", c.TokenUrl, c.ClientId, c.Scope, c.HeaderName, true, Credentials.Count, DateTimeOffset.UtcNow) : null, null));
        public Task<string?> SaveCredentialAsync(ApiServiceCredentialSave save, CancellationToken ct = default) { Credentials.Add(save); return Task.FromResult<string?>(null); }
        public Task<string?> DeleteCredentialAsync(string environmentId, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public List<ContractTestEdit> Edits { get; } = [];
        public bool ConflictNext { get; set; }
        public (int Revision, int Expected)? Reverted { get; private set; }
        public (Guid Id, int Expected)? Migrated { get; private set; }
        public ContractLifecycle? LifecycleSet { get; private set; }
        public (int Version, string Confirm)? DeletedVersion { get; private set; }
        public Task<(ContractCoverageReport? Report, string? Error)> CoverageAsync(string key, int? version, CancellationToken ct = default) =>
            Task.FromResult<(ContractCoverageReport?, string?)>((new(key, version ?? 2, ApiContractProtocol.Rest,
                Executed
                ? [new("operations-executed", "Operations executed", 1, 3, "3 operation(s) of children-api@v2", 2, "Execution Evidence (calls naming this contract version)"),
                   new("responses-valid", "Latest responses valid against the contract", 1, 1, "1 latest executed call(s)", 0, "Execution Evidence (calls naming this contract version)", "note")]
                : [new("operations-with-tests", "Operations with a stored test", 2, 3, "3 operation(s) of children-api@v2", 0, "Stored contract tests") { Group = CoverageGroup.Definition },
                   new("operations-executed", "Operations executed", 0, 3, "3 operation(s) of children-api@v2", 3, "Execution Evidence (calls naming this contract version)"),
                   new("assertions-passed", "Assertions passed (latest results)", 0, 0, "0 assertion(s) in 0 latest executed call(s)", 0, "Execution Evidence (calls naming this contract version)")],
                DateTimeOffset.UtcNow), null));
        public Task<(ContractRetention? Retention, string? Error)> RetentionAsync(string key, CancellationToken ct = default) =>
            Task.FromResult<(ContractRetention?, string?)>((new(key, ContractLifecycle.Active,
                [new(2, false, true, 0, 0, false, false, ["latest version"]), new(1, false, false, 0, 0, false, true, [])], false, "Archive by default."), null));
        public Task<string?> SetLifecycleAsync(string key, ContractLifecycle lifecycle, CancellationToken ct = default) { LifecycleSet = lifecycle; return Task.FromResult<string?>(null); }
        public Task<string?> SetHiddenAsync(string key, int version, bool hidden, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<string?> DeleteVersionAsync(string key, int version, string confirm, CancellationToken ct = default) { DeletedVersion = (version, confirm); return Task.FromResult<string?>(null); }
        public Task<string?> DeleteContractAsync(string key, string confirm, CancellationToken ct = default) => Task.FromResult<string?>("referenced");
        public List<ContractTestChain> Chains { get; } = [];
        public ContractChainSave? SavedChain { get; private set; }
        public ContractChainRunRequest? ChainRun { get; private set; }
        public Task<(IReadOnlyList<ContractTestChain>? Chains, string? Error)> ChainsAsync(CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<ContractTestChain>?, string?)>((Chains.ToList(), null));
        public Task<(ContractChainSaveResult? Result, string? Error)> SaveChainAsync(Guid? id, ContractChainSave save, CancellationToken ct = default)
        {
            SavedChain = save;
            if (id is { } existing && Chains.FirstOrDefault(c => c.Id == existing) is { } current)
            {
                Approved = save;
                Chains.Remove(current);
                var next = current with { Revision = current.Revision + 1, State = save.State };
                Chains.Add(next);
                return Task.FromResult<(ContractChainSaveResult?, string?)>((new(next, []), null));
            }
            if (save.Steps.Any(s => s.Inputs.Any(i => i.Output.Length == 0)))
                return Task.FromResult<(ContractChainSaveResult?, string?)>((new(null, ["read: step create provides no output ."]), "refused"));
            var chain = new ContractTestChain { Id = Guid.NewGuid(), Name = save.Name, Revision = 1, Steps = save.Steps };
            Chains.Add(chain);
            return Task.FromResult<(ContractChainSaveResult?, string?)>((new(chain, []), null));
        }
        public Task<string?> DeleteChainAsync(Guid id, CancellationToken ct = default) { Chains.RemoveAll(c => c.Id == id); return Task.FromResult<string?>(null); }
        public Task<(ContractTestRunResult? Result, string? Error)> RunChainAsync(Guid id, ContractChainRunRequest request, CancellationToken ct = default)
        {
            ChainRun = request;
            return Task.FromResult<(ContractTestRunResult?, string?)>((new(new(Run, ExecutionState.Running, "Run started: 2 call(s) will be sent.", []), []), null));
        }
        public Task<(ContractTestMigrationProposal? Proposal, string? Error)> MigrationAsync(Guid testId, CancellationToken ct = default) =>
            Task.FromResult<(ContractTestMigrationProposal?, string?)>((new(testId, 1, 2, Get.Test with { ContractVersion = 2, Revision = 3 }, ["Contract version: v1 → v2"],
                ["Applying creates a new revision bound to v2; earlier revisions and their executions stay bound to v1."]), null));
        public Task<(ContractTestSaveResult? Result, string? Error)> ApplyMigrationAsync(Guid testId, int expectedRevision, CancellationToken ct = default)
        {
            Migrated = (testId, expectedRevision);
            return Task.FromResult<(ContractTestSaveResult?, string?)>((new(true, false, Get.Test with { ContractVersion = 2, Revision = 3 }, "Saved as revision 3, bound to v2.", []), null));
        }
        public Task<(ContractTestSaveResult? Result, string? Error)> UpdateTestAsync(Guid testId, ContractTestEdit edit, CancellationToken ct = default)
        {
            Edits.Add(edit);
            return Task.FromResult<(ContractTestSaveResult?, string?)>(ConflictNext
                ? (new(false, true, Get.Test, "The test was changed elsewhere (now revision 3). Reload it and apply your change again.", []), "conflict")
                : (new(true, false, Get.Test with { Revision = edit.ExpectedRevision + 1, Name = edit.Name }, $"Saved as revision {edit.ExpectedRevision + 1}.", []), null));
        }
        public Task<(ContractTestDefinition? Test, string? Error)> DuplicateTestAsync(Guid testId, CancellationToken ct = default) =>
            Task.FromResult<(ContractTestDefinition?, string?)>((Get.Test with { Id = Guid.NewGuid(), Name = "Copy", Revision = 1 }, null));
        public Task<(IReadOnlyList<ContractTestRevisionInfo>? Revisions, string? Error)> RevisionsAsync(Guid testId, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<ContractTestRevisionInfo>?, string?)>(([new(2, DateTimeOffset.UtcNow, "Name assertion", "Edited", ContractTestReviewState.Reviewed, 1, null),
                new(1, DateTimeOffset.UtcNow, "Generated from v1.", "GET /children/{id} — succeeds with valid data", ContractTestReviewState.Draft, 1, null)], null));
        public Task<(ContractTestRevisionDiff? Diff, string? Error)> CompareRevisionsAsync(Guid testId, int from, int to, CancellationToken ct = default) =>
            Task.FromResult<(ContractTestRevisionDiff?, string?)>((new(testId, from, to, ["Name: GET /children/{id} — succeeds with valid data → Edited", "Assertion added: name JsonPath Equals $.name Testbarn"]), null));
        public Task<(ContractTestSaveResult? Result, string? Error)> RevertTestAsync(Guid testId, int revision, int expectedRevision, CancellationToken ct = default)
        {
            Reverted = (revision, expectedRevision);
            return Task.FromResult<(ContractTestSaveResult?, string?)>((new(true, false, Get.Test with { Revision = expectedRevision + 1 }, $"Saved as revision {expectedRevision + 1} with the content of revision {revision}.", []), null));
        }
        public Task<(ContractTestRunResult? Result, string? Error)> RunAsync(ContractTestRunRequest request, CancellationToken ct = default)
        {
            Ran = request;
            return Task.FromResult<(ContractTestRunResult?, string?)>((new(new(Run, ExecutionState.Running, "Run started: 1 call(s) will be sent, 0 blocked.", []), []), null));
        }
    }

    private readonly Api _api = new();
    private ReadinessReport? _engineReadiness;
    private readonly FrontendAnalysisContext _context = new()
    {
        ActiveProfile = new FrontendAnalysisProfile { Id = "local-synthetic", Name = "Local synthetic", EnvironmentType = FrontendEnvironmentType.Local }, TargetUrl = "http://localhost:5288/",
    };

    public ContractTestingPageTests()
    {
        Services.AddSingleton<IContractTestingApiService>(_api);
        var factory = new Mock<IFrontendAnalysisContextFactory>();
        factory.Setup(f => f.GetActiveContextAsync()).ReturnsAsync(() => _context);
        Services.AddSingleton(factory.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<BirkNext.Web.Pages.ContractTesting> Open(string query)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(BirkNext.Web.Services.ContractChecks.Link(query));
        var page = Render<BirkNext.Web.Pages.ContractTesting>(parameters => parameters
            .Add(component => component.ReadinessChanged, EventCallback.Factory.Create<ReadinessReport>(this, report => _engineReadiness = report)));
        page.WaitForAssertion(() => page.Find("[data-testid=ct-page]").GetAttribute("aria-busy").Should().Be("false"));
        return page;
    }

    [Fact]
    public void Import_by_URL_sends_the_URL_only_and_opens_the_imported_contract()
    {
        _api.HasContract = false;
        var page = Open("");
        page.Find("[data-testid=ct-contracts-empty]").TextContent.Should().Contain("No contracts yet");
        page.Find("[data-testid=ct-import-url-mode]").Change(true);
        page.Find("[data-testid=ct-import-url]").Input("http://localhost:5288/openapi.json");
        page.Find("[data-testid=ct-import-submit]").Click();
        page.WaitForAssertion(() => _api.Imported.Should().NotBeNull());
        _api.Imported!.Url.Should().Be("http://localhost:5288/openapi.json");
        _api.Imported.Content.Should().BeNull();
        Services.GetRequiredService<NavigationManager>().Uri.Should().Contain("contract=children-api").And.Contain("cview=operations");
    }

    /// <summary>CDT-DEF-1 (browser acceptance CT-03): typing a URL did not enable Import until the field lost focus (bound on change).</summary>
    [Fact]
    public void Typing_a_URL_enables_Import_without_leaving_the_field()
    {
        _api.HasContract = false;
        var page = Open("");
        page.Find("[data-testid=ct-import-url-mode]").Change(true);
        page.Find("[data-testid=ct-import-submit]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=ct-import-url]").Input("http://localhost:5288/openapi.json");
        page.Find("[data-testid=ct-import-submit]").HasAttribute("disabled").Should().BeFalse("the button reflects what is typed, not what was last committed on blur");
    }

    [Fact]
    public void A_contract_Source_Analysis_already_holds_is_imported_without_re_upload()
    {
        _api.HasContract = false;
        var page = Open("");
        page.Find("[data-testid=ct-import-source-mode]").Change(true);
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-source-contract]").Should().HaveCount(3));
        page.FindAll("[data-testid=ct-source-details-toggle]")[2].Click();
        page.Find("[data-testid=ct-source-import-state]").TextContent.Should().Contain("Up to date (schema@v1)");
        page.Find("[data-testid=ct-source-open-contract]").GetAttribute("href").Should().Contain("contract=schema");
        page.FindAll("[data-testid=ct-source-details-toggle]")[0].Click();
        page.Find("[data-testid=ct-source-import]").Click();
        page.WaitForAssertion(() => _api.SourceImport.Should().Be(new SourceContractImportRequest(Guid.Parse("11111111-1111-1111-1111-111111111111"), "openapi:api/children.yaml", null, null)));
        Services.GetRequiredService<NavigationManager>().Uri.Should().Contain("contract=children-api");
    }

    [Fact]
    public void The_operations_explorer_shows_identity_inputs_responses_and_security_and_generates_drafts()
    {
        var page = Open("?contract=children-api");
        page.FindAll("[data-testid=ct-op-row]").Select(r => r.GetAttribute("data-op")).Should().Equal("GET /children/{id}", "POST /children", "GET /admin/reports");
        var rows = page.FindAll("[data-testid=ct-op-row]");
        rows[0].TextContent.Should().Contain("id").And.Contain("path · integer · required").And.Contain("200 Child");
        rows[1].TextContent.Should().Contain("NewChild").And.Contain("application/json · required");
        rows[2].TextContent.Should().Contain("bearer (bearer)");
        page.Find("[data-testid=ct-version-source]").TextContent.Should().Contain("From URL");
        page.Find("[data-testid=ct-limitations]").TextContent.Should().Contain("subset reader");
        page.FindAll("[data-testid=ct-propose-op]")[1].Click();
        page.WaitForAssertion(() => _api.Log.Should().Contain("propose POST /children"));
        page.WaitForAssertion(() => page.Find("[data-testid=ct-message]").TextContent.Should().Contain("7 negative proposal(s)").And.Contain("Nothing was run"));
        page = Open("?contract=children-api");
        page.Find("[data-testid=ct-generate-all]").Click();
        page.WaitForAssertion(() => _api.Log.Should().Contain("generate 2 all"));
        Services.GetRequiredService<NavigationManager>().Uri.Should().Contain("cview=tests");
        _api.Ran.Should().BeNull("generating never runs anything");
    }

    [Fact]
    public void Generate_tests_also_generates_test_data_and_names_only_the_values_a_human_must_supply()
    {
        var page = Open("?contract=children-api");
        page.Find("[data-testid=ct-generate-all]").Click();
        page.WaitForAssertion(() => _api.Log.Should().ContainInOrder("generate 2 all", "data 2"));
        page = Open("?contract=children-api&cview=tests");
        page.Find("[data-testid=ct-generate-data]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=ct-data-report]"));
        page.Find("[data-testid=ct-message]").TextContent.Should().Contain("1 operation(s) bound automatically").And.Contain("1 need a value or a review");
        var ops = page.FindAll("[data-testid=ct-data-op]");
        ops.Should().HaveCount(2, "operations without inputs are not listed");
        ops[0].GetAttribute("data-state").Should().Be("Bound");
        ops[0].QuerySelector("details")!.HasAttribute("open").Should().BeFalse("bound data needs no attention");
        ops[1].QuerySelector("details")!.HasAttribute("open").Should().BeTrue("only what needs a human is expanded");
        ops[1].QuerySelector("[data-testid=ct-data-value]")!.GetAttribute("data-certainty").Should().Be("NeedsReview");
        ops[1].TextContent.Should().Contain("must identify an existing record");
        _api.Ran.Should().BeNull("generating never runs anything");
    }

    [Fact]
    public void Tests_show_readiness_with_missing_values_and_the_picker_pins_the_approved_version()
    {
        var page = Open($"?contract=children-api&cview=tests&test={GetTest}");
        _api.Environment.Should().BeEquivalentTo(new { EnvironmentId = "local-synthetic", TargetUrl = "http://localhost:5288/", EnvironmentType = "Local", ProfileId = "local-synthetic" });
        _api.Environment!.ContextFingerprint.Should().NotBeNullOrEmpty("the non-secret proxy identity lets the backend find an attended session");
        var row = page.FindAll("[data-testid=ct-test-row]").Single(r => r.GetAttribute("data-op") == "GET /children/{id}");
        row.QuerySelector("[data-testid=ct-readiness]")!.TextContent.Should().Be("Not ready");
        row.QuerySelector("[data-testid=ct-missing]")!.TextContent.Should().Be("Missing: id");
        row.QuerySelector("[data-testid=ct-impact]")!.TextContent.Should().Be("Potential impact in v2");
        page.Find("[data-testid=ct-impact-reasons]").TextContent.Should().Contain("Child.age");
        page.Find("[data-testid=ct-proposal]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=ct-proposal-diff]").TextContent.Should().Contain("Contract version: v1 → v2"));
        page.Find("[data-testid=ct-proposal-notes]").TextContent.Should().Contain("stay bound to v1");
        page.Find("[data-testid=ct-proposal-apply]").Click();
        page.WaitForAssertion(() => _api.Migrated.Should().Be((GetTest, 2)));

        var options = page.FindAll("[data-testid=ct-option]");
        options.Select(o => o.GetAttribute("data-alias")).Should().Equal("children-complete", "children-no-id", "children-draft");
        options[1].QuerySelector("[data-testid=ct-option-missing]")!.TextContent.Should().Be("Missing required: id");
        options[2].QuerySelector("[data-testid=ct-option-use]")!.HasAttribute("disabled").Should().BeTrue("an unapproved dataset cannot be pinned");
        options[0].QuerySelector("[data-testid=ct-option-use]")!.TextContent.Should().Be("Use children-complete@v1");

        options[0].QuerySelector("[data-testid=ct-option-use]")!.Click();
        page.WaitForAssertion(() => _api.Bound.Should().Be(new ContractTestBindRequest("children-complete", 1)));
        page.WaitForAssertion(() => page.Find("[data-testid=ct-binding]").TextContent.Should().Be("Pinned to children-complete@v1."));
        page.Find("[data-testid=ct-message]").TextContent.Should().Contain("Runs use exactly this version");
    }

    [Fact]
    public void Run_sends_only_the_selected_tests_with_the_confirmation_and_base_path_and_links_the_evidence()
    {
        _api.Bind = true;
        var page = Open("?contract=children-api&cview=tests");
        page.Find("[data-testid=ct-run]").HasAttribute("disabled").Should().BeTrue("nothing is selected");
        page.Find("[data-testid=ct-select-ready]").Change(true);
        page.Find("[data-testid=ct-base-path]").Input("/api");
        page.Find("[data-testid=ct-run]").Click();
        page.WaitForAssertion(() => _api.Ran.Should().NotBeNull());
        _api.Ran!.TestIds.Should().Equal(GetTest);
        _api.Ran.ConfirmMutatingCalls.Should().BeFalse("data-changing calls are confirmed only explicitly");
        _api.Ran.BasePath.Should().Be("/api");
        page.Find("[data-testid=ct-run-link]").GetAttribute("href").Should().Be($"execution-results?run={Run}");
        var last = page.FindAll("[data-testid=ct-test-row]").Single(r => r.GetAttribute("data-op") == "GET /children/{id}").QuerySelector("[data-testid=ct-last]")!;
        last.GetAttribute("href").Should().Be($"execution-results?run={Run}&call={Call}");
        last.TextContent.Should().Contain("Passed").And.Contain("HTTP 200");
    }

    [Fact]
    public void Run_options_send_the_rows_limit_stop_policy_and_re_sign_in_wait()
    {
        _api.Bind = true;
        var page = Open("?contract=children-api&cview=tests");
        page.Find("[data-testid=ct-select-ready]").Change(true);
        page.Find("[data-testid=ct-stop-on-failure]").Change(true);
        page.Find("[data-testid=ct-row-ids]").Input("r-001, r-007");
        page.Find("[data-testid=ct-max-executions]").Change("40");
        page.Find("[data-testid=ct-reauth-wait]").Change("120");
        page.Find("[data-testid=ct-run]").Click();
        page.WaitForAssertion(() => _api.Ran.Should().NotBeNull());
        _api.Ran!.StopOnFirstFailure.Should().BeTrue();
        _api.Ran.RowIds.Should().Equal("r-001", "r-007");
        _api.Ran.MaxExecutions.Should().Be(40);
        _api.Ran.ReauthenticationWaitSeconds.Should().Be(120);
    }

    [Fact]
    public void A_chain_is_built_from_tests_with_an_output_feeding_a_later_input_and_run_only_on_request()
    {
        _api.Bind = true;
        var page = Open("?contract=children-api&cview=chains");
        page.Find("[data-testid=ct-chains-empty]").Should().NotBeNull();
        _api.ChainRun.Should().BeNull("opening the view runs nothing");
        page.Find("[data-testid=ct-chain-new]").Click();
        page.Find("[data-testid=ct-chain-name]").Input("Create then read");
        page.Find("[data-testid=ct-step-id]").Input("create");
        page.Find("[data-testid=ct-step-test]").Change(PostTest.ToString());
        page.Find("[data-testid=ct-add-output]").Click();
        page.Find("[data-testid=ct-output-name]").Input("childId");
        page.Find("[data-testid=ct-output-path]").Input("$.id");
        page.Find("[data-testid=ct-output-type]").Change("Integer");
        page.Find("[data-testid=ct-add-step]").Click();
        page.FindAll("[data-testid=ct-step-id]")[1].Input("read");
        page.FindAll("[data-testid=ct-step-test]")[1].Change(GetTest.ToString());
        page.Find("[data-testid=ct-add-input]").Click();
        page.Find("[data-testid=ct-input-name]").Change("id");

        // Saving without choosing the output shows the backend's refusal, nothing is lost.
        page.Find("[data-testid=ct-chain-save]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=ct-chain-problems]").TextContent.Should().Contain("provides no output"));
        page.Find("[data-testid=ct-input-from]").Change("create.childId");
        page.Find("[data-testid=ct-chain-save]").Click();
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-chain-row]").Should().ContainSingle());
        var saved = _api.SavedChain!;
        saved.Steps.Select(s => (s.StepId, s.TestId)).Should().Equal(("create", PostTest), ("read", GetTest));
        saved.Steps[0].Extract.Should().Equal(new OutputExtraction("childId", OutputSource.JsonBody, "$.id", "Integer"));
        saved.Steps[1].Inputs.Should().Equal(new ContractChainInput("id", "create", "childId"));

        page.Find("[data-testid=ct-chain-confirm]").Change(true);
        page.Find("[data-testid=ct-chain-run]").Click();
        page.WaitForAssertion(() => _api.ChainRun.Should().NotBeNull());
        _api.ChainRun!.ConfirmMutatingCalls.Should().BeTrue();
        page.Find("[data-testid=ct-run-link]").GetAttribute("href").Should().Be($"execution-results?run={Run}");
    }

    [Fact]
    public void A_contracts_Chains_view_lists_only_chains_that_use_its_tests()
    {
        // 2026-12-14 (full run): an approved composite E2E chain of other contracts was listed first on this contract's Chains view.
        _api.Bind = true;
        _api.Chains.Add(new ContractTestChain { Id = Guid.NewGuid(), Name = "Composite E2E · other contracts", Revision = 1, State = ContractChainState.Approved,
            Steps = [new() { StepId = "elsewhere", TestId = Guid.NewGuid() }] });
        _api.Chains.Add(new ContractTestChain { Id = Guid.NewGuid(), Name = "Read with another contract", Revision = 1, State = ContractChainState.Draft,
            Steps = [new() { StepId = "elsewhere", TestId = Guid.NewGuid() }, new() { StepId = "read", TestId = GetTest }] });
        var page = Open("?contract=children-api&cview=chains");
        var row = page.Find("[data-testid=ct-chain-row]");
        page.FindAll("[data-testid=ct-chain-row]").Should().ContainSingle("a chain only of other contracts is not this contract's");
        row.GetAttribute("data-state").Should().Be("Draft");
        row.TextContent.Should().Contain("Read with another contract");
        row.QuerySelector("[data-testid=ct-chain-readiness]")!.TextContent.Should().Contain("1 step(s) from another contract");
    }

    [Fact]
    public void The_attended_session_shows_its_generation_and_expiry_and_can_be_ended_without_showing_a_credential()
    {
        var proxy = new Mock<ILocalHttpsProxyApiService>();
        var expires = DateTimeOffset.UtcNow.AddMinutes(9);
        proxy.Setup(p => p.AttendedSessionAsync(It.IsAny<BirkNext.LocalHttpsProxy.LocalHttpsProxySessionRequest>()))
            .ReturnsAsync(new BirkNext.LocalHttpsProxy.AttendedSessionView(true, "api.synthetic.test", DateTimeOffset.UtcNow, expires, 2, "0a1b2c3d4e5f", "Attended session active (generation 2)."));
        proxy.Setup(p => p.EndAttendedSessionAsync(It.IsAny<BirkNext.LocalHttpsProxy.LocalHttpsProxySessionRequest>()))
            .ReturnsAsync(new BirkNext.LocalHttpsProxy.AttendedSessionView(false, null, null, null, 0, null, "The attended session was ended."));
        Services.AddSingleton(proxy.Object);
        var page = Open("?contract=children-api&cview=tests");
        page.Find("[data-testid=ct-attended]").GetAttribute("data-active").Should().Be("true");
        page.Find("[data-testid=ct-attended-status]").TextContent.Should().Contain("generation 2").And.Contain(expires.ToLocalTime().ToString("HH:mm:ss"));
        page.Find("[data-testid=ct-attended-end]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=ct-attended]").GetAttribute("data-active").Should().Be("false"));
        proxy.Verify(p => p.EndAttendedSessionAsync(It.Is<BirkNext.LocalHttpsProxy.LocalHttpsProxySessionRequest>(r => r.ProfileId.Length > 0 && r.ContextFingerprint.Length > 0)), Times.Once);
    }

    [Fact]
    public void Without_a_Target_Environment_tests_can_be_prepared_but_not_run()
    {
        _context.ActiveProfile = new FrontendAnalysisProfile();
        _api.Bind = true;
        var page = Open("?contract=children-api&cview=tests");
        page.Find("[data-testid=ct-env-missing]").TextContent.Should().Contain("select a Target Environment");
        page.Find("[data-testid=ct-select-ready]").Change(true);
        page.Find("[data-testid=ct-run]").HasAttribute("disabled").Should().BeTrue();
        _api.Environment.Should().BeNull();
    }

    [Fact]
    public void A_GraphQL_contract_shows_root_fields_result_types_and_the_query_document_with_variables()
    {
        _api.GraphQl = true;
        var page = Open("?contract=children-graphql");
        page.Find("[data-testid=ct-contract-link]").ParentElement!.TextContent.Should().Contain("GraphQL · v1");
        var rows = page.FindAll("[data-testid=ct-op-row]");
        rows.Select(r => r.GetAttribute("data-op")).Should().Equal("query child", "mutation createChild");
        rows[0].TextContent.Should().Contain("id").And.Contain("argument · ID! · required").And.Contain("returns Child");
        page = Open($"?contract=children-graphql&cview=tests&test={GqlTestId}");
        page.Find("[data-testid=ct-test-row]").TextContent.Should().Contain("changes data", "a mutation needs the data-changing confirmation");
        page.Find("[data-testid=ct-template]").TextContent.Should().Contain("mutation CreateChild($input: NewChildInput!)").And.Contain("variables {\"input\":{\"name\":\"{{dataset.name}}\"}}");
    }

    private Guid GqlTestId => _api.TestsAsync("children-graphql", null).Result.Tests![0].Test.Id;

    [Fact]
    public void The_endpoint_panel_binds_a_server_path_and_authentication_and_saves_an_unattended_secret_write_only()
    {
        var page = Open("?contract=children-api");
        page.Find("[data-testid=cep-proposal]").TextContent.Should().Be("/v1");
        page.Find("[data-testid=cep-proposal]").Click();
        page.Find("[data-testid=cep-auth]").Change(ExecutionAuthenticationKind.ClientCredentials.ToString());
        page.Find("[data-testid=cep-save]").Click();
        page.WaitForAssertion(() => _api.Bindings.Should().ContainSingle().Which.Should().Be(new ContractEndpointBindingSave("local-synthetic", "/v1", null, ExecutionAuthenticationKind.ClientCredentials)));
        page.Find("[data-testid=cep-credential-state]").TextContent.Should().Be("None configured.");
        page.Find("[data-testid=cep-token-url]").Input("http://localhost:5288/oauth/token");
        page.Find("[data-testid=cep-client-id]").Input("synthetic-client");
        page.Find("[data-testid=cep-secret]").Input("synthetic-secret-value");
        page.Find("[data-testid=cep-credential-save]").Click();
        page.WaitForAssertion(() => _api.Credentials.Should().ContainSingle());
        _api.Credentials[0].Secret.Should().Be("synthetic-secret-value");
        page.WaitForAssertion(() => page.Find("[data-testid=cep-credential-state]").TextContent.Should().Contain("api-credential:local-synthetic:ClientCredentials:v1").And.Contain("encrypted"));
        page.Find("[data-testid=cep-secret]").GetAttribute("value").Should().BeNullOrEmpty("the secret is write-only and cleared after saving");
        page.Markup.Should().NotContain("synthetic-secret-value");
    }

    [Fact]
    public void Editing_saves_a_new_revision_with_assertions_and_shows_conflicts_history_compare_and_revert()
    {
        var page = Open($"?contract=children-api&cview=tests&test={GetTest}");
        page.Find("[data-testid=ct-review-state]").TextContent.Should().Be("Draft · r2");
        page.Find("[data-testid=cte-edit]").Click();
        page.Find("[data-testid=cte-name]").Input("Child 7 is Testbarn");
        page.Find("[data-testid=cte-assertion-add]").Click();
        var rows = page.FindAll("[data-testid=cte-assertion]");
        rows.Should().HaveCount(2);
        rows[1].QuerySelector("[data-testid=cte-assertion-kind]")!.Change(AssertionKind.BodyText.ToString());
        page.FindAll("[data-testid=cte-assertion]")[1].QuerySelector("[data-testid=cte-assertion-operator]")!.Change(AssertionOperator.Contains.ToString());
        page.FindAll("[data-testid=cte-assertion]")[1].QuerySelector("[data-testid=cte-assertion-expected]")!.Input("Testbarn");
        page.Find("[data-testid=cte-note]").Input("Body check");
        page.Find("[data-testid=cte-save]").TextContent.Should().Be("Save as revision 3");
        page.Find("[data-testid=cte-save]").Click();
        page.WaitForAssertion(() => _api.Edits.Should().ContainSingle());
        var edit = _api.Edits[0];
        edit.ExpectedRevision.Should().Be(2, "optimistic concurrency on the revision the editor started from");
        edit.Name.Should().Be("Child 7 is Testbarn");
        edit.ChangeNote.Should().Be("Body check");
        edit.Template.Assertions.Should().Contain(a => a.Kind == AssertionKind.BodyText && a.Operator == AssertionOperator.Contains && a.Expected == "Testbarn");

        _api.ConflictNext = true;
        page.Find("[data-testid=cte-edit]").Click();
        page.Find("[data-testid=cte-save]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=cte-error]").TextContent.Should().Contain("changed elsewhere"));

        page.Find("[data-testid=cte-history]").Click();
        page.WaitForAssertion(() => page.FindAll("[data-testid=cte-revision]").Should().HaveCount(2));
        page.Find("[data-testid=cte-compare]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=cte-diff]").TextContent.Should().Contain("Assertion added: name JsonPath"));
        page.Find("[data-testid=cte-revert]").Click();
        page.WaitForAssertion(() => _api.Reverted.Should().Be((1, 2)));
        _api.Ran.Should().BeNull("editing never runs anything");
    }

    [Fact]
    public void Changes_compare_versions_and_rank_the_impact_on_tests()
    {
        var page = Open("?contract=children-api&cview=changes");
        _api.Log.Should().Contain("diff 1 2");
        page.FindAll("[data-testid=ct-change-row]").Select(r => r.GetAttribute("data-class")).Should().Equal("OperationRemoved", "ParameterAddedRequired");
        page.FindAll("[data-testid=ct-change-row]")[1].TextContent.Should().Contain("Required parameter added").And.Contain("Potentially breaking");
        page.FindAll("[data-testid=ct-impact-row]").Select(r => r.GetAttribute("data-level")).Should().Equal("Definite", "Potential");
    }

    [Fact]
    public void Only_the_selected_view_tab_is_in_the_tab_order_under_a_Norwegian_culture()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("nb-NO").Clone();
        culture.NumberFormat.NegativeSign = "−";
        var (current, defaultCulture) = (CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture);
        try
        {
            CultureInfo.CurrentCulture = culture; CultureInfo.DefaultThreadCurrentCulture = culture;
            var page = Open("?contract=children-api&cview=tests");
            page.FindAll("[role=tab]").Select(t => t.GetAttribute("tabindex")).Should().Equal("-1", "0", "-1", "-1", "-1", "-1");
        }
        finally { CultureInfo.CurrentCulture = current; CultureInfo.DefaultThreadCurrentCulture = defaultCulture; }
    }

    [Fact]
    public void Coverage_shows_numerator_denominator_scope_and_not_assessed_per_metric()
    {
        var page = Open("?contract=children-api&cview=coverage");
        var rows = page.FindAll("[data-testid=ct-coverage-row]");
        rows.Select(r => r.GetAttribute("data-metric")).Should().Equal("operations-executed", "responses-valid");
        rows[0].QuerySelector("[data-testid=ct-coverage-value]")!.TextContent.Should().Be("1 / 3 (33%)");
        rows[0].TextContent.Should().Contain("3 operation(s) of children-api@v2").And.Contain("Execution Evidence");
        page.Find("[data-testid=ct-coverage]").TextContent.Should().Contain("never counted as covered");
    }

    [Fact]
    public void Lifecycle_archives_and_deletes_only_an_unreferenced_version_after_typing_the_key()
    {
        var page = Open("?contract=children-api&cview=lifecycle");
        page.FindAll("[data-testid=ct-retention-row]").Select(r => r.GetAttribute("data-deletable")).Should().Equal("false", "true");
        page.Find("[data-testid=ct-retention-row][data-version='2']").TextContent.Should().Contain("latest version");
        page.FindAll("[data-testid=ct-delete-version]").Should().HaveCount(1, "only the unreferenced version offers deletion");
        page.Find("[data-testid=ct-delete-contract-refused]").TextContent.Should().Contain("only be archived");

        page.Find("[data-testid=ct-lifecycle-archived]").Click();
        page.WaitForAssertion(() => _api.LifecycleSet.Should().Be(ContractLifecycle.Archived));

        page = Open("?contract=children-api&cview=lifecycle");
        page.Find("[data-testid=ct-delete-version]").Click();
        page.Find("[data-testid=ct-confirm-delete]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=ct-confirm-key]").Input("children");
        page.Find("[data-testid=ct-confirm-delete]").HasAttribute("disabled").Should().BeTrue("a partial key does not confirm");
        page.Find("[data-testid=ct-confirm-key]").Input("children-api");
        page.Find("[data-testid=ct-confirm-delete]").Click();
        page.WaitForAssertion(() => _api.DeletedVersion.Should().Be((1, "children-api")));
    }

    [Fact]
    public void Source_Analysis_is_the_default_import_source_grouped_by_module_with_the_registry_state()
    {
        _api.HasContract = false;
        var page = Open("");
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-source-contract]").Should().HaveCount(3, "no click needed: Source Analysis is the default"));
        page.FindAll("[data-testid=ct-source-group]").Select(g => g.GetAttribute("data-module")).Should().Equal("api", "(root)");
        page.Find("[data-testid=ct-source-summary]").TextContent.Should().Contain("1 new").And.Contain("1 changed").And.Contain("1 up to date");
        var states = page.FindAll("[data-testid=ct-source-state-pill]").Select(p => p.TextContent).ToList();
        states.Should().Equal("New", "Changed → v2 of schools-api", "Up to date (schema@v1)");
        page.FindAll("[data-testid=ct-source-select]").Should().HaveCount(2, "only new and changed contracts can be selected");

        page.Find("[data-testid=ct-source-search]").Input("schools");
        page.FindAll("[data-testid=ct-source-contract]").Select(r => r.GetAttribute("data-file")).Should().Equal("api/schools.yaml");
        page.Find("[data-testid=ct-source-search]").Input("");
        page.Find("[data-testid=ct-source-state]").Change("UpToDate");
        page.FindAll("[data-testid=ct-source-contract]").Select(r => r.GetAttribute("data-file")).Should().Equal("schema.graphql");
    }

    [Fact]
    public void Import_and_generate_sends_the_selected_contracts_with_generation_and_reports_tests_and_data_per_contract()
    {
        _api.HasContract = false;
        var page = Open("");
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-source-group-select]").Should().NotBeEmpty());
        page.Find("[data-testid=ct-bulk-import]").HasAttribute("disabled").Should().BeTrue("nothing is selected");
        page.Find("[data-testid=ct-source-group-select]").Change(true);
        page.Find("[data-testid=ct-bulk-import]").TextContent.Should().Be("Import selected (2)");
        page.Find("[data-testid=ct-bulk-import]").Click();
        _api.Bulk.Should().BeNull("the preview comes first; nothing is written yet");
        page.Find("[data-testid=ct-preview-counts]").TextContent.Should().Contain("1 new").And.Contain("1 changed");
        page.FindAll("[data-testid=ct-bulk-generate]").Should().BeEmpty("no remembered 'generate right away' checkbox");
        page.Find("[data-testid=ct-import-generate]").Click();
        page.WaitForAssertion(() => _api.Bulk.Should().NotBeNull());
        _api.Bulk!.Items.Select(i => i.SourceContractId).Should().Equal("openapi:api/children.yaml", "openapi:api/schools.yaml");
        _api.Bulk.GenerateTests.Should().BeTrue("the tester chose Import and generate");
        _api.Bulk.GenerateTestData.Should().BeTrue();
        _api.Bulk.EnvironmentId.Should().Be("local-synthetic");
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-bulk-row]").Select(r => r.GetAttribute("data-outcome")).Should().Equal("Imported", "NewVersion"));
        page.FindAll("[data-testid=ct-bulk-row]")[0].TextContent.Should().Contain("6 new").And.Contain("2 bound").And.Contain("1 review");
        page.Find("[data-testid=ct-message]").TextContent.Should().Contain("2 contract(s) imported or updated").And.Contain("7 test(s) generated").And.Contain("Nothing was sent");
        _api.Ran.Should().BeNull("importing never runs anything");
    }

    [Fact]
    public void Selecting_ready_tests_leaves_data_changing_tests_out_until_the_confirmation_is_ticked()
    {
        _api.Bind = true; _api.PostReady = true;
        var page = Open("?contract=children-api&cview=tests");
        page.Find("[data-testid=ct-count-ready]").TextContent.Should().Be("2");
        page.Find("[data-testid=ct-select-ready]").Change(true);
        page.Find("[data-testid=ct-run]").TextContent.Should().Be("Run selected (1)", "POST /children changes data");
        page.Find("[data-testid=ct-confirm-mutating]").Change(true);
        page.Find("[data-testid=ct-select-ready]").Change(true);
        page.Find("[data-testid=ct-run]").TextContent.Should().Be("Run selected (2)");
        page.Find("[data-testid=ct-test-filter]").Change("mutating");
        page.FindAll("[data-testid=ct-test-row]").Select(r => r.GetAttribute("data-op")).Should().Equal("POST /children");
    }

    [Fact]
    public void Tests_name_what_stops_them_from_running_grouped_by_area()
    {
        var page = Open("?contract=children-api&cview=tests");
        page.WaitForAssertion(() => _engineReadiness?.Evaluation.Facts.Any(fact => fact.Label == "Select contract tests to run").Should().BeTrue());
        _engineReadiness!.Evaluation.State.Should().Be(BirkNext.Readiness.ReadinessState.NotReady);
        page.FindAll("[data-testid=ct-test-row]").Single(row => row.GetAttribute("data-op")!.StartsWith("GET", StringComparison.Ordinal))
            .QuerySelector("[data-testid=ct-test-select]")!.Change(true);
        page.WaitForAssertion(() => _engineReadiness!.Evaluation.Blockers.Any(fact => fact.Label == "Test Data" && fact.Detail!.Contains("Select a dataset that provides id", StringComparison.Ordinal)).Should().BeTrue());
        page.Find("[data-testid=ct-test-search]").Input("POST");
        page.FindAll("[data-testid=ct-test-row]").Should().ContainSingle().Which.GetAttribute("data-op").Should().Be("POST /children");
    }

    [Fact]
    public void Operations_mark_data_changing_calls_and_show_test_data_state()
    {
        _api.Bind = true;
        var page = Open("?contract=children-api");
        var rows = page.FindAll("[data-testid=ct-op-row]");
        rows[0].QuerySelector("[data-testid=ct-op-mutating]").Should().BeNull();
        rows[1].QuerySelector("[data-testid=ct-op-mutating]")!.TextContent.Should().Be("changes data");
        rows[0].GetAttribute("data-data").Should().Be("ok");
        rows[0].QuerySelector("[data-testid=ct-op-data]")!.TextContent.Should().Contain("bound · children-complete");
        rows[1].GetAttribute("data-data").Should().Be("missing");
        rows[2].GetAttribute("data-data").Should().Be("none");
        rows[1].QuerySelector("[data-testid=ct-op-select]")!.Change(true);
        page.Find("[data-testid=ct-generate-selected]").Click();
        page.WaitForAssertion(() => _api.Log.Should().Contain("generate 2 POST /children"));
    }

    [Fact]
    public void Coverage_separates_definition_from_execution_and_shows_not_assessed_instead_of_zero()
    {
        _api.Executed = false;
        var page = Open("?contract=children-api&cview=coverage");
        page.FindAll("[data-testid=ct-coverage-group]").Select(g => g.GetAttribute("data-group")).Should().Equal("Definition", "Execution");
        var rows = page.FindAll("[data-testid=ct-coverage-row]");
        rows[0].QuerySelector("[data-testid=ct-coverage-value]")!.TextContent.Should().Be("2 / 3 (67%)", "definition coverage rises when tests are created");
        rows[1].QuerySelector("[data-testid=ct-coverage-value]")!.TextContent.Should().Be("NOT ASSESSED", "nothing was executed");
        rows[2].QuerySelector("[data-testid=ct-coverage-value]")!.TextContent.Should().Be("NOT ASSESSED", "0/0 is not 0 %");
        page.Find("[data-testid=ct-coverage]").TextContent.Should().NotContain("0 / 0");
    }

    [Fact]
    public void A_source_backed_contract_hands_off_to_the_integration_suite_generator_with_its_snapshot_and_module()
    {
        _api.SourceBacked = true;
        var page = Open("?contract=children-api");
        page.Find("[data-testid=ct-suite-handoff]").GetAttribute("href").Should().Be("integration-suites?snapshot=33333333-3333-3333-3333-333333333333&scope=api&modules=Children");
        page.Find("[data-testid=ct-validation-depth]").TextContent.Should().Be("Structural validation");
        _api.SourceBacked = false;
        Open("?contract=children-api").Find("[data-testid=ct-suite-handoff]").GetAttribute("href").Should().Be("integration-suites");
    }

    [Fact]
    public void Changes_summarise_breaking_changes_and_can_show_only_those()
    {
        var page = Open("?contract=children-api&cview=changes");
        page.Find("[data-testid=ct-breaking-count]").TextContent.Should().Be("2");
        page.FindAll("[data-testid=ct-breaking-only]").Should().BeEmpty("every change is potentially breaking, so the filter would change nothing");
    }

    [Fact]
    public void The_project_selector_scopes_contracts_and_the_workspace_modes_keep_the_project()
    {
        _api.Projects = true;
        var page = Open("?project=m2lb");
        page.Find("[data-testid=ct-project]").GetAttribute("value").Should().Be("m2lb");
        _api.ProjectQueries.Should().Contain("m2lb", "contracts are listed for the selected project only");
        page.Find("[data-testid=ct-mode-coverage]").GetAttribute("href").Should().Be("api-quality-review?view=contracts&mode=coverage&project=m2lb");
        page.Find("[data-testid=ct-mode-import]").GetAttribute("aria-current").Should().Be("page");
        page.Find("[data-testid=ct-contract-link]").GetAttribute("href").Should().Contain("project=m2lb");
    }

    [Fact]
    public void A_possibly_moved_contract_is_not_selectable_for_bulk_import_and_a_person_decides_with_the_evidence()
    {
        _api.HasContract = false; _api.ReviewCandidate = true;
        var page = Open("");
        page.WaitForAssertion(() => page.Find("[data-testid=ct-identity-review]"));
        var row = page.FindAll("[data-testid=ct-source-contract]").Single(r => r.GetAttribute("data-state") == "NeedsReview");
        row.QuerySelector("[data-testid=ct-source-select]").Should().BeNull("never imported in bulk without a decision");
        row.QuerySelector("[data-testid=ct-source-state-pill]")!.TextContent.Should().Be("Possibly moved and changed: review");
        row.QuerySelector("[data-testid=ct-identity-candidate]")!.TextContent.Should().Contain("4/5 operations shared").And.Contain("same project (m2lb)");
        row.QuerySelector("[data-testid=ct-identity-confirm]")!.Click();
        page.WaitForAssertion(() => _api.Decision.Should().Be(new ContractIdentityDecisionRequest(Guid.Parse("11111111-1111-1111-1111-111111111111"), "openapi:ChildrenService/openapi.yaml", "children-api", true)));
        page.Find("[data-testid=ct-message]").TextContent.Should().Contain("decision was recorded");
    }

    [Fact]
    public void Configure_environment_previews_applies_only_approved_rows_after_the_environment_is_confirmed()
    {
        _api.Projects = true;
        var page = Open("?mode=configure&project=m2lb");
        page.Find("[data-testid=ct-configure-select]").Change(true);
        page.Find("[data-testid=ct-configure-auth]").Change(ExecutionAuthenticationKind.ClientCredentials.ToString());
        page.Find("[data-testid=ct-configure-preview]").Click();
        page.WaitForAssertion(() => _api.Previewed.Should().NotBeNull());
        _api.Previewed!.Should().Match<BulkBindingRequest>(r => r.ProjectKey == "m2lb" && r.Authentication == ExecutionAuthenticationKind.ClientCredentials && r.ContractKeys.SequenceEqual(new[] { "children-api" })
            && r.Environment.EnvironmentId == "local-synthetic");
        var rows = page.FindAll("[data-testid=ct-configure-row]");
        rows.Select(r => r.GetAttribute("data-status")).Should().Equal("Applicable", "NeedsReview", "Blocked");
        rows[2].QuerySelector("[data-testid=ct-configure-apply-row]").Should().BeNull("a blocked row cannot be applied");
        page.Find("[data-testid=ct-configure-apply]").HasAttribute("disabled").Should().BeTrue("the environment must be confirmed first");
        page.Find("[data-testid=ct-configure-preview-table]").TextContent.Should().Contain("audience");
        page.FindAll("[data-testid=ct-configure-apply-row]")[1].Change(true);
        page.Find("[data-testid=ct-configure-confirm-env]").Change(true);
        page.Find("[data-testid=ct-configure-apply]").Click();
        page.WaitForAssertion(() => _api.Applied.Should().NotBeNull());
        _api.Applied!.ConfirmEnvironment.Should().BeTrue();
        _api.Applied.Items.Select(i => (i.Key, i.ConfirmOverwrite)).Should().Equal(("children-api", false), ("schools-api", false));
        page.Find("[data-testid=ct-message]").TextContent.Should().Contain("Nothing was sent");
        _api.Ran.Should().BeNull();
    }

    /// <summary>D5 (2026-12-12, ToolTabsStandInTests): the note about contracts imported by file or URL (they belong to no project) never showed —
    /// it counted the project's own list, which never holds them. It is counted from the full list, with or without a chosen project.</summary>
    [Theory]
    [InlineData("?mode=configure&project=m2lb")]
    [InlineData("?mode=configure")]
    public void Configure_environment_names_contracts_that_belong_to_no_project(string query)
    {
        _api.Projects = true;
        var page = Open(query);
        page.WaitForAssertion(() => page.Find("[data-testid=ct-configure-unscoped]").TextContent.Should().StartWith("1 contract(s) imported from a file or URL are not listed"));
    }

    [Fact]
    public void Configure_environment_without_a_Target_Environment_explains_instead_of_offering_a_form()
    {
        _context.ActiveProfile = new FrontendAnalysisProfile();
        var page = Open("?mode=configure");
        page.Find("[data-testid=ct-configure-noenv]").TextContent.Should().Contain("Target Environment");
        page.FindAll("[data-testid=ct-configure-preview]").Should().BeEmpty();
    }

    [Fact]
    public void Project_coverage_shows_exact_totals_not_assessed_execution_module_groups_history_and_filters()
    {
        _api.Projects = true;
        var page = Open("?mode=coverage&project=m2lb");
        string Kpi(string id) => page.Find($"[data-testid=ct-pcov-kpi][data-metric='{id}'] [data-testid=ct-pcov-value]").TextContent;
        Kpi("operations-with-tests").Should().Be("4 / 6");
        Kpi("operations-executed").Should().Be("NOT ASSESSED");
        Kpi("operations-verified").Should().Be("NOT ASSESSED");
        page.FindAll("[data-testid=ct-pcov-module-group]").Select(g => g.GetAttribute("data-module")).Should().Equal("Children", "Schools");
        page.Find("[data-testid=ct-pcov-contract][data-key='children-api'] [data-testid=ct-pcov-history]").TextContent.Should().Contain("v1 executed 2/3");
        page.Find("[data-testid=ct-pcov-contract][data-key='children-api'] [data-testid=ct-pcov-open]").GetAttribute("href").Should().Contain("contract=children-api").And.Contain("cview=coverage");
        page.Find("[data-testid=ct-pcov-filter]").Change("missing-tests");
        page.FindAll("[data-testid=ct-pcov-contract]").Select(c => c.GetAttribute("data-key")).Should().Equal("schools-api");

        _api.Executed2 = true;
        page = Open("?mode=coverage&project=m2lb");
        page.Find("[data-testid=ct-pcov-kpi][data-metric='operations-executed'] [data-testid=ct-pcov-value]").TextContent.Should().Be("1 / 6");
    }

    [Fact]
    public void Chain_suggestions_are_accepted_as_drafts_that_cannot_run_until_approved()
    {
        _api.Bind = true;
        var page = Open("?contract=children-api&cview=chains");
        page.Find("[data-testid=ct-chain-suggest]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=ct-suggestion]"));
        page.Find("[data-testid=ct-suggestion]").TextContent.Should().Contain("High confidence").And.Contain("changes data").And.Contain("provides id ($.id)");
        page.Find("[data-testid=ct-suggestion-accept]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=ct-chain-draft]"));
        _api.AcceptedSuggestion.Should().Be("sugg-1");
        page.Find("[data-testid=ct-suggestion-accepted]").Should().NotBeNull();
        page.Find("[data-testid=ct-chain-run]").HasAttribute("disabled").Should().BeTrue("a draft never runs");
        page.Find("[data-testid=ct-chain-approve]").Click();
        page.WaitForAssertion(() => _api.Approved.Should().NotBeNull());
        _api.Approved!.State.Should().Be(ContractChainState.Approved);
        _api.Approved.SuggestionId.Should().Be("sugg-1");
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-chain-draft]").Should().BeEmpty());
        _api.ChainRun.Should().BeNull("nothing ran");
    }

    /// <summary>Acceptance CTH-D1: a legacy version with a short fingerprint crashed the contract header (substring out of range).</summary>
    [Fact]
    public void A_legacy_version_with_a_short_fingerprint_renders_and_shows_the_identity_review_banner()
    {
        _api.LegacySha = true; _api.Projects = true;
        var page = Open("?contract=children-api");
        page.Find("[data-testid=ct-detail]").TextContent.Should().Contain("#legacy");
        page.Find("[data-testid=ct-identity-banner]").TextContent.Should().Contain("Identity needs review");
        page.FindAll("[data-testid=ct-assign-project] option").Select(o => o.GetAttribute("value")).Should().Contain(["m2lb", "m2lb-language"]);
    }

    // ── Import redesign (2026-11-18): import only by default, explicit generation, preview, filters, details, deep links ──────────────

    [Fact]
    public void Importing_never_generates_tests_unless_asked_and_generation_is_a_separate_explicit_step()
    {
        _api.HasContract = false;
        var page = Open("");
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-source-group-select]").Should().NotBeEmpty());
        page.Find("[data-testid=ct-source-group-select]").Change(true);
        page.Find("[data-testid=ct-bulk-import]").Click();
        page.Find("[data-testid=ct-import-only]").TextContent.Should().Be("Import 2 contracts");
        page.Find("[data-testid=ct-import-only]").Click();
        page.WaitForAssertion(() => _api.BulkCalls.Should().ContainSingle());
        _api.BulkCalls[0].GenerateTests.Should().BeFalse("Import only is the default action");
        _api.BulkCalls[0].GenerateTestData.Should().BeFalse();
        page.Find("[data-testid=ct-message]").TextContent.Should().Contain("No tests were generated");
        page.Find("[data-testid=ct-generate-next]").TextContent.Should().Contain("2 contracts imported without tests");

        page.Find("[data-testid=ct-generate-imported]").Click();
        page.WaitForAssertion(() => _api.BulkCalls.Should().HaveCount(2));
        _api.BulkCalls[1].GenerateTests.Should().BeTrue();
        _api.BulkCalls[1].Items.Select(i => i.SourceContractId).Should().Equal("openapi:api/children.yaml", "openapi:api/schools.yaml");
        page.FindAll("[data-testid=ct-generate-next]").Should().BeEmpty();
        _api.Ran.Should().BeNull("neither importing nor generating runs a test");
        new SourceContractBulkImportRequest().GenerateTests.Should().BeFalse("an omitted field never generates");
    }

    [Fact]
    public void Protocol_and_state_filters_keep_the_selection_and_count_what_they_hide()
    {
        _api.HasContract = false;
        var page = Open("");
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-source-contract]").Should().HaveCount(3));
        page.Find("[data-testid=ct-sum-files]").TextContent.Should().Contain("3");
        page.Find("[data-testid=ct-sum-rest]").TextContent.Should().Contain("2");
        page.Find("[data-testid=ct-sum-graphql]").TextContent.Should().Contain("1");
        page.Find("[data-testid=ct-sum-imported]").TextContent.Should().Contain("1");
        page.Find("[data-testid=ct-source-select]").Change(true);
        page.Find("[data-testid=ct-source-protocol] [data-key=graphql]").Click();
        page.FindAll("[data-testid=ct-source-contract]").Select(r => r.GetAttribute("data-file")).Should().Equal("schema.graphql");
        page.Find("[data-testid=ct-source-selected]").TextContent.Should().Contain("1 selected").And.Contain("1 hidden by filters");
        page.Find("[data-testid=ct-source-protocol] [data-key=rest]").Click();
        page.FindAll("[data-testid=ct-source-contract]").Should().HaveCount(2);
        page.Find("[data-testid=ct-source-state]").Change("UpToDate");
        page.FindAll("[data-testid=ct-source-contract]").Should().BeEmpty("the only imported file is GraphQL");
        page.Find("[data-testid=ct-source-protocol] [data-key=all]").Click();
        page.FindAll("[data-testid=ct-source-contract]").Select(r => r.GetAttribute("data-file")).Should().Equal("schema.graphql");
        page.Find("[data-testid=ct-source-search]").Input("");
        page.Find("[data-testid=ct-source-selected]").TextContent.Should().Contain("1 selected");
    }

    [Fact]
    public void A_deep_link_opens_the_exact_source_file_with_its_operations_and_an_unknown_file_says_so()
    {
        _api.HasContract = false;
        var page = Open("?mode=import&snapshot=11111111-1111-1111-1111-111111111111&file=api%2Fschools.yaml&operation=GET%20%2Fschools");
        page.WaitForAssertion(() => page.Find("[data-testid=ct-source-detail]").Should().NotBeNull());
        page.Find("[data-testid=ct-source-contract].is-open").GetAttribute("data-file").Should().Be("api/schools.yaml");
        page.Find("[data-testid=ct-source-import-state]").TextContent.Should().Contain("Changed → v2 of schools-api");

        var missing = Open("?mode=import&snapshot=11111111-1111-1111-1111-111111111111&file=nowhere.yaml");
        missing.WaitForAssertion(() => missing.Find("[data-testid=ct-message]").TextContent.Should().Contain("nowhere.yaml").And.Contain("not in the current analysis baseline"));
        missing.FindAll("[data-testid=ct-source-detail]").Should().BeEmpty("nothing is matched by name");
    }

    /// <summary>2026-12-06: Contract Testing is the one place to choose the stored contract version each API Quality Review service uses
    /// (?mode=review, the link from API Quality Review → Stored contract versions). The choice is what API Quality Review sends as ContractRef.</summary>
    [Fact]
    public void The_API_Quality_Review_mode_chooses_the_stored_contract_version_per_service()
    {
        var choices = new ApiReviewContractChoices();
        choices.PublishTargets([
            new BirkNext.ApiReview.ApiReviewTarget { TargetId = "rest-1", ApiType = BirkNext.ApiReview.ApiReviewTargetType.Rest, ServiceName = "Children REST", ContractSource = "https://api.example.test/swagger.json" },
            new BirkNext.ApiReview.ApiReviewTarget { TargetId = "gql-1", ApiType = BirkNext.ApiReview.ApiReviewTargetType.GraphQl, ServiceName = "Children GraphQL" },
        ]);
        Services.AddSingleton(choices);
        var page = Open("?mode=review");
        page.Find("[data-testid=ct-mode-review]").GetAttribute("aria-current").Should().Be("page");
        page.Find("[data-testid=ct-review] h2").TextContent.Should().Be("Contract version used by API Quality Review");
        page.FindAll("[data-testid=ct-import]").Should().BeEmpty("the review mode replaces the import panel");
        var selects = page.FindAll("[data-testid=ct-review-select]");
        selects.Should().HaveCount(2);
        selects[0].QuerySelectorAll("option").Select(o => o.GetAttribute("value")).Should().Equal("", "children-api@v2", "children-api@v1");
        selects[0].QuerySelector("option")!.TextContent.Should().Be("Published OpenAPI URL", "the default keeps the configured URL; nothing is chosen automatically");
        selects[1].QuerySelectorAll("option").Select(o => o.GetAttribute("value")).Should().Equal(new[] { "" }, "no GraphQL schema is stored; a REST contract is never offered for GraphQL");
        choices.References.Should().BeEmpty();

        selects[0].Change("children-api@v1");
        choices.References.Should().Equal(new Dictionary<string, string> { ["rest-1"] = "children-api@v1" });
        var applied = choices.Apply([new BirkNext.ApiReview.ApiReviewTarget { TargetId = "rest-1" }, new BirkNext.ApiReview.ApiReviewTarget { TargetId = "gql-1" }]);
        applied.Select(t => t.ContractRef).Should().Equal("children-api@v1", null);
        page.Find("[data-testid=ct-review-select]").Change("");
        choices.References.Should().BeEmpty();
        _api.Ran.Should().BeNull("choosing never sends a request");
    }

    [Fact]
    public void The_API_Quality_Review_mode_explains_when_no_services_are_known_yet()
    {
        Services.AddSingleton(new ApiReviewContractChoices());
        var page = Open("?mode=review");
        page.Find("[data-testid=ct-review-no-services]").TextContent.Should().Contain("Open API Quality Review");
        page.Find("[data-testid=ct-review-no-services] a").GetAttribute("href").Should().Be("api-quality-review");
        page.FindAll("[data-testid=ct-review-select]").Should().BeEmpty();
    }

    [Fact]
    public void The_tab_intro_names_both_halves_and_the_info_icon_explains_Contract_checks()
    {
        var page = Open("");
        var intro = page.Find("[data-testid=ct-which-page]");
        intro.TextContent.Should().Contain("Checks each API against its own contract");
        page.Find("[data-testid=ct-calls-api]").TextContent.Should().Be("Contract tests · calls the API");
        page.Find("[data-testid=ct-reads-files]").TextContent.Should().Be("From the source · no calls");
        page.Markup.Should().Contain(BirkNext.Web.Services.ContractChecks.RunningTooltip).And.Contain(BirkNext.Web.Services.ContractChecks.StaticTooltip);
        page.FindAll("a[href='api-quality-review']").Where(a => a.TextContent.Contains("← API Quality Review")).Should().BeEmpty("the tab is inside API Quality Review");

        var info = page.Find("[data-testid=ct-info]");
        info.GetAttribute("aria-label").Should().Be("About Contract checks");
        info.GetAttribute("aria-expanded").Should().Be("false");
        page.FindAll("[data-testid=ct-info-panel]").Should().BeEmpty();
        info.Click();
        var panel = page.Find("[data-testid=ct-info-panel]");
        panel.TextContent.Should().Contain("Contract checks start from the API contract (OpenAPI or a GraphQL schema).").And.Contain("Choose the contract version here")
            .And.Contain("Use it to test that the API matches its contract.").And.Contain("From the source — no calls");
        page.Find("[data-testid=ct-info-guide]").GetAttribute("href").Should().Be("/user-guide#contract-testing");
    }

    [Fact]
    public void The_workspace_modes_explain_themselves_in_a_tooltip()
    {
        var page = Open("");
        foreach (var key in new[] { "import", "configure", "coverage", "review" })
            page.Find($"[data-testid=ct-mode-{key}]").GetAttribute("title").Should().NotBeNullOrWhiteSpace();
        page.Find("[data-testid=ct-mode-review]").TextContent.Should().Be("Contract review");
    }

    [Fact]
    public void Client_copies_are_hidden_until_Show_all_files_and_the_static_section_reads_changes_and_drift_without_calls()
    {
        _api.HasContract = false;
        var snapshot = Guid.Parse("11111111-1111-1111-1111-111111111111");
        _api.ExtraSources.Add(new(snapshot, DateTimeOffset.UtcNow, "children-source.zip", "c0ffee1", "graphql:Children/schema.graphql", "Children schema", "GraphQlSchema", "Children/schema.graphql", 3, null)
            { Module = "Children", Operations = ["query child", "query children", "mutation activate"] });
        _api.ExtraSources.Add(new(snapshot, DateTimeOffset.UtcNow, "children-source.zip", "c0ffee1", "graphql:frontend/src/schema.graphql", "Client schema", "GraphQlSchema", "frontend/src/schema.graphql", 3, null)
            { Module = "frontend", Operations = ["query child", "query children", "query oldSearch"] });
        var page = Open("");
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-source-contract]").Should().HaveCount(4));
        page.FindAll("[data-testid=ct-source-contract]").Select(r => r.GetAttribute("data-file")).Should().NotContain("frontend/src/schema.graphql", "a client copy repeats the service's contract");
        page.Markup.Should().Contain("Show all files (1 copies hidden)").And.Contain(BirkNext.Web.Services.ContractChecks.HiddenFilesTooltip);

        page.Find("[data-testid=ct-source-show-all]").Change(true);
        page.FindAll("[data-testid=ct-source-contract]").Select(r => r.GetAttribute("data-file")).Should().Contain("frontend/src/schema.graphql");

        var from = page.Find("[data-testid=ct-from-source]");
        from.TextContent.Should().Contain("From the source — no calls").And.Contain("Nothing is sent to any API.");
        var change = page.Find("[data-testid=ct-from-change]");
        change.GetAttribute("data-file").Should().Be("api/schools.yaml");
        change.QuerySelector("[data-testid=ct-from-change-open]")!.GetAttribute("href").Should().Be("api-quality-review?view=contracts&contract=schools-api&cview=changes");
        var drift = page.Find("[data-testid=ct-from-drift-row]");
        drift.GetAttribute("data-client").Should().Be("frontend/src/schema.graphql");
        drift.GetAttribute("data-in-sync").Should().Be("false");
        drift.QuerySelector("[data-testid=ct-from-drift-missing]")!.TextContent.Should().Contain("query oldSearch");
        drift.QuerySelector("[data-testid=ct-from-drift-new]")!.TextContent.Should().Contain("mutation activate");
    }

    [Fact]
    public void The_old_Contract_Testing_address_opens_the_Contract_checks_tab_with_its_parameters()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("api-quality-review/contracts?contract=children-api&view=tests");
        Render<BirkNext.Web.Pages.ContractTestingRedirect>();
        nav.Uri.Should().EndWith("api-quality-review?view=contracts&contract=children-api&cview=tests");
    }

    [Fact]
    public void Import_and_generate_on_one_service_imports_that_contract_with_tests_and_synthetic_data_in_one_step()
    {
        _api.HasContract = false;
        var page = Open("");
        page.WaitForAssertion(() => page.FindAll("[data-testid=ct-source-import-generate]").Should().HaveCount(2, "new and changed files can be imported; the up-to-date one opens its tests"));
        page.Find("[data-testid=ct-source-open-tests]").GetAttribute("href").Should().Contain("contract=schema").And.Contain("cview=tests");
        page.Find("[data-testid=ct-source-contract][data-file='api/schools.yaml'] [data-testid=ct-source-import-generate]").Click();
        page.WaitForAssertion(() => _api.Bulk.Should().NotBeNull());
        _api.Bulk!.Items.Select(i => i.SourceContractId).Should().Equal("openapi:api/schools.yaml");
        _api.Bulk.GenerateTests.Should().BeTrue();
        _api.Bulk.GenerateTestData.Should().BeTrue();
    }

    [Fact]
    public void Tests_show_why_Run_is_disabled_the_sign_in_per_API_area_and_results_as_rows_with_a_link_to_Execution_Results()
    {
        _api.Bind = true;
        var page = Open("?contract=children-api&cview=tests");
        page.Find("[data-testid=ct-run]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=ct-run-why]").TextContent.Should().NotBeNullOrWhiteSpace();

        var rows = page.FindAll("[data-testid=ct-result-row]");
        rows.Should().NotBeEmpty();
        var passed = page.Find("[data-testid=ct-result-row][data-outcome=Passed]");
        passed.TextContent.Should().Contain("GET /children/{id}").And.Contain("Passed").And.Contain("HTTP 200");
        passed.QuerySelector("[data-testid=ct-result-open]")!.GetAttribute("href").Should().StartWith("execution-results?run=");
        page.Find("[data-testid=ct-result-group]").GetAttribute("data-area").Should().Be(BirkNext.Web.Services.ContractRunPresentation.NoArea);

        page.Find("[data-testid=ct-test-select]").Change(true);
        page.Find("[data-testid=ct-signin]").TextContent.Should().Contain("1 test");
    }
}
