using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.TestData;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestData;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E phase 2: the flows BirkNext ships, under the one seeding rule — added once (add missing only), editable and deletable
/// like any flow, a delete stays deleted until «Gjenopprett manglende», «Tilbakestill» puts BirkNext's content back (flows a person made are kept).
/// A seeded flow that only reads is approved as shipped; an edit makes it an «Utkast» until it is approved again. A seeded integration flow
/// (it creates data in TT02/QA) ships as an «Utkast»: a person approves it, ticking «Denne testflyten oppretter data».
/// </summary>
public static class HeadlessE2eFlowSeeds
{
    public const string ApprovedBy = "BirkNext (levert med)";

    public static IReadOnlyList<(string SeedId, HeadlessE2eDraftFlow Draft)> All { get; } =
        [.. HeadlessE2eSeedFlows.All.Select(f => (f.FlowId, HeadlessE2eDraftFlow.From(f)))];

    /// <summary>
    /// «Barneprofil» (B022-0059 from the built-in Test Data) is approved on delivery. The other shipped flows start as an Utkast: «Skolenærvær lesing»
    /// reads Test Data us51990 (approval checks that it is there), «Kode 6 og 7 synlighet» needs a second identity, and integration flows create data.
    /// An approved flow whose Test Data is missing would stop generation for every flow, so only the flow whose data always ships is pre-approved.
    /// </summary>
    public static HeadlessE2eFlowRecord Record(string seedId, HeadlessE2eDraftFlow draft, DateTimeOffset now) =>
        draft.Integration is null && seedId == HeadlessE2eSeedFlows.BarneprofilId
        ? new()
        {
            Draft = draft, Origin = HeadlessE2eFlowOrigin.SourceCode, SeedId = seedId, SeedHash = draft.ContentHash(), CreatedAt = now, UpdatedAt = now,
            ApprovedBy = ApprovedBy, ApprovedAt = now, ApprovedHash = draft.ContentHash(), Protected = IsProtected(seedId),
        }
        : new() { Draft = draft, Origin = HeadlessE2eFlowOrigin.SourceCode, SeedId = seedId, SeedHash = draft.ContentHash(), CreatedAt = now, UpdatedAt = now, Protected = IsProtected(seedId) };

    /// <summary>
    /// 2026-12-14 (missing things 3.1): the protected («felles») flows BirkNext ships — like a protected testplan (PermanentTestPlans), read-only,
    /// never deleted, and changed only through «Lag kopi». «Barneprofil» is the shared base flow of the M2lbE2eTests pipeline: every installation
    /// generates the same test from it.
    /// </summary>
    public static IReadOnlySet<string> ProtectedSeeds { get; } = new HashSet<string>(StringComparer.Ordinal) { HeadlessE2eSeedFlows.BarneprofilId };

    public static bool IsProtected(string? seedId) => seedId is not null && ProtectedSeeds.Contains(seedId);

    /// <summary>Adds every shipped flow that was never added (a deleted one stays deleted). Returns how many were added.</summary>
    public static int Ensure(HeadlessE2eStore store, DateTimeOffset now)
    {
        Protect(store, now);
        var state = store.Read();
        if (All.All(s => state.AppliedSeeds.Contains(s.SeedId))) return 0;
        var added = 0;
        store.Update(s =>
        {
            var flows = s.Flows.ToList();
            var applied = s.AppliedSeeds.ToList();
            foreach (var (id, draft) in All.Where(x => !s.AppliedSeeds.Contains(x.SeedId)))
            {
                if (flows.All(f => f.Draft.FlowId != draft.FlowId)) { flows.Add(Record(id, draft, now)); added++; }
                applied.Add(id);
            }
            return s with { Flows = flows, AppliedSeeds = applied };
        });
        return added;
    }

    /// <summary>
    /// A protected flow is always there, as shipped. An installation that has it from before it was protected: unchanged → it becomes the
    /// protected one; changed by a person → the person's version is kept as their own flow («(egen versjon)», an Utkast since its name changed)
    /// and BirkNext's version is added as the protected one. Nothing a person made is lost. Returns how many records changed.
    /// </summary>
    public static int Protect(HeadlessE2eStore store, DateTimeOffset now)
    {
        bool Needs(HeadlessE2eState s) => All.Where(x => IsProtected(x.SeedId)).Any(x =>
            s.Flows.FirstOrDefault(f => f.SeedId == x.SeedId) is not { Protected: true } current || current.Draft.ContentHash() != x.Draft.ContentHash());
        if (!Needs(store.Read())) return 0;
        var changed = 0;
        store.Update(s =>
        {
            var flows = s.Flows.ToList();
            foreach (var (id, draft) in All.Where(x => IsProtected(x.SeedId)))
            {
                var shippedHash = draft.ContentHash();
                var current = flows.FirstOrDefault(f => f.SeedId == id) ?? flows.FirstOrDefault(f => f.SeedId is null && f.Draft.FlowId == draft.FlowId);
                if (current is { Protected: true } && current.Draft.ContentHash() == shippedHash) continue;
                var shipped = Record(id, draft, now) with { CreatedAt = current?.CreatedAt ?? now };
                if (current is null)
                {
                    // A flow a person made with the same test name keeps its content under another name (the generator needs unique test names).
                    for (var i = 0; i < flows.Count; i++)
                        if (HeadlessE2eGenerator.ClassName(flows[i].Draft.Name) == HeadlessE2eGenerator.ClassName(draft.Name))
                            flows[i] = flows[i] with { Draft = flows[i].Draft with { Name = $"{flows[i].Draft.Name} (egen versjon)" }, UpdatedAt = now };
                    flows.Insert(0, shipped);
                    changed++;
                    continue;
                }
                var at = flows.IndexOf(current);
                flows[at] = shipped;
                if (current.Draft.ContentHash() != shippedHash && !current.Protected)
                {
                    var name = HeadlessE2eGenerator.ClassName(current.Draft.Name) == HeadlessE2eGenerator.ClassName(draft.Name) ? $"{current.Draft.Name} (egen versjon)" : current.Draft.Name;
                    var ownId = HeadlessE2eFlowRules.FlowId(name, flows.Select(f => f.Draft.FlowId));
                    flows.Add(current with
                    {
                        Draft = current.Draft with { FlowId = ownId, Name = name }, SeedId = null, SeedHash = null, Protected = false, UpdatedAt = now,
                        Notes = [.. current.Notes, $"«{draft.Name}» er nå en felles testflyt fra BirkNext. Endringene dine er tatt vare på her."],
                    });
                }
                changed++;
            }
            return s with { Flows = flows, AppliedSeeds = [.. s.AppliedSeeds.Union(ProtectedSeeds)] };
        });
        return changed;
    }

    public static int Missing(HeadlessE2eState s) => All.Count(x => s.Flows.All(f => f.SeedId != x.SeedId));

    public static int Edited(HeadlessE2eState s) => s.Flows.Count(f => f.SeedId is not null && f.Draft.ContentHash() != f.SeedHash);

    /// <summary>«Gjenopprett manglende»: adds back the shipped flows that are not there; an edited one is left as it is.</summary>
    public static int RestoreMissing(HeadlessE2eStore store, DateTimeOffset now)
    {
        var added = 0;
        store.Update(s =>
        {
            var flows = s.Flows.ToList();
            foreach (var (id, draft) in All.Where(x => s.Flows.All(f => f.SeedId != x.SeedId && f.Draft.FlowId != x.Draft.FlowId)))
            {
                flows.Add(Record(id, draft, now));
                added++;
            }
            return s with { Flows = flows, AppliedSeeds = [.. s.AppliedSeeds.Union(All.Select(x => x.SeedId))] };
        });
        return added;
    }

    /// <summary>2026-12-14 (Testflyt): «Tilbakestill til BirkNext-versjonen» for one shipped flow (as shipped); false when BirkNext no longer ships it.</summary>
    public static bool ResetOne(HeadlessE2eStore store, string seedId, DateTimeOffset now)
    {
        if (All.FirstOrDefault(x => x.SeedId == seedId) is not { Draft: not null } shipped || shipped.SeedId is null) return false;
        store.Update(s => s with
        {
            Flows = [.. s.Flows.Select(f => f.SeedId == seedId || f.SeedId is null && f.Draft.FlowId == shipped.Draft.FlowId ? Record(seedId, shipped.Draft, now) : f)],
        });
        return true;
    }

    /// <summary>«Tilbakestill til standard»: BirkNext's shipped flows again, as shipped (read flows approved, integration flows as an «Utkast»); flows a person made are kept.</summary>
    public static int Reset(HeadlessE2eStore store, DateTimeOffset now)
    {
        store.Update(s =>
        {
            var seedIds = All.Select(x => x.SeedId).ToHashSet(StringComparer.Ordinal);
            var flowIds = All.Select(x => x.Draft.FlowId).ToHashSet(StringComparer.Ordinal);
            var kept = s.Flows.Where(f => f.SeedId is null ? !flowIds.Contains(f.Draft.FlowId) : !seedIds.Contains(f.SeedId)).ToList();
            return s with { Flows = [.. kept, .. All.Select(x => Record(x.SeedId, x.Draft, now))], AppliedSeeds = [.. s.AppliedSeeds.Union(seedIds)] };
        });
        return All.Count;
    }
}

/// <summary>
/// Phase 2: AQR «Real calls» (saved on this PC, never pushed) as the proposer's input, and Test Data values as input candidates. The saved call
/// keeps no sign-in (it was masked when captured) and the mapping takes no header at all.
/// </summary>
public static class HeadlessE2eSavedCalls
{
    public static HeadlessE2eRecordedCall Map(SavedCall saved)
    {
        var call = saved.Call;
        var path = call.Path.Split('?', '#')[0];
        return new HeadlessE2eRecordedCall(
            saved.Id, saved.Name, call.Method, path, RealCallGrouping.ApiArea(path) ?? "/", RealCallGrouping.Template(path), RealCallGrouping.SameRequestKey(call),
            [.. call.QueryParameters.Select(q => new HeadlessE2eRecordedField(q.Name, q.Value, q.Masked))],
            call.GraphQlOperationType.ToString(), call.GraphQlOperationName, call.GraphQlQuery,
            call.GraphQlVariables is { Kind: ObservedBodyKind.Json, Truncated: false } v ? v.Text : null,
            call.StatusCode,
            call.ResponseBody is { Kind: ObservedBodyKind.Json, Truncated: false } r ? r.Text : null,
            call.ValuesShown, saved.SavedAt, call.SignedInRoles);
    }

    public static bool Offered(SavedCall saved) => !RealCallGrouping.IsNoise(saved.Call);

    public static HeadlessE2eSavedCallView View(SavedCall saved)
    {
        var mapped = Map(saved);
        return new HeadlessE2eSavedCallView(saved.Id, saved.Name, saved.Group ?? RealCallGrouping.For(saved.Call).Group, saved.SubGroup ?? RealCallGrouping.For(saved.Call).SubGroup,
            mapped.Method.Trim().ToUpperInvariant(), mapped.Path, saved.Call.GraphQlOperationName, mapped.OperationType, saved.Call.StatusCode, saved.SavedAt, saved.Call.ValuesShown,
            HeadlessE2eFlowProposer.Refusal(mapped));
    }

    /// <summary>Every value of a Test Data dataset row, as «{testdata:alias/row/field}». A row with a BirkId describes a child.</summary>
    public static IReadOnlyList<HeadlessE2eTestDataCandidate> Candidates(AuthoredTestDataStore testData) =>
        [.. testData.Resources().OrderBy(r => r.Alias, StringComparer.Ordinal).SelectMany(r => r.Current.Content.Rows.SelectMany(row => row.Values
            .Where(v => !string.IsNullOrWhiteSpace(v.Value))
            .Select(v => new HeadlessE2eTestDataCandidate($"{{testdata:{r.Alias}/{row.Id}/{v.Name}}}", $"{r.Alias}/{row.Id}", v.Name,
                $"Test Data {r.Alias} › {row.Id} › {v.Name}", v.Value!.Trim(), row.Values.Any(x => x.Type == TestDataPrimitive.BirkId)))))];
}

/// <summary>Phase 2: a flow's state, variables and approval in plain Norwegian, from the same data the details show.</summary>
public static class HeadlessE2eFlowRules
{
    public static string SourceText(HeadlessE2eFlowOrigin origin) => origin switch
    {
        HeadlessE2eFlowOrigin.SavedCalls => "Lagrede kall",
        HeadlessE2eFlowOrigin.SourceCode => HeadlessE2eCodeProposer.ProposalText,
        _ => "Manuell",
    };

    /// <summary>
    /// Why the flow is «Utdatert», or null: a step made from a saved call whose request (same method, path template and operation) was saved again
    /// later with another operation — another GraphQL document, path or set of query parameters. Values never count.
    /// </summary>
    public static string? Outdated(HeadlessE2eFlowRecord record, IReadOnlyList<SavedCall> calls)
    {
        if (record.Origin != HeadlessE2eFlowOrigin.SavedCalls || calls.Count == 0) return null;
        var reasons = new List<string>();
        foreach (var (step, i) in record.Draft.Steps.Select((s, i) => (s, i)))
        {
            if (step.SourceKey is null || step.SourceFingerprint is null || step.SourceSavedAt is null) continue;
            var newer = calls.Where(c => c.SavedAt > step.SourceSavedAt && RealCallGrouping.SameRequestKey(c.Call) == step.SourceKey)
                .OrderByDescending(c => c.SavedAt).FirstOrDefault();
            if (newer is not null && HeadlessE2eFlowProposer.Fingerprint(HeadlessE2eSavedCalls.Map(newer)) != step.SourceFingerprint)
                reasons.Add($"Steg {i + 1} «{step.Step.Name}»: operasjonen er endret i et nyere lagret kall ({newer.SavedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}).");
        }
        return reasons.Count == 0 ? null : string.Join(" ", reasons);
    }

    /// <summary>The newest saved call of the step's request saved after the step was made, or null.</summary>
    public static SavedCall? Newest(HeadlessE2eDraftStep step, IReadOnlyList<SavedCall> calls) =>
        step.SourceKey is null || step.SourceSavedAt is null ? null
        : calls.Where(c => c.SavedAt > step.SourceSavedAt && RealCallGrouping.SameRequestKey(c.Call) == step.SourceKey).OrderByDescending(c => c.SavedAt).FirstOrDefault();

    /// <summary>Approving an «Utdatert» flow: the tester has checked it against the changed operation, so the newest calls become its source.</summary>
    public static HeadlessE2eDraftFlow AcceptNewest(HeadlessE2eDraftFlow draft, IReadOnlyList<SavedCall> calls) => draft with
    {
        Steps = [.. draft.Steps.Select(step =>
        {
            if (step.SourceKey is null || step.SourceSavedAt is null) return step;
            var newer = calls.Where(c => c.SavedAt > step.SourceSavedAt && RealCallGrouping.SameRequestKey(c.Call) == step.SourceKey).OrderByDescending(c => c.SavedAt).FirstOrDefault();
            return newer is null ? step : step with { SourceFingerprint = HeadlessE2eFlowProposer.Fingerprint(HeadlessE2eSavedCalls.Map(newer)), SourceSavedAt = newer.SavedAt };
        })],
    };

    public static HeadlessE2eFlowState State(HeadlessE2eFlowRecord record, string? outdated) =>
        outdated is not null ? HeadlessE2eFlowState.Utdatert
        : record.ApprovedHash is not null && record.ApprovedHash == record.Draft.ContentHash() ? HeadlessE2eFlowState.Godkjent
        : HeadlessE2eFlowState.Utkast;

    public static string StateReason(HeadlessE2eFlowRecord record, HeadlessE2eFlowState state, string? outdated) => state switch
    {
        HeadlessE2eFlowState.Utdatert => outdated! + " Se over testflyten og godkjenn den på nytt.",
        HeadlessE2eFlowState.Godkjent => $"Godkjent av {record.ApprovedBy} {record.ApprovedAt?.ToLocalTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}. Genereres.",
        _ when record.ApprovedHash is not null => "Endret etter at den ble godkjent. Godkjenn testflyten på nytt for å generere den.",
        _ => "Utkast: genereres ikke før testflyten er godkjent.",
    };

    /// <summary>Each captured value, the step and JSON path it comes from, and where later steps use it (variables, path or checks).</summary>
    public static IReadOnlyList<HeadlessE2eVariableView> Variables(E2eFlow flow)
    {
        var list = new List<HeadlessE2eVariableView>();
        foreach (var step in flow.Steps.OrderBy(s => s.Number))
            foreach (var capture in step.Captures)
            {
                var token = $"{{var:{capture.Name}}}";
                var used = new List<string>();
                foreach (var later in flow.Steps.Where(s => s.Number > step.Number).OrderBy(s => s.Number))
                {
                    var where = new List<string>();
                    if (later.Path.Contains(token, StringComparison.Ordinal)) where.Add(later.Kind == E2eStepKind.Rest ? "stien" : "adressen");
                    where.AddRange(JsonPlaces(later.VariablesJson, token));
                    where.AddRange(later.Checks.Where(c => c.Expected == token).Select(c => $"sjekken «{c.Describe()}»"));
                    if (where.Count > 0) used.Add($"Steg {later.Number} «{later.Name}»: {string.Join(", ", where)}");
                }
                list.Add(new HeadlessE2eVariableView(capture.Name, step.Number, step.Name, capture.Path, used));
            }
        return list;
    }

    private static IEnumerable<string> JsonPlaces(string? json, string token)
    {
        if (string.IsNullOrWhiteSpace(json)) yield break;
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { yield break; }
        var stack = new Stack<(JsonNode? Node, string Path)>([(root, "variables")]);
        var found = new List<string>();
        while (stack.Count > 0)
        {
            var (node, path) = stack.Pop();
            switch (node)
            {
                case JsonObject o: foreach (var (k, v) in o) stack.Push((v, $"{path}.{k}")); break;
                case JsonArray a: for (var i = 0; i < a.Count; i++) stack.Push((a[i], $"{path}[{i}]")); break;
                case JsonValue v when v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() == token: found.Add(path); break;
            }
        }
        foreach (var f in found.Order(StringComparer.Ordinal)) yield return f;
    }

    private static readonly Regex Slug = new("[^a-z0-9]+", RegexOptions.CultureInvariant);

    /// <summary>«Barn og tjenester» → «hl-e2e:barn-og-tjenester» (æ/ø/å as ae/o/a), unique among <paramref name="taken"/>.</summary>
    public static string FlowId(string name, IEnumerable<string> taken)
    {
        var folded = name.ToLowerInvariant().Replace("æ", "ae").Replace("ø", "o").Replace("å", "a");
        var slug = Slug.Replace(folded, "-").Trim('-');
        if (slug.Length == 0 || !char.IsAsciiLetterOrDigit(slug[0])) slug = "testflyt" + (slug.Length == 0 ? "" : "-" + slug);
        var set = taken.ToHashSet(StringComparer.Ordinal);
        var id = $"hl-e2e:{slug}";
        for (var n = 2; set.Contains(id); n++) id = $"hl-e2e:{slug}-{n.ToString(CultureInfo.InvariantCulture)}";
        return id;
    }
}
