using System.Runtime.CompilerServices;
using BirkNext.Api.Services;

namespace BirkNext.Api.Tests.Utilities;

/// <summary>
/// Keeps every test host away from the developer's App_Data (2026-11-24). WebApplicationFactory hosts use the API project folder as content root,
/// so they read and wrote the developer's own App_Data: a full suite rotated the running BirkNext's launch code (local-session/launch-code.txt), so
/// the developer could no longer sign in, and wrote settings, audit and stores into the real installation. Hosts with that content root now use a
/// temporary folder of this run (removed afterwards); tests with their own content root are unaffected.
/// </summary>
/// <remarks>
/// V4 round 3 (2026-11-28) — fail closed. Before, when neither the Mvc.Testing manifest nor a walk up from the binaries found the API project
/// (a build output outside the repository without the manifest), the initializer returned silently: no redirect at all, so a host could use the
/// developer's real App_Data. Now the API folder is resolved from three independent sources (manifest, walk up, the repository this file was
/// compiled from); when none resolves, or two disagree, or the redirect target is not a fresh folder under the temp directory outside the real
/// App_Data, the test run STOPS with the reason (<see cref="Unavailable"/>) — the protection is never skipped. Nothing is deleted or changed.
/// </remarks>
internal static class TestAppDataIsolation
{
    public static string? ApiProjectFolder { get; private set; }
    public static string? Redirected { get; private set; }
    /// <summary>Why isolation could not be proven (the run then stops); null when it is in place.</summary>
    public static string? Unavailable { get; private set; }

    public sealed record Resolution(string? ApiFolder, string? Failure);

    [ModuleInitializer]
    internal static void RedirectTheApiProjectsAppData()
    {
        var resolution = Resolve(ManifestContentRoot(), WalkUp(AppContext.BaseDirectory), FromSource());
        if (resolution.Failure is { } failure) Stop(failure);
        ApiProjectFolder = resolution.ApiFolder!;
        var redirected = Path.Combine(Path.GetTempPath(), "birknext-test-content", $"{Environment.ProcessId}-{Guid.NewGuid():N}");
        if (ValidateRedirect(ApiProjectFolder, redirected, Path.GetTempPath()) is { } unsafeTarget) Stop(unsafeTarget);
        Redirected = redirected;
        Directory.CreateDirectory(Redirected);
        AppDataLocation.ContentRootRedirect = (ApiProjectFolder, Redirected);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Redirected, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } };
    }

    private static void Stop(string reason)
    {
        Unavailable = reason;
        throw new InvalidOperationException("Test App_Data isolation cannot be proven — the test run stops instead of risking the developer's App_Data: " + reason);
    }

    /// <summary>
    /// The API project folder hosts use as content root, from the independent sources that found one. None → failure (never «nothing to protect»);
    /// two that disagree → failure (which one a host uses cannot be proven). Each candidate must hold <c>BirkNext.Api.csproj</c>.
    /// </summary>
    public static Resolution Resolve(string? manifest, string? walkedUp, string? fromSource)
    {
        var found = new[] { manifest, walkedUp, fromSource }.OfType<string>().Select(p => Path.GetFullPath(p).TrimEnd('\\', '/')).ToList();
        if (found.Count == 0) return new(null, "the API project folder was found neither in MvcTestingAppManifest.json, nor above the test binaries, nor in the source tree.");
        if (found.FirstOrDefault(p => !File.Exists(Path.Combine(p, "BirkNext.Api.csproj"))) is { } wrong) return new(null, $"{wrong} holds no BirkNext.Api.csproj.");
        var distinct = found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (distinct.Count > 1) return new(null, "the API project folder is ambiguous: " + string.Join(" | ", distinct));
        return new(distinct[0], null);
    }

    /// <summary>Null when <paramref name="redirected"/> is a safe target: under <paramref name="tempRoot"/>, never inside the API folder or its
    /// App_Data, and not an existing folder (a fresh one per run).</summary>
    public static string? ValidateRedirect(string apiFolder, string redirected, string tempRoot)
    {
        static string Norm(string p) => Path.GetFullPath(p).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var target = Norm(redirected);
        if (target.StartsWith(Norm(apiFolder), StringComparison.OrdinalIgnoreCase)) return $"the redirect target {redirected} lies inside the API project (its real App_Data).";
        if (!target.StartsWith(Norm(tempRoot), StringComparison.OrdinalIgnoreCase)) return $"the redirect target {redirected} is not under the temp directory.";
        if (Directory.Exists(redirected)) return $"the redirect target {redirected} already exists (not a fresh folder of this run).";
        return null;
    }

    /// <summary>The content root WebApplicationFactory itself uses (2026-11-25): Microsoft.AspNetCore.Mvc.Testing writes it to
    /// MvcTestingAppManifest.json next to the test binaries, also when the tests are built to another output folder.</summary>
    private static string? ManifestContentRoot()
    {
        var manifest = Path.Combine(AppContext.BaseDirectory, "MvcTestingAppManifest.json");
        if (!File.Exists(manifest)) return null;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
            return json.RootElement.EnumerateObject()
                .Where(p => p.Name.StartsWith("BirkNext.Api,", StringComparison.Ordinal) && p.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                .Select(p => Path.GetFullPath(p.Value.GetString()!)).FirstOrDefault(p => File.Exists(Path.Combine(p, "BirkNext.Api.csproj")));
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or ArgumentException) { return null; }
    }

    private static string? WalkUp(string start)
    {
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "BirkNext.Api", "BirkNext.Api.csproj"))) return Path.Combine(dir.FullName, "BirkNext.Api");
        return null;
    }

    /// <summary>The API project of the repository this file was compiled from (independent of where the binaries are).</summary>
    private static string? FromSource([CallerFilePath] string thisFile = "")
    {
        if (string.IsNullOrEmpty(thisFile)) return null;
        var api = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "BirkNext.Api"));
        return File.Exists(Path.Combine(api, "BirkNext.Api.csproj")) ? api : null;
    }
}
