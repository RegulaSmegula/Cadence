using System.ComponentModel;
using System.Diagnostics;
using Cadence.Core.Logging;
using Cadence.Core.Model;

namespace Cadence.Services;

/// <summary>Opens a launcher's target. Targets also arrive with synced data, so only ever call it for a click.</summary>
internal static class LauncherStart
{
    /// <summary>Fills in %USERPROFILE% and the like, so one tile can work on both PCs.</summary>
    public static string Expand(string path) => Environment.ExpandEnvironmentVariables(path);

    /// <summary>The path is there on this PC. Can take seconds for a network path: call it off the UI thread.</summary>
    public static bool Exists(string path) =>
        path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || Path.Exists(Expand(path));

    /// <summary>False if Windows couldn't open it.</summary>
    public static async Task<bool> OpenAsync(LauncherKind kind, string target)
    {
        try
        {
            if (kind == LauncherKind.Url) return await Windows.System.Launcher.LaunchUriAsync(new Uri(target));
            var path = Expand(target);
            // Off the UI thread: the shell can take a while to start something.
            return await Task.Run(() =>
            {
                if (!Exists(path)) return false;
                using var process = Process.Start(new ProcessStartInfo(path)
                {
                    UseShellExecute = true,
                    // As a shortcut would; some apps look for their files there.
                    WorkingDirectory = File.Exists(path) ? Path.GetDirectoryName(path) : "",
                });
                return true;
            });
        }
        catch (Exception e) when (e is Win32Exception { NativeErrorCode: 1223 }) { return true; } // the user said No to the administrator prompt
        catch (Exception e) when (e is Win32Exception or IOException or UriFormatException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            Log.Error("launcher: couldn't open", e);
            return false;
        }
    }
}
