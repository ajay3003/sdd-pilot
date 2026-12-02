using System.IO.Compression;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-02 (translation quality): the application's terminology — its glossary and the names its sources define — is protected before ANY
/// translator sees the text («Rapportmottak» must never come back as «badet»). Source-driven, provider-independent, no hardcoded vocabulary.
/// </summary>
public sealed class ProjectTerminologyTests
{
    private const string Glossary = """
        # Domain glossary

        ## 2. Kept domain nouns

        | Norwegian | Code form | Meaning | Used in | Notes |
        |---|---|---|---|---|
        | fødselsnummer | `Foedselsnummer` | national id number | Person | ✅ |
        | skolenærvær | `Skolenaervaer` | school attendance | SkoleService | ✅ |
        | tiltak / hjelpetiltak | `Tiltak` | measure | Tjeneste | ⚠ my reading |

        ## 3. Pinned names (owned elsewhere, never renamed)

        | Owner | Names | Examples |
        |---|---|---|
        | GL-20 envelope | every field | `hendelsesId`, `korrelasjonId` |
        """;

    private static ProjectTerminology Terms(params string[] sourceNames)
    {
        var snapshot = TerminologyReader.Read([("docs/glossary.md", Glossary)]);
        return new ProjectTerminology([.. snapshot.Entries, .. ProjectTerminology.SourceNames(sourceNames, "source")]);
    }

    private static string RoundTrip(string text, ProjectTerminology terms, Func<string, string>? translator = null)
    {
        var (masked, tokens) = ScenarioPlanning.Protect(text, terms);
        return ScenarioPlanning.Restore((translator ?? (s => s))(masked), tokens)!;
    }

    [Fact]
    public void The_glossary_is_read_by_its_columns_and_sections_never_by_a_fixed_word_list()
    {
        TerminologyReader.IsGlossary("docs/glossary.md").Should().BeTrue();
        TerminologyReader.IsGlossary("docs/ordliste.md").Should().BeTrue();
        TerminologyReader.IsGlossary("docs/readme.md").Should().BeFalse();
        var s = TerminologyReader.Read([("docs/glossary.md", Glossary)]);
        s.RuleVersion.Should().Be(TerminologyReader.RuleVersion);
        s.Documents.Should().Equal("docs/glossary.md");
        s.Entries.Should().Contain(e => e.Kind == TerminologyKind.DomainNoun && e.Term == "fødselsnummer");
        s.Entries.Should().Contain(e => e.Kind == TerminologyKind.CodeForm && e.Term == "Foedselsnummer" && e.Display == "fødselsnummer");
        s.Entries.Should().Contain(e => e.Kind == TerminologyKind.PinnedName && e.Term == "korrelasjonId");
        s.Entries.Where(e => e.Term is "tiltak" or "hjelpetiltak").Should().NotBeEmpty().And.OnlyContain(e => !e.Decided, "⚠ is not decided");
        TerminologyReader.Read([]).Entries.Should().BeEmpty("no glossary: nothing invented");
    }

    [Fact]
    public void A_name_the_sources_define_and_a_composite_title_prefix_are_never_translated()
    {
        var terms = Terms("Altinn");
        var (masked, tokens) = ScenarioPlanning.Protect("Rapportmottak · Altinn instance evidence (read-only)", terms);
        masked.Should().NotContain("Rapportmottak").And.NotContain("Altinn").And.Contain("instance evidence");
        tokens.Should().Contain(["Rapportmottak", "Altinn"]);
        // A translator that would mistranslate the names never sees them.
        RoundTrip("Rapportmottak · Altinn instance evidence (read-only)", terms, s => s.Replace("instance evidence", "instansbevis"))
            .Should().Be("Rapportmottak · Altinn instansbevis (read-only)");
    }

    [Fact]
    public void Identifiers_stay_exact_code_forms_in_text_become_the_norwegian_term_and_norwegian_words_are_kept()
    {
        var terms = Terms();
        RoundTrip("Call Skolenaervaer.Submit with korrelasjonId", terms).Should().Be("Call Skolenaervaer.Submit with korrelasjonId");
        RoundTrip("The Foedselsnummer is validated", terms).Should().Be("The Fødselsnummer is validated");
        var (masked, _) = ScenarioPlanning.Protect("Register fravær for the child", terms);
        masked.Should().NotContain("fravær", "a word with æøå is Norwegian and never sent to an English → Norwegian model");
    }

    [Fact]
    public void A_translation_that_loses_or_invents_a_protected_term_is_rejected()
    {
        var (masked, tokens) = ScenarioPlanning.Protect("Rapportmottak · Altinn instance evidence", Terms("Altinn"));
        tokens.Should().HaveCountGreaterThan(1);
        ScenarioPlanning.Restore(masked.Replace("⟦0⟧", "badet"), tokens).Should().BeNull("a lost placeholder means the translation is not used");
        ScenarioPlanning.Restore(masked + " ⟦9⟧", tokens).Should().BeNull("an invented placeholder too");
    }

    [M2lbArchiveFact]
    public void The_real_M2LB_glossary_yields_its_kept_nouns_code_forms_and_pinned_names()
    {
        using var zip = ZipFile.OpenRead(M2lbArchive.Path()!);
        var entry = zip.Entries.Single(e => e.FullName.Equals("docs/glossary.md", StringComparison.OrdinalIgnoreCase));
        using var reader = new StreamReader(entry.Open());
        var s = TerminologyReader.Read([(entry.FullName, reader.ReadToEnd())]);
        s.Entries.Should().Contain(e => e.Kind == TerminologyKind.DomainNoun && e.Term == "skolenærvær");
        s.Entries.Should().Contain(e => e.Kind == TerminologyKind.CodeForm && e.Term == "Skolenaervaer" && e.Display == "skolenærvær");
        // The pinned names differ between versions of the glossary (a later version renamed the GL-20 envelope fields): read, never listed here.
        s.Entries.Where(e => e.Kind == TerminologyKind.PinnedName).Should().NotBeEmpty("§3 «Pinned names» is read from the glossary");
        s.Entries.Should().Contain(e => e.Kind == TerminologyKind.PinnedName && e.Term == "Skolenaervaer.Submit" || e.Kind == TerminologyKind.PinnedName && e.Term == "korrelasjonId");
        var terms = new ProjectTerminology(s.Entries);
        RoundTrip("Submit the Skolenaervaer report", terms).Should().Be("Submit the Skolenærvær report");
    }
}
