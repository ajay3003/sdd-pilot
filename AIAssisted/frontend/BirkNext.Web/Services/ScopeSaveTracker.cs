namespace BirkNext.Web.Services;

/// <summary>
/// V4 round 4 (2026-11-29) — the scope choices whose workspace save has not finished, shared by every <c>SpecificationScopePicker</c> instance of
/// the browser session. Before: the count lived in the component. Testoversikt re-creates its picker when the workspace projection changes (which
/// the choice itself causes), so the NEW picker showed «saved» while the save started by the old one was still running — a reload then lost the
/// choice although the page had stopped saying «Lagrer valget …». The state now outlives the component; it says nothing durable by itself: a
/// choice counts as saved only when the save the picker waited for has returned.
/// </summary>
public sealed class ScopeSaveTracker
{
    private int _pending;

    /// <summary>Scope choices whose save has not returned yet.</summary>
    public int Pending => Volatile.Read(ref _pending);

    public bool Saving => Pending > 0;

    /// <summary>Why the choice saved last is not kept (null when the save that finished last succeeded).</summary>
    public string? Warning { get; private set; }

    /// <summary>Raised when <see cref="Pending"/> or <see cref="Warning"/> changes.</summary>
    public event Action? Changed;

    public void Begin()
    {
        Interlocked.Increment(ref _pending);
        Changed?.Invoke();
    }

    /// <param name="warning">Null when the save succeeded; otherwise what the person is told.</param>
    public void End(string? warning)
    {
        Warning = warning;
        if (Interlocked.Decrement(ref _pending) < 0) Interlocked.Exchange(ref _pending, 0);
        Changed?.Invoke();
    }
}
