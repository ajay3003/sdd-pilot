using System.Text.RegularExpressions;
using BirkNext.Ui;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-13 (user rule: «one status → colour rule for every bar», owned by BirkNext.Ui): a single value of a maximum (reviewed, tasks done,
/// approved) is the kit's ProgressBar: a real progressbar with its numbers in the value text and tooltip, neutral (the accent scale), and never
/// one of the test status colours (green = Bestått, red = Feilet, orange = Blokkert) unless the page states a genuine state with a Tone.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class ProgressBarTests : BunitContext
{
    [Fact]
    public void It_is_a_progressbar_with_its_numbers_in_the_value_text_and_the_tooltip()
    {
        var cut = Render<ProgressBar>(p => p.Add(x => x.Value, 2).Add(x => x.Max, 3).Add(x => x.Label, "Vurdert").Add(x => x.ValueText, "2 av 3 vurdert").Add(x => x.Caption, "2/3"));
        var root = cut.Find(".ui-progress");
        (root.GetAttribute("role"), root.GetAttribute("aria-label"), root.GetAttribute("aria-valuemin"), root.GetAttribute("aria-valuemax"), root.GetAttribute("aria-valuenow"))
            .Should().Be(("progressbar", "Vurdert", "0", "3", "2"));
        root.GetAttribute("aria-valuetext").Should().Be("2 av 3 vurdert");
        root.GetAttribute("title").Should().Be("2 av 3 vurdert");
        root.GetAttribute("data-percent").Should().Be("67");
        cut.Find(".ui-progress-fill").GetAttribute("style").Should().Be("width: 66.667%");
        var caption = cut.Find(".ui-progress-caption");
        (caption.TextContent, caption.GetAttribute("aria-hidden")).Should().Be(("2/3", "true"));
        cut.Find(".ui-progress-track").GetAttribute("aria-hidden").Should().Be("true");
    }

    [Fact]
    public void Without_a_value_text_the_kit_writes_only_numbers_in_no_language()
    {
        var cut = Render<ProgressBar>(p => p.Add(x => x.Value, 5).Add(x => x.Max, 8).Add(x => x.Label, "Tasks marked done"));
        cut.Find(".ui-progress").GetAttribute("aria-valuetext").Should().Be("5 / 8 (63 %)");
        cut.FindAll(".ui-progress-caption").Should().BeEmpty();
    }

    [Fact]
    public void It_is_neutral_by_default_and_a_tone_is_only_what_the_page_asks_for()
    {
        var neutral = Render<ProgressBar>(p => p.Add(x => x.Value, 3).Add(x => x.Max, 3).Add(x => x.Label, "Godkjent"));
        neutral.Find(".ui-progress").ClassList.Should().Contain("ui-color-accent", "a full bar is still not a test result: never the Bestått green")
            .And.NotContain(c => c.StartsWith("ui-status-") || c == "ui-color-success" || c == "ui-color-danger" || c == "ui-color-warning");
        neutral.Find(".ui-progress").GetAttribute("data-tone").Should().Be("None");

        var toned = Render<ProgressBar>(p => p.Add(x => x.Value, 1).Add(x => x.Max, 4).Add(x => x.Label, "Needs review").Add(x => x.Tone, UiColor.Warning));
        toned.Find(".ui-progress").ClassList.Should().Contain("ui-color-warning");
        toned.Find(".ui-progress").GetAttribute("data-tone").Should().Be("Warning");
    }

    [Fact]
    public void Values_outside_the_range_are_clamped_and_nothing_to_measure_is_an_empty_track()
    {
        var over = Render<ProgressBar>(p => p.Add(x => x.Value, 12).Add(x => x.Max, 10).Add(x => x.Label, "x"));
        over.Find(".ui-progress").GetAttribute("aria-valuenow").Should().Be("10");
        over.Find(".ui-progress-fill").GetAttribute("style").Should().Be("width: 100%");

        var none = Render<ProgressBar>(p => p.Add(x => x.Value, 0).Add(x => x.Max, 0).Add(x => x.Label, "x"));
        none.Find(".ui-progress-fill").GetAttribute("style").Should().Be("width: 0%");
        none.Find(".ui-progress").GetAttribute("aria-valuemax").Should().Be("0");
    }

    [Fact]
    public void The_small_size_and_extra_attributes_reach_the_root()
    {
        var cut = Render<ProgressBar>(p => p.Add(x => x.Value, 1).Add(x => x.Max, 2).Add(x => x.Label, "x").Add(x => x.Size, UiSize.Sm).Add(x => x.Class, "page-bar")
            .AddUnmatched("data-testid", "my-bar"));
        var root = cut.Find("[data-testid=my-bar]");
        root.ClassList.Should().Contain("ui-progress").And.Contain("ui-progress-sm").And.Contain("page-bar");
    }

    [Theory, InlineData(false), InlineData(true)]
    public void The_neutral_fill_stands_out_from_the_track(bool dark)
    {
        var css = File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "wwwroot", "ui-tokens.css"));
        var start = css.IndexOf(dark ? ":root[data-theme=\"dark\"]" : ":root {", StringComparison.Ordinal);
        var block = css[start..css.IndexOf('}', start)];
        string Token(string name) => Regex.Match(block, $@"--{name}:\s*(#[0-9a-fA-F]{{6}})").Groups[1].Value;
        UiTokenContrastTests.Contrast(Token("ui-color-accent-base-default"), Token("ui-color-neutral-surface-tinted"))
            .Should().BeGreaterThanOrEqualTo(3, "the fill is a non-text graphic (WCAG 1.4.11)");
    }
}
