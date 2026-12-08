using FluentAssertions;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>«Tips før testen kjøres» (Planlegg v4, 2026-11-26; plain words 2026-12-07): a warning with the reason, never a rewrite and never invented details.</summary>
public sealed class StepQualityWarningTests
{
    [Fact]
    public void Generic_or_open_actions_and_unobservable_results_are_flagged_with_their_reason()
    {
        P.StepWarning("Trigger and observe: the record is processed.", "It works")!.Should().HaveCount(2)
            .And.Contain(r => r.StartsWith("Skriv nøyaktig hva testeren gjør")).And.Contain(r => r.StartsWith("«Forventet resultat» sier ikke hva testeren skal se"));
        P.StepWarning("The record is processed (the action that makes this happen in the test environment must be specified).", "Posten lagres med status Venter i Barn-tabellen")!
            .Should().ContainSingle().Which.Should().StartWith("Spesifikasjonen sier ikke hvordan");
        P.StepWarning("", "Rapporten vises")!.Should().ContainSingle().Which.Should().StartWith("Skriv hva testeren gjør");
        P.StepWarning("Åpne rapportlisten som saksbehandler", "")!.Should().ContainSingle().Which.Should().StartWith("Skriv hva testeren skal se");
    }

    [Fact]
    public void A_concrete_step_and_an_empty_row_get_no_warning()
    {
        P.StepWarning("Send inn rapporten med en gyldig periode i skjemaet", "Rapporten vises i listen med status Mottatt").Should().BeNull();
        P.StepWarning("PUT /innmating/inngrep/42 med BarnId = null", "HTTP 202 og hendelsen er ikke synlig i GraphQL").Should().BeNull();
        P.StepWarning("", "").Should().BeNull("an empty new row is not a quality problem yet");
    }

    [Fact]
    public void The_warnings_use_plain_words_and_give_an_example()
    {
        var all = P.StepWarning("Trigger and observe", "OK")!.Concat(P.StepWarning("Process the record (must be specified)", "")!).ToList();
        all.Should().NotContain(r => r.Contains("konkretiser") || r.Contains("observerbar") || r.Contains("utløses"));
        all.Where(r => r.Contains("Eksempel:")).Should().HaveCountGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void A_step_that_says_what_happens_instead_of_what_the_tester_does_is_flagged()
    {
        P.StepWarning("Forsiden lastes.", "Forsiden viser tre kort med tall øverst")!.Should().ContainSingle().Which.Should().StartWith("Steget sier hva som skjer");
        P.StepWarning("The page loads", "The summary section is shown at the top of the page")!.Should().ContainSingle().Which.Should().StartWith("Steget sier hva som skjer");
        P.StepWarning("Åpne forsiden", "Forsiden viser tre kort med tall øverst").Should().BeNull("an action is what a step should say");
        P.StepWarning("Logg inn og åpne forsiden", "Forsiden viser tre kort med tall øverst").Should().BeNull();
    }
}
