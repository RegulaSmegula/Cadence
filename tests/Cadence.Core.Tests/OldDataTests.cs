using Cadence.Core.Storage;

namespace Cadence.Core.Tests;

public sealed class OldDataTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"cadence-test-{Guid.NewGuid():N}");
    private readonly Guid _machine = Guid.CreateVersion7();
    private string Old => Path.Combine(_dir, "ProductivityDashboard");
    private string New => Path.Combine(_dir, "Cadence");

    public void Dispose() => Directory.Delete(_dir, true);

    private static void Put(string content, params string[] path)
    {
        var file = Path.Combine(path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    private void MakeOld(string? dataFolder)
    {
        new MachineState { MachineId = _machine, DataFolder = dataFolder }.Save(Path.Combine(Old, "machine.json"));
        Put("last", Old, "last-written.json");
        Put("tray", Old, "tray-state.json");
        Put("snap", Old, "snapshots", "20261223T092353787Z_auto.json");
        Put("log", Old, "logs", "app-20261223.log");
        Put("data", Old, "Data", "data.json");
        Put("copy", Old, "Data", "data (1).json");
        Put("image", Old, "Data", "assets", "abc.jpg");
    }

    private Dictionary<string, string> Files(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(root, f), f => $"{File.GetLastWriteTimeUtc(f).Ticks} {File.ReadAllText(f)}");

    private string? TakeOver(params string[] mutexes) => OldData.TakeOver(Old, New, mutexes);
    private MachineState Machine => MachineState.Load(Path.Combine(New, "machine.json"));

    [Fact]
    public void Data_inside_the_old_folder_comes_along_and_the_old_folder_stays_as_it_was()
    {
        MakeOld(Path.Combine(Old, "Data"));
        var before = Files(Old);
        Put("log", New, "logs", "tray-20261224.log"); // the new version logs before anything else

        Assert.Null(TakeOver());

        Assert.Equal((_machine, Path.Combine(New, "Data")), (Machine.MachineId, Machine.DataFolder));
        var after = Files(New);
        foreach (var file in new[] { "last-written.json", "tray-state.json", @"snapshots\20261223T092353787Z_auto.json", @"Data\data.json", @"Data\data (1).json", @"Data\assets\abc.jpg" })
            Assert.Equal(before[file], after[file]);
        Assert.Equal(8, after.Count); // those, machine.json and the new log: no old logs, no marker
        Assert.Equal(before, Files(Old));
    }

    [Theory]
    [InlineData(@"G:\My Drive\Dashboard")]
    [InlineData("beside")] // next to the old folder, with the same start of the name
    [InlineData(null)]     // never got past the first run
    public void A_data_folder_elsewhere_stays_where_it_is(string? folder)
    {
        if (folder == "beside") folder = Old + "-Data";
        MakeOld(folder);

        Assert.Null(TakeOver());

        Assert.Equal((_machine, folder), (Machine.MachineId, Machine.DataFolder));
        Assert.False(Directory.Exists(Path.Combine(New, "Data")));
        Assert.True(File.Exists(Path.Combine(New, "last-written.json")));
    }

    [Fact]
    public void Data_directly_in_the_old_folder_goes_to_the_Data_folder()
    {
        MakeOld(Old);
        Put("root data", Old, "data.json");

        Assert.Null(TakeOver());

        Assert.Equal(Path.Combine(New, "Data"), Machine.DataFolder);
        Assert.Equal("root data", File.ReadAllText(Path.Combine(New, "Data", "data.json")));
    }

    [Fact]
    public void A_copy_that_failed_halfway_is_reported_and_done_again()
    {
        MakeOld(Path.Combine(Old, "Data"));
        using (File.Open(Path.Combine(Old, "Data", "assets", "abc.jpg"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.NotNull(TakeOver());
        Assert.False(File.Exists(Path.Combine(New, "machine.json"))); // or the next start would think it's complete
        Put("half", New, "Data", "data.json");

        Assert.Null(TakeOver());

        Assert.Equal("data", File.ReadAllText(Path.Combine(New, "Data", "data.json")));
        Assert.True(File.Exists(Path.Combine(New, "Data", "assets", "abc.jpg")));
        Assert.False(File.Exists(Path.Combine(New, OldData.Marker)));
    }

    [Fact]
    public void Happens_once_and_never_over_data_of_the_new_version()
    {
        MakeOld(Path.Combine(Old, "Data"));
        Assert.Null(TakeOver());
        Put("newer", New, "Data", "data.json");

        Assert.Null(TakeOver());
        Assert.Equal("newer", File.ReadAllText(Path.Combine(New, "Data", "data.json")));

        File.Delete(Path.Combine(New, "machine.json")); // lost somehow: still not a reason to overwrite
        Assert.Null(TakeOver());
        Assert.Equal("newer", File.ReadAllText(Path.Combine(New, "Data", "data.json")));
    }

    [Fact]
    public void Waits_for_the_old_version_to_quit()
    {
        MakeOld(Path.Combine(Old, "Data"));
        var name = $@"Local\cadence-test-{Guid.NewGuid():N}";
        using (new Mutex(false, name))
        {
            Assert.Contains("still running", TakeOver(name));
            Assert.False(Directory.Exists(New));
        }
        Assert.Null(TakeOver(name));
        Assert.Equal(_machine, Machine.MachineId);
    }

    [Fact]
    public void Nothing_to_take_over_leaves_no_trace()
    {
        Directory.CreateDirectory(_dir);
        Assert.Null(TakeOver());
        Assert.False(Directory.Exists(New));
    }

    [Fact]
    public void An_unreadable_machine_file_doesnt_stop_the_rest()
    {
        MakeOld(Path.Combine(Old, "Data"));
        Put("{garbage", Old, "machine.json");

        Assert.Null(TakeOver());

        Assert.NotEqual(Guid.Empty, Machine.MachineId);
        Assert.Null(Machine.DataFolder);
        Assert.Equal("last", File.ReadAllText(Path.Combine(New, "last-written.json")));
    }
}
