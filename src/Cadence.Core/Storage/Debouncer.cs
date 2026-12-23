namespace Cadence.Core.Storage;

/// <summary>
/// Runs an action once, <c>delay</c> after the last <see cref="Trigger"/>. The action runs on the
/// SynchronizationContext that created the debouncer (the UI thread in App), or on the thread pool.
/// </summary>
public sealed class Debouncer : IDisposable
{
    private readonly TimeSpan _delay;
    private readonly Action _action;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly Timer _timer;
    private int _pending;

    public Debouncer(TimeSpan delay, Action action)
    {
        _delay = delay;
        _action = action;
        _timer = new Timer(_ => { if (_context is null) Run(); else _context.Post(_ => Run(), null); });
    }

    public void Trigger()
    {
        Volatile.Write(ref _pending, 1);
        _timer.Change(_delay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Runs a pending action now, on the calling thread.</summary>
    public void Flush()
    {
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Run();
    }

    public void Cancel()
    {
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Volatile.Write(ref _pending, 0);
    }

    private void Run()
    {
        if (Interlocked.Exchange(ref _pending, 0) == 1) _action();
    }

    public void Dispose() => _timer.Dispose();
}
