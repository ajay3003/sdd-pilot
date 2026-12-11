using BirkNext.DeliveryReporting;
using BirkNext.Maintenance;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// Maintenance → one "Reset data…" entry point: three explicit scopes with no default, the backend plan before anything is deleted, typed
/// RESET EVERYTHING only for the scope that overrides Test Data protection, and per-domain results that never claim success the backend did not report.
/// </summary>
public sealed class DataResetPanelTests : BunitContext
{
    private readonly Mock<AdminApiService> _api = new(new HttpClient()) { CallBase = false };
    private readonly DeliveryReportingSession _delivery = new();

    public DataResetPanelTests()
    {
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(_delivery);
        foreach (var mode in Enum.GetValues<DataResetMode>())
            _api.Setup(a => a.GetDataResetPlanAsync(mode)).ReturnsAsync(Plan(mode));
    }

    private static DataResetPlan Plan(DataResetMode mode, bool allowed = true) => new()
    {
        Mode = mode, Title = mode.ToString(), Summary = $"{mode} summary", Removed = [$"{mode} removed"], Preserved = [$"{mode} preserved"],
        Notes = mode == DataResetMode.FullIncludingProtected ? ["Reset everything means all resettable local application data — not uninstalling BirkNext."] : [],
        Counts = new() { ["Delivery snapshots"] = 3 },
        ConfirmationPhrase = mode == DataResetMode.FullIncludingProtected ? "RESET EVERYTHING" : null,
        Allowed = allowed, NotAllowedReason = allowed ? null : "Reset is available only for a Local database on this computer (a loopback database host).",
    };

    private IRenderedComponent<DataResetPanel> RenderPanel(bool allowed = true) =>
        Render<DataResetPanel>(p => p.Add(x => x.Allowed, allowed).Add(x => x.NotAllowedReason, allowed ? null : "Reset is disabled by local administrator policy."));

    private static bool RunEnabled(IRenderedComponent<DataResetPanel> cut) => !cut.Find("[data-testid=reset-run]").HasAttribute("disabled");

    [Fact]
    public void One_entry_point_opens_four_scopes_with_nothing_selected()
    {
        var cut = RenderPanel();
        cut.FindAll("button").Should().ContainSingle(b => b.TextContent.Contains("Reset"), "Reset Local Data and Reset Test Data are replaced by one action");
        cut.Find("[data-testid=reset-open]").TextContent.Should().Be("Reset data…");

        cut.Find("[data-testid=reset-open]").Click();

        cut.FindAll("[data-testid^=reset-scope-]").Select(e => e.TextContent).Should().SatisfyRespectively(
            first => first.Should().Contain("Reset everything").And.Contain("including protected Test Data"),
            second => second.Should().Contain("Reset everything except protected data"),
            third => third.Should().Contain("Reset project data, keep settings").And.Contain("Git Sources"),
            fourth => fourth.Should().Contain("Reset Delivery Management only"));
        cut.FindAll("input[type=radio]").Should().OnlyContain(r => !r.HasAttribute("checked"), "no scope is selected by default");
        cut.FindAll("[data-testid=reset-plan]").Should().BeEmpty();
        RunEnabled(cut).Should().BeFalse();
        cut.Find("[data-testid=reset-scope-FullIncludingProtected]").GetAttribute("data-severity").Should().Be("critical");
        cut.Find("[data-testid=reset-scope-DeliveryManagement]").GetAttribute("data-severity").Should().Be("moderate");
    }

    [Fact]
    public void Reset_dialog_keeps_warning_and_actions_outside_scrollable_details_and_cancel_never_resets()
    {
        var longPlan = Plan(DataResetMode.FullIncludingProtected) with
        {
            Removed = Enumerable.Range(1, 80).Select(i => $"Removed data category {i}: long descriptive content that must wrap inside the dialog.").ToList(),
            Preserved = Enumerable.Range(1, 60).Select(i => $"Preserved data category {i}: long descriptive content that must wrap inside the dialog.").ToList(),
            Notes = ["Important consequence one.", "Important consequence two."],
        };
        _api.Setup(a => a.GetDataResetPlanAsync(DataResetMode.FullIncludingProtected)).ReturnsAsync(longPlan);
        var cut = RenderPanel();

        cut.Find("[data-testid=reset-open]").Click();
        var dialog = cut.Find("[data-testid=reset-dialog]");
        dialog.GetAttribute("aria-labelledby").Should().Be("drp-title");
        dialog.GetAttribute("aria-describedby").Should().Be("reset-warning-summary");
        cut.Find("[data-testid=reset-warning-summary]").TextContent.Should().Contain("cannot be undone");
        cut.Find("[data-testid=reset-dialog-content]").Should().NotBeNull();
        cut.Find("[data-testid=reset-cancel]").Should().NotBeNull();
        cut.Find("[data-testid=reset-scope-FullIncludingProtected] input").Change(true);
        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid=reset-run]").TextContent.Should().Be("Reset everything");
            cut.Find("[data-testid=reset-removed-details] summary").TextContent.Should().Contain("80");
            cut.Find("[data-testid=reset-preserved-details] summary").TextContent.Should().Contain("60");
            cut.Find("[data-testid=reset-consequences-details] summary").TextContent.Should().Contain("2");
            cut.Find("[data-testid=reset-removed]").TextContent.Should().Contain("Removed data category 80");
            cut.Find("[data-testid=reset-preserved]").TextContent.Should().Contain("Preserved data category 60");
        });
        cut.Find("[data-testid=reset-cancel]").Click();

        cut.FindAll("[data-testid=reset-dialog]").Should().BeEmpty();
        _api.Verify(a => a.ResetDataAsync(It.IsAny<DataResetMode>(), It.IsAny<string>()), Times.Never);
        _api.Verify(a => a.ResetDataAsync(It.IsAny<DataResetRequest>()), Times.Never);
    }

    [Fact]
    public void Reset_everything_requires_the_exact_typed_phrase_and_lands_on_the_dashboard()
    {
        _api.Setup(a => a.ResetDataAsync(DataResetMode.FullIncludingProtected, "RESET EVERYTHING"))
            .ReturnsAsync(new DataResetResult { Mode = DataResetMode.FullIncludingProtected, Status = "Completed", ResetEpoch = 4, Message = "done" });
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-FullIncludingProtected] input").Change(true);

        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-removed]").TextContent.Should().Contain("FullIncludingProtected removed"));
        cut.Find("[data-testid=reset-preserved]").TextContent.Should().Contain("FullIncludingProtected preserved");
        cut.Find("[data-testid=reset-note]").TextContent.Should().Contain("not uninstalling BirkNext");
        cut.Find("[data-testid=reset-counts]").TextContent.Should().Contain("Delivery snapshots: 3");
        cut.FindAll("[data-testid=reset-confirm-ack]").Should().BeEmpty("the full scope is confirmed by typing, not a checkbox");
        RunEnabled(cut).Should().BeFalse();
        cut.Find("[data-testid=reset-confirm-text]").Input("reset everything");
        RunEnabled(cut).Should().BeFalse("the phrase is case-sensitive");
        cut.Find("[data-testid=reset-confirm-text]").Input("RESET EVERYTHING");
        RunEnabled(cut).Should().BeTrue();

        cut.Find("[data-testid=reset-run]").Click();

        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("dashboard?reset=done"));
        _api.Verify(a => a.ResetDataAsync(DataResetMode.FullIncludingProtected, "RESET EVERYTHING"), Times.Once);
    }

    // ---- Manual test plans are kept unless explicitly removed (2026-11-24: a reset had removed a tester's plans) ------------------------

    private void WithPlans(int normal, int shared = 0, int protectedPlans = 0)
    {
        foreach (var mode in Enum.GetValues<DataResetMode>())
            _api.Setup(a => a.GetDataResetPlanAsync(mode)).ReturnsAsync(Plan(mode) with
            {
                TestPlanCount = mode == DataResetMode.DeliveryManagement ? 0 : normal + shared + protectedPlans, CanRemoveTestPlans = mode == DataResetMode.FullIncludingProtected,
                NormalTestPlanCount = normal, SharedTestPlanCount = shared, ProtectedTestPlanCount = protectedPlans,
            });
    }

    [Theory]
    [InlineData(DataResetMode.FullIncludingProtected, true)]
    [InlineData(DataResetMode.FullPreserveProtected, false)]
    [InlineData(DataResetMode.ProjectDataKeepSettings, false)]
    public void Every_scope_keeps_plans_by_default_and_only_Reset_everything_offers_the_three_kinds_all_off(DataResetMode mode, bool offered)
    {
        // 2026-12-04 (decided): ordinary, shared and protected plans are separate options, all OFF by default (2026-11-26 had plan removal ticked).
        WithPlans(3, 2, 2);
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find($"[data-testid=reset-scope-{mode}] input").Change(true);

        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-test-plans]").TextContent.Should().Contain("7 manual test plans will be kept"));
        foreach (var kind in new[] { "normal", "shared", "protected" })
        {
            cut.FindAll($"[data-testid=reset-remove-{kind}]").Should().HaveCount(offered ? 1 : 0);
            if (offered) cut.Find($"[data-testid=reset-remove-{kind}]").HasAttribute("checked").Should().BeFalse($"«{kind}» is off by default");
        }
    }

    [Fact]
    public void Delivery_only_does_not_mention_removing_plans()
    {
        WithPlans(3);
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-DeliveryManagement] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-plan]"));
        cut.FindAll("[data-testid=reset-test-plans]").Should().BeEmpty();
        cut.FindAll("[data-testid=reset-plan-kinds]").Should().BeEmpty();
    }

    [Fact]
    public void Reset_everything_with_nothing_ticked_sends_the_plain_request()
    {
        WithPlans(2);
        _api.Setup(a => a.ResetDataAsync(DataResetMode.FullIncludingProtected, "RESET EVERYTHING"))
            .ReturnsAsync(new DataResetResult { Mode = DataResetMode.FullIncludingProtected, Status = "Completed", ResetEpoch = 4, TestPlansPreserved = 2 });
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-FullIncludingProtected] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-confirm-text]").Input("RESET EVERYTHING"));
        cut.Find("[data-testid=reset-run]").Click();

        cut.WaitForAssertion(() => _api.Verify(a => a.ResetDataAsync(DataResetMode.FullIncludingProtected, "RESET EVERYTHING"), Times.Once));
        _api.Verify(a => a.ResetDataAsync(It.IsAny<DataResetRequest>()), Times.Never);
    }

    [Fact]
    public void Ticking_kinds_sends_each_kind_with_the_reviewed_count()
    {
        WithPlans(2, 1, 2);
        DataResetRequest? sent = null;
        _api.Setup(a => a.ResetDataAsync(It.IsAny<DataResetRequest>())).Callback<DataResetRequest>(r => sent = r)
            .ReturnsAsync(new DataResetResult { Mode = DataResetMode.FullIncludingProtected, Status = "Completed", ResetEpoch = 4, TestPlansRemoved = 3 });
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-FullIncludingProtected] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-remove-normal]").Change(true));
        cut.Find("[data-testid=reset-remove-shared]").Change(true);

        cut.Find("[data-testid=reset-test-plans]").TextContent.Should().Contain("3 manual test plans will be removed, 2 kept").And.Contain("backup");
        cut.Find("[data-testid=reset-test-plans]").GetAttribute("data-removed").Should().Be("true");
        cut.Find("[data-testid=reset-plan-kinds]").TextContent.Should().Contain("created again from BirkNext's definition");
        cut.Find("[data-testid=reset-confirm-text]").Input("RESET EVERYTHING");
        cut.Find("[data-testid=reset-run]").Click();

        cut.WaitForAssertion(() => sent.Should().Be(new DataResetRequest(DataResetMode.FullIncludingProtected, "RESET EVERYTHING", ExpectedTestPlans: 5)
            { RemoveNormalTestPlans = true, RemoveSharedTestPlans = true, RemoveProtectedTestPlans = false }));
        _api.Verify(a => a.ResetDataAsync(DataResetMode.FullIncludingProtected, "RESET EVERYTHING"), Times.Never);
    }

    [Fact]
    public void Changing_scope_turns_every_plan_option_off_again()
    {
        WithPlans(2, 0, 1);
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-FullIncludingProtected] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-remove-protected]").Change(true));
        cut.Find("[data-testid=reset-scope-FullPreserveProtected] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-test-plans]").TextContent.Should().Contain("will be kept"));
        cut.Find("[data-testid=reset-scope-FullIncludingProtected] input").Change(true);

        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-remove-protected]").HasAttribute("checked").Should().BeFalse("every option starts off again"));
        cut.Find("[data-testid=reset-test-plans]").TextContent.Should().Contain("3 manual test plans will be kept");
    }

    [Fact]
    public void Delivery_only_is_acknowledged_shows_per_domain_results_and_clears_only_delivery_state()
    {
        var project = Guid.NewGuid();
        _delivery.SetPending(project, new DeliveryImportPreview(), null);
        _api.Setup(a => a.ResetDataAsync(DataResetMode.DeliveryManagement, "CONFIRM")).ReturnsAsync(new DataResetResult
        {
            Mode = DataResetMode.DeliveryManagement, Status = "Completed", Message = "Delivery Management reset completed: 42 records removed.",
            Domains = [new("Delivery Management", "Removed", "42 records")],
        });
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-DeliveryManagement] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-plan]").GetAttribute("data-severity").Should().Be("moderate"));
        cut.FindAll("[data-testid=reset-confirm-text]").Should().BeEmpty();
        RunEnabled(cut).Should().BeFalse();
        cut.Find("[data-testid=reset-confirm-ack]").Change(true);

        cut.Find("[data-testid=reset-run]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-result]").TextContent.Should().Contain("Reset completed"));
        cut.Find("[data-testid=reset-domains]").TextContent.Should().Contain("Removed").And.Contain("Delivery Management").And.Contain("42 records");
        Services.GetRequiredService<NavigationManager>().Uri.Should().NotContain("dashboard", "a delivery-only reset keeps the user here");
        _delivery.Pending(project).Should().BeNull("the staged preview no longer exists on the backend");
        cut.Find("[data-testid=reset-close]").Click();
        cut.Find("[data-testid=reset-delivery-done]").TextContent.Should().Contain("42 records removed");
    }

    [Theory]
    [InlineData("Failed", "Reset failed")]
    [InlineData("Blocked", "Reset blocked")]
    [InlineData("PartiallyCompleted", null)]
    public void A_reset_that_did_not_complete_is_never_reported_as_success(string status, string? title)
    {
        _api.Setup(a => a.ResetDataAsync(DataResetMode.FullPreserveProtected, "CONFIRM")).ReturnsAsync(new DataResetResult
        {
            Mode = DataResetMode.FullPreserveProtected, Status = status, Message = "Reset failed. See server logs.", ResetEpoch = 2,
            Domains = [new("Application database", "Removed"), new("Delivery Management", "Failed", "Delivery Management data could not be cleared.")],
        });
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-FullPreserveProtected] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-confirm-ack]"));
        cut.Find("[data-testid=reset-confirm-ack]").Change(true);

        cut.Find("[data-testid=reset-run]").Click();

        var nav = Services.GetRequiredService<NavigationManager>();
        if (title is null)
        {
            cut.WaitForAssertion(() => nav.Uri.Should().EndWith("dashboard?reset=warnings", "a partial reset lands on the warnings banner, not on done"));
            return;
        }
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-result]").TextContent.Should().Contain(title));
        cut.Find("[data-testid=reset-result]").GetAttribute("role").Should().Be("alert");
        nav.Uri.Should().NotContain("reset=done");
    }

    [Fact]
    public void A_not_allowed_backend_disables_the_entry_point_and_a_refused_plan_cannot_run()
    {
        var blocked = RenderPanel(allowed: false);
        blocked.Find("[data-testid=reset-open]").HasAttribute("disabled").Should().BeTrue();
        blocked.Find("[data-testid=reset-not-allowed]").TextContent.Should().Contain("administrator policy");

        _api.Setup(a => a.GetDataResetPlanAsync(DataResetMode.DeliveryManagement)).ReturnsAsync(Plan(DataResetMode.DeliveryManagement, allowed: false));
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-DeliveryManagement] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-plan-refused]").TextContent.Should().Contain("Local database"));
        cut.Find("[data-testid=reset-confirm-ack]").Change(true);
        RunEnabled(cut).Should().BeFalse();
    }

    [Fact]
    public void An_unreachable_backend_plan_is_an_error_never_an_empty_plan()
    {
        _api.Setup(a => a.GetDataResetPlanAsync(DataResetMode.FullPreserveProtected)).ReturnsAsync((DataResetPlan?)null);
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-FullPreserveProtected] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-plan-error]").TextContent.Should().Contain("nothing was reset"));
        RunEnabled(cut).Should().BeFalse();
    }

    [Fact]
    public void A_schema_blocked_reset_says_what_was_requested_that_nothing_changed_and_what_to_do_next()
    {
        _api.Setup(a => a.ResetDataAsync(DataResetMode.FullPreserveProtected, "CONFIRM")).ReturnsAsync(new DataResetResult
        {
            Mode = DataResetMode.FullPreserveProtected, Status = "Blocked",
            Message = "Reset blocked: the database schema does not match this BirkNext build (1 table(s) missing in the database: integration_suites). Nothing was deleted.",
        });
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-FullPreserveProtected] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-confirm-ack]"));
        cut.Find("[data-testid=reset-confirm-ack]").Change(true);
        cut.Find("[data-testid=reset-run]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-result]").TextContent.Should().Contain("Reset blocked"));
        cut.Find("[data-testid=reset-requested]").TextContent.Should().Contain("Reset everything except protected data");
        cut.Find("[data-testid=reset-message]").TextContent.Should().Contain("integration_suites").And.NotContain("See server logs");
        cut.Find("[data-testid=reset-changed]").TextContent.Should().Contain("nothing");
        cut.Find("[data-testid=reset-next]").TextContent.Should().Contain("restart BirkNext");
        Services.GetRequiredService<NavigationManager>().Uri.Should().NotContain("reset=");
    }

    private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(respond());
    }

    private static AdminApiService Client(Func<HttpResponseMessage> respond) => new(new HttpClient(new StubHandler(respond)) { BaseAddress = new Uri("http://localhost:5000/") });

    [Theory]
    [InlineData(System.Net.HttpStatusCode.Forbidden)]
    [InlineData(System.Net.HttpStatusCode.Unauthorized)]
    public async Task Permission_denied_is_reported_as_insufficient_permissions_with_nothing_changed(System.Net.HttpStatusCode status)
    {
        var result = await Client(() => new HttpResponseMessage(status)).ResetDataAsync(DataResetMode.FullPreserveProtected, "CONFIRM");
        result.Status.Should().Be("Refused");
        result.Success.Should().BeFalse();
        result.Message.Should().StartWith("Reset blocked: insufficient permissions").And.Contain("Nothing was changed");
    }

    [Fact]
    public async Task A_backend_failure_result_is_passed_through_and_a_non_result_response_never_leaks_internals()
    {
        var failed = await Client(() => new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError)
        {
            Content = System.Net.Http.Json.JsonContent.Create(new DataResetResult { Status = "Failed", Message = "Reset failed: the database operation could not be completed. Nothing was deleted (the change was rolled back). Reference: 0123abcd (server log)." }),
        }).ResetDataAsync(DataResetMode.FullPreserveProtected, "CONFIRM");
        failed.Status.Should().Be("Failed");
        failed.Message.Should().Contain("Reference: 0123abcd");

        var proxy = await Client(() => new HttpResponseMessage(System.Net.HttpStatusCode.BadGateway) { Content = new StringContent("<html>Npgsql stack trace</html>") })
            .ResetDataAsync(DataResetMode.FullPreserveProtected, "CONFIRM");
        proxy.Status.Should().Be("Failed");
        proxy.Message.Should().Contain("HTTP 502").And.NotContain("Npgsql").And.NotContain("html");

        var down = await Client(() => throw new HttpRequestException("No connection could be made 127.0.0.1:5000 secret-detail")).ResetDataAsync(DataResetMode.FullPreserveProtected, "CONFIRM");
        down.Status.Should().Be("Failed");
        down.Message.Should().Contain("could not be reached").And.NotContain("secret-detail");
    }

    /// <summary>2026-12-11 (user: «delete all logs can be part of reset everything … with checkbox..like we did for testplans»): «Also delete all
    /// logs» is offered by Reset everything only, off by default (the logs are kept), and ticking it sends RemoveLogs without touching test plans.</summary>
    [Fact]
    public void Also_delete_all_logs_is_off_by_default_and_ticking_it_sends_RemoveLogs()
    {
        _api.Setup(a => a.GetDataResetPlanAsync(DataResetMode.FullIncludingProtected)).ReturnsAsync(Plan(DataResetMode.FullIncludingProtected) with { CanRemoveLogs = true, StoredLogCount = 1234 });
        DataResetRequest? sent = null;
        _api.Setup(a => a.ResetDataAsync(It.IsAny<DataResetRequest>())).Callback<DataResetRequest>(r => sent = r)
            .ReturnsAsync(new DataResetResult { Mode = DataResetMode.FullIncludingProtected, Status = "Completed", ResetEpoch = 4, LogsRemoved = 1234 });
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find("[data-testid=reset-scope-FullIncludingProtected] input").Change(true);

        cut.WaitForAssertion(() => cut.Find("input[data-testid=reset-remove-logs]").HasAttribute("checked").Should().BeFalse("logs are kept unless ticked"));
        cut.Find("input[data-testid=reset-remove-logs]").Closest("label")!.TextContent.Should().Contain("Also delete all logs").And.Contain(1234.ToString("N0"))
            .And.Contain("levels and retention — are always kept");
        cut.Find("input[data-testid=reset-remove-logs]").Change(true);
        cut.Find("[data-testid=reset-confirm-text]").Input("RESET EVERYTHING");
        cut.Find("[data-testid=reset-run]").Click();

        cut.WaitForAssertion(() => sent.Should().Be(new DataResetRequest(DataResetMode.FullIncludingProtected, "RESET EVERYTHING") { RemoveLogs = true }));
        _api.Verify(a => a.ResetDataAsync(DataResetMode.FullIncludingProtected, "RESET EVERYTHING"), Times.Never);
    }

    [Theory]
    [InlineData(DataResetMode.FullPreserveProtected)]
    [InlineData(DataResetMode.ProjectDataKeepSettings)]
    [InlineData(DataResetMode.DeliveryManagement)]
    public void Only_Reset_everything_offers_to_delete_the_logs(DataResetMode mode)
    {
        var cut = RenderPanel();
        cut.Find("[data-testid=reset-open]").Click();
        cut.Find($"[data-testid=reset-scope-{mode}] input").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=reset-plan]"));
        cut.FindAll("[data-testid=reset-remove-logs]").Should().BeEmpty();
    }
}
