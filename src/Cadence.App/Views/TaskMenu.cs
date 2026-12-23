using Microsoft.UI.Xaml.Controls;
using Cadence.Core.Model;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>What can be done with one or more project tasks: the context menu, and the selection bar of the backlog.</summary>
internal static class TaskMenu
{
    public static MenuFlyout Create(IReadOnlyList<Guid> ids)
    {
        var menu = new MenuFlyout();
        if (ids.Count == 1)
        {
            var timer = App.Window.ViewModel.Timer;
            menu.Items.Add(Menus.Item("Open", "\uE8A7", () => App.Window.OpenTask(ids[0])));
            menu.Items.Add(timer.TaskId == ids[0]
                ? Menus.Item("Stop timer", "\uE73B", () => timer.Toggle(ids[0]))
                : Menus.Item("Start timer", "\uE768", () => timer.Toggle(ids[0])));
        }
        if (Find(ids).Exists(t => t.ScheduledDate is not null))
            menu.Items.Add(Menus.Item("Unschedule", "\uE8BF", () => Change(ids, t => Planner.Schedule(App.Data.Data, t, null, null, DateTimeOffset.UtcNow))));
        menu.Items.Add(Menus.Choice("Set status", "\uE73E", Status(ids)));
        menu.Items.Add(Menus.Choice("Set epic", "\uE8EC", Epics(ids)));
        menu.Items.Add(Menus.Choice("Set priority", "\uE7C1", Priorities(ids)));
        menu.Items.Add(Menus.Choice(All(ids, t => t.SprintId is null) ? "Add to sprint" : "Move to sprint", "\uE8F4", Sprints(ids)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Menus.Item("Delete", "\uE74D", () => Delete(ids)));
        return menu;
    }

    public static IEnumerable<(string, bool, Action)> Status(IReadOnlyList<Guid> ids) =>
        Ui.StatusNames.Select((name, i) => (name, All(ids, t => (int)t.Status == i),
            (Action)(() => Change(ids, t => ProjectList.SetStatus(App.Data.Data, t, (TaskItemStatus)i, DateTimeOffset.UtcNow)))));

    public static IEnumerable<(string, bool, Action)> Priorities(IReadOnlyList<Guid> ids) =>
        Enum.GetValues<Priority>().Select(p => (p.ToString(), All(ids, t => t.Priority == p), (Action)(() => Change(ids, t =>
        {
            t.Priority = p;
            t.UpdatedAt = DateTimeOffset.UtcNow;
        }))));

    public static IEnumerable<(string, bool, Action)> Epics(IReadOnlyList<Guid> ids) =>
        Find(ids) is not [var first, ..] ? []
            : ProjectList.Epics(App.Data.Data, first.ProjectId!.Value).Prepend(null).Select(e =>
                (e?.Name ?? "No epic", All(ids, t => t.EpicId == e?.Id), (Action)(() => Change(ids, t => DataRules.SetEpic(t, e, DateTimeOffset.UtcNow)))));

    /// <summary>The sprints that aren't finished, the backlog for tasks that are in one, and a new sprint for these tasks.</summary>
    public static IEnumerable<(string, bool, Action)> Sprints(IReadOnlyList<Guid> ids) =>
        Find(ids) is not [var first, ..] ? []
            : SprintList.Sprints(App.Data.Data, first.ProjectId!.Value).Where(s => s.State != SprintState.Completed)
                .Concat<Sprint?>(All(ids, t => t.SprintId is null) ? [] : [null]).Select(s =>
                    (s?.Name ?? "Backlog", All(ids, t => t.SprintId == s?.Id), (Action)(() => Change(ids, t => DataRules.SetSprint(t, s, DateTimeOffset.UtcNow)))))
                .Append(("New sprint…", false, () => App.Window.EditSprint(first.ProjectId!.Value, null, saved: s =>
                {
                    foreach (var task in Find(ids).Where(t => t.ProjectId == s.ProjectId)) DataRules.SetSprint(task, s, DateTimeOffset.UtcNow);
                })));

    public static void Delete(IReadOnlyList<Guid> ids)
    {
        var tasks = Find(ids);
        if (tasks.Count == 0) return;
        App.Window.ViewModel.Timer.StopFor(ids);
        Change(ids, t => ProjectList.Delete(App.Data.Data, t));
        App.Window.ViewModel.ShowDeleted(tasks.Count == 1 ? $"“{tasks[0].Title}”" : $"{tasks.Count} tasks");
    }

    private static List<TaskItem> Find(IReadOnlyList<Guid> ids) => [.. App.Data.Data.Tasks.Where(t => t.Kind == TaskKind.Project && ids.Contains(t.Id))];

    private static bool All(IReadOnlyList<Guid> ids, Func<TaskItem, bool> test) => Find(ids).TrueForAll(t => test(t));

    private static void Change(IReadOnlyList<Guid> ids, Action<TaskItem> change)
    {
        foreach (var task in Find(ids)) change(task);
        App.Data.MarkChanged();
    }
}
