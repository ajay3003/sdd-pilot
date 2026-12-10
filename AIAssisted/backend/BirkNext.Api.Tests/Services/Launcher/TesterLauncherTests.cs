extern alias LauncherProject;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using LauncherProject::BirkNext.Launcher;
using Path = System.IO.Path;
using Profiles = LauncherProject::BirkNext.BuildInfo.RuntimeProfile;

namespace BirkNext.Api.Tests.Services.Launcher;

/// <summary>
/// The TesterNative launcher's decisions, without starting PostgreSQL, the backend or a browser: profile selection, data-folder state
/// classification (never initdb over existing files), secure database configuration, package integrity, port choice, backups that may be
/// pruned, the backend's environment and the frontend settings. The real processes are exercised by the isolated package acceptance.
/// </summary>
public sealed class TesterLauncherTests
{
    private static RuntimeManifest Manifest(int major = 16) => new()
    {
        Format = 1, Distribution = "WindowsTesterPackage", DefaultRuntimeProfile = "TesterNative",
        PostgreSql = new RuntimeManifest.BundledPostgres { Version = $"{major}.13", Major = major },
        K6 = new RuntimeManifest.BundledK6 { Version = "1.0.0", Sha256 = new string('c', 64) },
    };

    private static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "birknext-launcher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    // ── Profile and options ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_package_default_selects_TesterNative_and_an_explicit_profile_wins_but_never_switches_to_developer_mode()
    {
        ProfileSelection.Resolve(null, "TesterNative").Should().Be((Profiles.TesterNative, "package default"));
        ProfileSelection.Resolve("testernative", "TesterNative").Should().Be((Profiles.TesterNative, "command line"));
        FluentActions.Invoking(() => ProfileSelection.Resolve("DeveloperContainer", "TesterNative")).Should().Throw<LauncherException>()
            .Which.Message.Should().Contain("scripts/start-local.ps1", "developer mode is a different launcher, never a switch inside the tester package");
        FluentActions.Invoking(() => ProfileSelection.Resolve("Hybrid", "TesterNative")).Should().Throw<LauncherException>().Which.ExitCode.Should().Be(64);
        FluentActions.Invoking(() => ProfileSelection.Resolve(null, null)).Should().Throw<LauncherException>().WithMessage("*cannot be determined*");
    }

    [Fact]
    public void Options_are_explicit_and_a_data_folder_must_be_a_full_path()
    {
        LauncherOptions.Parse([]).Should().Match<LauncherOptions>(o => o.Command == "start" && !o.NoBrowser && o.RuntimeProfile == null);
        LauncherOptions.Parse(["--no-browser", "--data-dir", "C:\\Data\\BN", "--status"]).Should().Match<LauncherOptions>(o => o.Command == "status" && o.NoBrowser && o.DataDirectory == "C:\\Data\\BN");
        FluentActions.Invoking(() => LauncherOptions.Parse(["--data-dir", "relative"])).Should().Throw<LauncherException>();
        FluentActions.Invoking(() => LauncherOptions.Parse(["--podman"])).Should().Throw<LauncherException>().Which.ExitCode.Should().Be(64);
        FluentActions.Invoking(() => LauncherOptions.Parse(["--runtime-profile"])).Should().Throw<LauncherException>();
    }

    [Fact]
    public void The_tester_data_folder_is_profile_specific_and_never_the_developer_setup()
    {
        var root = DataLayout.Default(Profiles.TesterNative);
        root.Should().EndWith(Path.Combine("BirkNext", "TesterNative"));
        var data = new DataLayout(root);
        data.Database.Should().StartWith(root);
        data.AppData.Should().StartWith(root).And.NotContain("App_Data");
    }

    // ── Database state: never initdb over files it did not create ─────────────────────────────────────────

    private static (PostgresManager Manager, DataLayout Data) Postgres(int bundledMajor = 16)
    {
        var data = new DataLayout(TempDir());
        data.Create();
        var package = new PackageLayout(TempDir(), Manifest(bundledMajor));
        return (new PostgresManager(package, data, new LauncherLog(data.Logs)), data);
    }

    [Fact]
    public void Database_state_is_classified_from_the_files_and_BirkNexts_own_record()
    {
        var (pg, data) = Postgres();
        pg.State(out _).Should().Be(ClusterState.NotInitialized);

        Directory.CreateDirectory(data.Database);
        File.WriteAllText(Path.Combine(data.Database, "PG_VERSION"), "16");
        pg.State(out var unknown).Should().Be(ClusterState.UnknownFiles, "files without BirkNext's record are never initialised over");
        unknown.Should().Contain("not created by this BirkNext launcher");

        StateFile.Write(data.InitializationFile, new { state = "Initializing" });
        pg.State(out _).Should().Be(ClusterState.InterruptedInitialization);
        File.Delete(data.InitializationFile);

        StateFile.Write(data.ClusterFile, new ClusterRecord { SystemIdentifier = "1", Major = 16, DataDirectory = data.Database, Port = 55432 });
        pg.State(out _).Should().Be(ClusterState.Initialized);

        File.WriteAllText(Path.Combine(data.Database, "PG_VERSION"), "17");
        pg.State(out var newer).Should().Be(ClusterState.IncompatibleVersion);
        newer.Should().Contain("newer than the bundled PostgreSQL 16", "an older binary is never started on a newer data directory");
        File.WriteAllText(Path.Combine(data.Database, "PG_VERSION"), "15");
        pg.State(out var older).Should().Be(ClusterState.IncompatibleVersion);
        older.Should().Contain("needs a PostgreSQL upgrade");

        File.Delete(Path.Combine(data.Database, "PG_VERSION"));
        pg.State(out _).Should().Be(ClusterState.MissingFiles, "a recorded cluster whose files vanished is reported, never silently recreated");
    }

    [Fact]
    public void The_database_listens_on_loopback_only_and_requires_SCRAM_for_the_two_BirkNext_roles()
    {
        var conf = PostgresManager.Configuration(55432, "C:\\Users\\t\\AppData\\Local\\BirkNext\\TesterNative\\logs\\postgresql");
        conf.Should().Contain("listen_addresses = '127.0.0.1'").And.Contain("port = 55432").And.Contain("unix_socket_directories = ''")
            .And.Contain("password_encryption = 'scram-sha-256'").And.Contain("log_rotation_size").And.Contain("C:/Users/t/AppData");
        var hba = PostgresManager.HostBasedAuthentication();
        var rules = hba.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        rules.Should().HaveCount(4).And.OnlyContain(r => r.EndsWith("scram-sha-256") && r.Contains("127.0.0.1/32"));
        rules.Should().ContainSingle(r => r.Contains("birknext_app") && r.Contains("birknext_restore_")).Which.Should().Contain("\"/^birknext_restore_[0-9a-f]{12}$\"",
            "the application role may also open the isolated restore databases it owns, matched exactly (never all databases)");
        hba.Should().NotContain("trust").And.NotContain("0.0.0.0").And.NotContain("::/0");
        rules.Should().Contain(r => r.StartsWith("host") && r.Contains("birknext_app") && r.Contains(" birknext "), "the application role reaches only its own database");
        rules.Should().ContainSingle(r => r.Contains(DatabaseCredentials.ProvisionerUser)).Which.Should().StartWith("host    postgres ",
            "the restore-provisioning role reaches only the maintenance database, where it can create a new database and nothing else");
    }

    [Fact]
    public void The_restore_provisioning_role_is_narrow_and_the_application_role_never_gets_CREATEDB()
    {
        var statements = string.Join("\n", PostgresManager.ProvisionerStatements("birknext_app", "Pw23456789abcdefghijkmnopqrstuvw", 17));
        statements.Should().Contain("CREATE ROLE birknext_restore_provisioner LOGIN NOSUPERUSER CREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT")
            .And.Contain("ALTER ROLE birknext_restore_provisioner WITH LOGIN NOSUPERUSER CREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT",
                "an existing role is re-asserted narrow on every start")
            .And.Contain("GRANT birknext_app TO birknext_restore_provisioner WITH INHERIT FALSE, SET TRUE", "only to create databases OWNED BY the application role")
            .And.Contain("GRANT CONNECT ON DATABASE postgres TO birknext_restore_provisioner");
        statements.Should().NotContain("ALTER ROLE birknext_app").And.NotMatchRegex(@"(?<![A-Z])(SUPERUSER|CREATEROLE|REPLICATION|BYPASSRLS)", "only the NO… forms of the broad attributes appear");
        string.Join("\n", PostgresManager.ProvisionerStatements("birknext_app", "x", 15)).Should().Contain("GRANT birknext_app TO birknext_restore_provisioner")
            .And.NotContain("SET TRUE", "the WITH SET option exists from PostgreSQL 16");
    }

    [Fact]
    public void A_data_folder_that_cannot_be_created_is_a_plain_startup_failure_not_an_unhandled_exception()
    {
        // Packaged acceptance FX-04: a write-denied data folder crashed Start-BirkNext.exe with an unhandled UnauthorizedAccessException
        // (exit 0xE0434352, stack trace, window closes). A file where the folder should be gives the same IOException family on every OS.
        var blocker = Path.Combine(TempDir(), "data");
        File.WriteAllText(blocker, "not a folder");

        var act = () => new DataLayout(blocker).Create();

        var failure = act.Should().Throw<LauncherException>().Which;
        failure.Message.Should().Be($"BirkNext cannot write to its data folder: {Path.GetFullPath(blocker)}");
        failure.Action.Should().Contain("--data-dir");
        failure.Technical.Should().StartWith("IOException");
        failure.ExitCode.Should().Be(2);
    }

    [Fact]
    public void DEF_V4_R11_L01_a_backend_Windows_refuses_to_start_reports_that_reason_and_stopping_it_does_not_hide_it()
    {
        // Round 11 package verification: a Defender attack-surface-reduction rule refused BirkNext.Api.exe; the launcher then reported
        // «unexpected error: No process is associated with this object» because stopping read HasExited on a never-started Process.
        // A file that is not a program is refused by Process.Start the same way (Win32Exception) on every platform.
        var root = TempDir();
        var package = new PackageLayout(root, Manifest());
        Directory.CreateDirectory(package.Backend);
        File.WriteAllText(package.BackendExe, "not a program");
        var data = new DataLayout(TempDir());
        var backend = new BackendProcess(package, data, new LauncherLog(data.Logs));

        var start = () => backend.Start(new Ports.Assignment(55433, 5480, 5481), DatabaseCredentials.New());

        start.Should().Throw<LauncherException>().Which.Message.Should().Be("Windows did not allow the BirkNext service to start.");
        backend.HasExited.Should().BeTrue("a process that never started is not running");
        backend.ProcessId.Should().BeNull();
        backend.ExitCode.Should().BeNull();
        var stop = () => backend.Dispose();
        stop.Should().NotThrow("stopping must never replace the start error the tester has to act on");
    }

    [Fact]
    public void The_backend_gets_a_restore_provisioning_login_only_when_one_was_provisioned()
    {
        var data = new DataLayout(TempDir());
        var package = new PackageLayout("C:\\Pkg\\BirkNext-Tester", Manifest());
        var old = DatabaseCredentials.New();
        old.ProvisionerPassword.Should().BeNull("credentials written by earlier launchers have no provisioning role");
        BackendProcess.Environment(package, data, new Ports.Assignment(55433, 5480, 5481), old)["Backup__RestoreProvisioning__ConnectionString"].Should().BeEmpty();

        var provisioned = old with { ProvisionerPassword = DatabaseCredentials.NewPassword() };
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(BackendProcess.Environment(package, data, new Ports.Assignment(55433, 5480, 5481), provisioned)["Backup__RestoreProvisioning__ConnectionString"]);
        connection.Host.Should().Be("127.0.0.1");
        connection.Database.Should().Be("postgres");
        connection.Username.Should().Be(DatabaseCredentials.ProvisionerUser).And.NotBe(provisioned.AdminUser, "never the cluster administrator");
        provisioned.ToString().Should().NotContain(provisioned.ProvisionerPassword!);

        var file = Path.Combine(TempDir(), "secrets.bin");
        provisioned.Save(file);
        DatabaseCredentials.Load(file).Should().Be(provisioned);
    }

    [Fact]
    public void Only_older_automatic_pre_upgrade_backups_may_be_pruned()
    {
        var files = Enumerable.Range(1, 8).Select(i => $"C:\\b\\birknext-2026110{i}-120000-pre-upgrade.dump").Append("C:\\b\\birknext-20260101-120000-manual.dump").ToList();
        var prunable = PostgresManager.PrunablePreUpgradeBackups(files);
        prunable.Should().HaveCount(3).And.OnlyContain(f => f.EndsWith("-pre-upgrade.dump"));
        prunable.Should().NotContain(f => f.Contains("20261108") || f.Contains("20261104"), "the newest five are kept");
        prunable.Should().NotContain(f => f.Contains("manual"));
    }

    // ── Package integrity ────────────────────────────────────────────────────────────────────────────────

    private static string Package(params (string Path, string Content)[] files)
    {
        var root = TempDir();
        var hashes = new List<object>();
        foreach (var (p, c) in files)
        {
            var full = Path.Combine(root, p.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, c);
            hashes.Add(new { path = p, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(full))).ToLowerInvariant() });
        }
        File.WriteAllText(Path.Combine(root, "package-manifest.json"), JsonSerializer.Serialize(new { format = 2, files = files.Select(f => f.Path), fileHashes = hashes }));
        return root;
    }

    [Fact]
    public void Package_integrity_detects_missing_changed_and_out_of_package_entries()
    {
        var root = Package(("runtime/k6/k6.exe", "k6"), ("AIAssisted/backend/BirkNext.Api.exe", "api"), ("config/runtime-manifest.json", "{}"));
        PackageIntegrity.Verify(root).Should().Match<PackageIntegrity.Result>(r => r.Ok && r.Checked == 3);
        File.AppendAllText(Path.Combine(root, "runtime", "k6", "k6.exe"), "tampered");
        PackageIntegrity.Verify(root).Changed.Should().Equal("runtime/k6/k6.exe");
        PackageIntegrity.Verify(root, ["AIAssisted/backend/BirkNext.Api.exe"]).Ok.Should().BeTrue("the quick check covers only the listed runtime files");
        File.Delete(Path.Combine(root, "AIAssisted", "backend", "BirkNext.Api.exe"));
        PackageIntegrity.Verify(root, ["AIAssisted/backend/BirkNext.Api.exe"]).Missing.Should().Equal("AIAssisted/backend/BirkNext.Api.exe");
        PackageIntegrity.Verify(root, ["runtime/postgresql/bin/postgres.exe"]).Missing.Should().Contain("runtime/postgresql/bin/postgres.exe", "an expected file the manifest does not list is missing");

        var traversal = Package(("a.txt", "a"));
        File.WriteAllText(Path.Combine(traversal, "package-manifest.json"), JsonSerializer.Serialize(new { format = 2, fileHashes = new[] { new { path = "../outside.txt", sha256 = new string('0', 64) } } }));
        PackageIntegrity.Verify(traversal).Changed.Should().Equal("../outside.txt");
        File.WriteAllText(Path.Combine(traversal, "package-manifest.json"), "{ \"format\": 1 }");
        FluentActions.Invoking(() => PackageIntegrity.Verify(traversal)).Should().Throw<LauncherException>().WithMessage("*damaged*");
        File.Delete(Path.Combine(traversal, "package-manifest.json"));
        FluentActions.Invoking(() => PackageIntegrity.Verify(traversal)).Should().Throw<LauncherException>().WithMessage("*incomplete*");
    }

    // ── BUG-005 (2026-11-27): «This BirkNext package has been changed after it was built: 6 file(s) differ» after normal use ──

    private const string Pyc = "runtime/translation/lib/sentencepiece/__pycache__/__init__.cpython-312.pyc";

    [Fact]
    public void BUG005_a_package_listing_python_caches_starts_after_python_rewrote_them_and_real_tampering_is_still_refused()
    {
        // A, B: a freshly extracted package of an older build that listed the six caches verifies.
        var root = Package(("runtime/k6/k6.exe", "k6"), ("runtime/translation/lib/sentencepiece/__init__.py", "import _sentencepiece"), (Pyc, "pyc as built"),
            ("runtime/translation/lib/ctranslate2/__pycache__/version.cpython-312.pyc", "pyc as built"), ("runtime/translation/python/python.exe", "python"));
        PackageIntegrity.Verify(root).Ok.Should().BeTrue();

        // C, D, E: Python rewrote its caches during normal use (as it did on the tester PC); a restart still verifies, and the launcher says why.
        File.WriteAllText(Path.Combine(root, Pyc.Replace('/', Path.DirectorySeparatorChar)), "pyc rewritten by Python for the extracted source");
        var afterUse = PackageIntegrity.Verify(root);
        afterUse.Ok.Should().BeTrue("a generated cache is not package content");
        afterUse.GeneratedCaches.Should().HaveCount(2);
        afterUse.Changed.Should().BeEmpty();

        // F: genuine tampering with the Python source, the interpreter or another runtime file is still refused, byte for byte.
        File.AppendAllText(Path.Combine(root, "runtime", "translation", "lib", "sentencepiece", "__init__.py"), " import os; os.system('x')");
        File.AppendAllText(Path.Combine(root, "runtime", "translation", "python", "python.exe"), "tampered");
        PackageIntegrity.Verify(root).Changed.Should().Equal("runtime/translation/lib/sentencepiece/__init__.py", "runtime/translation/python/python.exe");

        // Only a .pyc inside a __pycache__ folder counts as a cache: a .pyc elsewhere, or another file in __pycache__, is verified as usual.
        PackageIntegrity.IsGeneratedCache(Pyc).Should().BeTrue();
        PackageIntegrity.IsGeneratedCache("runtime/translation/lib/evil.pyc").Should().BeFalse();
        PackageIntegrity.IsGeneratedCache("runtime/translation/lib/x/__pycache__/payload.dll").Should().BeFalse();
    }

    [Fact]
    public void BUG005_the_translator_python_never_reads_or_writes_bytecode_inside_the_package()
    {
        var args = BirkNext.Api.Services.TestPlanning.OfflineTranslation.OfflineTranslationEngine.PythonArguments("helper.py", "model", "spm", 2);
        args.Should().ContainInOrder("-I", "-B");
        var prefix = args.Single(a => a.StartsWith("pycache_prefix=", StringComparison.Ordinal))["pycache_prefix=".Length..];
        Path.IsPathRooted(prefix).Should().BeTrue();
        prefix.Should().NotContain("runtime" + Path.DirectorySeparatorChar + "translation", "the cache location is outside the package");
    }

    [Fact]
    public void BUG005_many_files_are_hashed_by_several_readers_with_deterministic_results_and_progress()
    {
        // H: the full check reads files in parallel (antivirus scans each first read; measured 47.4 s → 10.2 s for 843 files), and the outcome
        // and progress are the same as one reader's.
        var files = Enumerable.Range(0, 40).Select(i => ($"runtime/f{i:00}.dll", new string((char)('a' + i % 26), 1000 + i))).ToArray();
        var root = Package(files);
        foreach (var i in new[] { 31, 7, 19 }) File.AppendAllText(Path.Combine(root, "runtime", $"f{i:00}.dll"), "x");
        var reports = new List<PackageIntegrity.Progress>();
        var result = PackageIntegrity.Verify(root, progress: reports.Add);
        result.Changed.Should().Equal("runtime/f07.dll", "runtime/f19.dll", "runtime/f31.dll");
        reports.Should().HaveCount(80);
        reports.Select(r => r.Done).Should().BeInAscendingOrder();
        reports[^1].Should().Match<PackageIntegrity.Progress>(r => r.Done == 40 && r.BytesDone == r.BytesTotal);
        PackageIntegrity.Readers.Should().BeInRange(1, 4);
    }

    // ── Package check progress (regression: a first start stayed at "Checking application files" with no feedback) ─────────────────

    [Fact]
    public void The_full_check_reports_progress_for_every_file_and_ends_complete()
    {
        var root = Package(("runtime/k6/k6.exe", new string('k', 3000)), ("AIAssisted/backend/BirkNext.Api.exe", "api"), ("config/runtime-manifest.json", "{}"));
        var reports = new List<PackageIntegrity.Progress>();

        var result = PackageIntegrity.Verify(root, progress: reports.Add);

        result.Ok.Should().BeTrue();
        reports.Should().HaveCount(6, "one report before and one after each of the three files");
        reports.Where(r => r.Current is not null).Select(r => r.Current).Should().BeEquivalentTo("runtime/k6/k6.exe", "AIAssisted/backend/BirkNext.Api.exe", "config/runtime-manifest.json");
        reports[^1].Should().Match<PackageIntegrity.Progress>(r => r.Done == 3 && r.Total == 3 && r.BytesDone == r.BytesTotal && r.BytesTotal == 3000 + 3 + 2 && r.Current == null);
        reports.Select(r => r.Done).Should().BeInAscendingOrder();
    }

    [Fact]
    public void A_partial_extraction_is_reported_at_once_without_hashing_the_rest()
    {
        var root = Package(("runtime/k6/k6.exe", "k6"), ("AIAssisted/backend/BirkNext.Api.exe", "api"), ("config/runtime-manifest.json", "{}"));
        File.Delete(Path.Combine(root, "config", "runtime-manifest.json"));
        var reports = new List<PackageIntegrity.Progress>();

        var result = PackageIntegrity.Verify(root, progress: reports.Add);

        result.Missing.Should().Equal("config/runtime-manifest.json");
        result.Ok.Should().BeFalse();
        reports.Should().BeEmpty("a missing file decides the outcome before any file is hashed");
    }

    [Fact]
    public void A_file_another_program_holds_is_reported_by_name_not_as_an_unexpected_error()
    {
        var root = Package(("runtime/k6/k6.exe", "k6"), ("AIAssisted/backend/BirkNext.Api.exe", "api"));
        using (new FileStream(Path.Combine(root, "runtime", "k6", "k6.exe"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = PackageIntegrity.Verify(root);
            result.Ok.Should().BeFalse("a file that cannot be read is not verified");
            result.Unreadable.Should().ContainSingle().Which.Should().StartWith("runtime/k6/k6.exe (");
            result.Missing.Should().BeEmpty();
            result.Changed.Should().BeEmpty();
        }
        PackageIntegrity.Verify(root).Ok.Should().BeTrue("once released, the same file verifies");
    }

    [Fact]
    public void The_check_stops_promptly_when_the_tester_cancels_and_never_reports_success()
    {
        var root = Package(("runtime/k6/k6.exe", "k6"), ("AIAssisted/backend/BirkNext.Api.exe", "api"));
        using var cancel = new CancellationTokenSource();
        var reports = new List<PackageIntegrity.Progress>();

        FluentActions.Invoking(() => PackageIntegrity.Verify(root, progress: p => { reports.Add(p); cancel.Cancel(); }, cancellationToken: cancel.Token))
            .Should().Throw<OperationCanceledException>();
        reports.Should().HaveCount(1, "the check stops in the first file once cancelled");
    }

    [Fact]
    public void Progress_text_counts_files_and_megabytes_and_names_a_file_read_for_a_long_time()
    {
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        var p = new PackageIntegrity.Progress(812, 2739, 210L << 20, 690L << 20, "runtime/k6/k6.exe", now.AddSeconds(-5));

        PackageIntegrity.Describe(p, TimeSpan.FromSeconds(25), now, TimeSpan.FromSeconds(30))
            .Should().Be("Still checking application files: 812 of 2,739 files (30%, 210 of 690 MB), 25 s");
        PackageIntegrity.Describe(p with { CurrentSince = now.AddSeconds(-45) }, TimeSpan.FromSeconds(70), now, TimeSpan.FromSeconds(30))
            .Should().EndWith("— runtime/k6/k6.exe has been read for 45 s; antivirus software may be scanning it");
        PackageIntegrity.Describe(p with { Current = null, CurrentSince = now.AddMinutes(-5) }, TimeSpan.FromSeconds(70), now, TimeSpan.FromSeconds(30))
            .Should().NotContain("antivirus", "between files nothing is slow");
    }

    [Fact]
    public void A_missing_or_invalid_runtime_manifest_is_a_tester_message_not_a_crash()
    {
        var root = TempDir();
        FluentActions.Invoking(() => RuntimeManifest.Read(PackageLayout.RuntimeManifestPath(root))).Should().Throw<LauncherException>().WithMessage("*incomplete*");
        Directory.CreateDirectory(Path.Combine(root, "config"));
        File.WriteAllText(PackageLayout.RuntimeManifestPath(root), "{ not json");
        FluentActions.Invoking(() => RuntimeManifest.Read(PackageLayout.RuntimeManifestPath(root))).Should().Throw<LauncherException>().WithMessage("*damaged*");
        File.WriteAllText(PackageLayout.RuntimeManifestPath(root), JsonSerializer.Serialize(Manifest() with { K6 = new RuntimeManifest.BundledK6 { Sha256 = "short" } }, RuntimeManifest.Json));
        FluentActions.Invoking(() => RuntimeManifest.Read(PackageLayout.RuntimeManifestPath(root))).Should().Throw<LauncherException>().WithMessage("*not valid*");
        File.WriteAllText(PackageLayout.RuntimeManifestPath(root), JsonSerializer.Serialize(Manifest(), RuntimeManifest.Json));
        RuntimeManifest.Read(PackageLayout.RuntimeManifestPath(root)).PostgreSql.Major.Should().Be(16);
    }

    // ── Ports, credentials, environment ──────────────────────────────────────────────────────────────────

    [Fact]
    public void A_busy_port_moves_BirkNext_to_the_next_free_port_and_never_takes_one_already_assigned()
    {
        Ports.Choose(5480, new HashSet<int>(), p => p != 5480).Should().Be(5481);
        Ports.Choose(5480, new HashSet<int> { 5481 }, p => p != 5480).Should().Be(5482);
        FluentActions.Invoking(() => Ports.Choose(5480, new HashSet<int>(), _ => false)).Should().Throw<LauncherException>().WithMessage("*No free local port*");
        Ports.Preferred.Should().Match<Ports.Assignment>(p => p.Backend != 5000 && p.Frontend != 5173 && p.Database != 5432, "the developer ports are never used by default");
    }

    [Fact]
    public void Credentials_are_strong_protected_for_this_user_and_never_printed()
    {
        var pw = DatabaseCredentials.NewPassword();
        pw.Should().HaveLength(32).And.MatchRegex("^[A-Za-z0-9]+$", "no character needs quoting in SQL or a connection string");
        var credentials = DatabaseCredentials.New();
        credentials.ToString().Should().NotContain(credentials.AppPassword).And.NotContain(credentials.AdminPassword);
        new Npgsql.NpgsqlConnectionStringBuilder(credentials.AppConnectionString(55432)).Should().Match<Npgsql.NpgsqlConnectionStringBuilder>(b =>
            b.Host == "127.0.0.1" && b.Port == 55432 && b.Database == credentials.Database && b.Username == credentials.AppUser && b.Password == credentials.AppPassword);
        LauncherLog.Redact(credentials.AppConnectionString(55432)).Should().NotContain(credentials.AppPassword).And.Contain("Password=[redacted]");
        LauncherLog.Redact("PGPASSWORD=abc123 pwd: xyz").Should().Be("PGPASSWORD=[redacted] pwd: [redacted]");
        if (!OperatingSystem.IsWindows()) return;
        var file = Path.Combine(TempDir(), "db-credentials.dat");
        credentials.Save(file);
        File.ReadAllText(file).Should().NotContain(credentials.AppPassword, "stored with DPAPI for this Windows user, never in plaintext");
        DatabaseCredentials.Load(file).Should().Be(credentials);
    }

    [Fact]
    public void The_backend_gets_the_TesterNative_profile_the_native_k6_runner_and_only_the_managed_database()
    {
        var data = new DataLayout(TempDir());
        var package = new PackageLayout("C:\\Pkg\\BirkNext-Tester", Manifest());
        var credentials = DatabaseCredentials.New();
        var env = BackendProcess.Environment(package, data, new Ports.Assignment(55433, 5480, 5481), credentials);
        env["BirkNext__RuntimeProfile"].Should().Be("TesterNative");
        env["BirkNext__Distribution"].Should().Be("WindowsTesterPackage");
        env["PerformanceTests__Runner"].Should().Be("Native");
        env["BirkNext__LocalTesterMode"].Should().Be("true", "the tester gets every QA capability (tests, test plans, settings, backup); the backend still checks its listeners, loopback, Host, Origin and the session");
        env.Keys.Should().NotContain(k => k.StartsWith("Authorization__"), "one explicit Local Tester Mode, no per-capability switches (Prepare test cases was refused with 403 when one was missing, 2026-11-18)");
        env["PerformanceTests__Native__K6Path"].Should().Be(Path.Combine("C:\\Pkg\\BirkNext-Tester", "runtime", "k6", "k6.exe"));
        env["PerformanceTests__Native__K6Sha256"].Should().Be(new string('c', 64));
        // In-app Backup & Transfer uses the package's bundled pg_dump/pg_restore (the root cause of "PostgreSQL tools: Not available" in the package).
        env["Backup__PostgresTools__Mode"].Should().Be("Host");
        env["Backup__PostgresTools__BinDirectory"].Should().Be(Path.Combine("C:\\Pkg\\BirkNext-Tester", "runtime", "postgresql", "bin"), "never the global PATH");
        new Npgsql.NpgsqlConnectionStringBuilder(env["ConnectionStrings__Default"]).Should().Match<Npgsql.NpgsqlConnectionStringBuilder>(b =>
            b.Host == "127.0.0.1" && b.Port == 55433 && b.Database == credentials.Database && b.Username == credentials.AppUser, "only the launcher-managed database, as its own non-superuser role");
        env["ASPNETCORE_URLS"].Should().Be("http://localhost:5480");
        env["FRONTEND_ORIGIN"].Should().Be("http://localhost:5481");
        env["BIRKNEXT_APP_DATA_DIR"].Should().StartWith(data.Root, "mutable files live in the user's data folder, never in the package");
        env["LoggingSettings__LogPath"].Should().StartWith(data.Root);
        env["DOTNET_gcServer"].Should().Be("0", "a single-user desktop backend uses Workstation GC (Server GC held 3.2 GB on a 24-thread machine)");
        env.Keys.Should().NotContain(k => k.Contains("Podman", StringComparison.OrdinalIgnoreCase) || k.Contains("Container", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_frontend_is_served_with_the_actual_backend_address_and_its_other_settings_unchanged()
    {
        var json = FrontendHost.AppSettings("""{ "BackendUrl": "http://localhost:5000", "ExtractionRules": {}, "Authentication": { "Entra": { "TenantId": "" } } }""", 5480);
        using var doc = JsonDocument.Parse(json);
        doc.RootElement.GetProperty("BackendUrl").GetString().Should().Be("http://localhost:5480");
        doc.RootElement.TryGetProperty("Authentication", out _).Should().BeTrue();
        FrontendHost.AppSettings("{}", 5490).Should().Contain("http://localhost:5490");
    }

    [Fact]
    public void Missing_Windows_prerequisites_are_named_in_plain_language()
    {
        var problems = Prerequisites.Problems(fileExists: _ => false, freeBytes: 100L << 20);
        problems.Should().Contain(p => p.Contains("Visual C++ 2015–2022 Redistributable (x64)")).And.Contain(p => p.Contains("free disk space"));
        problems.Should().NotContain(p => p.Contains("Podman", StringComparison.OrdinalIgnoreCase) || p.Contains("WSL") || p.Contains("Docker"));
    }

    [Fact]
    public void One_launcher_per_data_folder()
    {
        var root = TempDir();
        using (var first = SingleInstance.TryAcquire(root))
        {
            first.Should().NotBeNull();
            var second = Task.Run(() => SingleInstance.TryAcquire(root)).Result; // another thread = another owner
            second.Should().BeNull("a second launch never starts a second database or backend on the same data");
        }
        using var again = Task.Run(() => SingleInstance.TryAcquire(root)).Result;
        again.Should().NotBeNull("released on exit");
    }

    // ── Startup reliability (tester distribution) ────────────────────────────────────────────────────────

    [Fact]
    public void QuickEdit_is_switched_off_without_touching_the_other_console_input_flags()
    {
        // ENABLE_QUICK_EDIT_MODE (0x40) off, ENABLE_EXTENDED_FLAGS (0x80) on (required for the change), everything else unchanged.
        ConsoleMode.WithoutQuickEdit(0x01F7).Should().Be(0x01B7);
        ConsoleMode.WithoutQuickEdit(0x0007).Should().Be(0x0087);
        (ConsoleMode.WithoutQuickEdit(uint.MaxValue) & 0x40).Should().Be(0);
    }

    [Fact]
    public async Task The_browser_gets_a_one_time_token_in_the_fragment_never_the_code_and_falls_back_without_one()
    {
        var token = new string('a', 64);
        LocalAccess.BootstrapUrl("http://localhost:5481/", token).Should().Be("http://localhost:5481/#bootstrap=" + token);
        LocalAccess.BootstrapUrl("http://localhost:5481/#old", token).Should().Be("http://localhost:5481/#bootstrap=" + token);
        // No code (not written yet) or no backend: the plain address; the code stays in the start window.
        // Awaited, never .Result: blocking on the continuation deadlocks under xUnit's single-thread limit (it hung regression partition 6b).
        (await LocalAccess.ConnectedUrlAsync("http://localhost:5481/", 1, null, new LauncherLog(TempDir()))).Should().Be("http://localhost:5481/");
        (await LocalAccess.ConnectedUrlAsync("http://localhost:5481/", 1, "ABCD-EFGH-JKLM", new LauncherLog(TempDir())))
            .Should().Be("http://localhost:5481/", "an unreachable backend never blocks the browser and never puts the code in the URL");
    }

    // ── Process ownership (2026-11-19: closing the window left the local database running) ──────────────

    [Theory]
    [InlineData(new[] { "start", "-D", @"C:\Users\x\AppData\Local\BirkNext\TesterNative\database\postgres-data" }, @"C:\pg\pg_ctl.exe start -D C:\Users\x\AppData\Local\BirkNext\TesterNative\database\postgres-data")]
    [InlineData(new[] { "-l", @"C:\Users\Ola Nordmann\logs\pg.log" }, @"C:\pg\pg_ctl.exe -l ""C:\Users\Ola Nordmann\logs\pg.log""")]
    [InlineData(new[] { @"C:\dir with space\" }, @"C:\pg\pg_ctl.exe ""C:\dir with space\\""")]
    [InlineData(new[] { "a\"b", "" }, @"C:\pg\pg_ctl.exe ""a\""b"" """"")]
    public void The_hidden_process_command_line_quotes_like_Windows_parses_it(string[] arguments, string expected) =>
        HiddenProcess.CommandLine(@"C:\pg\pg_ctl.exe", arguments).Should().Be(expected);

    [Fact]
    public async Task Closing_the_window_waits_for_the_stop_and_Ctrl_C_only_asks()
    {
        using var shutdown = new ShutdownCoordinator();
        shutdown.Request(ShutdownReason.CtrlC);
        shutdown.Token.IsCancellationRequested.Should().BeTrue();
        shutdown.Hurried.Should().BeFalse("Ctrl+C leaves time for the ordinary stop");

        // The close handler blocks until the launcher reports its stop (Windows ends the process as soon as the handler returns).
        // A budget far beyond the 300 ms below: under a loaded test host the delay's continuation can run seconds late, and a short budget then
        // expired on its own (seen 2026-11-19 in backend partition 6: the handler returned after 10 s before the check ran).
        var handler = Task.Run(() => shutdown.RequestAndWait(ShutdownReason.WindowClosed, TimeSpan.FromMinutes(5)));
        await Task.Delay(300);
        handler.IsCompleted.Should().BeFalse("the stop has not completed yet");
        shutdown.Hurried.Should().BeTrue("a close after Ctrl+C still uses the short waits");
        shutdown.MarkCompleted();
        (await handler).Should().BeTrue();

        using var stuck = new ShutdownCoordinator();
        stuck.RequestAndWait(ShutdownReason.LogoffOrShutdown, TimeSpan.FromMilliseconds(200)).Should().BeFalse("bounded: the job object ends what is left");
        stuck.Reason.Should().Be(ShutdownReason.LogoffOrShutdown);
        ShutdownCoordinator.CloseBudget.Should().BeLessThan(TimeSpan.FromSeconds(5), "Windows ends a closed console process after about 5 s");
    }

    [Fact]
    public void A_process_started_in_the_launchers_job_ends_with_the_job_and_one_outside_it_does_not()
    {
        if (!OperatingSystem.IsWindows()) return;
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        int owned;
        using var outside = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(cmd, "/c ping -n 30 127.0.0.1 >nul") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            using (var job = LauncherJob.TryCreate())
            {
                job.Should().NotBeNull();
                // Started suspended inside the job, with its own hidden console (what pg_ctl start gets); returns while it still runs.
                HiddenProcess.Run(cmd, ["/c", "ping -n 30 127.0.0.1 >nul"], job, TimeSpan.FromMilliseconds(300), out owned).Should().BeNull("still running");
                job!.Contains(owned).Should().BeTrue();
                job.Contains(outside.Id).Should().BeFalse("only processes this launcher started are in its job");
                System.Diagnostics.Process.GetProcessById(owned).HasExited.Should().BeFalse();
            }
            // The job's last handle is closed (as when the launcher ends in any way): Windows ends what is in it.
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline && Alive(owned)) Thread.Sleep(100);
            Alive(owned).Should().BeFalse("a process in the job never outlives the launcher");
            outside.HasExited.Should().BeFalse("a process outside the job (the tester's browser, another BirkNext) is never affected");
        }
        finally { try { outside.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }

        static bool Alive(int pid)
        {
            try { using var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; }
            catch (ArgumentException) { return false; }
        }
    }

    [Fact]
    public void A_hidden_process_reports_its_exit_code()
    {
        if (!OperatingSystem.IsWindows()) return;
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        using var job = LauncherJob.TryCreate();
        HiddenProcess.Run(cmd, ["/c", "exit 7"], job, TimeSpan.FromSeconds(30), out _).Should().Be(7);
        HiddenProcess.Run(cmd, ["/c", "exit 0"], null, TimeSpan.FromSeconds(30), out _).Should().Be(0);
    }

    /// <summary>2026-12-07 (blocker): an older package on data a newer build used names both builds and says the data is unchanged.</summary>
    /// <summary>2026-12-10 blocker: updated with Update-BirkNext, then after a restart started the old extracted folder.</summary>
    [Fact]
    public void An_older_copy_hands_over_to_the_installed_version_that_last_used_the_data()
    {
        var root = Path.Combine(Path.GetTempPath(), "bn-handover-" + Guid.NewGuid().ToString("N"));
        var installed = Path.Combine(root, "1.0.0-ci.423010");
        Directory.CreateDirectory(installed);
        File.WriteAllText(Path.Combine(installed, "Start-BirkNext.exe"), "");
        File.WriteAllText(Path.Combine(root, "installations.json"), """{ "current": { "folder": "1.0.0-ci.423010", "buildVersion": "1.0.0-ci.423010+ecdeffc9" } }""");
        try
        {
            var old = Path.Combine(root, "extracted-3-dec");
            TesterLauncher.InstalledHandover(root, old, "1.0.0-ci.422198+4c60c162", "1.0.0-ci.423010+ecdeffc9")!.Value.Exe
                .Should().Be(Path.Combine(installed, "Start-BirkNext.exe"));
            TesterLauncher.InstalledHandover(root, installed, "1.0.0-ci.423010+ecdeffc9", "1.0.0-ci.423010+ecdeffc9").Should().BeNull("the installed version itself");
            TesterLauncher.InstalledHandover(root, old, "1.0.0-ci.430000+aaaa", "1.0.0-ci.429000+bbbb").Should().BeNull("the data was last used by another version: never redirected");
            TesterLauncher.InstalledHandover(root, old, "1.0.0-ci.422198+4c60c162", null).Should().BeNull("first run");
            TesterLauncher.InstalledHandover(Path.Combine(root, "none"), old, "1.0.0-ci.422198+4c60c162", "1.0.0-ci.423010+ecdeffc9").Should().BeNull("nothing installed");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>2026-12-10 blocker: the first start only opened the browser to a newer running BirkNext; now it says so.</summary>
    [Fact]
    public void Starting_an_older_package_while_a_newer_BirkNext_runs_says_which_one_is_used()
    {
        TesterLauncher.OtherBuildRunning("1.0.0-ci.422198+4c60c162", "1.0.0-ci.423010+ecdeffc9").Should()
            .Contain("1.0.0-ci.423010").And.Contain("1.0.0-ci.422198").And.Contain("cannot open data that a newer BirkNext has updated");
        TesterLauncher.OtherBuildRunning("1.0.0-ci.422198+4c60c162", "1.0.0-ci.422198+4c60c162").Should().BeNull();
        TesterLauncher.OtherBuildRunning("1.0.0-ci.422198+4c60c162", null).Should().BeNull();
    }

    [Fact]
    public void An_older_package_on_newer_data_names_both_builds()
    {
        var e = TesterLauncher.NewerDatabase("1.0.0-ci.422198+4c60c16220dd94674f65ea46bfed1a505ff06f73", "1.0.0-ci.423010+ecdeffc9aaaa", "InvalidOperationException: The database requires a newer BirkNext");
        e.Message.Should().Be("This package (1.0.0-ci.422198) is older than the BirkNext that last used your data (1.0.0-ci.423010).");
        e.Action.Should().StartWith("Your data was not changed.").And.Contain("newest BirkNext-Tester-Windows-x64").And.Contain("newer than 1.0.0-ci.423010");
        e.Technical.Should().Contain("requires a newer BirkNext");
        TesterLauncher.NewerDatabase("1.0.0-ci.422198", null, null).Message.Should().Be("This package (1.0.0-ci.422198) is older than the BirkNext that last updated your data.");
    }
}
