using System.Diagnostics;

namespace Cadence.Core.Logging;

/// <summary>Tiny daily-rolling file logger: logs\{process}-yyyyMMdd.log, kept 7 days.</summary>
public static class Log
{
    private static readonly Lock Gate = new();
    private static string? _process;

    public static void Init(string process)
    {
        _process = process;
        try
        {
            Directory.CreateDirectory(AppPaths.Logs);
            foreach (var f in Directory.EnumerateFiles(AppPaths.Logs, "*.log"))
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-7)) File.Delete(f);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void Info(string message) => Write("INF", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERR", ex is null ? message : $"{message}: {ex}");

    /// <summary>Milliseconds since the OS started this process (for startup markers).</summary>
    public static long SinceProcessStart() =>
        (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;

    private static void Write(string level, string message)
    {
        if (_process is null) return;
        var now = DateTime.Now;
        var path = Path.Combine(AppPaths.Logs, $"{_process}-{now:yyyyMMdd}.log");
        lock (Gate)
        {
            try { File.AppendAllText(path, $"{now:HH:mm:ss.fff} {level} {message}{Environment.NewLine}"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
