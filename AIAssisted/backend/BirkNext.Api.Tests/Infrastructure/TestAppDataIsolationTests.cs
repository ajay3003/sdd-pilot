using BirkNext.Api.Services;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.Api.Tests.Utilities;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BirkNext.Api.Tests.Infrastructure;

/// <summary>No test host may write into the developer's App_Data (a full suite once rotated the running BirkNext's launch code).</summary>
public sealed class TestAppDataIsolationTests
{
    [Fact]
    public void Test_hosts_use_a_temporary_App_Data_never_the_API_projects_own()
    {
        using var factory = TestHostConfiguration.CreateDefaultHostWithEnginesDisabled();
        var environment = factory.Services.GetRequiredService<IWebHostEnvironment>();
        var root = Path.GetFullPath(AppDataLocation.Root(environment));

        TestAppDataIsolation.ApiProjectFolder.Should().NotBeNull("the tests run from the source tree");
        Path.GetFullPath(environment.ContentRootPath).TrimEnd('\\', '/').Should().BeEquivalentTo(Path.GetFullPath(TestAppDataIsolation.ApiProjectFolder!).TrimEnd('\\', '/'));
        root.Should().NotStartWith(Path.GetFullPath(Path.Combine(TestAppDataIsolation.ApiProjectFolder!, "App_Data")));
        root.Should().StartWith(Path.GetFullPath(TestAppDataIsolation.Redirected!));
        var session = factory.Services.GetRequiredService<BirkNext.Api.Services.LocalSecurity.LocalSessionService>();
        Path.GetFullPath(session.CodePath).Should().StartWith(root, "the launch code of a test host is never the developer's");
    }

    // ── V4 round 3 (2026-11-28): fail closed — the protection is resolved from independent sources and never skipped ──

    private static string Api => TestAppDataIsolation.ApiProjectFolder!;

    private static string FakeApiFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "birknext-fake-api-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "BirkNext.Api.csproj"), "<Project />");
        return dir;
    }

    [Fact]
    public void This_run_has_proven_isolation()
    {
        TestAppDataIsolation.Unavailable.Should().BeNull();
        Path.GetFullPath(TestAppDataIsolation.Redirected!).Should().StartWith(Path.GetFullPath(Path.GetTempPath()));
        Path.GetFullPath(TestAppDataIsolation.Redirected!).Should().NotStartWith(Path.GetFullPath(Api));
    }

    [Fact]
    public void Normal_repository_build_all_sources_agree()
    {
        TestAppDataIsolation.Resolve(Api, Api, Api).Should().Be(new TestAppDataIsolation.Resolution(Path.GetFullPath(Api).TrimEnd(Path.DirectorySeparatorChar, '/'), null));
    }

    [Theory]
    [InlineData(true, false, true)]   // build output outside the repository, manifest present
    [InlineData(false, false, true)]  // outside the repository, no manifest: the source tree this assembly was compiled from
    [InlineData(true, false, false)]  // manifest only
    public void An_alternate_build_location_still_resolves_the_api_folder(bool manifest, bool walkedUp, bool fromSource)
    {
        var r = TestAppDataIsolation.Resolve(manifest ? Api : null, walkedUp ? Api : null, fromSource ? Api : null);
        r.Failure.Should().BeNull();
        r.ApiFolder.Should().Be(Path.GetFullPath(Api).TrimEnd(Path.DirectorySeparatorChar, '/'));
    }

    [Fact]
    public void An_unknown_repository_root_stops_the_run_instead_of_skipping_protection()
    {
        TestAppDataIsolation.Resolve(null, null, null).Failure.Should().Contain("found neither");
    }

    [Fact]
    public void Two_different_api_folders_are_ambiguous_and_stop_the_run()
    {
        var other = FakeApiFolder();
        try { TestAppDataIsolation.Resolve(Api, null, other).Failure.Should().Contain("ambiguous"); }
        finally { Directory.Delete(other, recursive: true); }
    }

    [Fact]
    public void A_folder_without_the_api_project_is_refused()
    {
        var empty = Path.Combine(Path.GetTempPath(), "birknext-not-api-" + Guid.NewGuid().ToString("N"));
        TestAppDataIsolation.Resolve(empty, null, null).Failure.Should().Contain("holds no BirkNext.Api.csproj");
    }

    [Fact]
    public void Unsafe_App_Data_targets_are_refused_and_a_fresh_temp_folder_is_accepted()
    {
        var temp = Path.GetTempPath();
        TestAppDataIsolation.ValidateRedirect(Api, Path.Combine(Api, "App_Data", "x"), temp).Should().Contain("inside the API project");
        TestAppDataIsolation.ValidateRedirect(Api, Path.Combine(Path.GetPathRoot(Api)!, "birknext-outside-temp"), temp).Should().Contain("not under the temp directory");
        TestAppDataIsolation.ValidateRedirect(Api, temp, temp).Should().Contain("already exists");
        TestAppDataIsolation.ValidateRedirect(Api, Path.Combine(temp, "birknext-test-content", Guid.NewGuid().ToString("N")), temp).Should().BeNull("a fresh folder of this run");
    }

    [Fact]
    public void The_effective_database_is_this_runs_disposable_one_never_the_users()
    {
        var effective = new Npgsql.NpgsqlConnectionStringBuilder(TestDatabaseIsolation.ConfiguredConnection).Database;
        effective.Should().Be(TestDatabaseIsolation.RunDatabase);
        TestPostgres.IsTemporaryName(effective).Should().BeTrue();
        effective.Should().NotBe(TestDatabaseIsolation.UserDatabase);
    }

    [Fact]
    public void A_test_with_its_own_content_root_keeps_its_own_App_Data()
    {
        var own = Path.Combine(Path.GetTempPath(), "birknext-own-root-" + Guid.NewGuid().ToString("N"));
        AppDataLocation.Root(own).Should().Be(Path.Combine(own, "App_Data"));
    }
}
