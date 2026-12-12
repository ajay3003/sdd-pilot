namespace BirkNext.Api.Models;

/// <summary>
/// 2026-12-12 (Testoversikt «Brukerhistorier»): one user story's task status as it was computed for ONE import (table
/// <c>user_story_status_records</c>; key: project key + source snapshot + story key). Written once per import, the first time its status is
/// computed, and never changed: «Siden forrige import» compares two imports' rows, so the comparison is stored and deterministic even when the
/// status rules or confirmations change later. The task lines themselves are not copied here (they stay in the import's gap evaluation).
/// </summary>
public sealed class UserStoryStatusRecord
{
    public Guid Id { get; set; }
    /// <summary>The import's project key («import:{id}»).</summary>
    public string ProjectKey { get; set; } = "";
    /// <summary>The import's source snapshot id, or «none» when the import recorded none.</summary>
    public string SnapshotKey { get; set; } = "";
    /// <summary>The application the import belongs to (the snapshot's repository key, e.g. «m2lb»); null without a snapshot.</summary>
    public string? ApplicationKey { get; set; }
    /// <summary>The story's canonical key («{specification path}#{story}»), the same key Testoversikt's scenarios carry.</summary>
    public string StoryKey { get; set; } = "";
    public string StoryId { get; set; } = "";
    public string Title { get; set; } = "";
    public string SpecificationPath { get; set; } = "";
    /// <summary><see cref="BirkNext.TestPlanning.UserStoryTaskStatus"/> as text.</summary>
    public string Status { get; set; } = "";
    public int Completed { get; set; }
    public int Eligible { get; set; }
    public string RuleVersion { get; set; } = "";
    /// <summary>When the import's specification was captured (its import time).</summary>
    public DateTimeOffset ImportedAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
