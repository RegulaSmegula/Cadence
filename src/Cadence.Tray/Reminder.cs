using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security;
using Cadence.Core;
using Cadence.Core.Ipc;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.Win32;
using Windows.Win32.System.Com;

namespace Cadence.Tray;

/// <summary>
/// The "Still working on …?" notification, with the Windows API directly: no Windows App SDK in the Tray.
/// The answer comes back through COM, to the class registered for toast activation; Windows starts the Tray for it if
/// it isn't running.
/// </summary>
internal static class Reminder
{
    private static readonly Guid ActivatorClsid = new(AppPaths.ToastActivatorClsid);
    private const string AppId = AppPaths.AppUserModelId;
    private const string Tag = "timer";

    private static bool _shown;

    /// <summary>
    /// Tells Windows who sends the notifications and which exe takes the answers (each start, so it follows the exe; the
    /// uninstaller removes it), and listens for them. On the UI thread: that is where they arrive.
    /// </summary>
    public static unsafe void Register()
    {
        try
        {
            using (var app = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}"))
            {
                app.SetValue("DisplayName", AppPaths.DisplayName);
                app.SetValue("IconUri", Path.Combine(AppContext.BaseDirectory, "Assets", "Notification.png"));
                app.SetValue("CustomActivator", $"{{{AppPaths.ToastActivatorClsid}}}");
            }
            using var server = Registry.CurrentUser.CreateSubKey($@"Software\Classes\CLSID\{{{AppPaths.ToastActivatorClsid}}}\LocalServer32");
            server.SetValue(null, $"\"{Environment.ProcessPath}\"");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("reminder: couldn't register", e); }

        var factory = new StrategyBasedComWrappers().GetOrCreateComInterfaceForObject(new ToastActivator(), CreateComInterfaceFlags.None);
        var result = PInvoke.CoRegisterClassObject(ActivatorClsid, (Windows.Win32.System.Com.IUnknown*)factory, CLSCTX.CLSCTX_LOCAL_SERVER, REGCLS.REGCLS_MULTIPLEUSE, out _);
        if (result.Failed) Log.Error($"reminder: CoRegisterClassObject failed: {result.Value:X}");
    }

    public static void Show(TimerState timer)
    {
        try
        {
            var args = $"{timer.TaskId}|{timer.StartedAt.UtcTicks}";
            var until = TaskTimer.NextDue(timer);
            var xml = new XmlDocument();
            // The buttons need activationType background, or Windows ignores the reminder scenario (the banner stays until answered).
            xml.LoadXml($"""
                <toast scenario="reminder" launch="open|{args}">
                  <visual><binding template="ToastGeneric">
                    <text>Still working on {SecurityElement.Escape(timer.Title)}?</text>
                    <text>{TaskTimer.Format(timer.ReminderSentAt!.Value - timer.StartedAt)} so far. Without an answer by {Time(until)}, the timer stops at {Time(timer.ReminderSentAt.Value)}.</text>
                  </binding></visual>
                  <actions>
                    <action content="Yes" activationType="background" arguments="yes|{args}" />
                    <action content="No" activationType="background" arguments="no|{args}" />
                  </actions>
                </toast>
                """);
            var toast = new ToastNotification(xml) { Tag = Tag, Group = Tag, ExpirationTime = until };
            var notifier = ToastNotificationManager.CreateToastNotifier(AppId);
            notifier.Show(toast);
            _shown = true;
            // Only now: Windows doesn't know the setting of an app that never showed a notification, and throws.
            if (notifier.Setting != NotificationSetting.Enabled) Log.Info($"reminder: notifications are off ({notifier.Setting})");
        }
        catch (Exception e) { Log.Error("reminder: couldn't show the notification", e); } // the timeout still applies
    }

    public static void Remove()
    {
        if (!_shown) return;
        _shown = false;
        try { ToastNotificationManager.History.Remove(Tag, Tag, AppId); }
        catch (Exception e) { Log.Error("reminder: couldn't remove the notification", e); }
    }

    private static string Time(DateTimeOffset at) => at.ToLocalTime().ToString("H:mm", CultureInfo.InvariantCulture);

    internal static void OnActivated(string args)
    {
        if (args.Split('|') is [var answer, var task, var started] && Guid.TryParse(task, out var id) && long.TryParse(started, CultureInfo.InvariantCulture, out var ticks))
            // Later, so this COM call returns at once.
            TrayHost.Post(() => TrayTimer.OnAnswer(answer, id, new DateTimeOffset(ticks, TimeSpan.Zero)));
        else Log.Error($"reminder: unknown answer '{args}'");
    }
}

[GeneratedComInterface]
[Guid("00000001-0000-0000-C000-000000000046")]
internal partial interface IToastClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, in Guid iid, out nint instance);
    [PreserveSig] int LockServer(int doLock);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("53E31837-6600-4A81-9395-75CFFE746F94")]
internal partial interface INotificationActivationCallback
{
    void Activate(string appUserModelId, string invokedArgs, nint data, uint count);
}

/// <summary>The COM object Windows calls with an answer; it is its own class factory.</summary>
[GeneratedComClass]
internal sealed partial class ToastActivator : IToastClassFactory, INotificationActivationCallback
{
    private static readonly StrategyBasedComWrappers Wrappers = new();

    public int CreateInstance(nint outer, in Guid iid, out nint instance)
    {
        instance = 0;
        if (outer != 0) return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
        var unknown = Wrappers.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None);
        try { return Marshal.QueryInterface(unknown, iid, out instance); }
        finally { Marshal.Release(unknown); }
    }

    public int LockServer(int doLock) => 0;

    public void Activate(string appUserModelId, string invokedArgs, nint data, uint count) => Reminder.OnActivated(invokedArgs);
}
