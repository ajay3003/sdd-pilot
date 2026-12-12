using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// A journey of independent view checks: every step runs (a failing step does not hide the ones after it), is screenshotted, and writes one
/// «STEP|n|name|PASS/FAIL|url|shot|detail» line to the test output. A page error raised during a step fails that step. At the end
/// <see cref="AssertAllPassed"/> fails the test with every failed step, so nothing is weakened — the report just sees all of them.
/// </summary>
public sealed class JourneySteps(IPage page, ITestOutputHelper output, string prefix)
{
    public sealed record Step(int Number, string Name, bool Passed, string Url, string Shot, string Detail);

    private readonly List<string> _pageErrors = [];
    public List<Step> Steps { get; } = [];
    public IReadOnlyList<string> PageErrors => _pageErrors;

    public static string ShotDirectory => Path.Combine(
        Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots"), "E");

    public JourneySteps Attach()
    {
        Directory.CreateDirectory(ShotDirectory);
        page.PageError += (_, error) => _pageErrors.Add(error);
        return this;
    }

    /// <summary>Runs one step; <paramref name="body"/> returns what was observed (written to the report).</summary>
    public async Task RunAsync(string name, Func<Task<string>> body)
    {
        var number = Steps.Count + 1;
        var shot = $"{prefix}-{number:00}-{Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-')}";
        if (shot.Length > 90) shot = shot[..90];
        shot += ".png";
        var errorsBefore = _pageErrors.Count;
        bool passed;
        string detail;
        try
        {
            detail = await body();
            passed = true;
        }
        catch (Exception e)
        {
            passed = false;
            detail = e.GetType().Name + ": " + e.Message.Split('\n')[0].Trim();
            // The full failure (Playwright's call log says what it was waiting for) goes to the test output; the step keeps its first line.
            output.WriteLine($"STEP-FAILURE|{number}|{name}|{e}");
        }
        if (_pageErrors.Count > errorsBefore)
        {
            passed = false;
            detail += " · PAGE ERROR: " + string.Join(" | ", _pageErrors.Skip(errorsBefore).Select(e => e.Split('\n')[0]));
        }
        try { await page.ScreenshotAsync(new() { Path = Path.Combine(ShotDirectory, shot), FullPage = true, Timeout = 30000 }); }
        catch (Exception e) { detail += " · (screenshot failed: " + e.Message.Split('\n')[0] + ")"; }
        var step = new Step(number, name, passed, page.Url, shot, detail.Replace('\n', ' ').Replace('|', '/'));
        Steps.Add(step);
        output.WriteLine($"STEP|{step.Number}|{step.Name}|{(step.Passed ? "PASS" : "FAIL")}|{step.Url}|{step.Shot}|{step.Detail}");
    }

    /// <summary>True when the page has no horizontal scroll at the current viewport.</summary>
    public Task<bool> NoHorizontalScrollAsync() =>
        page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth + 1");

    public void AssertAllPassed()
    {
        output.WriteLine($"SUMMARY|{prefix}|{Steps.Count(s => s.Passed)}/{Steps.Count} passed|page errors: {_pageErrors.Count}");
        Steps.Where(s => !s.Passed).Select(s => $"{s.Number}. {s.Name}: {s.Detail}").Should().BeEmpty("every step of the journey passes");
        _pageErrors.Should().BeEmpty();
    }
}
