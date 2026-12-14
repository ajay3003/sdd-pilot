using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.E2E.Generator;
using BirkNext.HeadlessE2E;
using FluentAssertions;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E Git writing, against a LOCAL bare repository with the machine's real git (never Azure DevOps): «Generer og gjennomgå»
/// stages the generated files and shows the diff; «Godkjenn og send» commits and pushes a birknext/headless-e2e/ branch only — main is never
/// pushed, nothing is forced, an unmerged earlier branch is updated instead of a second one, hand edits are reported, and the pull request is
/// a prefilled link.
/// </summary>
public sealed class HeadlessE2eGitWritingTests : IDisposable
{
    private readonly HeadlessE2eFixture _f = new();

    public void Dispose() => _f.Dispose();

    /// <summary>«Godkjenn og send» after «Sjekk før sending» passed for the preview (sending is refused without it; see the send-check tests).</summary>
    private async Task<HeadlessE2eSendResult> Send(string previewId, bool confirmOverwrite)
    {
        var check = await _f.Service.SendCheckAsync(previewId, default);
        check.Passed.Should().BeTrue(string.Join(" ", check.Items.Where(i => i.State != HeadlessE2eCheckState.Ok).Select(i => $"{i.Title}: {i.Text}")));
        return await _f.Service.SendAsync(new HeadlessE2eSendRequest(previewId, "Ajay", confirmOverwrite), default);
    }

    [Fact]
    public async Task Prepare_shows_every_generated_file_as_new_with_the_library_as_its_own_group_and_pushes_nothing()
    {
        var prepared = await _f.Service.PrepareAsync(default);

        prepared.State.Should().Be(HeadlessE2ePrepareState.Ready, prepared.Message + string.Join(" ", prepared.Refusals));
        prepared.Branch.Should().Be("birknext/headless-e2e/20261214-0930");
        prepared.UpdatesOpenBranch.Should().BeFalse();
        prepared.Flows.Should().ContainSingle(f => f.FlowId == "hl-e2e:barneprofil" && f.Change == "lagt til");
        prepared.Files.Should().Contain(f => f.Path == "tests/Flows/BarneprofilTests.cs" && f.Kind == HeadlessE2eFileChangeKind.Added && !f.InLibrary);
        prepared.Files.Should().Contain(f => f.Path == "birknext.lock.json" && f.Kind == HeadlessE2eFileChangeKind.Added);
        prepared.Files.Where(f => f.Path.StartsWith("lib/", StringComparison.Ordinal)).Should().NotBeEmpty().And.OnlyContain(f => f.InLibrary);
        prepared.Files.Single(f => f.Path == "testdata/qa.json").Diff.Should().Contain("B022-0059");
        prepared.PullRequestTitle.Should().Be($"Headless E2E: 1 flyt oppdatert (BirkNext {HeadlessE2eService.BirkNextVersion})");
        _f.Run(_f.Remote, "branch", "--list").Should().NotContain("birknext/");
    }

    [Fact]
    public async Task Send_commits_and_pushes_the_branch_only_and_gives_a_prefilled_pull_request_link()
    {
        var prepared = await _f.Service.PrepareAsync(default);
        var sent = await Send(prepared.PreviewId!, false);

        sent.Sent.Should().BeTrue(sent.Message);
        sent.Branch.Should().Be("birknext/headless-e2e/20261214-0930");
        _f.Run(_f.Remote, "branch", "--list").Should().Contain("birknext/headless-e2e/20261214-0930");
        _f.Run(_f.Remote, "log", "-1", "--format=%s", "main").Trim().Should().Be("Initial", "main is never pushed");
        _f.Run(_f.Remote, "log", "-1", "--format=%an|%s", sent.Branch!).Trim().Should().Be($"BirkNext|{sent.PullRequestTitle}");
        _f.Run(_f.Remote, "log", "-1", "--format=%b", sent.Branch!).Should().Contain("godkjent i BirkNext av Ajay");
        var files = _f.Run(_f.Remote, "ls-tree", "-r", "--name-only", sent.Branch!);
        files.Should().Contain("tests/Flows/BarneprofilTests.cs").And.Contain("lib/BirkNext.E2E.Runtime/E2eRunner.cs").And.Contain("README.md").And.Contain("azure-pipelines.yml");
        _f.Run(_f.Remote, "show", $"{sent.Branch}:testdata/qa.json").Should().NotContain("E2E_TEST_PASSWORD").And.NotContain("password", "the password never goes into qa.json");

        // A local folder is not Azure DevOps: no link; the Azure DevOps form is checked as a string below.
        sent.PullRequestCreateUrl.Should().BeNull();
        var view = _f.Service.Overview();
        view.LastSend!.Branch.Should().Be(sent.Branch);
        view.Prerequisites.Single(p => p.Key == "repository").StateText.Should().Be("Bekreftet (første push 14.12.2026)");
    }

    [Fact]
    public void The_pull_request_link_is_Azure_DevOps_prefilled_create_page()
    {
        HeadlessE2eNames.PullRequestCreateUrl(HeadlessE2eNames.DefaultRepositoryUrl, "birknext/headless-e2e/20261214-0930", "main").Should().Be(
            "https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests/pullrequestcreate?sourceRef=birknext/headless-e2e/20261214-0930&targetRef=main");
        HeadlessE2eNames.PullRequestCreateUrl("https://github.com/x/y", "b", "main").Should().BeNull();
        HeadlessE2eNames.PullRequestCreateUrl(@"C:\repos\M2lbE2eTests.git", "b", "main").Should().BeNull();
    }

    [Fact]
    public async Task Nothing_changed_means_nothing_to_send()
    {
        var first = await _f.Service.PrepareAsync(default);
        (await Send(first.PreviewId!, false)).Sent.Should().BeTrue();
        // The earlier branch is merged into main (as after an approved pull request).
        var other = _f.Clone("merger");
        _f.Run(other, "fetch", "-q", "origin");
        _f.Run(other, "-c", "user.name=Owner", "-c", "user.email=owner@example.no", "merge", "-q", "--ff-only", "origin/birknext/headless-e2e/20261214-0930");
        File.Delete(Path.Combine(_f.Remote, "hooks", "pre-receive"));
        _f.Run(other, "push", "-q", "origin", "HEAD:refs/heads/main");

        _f.Clock.Now = _f.Clock.Now.AddDays(1);
        var again = await _f.Service.PrepareAsync(default);
        again.State.Should().Be(HeadlessE2ePrepareState.NothingToSend, again.Message);
        again.PreviewId.Should().BeNull();
    }

    [Fact]
    public async Task An_unmerged_earlier_branch_is_updated_instead_of_opening_a_second_pull_request()
    {
        var first = await _f.Service.PrepareAsync(default);
        (await Send(first.PreviewId!, false)).Sent.Should().BeTrue();

        _f.Clock.Now = _f.Clock.Now.AddHours(3);
        _f.Store.Update(s => s with { TestAccount = "testbruker02@example.no" });
        var second = await _f.Service.PrepareAsync(default);

        second.State.Should().Be(HeadlessE2ePrepareState.Ready, second.Message);
        second.UpdatesOpenBranch.Should().BeTrue();
        second.Branch.Should().Be("birknext/headless-e2e/20261214-0930");
        second.Files.Should().Contain(f => f.Path == "testdata/qa.json" && f.Kind == HeadlessE2eFileChangeKind.Changed);
        var sent = await Send(second.PreviewId!, false);
        sent.Sent.Should().BeTrue(sent.Message);
        _f.Run(_f.Remote, "rev-list", "--count", "main..birknext/headless-e2e/20261214-0930").Trim().Should().Be("2", "fast-forward on top of the first commit, never forced");
    }

    [Fact]
    public async Task A_hand_edit_in_tests_or_lib_is_reported_and_must_be_confirmed_before_it_is_overwritten()
    {
        var first = await _f.Service.PrepareAsync(default);
        (await Send(first.PreviewId!, false)).Sent.Should().BeTrue();
        var person = _f.Clone("person");
        _f.Run(person, "checkout", "-q", "birknext/headless-e2e/20261214-0930");
        File.AppendAllText(Path.Combine(person, "lib", "BirkNext.E2E.Runtime", "E2eRunner.cs"), "// hand edit\n");
        File.AppendAllText(Path.Combine(person, "tests", "Flows", "BarneprofilTests.cs"), "// hand edit\n");
        _f.Run(person, "-c", "user.name=Person", "-c", "user.email=p@example.no", "commit", "-q", "-am", "Hand edit");
        _f.Run(person, "push", "-q", "origin", "HEAD:refs/heads/birknext/headless-e2e/20261214-0930");

        var second = await _f.Service.PrepareAsync(default);
        second.Drift.Should().Contain(d => d.Path == "lib/BirkNext.E2E.Runtime/E2eRunner.cs" && d.InLibrary && d.Text == "Endret utenfor BirkNext");
        second.Drift.Should().Contain(d => d.Path == "tests/Flows/BarneprofilTests.cs" && !d.InLibrary);

        var refused = await Send(second.PreviewId!, false);
        refused.Sent.Should().BeFalse();
        refused.Message.Should().Contain("endret utenfor BirkNext");
        var sent = await Send(second.PreviewId!, true);
        sent.Sent.Should().BeTrue(sent.Message);
        _f.Run(_f.Remote, "show", "birknext/headless-e2e/20261214-0930:lib/BirkNext.E2E.Runtime/E2eRunner.cs").Should().NotContain("// hand edit");
        sent.PullRequestDescription.Should().Contain("lib/BirkNext.E2E.Runtime/E2eRunner.cs");
    }

    [Fact]
    public async Task A_stale_preview_is_refused()
    {
        var first = await _f.Service.PrepareAsync(default);
        await _f.Service.PrepareAsync(default);
        // The check before sending already refuses a stale preview, so sending stays closed for it.
        var check = await _f.Service.SendCheckAsync(first.PreviewId!, default);
        check.Passed.Should().BeFalse();
        check.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Key = "preview", State = HeadlessE2eCheckState.Problem, FixText = "Generer på nytt." });
        var sent = await _f.Service.SendAsync(new HeadlessE2eSendRequest(first.PreviewId!, "Ajay", false), default);
        sent.Sent.Should().BeFalse();
        sent.Message.Should().Contain("Sjekk før sending");
        _f.Run(_f.Remote, "branch", "--list").Should().NotContain("birknext/");
    }

    [Fact]
    public async Task The_remote_refuses_a_push_to_main_and_the_reason_says_main_is_protected()
    {
        var folder = _f.Clone("direct");
        File.WriteAllText(Path.Combine(folder, "x.txt"), "x");
        _f.Run(folder, "add", "-A");
        _f.Run(folder, "-c", "user.name=P", "-c", "user.email=p@example.no", "commit", "-q", "-m", "x");
        var push = await _f.Git.RunAsync(folder, ["push", "origin", "HEAD:refs/heads/main"], default);
        push.Ok.Should().BeFalse();
        HeadlessE2eGit.Explain(push, "Kunne ikke sende").Should().Contain("main er beskyttet – riktig");
    }

    [Theory]
    [InlineData("push", "--force", "origin", "x")]
    [InlineData("push", "-f", "origin", "x")]
    [InlineData("push", "--force-with-lease", "origin", "x")]
    [InlineData("push", "--delete", "origin", "x")]
    [InlineData("push", "--mirror", "origin")]
    [InlineData("config", "--global", "user.name", "x")]
    [InlineData("credential", "fill")]
    public async Task Force_push_deleting_branches_and_reading_credentials_are_refused_before_git_starts(params string[] args)
    {
        var act = () => _f.Git.RunAsync(_f.Root, args, default);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory]
    [InlineData("remote: TF401027: You need the Git 'GenericContribute' permission to perform this action.", "skrivetilgang")]
    [InlineData("fatal: Authentication failed for 'https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests/'", "Logg inn med git én gang på denne maskinen")]
    [InlineData("fatal: could not read Username for 'https://dev.azure.com': terminal prompts disabled", "Logg inn med git én gang på denne maskinen")]
    [InlineData("! [remote rejected] main -> main (TF402455: Pushes to this branch are not permitted)", "main er beskyttet – riktig")]
    [InlineData("fatal: unable to access 'https://dev.azure.com/': Could not resolve host: dev.azure.com", "fant ikke repoet")]
    [InlineData("remote: TF401019: The Git repository with name or identifier M2lbE2eTests does not exist", "finnes ikke")]
    public void Git_failures_are_explained_in_plain_Norwegian_without_echoing_git(string stderr, string expected)
    {
        var text = HeadlessE2eGit.Explain(new HeadlessE2eGitResult(128, "", stderr, false), "Kunne ikke sende grenen");
        text.Should().Contain(expected);
        text.Should().NotContain("dev.azure.com", "git's own output is not echoed");
    }

    [Fact]
    public void Nothing_Headless_E2E_stores_holds_a_credential_field()
    {
        typeof(HeadlessE2eState).GetProperties().Select(p => p.Name)
            .Should().NotContain(n => n.Contains("Pat", StringComparison.Ordinal) || n.Contains("Token", StringComparison.Ordinal) || n.Contains("Password", StringComparison.Ordinal) || n.Contains("Secret", StringComparison.Ordinal));
        typeof(HeadlessE2eSettingsUpdate).GetProperties().Select(p => p.Name)
            .Should().NotContain(n => n.Contains("Pat", StringComparison.Ordinal) || n.Contains("Token", StringComparison.Ordinal) || n.Contains("Password", StringComparison.Ordinal));
    }

    [Fact]
    public void The_branch_name_is_never_the_target_branch()
    {
        HeadlessE2eNames.BranchPrefix.Should().Be("birknext/headless-e2e/");
        _f.Service.SaveSettings(new(_f.Remote, "birknext/headless-e2e/x", "M2lbE2eTests", null, null, true)).Errors.Should().NotBeEmpty();
    }
}
