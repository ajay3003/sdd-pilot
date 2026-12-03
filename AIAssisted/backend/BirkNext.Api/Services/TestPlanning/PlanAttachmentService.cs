using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Screenshots and files on a test plan (2026-12-03): a reference file on a test case (Planlegg og klargjør, <see cref="PlanAttachmentKinds.Case"/>)
/// or evidence on a scenario occurrence while it is executed (Testgjennomføring, <see cref="PlanAttachmentKinds.Execution"/>). The same rules as run
/// attachments: allow-listed types checked by content signature, at most 10 MB per file and 20 per target, a malware scan where a scanner exists,
/// kept in the database (backups and resets treat them as the plan's data), and never deleted — a person can withdraw one (the content is removed,
/// the record stays with who, when and why).
/// </summary>
public sealed class PlanAttachmentService(AppDbContext db, TestPlanSuggestionService plans, TimeProvider? clock = null, IEvidenceFileScanner? scanner = null)
{
    public const int MaxPerTarget = 20;
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    /// <summary>Attaches a file to a case or an occurrence of an active plan (an archived plan is read-only).</summary>
    public async Task<PlanAttachmentInfo> AttachAsync(Guid draftId, string kind, string targetKey, string? label, string fileName, byte[] content, string actor, CancellationToken ct)
    {
        var plan = await plans.DraftAsync(draftId, ct);
        var row = await db.TestPlanDrafts.AsNoTracking().SingleAsync(r => r.Id == draftId, ct);
        if (row.Lifecycle != nameof(TestPlanLifecycle.Active)) throw new TestPlanException(409, "plan-archived", "Planen er arkivert og kan bare leses. Gjenopprett den for å legge til filer.");
        var target = Target(plan, kind, targetKey);
        var name = EvidenceFilePolicy.SafeName(fileName);
        if (name.Length == 0 || (fileName ?? "").Length > 1000) throw new TestPlanException(400, "attachment-name-invalid", "Filen trenger et navn på høyst 255 tegn.");
        var extension = System.IO.Path.GetExtension(name);
        if (!ManualTestRunService.AttachmentTypes.TryGetValue(extension, out var contentType))
            throw new TestPlanException(400, "attachment-type-refused", $"Denne filtypen kan ikke legges ved. Tillatt: {string.Join(", ", ManualTestRunService.AttachmentTypes.Keys.Select(k => k.TrimStart('.')))}.");
        if (content.Length == 0) throw new TestPlanException(400, "attachment-empty", "Filen er tom.");
        if (content.Length > ManualTestRunService.MaxAttachmentBytes) throw new TestPlanException(413, "attachment-too-large", $"En fil kan være høyst {ManualTestRunService.MaxAttachmentBytes / (1024 * 1024)} MB.");
        if (EvidenceFilePolicy.ContentProblem(extension, contentType, content) is { } problem) throw new TestPlanException(400, "attachment-content-mismatch", problem);
        var scan = EvidenceScanStatus.NotScanned;
        if (scanner is { Available: true })
        {
            scan = await scanner.ScanAsync(name, content, ct);
            if (scan == EvidenceScanStatus.Rejected) throw new TestPlanException(400, "attachment-rejected-by-scan", "Skanningen mot skadelig innhold avviste filen. Den ble ikke lagt ved.");
            if (scan != EvidenceScanStatus.Clean) scan = EvidenceScanStatus.NotScanned;
        }
        if (await db.TestPlanAttachments.CountAsync(a => a.DraftId == draftId && a.Kind == kind && a.TargetKey == target, ct) >= MaxPerTarget)
            throw new TestPlanException(400, "too-many-attachments", $"Høyst {MaxPerTarget} filer per {(kind == PlanAttachmentKinds.Case ? "testtilfelle" : "scenario i gjennomføringen")}.");
        var record = new TestPlanAttachmentRecord
        {
            Id = Guid.NewGuid(), DraftId = draftId, Kind = kind, TargetKey = target, Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim()[..Math.Min(label.Trim().Length, 200)],
            FileName = name, OriginalFileName = EvidenceFilePolicy.OriginalName(fileName), ContentType = contentType, Size = content.Length,
            Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant(), Content = content, AddedBy = actor, AddedAt = Now, ScanStatus = scan,
        };
        db.TestPlanAttachments.Add(record);
        await db.SaveChangesAsync(ct);
        return Info(record);
    }

    /// <summary>The plan's attachments (metadata only), optionally of one kind and target, oldest first.</summary>
    public async Task<List<PlanAttachmentInfo>> ListAsync(Guid draftId, string? kind, string? targetKey, CancellationToken ct)
    {
        var q = db.TestPlanAttachments.AsNoTracking().Where(a => a.DraftId == draftId);
        if (!string.IsNullOrWhiteSpace(kind)) q = q.Where(a => a.Kind == kind);
        if (!string.IsNullOrWhiteSpace(targetKey)) q = q.Where(a => a.TargetKey == targetKey);
        var rows = await q.OrderBy(a => a.AddedAt).Select(a => new TestPlanAttachmentRecord
        {
            Id = a.Id, DraftId = a.DraftId, Kind = a.Kind, TargetKey = a.TargetKey, Label = a.Label, FileName = a.FileName, OriginalFileName = a.OriginalFileName,
            ContentType = a.ContentType, Size = a.Size, Sha256 = a.Sha256, AddedBy = a.AddedBy, AddedAt = a.AddedAt, ScanStatus = a.ScanStatus,
            WithdrawnAt = a.WithdrawnAt, WithdrawnBy = a.WithdrawnBy, WithdrawReason = a.WithdrawReason,
        }).ToListAsync(ct);
        return [.. rows.Select(Info)];
    }

    /// <summary>One attachment with its content (410 when withdrawn: who, when and why).</summary>
    public async Task<TestPlanAttachmentRecord> ContentAsync(Guid draftId, Guid id, CancellationToken ct)
    {
        var a = await db.TestPlanAttachments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && a.DraftId == draftId, ct)
            ?? throw new TestPlanException(404, "attachment-not-found", "Filen finnes ikke i denne testplanen.");
        if (a.WithdrawnAt is { } at)
            throw new TestPlanException(410, "attachment-withdrawn", $"Filen ble trukket tilbake av {a.WithdrawnBy} {at:dd.MM.yyyy}: {a.WithdrawReason}. Navn, størrelse og SHA-256 er beholdt.");
        return a;
    }

    /// <summary>Withdraws a file at a person's request: the content is removed, the record stays. Not undoable; nothing is deleted automatically.</summary>
    public async Task<PlanAttachmentInfo> WithdrawAsync(Guid draftId, Guid id, string? reason, string actor, CancellationToken ct)
    {
        var why = string.IsNullOrWhiteSpace(reason) ? throw new TestPlanException(400, "withdraw-reason-required", "Skriv hvorfor filen trekkes tilbake; begrunnelsen beholdes.")
            : reason.Trim()[..Math.Min(reason.Trim().Length, 500)];
        var a = await db.TestPlanAttachments.SingleOrDefaultAsync(a => a.Id == id && a.DraftId == draftId, ct)
            ?? throw new TestPlanException(404, "attachment-not-found", "Filen finnes ikke i denne testplanen.");
        if (a.WithdrawnAt is not null) throw new TestPlanException(409, "attachment-withdrawn", "Filen er allerede trukket tilbake.");
        a.Content = []; a.WithdrawnAt = Now; a.WithdrawnBy = actor; a.WithdrawReason = why;
        await db.SaveChangesAsync(ct);
        return Info(a);
    }

    /// <summary>The target as stored: a case of the plan, or a scenario occurrence of its execution (never a key the plan does not hold).</summary>
    private static string Target(TestPlanDraft plan, string kind, string targetKey) => kind switch
    {
        PlanAttachmentKinds.Case => plan.Cases.Any(c => c.Source.ScenarioId == targetKey) ? targetKey
            : throw new TestPlanException(404, "case-not-found", "Testtilfellet finnes ikke i denne testplanen."),
        PlanAttachmentKinds.Execution => PlanOccurrences.Of(plan).Any(o => o.Key == targetKey) ? targetKey
            : throw new TestPlanException(404, "occurrence-not-found", "Scenarioet finnes ikke i gjennomføringen av denne testplanen."),
        _ => throw new TestPlanException(400, "attachment-kind", "Ukjent type vedlegg."),
    };

    private static PlanAttachmentInfo Info(TestPlanAttachmentRecord a) => new(a.Id, a.Kind, a.TargetKey, a.Label, a.FileName, a.ContentType, a.Size, a.Sha256, a.AddedBy, a.AddedAt,
        a.ScanStatus, a.WithdrawnAt, a.WithdrawnBy, a.WithdrawReason);
}
