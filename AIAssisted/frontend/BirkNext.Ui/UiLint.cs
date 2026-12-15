namespace BirkNext.Ui;

/// <summary>
/// 2026-12-15 (AIAssisted/docs/ui-rules.md): the kit's DEBUG checks of the UI rules at render time. A kit component that is used against a rule
/// reports it here (e.g. a disabled Button without a reason, rule 10) instead of throwing, because existing pages are still on the guard baselines.
/// Tests and the browser console listen to <see cref="Warning"/>; release builds never call it. The hard guards are the source scans in
/// BirkNext.Web.Tests/UiTemplate/UiRulesGuardTests.cs.
/// </summary>
public static class UiLint
{
    /// <summary>(rule id, message) for every rule a component was used against.</summary>
    public static event Action<string, string>? Warning;

    internal static void Warn(string rule, string message)
    {
        System.Diagnostics.Debug.WriteLine($"[BirkNext.Ui] {rule}: {message}");
        Warning?.Invoke(rule, message);
    }
}
