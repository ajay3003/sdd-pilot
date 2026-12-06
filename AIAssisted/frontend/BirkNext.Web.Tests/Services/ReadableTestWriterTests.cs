using System.Text.Json;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// The readable-test engine (2026-12-06) on the seeded testplans as shipped (PermanentPlans/*.json): it never adds or drops a step or an
/// expected result, splits checks by sentence, explains technical words and status codes, moves code-like details out of the sentence, and
/// turns «Bevis i BirkNext: A → B → …» into an evidence step with where to go.
/// </summary>
public sealed class ReadableTestWriterTests
{
    private static readonly string PlansFolder = FindPlans();

    private static string FindPlans([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
    {
        // Built under another --artifacts-path the binaries are outside the repository: also walk up from this source file.
        foreach (var start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(thisFile) ?? "" })
            for (var dir = string.IsNullOrEmpty(start) ? null : new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "backend", "BirkNext.Api", "Services", "TestPlanning", "PermanentPlans");
                if (Directory.Exists(candidate)) return candidate;
            }
        throw new DirectoryNotFoundException("PermanentPlans not found above " + AppContext.BaseDirectory);
    }

    private sealed record SeedStep(string Action, string Expected);
    private sealed record SeedCase(string Id, string Title, string Purpose, List<string> Preconditions, List<SeedStep> Steps, string? Dependencies);
    private sealed record SeedPlan(string Key, List<SeedCase> Cases);

    private static SeedPlan Plan(string key) =>
        JsonSerializer.Deserialize<SeedPlan>(File.ReadAllText(Path.Combine(PlansFolder, key + ".json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static ReadableTestCase Write(SeedCase c) =>
        ReadableTestWriter.Write(c.Title, c.Purpose, string.Join("\n", c.Preconditions.Select(p => "• " + p).Concat(c.Dependencies is { Length: > 0 } d ? ["", "Avhengigheter: " + d] : [])), null,
            [.. c.Steps.Select(s => (s.Action, (string?)s.Expected))]);

    public static TheoryData<string> SeededPlans() => new() { "m2lb-common-renovate", "m2lb-renovate-skolenaervaer", "m2lb-iterasjon-14" };

    [Theory]
    [MemberData(nameof(SeededPlans))]
    public void Every_step_and_every_expected_result_is_kept(string key)
    {
        foreach (var c in Plan(key).Cases)
        {
            var r = Write(c);
            r.Steps.Should().HaveCount(c.Steps.Count, $"{c.Id} keeps its steps");
            r.Steps.Should().OnlyContain(s => s.Do.Length > 0 && s.Checks.Count > 0, $"{c.Id}: every step has something to do and to check");
            r.Prepare.Should().NotBeEmpty();
            r.Background.Should().AllSatisfy(b => b.Should().StartWith("Avhengigheter:"));
        }
    }

    [Theory]
    [MemberData(nameof(SeededPlans))]
    public void The_seeded_plans_read_easier_and_their_technical_words_are_explained(string key)
    {
        var cases = Plan(key).Cases.Select(Write).ToList();

        cases.Should().OnlyContain(r => r.After.Level <= r.Before.Level);
        cases.Average(r => r.After.Level).Should().BeLessThan(cases.Average(r => r.Before.Level) + 0.0001);
        cases.Should().Contain(r => r.Terms.Count > 0);
    }

    [Fact]
    public void A_Renovate_step_keeps_one_sentence_for_kl_and_moves_the_setting_into_details()
    {
        var ren01 = Write(Plan("m2lb-common-renovate").Cases.Single(c => c.Id == "REN-01"));

        var schedule = ren01.Steps[0];
        schedule.Checks.Should().ContainSingle().Which.Should().Contain("kl. 03:00 UTC").And.NotContain("always: true");
        schedule.Details.Should().ContainSingle(d => d.Contains("always: true"));
        ren01.Terms.Select(t => t.Term).Should().Contain(["Renovate", "Pipeline", "UTC"]);
        ren01.Goal.Should().StartWith("Testen viser at");
    }

    [Fact]
    public void An_evidence_step_tells_where_to_go_and_keeps_the_action()
    {
        var i14 = Write(Plan("m2lb-iterasjon-14").Cases.Single(c => c.Id == "I14-01"));

        var evidence = i14.Steps[^1];
        evidence.IsEvidence.Should().BeTrue();
        evidence.Where.Should().Equal("Endpoint Discovery", "API calls");
        evidence.Do.Should().StartWith("Åpne SearchBarn og velg");
        evidence.Checks.Should().HaveCountGreaterThan(1, "the expected result has several sentences");
    }

    [Fact]
    public void Status_codes_are_explained_once_per_case_and_ids_or_durations_are_not_codes()
    {
        var r = ReadableTestWriter.Write("Tilgang", "Verifisere at API-et avviser", null, null,
        [
            ("Kall API-et uten token.", "Svaret er 401. Kall igjen gir 401."),
            ("Kall med vanlig rolle.", "Svaret er 403. Barnet B025-0401 vises ikke. Svaret kommer under 500 millisekunder."),
        ]);

        r.Steps[0].Checks.Should().Equal("Svaret er 401 (ikke logget inn).", "Kall igjen gir 401.");
        r.Steps[1].Checks.Should().Equal("Svaret er 403 (ingen tilgang).", "Barnet B025-0401 vises ikke.", "Svaret kommer under 500 millisekunder.");
        r.Goal.Should().Be("Testen viser at API-et avviser");
        r.Terms.Select(t => t.Term).Should().Contain(["API", "Token"]);
    }

    [Fact]
    public void Plain_steps_stay_as_they_are()
    {
        var step = ReadableTestWriter.Step(1, "Skriv «25-» i barnesøket i M2LB og søk.", "B025-0123 vises i trefflisten.");

        step.Do.Should().Be("Skriv «25-» i barnesøket i M2LB og søk.");
        step.Checks.Should().Equal("B025-0123 vises i trefflisten.");
        step.Where.Should().BeEmpty();
        step.Details.Should().BeEmpty();
        step.IsEvidence.Should().BeFalse();
        ReadableTestWriter.Score("Skriv navnet og søk. Barnet vises.").Label.Should().Be("Lettlest");
    }

    [Fact]
    public void A_missing_expected_result_gives_no_check()
    {
        ReadableTestWriter.Step(2, "Åpne siden.", null).Checks.Should().BeEmpty();
    }
}
