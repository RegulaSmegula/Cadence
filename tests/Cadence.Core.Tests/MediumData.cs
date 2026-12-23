using Cadence.Core.Model;
using Cadence.Core.Storage;

namespace Cadence.Core.Tests;

/// <summary>A medium dataset, for measuring: 10 projects, 40 epics, 800 tasks, 3000 sessions, 60 documents, 30 launchers (and a week of quick items).</summary>
public class MediumData
{
    public static DataPayload Create(DateTimeOffset? at = null)
    {
        var now = at ?? new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var today = DateOnly.FromDateTime(now.DateTime);
        var random = new Random(1);
        var data = new DataPayload();
        for (var p = 0; p < 10; p++)
        {
            var project = new Project { Name = $"Project {p + 1}", Color = Palette.Colors[p].Hex, Status = p < 5 ? ProjectStatus.Active : (ProjectStatus)(p % 3) };
            ProjectList.Add(data, project);
            var epics = Enumerable.Range(1, 4).Select(e => new Epic { ProjectId = project.Id, Name = $"Epic {p + 1}.{e}", Color = Palette.Colors[(p + e) % 12].Hex, DueDate = today.AddDays(e * 9 - 10) }).ToList();
            epics.ForEach(e => ProjectList.Add(data, e));
            var sprint = new Sprint { ProjectId = project.Id, Name = "Sprint 1", Start = today.AddDays(-5), End = today.AddDays(8), State = SprintState.Active };
            data.Sprints.Add(sprint);
            for (var d = 0; d < 6; d++)
            {
                var document = DocumentList.New(project, now.AddDays(-d));
                (document.Title, document.TextMd) = ($"Notes {p + 1}.{d + 1}", string.Join("\n\n", Enumerable.Repeat("A paragraph of notes, **with** some words in it that take up space.", 20)));
                DocumentList.Link(document, epics[d % 4], now);
                data.Documents.Add(document);
            }
            for (var t = 0; t < 80; t++)
            {
                var task = ProjectList.AddTask(data, project, epics[t % 4], $"Task {p + 1}.{t + 1} with a title of a usual length", now)!;
                task.DescriptionMd = "Some notes about the work, **with** a [link](https://example.com).\n\n- one\n- two";
                task.EstimateHours = 1 + t % 5;
                if (t % 8 == 0) DataRules.SetSprint(task, sprint, now);
                if (t < 6 && p < 5) Planner.Schedule(data, task, today.AddDays(random.Next(-3, 4)), null, now);
                ProjectList.SetStatus(data, task, (TaskItemStatus)(t % 5), now);
                for (var s = 0; s < (t % 4 == 0 ? 3 : 4); s++)
                {
                    var start = now.AddHours(-random.Next(1, 2000));
                    task.Sessions.Add(new TimeSession { Start = start, End = start.AddMinutes(random.Next(10, 120)) });
                }
            }
        }
        for (var i = 0; i < 30; i++) QuickList.Add(data, today.AddDays(i % 7 - 1), null, $"Quick item {i + 1}", now);
        for (var i = 0; i < 30; i++) data.Launchers.Add(new Launcher { Title = $"Link {i + 1}", Target = $"https://example.com/{i + 1}", SortOrder = i });
        return data;
    }

    /// <summary>Not a test: writes the dataset as a data.json into the folder PD_FIXTURE, for measuring.</summary>
    [Fact]
    public void Write_fixture_when_asked()
    {
        if (Environment.GetEnvironmentVariable("PD_FIXTURE") is not { Length: > 0 } folder) return;
        var state = Directory.CreateTempSubdirectory("pd-fixture").FullName;
        Assert.Equal(SaveResult.Saved, new DataStore(folder, state, Guid.NewGuid(), "FIXTURE").Save(Create(DateTimeOffset.Now)));
        Directory.Delete(state, true);
    }
}
