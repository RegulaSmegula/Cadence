using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Cadence.Core.Logging;

namespace Cadence.Core.Ipc;

/// <summary>One end of a Tray↔App pipe connection. Tray is the server and accepts many clients.</summary>
public sealed class IpcChannel(PipeStream pipe) : IDisposable
{
    public static string DefaultPipeName { get; } = $"{AppPaths.Name}-{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    private readonly StreamReader _reader = new(pipe, new UTF8Encoding(false));
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public bool IsConnected => pipe.IsConnected;

    public static NamedPipeServerStream CreateServer(string? name = null) => new(
        name ?? DefaultPipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
        inBufferSize: 64 * 1024, outBufferSize: 64 * 1024);

    /// <summary>Connects to the Tray's pipe, or returns null if nobody is listening within the timeout.</summary>
    public static async Task<IpcChannel?> ConnectAsync(int timeoutMs, string? name = null)
    {
        var client = new NamedPipeClientStream(".", name ?? DefaultPipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await client.ConnectAsync(timeoutMs);
            return new IpcChannel(client);
        }
        catch (Exception e) when (e is TimeoutException or IOException)
        {
            client.Dispose();
            return null;
        }
    }

    /// <summary>Never needs the caller's thread to finish, so a caller may wait for it (the App does when its window closes).</summary>
    public async Task SendAsync(IpcMessage message)
    {
        var line = JsonSerializer.SerializeToUtf8Bytes(message, IpcJsonContext.Default.IpcMessage);
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await pipe.WriteAsync(line).ConfigureAwait(false);
            await pipe.WriteAsync("\n"u8.ToArray()).ConfigureAwait(false);
            await pipe.FlushAsync().ConfigureAwait(false);
        }
        finally { _writeLock.Release(); }
    }

    /// <summary>Yields messages until the other side disconnects. Malformed lines are logged and skipped.</summary>
    public async IAsyncEnumerable<IpcMessage> ReadAllAsync()
    {
        while (true)
        {
            string? line;
            try { line = await _reader.ReadLineAsync(); }
            catch (IOException) { yield break; }
            catch (ObjectDisposedException) { yield break; }
            if (line is null) yield break;
            if (line.Length == 0) continue;

            IpcMessage? message = null;
            try { message = JsonSerializer.Deserialize(line, IpcJsonContext.Default.IpcMessage); }
            catch (JsonException e) { Log.Error($"IPC: bad message '{line}'", e); }
            if (message is not null) yield return message;
        }
    }

    public void Dispose() => pipe.Dispose();
}
