using System.Text.Json;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// System Settings → Manuell testing → Testoversikt (2026-11-25): which dashboard parts are shown. One installation-wide setup (like Translation and
/// Azure DevOps – Test Plans), stored in App_Data as JSON; only explicit choices are written, so a widget's default applies until someone changes
/// it. Changing it never touches plans, cases or source data and writes no plan revision.
/// </summary>
public sealed class ManualTestingDashboardSettingsStore(string directory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly object _gate = new();
    private string FilePath => System.IO.Path.Combine(directory, "dashboard-settings.json");

    public static string DefaultDirectory(IHostEnvironment environment) => System.IO.Path.Combine(AppDataLocation.Root(environment), "manual-testing");

    public ManualTestingDashboardSettings Read()
    {
        lock (_gate)
        {
            // 2026-12-12: a setup saved before «Brukerhistorier» may name the retired US tiles and chart; they are mapped, never an error.
            try { return File.Exists(FilePath) ? ManualTestingDashboard.Migrate(JsonSerializer.Deserialize<ManualTestingDashboardSettings>(File.ReadAllText(FilePath), Json) ?? new()) : new(); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
        }
    }

    /// <summary>Stores the given switches (merged with the saved ones) or resets to defaults. Unknown ids are refused: nothing is written then.</summary>
    public ManualTestingDashboardSettings Save(SaveManualTestingDashboardSettingsRequest request, string actor, DateTimeOffset now)
    {
        // 2026-12-12: an older client may still send the retired US tiles and chart: mapped to «Brukerhistorier» (an «on») or dropped, never refused.
        var switches = request.Visible is null ? null : ManualTestingDashboard.MigrateSwitches(request.Visible);
        var unknown = (switches?.Keys.AsEnumerable() ?? []).Where(k => !ManualTestingDashboard.IsKnown(k)).ToList();
        if (unknown.Count > 0) throw new ArgumentException($"Ukjent del av testoversikten: {string.Join(", ", unknown.Take(5))}.");
        if (request.PlanStructure is { } structure && !PlanStructureTemplates.Known(structure)) throw new ArgumentException($"Ukjent testplanstruktur: {structure}.");
        var tiles = request.Tiles is { } requested ? DashboardKpiTiles.Normalize(requested) : null;
        // The KPI order is a list of display ids; malformed ones are refused, unknown ones are kept and ignored when shown (a tile may come back).
        var order = request.KpiOrder is { } o
            ? o.Count > 60 || o.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 64 || !System.Text.RegularExpressions.Regex.IsMatch(id, @"^[A-Za-z0-9][A-Za-z0-9._\-]*$"))
                ? throw new ArgumentException("Ugyldig rekkefølge for nøkkeltall.") : o.Distinct(StringComparer.Ordinal).ToList()
            : null;
        var slots = request.Slots is { } sl
            ? sl.Any(e => e.Key is not (ManualTestingDashboard.StoriesSection or ManualTestingDashboard.TechnicalStoriesSection) || e.Value < 0 || e.Value >= ManualTestingDashboard.SectionSlots(e.Key).Count)
                ? throw new ArgumentException("Ugyldig plassering av en seksjon.") : sl
            : null;
        lock (_gate)
        {
            var current = request.ResetToDefaults ? new ManualTestingDashboardSettings() : Read();
            var priorSlots = current.Slots;
            // 2026-12-06: the two boards share one setup; each board's «Restore defaults» resets only its own parts.
            var technical = current.Visible.Where(e => ManualTestingDashboard.IsTechnical(e.Key)).ToList();
            if (request.ResetLayout)
                current = new ManualTestingDashboardSettings { PlanStructure = current.PlanStructure, Visible = new(technical, StringComparer.Ordinal) };
            if (request.ResetTechnicalLayout)
                current = current with { Visible = new(current.Visible.Where(e => !ManualTestingDashboard.IsTechnical(e.Key)), StringComparer.Ordinal) };
            var visible = new Dictionary<string, bool>(current.Visible, StringComparer.Ordinal);
            foreach (var (id, on) in switches ?? []) visible[id] = on;
            var savedSlots = new Dictionary<string, int>(priorSlots ?? [], StringComparer.Ordinal);
            if (request.ResetLayout) savedSlots.Remove(ManualTestingDashboard.StoriesSection);
            if (request.ResetTechnicalLayout) savedSlots.Remove(ManualTestingDashboard.TechnicalStoriesSection);
            foreach (var (id, slot) in slots ?? []) savedSlots[id] = slot;
            var saved = new ManualTestingDashboardSettings
            {
                Visible = request.ResetToDefaults ? new(StringComparer.Ordinal) : visible, UpdatedAt = now, UpdatedBy = actor,
                PlanStructure = request.ResetToDefaults ? null : request.PlanStructure ?? current.PlanStructure,
                // Tiles: reset → the defaults (null); a list → exactly that list; otherwise kept. Never touches scenarios, plans or cases.
                Tiles = request.ResetToDefaults || request.ResetTiles ? null : tiles ?? current.Tiles,
                KpiOrder = request.ResetToDefaults ? null : order ?? current.KpiOrder,
                Slots = request.ResetToDefaults || savedSlots.Count == 0 ? null : savedSlots,
            };
            Directory.CreateDirectory(directory);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(saved, Json));
            File.Move(temp, FilePath, overwrite: true);
            return saved;
        }
    }
}
