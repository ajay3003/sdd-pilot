namespace BirkNext.E2E.Runtime.SignIn;

/// <summary>Which field the sign-in fills or which button it presses. There is deliberately no field for an MFA code or a «skip» button.</summary>
public enum E2eSignInAction { Username, Password, StaySignedInNo }

/// <summary>
/// The browser the hidden sign-in drives. <see cref="PlaywrightSignInPage"/> is the real one (headless Chromium); tests use a stand-in Entra.
/// The page routes Entra's authorize request through <see cref="E2eFreshSignIn.Rewrite"/> and records the bearer the application sends per API area.
/// </summary>
public interface IE2eSignInPage : IAsyncDisposable
{
    Task GotoAsync(string url, CancellationToken ct);
    Task<E2eSignInScreen> ReadAsync(CancellationToken ct);
    Task ActAsync(E2eSignInAction action, string? value, CancellationToken ct);
    /// <summary>Waits until the application has called at least one API (or <paramref name="limit"/> passes) and returns area → token.</summary>
    Task<IReadOnlyDictionary<string, string>> ObservedTokensAsync(TimeSpan limit, CancellationToken ct);
}

public sealed record E2eSignInResult(bool SignedIn, E2eSignInStop Stop, string Sentence, IReadOnlyDictionary<string, string> Tokens, IReadOnlyList<string> Diagnostics)
{
    public E2eBlockCause Cause => SignedIn ? E2eBlockCause.None : E2eBlockCause.SignIn;
}

/// <summary>
/// The hidden Entra sign-in as the test account (design section 7). Fresh sign-in (prompt=login + login_hint, done by the page's route), the
/// username, the password from <c>E2E_TEST_PASSWORD</c> only, «Stay signed in?» answered «No»; any MFA, proof-up or Conditional Access screen
/// stops it with its cause by name. Afterwards every token must be the test account's, else none is used. The password is never logged.
/// </summary>
public sealed class E2eHiddenSignIn(IE2eSignInPage page, string testAccount, string password)
{
    public const int MaxScreens = 12;
    public static readonly TimeSpan ObserveFor = TimeSpan.FromSeconds(20);

    public async Task<E2eSignInResult> SignInAsync(string frontendUrl, CancellationToken ct)
    {
        var diagnostics = new List<string> { $"Fersk pålogging som {testAccount} (prompt=login, login_hint); Windows-pålogging ignoreres." };
        E2eSignInResult Stop(E2eSignInStop stop, E2eSignInScreen? screen = null)
        {
            if (screen is not null)
            {
                var (request, correlation, code) = E2eSignInScreens.Details(screen.Text);
                if (code is not null) diagnostics.Add($"Entra-feilkode AADSTS{code}");
                if (request is not null) diagnostics.Add($"Request Id {request}");
                if (correlation is not null) diagnostics.Add($"Correlation Id {correlation}");
                var shown = E2eMasking.MaskAccounts(string.Join(' ', System.Text.RegularExpressions.Regex.Matches(screen.Text, E2eMasking.EmailPatternText).Select(m => m.Value).Distinct()), testAccount);
                diagnostics.Add(shown.Length > 0 ? $"Entra spurte om: {shown}" : "Entra viste ingen konto på skjermen");
            }
            diagnostics.Add($"Stoppet: {E2eSignInScreens.Sentence(stop)}");
            return new(false, stop, E2eSignInScreens.Sentence(stop), new Dictionary<string, string>(), diagnostics);
        }

        await page.GotoAsync(frontendUrl, ct);
        bool typedUsername = false, typedPassword = false;
        for (var i = 0; i < MaxScreens; i++)
        {
            var screen = await page.ReadAsync(ct);
            if (!screen.OnEntra)
            {
                if (!typedPassword && i == 0) diagnostics.Add("Appen sendte ikke videre til Entra med en gang; venter på API-kall.");
                return await TokensAsync(diagnostics, Stop, ct);
            }
            var challenge = E2eSignInScreens.Classify(screen);
            if (challenge != E2eSignInStop.None) return Stop(challenge, screen);
            if (screen.UsernameField && !typedUsername)
            {
                await page.ActAsync(E2eSignInAction.Username, testAccount, ct);
                typedUsername = true;
                continue;
            }
            if (screen.PasswordField && !typedPassword)
            {
                await page.ActAsync(E2eSignInAction.Password, password, ct);
                typedPassword = true;
                continue;
            }
            if (screen.PasswordField && typedPassword) return Stop(E2eSignInStop.WrongPassword, screen);
            if (E2eSignInScreens.StaySignedInText.IsMatch(screen.Text))
            {
                await page.ActAsync(E2eSignInAction.StaySignedInNo, null, ct);
                continue;
            }
            return Stop(E2eSignInStop.UnknownScreen, screen);
        }
        return Stop(E2eSignInStop.Timeout);
    }

    private async Task<E2eSignInResult> TokensAsync(List<string> diagnostics, Func<E2eSignInStop, E2eSignInScreen?, E2eSignInResult> stop, CancellationToken ct)
    {
        var seen = await page.ObservedTokensAsync(ObserveFor, ct);
        if (seen.Count == 0) return stop(E2eSignInStop.NoApiCall, null);
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (area, token) in seen)
        {
            if (E2eAccount.Of(token) is { } account && !E2eAccount.IsTestAccount(account, testAccount))
            {
                diagnostics.Add($"Token for {area} var for {E2eMasking.MaskAccounts(account, testAccount)}; ikke brukt.");
                continue;
            }
            kept[area] = token;
        }
        if (kept.Count == 0) return stop(E2eSignInStop.OtherAccount, null);
        diagnostics.Add($"Logget inn som {testAccount}; token for {string.Join(", ", kept.Keys.Order(StringComparer.Ordinal))}.");
        return new(true, E2eSignInStop.None, "Logget inn.", kept, diagnostics);
    }
}

/// <summary>Tokens from one hidden sign-in. An area the application did not call uses the newest token of another area (as BirkNext does).</summary>
public sealed class E2eSignInTokenSource(Func<CancellationToken, Task<E2eSignInResult>> signIn) : IE2eTokenSource
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private E2eSignInResult? _result;

    public async Task<E2eToken> GetAsync(string apiArea, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { _result ??= await signIn(ct); }
        finally { _gate.Release(); }
        if (!_result.SignedIn) return E2eToken.Blocked(E2eBlockCause.SignIn, _result.Sentence);
        var key = apiArea.TrimEnd('/').ToLowerInvariant();
        if (_result.Tokens.TryGetValue(key, out var token)) return new E2eToken(token);
        return _result.Tokens.Count > 0 ? new E2eToken(_result.Tokens.Last().Value) : E2eToken.Blocked(E2eBlockCause.SignIn, E2eSignInScreens.Sentence(E2eSignInStop.NoApiCall));
    }

    public IReadOnlyList<string> Diagnostics => _result?.Diagnostics ?? [];
}
