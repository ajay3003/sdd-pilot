using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>2026-12-14 (Headless E2E): the kit's DiffView and FilePicker.</summary>
[Trait("Category", "UiTemplate")]
public sealed class DiffViewAndFilePickerTests : BunitContext
{
    public DiffViewAndFilePickerTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
    }

    [Fact]
    public void DiffView_skips_git_headers_and_marks_every_changed_line_with_a_visible_sign()
    {
        const string diff = "diff --git a/x b/x\nnew file mode 100644\nindex 0000000..1\n--- /dev/null\n+++ b/x\n@@ -1,2 +1,2 @@\n keep\n-old\n+new\n\\ No newline at end of file\n";
        var cut = Render<DiffView>(p => p.Add(d => d.Diff, diff).Add(d => d.Path, "x").Add(d => d.TestId, "d"));

        cut.FindAll(".ui-diff-line").Select(l => l.GetAttribute("data-kind")).Should().Equal("hunk", "context", "removed", "added");
        cut.Find("[data-kind=removed] .ui-diff-sign").TextContent.Should().Be("−");
        cut.Find("[data-kind=added] .ui-diff-sign").TextContent.Should().Be("+");
        cut.Markup.Should().NotContain("diff --git").And.NotContain("index 0000000").And.NotContain("No newline");
        cut.Find(".ui-diff-counts").TextContent.Should().Contain("+1").And.Contain("−1");
    }

    [Fact]
    public void DiffView_says_when_there_is_nothing_and_when_the_rest_is_cut()
    {
        Render<DiffView>(p => p.Add(d => d.Diff, "").Add(d => d.EmptyText, "Ingen endringer.")).Find(".ui-diff-empty").TextContent.Should().Be("Ingen endringer.");
        Render<DiffView>(p => p.Add(d => d.Diff, "@@ -1 +1 @@\n+x\n").Add(d => d.Truncated, true).Add(d => d.TruncatedText, "Resten vises ikke."))
            .Find(".ui-diff-truncated").TextContent.Should().Be("Resten vises ikke.");
    }

    [Fact]
    public void FilePicker_hands_the_bytes_of_an_accepted_file_and_refuses_a_large_or_wrong_one()
    {
        FilePicker.PickedFile? picked = null;
        var cut = Render<FilePicker>(p => p.Add(f => f.Accept, ".trx").Add(f => f.MaxBytes, 10).Add(f => f.TestId, "fp").Add(f => f.TooLargeText, "For stor.")
            .Add(f => f.OnPicked, (FilePicker.PickedFile f) => picked = f));

        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("abc", "a.trx"));
        cut.WaitForAssertion(() => picked.Should().NotBeNull());
        picked!.Name.Should().Be("a.trx");
        picked.Content.Should().Equal("abc"u8.ToArray());
        cut.Find("[data-testid=fp-name]").TextContent.Should().Contain("a.trx");

        picked = null;
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("0123456789012", "b.trx"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=fp-status]").TextContent.Should().Be("For stor."));
        picked.Should().BeNull();
    }

    [Fact]
    public void A_disabled_FilePicker_says_why()
    {
        var cut = Render<FilePicker>(p => p.Add(f => f.Disabled, true).Add(f => f.DisabledReason, "Sett opp repoet først.").Add(f => f.TestId, "fp"));
        cut.Find("[data-testid=fp-input]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=fp-status]").TextContent.Should().Be("Sett opp repoet først.");
        cut.Find(".ui-file-picker-button").GetAttribute("title").Should().Be("Sett opp repoet først.");
    }
}
