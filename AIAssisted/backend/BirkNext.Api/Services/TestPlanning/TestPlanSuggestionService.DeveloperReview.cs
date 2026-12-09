using System.Collections.Concurrent;
using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.TestEvidence;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;
using E = BirkNext.Api.Services.TestPlanning.TestPlanSuggestionEngine;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Developer Test Coverage Review plans («Utviklertestgjennomgang», 2026-12-02). A review plan is NOT an execution plan: it is stored under its own
/// owner key (<see cref="DeveloperReviewOwner"/>) so no ordinary plan list, execution, Testoversikt figure or export ever reads it; it holds review
/// groups and reviewers' decisions, never test cases. The evidence is read from the source snapshot (the developer-test inventory) by
/// <see cref="DeveloperTestReviewEngine"/>; a finding becomes a test case only when a reviewer prepares it in an ORDINARY plan, with the group as its
/// origin (<see cref="TestCaseOrigin.DeveloperTestReview"/>).
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    public const int MaxReviewGroups = 2_000;

    public static string DeveloperReviewOwner(string projectKey) => "developer-review:" + projectKey.Trim();

    /// <summary>The engine's model per (snapshot, catalog): snapshots are immutable, so it is computed once. Bounded.</summary>
    private static readonly ConcurrentDictionary<string, DevReviewModel> ReviewModels = new(StringComparer.Ordinal);

    public async Task<DevReviewModel> DeveloperReviewModelAsync(string projectKey, Guid snapshotId, CancellationToken ct)
    {
        if (sourceStore is null) throw new TestPlanException(503, "source-unavailable", "Kildelageret er ikke tilgjengelig.");
        var catalog = specificationCatalogs is null ? null : await specificationCatalogs.CurrentAsync(projectKey, ct);
        var key = $"{snapshotId:N}|{catalog?.Fingerprint ?? "-"}|{DeveloperTestReviewEngine.RuleVersion}|{DeveloperTestEvidenceRules.Version}";
        if (ReviewModels.TryGetValue(key, out var cached)) return cached;
        var snapshot = await sourceStore.FindSourceAnalysisAsync(snapshotId, ct)
            ?? throw new TestPlanException(404, "snapshot-not-found", "Kildeversjonen finnes ikke. Importer prosjektet på nytt.");
        if (snapshot.TestInventory is not { } inventory)
            throw new TestPlanException(404, "no-test-inventory", "Kildeversjonen har ingen utviklertester (ingen testprosjekter ble funnet ved importen).");
        var model = DeveloperTestReviewEngine.Build(inventory, catalog?.Requirements.Select(r => (r.RequirementId, r.Path, r.Title)).ToList());
        if (ReviewModels.Count >= 16) ReviewModels.Clear();
        ReviewModels[key] = model;
        return model;
    }

    /// <summary>The preview: the same groups the plan will hold (preview/create parity), filtered by module.</summary>
    public async Task<DevReviewModel> DeveloperReviewPreviewAsync(string projectKey, Guid snapshotId, IReadOnlyCollection<string>? modules, CancellationToken ct)
    {
        var model = await DeveloperReviewModelAsync(projectKey, snapshotId, ct);
        return Filter(model, modules);
    }

    private static DevReviewModel Filter(DevReviewModel model, IReadOnlyCollection<string>? modules)
    {
        if (modules is not { Count: > 0 }) return model;
        var set = modules.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return model with { Groups = [.. model.Groups.Where(g => set.Contains(g.Module))], Modules = [.. model.Modules.Where(m => set.Contains(m.Module))] };
    }

    /// <summary>One group with its tests (the evidence a reviewer expands), paged.</summary>
    public async Task<(DevReviewGroup Group, List<DevReviewTest> Tests, int Total)> DeveloperReviewGroupAsync(string projectKey, Guid snapshotId, string groupId, int skip, int take, CancellationToken ct)
    {
        var model = await DeveloperReviewModelAsync(projectKey, snapshotId, ct);
        var group = model.Groups.FirstOrDefault(g => g.GroupId == groupId) ?? throw new TestPlanException(404, "group-not-found", "Gruppen finnes ikke i denne kildeversjonen.");
        var snapshot = (await sourceStore!.FindSourceAnalysisAsync(snapshotId, ct))!;
        var catalog = specificationCatalogs is null ? null : await specificationCatalogs.CurrentAsync(projectKey, ct);
        var requirements = catalog?.Requirements.Select(r => (r.RequirementId, r.Path, r.Title)).ToList();
        var tests = snapshot.TestInventory!.Definitions.Where(t => DeveloperTestReviewEngine.GroupIdOf(DeveloperTestReviewEngine.GroupKeyOf(t).Key) == groupId)
            .OrderBy(t => t.FilePath, StringComparer.Ordinal).ThenBy(t => t.Line).ToList();
        var page = tests.Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 100)).Select(t =>
        {
            var v = t.Verification;
            var links = t.References.Where(r => r.Kind == TestReferenceKind.Requirement).GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
                .Select(r => DeveloperTestReviewEngine.Resolve(r.OrderBy(x => x.Confidence).First(), group.Module, requirements)).ToList();
            return new DevReviewTest(t.TestDefinitionId, t.MethodName, t.ClassName, t.FilePath, t.Line, t.Kind.ToString(), t.InlineDataRows, t.HasDynamicData,
                v?.Checks ?? [], v?.Doubles ?? [], v?.DeclaredEndToEnd, links, v is not null, t.SourceFingerprint);
        }).ToList();
        return (group, page, tests.Count);
    }

    public async Task<DevReviewPlanView> CreateDeveloperReviewAsync(CreateDevReviewPlanRequest request, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ProjectKey)) throw new TestPlanException(400, "project-required", "Velg prosjekt.");
        var model = Filter(await DeveloperReviewModelAsync(request.ProjectKey, request.SnapshotId, ct), request.Modules);
        if (model.Groups.Count == 0) throw new TestPlanException(400, "no-groups", "Utvalget har ingen utviklertester å gjennomgå.");
        if (model.Groups.Count > MaxReviewGroups) throw new TestPlanException(400, "too-many-groups", $"Velg færre moduler (høyst {MaxReviewGroups} grupper per gjennomgang).");
        var now = Now;
        var name = string.IsNullOrWhiteSpace(request.PlanName)
            ? $"Utviklertestgjennomgang – {(request.Modules is { Count: > 0 } m ? string.Join(", ", m.Order(StringComparer.OrdinalIgnoreCase)) : "alle moduler")} ({now.ToLocalTime():yyyy-MM-dd HH:mm})"
            : request.PlanName.Trim()[..Math.Min(request.PlanName.Trim().Length, 300)];
        var plan = new TestPlanDraft
        {
            Id = Guid.NewGuid(), GuideKey = DeveloperReviewOwner(request.ProjectKey), ProjectKey = request.ProjectKey.Trim(), PlanName = name, Revision = 1,
            Purpose = TestPlanDraft.DeveloperTestReviewPurpose, RuleVersion = $"developer-test-review/{DeveloperTestReviewEngine.RuleVersion}",
            Basis = new TestPlanSourceBasis { GuideKey = DeveloperReviewOwner(request.ProjectKey), GuideReviewState = "Developer test inventory", Roles = [] },
            CreatedBy = actor, CreatedAt = now, UpdatedBy = actor, UpdatedAt = now,
            DeveloperReview = new DevReviewPlanContent
            {
                SnapshotId = request.SnapshotId, SnapshotFingerprint = model.SnapshotFingerprint, RuleVersion = model.RuleVersion,
                Modules = [.. (request.Modules ?? []).Order(StringComparer.OrdinalIgnoreCase)],
                Groups = [.. model.Groups.Select(g => new DevReviewPlanGroup(g.GroupId, g.Module, g.DisplayName, g.Tests, g.EvidenceFingerprint))],
            },
        };
        Bound(plan);
        db.TestPlanDrafts.Add(new TestPlanDraftRecord
        {
            Id = plan.Id, GuideKey = plan.GuideKey, PlanName = plan.PlanName, Revision = 1, ContentJson = JsonSerializer.Serialize(plan, E.Json),
            CreatedBy = actor, CreatedAt = now, UpdatedBy = actor, UpdatedAt = now,
        });
        AddRevision(plan, "Created");
        await db.SaveChangesAsync(ct);
        return await DeveloperReviewAsync(plan.Id, null, ct);
    }

    public async Task<List<DevReviewPlanSummary>> DeveloperReviewsAsync(string projectKey, CancellationToken ct)
    {
        var owner = DeveloperReviewOwner(projectKey);
        var list = new List<DevReviewPlanSummary>();
        foreach (var row in await db.TestPlanDrafts.AsNoTracking().Where(d => d.GuideKey == owner && d.Lifecycle == ActiveState).OrderByDescending(d => d.UpdatedAt).ToListAsync(ct))
        {
            TestPlanDraft plan;
            try { plan = Read(row); } catch (JsonException) { continue; }
            if (plan.DeveloperReview is not { } content) continue;
            var latest = Latest(content);
            list.Add(new(plan.Id, plan.PlanName, row.Revision, content.Groups.Count, latest.Count(d => d.Value.Status != DevReviewStatus.NotReviewed),
                latest.Count(d => d.Value.Status == DevReviewStatus.PossibleGap), content.Clarifications.Count(c => !c.Resolved), row.UpdatedAt));
        }
        return list;
    }

    /// <summary>The plan as shown: each planned group with its latest decision and — against <paramref name="currentSnapshotId"/> (a newer import of the
    /// same project) — whether its evidence changed so the decision asks for a new review. Decisions are never overwritten.</summary>
    public async Task<DevReviewPlanView> DeveloperReviewAsync(Guid planId, Guid? currentSnapshotId, CancellationToken ct)
    {
        var row = await db.TestPlanDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.Id == planId, ct) ?? throw new TestPlanException(404, "plan-not-found", "Gjennomgangen finnes ikke.");
        var plan = Read(row);
        if (plan.DeveloperReview is not { } content || plan.ProjectKey is not { } projectKey) throw new TestPlanException(400, "not-a-review", "Planen er ikke en utviklertestgjennomgang.");
        DevReviewModel? current = null;
        try { current = await DeveloperReviewModelAsync(projectKey, currentSnapshotId ?? content.SnapshotId, ct); }
        catch (TestPlanException) { current = null; }
        var byId = current?.Groups.ToDictionary(g => g.GroupId, StringComparer.Ordinal) ?? [];
        var latest = Latest(content);
        var groups = content.Groups.Select(p =>
        {
            var now = byId.GetValueOrDefault(p.GroupId);
            var decision = latest.GetValueOrDefault(p.GroupId);
            string? reason = null;
            if (current is not null && now is null) reason = "Testklassen finnes ikke i denne kildeversjonen (fjernet eller flyttet). Det betyr ikke at noe er utestet.";
            else if (now is not null && decision is { Status: not DevReviewStatus.NotReviewed } && decision.EvidenceFingerprint != now.EvidenceFingerprint)
                reason = "Testene eller det gjenkjente beviset er endret siden vurderingen.";
            return new DevReviewPlanGroupState(p, now, decision, reason is not null && decision is { Status: not DevReviewStatus.NotReviewed }, reason,
                [.. content.FollowUps.Where(f => f.GroupId == p.GroupId)], [.. content.Clarifications.Where(c => c.GroupId == p.GroupId)],
                [.. content.Decisions.Where(d => d.GroupId == p.GroupId).OrderByDescending(d => d.At)]);
        }).ToList();
        var planned = content.Groups.Select(p => p.GroupId).ToHashSet(StringComparer.Ordinal);
        return new(plan.Id, plan.PlanName, row.Revision, projectKey, content, current, groups, row.UpdatedAt, row.UpdatedBy)
        {
            NewGroups = current is null ? [] : [.. current.Groups.Where(g => !planned.Contains(g.GroupId)
                && (content.Modules.Count == 0 || content.Modules.Contains(g.Module, StringComparer.OrdinalIgnoreCase)))],
        };
    }

    /// <summary>2026-12-09: adds test classes of a newer source version that the review does not hold yet (from <see cref="DevReviewPlanView.NewGroups"/>).
    /// Only groups the engine reads from that version can be added; a group already in the review is skipped. Earlier groups and decisions are kept.</summary>
    public async Task<DevReviewPlanView> AddDeveloperReviewGroupsAsync(Guid planId, DevReviewAddGroupsRequest request, string actor, CancellationToken ct)
    {
        var row = await Mutable(planId, ct);
        if (row.Revision != request.BaseRevision) throw Stale(row);
        var plan = Read(row);
        if (plan.DeveloperReview is not { } content || plan.ProjectKey is not { } projectKey) throw new TestPlanException(400, "not-a-review", "Planen er ikke en utviklertestgjennomgang.");
        var wanted = (request.GroupIds ?? []).ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0) throw new TestPlanException(400, "groups-required", "Velg testklassene som skal legges til.");
        var model = await DeveloperReviewModelAsync(projectKey, request.SnapshotId, ct);
        var planned = content.Groups.Select(g => g.GroupId).ToHashSet(StringComparer.Ordinal);
        var added = model.Groups.Where(g => wanted.Contains(g.GroupId) && !planned.Contains(g.GroupId)).Take(MaxReviewGroups - content.Groups.Count)
            .Select(g => new DevReviewPlanGroup(g.GroupId, g.Module, g.DisplayName, g.Tests, g.EvidenceFingerprint)).ToList();
        if (added.Count == 0) throw new TestPlanException(404, "group-not-found", "Testklassene finnes ikke i kildeversjonen, eller de er allerede i gjennomgangen.");
        await WriteAsync(row, plan with { Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now, DeveloperReview = content with { Groups = [.. content.Groups, .. added] } },
            ct, "Review groups added");
        return await DeveloperReviewAsync(planId, request.SnapshotId, ct);
    }

    /// <summary>An open question about a group, with who is to answer it (a developer, a technical tester, the product owner).</summary>
    public async Task<DevReviewPlanView> AddDeveloperReviewClarificationAsync(Guid planId, DevReviewClarificationRequest request, string actor, Guid? currentSnapshotId, CancellationToken ct)
    {
        var row = await Mutable(planId, ct);
        if (row.Revision != request.BaseRevision) throw Stale(row);
        var plan = Read(row);
        if (plan.DeveloperReview is not { } content) throw new TestPlanException(400, "not-a-review", "Planen er ikke en utviklertestgjennomgang.");
        if (content.Groups.All(g => g.GroupId != request.GroupId)) throw new TestPlanException(404, "group-not-found", "Gruppen er ikke i denne gjennomgangen.");
        if (string.IsNullOrWhiteSpace(request.Question)) throw new TestPlanException(400, "question-required", "Skriv hva som må avklares.");
        if (string.IsNullOrWhiteSpace(request.Owner)) throw new TestPlanException(400, "owner-required", "Skriv hvem som skal svare.");
        var clarification = new DevReviewClarification
        {
            Id = Guid.NewGuid().ToString("N")[..12], GroupId = request.GroupId, Question = Cut(request.Question, 2000), Owner = Cut(request.Owner, 200),
            EvidenceRef = string.IsNullOrWhiteSpace(request.EvidenceRef) ? null : Cut(request.EvidenceRef, 500), CreatedBy = actor, CreatedAt = Now,
        };
        await WriteAsync(row, plan with { Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now, DeveloperReview = content with { Clarifications = [.. content.Clarifications, clarification] } },
            ct, "Review clarification");
        return await DeveloperReviewAsync(planId, currentSnapshotId, ct);
    }

    /// <summary>A comment on, or the resolution of, a clarification (resolved with what was answered; the question and comments stay).</summary>
    public async Task<DevReviewPlanView> UpdateDeveloperReviewClarificationAsync(Guid planId, string clarificationId, DevReviewClarificationUpdate request, string actor, Guid? currentSnapshotId, CancellationToken ct)
    {
        var row = await Mutable(planId, ct);
        if (row.Revision != request.BaseRevision) throw Stale(row);
        var plan = Read(row);
        if (plan.DeveloperReview is not { } content) throw new TestPlanException(400, "not-a-review", "Planen er ikke en utviklertestgjennomgang.");
        var existing = content.Clarifications.FirstOrDefault(c => c.Id == clarificationId) ?? throw new TestPlanException(404, "clarification-not-found", "Avklaringen finnes ikke.");
        if (string.IsNullOrWhiteSpace(request.Comment) && string.IsNullOrWhiteSpace(request.Resolution)) throw new TestPlanException(400, "nothing-to-save", "Skriv en kommentar eller svaret.");
        if (existing.Resolved && !string.IsNullOrWhiteSpace(request.Resolution)) throw new TestPlanException(409, "already-resolved", "Avklaringen er allerede løst.");
        var resolving = !string.IsNullOrWhiteSpace(request.Resolution);
        var updated = existing with
        {
            Comments = string.IsNullOrWhiteSpace(request.Comment) ? existing.Comments : [.. existing.Comments, new DevReviewComment(Cut(request.Comment!, 2000), actor, Now)],
            Resolved = existing.Resolved || resolving,
            Resolution = resolving ? Cut(request.Resolution!, 2000) : existing.Resolution,
            ResolvedBy = resolving ? actor : existing.ResolvedBy,
            ResolvedAt = resolving ? Now : existing.ResolvedAt,
        };
        await WriteAsync(row, plan with { Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now,
            DeveloperReview = content with { Clarifications = [.. content.Clarifications.Select(c => c.Id == clarificationId ? updated : c)] } }, ct, "Review clarification update");
        return await DeveloperReviewAsync(planId, currentSnapshotId, ct);
    }

    private static string Cut(string value, int max) => value.Trim()[..Math.Min(value.Trim().Length, max)];

    private static Dictionary<string, DevReviewDecision> Latest(DevReviewPlanContent content) =>
        content.Decisions.GroupBy(d => d.GroupId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.OrderBy(d => d.At).Last(), StringComparer.Ordinal);

    /// <summary>Records a reviewer's decision on one group (an event: the earlier ones stay as history). Every decision other than «Ikke vurdert» needs
    /// a rationale. The evidence fingerprint and source version reviewed are stored with it.</summary>
    public async Task<DevReviewPlanView> DecideDeveloperReviewAsync(Guid planId, DevReviewDecisionRequest request, string actor, Guid? currentSnapshotId, CancellationToken ct)
    {
        var row = await Mutable(planId, ct);
        if (row.Revision != request.BaseRevision) throw Stale(row);
        var plan = Read(row);
        if (plan.DeveloperReview is not { } content || plan.ProjectKey is not { } projectKey) throw new TestPlanException(400, "not-a-review", "Planen er ikke en utviklertestgjennomgang.");
        if (content.Groups.All(g => g.GroupId != request.GroupId)) throw new TestPlanException(404, "group-not-found", "Gruppen er ikke i denne gjennomgangen.");
        var rationale = request.Rationale?.Trim() ?? "";
        if (DeveloperTestReviewEngine.NeedsRationale(request.Status) && rationale.Length < 3)
            throw new TestPlanException(400, "rationale-required", "Skriv en begrunnelse for vurderingen.");
        var snapshotId = currentSnapshotId ?? content.SnapshotId;
        var model = await DeveloperReviewModelAsync(projectKey, snapshotId, ct);
        var group = model.Groups.FirstOrDefault(g => g.GroupId == request.GroupId);
        var decision = new DevReviewDecision
        {
            GroupId = request.GroupId, Status = request.Status, Rationale = rationale[..Math.Min(rationale.Length, 2000)], Reviewer = actor, At = Now,
            EvidenceFingerprint = group?.EvidenceFingerprint ?? content.Groups.First(g => g.GroupId == request.GroupId).EvidenceFingerprint,
            SnapshotKey = snapshotId.ToString("N"), RuleVersion = model.RuleVersion,
        };
        var updated = plan with { Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now, DeveloperReview = content with { Decisions = [.. content.Decisions, decision] } };
        await WriteAsync(row, updated, ct, $"Review: {request.Status}");
        return await DeveloperReviewAsync(planId, currentSnapshotId, ct);
    }

    /// <summary>
    /// A confirmed finding becomes a test case in an ORDINARY plan of the same project (never in the review plan), through the existing «write a case»
    /// flow: the reviewer gives the title and purpose (nothing is generated from test names), the case starts as an unapproved draft without expected
    /// result, and its origin is the review group — the same group prepared again in the same plan returns the existing case (no duplicate).
    /// </summary>
    public async Task<DevReviewPlanView> DeveloperReviewFollowUpAsync(Guid planId, DevReviewFollowUpRequest request, string actor, Guid? currentSnapshotId, CancellationToken ct)
    {
        var row = await Mutable(planId, ct);
        if (row.Revision != request.BaseRevision) throw Stale(row);
        var plan = Read(row);
        if (plan.DeveloperReview is not { } content || plan.ProjectKey is not { } projectKey) throw new TestPlanException(400, "not-a-review", "Planen er ikke en utviklertestgjennomgang.");
        var planned = content.Groups.FirstOrDefault(g => g.GroupId == request.GroupId) ?? throw new TestPlanException(404, "group-not-found", "Gruppen er ikke i denne gjennomgangen.");
        var latest = Latest(content).GetValueOrDefault(request.GroupId);
        if (latest?.Status is not (DevReviewStatus.PossibleGap or DevReviewStatus.ManualTestProposed or DevReviewStatus.TechnicalTestProposed))
            throw new TestPlanException(400, "finding-required", "Registrer først et mulig dekningshull eller en foreslått test med begrunnelse.");
        var target = await db.TestPlanDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.Id == request.TargetPlanId, ct) ?? throw new TestPlanException(404, "plan-not-found", "Testplanen finnes ikke.");
        if (target.GuideKey != ProjectOwner(projectKey)) throw new TestPlanException(400, "not-an-ordinary-plan", "Velg en vanlig testplan i samme prosjekt.");
        if (request.Kind == "Linked")
        {
            // An existing case answers the finding: only the link is recorded (the case is unchanged).
            var linked = Read(target).Cases.FirstOrDefault(c => c.Source.ScenarioId == request.LinkCaseId) ?? throw new TestPlanException(404, "case-not-found", "Testtilfellet finnes ikke i planen.");
            if (content.FollowUps.Any(f => f.GroupId == request.GroupId && f.PlanId == request.TargetPlanId && f.CaseId == linked.Source.ScenarioId))
                return await DeveloperReviewAsync(planId, currentSnapshotId, ct);
            var link = new DevReviewFollowUp(request.GroupId, request.TargetPlanId, linked.Source.ScenarioId, "Linked", linked.EffectiveTitle, actor, Now);
            await WriteAsync(row, plan with { Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now, DeveloperReview = content with { FollowUps = [.. content.FollowUps, link] } }, ct, "Review link");
            return await DeveloperReviewAsync(planId, currentSnapshotId, ct);
        }
        if (string.IsNullOrWhiteSpace(request.Title)) throw new TestPlanException(400, "title-required", "Gi testtilfellet en tittel som sier hva som skal testes.");
        var kind = request.Kind == "Technical" ? ScenarioTestKind.Technical : ScenarioTestKind.Manual;
        var origin = new TestCaseOrigin
        {
            Review = TestCaseOrigin.DeveloperTestReview, RunId = planId.ToString("N"), FindingKey = request.GroupId, Title = $"{planned.Module} › {planned.DisplayName}",
            PreparedAt = Now, PreparedBy = actor,
        };
        var updatedTarget = await AddManualCaseAsync(request.TargetPlanId, new AddManualTestCaseRequest(request.TargetPlanRevision, request.Title.Trim(), request.Purpose, null, TestKind: kind, Origin: origin), actor, ct);
        var created = updatedTarget.Cases.FirstOrDefault(c => c.Origin?.Key == origin.Key) ?? throw new TestPlanException(500, "follow-up-missing", "Testtilfellet ble ikke funnet etter opprettelsen.");
        if (content.FollowUps.Any(f => f.GroupId == request.GroupId && f.PlanId == request.TargetPlanId && f.CaseId == created.Source.ScenarioId))
            return await DeveloperReviewAsync(planId, currentSnapshotId, ct); // already recorded: idempotent
        var followUp = new DevReviewFollowUp(request.GroupId, request.TargetPlanId, created.Source.ScenarioId, kind.ToString(), created.EffectiveTitle, actor, Now);
        var fresh = await Mutable(planId, ct);
        var current = Read(fresh);
        var updated = current with { Revision = fresh.Revision + 1, UpdatedBy = actor, UpdatedAt = Now, DeveloperReview = current.DeveloperReview! with { FollowUps = [.. current.DeveloperReview!.FollowUps, followUp] } };
        await WriteAsync(fresh, updated, ct, "Review follow-up");
        return await DeveloperReviewAsync(planId, currentSnapshotId, ct);
    }
}
