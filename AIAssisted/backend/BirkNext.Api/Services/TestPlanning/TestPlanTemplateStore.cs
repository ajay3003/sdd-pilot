using System.Text.Json;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Test plan templates (2026-11-26): the read-only built-ins plus the installation's custom templates, stored in App_Data beside the dashboard
/// settings (manual-testing/plan-templates.json; the same storage pattern). A template is structure only. Archiving keeps it (and every plan made
/// from it unchanged); nothing here touches a plan, a case, a revision or Azure DevOps.
/// </summary>
public sealed class TestPlanTemplateStore(string directory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly object _gate = new();
    private string FilePath => System.IO.Path.Combine(directory, "plan-templates.json");

    private sealed record Stored(List<TestPlanTemplate> Templates);

    private List<TestPlanTemplate> Custom()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(FilePath), Json)?.Templates ?? [] : []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    private void Write(List<TestPlanTemplate> custom)
    {
        Directory.CreateDirectory(directory);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new Stored(custom), Json));
        File.Move(temp, FilePath, overwrite: true);
    }

    private static bool IsBuiltInId(string? id) => id?.StartsWith("builtin:", StringComparison.Ordinal) == true;

    /// <summary>
    /// Built-ins first, then custom templates by name; archived ones only when asked for. 2026-12-09 (one seeding rule: everything seeded is
    /// editable and can be removed): a built-in template a person edited or archived is stored under its own id and shown instead of BirkNext's
    /// (still marked as built-in); «Restore missing» takes archived built-ins back, «Reset to default» drops the stored copies.
    /// </summary>
    public List<TestPlanTemplate> List(bool includeArchived = false)
    {
        lock (_gate)
        {
            var custom = Custom();
            var builtIns = TestPlanTemplateRules.BuiltIn.Select(b => custom.FirstOrDefault(c => c.Id == b.Id) is { } own ? own with { BuiltIn = true } : b);
            return [.. builtIns.Where(t => includeArchived || !t.Archived),
                .. custom.Where(t => !IsBuiltInId(t.Id) && (includeArchived || !t.Archived)).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
    }

    /// <summary>2026-12-09 (seed engine): built-in templates, how many are archived (missing) and how many a person edited.</summary>
    public (int Items, int Missing, int Edited) SeedState()
    {
        lock (_gate)
        {
            var custom = Custom();
            var own = TestPlanTemplateRules.BuiltIn.Select(b => (Shipped: b, Own: custom.FirstOrDefault(c => c.Id == b.Id))).Where(x => x.Own is not null).ToList();
            return (TestPlanTemplateRules.BuiltIn.Count, own.Count(x => x.Own!.Archived),
                own.Count(x => !x.Own!.Archived && (x.Own.Name != x.Shipped.Name || x.Own.Description != x.Shipped.Description
                    || System.Text.Json.JsonSerializer.Serialize(x.Own.Suites) != System.Text.Json.JsonSerializer.Serialize(x.Shipped.Suites))));
        }
    }

    /// <summary>«Restore missing»: archived built-in templates are shown again; edits are kept. Returns how many came back.</summary>
    public int RestoreMissingBuiltIns(string actor, DateTimeOffset now)
    {
        lock (_gate)
        {
            var custom = Custom();
            var archived = custom.Where(t => IsBuiltInId(t.Id) && t.Archived).ToList();
            foreach (var t in archived) custom[custom.IndexOf(t)] = t with { Archived = false, UpdatedBy = actor, UpdatedAt = now };
            if (archived.Count > 0) Write(custom);
            return archived.Count;
        }
    }

    /// <summary>«Reset to default»: every built-in template has BirkNext's content again (edits and archiving dropped); custom templates are kept.</summary>
    public int ResetBuiltIns()
    {
        lock (_gate)
        {
            var custom = Custom();
            var removed = custom.RemoveAll(t => IsBuiltInId(t.Id));
            if (removed > 0) Write(custom);
            return TestPlanTemplateRules.BuiltIn.Count;
        }
    }

    public TestPlanTemplate? Find(string id) => List(includeArchived: true).FirstOrDefault(t => t.Id == id);

    /// <summary>Creates (id null) or changes a custom template. Built-ins are refused (copy them with Duplicate). The suites are validated.</summary>
    public TestPlanTemplate Save(string? id, string name, string? description, List<TemplateSuite> suites, string actor, DateTimeOffset now, Guid? savedFromPlan = null)
    {
        if (TestPlanTemplateRules.Validate(name, suites) is { } invalid) throw new ArgumentException(invalid);
        lock (_gate)
        {
            var custom = Custom();
            var clean = name.Trim()[..Math.Min(name.Trim().Length, 120)];
            if (List(includeArchived: false).Any(t => t.Id != id && string.Equals(t.Name.Trim(), clean, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"Det finnes allerede en mal som heter «{clean}».");
            TestPlanTemplate saved;
            if (id is null)
            {
                saved = new TestPlanTemplate { Id = "custom:" + Guid.NewGuid().ToString("N")[..12], Name = clean, Description = description?.Trim(), Suites = suites,
                    CreatedBy = actor, CreatedAt = now, UpdatedBy = actor, UpdatedAt = now, SavedFromPlan = savedFromPlan };
                custom.Add(saved);
            }
            else
            {
                var index = custom.FindIndex(t => t.Id == id);
                // A built-in template is BirkNext's seed: the person's version is stored under the same id (Reset to default drops it).
                if (index < 0 && TestPlanTemplateRules.BuiltIn.FirstOrDefault(b => b.Id == id) is { } shipped) { custom.Add(shipped); index = custom.Count - 1; }
                if (index < 0) throw new System.Collections.Generic.KeyNotFoundException("Malen finnes ikke.");
                saved = custom[index] with { Name = clean, Description = description?.Trim(), Suites = suites, UpdatedBy = actor, UpdatedAt = now };
                custom[index] = saved;
            }
            Write(custom);
            return saved;
        }
    }

    /// <summary>Archive or restore a custom template, or duplicate any template (a built-in's copy is editable).</summary>
    public TestPlanTemplate Apply(string id, TemplateAction action, string actor, DateTimeOffset now)
    {
        lock (_gate)
        {
            var custom = Custom();
            var source = List(includeArchived: true).FirstOrDefault(t => t.Id == id) ?? throw new System.Collections.Generic.KeyNotFoundException("Malen finnes ikke.");
            if (action == TemplateAction.Duplicate)
            {
                var name = source.Name + " (kopi)";
                for (var n = 2; custom.Any(t => t.Name == name); n++) name = $"{source.Name} (kopi {n})";
                var copy = source with { Id = "custom:" + Guid.NewGuid().ToString("N")[..12], Name = name, BuiltIn = false, Archived = false, CreatedBy = actor, CreatedAt = now, UpdatedBy = actor, UpdatedAt = now, SavedFromPlan = null };
                custom.Add(copy);
                Write(custom);
                return copy;
            }
            var index = custom.FindIndex(t => t.Id == id);
            if (index < 0 && source.BuiltIn) { custom.Add(source); index = custom.Count - 1; }
            custom[index] = custom[index] with { Archived = action == TemplateAction.Archive, UpdatedBy = actor, UpdatedAt = now };
            Write(custom);
            return custom[index];
        }
    }
}
