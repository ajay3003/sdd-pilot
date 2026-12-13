using BirkNext.Api.Services.Integrations.Scim;
using BirkNext.Integrations;
using FluentAssertions;

namespace BirkNext.Api.Tests.StatusHonesty;

/// <summary>
/// 2026-12-13 (status honesty audit F16): the SCIM overall state was «End-to-end verified» (green) whenever every stage was observed — tested
/// before the High-finding test, so a SCIM route answering without a valid token could sit under a green headline. An issue is decided first,
/// and End-to-end verified needs no finding of Medium or higher.
/// </summary>
public sealed class ScimStatusHonestyTests
{
    [Fact]
    public void A_high_finding_is_an_issue_even_when_every_stage_was_observed() =>
        ScimEvidenceService.Overall(allStagesObserved: true, [ScimFindingSeverity.High], probeIssue: false, nothingToTest: false)
            .Should().Be(ScimOverallState.IssueDetected);

    [Fact]
    public void A_probe_issue_is_an_issue_even_when_every_stage_was_observed() =>
        ScimEvidenceService.Overall(allStagesObserved: true, [], probeIssue: true, nothingToTest: false).Should().Be(ScimOverallState.IssueDetected);

    [Fact]
    public void A_medium_finding_keeps_every_stage_observed_at_Partial_not_End_to_end_verified() =>
        ScimEvidenceService.Overall(allStagesObserved: true, [ScimFindingSeverity.Medium, ScimFindingSeverity.Low], probeIssue: false, nothingToTest: false)
            .Should().Be(ScimOverallState.Partial);

    [Fact]
    public void End_to_end_verified_needs_every_stage_observed_and_no_finding_of_Medium_or_higher()
    {
        ScimEvidenceService.Overall(allStagesObserved: true, [ScimFindingSeverity.Low, ScimFindingSeverity.Info], probeIssue: false, nothingToTest: false)
            .Should().Be(ScimOverallState.EndToEndVerified);
        ScimEvidenceService.Overall(allStagesObserved: false, [], probeIssue: false, nothingToTest: true).Should().Be(ScimOverallState.NotTestable);
    }
}
