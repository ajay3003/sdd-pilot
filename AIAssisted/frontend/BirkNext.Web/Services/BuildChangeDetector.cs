namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-13: decides when to say «BirkNext was updated». The build identity is the boot manifest's hash (js/buildIdentity.js): the one this tab
/// booted with (running) against the one the server serves now (served). A different served build is announced once per build id: dismissing it
/// keeps it quiet until yet another build appears; a served build equal to the running one (or unreadable) announces nothing.
/// </summary>
public sealed class BuildChangeDetector
{
    private readonly HashSet<string> _announced = new(StringComparer.Ordinal);

    /// <summary>The newer build being announced now, or null.</summary>
    public string? Notice { get; private set; }

    /// <summary>Records one check; true when the notice changed (the caller re-renders).</summary>
    public bool Observe(string? running, string? served)
    {
        var before = Notice;
        if (string.IsNullOrEmpty(running) || string.IsNullOrEmpty(served)) return false; // unknown is no news: keep what is shown
        if (served == running) Notice = null;                                           // back on the build this tab runs
        else if (_announced.Add(served)) Notice = served;                                // a build not announced before
        return !string.Equals(before, Notice, StringComparison.Ordinal);
    }

    public void Dismiss() => Notice = null;
}

/// <summary>What js/buildIdentity.js <c>birknextBuild.check</c> returns.</summary>
public sealed record BuildIdentityCheck(string? Running, string? Served);
