using Cadence.Core.Model;
using Cadence.Core.Storage;

namespace Cadence.Core.Tests;

public class StartupWaitTests : IDisposable
{
    private readonly StoreFixture _f = new();
    public void Dispose() => _f.Dispose();

    private string LocalRoot => Path.Combine(_f.Root, "desktop");
    private bool IsReady(string? folder) => StartupWait.IsReady(new MachineState { MachineId = _f.DesktopId, DataFolder = folder }, LocalRoot);

    [Fact]
    public void First_run_does_not_wait() => Assert.True(IsReady(null));

    [Fact]
    public void Waits_for_the_folder_and_for_data_json()
    {
        Assert.False(IsReady(_f.DataFolder)); // the drive isn't there
        Directory.CreateDirectory(_f.DataFolder);
        Assert.False(IsReady(_f.DataFolder)); // the file still has to come
        _f.Laptop().Save(new DataPayload());
        Assert.True(IsReady(_f.DataFolder));
    }

    [Fact]
    public void Waits_while_data_json_is_incomplete_or_held_by_another_program()
    {
        var store = _f.Desktop();
        store.Save(new DataPayload());
        var bytes = File.ReadAllBytes(store.DataPath);
        File.WriteAllBytes(store.DataPath, bytes[..^5]);
        Assert.False(IsReady(_f.DataFolder));
        File.WriteAllBytes(store.DataPath, bytes);
        using (File.Open(store.DataPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.False(IsReady(_f.DataFolder));
        Assert.True(IsReady(_f.DataFolder));
    }

    [Fact]
    public void Waits_while_the_last_save_of_this_PC_is_missing()
    {
        var store = _f.Desktop();
        store.Save(new DataPayload());
        var older = File.ReadAllBytes(store.DataPath);
        store.Save(new DataPayload { Projects = [new Project { Name = "Lighthouse" }] });
        File.WriteAllBytes(store.DataPath, older);
        Assert.False(IsReady(_f.DataFolder));
        File.Delete(store.DataPath);
        Assert.False(IsReady(_f.DataFolder));
    }

    [Fact]
    public void An_empty_folder_of_our_own_is_ready_unless_data_was_saved()
    {
        var own = Path.Combine(LocalRoot, "Data");
        Assert.True(IsReady(own));
        var store = _f.Desktop(own);
        store.Save(new DataPayload());
        Assert.True(IsReady(own));
        File.Delete(store.DataPath);
        Assert.False(IsReady(own));
    }

    [Fact]
    public async Task Asks_until_ready_or_out_of_patience()
    {
        var asked = 0;
        Assert.True(await StartupWait.UntilAsync(() => ++asked == 3, TimeSpan.FromMinutes(1), TimeSpan.FromMilliseconds(1)));
        Assert.Equal(3, asked);
        Assert.False(await StartupWait.UntilAsync(() => false, TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(1)));
        // Ready, but only after a drive that took too long to answer.
        Assert.False(await StartupWait.UntilAsync(() => { Thread.Sleep(50); return true; }, TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(1)));
    }
}
