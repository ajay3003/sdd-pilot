using System.Text.RegularExpressions;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-06 (user: «We didnt check System Settings quality for a long time»; «Maybe we need more frontend and backend tests for System Settings»):
/// source guards over System Settings and the cards it renders, so the audit's findings cannot quietly come back.
/// </summary>
public sealed class SystemSettingsQualityGuardTests
{
    private static string Web(params string[] parts) => Path.Combine([FrontendRoot(), "BirkNext.Web", .. parts]);

    /// <summary>The frontend folder: up from the test binaries, or (a build with --artifacts-path runs outside the repository) from this file's path.</summary>
    internal static string FrontendRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BirkNext.Web", "BirkNext.Web.csproj"))) dir = dir.Parent;
        var root = dir?.FullName ?? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", ".."));
        File.Exists(Path.Combine(root, "BirkNext.Web", "BirkNext.Web.csproj")).Should().BeTrue("the frontend sources are next to the test project");
        return root;
    }

    private static readonly string SettingsPage = Web("Pages", "Admin", "SystemSettings.razor");

    /// <summary>The cards System Settings renders (their texts are System Settings texts).</summary>
    private static IEnumerable<string> SettingsSources() =>
    [
        SettingsPage,
        .. Directory.GetFiles(Web("Components", "Admin"), "*.razor"),
        .. Directory.GetFiles(Web("Components", "ManualTesting"), "*SettingsCard.razor"),
        Web("Components", "AzureDevOps", "AdoTestPlansSettingsCard.razor"),
        Web("Components", "BrowserAuthenticationSettings.razor"),
        Web("Components", "GitSourcesSettingsCard.razor"),
        Web("Components", "DataResetPanel.razor"),
        Web("Components", "FeatureRow.razor"),
        Web("Components", "FrontendQualityEngineSettings.razor"),
        Web("Components", "DataQuality", "DataQualityCenter.razor"),
    ];

    /// <summary>2026-12-06 (System Settings leftovers): each of these cards shows a failed read as an error with Retry, and asks before a
    /// destructive action (the inline confirmation: a role="alert" question with a danger button and Cancel).</summary>
    [Theory]
    [InlineData("AzureDevOps/AdoTestPlansSettingsCard.razor", false)]
    [InlineData("ManualTesting/ScenarioClassificationSettingsCard.razor", true)]
    [InlineData("BrowserAuthenticationSettings.razor", true)]
    [InlineData("GitSourcesSettingsCard.razor", true)]
    [InlineData("Admin/TranslationSettingsCard.razor", true)]
    [InlineData("ManualTesting/ProtectedPlanSharingSettingsCard.razor", true)]
    public void Cards_offer_Retry_on_a_failed_read_and_confirm_destructive_actions(string card, bool hasDestructiveAction)
    {
        var text = File.ReadAllText(Web(["Components", .. card.Split('/')]));
        text.Should().MatchRegex(">Retry</[Bb]utton>", $"{card} needs Retry on a failed read (a raw button or the UI kit's Button)");
        if (hasDestructiveAction)
        {
            text.Should().MatchRegex("class=\"btn-danger|Color=\"UiColor.Danger\"", $"{card} confirms with a danger button");
            // 2026-12-13: the kit Alert with Warning/Danger severity renders role="alert" (unless Live="false"), so the inline confirmation on the kit
            // (Test Planning settings overhaul) still asks first.
            text.Should().MatchRegex("role=\"alert(dialog)?\"[^>]*data-testid=\"[a-z-]*(confirm|dialog)\"|<Dialog[^>]*Alert=\"true\"[^>]*data-testid=\"[a-z-]*(confirm|dialog)\""
                + "|<Alert Severity=\"AlertSeverity\\.(Warning|Danger)\"(?![^>]*Live=\"false\")[^>]*data-testid=\"[a-z-]*(confirm|dialog)\"",
                $"{card} asks first (a raw alertdialog, the UI kit's Dialog with Alert, or the kit's announced Warning/Danger Alert)");
        }
    }

    [Fact]
    public void No_mis_encoded_text_in_System_Settings()
    {
        // «â€”», «âœ“», «â•…» and «Ã…»: UTF-8 read as Windows-1252 and saved again.
        var bad = new Regex("â[\u0080-⃿]|Ã[\u0080-¿]|Â[ -¿]");
        foreach (var file in SettingsSources())
            bad.Matches(File.ReadAllText(file)).Select(m => m.Value).Should().BeEmpty($"{Path.GetFileName(file)} has mis-encoded characters");
    }

    [Fact]
    public void Every_menu_item_opens_a_section_and_every_section_is_in_the_menu()
    {
        var page = File.ReadAllText(SettingsPage);
        var handled = Regex.Matches(page, "_activeSection == \"([a-z0-9-]+)\"").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var menu = DocumentationCatalog.SettingsGroups.SelectMany(g => g.Items).Select(i => i.Id).ToList();
        menu.Should().OnlyHaveUniqueItems();
        menu.Where(id => !handled.Contains(id)).Should().BeEmpty("a menu item without a section opens an empty page");
        handled.Except(menu).Should().BeEmpty("a section no menu item opens is dead (or unreachable) code");
    }

    [Fact]
    public void Diagnostics_and_Maintenance_have_their_own_menu_groups_and_Maintenance_is_last()
    {
        DocumentationCatalog.SettingsGroups.Select(g => g.Label).Should().Contain(DocumentationCatalog.DiagnosticsGroup);
        DocumentationCatalog.SettingsGroups[^1].Items.Select(i => i.Id).Should().Equal("maintenance");
        DocumentationCatalog.SettingsGroups.Select(g => g.Label).Should().NotContain(["Analysis", "Developer"], "groups are named for what they hold");
    }

    /// <summary>Settings are switches; a checkbox is only for a confirmation, a multi-select or a reset choice.</summary>
    [Fact]
    public void Settings_toggles_are_switches()
    {
        // ltt-type (2026-12-06): Local Tester trust's environment types are a multi-select under its own switch.
        string[] notSettings = ["sfx-confirm", "trx-target", "reset-", "drp-", "ba-ack", "dq-category", "data-testid=\"ltt-type\""];
        foreach (var file in SettingsSources())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, "type=\"checkbox\""))
            {
                var tag = text.Substring(m.Index, Math.Min(400, text.Length - m.Index)).Split("/>")[0];
                if (tag.Contains("role=\"switch\"") || notSettings.Any(tag.Contains)) continue;
                var line = text[..m.Index].Count(c => c == '\n') + 1;
                throw new Xunit.Sdk.XunitException($"{Path.GetFileName(file)}:{line} is a checkbox, not a switch (role=\"switch\").");
            }
        }
    }

    [Theory]
    [InlineData("Tilbakestill")]
    [InlineData("Avbryt")]
    [InlineData("Lukk</button>")]
    [InlineData("Data som")]
    [InlineData("Using Demo Data")]
    [InlineData("navigate sections freely")]
    [InlineData("WorkflowReadinessService available")]
    public void Stale_or_Norwegian_text_found_by_the_audit_is_gone(string text)
    {
        foreach (var file in new[] { SettingsPage, Web("Components", "DataResetPanel.razor") })
            File.ReadAllText(file).Should().NotContain(text, Path.GetFileName(file));
    }

    [Fact]
    public void A_short_hash_is_shown_without_throwing()
    {
        ShortHash.Of(null).Should().Be("—");
        ShortHash.Of("abc").Should().Be("abc");
        ShortHash.Of("0123456789abcdef").Should().Be("01234567");
        ShortHash.Of("0123456789abcdef", 12).Should().Be("0123456789ab");
    }
}
