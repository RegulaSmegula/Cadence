using Microsoft.UI.Xaml.Controls;
using Cadence.Core.Model;

namespace Cadence.Views;

/// <summary>What can be done with a sprint: in the Sprints section and in the board's header.</summary>
internal static class SprintMenu
{
    public static MenuFlyout Create(Guid id, Action? open = null)
    {
        var menu = new MenuFlyout();
        if (Find(id) is not { } sprint) return menu;
        if (open is not null) menu.Items.Add(Menus.Item("Open board", "\uE8A7", open));
        menu.Items.Add(Menus.Item("Edit", "\uE70F", () => App.Window.EditSprint(sprint.ProjectId, id)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Menus.Item("Delete", "\uE74D", () => Delete(id)));
        return menu;
    }

    public static void Start(Guid id)
    {
        if (Find(id) is not { State: SprintState.Planned } sprint || SprintList.Active(App.Data.Data, sprint.ProjectId) is not null) return;
        DataRules.StartSprint(App.Data.Data, sprint);
        App.Data.MarkChanged();
    }

    private static Sprint? Find(Guid id) => App.Data.Data.Sprints.Find(s => s.Id == id);

    private static void Delete(Guid id)
    {
        if (Find(id) is not { } sprint) return;
        SprintList.Delete(App.Data.Data, sprint, DateTimeOffset.UtcNow); // its tasks go back to the backlog
        App.Data.MarkChanged();
        App.Window.ViewModel.ShowDeleted($"“{sprint.Name}”");
    }
}
