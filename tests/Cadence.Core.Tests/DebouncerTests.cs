using Cadence.Core.Storage;

namespace Cadence.Core.Tests;

public class DebouncerTests
{
    [Fact]
    public async Task Runs_once_after_the_last_trigger_and_flush_runs_pending_work_now()
    {
        var count = 0;
        using var debouncer = new Debouncer(TimeSpan.FromMilliseconds(150), () => Interlocked.Increment(ref count));
        var ct = TestContext.Current.CancellationToken;

        for (var i = 0; i < 4; i++)
        {
            debouncer.Trigger();
            await Task.Delay(30, ct);
        }
        Assert.Equal(0, count);
        await Task.Delay(600, ct);
        Assert.Equal(1, count);

        debouncer.Trigger();
        debouncer.Flush();
        Assert.Equal(2, count);
        debouncer.Flush(); // nothing pending
        await Task.Delay(300, ct);
        Assert.Equal(2, count);

        debouncer.Trigger();
        debouncer.Cancel();
        await Task.Delay(300, ct);
        Assert.Equal(2, count);
    }
}
