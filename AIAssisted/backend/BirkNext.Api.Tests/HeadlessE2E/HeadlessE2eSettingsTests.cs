using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.E2E.Generator;
using BirkNext.HeadlessE2E;
using FluentAssertions;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>2026-12-14 Headless E2E «Oppsett» and «Flyter»: defaults, validation (production never), inputs from Test Data (B022-0059).</summary>
public sealed class HeadlessE2eSettingsTests : IDisposable
{
    private readonly HeadlessE2eFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public void A_new_store_has_the_decided_defaults()
    {
        var state = new HeadlessE2eState();
        state.RepositoryUrl.Should().Be("https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests");
        state.TargetBranch.Should().Be("main");
        state.VariableGroup.Should().Be("M2lbE2eTests");
        state.RoleConfirmedByUser.Should().BeTrue("the user confirmed testbruker01 sees B022-0059 in QA (2026-12-14)");
        HeadlessE2eService.RepositoryName(state.RepositoryUrl).Should().Be("M2lbE2eTests");
    }

    [Fact]
    public void Settings_show_the_unattended_test_identity_and_never_a_password()
    {
        var settings = _f.Service.Settings();
        settings.TestAccountFromUnattendedLogin.Should().Be("testbruker01@example.no");
        settings.ReadOnlyLocked.Should().BeTrue();
        settings.WorkingFolder.Should().StartWith(_f.Store.Folder);
        typeof(HeadlessE2eSettingsView).GetProperties().Select(p => p.Name).Should().NotContain(n => n.Contains("Password") || n.Contains("Pat") || n.Contains("Token"));
    }

    [Theory]
    [InlineData("Production", "https://m2lb.example.no", "https://api.example.no")]
    [InlineData("QA", "https://m2lb-prod.example.no", "https://api-qa.example.no")]
    [InlineData("RC", "https://m2lb-rc.example.no", "https://api-rc.example.no")]
    [InlineData("Custom", "https://x.example.no", "https://y.example.no")]
    public void A_production_or_unknown_environment_cannot_be_chosen(string type, string frontend, string api)
    {
        var (saved, errors) = _f.Service.SaveSettings(new(HeadlessE2eNames.DefaultRepositoryUrl, "main", "M2lbE2eTests", null, new("p", "Miljø", type, frontend, api), true));
        saved.Should().BeNull();
        errors.Should().ContainSingle(e => e.Contains("kan ikke brukes"));
    }

    [Theory]
    [InlineData("https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests", true)]
    [InlineData("https://smidig.visualstudio.com/Testdokumentasjon/_git/M2lbE2eTests", true)]
    [InlineData("https://user:secret@dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests", false)]
    [InlineData("http://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests", false)]
    [InlineData("https://github.com/x/M2lbE2eTests", false)]
    [InlineData("M2lbE2eTests", false)]
    public void Only_an_Azure_DevOps_address_without_credentials_or_a_local_folder_is_accepted(string url, bool valid) =>
        HeadlessE2eService.ValidRepository(url).Should().Be(valid);

    [Fact]
    public void Valid_settings_are_saved_and_a_password_like_account_is_refused()
    {
        var (saved, errors) = _f.Service.SaveSettings(new(_f.Remote, "main", "Min gruppe", "testbruker01@example.no", new("qa", "M2LB QA", "QA", "https://m2lb-qa.example.no", "https://m2lb-qa.example.no"), false));
        errors.Should().BeEmpty();
        saved!.VariableGroup.Should().Be("Min gruppe");
        _f.Store.Read().RoleConfirmedByUser.Should().BeFalse();
        _f.Service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", "Passord123!", null, true)).Errors.Should().ContainSingle(e => e.Contains("Testkontoen"));
    }

    [Fact]
    public void The_flow_reads_B022_0059_from_Test_Data()
    {
        var flow = _f.Service.FlowViews().Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Name.Should().Be("Barneprofil");
        flow.Classification.Should().Be("Leser bare");
        flow.Inputs.Single(i => i.Key == "child.birkId").Value.Should().Be("B022-0059");
        flow.Inputs.Single(i => i.Key == "child.barnRegistreringId").Value.Should().Be("04cc7cef-923b-39a9-c5cc-e9b681bef83a");
        flow.Problems.Should().BeEmpty();
        flow.NotCovered.Should().ContainSingle(n => n.Name.Contains("Henvisning"));
        _f.Service.GenerationProblems().Should().BeEmpty();
    }

    [Fact]
    public void Without_Test_Data_or_a_QA_environment_nothing_is_generated_and_the_reason_is_plain()
    {
        using var empty = new HeadlessE2eFixture(seedTestData: false);
        empty.Store.Update(s => s with { Target = null });
        var problems = empty.Service.GenerationProblems();
        problems.Should().Contain(p => p.Contains("qa-testbarn") && p.Contains("finnes ikke"));
        problems.Should().Contain(p => p.Contains("Velg et QA-miljø som aktivt i Target Environments"));
        empty.Service.PrepareAsync(default).Result.State.Should().Be(HeadlessE2ePrepareState.Refused);
    }
}
