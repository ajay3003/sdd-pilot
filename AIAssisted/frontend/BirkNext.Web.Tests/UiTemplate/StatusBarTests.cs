using System.Globalization;
using System.Text.RegularExpressions;
using BirkNext.Ui;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-13 (user rule: «these status colours must be the rule everywhere in BirkNext where bars are used, owned by BirkNext.Ui»): the kit's
/// StatusBar draws proportional segments in the one status → colour mapping, reads every count in its accessible name and tooltip (never colour
/// alone), and the C# hex values (TestStatusStyle.Hex, for HTML written outside Razor) are the --ui-status-* tokens in light and dark.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class StatusBarTests : BunitContext
{
    private static readonly IReadOnlyList<StatusBarSegment> Five =
    [
        new("Bestått", 2, TestStatus.Passed), new("Feilet", 1, TestStatus.Failed), new("Blokkert", 0, TestStatus.Blocked),
        new("Ikke kjørt", 1, TestStatus.NotRun), new("Uten testtilfelle", 1, TestStatus.NoTestCase),
    ];

    /// <summary>2026-12-13 (additive): a visible Heading above the bar, Thin keeps the row height with a legend, ShowTrack=false leaves only the heading.</summary>
    [Fact]
    public void Heading_is_visible_text_above_the_bar_thin_keeps_the_row_height_and_ShowTrack_false_leaves_only_the_heading()
    {
        var cut = Render<StatusBar>(p => p.Add(x => x.Segments, Five).Add(x => x.Heading, "Til sammen: 4 testtilfeller").Add(x => x.Legend, true).Add(x => x.Thin, true).Add(x => x.EmptyText, "Ingen"));
        var root = cut.Find(".ui-statusbar");
        root.ClassList.Should().Contain("ui-statusbar-thin");
        root.FirstElementChild!.ClassList.Should().Contain("ui-statusbar-heading", "the heading comes before the bar");
        root.FirstElementChild!.TextContent.Should().Be("Til sammen: 4 testtilfeller");
        root.FirstElementChild!.HasAttribute("aria-hidden").Should().BeFalse("the heading is read too");
        cut.FindAll(".ui-statusbar-track, .ui-statusbar-legend").Should().HaveCount(2);

        var only = Render<StatusBar>(p => p.Add(x => x.Segments, Five).Add(x => x.Heading, "Ingen testet ennå").Add(x => x.Legend, true).Add(x => x.ShowTrack, false).Add(x => x.EmptyText, "Ingen"));
        only.FindAll(".ui-statusbar-track, .ui-statusbar-legend").Should().BeEmpty();
        only.Find(".ui-statusbar-heading").TextContent.Should().Be("Ingen testet ennå");
        only.Find(".ui-statusbar").ClassList.Should().NotContain("ui-statusbar-has-legend");

        var plain = Render<StatusBar>(p => p.Add(x => x.Segments, Five).Add(x => x.EmptyText, "Ingen"));
        plain.FindAll(".ui-statusbar-heading").Should().BeEmpty("no heading unless asked for");
    }

    [Fact]
    public void Segments_are_proportional_and_a_zero_count_is_not_drawn()
    {
        var cut = Render<StatusBar>(p => p.Add(x => x.Segments, Five).Add(x => x.EmptyText, "Ingen"));
        var segs = cut.FindAll(".ui-statusbar-seg");
        segs.Select(s => (s.GetAttribute("data-status"), s.GetAttribute("data-count"), s.GetAttribute("style")))
            .Should().Equal(("Passed", "2", "width: 40%"), ("Failed", "1", "width: 20%"), ("NotRun", "1", "width: 20%"), ("NoTestCase", "1", "width: 20%"));
        segs.Select(s => s.ClassList.First(c => c.StartsWith("ui-status-"))).Should().Equal("ui-status-passed", "ui-status-failed", "ui-status-not-run", "ui-status-no-test-case");
        cut.Find(".ui-statusbar-track").GetAttribute("data-total").Should().Be("5");
    }

    [Fact]
    public void The_counts_are_the_accessible_name_and_the_tooltip_and_the_caption_is_hidden_from_screen_readers()
    {
        var cut = Render<StatusBar>(p => p.Add(x => x.Segments, Five).Add(x => x.Suffix, "av 5 scenarioer").Add(x => x.Caption, "2/4 bestått").Add(x => x.EmptyText, "Ingen"));
        var track = cut.Find(".ui-statusbar-track");
        const string expected = "Bestått 2 · Feilet 1 · Blokkert 0 · Ikke kjørt 1 · Uten testtilfelle 1 av 5 scenarioer";
        track.GetAttribute("role").Should().Be("img");
        track.GetAttribute("aria-label").Should().Be(expected);
        track.GetAttribute("title").Should().Be(expected);
        var caption = cut.Find(".ui-statusbar-caption");
        (caption.TextContent, caption.GetAttribute("aria-hidden")).Should().Be(("2/4 bestått", "true"));

        var labelled = Render<StatusBar>(p => p.Add(x => x.Segments, Five).Add(x => x.Label, "Til sammen").Add(x => x.EmptyText, "Ingen"));
        labelled.Find(".ui-statusbar-track").GetAttribute("aria-label").Should().StartWith("Til sammen: Bestått 2 ·");
    }

    [Fact]
    public void The_legend_writes_every_status_with_its_count_also_zero()
    {
        var cut = Render<StatusBar>(p => p.Add(x => x.Segments, Five).Add(x => x.Legend, true).Add(x => x.EmptyText, "Ingen"));
        cut.FindAll(".ui-statusbar-key").Select(k => k.TextContent.Trim()).Should().Equal("Bestått 2", "Feilet 1", "Blokkert 0", "Ikke kjørt 1", "Uten testtilfelle 1");
        cut.FindAll(".ui-statusbar-key .ui-statusbar-swatch").Should().HaveCount(5);
    }

    [Fact]
    public void Nothing_to_count_is_an_empty_track_with_the_pages_own_empty_text_or_else_the_zero_counts()
    {
        var zero = Five.Select(s => s with { Count = 0 }).ToList();
        var cut = Render<StatusBar>(p => p.Add(x => x.Segments, zero).Add(x => x.EmptyText, "Ingen testtilfeller ennå"));
        cut.FindAll(".ui-statusbar-seg").Should().BeEmpty();
        cut.Find(".ui-statusbar-track").GetAttribute("aria-label").Should().Be("Ingen testtilfeller ennå");
        cut.Find(".ui-statusbar-track").GetAttribute("data-total").Should().Be("0");

        var noText = Render<StatusBar>(p => p.Add(x => x.Segments, zero));
        noText.Find(".ui-statusbar-track").GetAttribute("aria-label").Should().Be("Bestått 0 · Feilet 0 · Blokkert 0 · Ikke kjørt 0 · Uten testtilfelle 0",
            "the kit adds no English of its own on a Norwegian page");
    }

    public static TheoryData<bool> Themes => new() { false, true };

    [Theory, MemberData(nameof(Themes))]
    public void The_CSharp_hex_values_are_the_status_tokens(bool dark)
    {
        var tokens = StatusTokens(dark);
        foreach (var s in Enum.GetValues<TestStatus>())
            tokens[TestStatusStyle.Token(s)].Should().Be(TestStatusStyle.Hex(s, dark), $"{s} ({(dark ? "dark" : "light")})");
        tokens["--ui-status-no-test-case-stripe"].Should().Be(TestStatusStyle.NoTestCaseStripe(dark));
    }

    [Theory, MemberData(nameof(Themes))]
    public void Passed_failed_and_blocked_stand_out_from_the_track_and_not_run_and_no_test_case_differ(bool dark)
    {
        var track = Neutral(dark, "surface-tinted");
        foreach (var s in new[] { TestStatus.Passed, TestStatus.Failed, TestStatus.Blocked })
            UiTokenContrastTests.Contrast(TestStatusStyle.Hex(s, dark), track).Should().BeGreaterThanOrEqualTo(3, $"{s} is a non-text fill (WCAG 1.4.11)");
        UiTokenContrastTests.Contrast(TestStatusStyle.Hex(TestStatus.NotRun, dark), TestStatusStyle.Hex(TestStatus.NoTestCase, dark))
            .Should().BeGreaterThanOrEqualTo(1.5, "«Ikke kjørt» and «Uten testtilfelle» side by side (the latter is also hatched)");
        var (r, g, b) = Rgb(TestStatusStyle.Hex(TestStatus.Blocked, dark));
        var hue = Hue(r, g, b);
        hue.Should().BeInRange(15, 35, "Blokkert reads orange, not brown or yellow");
        (r - b).Should().BeGreaterThan(150, "a saturated orange");
    }

    private static IReadOnlyDictionary<string, string> StatusTokens(bool dark) =>
        Regex.Matches(Block(dark), @"(--ui-status-[a-z-]+):\s*(#[0-9a-fA-F]{6})").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    private static string Neutral(bool dark, string role) => Regex.Match(Block(dark), $@"--ui-color-neutral-{role}:\s*(#[0-9a-fA-F]{{6}})").Groups[1].Value;

    private static string Block(bool dark)
    {
        var css = File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "wwwroot", "ui-tokens.css"));
        var start = css.IndexOf(dark ? ":root[data-theme=\"dark\"]" : ":root {", StringComparison.Ordinal);
        return css[start..css.IndexOf('}', start)];
    }

    private static (int R, int G, int B) Rgb(string hex) =>
        (int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber), int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber), int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber));

    private static double Hue(int r, int g, int b)
    {
        double R = r / 255.0, G = g / 255.0, B = b / 255.0, max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B)), d = max - min;
        if (d == 0) return 0;
        var h = max == R ? (G - B) / d % 6 : max == G ? (B - R) / d + 2 : (R - G) / d + 4;
        return (h * 60 + 360) % 360;
    }
}
