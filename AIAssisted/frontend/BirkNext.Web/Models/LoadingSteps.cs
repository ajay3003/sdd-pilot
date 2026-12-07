using System.Diagnostics;

namespace BirkNext.Web.Models;

/// <summary>
/// 2026-12-07 (user: «Laster scenarioer take 1 minute … add spinner … and show some steps, what it's doing» — every Manual/Technical Testing
/// panel, every page, the explorers): the real steps of one page load, in the order they run, for <c>OperationProgress</c>. A step is added
/// when the load reaches it (a load that skips a step never lists it), so the list is what the page actually did — never a guessed plan or a
/// percentage. Starting a step finishes the one before it; each finished step keeps how long it took.
/// </summary>
public sealed class LoadingSteps
{
    private readonly List<ReviewStage> _stages = [];
    private readonly Dictionary<string, Stopwatch> _clocks = new(StringComparer.Ordinal);
    private readonly Action? _changed;
    private readonly object _gate = new();

    /// <param name="changed">Called after every change (the page re-renders; may be called from any thread — use <c>InvokeAsync</c>).</param>
    /// <param name="norwegian">Which of the two labels each step shows (Manual/Technical Testing are Norwegian, the explorers English).</param>
    public LoadingSteps(Action? changed = null, bool norwegian = true)
    {
        _changed = changed;
        Norwegian = norwegian;
    }

    public bool Norwegian { get; }

    private static readonly AsyncLocal<LoadingSteps?> _current = new();

    /// <summary>
    /// The steps of the load running in this async flow, for a shared service that several pages call (the explorers' context): it reports its
    /// own parts without a parameter on every interface. Set by the page around its call; concurrent loads each see their own.
    /// </summary>
    public static LoadingSteps? Current { get => _current.Value; set => _current.Value = value; }

    /// <summary>A copy of the steps (safe to render while the load goes on).</summary>
    public IReadOnlyList<ReviewStage> Stages { get { lock (_gate) return [.. _stages]; } }

    /// <summary>The step that is running now, if any.</summary>
    public string? Running { get { lock (_gate) return _stages.FirstOrDefault(s => s.State == ReviewStageState.Running)?.Label; } }

    /// <summary>Starts a step (finishing the running one); a step started again runs again in its place.</summary>
    public void Start(string key, string norwegian, string? english = null) => Begin(key, norwegian, english, alongside: false);

    /// <summary>Several reads at the same time: each is a running step until its own task completes (or fails).</summary>
    public async Task<T> Alongside<T>(string key, string norwegian, string? english, Task<T> task, Func<T, string?>? detail = null)
    {
        Begin(key, norwegian, english, alongside: true);
        try
        {
            var result = await task;
            Done(key, detail?.Invoke(result));
            return result;
        }
        catch (Exception)
        {
            Fail(key);
            throw;
        }
    }

    private void Begin(string key, string norwegian, string? english, bool alongside)
    {
        var label = Norwegian ? norwegian : english ?? norwegian;
        lock (_gate)
        {
            if (!alongside) FinishRunning();
            var at = _stages.FindIndex(s => s.Key == key);
            var stage = new ReviewStage(key, label, ReviewStageState.Running);
            if (at < 0) _stages.Add(stage); else _stages[at] = stage;
            _clocks[key] = Stopwatch.StartNew();
        }
        _changed?.Invoke();
    }

    /// <summary>Finishes a step (the running one when no key is given), optionally with what it found («1 485 scenarioer»).</summary>
    public void Done(string? key = null, string? detail = null) => End(key, ReviewStageState.Done, detail);

    /// <summary>A step that failed: the load goes on or stops, as the page decides; the step says so.</summary>
    public void Fail(string? key = null, string? detail = null) => End(key, ReviewStageState.Failed, detail);

    /// <summary>Runs one step around an operation: it fails (and the exception goes on) when the operation throws.</summary>
    public async Task<T> RunAsync<T>(string key, string norwegian, string? english, Func<Task<T>> work, Func<T, string?>? detail = null)
    {
        Start(key, norwegian, english);
        try
        {
            var result = await work();
            Done(key, detail?.Invoke(result));
            return result;
        }
        catch (Exception)
        {
            Fail(key);
            throw;
        }
    }

    public async Task RunAsync(string key, string norwegian, string? english, Func<Task> work)
    {
        Start(key, norwegian, english);
        try { await work(); Done(key); }
        catch (Exception) { Fail(key); throw; }
    }

    /// <summary>Starts over (a new load of the same page).</summary>
    public void Reset()
    {
        lock (_gate) { _stages.Clear(); _clocks.Clear(); }
        _changed?.Invoke();
    }

    private void End(string? key, ReviewStageState state, string? detail)
    {
        lock (_gate)
        {
            var at = key is null ? _stages.FindIndex(s => s.State == ReviewStageState.Running) : _stages.FindIndex(s => s.Key == key);
            if (at < 0 || _stages[at].State != ReviewStageState.Running) return;
            _stages[at] = _stages[at] with { State = state, Detail = detail, Duration = _clocks.TryGetValue(_stages[at].Key, out var c) ? c.Elapsed : null };
        }
        _changed?.Invoke();
    }

    private void FinishRunning()
    {
        for (var i = 0; i < _stages.Count; i++)
            if (_stages[i].State == ReviewStageState.Running)
                _stages[i] = _stages[i] with { State = ReviewStageState.Done, Duration = _clocks.TryGetValue(_stages[i].Key, out var c) ? c.Elapsed : null };
    }
}
