using BirkNext.Integrations;
using BirkNext.Web.Services;
using BirkNext.Web.Services.ProjectEvidence;
using BirkNext.Web.Tests.Pages;
using FluentAssertions;
using Moq;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-02 (Manual Testing performance closure): on every page load the project evidence and the extension menu asked the backend for the
/// source setup at the same moment — two 4–10 s reads of every stored snapshot. A read in progress is now shared; a finished read is reused only
/// as before (until stale or a refresh is asked), so an import is still seen at once.
/// </summary>
public sealed class ProjectEvidenceSourceSetupTests
{
    private static (ProjectEvidenceService Service, Mock<IIntegrationJourneysApiService> Api, TaskCompletionSource<ActiveEventApiResult<SourceSetupView>> Reply) Create()
    {
        var js = new ActiveTargetEnvironmentTests.Storage();
        var settings = new FrontendAnalysisSettingsService();
        settings.LoadAsync(js).GetAwaiter().GetResult();
        var reply = new TaskCompletionSource<ActiveEventApiResult<SourceSetupView>>();
        var api = new Mock<IIntegrationJourneysApiService>();
        api.Setup(j => j.SourceSetupAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(() => reply.Task);
        return (new ProjectEvidenceService(settings, new WorkspaceArtifactRepository(), api.Object, js), api, reply);
    }

    [Fact]
    public async Task Simultaneous_requests_share_one_read_and_a_later_refresh_reads_again()
    {
        var (service, api, reply) = Create();
        var first = service.SourceSetupAsync("dev", refresh: true);
        var second = service.SourceSetupAsync("dev", refresh: true);
        api.Verify(j => j.SourceSetupAsync("dev", It.IsAny<CancellationToken>()), Times.Once(), "the second caller waits for the read in progress");
        reply.SetResult(new ActiveEventApiResult<SourceSetupView>(new SourceSetupView { EnvironmentId = "dev" }, null));
        (await first)!.EnvironmentId.Should().Be("dev");
        (await second).Should().BeSameAs(await first);

        await service.SourceSetupAsync("dev", refresh: true);
        api.Verify(j => j.SourceSetupAsync("dev", It.IsAny<CancellationToken>()), Times.Exactly(2), "a refresh after the read finished reads again (nothing is kept longer than before)");
        await service.SourceSetupAsync("dev");
        api.Verify(j => j.SourceSetupAsync("dev", It.IsAny<CancellationToken>()), Times.Exactly(2), "without refresh the kept, current setup is reused as before");
    }

    [Fact]
    public async Task A_caller_that_gives_up_does_not_cancel_the_read_for_the_others()
    {
        var (service, _, reply) = Create();
        using var cts = new CancellationTokenSource();
        var impatient = service.SourceSetupAsync("dev", refresh: true, cts.Token);
        var patient = service.SourceSetupAsync("dev", refresh: true);
        cts.Cancel();
        await FluentActions.Awaiting(() => impatient).Should().ThrowAsync<OperationCanceledException>();
        reply.SetResult(new ActiveEventApiResult<SourceSetupView>(new SourceSetupView { EnvironmentId = "dev" }, null));
        (await patient)!.EnvironmentId.Should().Be("dev");
    }
}
