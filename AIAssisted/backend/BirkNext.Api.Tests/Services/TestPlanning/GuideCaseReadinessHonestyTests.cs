using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-13 (status honesty): a guide-sourced case with a registered hindrance or an open question was counted «Klar til testing» on Testoversikt
/// while the same case was counted under «Hindring registrert» / «Venter på svar». Its testability now carries the same blockers as a project case.
/// </summary>
public sealed class GuideCaseReadinessHonestyTests
{
    private static TestCaseDraft Guide(TestCaseReviewState review = TestCaseReviewState.Accepted, string? blockedBy = null) => new()
    {
        Source = new ScenarioReference { Kind = ScenarioSourceKind.SystemGuide, Owner = "proj", ScenarioId = "g" },
        Generated = new TestCaseContent { Title = "Guide" },
        Review = review,
        Edits = new TestCaseEdits { BlockedBy = blockedBy },
    };

    [Fact]
    public void A_guide_case_with_a_hindrance_is_never_ready()
    {
        var assessed = TestPlanSuggestionEngine.Assess(Guide(blockedBy: "QA er nede"));
        assessed.Testability.Ready.Should().BeFalse();
        assessed.Testability.Blockers.Should().Contain(b => b.Contains("QA er nede"));
    }

    [Fact]
    public void A_guide_case_waiting_for_an_answer_is_never_ready()
    {
        var assessed = TestPlanSuggestionEngine.Assess(Guide(TestCaseReviewState.NeedsClarification));
        assessed.Testability.Ready.Should().BeFalse();
        assessed.Testability.Blockers.Should().Contain("A reviewer asked for clarification.");
    }
}
