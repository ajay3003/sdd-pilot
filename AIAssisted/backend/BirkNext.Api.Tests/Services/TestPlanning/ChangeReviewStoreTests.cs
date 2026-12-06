using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Change Review (2026-12-06): reviewed document versions per project, the DPIA comparison (risks, scores, measures, evidence, findings,
/// questions), and the DPIA reviewed baseline — silent on the first import, changed only when a later import differs.
/// </summary>
public sealed class ChangeReviewStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-change-review-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void An_accepted_version_replaces_the_earlier_one_and_survives_a_new_store()
    {
        var store = new ChangeReviewStore(_dir);
        store.Read("m2lb").Documents.Should().BeEmpty();

        store.Accept("m2lb", "Specification|m2lb|specs/001/spec.md", "aaa", "Tester");
        store.Accept("m2lb", "Specification|m2lb|specs/001/spec.md", "bbb", "Tester 2");
        store.Accept("m2lb", "Plan|m2lb|specs/001/plan.md", "ccc", "Tester");

        var read = new ChangeReviewStore(_dir).Read("M2LB");
        read.Documents.Should().HaveCount(2);
        read.Documents.Single(d => d.Key.StartsWith("Specification", StringComparison.Ordinal)).Should().Match<ReviewedDocument>(d => d.Fingerprint == "bbb" && d.ReviewedBy == "Tester 2");
        read.CanWrite.Should().BeFalse("permission is decided per request, never stored");
        new ChangeReviewStore(_dir).Read("other").Documents.Should().BeEmpty();
    }

    [Fact]
    public void A_document_and_its_version_are_required()
    {
        var store = new ChangeReviewStore(_dir);

        store.Invoking(s => s.Accept("m2lb", "", "aaa", "Tester")).Should().Throw<ArgumentException>();
        store.Invoking(s => s.Accept("m2lb", "key", " ", "Tester")).Should().Throw<ArgumentException>();
        store.Invoking(s => s.Accept("  ", "key", "aaa", "Tester")).Should().Throw<ArgumentException>();
    }

    private static DpiaDocument Doc(params DpiaRisk[] risks) => new()
    {
        Id = "json:docs/dpia-kilder", Title = "DPIA", Kind = DpiaDocumentKind.Assessment, Paths = ["docs/dpia-kilder/del1.json"], Risks = [.. risks],
    };

    private static DpiaRisk Risk(string id, int s, int k, int s2, int k2, string measures = "Tilgangsstyring", DpiaEvidenceStatus? evidence = null) => new()
    {
        Id = id, Scenario = "Scenario " + id, Area = "Konfidensialitet", S = s, K = k, S2 = s2, K2 = k2, NewMeasures = measures,
        Evidence = evidence is { } e ? new DpiaRiskEvidence { Status = e, S = e == DpiaEvidenceStatus.Verified ? s2 : s, K = k2 } : null,
    };

    [Fact]
    public void The_DPIA_comparison_names_added_removed_rescored_reworded_and_weakened_risks()
    {
        var before = Doc(Risk("PV-01", 4, 4, 2, 4), Risk("PV-02", 2, 3, 1, 3), Risk("PV-11", 3, 4, 1, 4, evidence: DpiaEvidenceStatus.Verified));
        var after = Doc(Risk("PV-01", 4, 4, 3, 4, "Tilgangsstyring og logging"), Risk("PV-11", 3, 4, 1, 4, evidence: DpiaEvidenceStatus.Contradicts), Risk("PV-16", 3, 4, 2, 4));

        var changes = DpiaChanges.Compare(before, after);

        changes.Select(c => (c.Area, c.Id, c.What)).Should().BeEquivalentTo(new[]
        {
            ("risk", "PV-16", "added"), ("risk", "PV-02", "removed"), ("risk", "PV-01", "changed"), ("measure", "PV-01", "changed"), ("evidence", "PV-11", "changed"),
        });
        changes.Single(c => c.Area == "risk" && c.Id == "PV-01").Summary.Should().Be("Risk scored higher");
        changes.Single(c => c.Area == "evidence").Summary.Should().Be("Source evidence weakened");
        DpiaChanges.Compare(before, before).Should().BeEmpty();
        DpiaChanges.Fingerprint(before).Should().Be(DpiaChanges.Fingerprint(Doc(Risk("PV-01", 4, 4, 2, 4), Risk("PV-02", 2, 3, 1, 3), Risk("PV-11", 3, 4, 1, 4, evidence: DpiaEvidenceStatus.Verified))));
        DpiaChanges.Fingerprint(before).Should().NotBe(DpiaChanges.Fingerprint(after));
    }

    [Fact]
    public void The_first_DPIA_import_is_the_silent_baseline_and_accepting_clears_a_later_change()
    {
        var store = new DpiaSourceStore(_dir);
        store.Save(new DpiaProjectSources("m2lb", DateTimeOffset.UtcNow, [Doc(Risk("PV-01", 4, 4, 2, 4))]));
        store.Changes("m2lb").Should().BeEmpty("the first import is never a change");

        store.Save(new DpiaProjectSources("m2lb", DateTimeOffset.UtcNow, [Doc(Risk("PV-01", 4, 4, 2, 4), Risk("PV-02", 2, 3, 1, 3))]));
        var changes = store.Changes("m2lb");
        changes.Should().ContainSingle().Which.Changes.Should().ContainSingle(c => c.Id == "PV-02" && c.What == "added");

        store.AcceptReviewed("m2lb", "json:docs/dpia-kilder").Should().BeTrue();
        store.Changes("m2lb").Should().BeEmpty();
        store.AcceptReviewed("m2lb", "md:unknown.md").Should().BeFalse();
    }

    [Fact]
    public void A_DPIA_document_gone_from_the_import_is_one_removed_change()
    {
        var store = new DpiaSourceStore(_dir);
        store.Save(new DpiaProjectSources("m2lb", DateTimeOffset.UtcNow, [Doc(Risk("PV-01", 4, 4, 2, 4))]));
        store.Save(new DpiaProjectSources("m2lb", DateTimeOffset.UtcNow, []));

        store.Changes("m2lb").Should().ContainSingle().Which.Changes.Single().What.Should().Be("removed");
        store.AcceptReviewed("m2lb", "json:docs/dpia-kilder").Should().BeTrue();
        store.Changes("m2lb").Should().BeEmpty();
    }
}
