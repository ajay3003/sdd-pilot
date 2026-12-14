using System.Collections.Concurrent;
using Microsoft.Playwright;

namespace BirkNext.E2E.Runtime.SignIn;

/// <summary>
/// The real sign-in page: a fresh, headless Chromium context of its own (no profile, so no Windows single sign-on). Entra's authorize requests
/// are rewritten by <see cref="E2eFreshSignIn.Rewrite"/>; the bearer the application sends to its own <c>/api/…</c> calls is recorded per area.
/// Only element ids and visible text are read; nothing is clicked except the username/password submit and «Stay signed in? → No».
/// Not exercised against real Entra by BirkNext's own tests (stand-ins only); it runs in the M2lbE2eTests pipeline.
/// </summary>
public sealed class PlaywrightSignInPage : IE2eSignInPage
{
    private const string UsernameField = "input[name='loginfmt'], input[type='email']";
    private const string PasswordField = "input[name='passwd'], input[type='password']";
    private const string Submit = "#idSIButton9, input[type='submit'], button[type='submit']";
    private const string StaySignedInNo = "#idBtn_Back, #declineButton, button[data-testid='secondaryButton'], input[type='button'][value='No'], input[type='button'][value='Nei']";

    private readonly IPlaywright _playwright;
    private readonly IBrowser _browser;
    private readonly IPage _page;
    private readonly string _apiHost;
    private readonly ConcurrentDictionary<string, string> _tokens = new(StringComparer.Ordinal);

    private PlaywrightSignInPage(IPlaywright playwright, IBrowser browser, IPage page, string apiHost)
    {
        (_playwright, _browser, _page, _apiHost) = (playwright, browser, page, apiHost);
    }

    public static async Task<PlaywrightSignInPage> CreateAsync(string apiBaseUrl, string testAccount)
    {
        var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        var context = await browser.NewContextAsync();
        await context.RouteAsync(url => E2eFreshSignIn.IsAuthorize(url, E2eFreshSignIn.IsEntraHost), async route =>
        {
            string rewritten;
            try { rewritten = E2eFreshSignIn.Rewrite(route.Request.Url, testAccount, out _); }
            catch (UriFormatException) { await route.ContinueAsync(); return; }
            await route.ContinueAsync(new RouteContinueOptions { Url = rewritten });
        });
        var page = await context.NewPageAsync();
        var signIn = new PlaywrightSignInPage(playwright, browser, page, new Uri(apiBaseUrl).Host);
        page.Request += (_, request) => signIn.Observe(request);
        return signIn;
    }

    private void Observe(IRequest request)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) || !string.Equals(uri.Host, _apiHost, StringComparison.OrdinalIgnoreCase)) return;
        if (!request.Headers.TryGetValue("authorization", out var header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return;
        if (E2eApiArea.Key(uri) is { } area) _tokens[area] = header["Bearer ".Length..].Trim();
    }

    public Task GotoAsync(string url, CancellationToken ct) => _page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

    public async Task<E2eSignInScreen> ReadAsync(CancellationToken ct)
    {
        try { await _page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions { Timeout = 10_000 }); }
        catch (TimeoutException) { }
        var url = _page.Url;
        var text = await _page.Locator("body").InnerTextAsync(new LocatorInnerTextOptions { Timeout = 5_000 });
        var markers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in E2eSignInScreens.ChallengeMarkers)
            if (await _page.Locator($"#{id}").IsVisibleAsync()) markers.Add(id);
        return new E2eSignInScreen(url, E2eFreshSignIn.IsEntraHost(url), await _page.Locator(UsernameField).First.IsVisibleAsync(),
            await _page.Locator(PasswordField).First.IsVisibleAsync(), text, markers);
    }

    public async Task ActAsync(E2eSignInAction action, string? value, CancellationToken ct)
    {
        switch (action)
        {
            case E2eSignInAction.Username:
                await _page.Locator(UsernameField).First.FillAsync(value ?? "");
                await _page.Locator(Submit).First.ClickAsync();
                break;
            case E2eSignInAction.Password:
                await _page.Locator(PasswordField).First.FillAsync(value ?? "");
                await _page.Locator(Submit).First.ClickAsync();
                break;
            case E2eSignInAction.StaySignedInNo:
                await _page.Locator(StaySignedInNo).First.ClickAsync();
                break;
        }
    }

    public async Task<IReadOnlyDictionary<string, string>> ObservedTokensAsync(TimeSpan limit, CancellationToken ct)
    {
        var until = DateTimeOffset.UtcNow + limit;
        while (_tokens.IsEmpty && DateTimeOffset.UtcNow < until) await Task.Delay(250, ct);
        return new Dictionary<string, string>(_tokens, StringComparer.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
    }
}
