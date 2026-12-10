using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.Api.Services.Seeding;
using BirkNext.BrowserAuthentication;
using BirkNext.Seeding;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BirkNext.Api.Tests.BrowserAuthentication;

/// <summary>2026-12-10 (user: «Is it possible to seed Unattended login setup?»; «We have shared seeding logic»): the unattended login seed follows
/// the shared seeding rule — seeded once without a password, a removal stays removed, Restore missing adds it back, Reset to default keeps a
/// password a person entered.</summary>
public sealed class UnattendedLoginSeedTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-unattended-seed-" + Guid.NewGuid().ToString("N"));
    private readonly UnattendedLoginStore _store;
    private readonly UnattendedLoginSeedSource _source;
    private readonly UnattendedLoginService _service;

    public UnattendedLoginSeedTests()
    {
        _store = new UnattendedLoginStore(_dir);
        _source = new UnattendedLoginSeedSource(_store);
        _service = new UnattendedLoginService(_store, new UnattendedLoginRunner(new NoBrowser(), NullLogger<UnattendedLoginRunner>.Instance), TimeProvider.System,
            NullLogger<UnattendedLoginService>.Instance);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class NoBrowser : IUnattendedLoginBrowserLauncher
    {
        public Task<(Microsoft.Playwright.IPlaywright Playwright, Microsoft.Playwright.IBrowser Browser)> LaunchAsync(CancellationToken ct) => throw new InvalidOperationException();
    }

    [Fact]
    public void The_seed_is_the_QA_application_and_test_identity_switched_off_without_a_password()
    {
        _source.Ensure().Should().Be(1);

        var view = _service.View();
        view.Configured.Should().BeTrue();
        view.Enabled.Should().BeFalse("nothing can sign in before a person enters the password");
        view.Provider.Should().Be(UnattendedLoginProvider.MicrosoftEntraId);
        view.LoginUrl.Should().Be("https://m2lbqa.bufetat.no");
        view.TestIdentity.Should().Be("testbruker01@bufdir.no");
        view.CredentialConfigured.Should().BeFalse("a secret is never seeded");
        view.SeededAt.Should().NotBeNull();
        _source.Ensure().Should().Be(0, "the seed applies once");
    }

    [Fact]
    public void A_removed_configuration_stays_removed_until_Restore_missing()
    {
        _source.Ensure();
        _service.Clear();
        _source.Ensure().Should().Be(0);
        _service.View().Configured.Should().BeFalse();

        var sets = _source.SetsAsync(new SeedScope(), default).Result;
        sets.Should().ContainSingle().Which.Missing.Should().Be(1);
        var restored = _source.RunAsync(UnattendedLoginSeedSource.Key, SeedAction.RestoreMissing, new SeedScope(), "tester", default).Result!;
        restored.Count.Should().Be(1);
        _service.View().LoginUrl.Should().Be("https://m2lbqa.bufetat.no");
    }

    [Fact]
    public void A_configuration_set_up_by_a_person_is_never_overwritten_by_the_seed()
    {
        _service.Save(new SaveUnattendedLoginRequest
        {
            Provider = UnattendedLoginProvider.MicrosoftEntraId, LoginUrl = "https://app.example.test", LoginName = "testbruker01@bufdir.no", Password = "fake-pw-1", Enabled = true,
        }).Errors.Should().BeEmpty();

        _source.Ensure().Should().Be(0);
        _service.View().LoginUrl.Should().Be("https://app.example.test");
        _service.View().SeededAt.Should().BeNull();
    }

    [Fact]
    public void Reset_to_default_puts_BirkNexts_values_back_and_keeps_the_password()
    {
        _source.Ensure();
        _service.Save(new SaveUnattendedLoginRequest
        {
            Provider = UnattendedLoginProvider.MicrosoftEntraId, LoginUrl = "https://m2lbdev.bufetat.no", LoginName = "testbruker01@bufdir.no", Password = "fake-pw-1", Enabled = true,
        }).Errors.Should().BeEmpty();
        _source.SetsAsync(new SeedScope(), default).Result.Single().Edited.Should().Be(1);

        _source.RunAsync(UnattendedLoginSeedSource.Key, SeedAction.ResetToDefault, new SeedScope(), "tester", default).Result!.Message.Should().Contain("kept");

        var view = _service.View();
        view.LoginUrl.Should().Be("https://m2lbqa.bufetat.no");
        view.CredentialConfigured.Should().BeTrue();
        view.Enabled.Should().BeTrue("the person's on/off choice is theirs");
        _source.SetsAsync(new SeedScope(), default).Result.Single().Edited.Should().Be(0);
    }
}
