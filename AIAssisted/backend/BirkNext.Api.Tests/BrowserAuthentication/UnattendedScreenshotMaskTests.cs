using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.BrowserAuthentication;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace BirkNext.Api.Tests.BrowserAuthentication;

/// <summary>
/// 2026-12-14 (screenshots could show another person's e-mail address): the one masking rule — C# <see cref="BrowserAuthenticationText.MaskAccounts"/>
/// and the page script every unattended-login screenshot goes through — gives the same output for the same input; the page is masked when it is
/// screenshotted and put back after; a page that cannot be masked gets no screenshot. The browser tests use the real headless Chromium on pages
/// set from the test (no server, no Entra ID); gated like the other real-browser tests (RUN_EXTERNAL_FRONTEND_QUALITY_TESTS=true).
/// </summary>
[Trait("Category", "FrontendBrowserRuntimeIntegration")]
public sealed class UnattendedScreenshotMaskTests : IAsyncLifetime
{
    private const string Test = "testbruker01@bufdir.no";
    private const string Other = "windows.bruker@bufdir.no";
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-shotmask-" + Guid.NewGuid().ToString("N"));

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        (_playwright, _browser) = await new PlaywrightUnattendedLoginBrowserLauncher().LaunchAsync(UnattendedLoginBrowser.Chromium, UnattendedLoginBrowser.Chromium, default);
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null) await _browser.CloseAsync();
        _playwright?.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    // ── The shared rule (no browser) ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheTestIdentity_IsComparedIgnoringTheCaseOfAtoZOnly_AndAnotherAddressBecomesItsDomain()
    {
        BrowserAuthenticationText.IsTestIdentity("TestBruker01@BUFDIR.no", "  testbruker01@bufdir.no ").Should().BeTrue();
        BrowserAuthenticationText.IsTestIdentity(Other, Test).Should().BeFalse();
        BrowserAuthenticationText.IsTestIdentity(Test, null).Should().BeFalse();
        BrowserAuthenticationText.IsTestIdentity(Test, "").Should().BeFalse();
        BrowserAuthenticationText.SameAddress("Sara@x.no", "ſara@x.no").Should().BeFalse("only a–z fold; the long s is not «S» here, nor in the browser");
        BrowserAuthenticationText.OtherAccountText("bufdir.no").Should().Be("a different account (@bufdir.no)");
        BrowserAuthenticationText.MaskAccounts($"{Other} og {Test.ToUpperInvariant()}", Test).Should().Be($"a different account (@bufdir.no) og {Test.ToUpperInvariant()}");
    }

    public static TheoryData<string, string?> Inputs => new()
    {
        { $"Trenger mer informasjon for {Other}", Test },
        { $"{Other} · Trenger mer informasjon · {Test}", Test },
        { $"{Test.ToUpperInvariant()} and {Other.ToUpperInvariant()}", Test },
        { $"Logg på som {Test}", $"  {Test}\t" },
        { "a.b+c_d%e'f-g@sub.domain.example.com, x@y.io;z@w.no", Test },
        { "kari.nordmann@bufdir.no.", null },
        { "kari.nordmann@bufdir.no", "" },
        { "no address here — Ikke deg? Bruk en annen konto", Test },
        { "a different account (@bufdir.no) stays as it is", Test },
        { "user@host (no top-level domain) and 1@2.3 and a@b.c", Test },
        { "æøå@bufdir.no and per@bufdir.no and per@bufdir.nø", Test },
        { "ſara@x.no and sara@x.no", "Sara@x.no" },
        { "TESTBRUKER01@bufdir.nox", Test },
        { "<b>windows.bruker@bufdir.no</b>\nwindows.bruker@bufdir.no", "windows.bruker@bufdir.no" },
        { "", Test },
    };

    /// <summary>C# and the page script mask the same text the same way: the browser runs <see cref="UnattendedScreenshotMask.MaskTextFunction"/>
    /// with the pattern and wording C# gives it, and the test identity trimmed, as a screenshot does.</summary>
    [Theory]
    [MemberData(nameof(Inputs))]
    public async Task TheBrowsersMasking_IsTheSameAsTheCSharpRule(string text, string? identity)
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var page = await _browser!.NewPageAsync();
        var js = await page.EvaluateAsync<string>($"([t, p, i, f]) => ({UnattendedScreenshotMask.MaskTextFunction})(t, p, i, f)",
            new object[] { text, BrowserAuthenticationText.EmailPatternText, identity?.Trim() ?? "", BrowserAuthenticationText.OtherAccountFormat });
        js.Should().Be(BrowserAuthenticationText.MaskAccounts(text, identity));
        await page.CloseAsync();
    }

    private const string Page = $"""
        <html><head><title>Velg en konto</title></head><body>
        <h1>Trenger mer informasjon for {Other}</h1>
        <div class='tile' title='Konto {Other}'>{Other}<img alt='Bilde av {Other}' src='data:,'></div>
        <input id='shown' type='text' value='{Other}' placeholder='{Other}'>
        <input id='hidden' type='hidden' value='{Other}'>
        <textarea id='notes'>{Other}</textarea>
        <button aria-label='Bytt fra {Other}'>Bytt</button>
        <p>Testkonto: {Test}</p>
        <iframe srcdoc="<p>I rammen: {Other}</p>"></iframe>
        </body></html>
        """;

    [Fact]
    public async Task AScreenshot_IsTakenOfTheMaskedPage_SavedAsPng_AndThePageIsPutBackAfter()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var page = await _browser!.NewPageAsync();
        await page.SetContentAsync(Page);
        await page.FillAsync("#shown", $"typed {Other}");
        var before = await StateAsync(page);
        string? atShot = null;
        UnattendedScreenshotMask.AtScreenshot.Value = async p => atShot = await StateAsync(p);
        bool saved;
        var path = Path.Combine(_dir, "shot.png");
        try { saved = await UnattendedScreenshotMask.ScreenshotAsync(page, path, Test); }
        finally { UnattendedScreenshotMask.AtScreenshot.Value = null; }

        saved.Should().BeTrue();
        File.ReadAllBytes(path).Take(4).Should().Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        atShot.Should().NotBeNull();
        atShot!.Replace($"hidden={Other}", "").Should().NotContain(Other, "nothing shown carries the other address when screenshotted");
        atShot.Should().Contain("Trenger mer informasjon for a different account (@bufdir.no)").And.Contain("title=Konto a different account (@bufdir.no)")
            .And.Contain("alt=Bilde av a different account (@bufdir.no)").And.Contain("value=typed a different account (@bufdir.no)")
            .And.Contain("placeholder=a different account (@bufdir.no)").And.Contain("aria-label=Bytt fra a different account (@bufdir.no)")
            .And.Contain("textarea=a different account (@bufdir.no)").And.Contain("I rammen: a different account (@bufdir.no)").And.Contain($"Testkonto: {Test}");
        atShot.Should().Contain($"hidden={Other}", "a hidden input is not shown and is never touched (it may be posted)");
        (await StateAsync(page)).Should().Be(before, "the page is put back exactly, so the flow reads the real text after the screenshot");
        await page.CloseAsync();
    }

    [Fact]
    public async Task APageWhoseFrameCannotBeMasked_GetsNoScreenshot_AndIsLeftAsItWas()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var page = await _browser!.NewPageAsync();
        await page.SetContentAsync(Page);
        // The frame's own script forbids changing its text: the masking fails there (after the main document was masked).
        var frame = page.Frames.Single(f => f != page.MainFrame);
        await frame.EvaluateAsync("() => Object.defineProperty(Text.prototype, 'nodeValue', { configurable: true, get() { return this.data; }, set(v) { throw new Error('read-only text'); } })");
        var before = await StateAsync(page);
        var probed = false;
        UnattendedScreenshotMask.AtScreenshot.Value = _ => { probed = true; return Task.CompletedTask; };
        bool saved;
        var path = Path.Combine(_dir, "withheld.png");
        try { saved = await UnattendedScreenshotMask.ScreenshotAsync(page, path, Test); }
        finally { UnattendedScreenshotMask.AtScreenshot.Value = null; }

        saved.Should().BeFalse("other accounts could not be hidden in the frame");
        File.Exists(path).Should().BeFalse();
        probed.Should().BeFalse("no screenshot is taken");
        (await StateAsync(page)).Should().Be(before, "what was masked is put back");
        await page.CloseAsync();
    }

    [Fact]
    public async Task APageThatShowsAnAddressAfterItWasMasked_GetsNoScreenshot()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var page = await _browser!.NewPageAsync();
        await page.SetContentAsync(Page);
        // The page changes while it is screenshotted: a new line with the other address (here added by the test at screenshot time).
        UnattendedScreenshotMask.AtScreenshot.Value = p => p.EvaluateAsync($"() => document.body.append('Ny: {Other}')");
        bool saved;
        var path = Path.Combine(_dir, "changed.png");
        try { saved = await UnattendedScreenshotMask.ScreenshotAsync(page, path, Test); }
        finally { UnattendedScreenshotMask.AtScreenshot.Value = null; }

        saved.Should().BeFalse("an address appeared after masking");
        File.Exists(path).Should().BeFalse();
        await page.CloseAsync();
    }

    /// <summary>Every frame's visible text and the values a screenshot shows, labelled, plus the hidden input (never shown).</summary>
    private static async Task<string> StateAsync(IPage page)
    {
        var parts = new List<string>();
        foreach (var frame in page.Frames)
            parts.Add(await frame.EvaluateAsync<string>("""
                () => {
                  const out = [document.body ? document.body.innerText : ''];
                  for (const el of document.querySelectorAll('*')) {
                    for (const a of ['title', 'aria-label', 'alt', 'placeholder']) if (el.hasAttribute(a)) out.push(a + '=' + el.getAttribute(a));
                    if (el.tagName === 'INPUT') out.push(el.type === 'hidden' ? 'hidden=' + el.value : 'value=' + el.value + ' attr=' + el.getAttribute('value'));
                    if (el.tagName === 'TEXTAREA') out.push('textarea=' + el.value);
                  }
                  return out.join('\n');
                }
                """));
        return string.Join("\n---\n", parts);
    }
}
