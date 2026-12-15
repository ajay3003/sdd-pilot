using System.Net;
using System.Text;
using BirkNext.Api.Controllers;
using BirkNext.Api.Models.Admin;
using BirkNext.Api.Services.DeliveryReporting.AzureDevOps;
using BirkNext.Api.Services.ImplementationTraceability;
using BirkNext.Api.Services.SourceControl;
using BirkNext.Api.Services.StoryClosure;
using BirkNext.DeliveryReporting;
using BirkNext.SourceControl;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BirkNext.Api.Tests.Services.SourceControl;

/// <summary>
/// 2026-12-15: one Azure DevOps connection for every feature. The shared connection resolves the organization and token from the encrypted store
/// and the project from «Work items and code» or the Test Plans default destination; the old appsettings section is imported once. Stand-ins only:
/// no test reaches a real Azure DevOps.
/// </summary>
public sealed class SourceControlConnectionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-source-control-tests", Guid.NewGuid().ToString("N"));
    private readonly AzureDevOpsConnectionStore _store;
    private readonly AzureDevOpsTestPlanSettingsStore _testPlans;
    private readonly SourceControlDefaultsStore _defaults;

    public SourceControlConnectionsTests()
    {
        _store = new AzureDevOpsConnectionStore(_dir);
        _testPlans = new AzureDevOpsTestPlanSettingsStore(_dir);
        _defaults = new SourceControlDefaultsStore(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private AzureDevOpsSourceControlConnections Connections() =>
        new(_store, _testPlans, _defaults, org => new Uri($"https://ado.stand-in.invalid/{org}/"));

    private AzureDevOpsConnectionView Add(string organization, string pat = "synthetic-pat") =>
        _store.Save(null, new AzureDevOpsConnectionRequest(organization, organization, pat)).Connection!;

    [Fact]
    public void Without_a_connection_every_feature_is_not_configured_and_says_where_to_add_it()
    {
        var resolution = Connections().Resolve();

        resolution.Configured.Should().BeFalse();
        resolution.Access.Should().BeNull();
        resolution.Reason.Should().Be("Not configured: add the organization in System Settings › Azure DevOps.");
        Connections().Status().Should().Match<SourceControlStatus>(s => !s.Configured && s.Reason == resolution.Reason && s.Connections.Count == 0);
    }

    [Fact]
    public void A_connection_without_a_project_is_not_configured_never_a_pass()
    {
        Add("verifyorg");

        var resolution = Connections().Resolve();

        resolution.Configured.Should().BeFalse("a connection alone does not say which project to read");
        resolution.ConnectionName.Should().Be("verifyorg");
        resolution.Reason.Should().StartWith("Not configured: choose the Azure DevOps project");
    }

    [Fact]
    public void The_project_comes_from_the_request_then_work_items_and_code_then_the_test_plans_destination()
    {
        var c = Add("verifyorg");
        _testPlans.SaveSystemDefault(new AdoTestPlanDestination { ConnectionId = c.Id, Organization = "verifyorg", Project = "TestPlansProject", PlanId = 1, PlanName = "Plan", SuiteId = 2, SuiteName = "Suite" }, "tester", DateTimeOffset.UtcNow);

        var fromTestPlans = Connections().Resolve().Access!;
        fromTestPlans.Project.Should().Be("TestPlansProject");
        fromTestPlans.ProjectOrigin.Should().Be(AzureDevOpsSourceControlConnections.TestPlansOrigin);
        fromTestPlans.OrganizationUrl.Should().Be("https://ado.stand-in.invalid/verifyorg");
        fromTestPlans.Branch.Should().Be("main");

        _defaults.Save(new SourceControlDefaults { Project = "M2LB", Repository = "M2LB.Api", Branch = "develop" }).Error.Should().BeNull();
        var fromDefaults = Connections().Resolve().Access!;
        (fromDefaults.Project, fromDefaults.ProjectOrigin, fromDefaults.Repository, fromDefaults.Branch).Should().Be(("M2LB", AzureDevOpsSourceControlConnections.WorkItemsOrigin, "M2LB.Api", "develop"));

        Connections().Resolve("Other").Access!.Project.Should().Be("Other", "a request that names its project wins");
    }

    [Fact]
    public void The_chosen_connection_wins_and_the_token_is_only_an_authorization_header()
    {
        Add("first", "first-token");
        var second = Add("second", "SECRET_SENTINEL_PAT");
        _defaults.Save(new SourceControlDefaults { ConnectionId = second.Id, Project = "M2LB" });

        var access = Connections().Resolve().Access!;

        access.Organization.Should().Be("second");
        Encoding.ASCII.GetString(Convert.FromBase64String(access.Authorization().Parameter!)).Should().Be(":SECRET_SENTINEL_PAT");
        access.ToString().Should().NotContain("SECRET_SENTINEL");
        System.Text.Json.JsonSerializer.Serialize(Connections().Status()).Should().NotContain("SECRET_SENTINEL");
    }

    [Theory]
    [InlineData("a/b", null, null)]
    [InlineData(null, "repo\"x", null)]
    [InlineData(null, null, "/main")]
    public void Defaults_refuse_names_that_are_not_names(string? project, string? repository, string? branch)
    {
        var (saved, error) = _defaults.Save(new SourceControlDefaults { Project = project, Repository = repository, Branch = branch });

        saved.Should().BeNull();
        error.Should().NotBeNullOrWhiteSpace();
        _defaults.Get().Should().Be(new SourceControlDefaults());
    }

    // ── One-time import of the old appsettings section ──────────────────────────────────────────────────────────────────────────────

    private static IConfiguration Config(Dictionary<string, string?> values) => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }

    [Fact]
    public void The_old_settings_are_imported_once_into_the_encrypted_store_without_logging_the_token()
    {
        var config = Config(new()
        {
            ["AzureDevOps:OrganizationUrl"] = "https://dev.azure.com/verifyorg", ["AzureDevOps:Project"] = "M2LB",
            ["AzureDevOps:RepositoryId"] = "M2LB.Api", ["AzureDevOps:DefaultBranch"] = "main",
        });
        var log = new CapturingLogger();

        LegacyAzureDevOpsSettingsImport.Run(config, "SECRET_SENTINEL_PAT", _store, _defaults, log).Should().Be(LegacyAzureDevOpsSettingsImport.Outcome.Imported);
        LegacyAzureDevOpsSettingsImport.Run(config, "SECRET_SENTINEL_PAT", _store, _defaults, log).Should().Be(LegacyAzureDevOpsSettingsImport.Outcome.AlreadyStored, "idempotent");

        _store.List().Should().ContainSingle().Which.Should().Match<AzureDevOpsConnectionView>(c => c.Organization == "verifyorg" && c.CredentialConfigured);
        var access = Connections().Resolve().Access!;
        (access.Organization, access.Project, access.Repository, access.Branch).Should().Be(("verifyorg", "M2LB", "M2LB.Api", "main"));
        log.Lines.Should().ContainSingle(l => l.Contains("verifyorg")).And.OnlyContain(l => !l.Contains("SECRET_SENTINEL"));
        File.ReadAllText(Path.Combine(_dir, "connections.json")).Should().NotContain("SECRET_SENTINEL", "the token is stored encrypted");
    }

    [Fact]
    public void The_shipped_placeholders_import_nothing_and_an_existing_connection_is_never_replaced()
    {
        var shipped = Config(new() { ["AzureDevOps:OrganizationUrl"] = "https://dev.azure.com/{organization}", ["AzureDevOps:Project"] = "{project}", ["AzureDevOps:Pat"] = "" });
        LegacyAzureDevOpsSettingsImport.Run(shipped, null, _store, _defaults, NullLogger.Instance).Should().Be(LegacyAzureDevOpsSettingsImport.Outcome.NothingToImport);
        LegacyAzureDevOpsSettingsImport.Run(shipped, "token", _store, _defaults, NullLogger.Instance).Should().Be(LegacyAzureDevOpsSettingsImport.Outcome.NothingToImport, "no valid organization");
        _store.List().Should().BeEmpty();

        var existing = Add("verifyorg", "kept-token");
        var old = Config(new() { ["AzureDevOps:OrganizationUrl"] = "https://dev.azure.com/VerifyOrg", ["AzureDevOps:Pat"] = "other-token", ["AzureDevOps:Project"] = "{project}" });
        LegacyAzureDevOpsSettingsImport.Run(old, null, _store, _defaults, NullLogger.Instance).Should().Be(LegacyAzureDevOpsSettingsImport.Outcome.AlreadyStored);
        _store.List().Should().ContainSingle().Which.Id.Should().Be(existing.Id);
        _defaults.Get().Should().Be(new SourceControlDefaults(), "nothing was imported");
    }

    // ── Consumers ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Change_traceability_status_follows_the_shared_connection()
    {
        Add("verifyorg");
        var connections = Connections();
        var notConfigured = new ImplementationTraceabilityController(new NotConfiguredImplementationEvidenceProvider(), null!, connections, NullLogger<ImplementationTraceabilityController>.Instance);
        var status = (ProviderStatusResponse)((OkObjectResult)notConfigured.GetStatus()).Value!;
        (status.Configured, status.UsingMock).Should().Be((false, false));
        status.Message.Should().Contain("not configured").And.Contain("choose the Azure DevOps project");

        _defaults.Save(new SourceControlDefaults { Project = "M2LB" });
        var provider = new AzureDevOpsImplementationEvidenceProvider(new HttpClient(new Refuse()), connections, NullLogger<AzureDevOpsImplementationEvidenceProvider>.Instance);
        var configured = new ImplementationTraceabilityController(provider, null!, connections, NullLogger<ImplementationTraceabilityController>.Instance);
        var ok = (ProviderStatusResponse)((OkObjectResult)configured.GetStatus()).Value!;
        ok.Configured.Should().BeTrue();
        ok.Message.Should().Contain("verifyorg / M2LB");
    }

    [Fact]
    public async Task Without_a_connection_the_evidence_provider_and_the_tester_say_not_configured_and_call_nothing()
    {
        var connections = Connections();
        var report = await new AzureDevOpsImplementationEvidenceProvider(new HttpClient(new Refuse()), connections, NullLogger<AzureDevOpsImplementationEvidenceProvider>.Instance).FetchAsync([1], null, null);
        report.Source.Should().Be("NotConfigured");
        report.StatusMessage.Should().Contain("System Settings › Azure DevOps");

        var test = await new AzureDevOpsConnectionTester(new HttpClient(new Refuse()), connections, NullLogger<AzureDevOpsConnectionTester>.Instance).TestAsync();
        test.OverallSuccess.Should().BeFalse();
        test.ErrorMessage.Should().Be(AzureDevOpsSourceControlConnections.NoConnection);
    }

    [Fact]
    public async Task The_tester_checks_organization_project_and_repository_through_the_shared_connection()
    {
        var c = Add("verifyorg", "SECRET_SENTINEL_PAT");
        _defaults.Save(new SourceControlDefaults { ConnectionId = c.Id, Project = "M2LB" });
        var handler = new Answer(r => r.RequestUri!.AbsolutePath switch
        {
            "/verifyorg/_apis/projects" => """{"value":[{"name":"M2LB"}]}""",
            "/verifyorg/M2LB/_apis/git/repositories/M2LB.Api" => """{"name":"M2LB.Api"}""",
            _ => null,
        });
        var tester = new AzureDevOpsConnectionTester(new HttpClient(handler), Connections(), NullLogger<AzureDevOpsConnectionTester>.Instance);

        var withoutRepository = await tester.TestAsync();
        withoutRepository.OverallSuccess.Should().BeFalse("no default repository is never a pass");
        withoutRepository.Checks.Select(x => (x.Name, x.Success)).Should().Equal(("PAT Authentication & Organization", true), ("Project", true), ("Repository", false));

        _defaults.Save(new SourceControlDefaults { ConnectionId = c.Id, Project = "M2LB", Repository = "M2LB.Api" });
        (await new AzureDevOpsConnectionTester(new HttpClient(handler), Connections(), NullLogger<AzureDevOpsConnectionTester>.Instance).TestAsync()).OverallSuccess.Should().BeTrue();
        handler.Requests.Should().OnlyContain(r => r.Method == HttpMethod.Get && r.Headers.Authorization!.Scheme == "Basic");
    }

    [Fact]
    public async Task Story_closure_reads_through_the_shared_connection_or_says_what_is_missing()
    {
        var factory = new Factory(new Refuse());
        var none = await new AzureDevOpsStoryClosureSource(factory, Connections(), NullLogger<AzureDevOpsStoryClosureSource>.Instance).ConnectionAsync(null, default);
        none.Should().Match<ClosureAdoConnection>(c => !c.Connected && c.Source == "NotConfigured" && c.Reason == AzureDevOpsSourceControlConnections.NoConnection);

        Add("verifyorg");
        var noProject = await new AzureDevOpsStoryClosureSource(factory, Connections(), NullLogger<AzureDevOpsStoryClosureSource>.Instance).ConnectionAsync(null, default);
        noProject.Should().Match<ClosureAdoConnection>(c => !c.Connected && c.Source == "AzureDevOps" && c.Origin.Contains("verifyorg"));

        var connected = await new AzureDevOpsStoryClosureSource(factory, Connections(), NullLogger<AzureDevOpsStoryClosureSource>.Instance).ConnectionAsync("M2LB", default);
        connected.Should().Match<ClosureAdoConnection>(c => c.Connected && c.Project == "M2LB" && c.Origin == "System Settings connection «verifyorg»");
    }

    private sealed class Refuse : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => throw new InvalidOperationException("must not call");
    }

    private sealed class Answer(Func<HttpRequestMessage, string?> body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(body(request) is { } json
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
