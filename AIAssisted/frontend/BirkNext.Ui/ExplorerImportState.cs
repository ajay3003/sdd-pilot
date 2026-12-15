namespace BirkNext.Ui;

/// <summary>
/// 2026-12-15 (user: «an import template for all explorer pages»): where an explorer's import stands. The kit <see cref="ExplorerPage"/> shows each
/// state the same way on every explorer, so a tester never meets a per-page upload box or an empty or wrong tree.
/// </summary>
public enum ExplorerImportState
{
    /// <summary>Something is imported and readable: a compact source line with «Import again» in the ⋯ menu, then the explorer's content.</summary>
    Imported,
    /// <summary>Nothing to explore yet: a kit EmptyState with one line and «Import» (the shared import flow).</summary>
    NothingImported,
    /// <summary>An import is running: kit progress; the content waits.</summary>
    Importing,
    /// <summary>The import is older than its sources: a warning Callout with the reason and the fix; the content stays readable.</summary>
    Stale,
    /// <summary>The import could not be read: a danger Callout with the reason and the fix; no content.</summary>
    Failed,
    /// <summary>The imported format is one this explorer cannot read: said plainly, never an empty or wrong tree.</summary>
    NotSupported,
}
