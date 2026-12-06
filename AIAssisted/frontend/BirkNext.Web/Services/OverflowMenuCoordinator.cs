namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-06: one «…» overflow menu open at a time (Manual Testing's Testplaner rows, Test Data rows …). A menu that opens closes the one that
/// was open. Scoped: one per browser session (and per bUnit test context), so no state is shared between pages of different sessions.
/// </summary>
public sealed class OverflowMenuCoordinator
{
    private object? _owner;
    private Action? _close;

    /// <summary><paramref name="menu"/> opened: the menu open before it (if another) is closed through its <paramref name="close"/> action.</summary>
    public void Opened(object menu, Action close)
    {
        var (previous, previousClose) = (_owner, _close);
        (_owner, _close) = (menu, close);
        if (previous is not null && !ReferenceEquals(previous, menu)) previousClose?.Invoke();
    }

    /// <summary><paramref name="menu"/> closed (or left the page).</summary>
    public void Closed(object menu)
    {
        if (ReferenceEquals(_owner, menu)) (_owner, _close) = (null, null);
    }
}
