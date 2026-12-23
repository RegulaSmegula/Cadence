using System.Diagnostics;
using Cadence.Core.Logging;

namespace Cadence.Core.Storage;

/// <summary>
/// Opening the dashboard when Windows starts: a data folder in the cloud may not be there yet, or still be syncing. The
/// Tray waits for it, so nobody gets an error window at sign-in.
/// </summary>
public static class StartupWait
{
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>The dashboard can open without having to ask or report anything about the data.</summary>
    public static bool IsReady(MachineState machine, string localRoot)
    {
        if (machine.DataFolder is not { } folder) return true; // first run: the dashboard asks for the folder
        try
        {
            var store = new DataStore(folder, localRoot, machine.MachineId, MachineState.MachineName);
            store.Load(snapshotFirst: false);
            // Our last save isn't in it, or there is no data.json while there should be: an older version, still syncing.
            if (store.CheckDivergence() is not null) return false;
            // Nothing was saved from this PC, so a missing data.json may be on its way from another one. Not in our own
            // local folder, which nothing syncs: there it means nothing was written yet.
            return store.Loaded is not null || Path.GetFullPath(folder).StartsWith(Path.GetFullPath(localRoot) + '\\', StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Asks <paramref name="isReady"/> until it says yes. False: not within <paramref name="patience"/>, also when a
    /// slow drive held up the answer for longer than that.
    /// </summary>
    public static async Task<bool> UntilAsync(Func<bool> isReady, TimeSpan patience, TimeSpan interval)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var ready = isReady();
            if (waited.Elapsed > patience) return false;
            if (ready) return true;
            if (waited.Elapsed < interval) Log.Info("startup: the data isn't there yet; waiting for it");
            await Task.Delay(interval);
        }
    }
}
