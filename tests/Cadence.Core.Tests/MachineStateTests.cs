using Cadence.Core.Storage;

namespace Cadence.Core.Tests;

public class MachineStateTests
{
    [Fact]
    public void Created_once_then_kept_and_rewritten_when_unreadable()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"pd-test-{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "machine.json");
        try
        {
            var first = MachineState.Load(path);
            Assert.NotEqual(Guid.Empty, first.MachineId);
            Assert.Null(first.DataFolder);
            Assert.True(first.OpenAtStartup);

            first.DataFolder = @"G:\My Drive\Dashboard";
            first.OpenAtStartup = false;
            var epic = Guid.NewGuid();
            first.CollapsedSections.Add("Time");
            first.OpenEpics.Add(epic);
            first.Save(path);
            var again = MachineState.Load(path);
            Assert.False(again.OpenAtStartup);
            Assert.Equal(["Time"], again.CollapsedSections);
            Assert.Equal([epic], again.OpenEpics);
            Assert.Equal((first.MachineId, first.DataFolder), (again.MachineId, again.DataFolder));

            File.WriteAllText(path, $$"""{"machineId":"{{first.MachineId}}"}"""); // of a version without the setting
            Assert.True(MachineState.Load(path).OpenAtStartup);
            Assert.Empty(MachineState.Load(path).CollapsedSections);

            File.WriteAllText(path, "{garbage");
            var fresh = MachineState.Load(path);
            Assert.NotEqual(first.MachineId, fresh.MachineId);
            Assert.Equal(fresh.MachineId, MachineState.Load(path).MachineId);
            Assert.Single(Directory.GetFiles(dir)); // no temp files left
        }
        finally { Directory.Delete(dir, true); }
    }
}
