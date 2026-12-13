namespace BirkNext.Ui;

/// <summary>
/// 2026-12-13 (user rule: «these status colours must be the rule everywhere in BirkNext where bars are used, owned by BirkNext.Ui»): the one
/// status → colour mapping for test results. Bestått/Passed green, Feilet/Failed red, Blokkert/Blocked orange, Ikke kjørt/Not run grey,
/// Uten testtilfelle/No test case light neutral (hatched). The colours are the CSS tokens --ui-status-* in ui-kit.css (built on the theme's
/// scales, so light and dark both follow). Colour never carries the meaning alone: a bar always has an accessible name with the counts.
/// </summary>
public enum TestStatus { Passed, Failed, Blocked, NotRun, NoTestCase }

/// <summary>One part of a <see cref="StatusBar"/>: what it is (the label, read in the summary and the legend), how many and its status.</summary>
public sealed record StatusBarSegment(string Label, int Count, TestStatus Status);

public static class TestStatusStyle
{
    /// <summary>The CSS class of a status (ui-status-passed …): sets --ui-status for a segment or a swatch.</summary>
    public static string Class(TestStatus s) => s switch
    {
        TestStatus.Passed => "ui-status-passed", TestStatus.Failed => "ui-status-failed", TestStatus.Blocked => "ui-status-blocked",
        TestStatus.NotRun => "ui-status-not-run", _ => "ui-status-no-test-case",
    };

    /// <summary>The kit colour scale of a status, for a Tag or Chip that names the same status as a bar.</summary>
    public static UiColor Color(TestStatus s) => s switch
    {
        TestStatus.Passed => UiColor.Success, TestStatus.Failed => UiColor.Danger, TestStatus.Blocked => UiColor.Warning, _ => UiColor.Neutral,
    };

    /// <summary>
    /// The colour of a status as a hex value, for HTML written outside Razor (e.g. the HTML Testrapport). The same values as the --ui-status-*
    /// tokens (tools/generate-tokens.py → ui-tokens.css; UiKitStatusColourTests keeps them equal). Light: passed #15803d, failed #dc2626,
    /// blocked #ea580c (orange), not run #94a3b8 (light grey), no test case #e2e8f0 (hatched with <see cref="NoTestCaseStripe"/>).
    /// </summary>
    public static string Hex(TestStatus s, bool dark = false) => (s, dark) switch
    {
        (TestStatus.Passed, false) => "#15803d", (TestStatus.Failed, false) => "#dc2626", (TestStatus.Blocked, false) => "#ea580c",
        (TestStatus.NotRun, false) => "#94a3b8", (_, false) => "#e2e8f0",
        (TestStatus.Passed, true) => "#4ade80", (TestStatus.Failed, true) => "#f87171", (TestStatus.Blocked, true) => "#fb923c",
        (TestStatus.NotRun, true) => "#64748b", (_, true) => "#283548",
    };

    /// <summary>The stripe of the hatched «no test case» fill.</summary>
    public static string NoTestCaseStripe(bool dark = false) => dark ? "#475569" : "#cbd5e1";

    /// <summary>The CSS custom property of a status («--ui-status-passed»).</summary>
    public static string Token(TestStatus s) => "--" + Class(s);
}
