namespace BirkNext.Api.Models;

/// <summary>
/// V4 round 9 (2026-11-29): the authoritative server-side binding of one test environment (table <c>test_environment_bindings</c>) — which
/// application and which exact source version (import + Source Analysis snapshot) the environment runs. Set only through the binding API
/// (<c>PUT api/test-environment-bindings/{environmentId}</c>); the application and snapshot are derived on the server from the import, never taken
/// from the client. Execution writes (start a run, save/complete its results, record a scenario result) are validated against it, whatever client
/// sends them. Who set it and when are kept on the row.
/// </summary>
public sealed class TestEnvironmentBindingRecord
{
    /// <summary>The Target Environment's id (the same id the client's environment settings use).</summary>
    public string EnvironmentId { get; set; } = "";
    public string EnvironmentName { get; set; } = "";
    /// <summary>The application's logical identity, derived on the server from the import's Source Analysis snapshot.</summary>
    public string ApplicationKey { get; set; } = "";
    /// <summary>The exact source version the environment runs: the import id (<c>import-…</c>).</summary>
    public string ImportId { get; set; } = "";
    public Guid SnapshotId { get; set; }
    public DateTimeOffset BoundAt { get; set; }
    public string BoundBy { get; set; } = "";
    public int Revision { get; set; }
}
