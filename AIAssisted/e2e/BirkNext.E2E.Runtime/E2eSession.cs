using BirkNext.E2E.Runtime.SignIn;

namespace BirkNext.E2E.Runtime;

/// <summary>
/// The entry point the generated tests call. One hidden sign-in per test run, shared by every flow. Reads the environment key from
/// <c>E2E_ENVIRONMENT</c> (default «qa»), the test data from <c>testdata/qa.json</c> next to the test assembly, and the test account's password
/// only from <c>E2E_TEST_PASSWORD</c> (a secret pipeline variable). The password is never written or logged.
/// </summary>
public static class E2eSession
{
    public const string EnvironmentVariable = "E2E_ENVIRONMENT";
    public const string PasswordVariable = "E2E_TEST_PASSWORD";
    public const string TestDataPath = "testdata/qa.json";

    private static readonly object Gate = new();
    private static E2eSignInTokenSource? _tokens;
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static async Task<E2eFlowResult> RunAsync(E2eFlow flow, CancellationToken ct, Action<string>? output = null)
    {
        var file = Path.Combine(AppContext.BaseDirectory, TestDataPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(file))
            return Blocked(flow, E2eBlockCause.Environment, $"Fant ikke {TestDataPath}. Generer testene på nytt i BirkNext.", output);
        var data = E2eTestDataFile.Load(file);
        var key = Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } k ? k.Trim().ToLowerInvariant() : "qa";
        var target = data.Target(key);
        var safety = E2eProductionGuard.Evaluate(target);
        if (!safety.Allowed || target is null) return Blocked(flow, E2eBlockCause.Environment, safety.Reason, output);
        if (Environment.GetEnvironmentVariable(PasswordVariable) is not { Length: > 0 } password)
            return Blocked(flow, E2eBlockCause.SignIn, $"{PasswordVariable} er ikke satt: legg testkontoens passord inn som hemmelig verdi i variabelgruppen (Pipelines › Library), og gi pipelinen tilgang til gruppen.", output);

        var tokens = Tokens(target, password);
        var result = await new E2eRunner(Http, tokens, target, data.Inputs, output).RunAsync(flow, ct);
        if (result.Cause == E2eBlockCause.SignIn)
            foreach (var line in tokens.Diagnostics) output?.Invoke(E2eMasking.Mask(line, target.TestAccount));
        return result;
    }

    /// <summary>The one hidden sign-in of this test run (shared by read flows and integration flows' M2LB stages).</summary>
    internal static E2eSignInTokenSource Tokens(E2eTarget target, string password)
    {
        lock (Gate)
        {
            return _tokens ??= new E2eSignInTokenSource(async c =>
            {
                await using var page = await PlaywrightSignInPage.CreateAsync(target.ApiBaseUrl, target.TestAccount);
                return await new E2eHiddenSignIn(page, target.TestAccount, password).SignInAsync(target.FrontendUrl, c);
            });
        }
    }

    internal static HttpClient SharedHttp => Http;

    private static E2eFlowResult Blocked(E2eFlow flow, E2eBlockCause cause, string sentence, Action<string>? output)
    {
        var result = new E2eFlowResult(flow.FlowId, E2eOutcome.Blocked, cause, sentence,
            [.. flow.Steps.OrderBy(s => s.Number).Select(s => new E2eStepResult(s.Number, s.Name, E2eOutcome.NotRun, "Ikke kjørt: flyten ble blokkert før første steg."))]);
        foreach (var step in result.Steps) output?.Invoke(E2eMarkers.StepLine(flow.FlowId, step));
        output?.Invoke(result.SkipReason!);
        return result;
    }
}
