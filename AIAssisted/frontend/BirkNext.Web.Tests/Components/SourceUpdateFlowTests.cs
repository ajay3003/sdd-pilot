using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using Bunit;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-06: the update flow (Oppdaget → Forslag → Bestem → Ny grunnlinje) is shown only while a change is pending on the case (no noise), proposes
/// the case's changed numbers, and decides through one callback — «Bruk forslaget» (true) or «Behold teksten» (false).
/// </summary>
public sealed class SourceUpdateFlowTests : BunitContext
{
    private static CaseDocumentLink Criterion(string before, string now) => new()
    {
        Ref = "criterion|spec.md|SC-010", Kind = CaseDocumentLinkKind.Criterion, Path = "spec.md", Id = "SC-010", Origin = "definition",
        Compared = true, Found = true, Text = now, Fingerprint = CaseDocumentLink.FingerprintOf(now), BaselineText = before, BaselineFingerprint = CaseDocumentLink.FingerprintOf(before),
    };

    private static TestCaseDraft Case(params CaseDocumentLink[] links) => new()
    {
        Source = new ScenarioReference { ScenarioId = "manual:1", Kind = ScenarioSourceKind.Manual },
        Generated = new TestCaseContent { Title = "YT-01 Rapportinntak", Purpose = "Besvart innen 5 sekunder.", Steps = ["Kjør lasttesten."], StepExpected = ["95 % innen 5 sekunder."] },
        DocumentLinks = links.Length > 0 ? [.. links] : null,
    };

    [Fact]
    public void Nothing_is_rendered_without_a_pending_change()
    {
        var same = Criterion("innen 5 sekunder", "innen 5 sekunder");
        Render<SourceUpdateFlow>(p => p.Add(x => x.Case, Case(same)).Add(x => x.CanDecide, true)).Markup.Trim().Should().BeEmpty();
        Render<SourceUpdateFlow>(p => p.Add(x => x.Case, Case()).Add(x => x.CanDecide, true)).Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public void A_changed_criterion_shows_four_steps_the_proposal_and_decides_through_the_callback()
    {
        bool? decided = null;
        var cut = Render<SourceUpdateFlow>(p => p.Add(x => x.Case, Case(Criterion("95 % innen 5 sekunder", "95 % innen 3 sekunder")))
            .Add(x => x.CanDecide, true).Add(x => x.OnDecide, (bool apply) => decided = apply));

        cut.FindAll("[data-testid=source-update-step]").Select(e => e.GetAttribute("data-step")).Should().Equal("detect", "propose", "decide", "baseline");
        cut.Find("[data-testid=source-update-change]").GetAttribute("data-id").Should().Be("SC-010");
        cut.FindAll("[data-testid=source-update-proposal]").Select(e => e.GetAttribute("data-field")).Should().Contain(["purpose", "expected:0"]);
        cut.Find(".suf-mark-now").TextContent.Should().Be("3");

        cut.Find("[data-testid=source-update-apply]").Click();
        decided.Should().BeTrue();
        cut.Find("[data-testid=source-update-keep]").Click();
        decided.Should().BeFalse();
    }

    [Fact]
    public void Unsaved_edits_or_a_reader_without_write_access_cannot_decide()
    {
        var c = Case(Criterion("innen 5 sekunder", "innen 3 sekunder"));
        Render<SourceUpdateFlow>(p => p.Add(x => x.Case, c).Add(x => x.CanDecide, true).Add(x => x.Dirty, true))
            .Find("[data-testid=source-update-apply]").HasAttribute("disabled").Should().BeTrue();
        Render<SourceUpdateFlow>(p => p.Add(x => x.Case, c).Add(x => x.CanDecide, false))
            .FindAll("[data-testid=source-update-apply]").Should().BeEmpty();
    }
}
