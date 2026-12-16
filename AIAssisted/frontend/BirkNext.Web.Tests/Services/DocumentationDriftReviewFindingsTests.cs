using BirkNext.Readiness;
using BirkNext.Reviews;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class DocumentationDriftReviewFindingsTests
{
    [Fact]
    public void No_findings_with_unchecked_documentation_areas_is_ready_with_limits()
    {
        var areas = new[]
        {
            new QualityArea("checked", "import-1", "Orders", DriftConcern.DataModel, QualityAreaStatus.Compared, "Compared.", 1, 1, null, false, null),
            new QualityArea("missing", "import-1", "Orders", DriftConcern.Messaging, QualityAreaStatus.NotSupported, "No structured comparison is available.", 0, 1, null, false, null),
        };

        var coverage = DocumentationDriftReviewFindings.Coverage(areas);
        var summary = ReviewFindings.Summarize([], coverage);

        coverage.Should().NotBeNull();
        coverage!.Checked.Should().Be(1);
        coverage.Total.Should().Be(2);
        coverage.Unit.Should().Be("documentation areas");
        coverage.NotChecked.Should().ContainSingle().Which.What.Should().Be("Orders · Messaging");
        summary.State.Should().Be(ReadinessState.ReadyWithLimits);
    }
}
