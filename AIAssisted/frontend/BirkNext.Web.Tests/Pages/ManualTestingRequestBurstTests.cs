using System.Collections.Concurrent;
using System.Net;
using System.Text;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-15 (request burst seen in the API log of the 14 Dec Playwright journey: <c>e2e-plan-counts</c>, <c>availability</c> and
/// <c>discover/last</c> repeated within one second). The page is rendered with the REAL API services over a counting HTTP handler (a small delay
/// per answer, as a network has), and the requests per endpoint are counted for a normal load, a stage switch, workspace change events and a
/// navigation back.
/// </summary>
public sealed class ManualTestingRequestBurstTests : BunitContext
{
    private const string E2ECounts = "e2e-plan-counts";
    private const string Availability = "availability";
    private const string DiscoverLast = "discover/last";

    private readonly CountingHandler _http = new();
    private readonly Mock<ICurrentWorkspaceProjection> _projection;

    public ManualTestingRequestBurstTests()
    {
        _projection = BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library"));
        Services.AddSingleton(_projection.Object);
        var client = new HttpClient(_http) { BaseAddress = new Uri("http://localhost/") };
        var reads = new InFlightReads(); // as Program.cs registers it: one for the app
        Services.AddSingleton<ITestPlanSuggestionsApiService>(new TestPlanSuggestionsApiService(client, new LastDiscoveryCache(), reads));
        Services.AddSingleton<IManualTestRunsApiService>(new ManualTestRunsApiService(client, reads));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<ManualTesting> Open(string url)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(url);
        var cut = Render<ManualTesting>();
        Settle(cut);
        return cut;
    }

    /// <summary>Waits until the page shows its content and no request is open any more (the fire-and-forget reads included).</summary>
    private void Settle(IRenderedComponent<ManualTesting> cut)
    {
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"), TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => _http.Open.Should().Be(0, _http.Summary()), TimeSpan.FromSeconds(5));
        Thread.Sleep(150); // a late follow-up request would have started by now
        cut.WaitForAssertion(() => _http.Open.Should().Be(0, _http.Summary()), TimeSpan.FromSeconds(5));
    }

    private void RaiseChanged() => _projection.Raise(p => p.Changed += null);

    [Fact]
    public void A_normal_load_of_Testoversikt_reads_each_figure_once()
    {
        Open("manual-testing");
        _http.Count(E2ECounts).Should().Be(1, _http.Log());
        _http.Count(Availability).Should().Be(1, _http.Log());
        // ProjectDiscoveryEnsurer (technical, with and without the snapshot) and the manual E2E population (the same): no snapshot is bound here,
        // so one each.
        _http.Count(DiscoverLast).Should().Be(2, _http.Log());
    }

    [Fact]
    public void A_normal_load_of_Testplaner_reads_each_figure_once()
    {
        Open("manual-testing/plans");
        _http.Count(E2ECounts).Should().Be(1, _http.Log());
        _http.Count(Availability).Should().Be(1, _http.Log());
    }

    [Fact]
    public void Workspace_change_events_for_the_same_project_read_nothing_again()
    {
        var cut = Open("manual-testing");
        var before = _http.Snapshot();
        RaiseChanged(); RaiseChanged(); RaiseChanged();
        Settle(cut);
        _http.Since(before, E2ECounts).Should().Be(0, _http.Log());
        _http.Since(before, Availability).Should().Be(0, _http.Log());
        _http.Since(before, DiscoverLast).Should().Be(0, _http.Log());
    }

    [Fact]
    public void Workspace_change_events_while_the_page_is_still_loading_read_nothing_again()
    {
        // The real projection raises Changed while the saved documents finish loading — that is, while the page's first load is still running.
        _http.Delay = TimeSpan.FromMilliseconds(80);
        Services.GetRequiredService<NavigationManager>().NavigateTo("manual-testing");
        var cut = Render<ManualTesting>();
        RaiseChanged(); RaiseChanged(); RaiseChanged();
        Settle(cut);
        _http.Count(E2ECounts).Should().Be(1, _http.Log());
        _http.Count(Availability).Should().Be(1, _http.Log());
        _http.Count(DiscoverLast).Should().Be(2, _http.Log());
    }

    [Fact]
    public void Another_project_reads_everything_once_for_it()
    {
        var cut = Open("manual-testing");
        var before = _http.Snapshot();
        _projection.Setup(p => p.GetAsync()).ReturnsAsync(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "other", "Other"));
        RaiseChanged(); RaiseChanged();
        Settle(cut);
        _http.Since(before, E2ECounts).Should().Be(1, _http.Log());
        _http.Since(before, Availability).Should().Be(1, _http.Log());
    }

    [Fact]
    public void A_stage_switch_to_Testplaner_and_back_reads_the_figures_once_per_visit()
    {
        var cut = Open("manual-testing");
        var before = _http.Snapshot();
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("manual-testing/plans");
        Settle(cut);
        nav.NavigateTo("manual-testing");
        Settle(cut);
        // Testplaner shows the list already read; back on Testoversikt the figures are read again (plans may have changed) — once.
        _http.Since(before, E2ECounts).Should().Be(0, _http.Log());
        _http.Since(before, Availability).Should().Be(0, _http.Log());
        _http.Since(before, "/overview").Should().Be(1, _http.Log());
    }

    [Fact]
    public void Navigating_away_and_back_reads_once_and_the_old_page_no_longer_listens()
    {
        Open("manual-testing");
        DisposeComponentsAsync().GetAwaiter().GetResult(); // navigating away disposes the page
        var before = _http.Snapshot();
        var second = Open("manual-testing");
        _http.Since(before, E2ECounts).Should().Be(1, _http.Log());
        _http.Since(before, Availability).Should().Be(1, _http.Log());
        var afterLoad = _http.Snapshot();
        _projection.Setup(p => p.GetAsync()).ReturnsAsync(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "other", "Other"));
        RaiseChanged();
        Settle(second);
        _http.Since(afterLoad, E2ECounts).Should().Be(1, "only the shown page reads for the other project; " + _http.Log());
    }

    [Fact]
    public void Concurrent_identical_reads_share_one_request_and_a_later_read_is_fresh()
    {
        var client = new HttpClient(_http) { BaseAddress = new Uri("http://localhost/") };
        _http.Delay = TimeSpan.FromMilliseconds(50);
        var reads = new InFlightReads();
        var api = new TestPlanSuggestionsApiService(client, new LastDiscoveryCache(), reads);
        var runs = new ManualTestRunsApiService(client, reads);
        Task.WaitAll(api.E2EPlanCountsAsync("library"), api.E2EPlanCountsAsync("library"), runs.AvailabilityAsync(), runs.AvailabilityAsync(),
            api.ManualE2EDiscoveryAsync("library", null), api.ManualE2EDiscoveryAsync("library", null));
        _http.Count(E2ECounts).Should().Be(1, _http.Log());
        _http.Count(Availability).Should().Be(1, _http.Log());
        _http.Count(DiscoverLast).Should().Be(1, _http.Log());
        // An explicit read after the first answered (Refresh, after a save or an import) always asks the server again.
        Task.WaitAll(api.E2EPlanCountsAsync("library"), runs.AvailabilityAsync(), api.ManualE2EDiscoveryAsync("library", null));
        _http.Count(E2ECounts).Should().Be(2, _http.Log());
        _http.Count(Availability).Should().Be(2, _http.Log());
        _http.Count(DiscoverLast).Should().Be(2, _http.Log());
        // Another project is another request.
        api.E2EPlanCountsAsync("other").Wait();
        _http.Count(E2ECounts).Should().Be(3, _http.Log());
        reads.Running.Should().Be(0, "nothing is kept once a read has answered");
    }

    [Fact]
    public void A_caller_that_stops_waiting_does_not_cancel_the_shared_read()
    {
        var client = new HttpClient(_http) { BaseAddress = new Uri("http://localhost/") };
        _http.Delay = TimeSpan.FromMilliseconds(100);
        var reads = new InFlightReads();
        var api = new TestPlanSuggestionsApiService(client, new LastDiscoveryCache(), reads);
        using var gone = new CancellationTokenSource();
        var leaving = api.E2EPlanCountsAsync("library", gone.Token);
        var staying = api.E2EPlanCountsAsync("library");
        gone.Cancel();
        leaving.Result.Item1.Should().BeNull("the caller that left gets no figures");
        staying.Result.Item1.Should().NotBeNull("the other caller still gets the answer of the one request");
        _http.Count(E2ECounts).Should().Be(1, _http.Log());
    }

    /// <summary>The reproduction of the burst (before the fix: 2× e2e-plan-counts, 2× availability, 3× discover/last, 4× project — a whole second
    /// load while the first was running). The session's workspace is saved (the auto-save after an import) while the page loads: the snapshot's
    /// workspace id goes from none to the saved one, for the same project, and the workspace raises its change events as it does.</summary>
    [Fact]
    public void The_workspace_being_saved_while_the_page_loads_reads_nothing_again()
    {
        var fake = UseSlowProjection(workspace: null);
        var cut = RenderWhileTheWorkspaceChanges(fake, i => i == 1 ? Guid.NewGuid() : fake.Snapshot.WorkspaceId);
        Settle(cut);
        _http.Count(E2ECounts).Should().Be(1, _http.Summary());
        _http.Count(Availability).Should().Be(1, _http.Summary());
        _http.Count(DiscoverLast).Should().Be(2, _http.Summary());
    }

    /// <summary>One computation of the workspace that could not read the backend's current state has no workspace id; the next one has it again.
    /// Before the fix each flip was «another workspace» and read the whole page again (measured: 3× e2e-plan-counts, 3× availability,
    /// 3× discover/last, 12× project within the load).</summary>
    [Fact]
    public void A_workspace_id_that_could_not_be_read_once_reads_nothing_again()
    {
        var saved = Guid.NewGuid();
        var fake = UseSlowProjection(workspace: saved);
        var cut = RenderWhileTheWorkspaceChanges(fake, i => i % 2 == 0 ? null : saved);
        Settle(cut);
        _http.Count(E2ECounts).Should().Be(1, _http.Summary());
        _http.Count(Availability).Should().Be(1, _http.Summary());
        _http.Count(DiscoverLast).Should().Be(2, _http.Summary());
    }

    /// <summary>A real other workspace of the same project (a known id that differs) is still read again — once.</summary>
    [Fact]
    public void Another_saved_workspace_of_the_same_project_is_read_once()
    {
        var fake = UseSlowProjection(workspace: Guid.NewGuid());
        var cut = Open("manual-testing");
        var before = _http.Snapshot();
        fake.Snapshot = fake.Snapshot with { WorkspaceId = Guid.NewGuid() };
        fake.Invalidate(); fake.Invalidate(); fake.Invalidate();
        Settle(cut);
        _http.Since(before, E2ECounts).Should().Be(1, _http.Summary());
        _http.Since(before, Availability).Should().Be(1, _http.Summary());
    }

    private SlowProjection UseSlowProjection(Guid? workspace)
    {
        var fake = new SlowProjection { Snapshot = BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library") with { WorkspaceId = workspace } };
        Services.AddSingleton<ICurrentWorkspaceProjection>(fake);
        return fake;
    }

    /// <summary>Opens Testoversikt and, while it loads, changes the workspace five times (the id <paramref name="workspaceAt"/> gives) and raises
    /// the change each time, as the real projection does while documents load and the workspace is saved.</summary>
    private IRenderedComponent<ManualTesting> RenderWhileTheWorkspaceChanges(SlowProjection fake, Func<int, Guid?> workspaceAt)
    {
        _http.Delay = TimeSpan.FromMilliseconds(40);
        Services.GetRequiredService<NavigationManager>().NavigateTo("manual-testing");
        var cut = Render<ManualTesting>();
        for (var i = 0; i < 5; i++)
        {
            Thread.Sleep(15);
            fake.Snapshot = fake.Snapshot with { WorkspaceId = workspaceAt(i) };
            fake.Invalidate();
        }
        return cut;
    }

    /// <summary>The projection as it really behaves: one shared computation that takes a while; a change drops it and raises Changed.</summary>
    private sealed class SlowProjection : ICurrentWorkspaceProjection
    {
        private Task<CurrentWorkspaceSnapshot>? _pending;
        public CurrentWorkspaceSnapshot Snapshot { get; set; } = null!;
        public CurrentWorkspaceSnapshot? Current => Snapshot;
        public event Action? Changed;
        public Task<CurrentWorkspaceSnapshot> GetAsync() { lock (this) return _pending ??= Compute(); }
        private async Task<CurrentWorkspaceSnapshot> Compute() { var s = Snapshot; await Task.Delay(25); return s; }
        public void Invalidate() { lock (this) _pending = null; Changed?.Invoke(); }
    }

    /// <summary>Answers every request as an empty project would, after <see cref="Delay"/>, and counts the requests per path.</summary>
    private sealed class CountingHandler : HttpMessageHandler
    {
        private readonly ConcurrentQueue<string> _requests = new();
        private int _open;
        public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(10);
        public int Open => Volatile.Read(ref _open);

        public int Count(string part) => _requests.Count(r => r.Contains(part, StringComparison.Ordinal));
        public string[] Snapshot() => [.. _requests];
        public int Since(string[] before, string part) => Count(part) - before.Count(r => r.Contains(part, StringComparison.Ordinal));
        public string Log() => "requests: " + string.Join(" | ", _requests);
        /// <summary>The requests per path, most frequent first (a loop shows as one path with a large count).</summary>
        public string Summary() => "requests per path: " + string.Join(" | ", _requests.GroupBy(r => r).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()}× {g.Key}"));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            _requests.Enqueue($"{request.Method} {path}");
            Interlocked.Increment(ref _open);
            try
            {
                await Task.Delay(Delay, cancellationToken);
                var project = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["projectKey"] ?? "library";
                return path switch
                {
                    _ when path.EndsWith("/" + E2ECounts, StringComparison.Ordinal) => Json("""{"available":true,"reason":null,"methods":[]}"""),
                    _ when path.EndsWith("/" + Availability, StringComparison.Ordinal) => Json("""{"enabled":true}"""),
                    _ when path.EndsWith("/" + DiscoverLast, StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.NoContent),
                    _ when path.EndsWith("/project", StringComparison.Ordinal) =>
                        Json($$"""{"projectKey":"{{project}}","guideKey":"project:{{project}}","canWrite":true,"drafts":[]}"""),
                    _ when path.EndsWith("/overview", StringComparison.Ordinal) => Json($$"""{"projectKey":"{{project}}"}"""),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound),
                };
            }
            finally { Interlocked.Decrement(ref _open); }
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
