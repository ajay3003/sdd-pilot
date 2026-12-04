using System.Text;
using System.Text.Json;
using BirkNext.TestPlanning;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// The shared folder for protected test plans (2026-12-04; System Settings → Manual Testing → Protected test plans). Saving a protected plan writes
/// it there as a plan definition file (<see cref="PermanentTestPlanDefinition"/>), one file per plan and Windows user, so two testers saving at the
/// same time never overwrite each other's file. The folder is one setting in App_Data (default <see cref="BuiltInDefaultFolder"/>, or the server
/// configuration's <see cref="DefaultFolderSetting"/>). BirkNext never creates the folder: a folder that does not exist (a drive that is not
/// connected) is reported, and nothing is written.
/// </summary>
public sealed class ProtectedPlanSharing
{
    public const string DefaultFolderSetting = "ManualTesting:ProtectedPlans:ShareFolder";
    public const string BuiltInDefaultFolder = @"I:\Direktoratet\LU\M2LB";
    public const long MaxFileBytes = 2 * 1024 * 1024;
    public const int MaxListedFiles = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _settingsPath;
    private readonly object _gate = new();
    private readonly Func<string> _user;

    private sealed record Saved(string Folder, string UpdatedBy, DateTimeOffset UpdatedAt);

    public ProtectedPlanSharing(string directory, string? defaultFolder, Func<string>? user = null)
    {
        Directory.CreateDirectory(directory);
        _settingsPath = Path.Combine(directory, "protected-plan-sharing.json");
        DefaultFolder = defaultFolder ?? BuiltInDefaultFolder;
        _user = user ?? (() => Environment.UserName);
    }

    public static string DefaultDirectory(IHostEnvironment environment) => ManualTestingDashboardSettingsStore.DefaultDirectory(environment);

    public string DefaultFolder { get; }

    /// <summary>The folder in force ("" = off) and where it comes from.</summary>
    public (string Folder, string Origin, string? UpdatedBy, DateTimeOffset? UpdatedAt) Effective() =>
        Load() is { } saved ? (saved.Folder, "saved", saved.UpdatedBy, saved.UpdatedAt) : (DefaultFolder, "default", null, null);

    /// <summary>Why <paramref name="folder"/> is not a usable folder path (null when it is). "" (off) is valid.</summary>
    public static string? ValidateFolder(string folder)
    {
        if (folder.Length == 0) return null;
        if (folder.Length > 240) return "The folder path is too long (at most 240 characters).";
        if (folder.Any(char.IsControl) || folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || folder.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0)
            return "The folder path contains characters a folder cannot have.";
        if (!Path.IsPathFullyQualified(folder)) return @"Give the full folder path, such as I:\Direktoratet\LU\M2LB or \\server\share\folder.";
        return null;
    }

    /// <summary>Saves the folder ("" = off, null = back to the default). Returns the problem when refused (nothing is saved then).</summary>
    public string? Save(SaveProtectedPlanSharingRequest request, string actor, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (request.Folder is null)
            {
                if (File.Exists(_settingsPath)) File.Delete(_settingsPath);
                return null;
            }
            var folder = request.Folder.Trim();
            if (folder.Length > 0) folder = Path.TrimEndingDirectorySeparator(folder);
            if (ValidateFolder(folder) is { } problem) return problem;
            var temp = _settingsPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new Saved(folder, actor, now), Json));
            File.Move(temp, _settingsPath, true);
            return null;
        }
    }

    /// <summary>«ok», «off» or «unavailable», with the reason in plain English (System Settings).</summary>
    public static (string State, string? Problem) Check(string folder)
    {
        if (folder.Length == 0) return ("off", null);
        if (ValidateFolder(folder) is { } invalid) return ("unavailable", invalid);
        try
        {
            return Directory.Exists(folder) ? ("ok", null)
                : ("unavailable", $"The folder {folder} cannot be reached from this PC: it does not exist, or its drive is not connected. BirkNext does not create it.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ("unavailable", $"The folder {folder} cannot be read: {e.Message}"); }
    }

    /// <summary>The file name for a plan and the Windows user («m03-manuell-integrasjonstest.ola-nordmann.json»).</summary>
    public string FileName(string planKey) => $"{planKey}.{Safe(_user())}.json";

    /// <summary>The Windows user this BirkNext runs as (who shares a plan).</summary>
    public string UserName => (_user() ?? "").Trim() is { Length: > 0 } name ? name : "ukjent bruker";

    /// <summary>The file name of a shared ordinary plan: «testplan-{name}-{key}.json» (fixed when sharing starts; a later rename keeps the file).</summary>
    public static string SharedFileName(string planName, string shareKey) => $"testplan-{Safe(planName)}-{shareKey[..Math.Min(shareKey.Length, 8)]}.json";

    internal static string Safe(string text)
    {
        var chars = (text ?? "").Trim().ToLowerInvariant().Select(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or 'æ' or 'ø' or 'å' ? ch : '-').ToArray();
        var safe = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return safe.Length == 0 ? "bruker" : safe[..Math.Min(safe.Length, 40)].Trim('-');
    }

    /// <summary>Writes the plan file (replacing this user's earlier file for the plan). Norwegian status for the plan page; never throws.</summary>
    public ProtectedPlanShareStatus Write(string planKey, string json, List<string> newIds, List<string> warnings) => WriteFile(FileName(planKey), json, newIds, warnings);

    /// <summary>Removes one of this BirkNext's own files from the folder (when its owner stops sharing). Never throws; false when not removed.</summary>
    public bool DeleteFile(string name)
    {
        var (folder, _, _, _) = Effective();
        if (Check(folder).State != "ok" || name != Path.GetFileName(name) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return false;
        try { var path = Path.Combine(folder, name); if (!File.Exists(path)) return false; File.Delete(path); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Writes a file to the folder by name (replacing it). Norwegian status for the plan page; never throws.</summary>
    public ProtectedPlanShareStatus WriteFile(string name, string json, List<string> newIds, List<string> warnings)
    {
        var (folder, _, _, _) = Effective();
        if (folder.Length == 0) return new(false, null, "Deling av testplaner er slått av i Systeminnstillinger → Manual Testing.", newIds, warnings);
        if (ValidateFolder(folder) is not null) return new(false, null, $"Delingsmappen «{folder}» er ikke en gyldig mappe. Endre den i Systeminnstillinger → Manual Testing.", newIds, warnings);
        var path = Path.Combine(folder, name);
        try
        {
            if (!Directory.Exists(folder))
                return new(false, path, $"Delingsmappen {folder} finnes ikke eller kan ikke nås fra denne PC-en (er stasjonen koblet til?). Testplanen er lagret i BirkNext, men ikke delt.", newIds, warnings);
            var temp = path + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, path, true);
            return new(true, path, null, newIds, warnings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(false, path, $"Filen kunne ikke skrives til delingsmappen: {e.Message} Testplanen er lagret i BirkNext, men ikke delt.", newIds, warnings);
        }
    }

    /// <summary>The plan files in the folder (top level only, newest first), each read and checked as an import would.</summary>
    public List<ProtectedPlanShareFile> Files(Func<string, string, long, DateTimeOffset, ProtectedPlanShareFile> describe)
    {
        var (folder, _, _, _) = Effective();
        if (Check(folder).State != "ok") return [];
        var list = new List<ProtectedPlanShareFile>();
        try
        {
            foreach (var info in new DirectoryInfo(folder).EnumerateFiles("*.json", SearchOption.TopDirectoryOnly).OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxListedFiles))
            {
                if (info.Length > MaxFileBytes) { list.Add(new(info.Name, null, null, 0, info.Length, info.LastWriteTimeUtc, "Larger than 2 MB.")); continue; }
                string text;
                try { text = File.ReadAllText(info.FullName); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { list.Add(new(info.Name, null, null, 0, info.Length, info.LastWriteTimeUtc, "Cannot be read: " + e.Message)); continue; }
                list.Add(describe(info.Name, text, info.Length, info.LastWriteTimeUtc));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>The text of one file in the folder, by its name only (no path). Null with the reason when it cannot be read.</summary>
    public (string? Text, string? Problem) ReadFile(string name)
    {
        var (folder, _, _, _) = Effective();
        if (Check(folder) is { State: not "ok" } state) return (null, state.Problem ?? "Deling er slått av.");
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.Contains("..", StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return (null, "Ugyldig filnavn.");
        var path = Path.Combine(folder, name);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return (null, $"Filen {name} finnes ikke i delingsmappen.");
            if (info.Length > MaxFileBytes) return (null, "Filen er større enn 2 MB.");
            return (File.ReadAllText(path), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, $"Filen kunne ikke leses: {e.Message}"); }
    }

    private Saved? Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_settingsPath)) return null;
            try { return JsonSerializer.Deserialize<Saved>(File.ReadAllText(_settingsPath), Json); }
            catch (JsonException) { return null; }
        }
    }
}
