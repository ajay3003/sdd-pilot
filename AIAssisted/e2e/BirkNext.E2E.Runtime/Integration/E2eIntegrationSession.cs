using System.Collections.Concurrent;
using System.Globalization;

namespace BirkNext.E2E.Runtime;

/// <summary>
/// The entry point the generated integration tests call (category «Integrasjon», nightly only). Reads <c>testdata/qa.json</c> and the environment
/// (<c>E2E_ENVIRONMENT</c>), the ID-porten TEST client and the synthetic reporter from <c>IDPORTEN_TEST_*</c>, the synthetic child's identifier
/// from the variable qa.json names, and — only when a stage reads M2LB — the test account's password from <c>E2E_TEST_PASSWORD</c>. None of
/// these values is ever written or logged. One run at a time per child and period (<see cref="E2eRunLock"/>); the test period is the current
/// month up to today, and every run gets its own reference.
/// </summary>
public static class E2eIntegrationSession
{
    public static async Task<E2eFlowResult> RunAsync(E2eFlow flow, CancellationToken ct, Action<string>? output = null) =>
        await RunAsync(flow, Environment.GetEnvironmentVariable, TimeProvider.System, null, ct, output);

    /// <summary>The same run with the environment, the clock and (tests only) a stand-in behind the Altinn guard — never a real Altinn.</summary>
    public static async Task<E2eFlowResult> RunAsync(E2eFlow flow, Func<string, string?> environment, TimeProvider clock, HttpMessageHandler? altinnHandler,
        CancellationToken ct, Action<string>? output = null, string? testDataFile = null)
    {
        if (flow.Integration is not { } integration) return Blocked(flow, E2eBlockCause.Environment, "Testflyten er ikke en integrasjonsflyt.", output);
        var file = testDataFile ?? Path.Combine(AppContext.BaseDirectory, E2eSession.TestDataPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(file)) return Blocked(flow, E2eBlockCause.Environment, $"Fant ikke {E2eSession.TestDataPath}. Generer testene på nytt i BirkNext.", output);
        var data = E2eTestDataFile.Load(file);
        var key = environment(E2eSession.EnvironmentVariable) is { Length: > 0 } k ? k.Trim().ToLowerInvariant() : "qa";
        var target = data.Target(key);
        var safety = E2eProductionGuard.Evaluate(target);
        if (!safety.Allowed || target is null) return Blocked(flow, E2eBlockCause.Environment, safety.Reason, output);
        if (E2eAltinnGuard.TargetProblem(data.Altinn) is { } altinnProblem) return Blocked(flow, E2eBlockCause.Environment, altinnProblem, output);

        // The test data guard first: an ordinary QA child or a child not marked for integration flows never reaches Altinn.
        if (E2eIntegrationTestData.InputProblem("barnet", integration.Altinn.ChildInput, data.Inputs) is { } childProblem)
            return Blocked(flow, E2eBlockCause.TestData, childProblem, output);
        var child = data.Inputs[integration.Altinn.ChildInput];
        var settings = E2eIdPortenTestSettings.FromEnvironment(environment, out var problems);
        if (settings is null) return Blocked(flow, E2eBlockCause.SignIn, string.Join(" ", problems), output);
        var childIdentifier = E2eIdPortenTestSettings.Read(environment, child.IdentifierVariable!);
        if (E2eIntegrationTestData.ChildIdentifierProblem(child.Value, child.IdentifierVariable!, childIdentifier, null) is { } identifierProblem)
            return Blocked(flow, E2eBlockCause.TestData, identifierProblem, output);
        if (settings.IsReporter(childIdentifier))
            return Blocked(flow, E2eBlockCause.TestData, "Barnet kan ikke være innsenderens egen syntetiske person: innsenderen er aktøren i Altinn, barnet er skjemadata.", output);

        // M2LB is read as the test account only when a stage can be observed there.
        E2eRunner? m2lb = null;
        string? m2lbBlocked = null;
        if (integration.Stages.Any(s => s.Observer == E2eStageObserver.M2lbApi))
        {
            if (E2eIdPortenTestSettings.Read(environment, E2eSession.PasswordVariable) is { } password)
                m2lb = new E2eRunner(E2eSession.SharedHttp, E2eSession.Tokens(target, password), target, data.Inputs, output);
            else m2lbBlocked = $"{E2eSession.PasswordVariable} er ikke satt: M2LB-stadiet leses som testkontoen.";
        }

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var from = new DateOnly(today.Year, today.Month, 1);
        var reference = RunReference(clock);
        using var guarded = E2eAltinnGuardHandler.CreateClient(data.Altinn!, altinnHandler);
        await using var held = await E2eRunLock.AcquireAsync($"{child.Value}|{from:yyyy-MM}", ct);
        var context = new E2eIntegrationContext(target, data.Altinn!, data.Inputs, childIdentifier!, from, today, reference);
        var runner = new E2eIntegrationRunner(new E2eAltinnTt02Client(guarded), new E2eIdPortenTestSignIn(guarded, settings), m2lb, m2lbBlocked, context, clock,
            (delay, token) => Task.Delay(delay, clock, token), output);
        return await runner.RunAsync(flow, ct);
    }

    /// <summary>«bn-20261214-0300-1a2b3c4d»: the time of the run and a random part, so runs are kept apart in the results.</summary>
    public static string RunReference(TimeProvider clock) =>
        $"bn-{clock.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..8]}";

    private static E2eFlowResult Blocked(E2eFlow flow, E2eBlockCause cause, string sentence, Action<string>? output)
    {
        var units = flow.Integration?.Stages.OrderBy(s => s.Number).ToList() ?? [];
        var steps = units.Select(s => new E2eStepResult(s.Number, s.Name, s.Observable ? E2eOutcome.NotReached : s.UnreadOutcome,
            s.Observable ? "Ikke nådd: testflyten ble blokkert før første stadium." : s.UnreadText)).ToList();
        foreach (var step in steps) output?.Invoke(E2eMarkers.StepLine(flow.FlowId, step));
        var result = new E2eFlowResult(flow.FlowId, E2eOutcome.Blocked, cause, sentence, steps);
        output?.Invoke(result.SkipReason!);
        return result;
    }
}

/// <summary>
/// One integration run at a time per child and period inside a test run (a second waits for the first). Across pipeline runs the limit is the
/// pipeline itself: integration flows run only when Build.Reason is Schedule, once a night (azure-pipelines.yml); pull requests and runs started
/// by hand filter them out. A read-only Altinn check across processes was looked at (missing things 3.6) and is not possible with the evidence:
/// the app's API cannot list a party's instances, and the child and period are only inside each instance's form data (see the integration design).
/// </summary>
public static class E2eRunLock
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.Ordinal);

    public static async Task<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct)
    {
        var gate = Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        return new Release(gate);
    }

    /// <summary>Whether a run holds the lock for <paramref name="key"/> now (tests).</summary>
    public static bool IsHeld(string key) => Locks.TryGetValue(key, out var gate) && gate.CurrentCount == 0;

    private sealed class Release(SemaphoreSlim gate) : IAsyncDisposable
    {
        private int _done;
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) gate.Release();
            return ValueTask.CompletedTask;
        }
    }
}
