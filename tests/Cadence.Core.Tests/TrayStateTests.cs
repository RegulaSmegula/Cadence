using Cadence.Core.Ipc;
using Cadence.Core.Model;
using Cadence.Core.Storage;

namespace Cadence.Core.Tests;

public class TrayStateTests
{
    [Fact]
    public void Write_then_read_round_trips_and_missing_file_reads_null()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pd-test-{Guid.NewGuid():N}", "tray-state.json");
        Assert.Null(TrayState.Read(path));

        var state = new TrayState(new DateTimeOffset(2026, 12, 21, 15, 0, 0, TimeSpan.Zero));
        TrayState.Write(state, path);
        Assert.Equal(state, TrayState.Read(path));
        state = state with { PendingStop = new TimerCommand(TimerCommandKind.Stop, Guid.NewGuid(), state.LastAliveAt, state.LastAliveAt.AddMinutes(5), SessionEndReason.Shutdown) };
        TrayState.Write(state, path);
        Assert.Equal(state, TrayState.Read(path));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
