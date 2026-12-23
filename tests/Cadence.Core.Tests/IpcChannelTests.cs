using Cadence.Core.Ipc;
using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class IpcChannelTests
{
    [Fact]
    public async Task Messages_round_trip_both_ways_over_a_pipe()
    {
        var name = $"pd-test-{Guid.NewGuid():N}";
        var ct = TestContext.Current.CancellationToken;
        await using var serverPipe = IpcChannel.CreateServer(name);
        var accept = serverPipe.WaitForConnectionAsync(ct);

        using var client = await IpcChannel.ConnectAsync(2000, name);
        Assert.NotNull(client);
        await accept;
        using var server = new IpcChannel(serverPipe);

        await client.SendAsync(new Hello("app", 42));
        await client.SendAsync(new OpenDashboard());
        await client.SendAsync(new AcquireWriter());
        await client.SendAsync(new ReleaseWriter(null));
        await server.SendAsync(new WriterGranted(42));
        await server.SendAsync(new Shutdown());
        var command = new TimerCommand(TimerCommandKind.Stop, Guid.NewGuid(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, SessionEndReason.Suspend);
        await server.SendAsync(command);
        var state = new TimerState { TaskId = command.TaskId, Title = "é ●", StartedAt = command.StartedAt, IntervalMinutes = 60 };
        await client.SendAsync(state);

        var fromClient = server.ReadAllAsync().GetAsyncEnumerator(ct);
        Assert.True(await fromClient.MoveNextAsync());
        Assert.Equal(new Hello("app", 42), fromClient.Current);
        Assert.True(await fromClient.MoveNextAsync());
        Assert.IsType<OpenDashboard>(fromClient.Current);
        Assert.True(await fromClient.MoveNextAsync());
        Assert.IsType<AcquireWriter>(fromClient.Current);
        Assert.True(await fromClient.MoveNextAsync());
        Assert.Equal(new ReleaseWriter(null), fromClient.Current);
        Assert.True(await fromClient.MoveNextAsync());
        Assert.Equal(state, fromClient.Current); // to the tick: a command finds its timer by StartedAt

        var fromServer = client.ReadAllAsync().GetAsyncEnumerator(ct);
        Assert.True(await fromServer.MoveNextAsync());
        Assert.Equal(new WriterGranted(42), fromServer.Current);
        Assert.True(await fromServer.MoveNextAsync());
        Assert.IsType<Shutdown>(fromServer.Current);
        Assert.True(await fromServer.MoveNextAsync());
        Assert.Equal(command, fromServer.Current);

        client.Dispose();
        Assert.False(await fromClient.MoveNextAsync()); // disconnect ends the stream
    }

    [Fact]
    public async Task Connect_returns_null_when_nobody_listens() =>
        Assert.Null(await IpcChannel.ConnectAsync(100, $"pd-test-{Guid.NewGuid():N}"));
}
