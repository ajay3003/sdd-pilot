using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-07 (user: «Tilgang og miljø suggests Dev-miljø, but we have QA miljø activated in system settings»): the active Target Environment is
/// what «Tilgang og miljø» suggests; an environment the case text names is pointed out, never suggested over it.
/// </summary>
public sealed class CaseFillEnvironmentTests
{
    private static P.CaseForm Form(string step) => new() { Title = "Send inn rapport", Steps = [new P.StepRow { Action = step, Expected = "Rapporten er lagret" }] };

    private static CaseFillSuggestions.Suggestion? Env(P.CaseForm form, (string, string?)? active) =>
        CaseFillSuggestions.For(form, "M2LB", activeEnvironment: active).FirstOrDefault(s => s.Key == CaseFillSuggestions.EnvironmentPrerequisitesKey);

    [Fact]
    public void The_active_environment_is_suggested_even_when_a_step_names_another()
    {
        var s = Env(Form("Logg inn i DEV som rapportør"), ("M2LB QA", CaseFillSuggestions.KindLabel(FrontendEnvironmentType.QA)));
        s!.Value.Should().Be("QA-miljøet");
        s.Basis.Should().Contain("aktivt miljø i System Settings").And.Contain("Steg 1 nevner DEV");
    }

    [Fact]
    public void A_text_that_names_the_active_environment_raises_no_warning()
    {
        var s = Env(Form("Logg inn i QA som rapportør"), ("Felles test", CaseFillSuggestions.KindLabel(FrontendEnvironmentType.QA)));
        s!.Value.Should().Be("QA-miljøet (Felles test)");
        s.Basis.Should().Be("aktivt miljø i System Settings");
    }

    [Fact]
    public void Without_an_active_environment_the_text_is_still_read()
    {
        Env(Form("Logg inn i DEV som rapportør"), null)!.Value.Should().Be("DEV-miljøet");
    }

    [Fact]
    public void A_filled_in_field_gets_no_suggestion()
    {
        var form = Form("Logg inn");
        form.EnvironmentPrerequisites = "TT02";
        Env(form, ("M2LB QA", "QA")).Should().BeNull();
    }
}
