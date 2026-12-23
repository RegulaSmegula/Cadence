using System.Diagnostics;
using Cadence.Core;
using Cadence.Core.Logging;

namespace Cadence.Tray;

/// <summary>Starts the dashboard process, which is next to this one.</summary>
internal static class AppLauncher
{
    private const string AppName = "Cadence.App";
    private static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, name + ".exe");

    public static void Launch()
    {
        try
        {
            Process.Start(new ProcessStartInfo(PathOf(AppName)) { WorkingDirectory = AppContext.BaseDirectory })?.Dispose();
            Log.Info("launched app");
        }
        catch (Exception e)
        {
            Log.Error("launch app failed", e);
        }
    }

    /// <summary>
    /// For the installer: returns once nothing runs from this folder any more, so its files can be replaced. What
    /// doesn't listen within the time is ended; by then a timer's stop is safe in tray-state.json.
    /// </summary>
    public static void WaitForExit(TimeSpan patience)
    {
        var until = DateTime.UtcNow + patience;
        foreach (var name in new[] { "Cadence.Tray", AppName })
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || !PathOf(name).Equals(process.MainModule?.FileName, StringComparison.OrdinalIgnoreCase)) continue;
                    process.CloseMainWindow(); // a dashboard without a Tray; for one that is closing already it changes nothing
                    if (process.WaitForExit(TimeSpan.FromTicks(Math.Max(0, (until - DateTime.UtcNow).Ticks)))) continue;
                    Log.Error($"{name} pid {process.Id} didn't close; ending it");
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } // it's gone
            }
        }
    }
}
