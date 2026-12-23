using Cadence.Core;
using Cadence.Core.Logging;
using Microsoft.Win32;

namespace Cadence.Services;

/// <summary>
/// "Start with Windows": the Tray in the Run key of this user. The installer adds it at the first install. Its
/// --startup tells the Tray that Windows started it. Windows keeps
/// its own switch for the entry (Settings → Apps → Startup, Task Manager) in StartupApproved.
/// </summary>
internal static class Autostart
{
    public enum State { Off, On, OffInWindows }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static State Read()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        if (run?.GetValue(AppPaths.DisplayName) is null) return State.Off;
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        // Undocumented: 12 bytes, the first one odd when it's switched off there. No value: never touched, so on.
        return approved?.GetValue(AppPaths.DisplayName) is byte[] and [var flags, ..] && (flags & 1) == 1 ? State.OffInWindows : State.On;
    }

    public static void Set(bool on)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) run.SetValue(AppPaths.DisplayName, $"\"{Path.Combine(AppContext.BaseDirectory, "Cadence.Tray.exe")}\" --startup");
        else run.DeleteValue(AppPaths.DisplayName, throwOnMissingValue: false);
        Log.Info($"start with Windows: {(on ? "on" : "off")}");
    }
}
