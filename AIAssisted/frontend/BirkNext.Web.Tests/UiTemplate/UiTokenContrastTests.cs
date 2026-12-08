using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// «UI Template»: the kit's colour tokens keep Designsystemet's contrast promises (WCAG 2.2 AA) in light and dark, and the kit's stylesheet
/// takes every colour from the tokens. Run: dotnet test --filter Category=UiTemplate.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class UiTokenContrastTests
{
    private static readonly string[] Scales = ["accent", "neutral", "success", "danger", "warning", "info", "brand1"];
    private static readonly string[] Backgrounds = ["background-default", "background-tinted"];
    private static readonly string[] Surfaces = ["surface-default", "surface-tinted", "surface-hover", "surface-active"];

    public static TheoryData<string> Themes => new() { "light", "dark" };

    [Theory, MemberData(nameof(Themes))]
    public void Every_scale_has_all_sixteen_roles(string theme)
    {
        var tokens = Tokens(theme);
        foreach (var scale in Scales)
            foreach (var role in Backgrounds.Concat(Surfaces).Concat(["border-subtle", "border-default", "border-strong", "text-subtle", "text-default",
                         "base-default", "base-hover", "base-active", "base-contrast-subtle", "base-contrast-default"]))
                tokens.Should().ContainKey($"{scale}-{role}", $"{theme}: the {scale} scale needs the {role} role");
    }

    [Theory, MemberData(nameof(Themes))]
    public void Text_meets_4_5_to_1_where_Designsystemet_promises_it(string theme)
    {
        var t = Tokens(theme);
        var failures = new List<string>();
        foreach (var s in Scales)
        {
            foreach (var bg in Backgrounds.Concat(Surfaces)) Check(failures, t, s, "text-default", bg, 4.5);
            foreach (var bg in Backgrounds.Concat(["surface-default", "surface-tinted"])) Check(failures, t, s, "text-subtle", bg, 4.5);
            foreach (var on in new[] { "base-default", "base-hover", "base-active" }) Check(failures, t, s, "base-contrast-default", on, 4.5);
        }
        failures.Should().BeEmpty();
    }

    [Theory, MemberData(nameof(Themes))]
    public void Borders_and_solid_fills_meet_3_to_1_for_non_text_contrast(string theme)
    {
        var t = Tokens(theme);
        var failures = new List<string>();
        foreach (var s in Scales)
        {
            foreach (var bg in Backgrounds.Concat(["surface-default", "surface-tinted"])) Check(failures, t, s, "border-default", bg, 3);
            foreach (var bg in Backgrounds.Concat(Surfaces)) Check(failures, t, s, "border-strong", bg, 3);
            foreach (var bg in Backgrounds) Check(failures, t, s, "base-default", bg, 3);
        }
        failures.Should().BeEmpty();
    }

    [Fact]
    public void The_kit_stylesheet_takes_every_colour_from_the_tokens()
    {
        var css = Regex.Replace(File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "wwwroot", "ui-kit.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);
        Regex.Matches(css, @"#[0-9a-fA-F]{3,8}\b").Select(m => m.Value).Should().BeEmpty("ui-kit.css uses var(--ui-color-…) so contrast is checked once, here");
    }

    [Fact]
    public void Focus_is_always_visible_and_targets_are_at_least_24px()
    {
        var tokens = File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "wwwroot", "ui-tokens.css"));
        tokens.Should().Contain("--ui-focus-ring").And.Contain("--ui-target-min: 24px", "WCAG 2.5.8 target size");
        var css = File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "wwwroot", "ui-kit.css"));
        foreach (var component in new[] { ".ui-btn", ".ui-chip", ".ui-tab", ".ui-toggle", ".ui-details-summary" })
            css.Should().Contain($"{component}:focus-visible", $"{component} shows focus (WCAG 2.4.7)");
        css.Should().Contain("prefers-reduced-motion", "animation calms down for those who ask (WCAG 2.3.3)");
    }

    private static void Check(List<string> failures, IReadOnlyDictionary<string, string> t, string scale, string fg, string bg, double min)
    {
        var ratio = Contrast(t[$"{scale}-{fg}"], t[$"{scale}-{bg}"]);
        if (ratio + 1e-9 < min) failures.Add($"{scale}: {fg} {t[$"{scale}-{fg}"]} on {bg} {t[$"{scale}-{bg}"]} is {ratio:0.00}:1 (needs {min}:1)");
    }

    private static IReadOnlyDictionary<string, string> Tokens(string theme)
    {
        var css = File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "wwwroot", "ui-tokens.css"));
        var marker = theme == "dark" ? ":root[data-theme=\"dark\"]" : ":root {";
        var start = css.IndexOf(marker, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, $"ui-tokens.css has a {theme} block");
        var block = css[start..css.IndexOf('}', start)];
        return Regex.Matches(block, @"--ui-color-([a-z0-9-]+):\s*(#[0-9a-fA-F]{6})").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
    }

    internal static double Contrast(string a, string b)
    {
        double L(string hex)
        {
            double C(int i)
            {
                var c = int.Parse(hex.AsSpan(1 + i * 2, 2), NumberStyles.HexNumber) / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * C(0) + 0.7152 * C(1) + 0.0722 * C(2);
        }
        var (l1, l2) = (L(a), L(b));
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }
}
