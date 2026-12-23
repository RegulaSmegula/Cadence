using Microsoft.UI.Xaml.Controls;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.Views;

/// <summary>A project's menu: on its card, and in the project overlay.</summary>
internal static class ProjectMenu
{
    private static readonly string[] StatusNames = ["Backlog", "Active", "Done"];

    public static MenuFlyout Create(Guid id)
    {
        var menu = new MenuFlyout();
        if (Find(id) is not { } project) return menu;
        menu.Items.Add(Menus.Item("New task", "\uE73A", () => App.Window.NewTask(id)));
        menu.Items.Add(Menus.Item("New document", "\uE8A5", () => App.Window.NewDocument(id)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Menus.Item("Edit", "\uE70F", () => App.Window.EditProject(id)));
        menu.Items.Add(Menus.Item("Change image…", "\uE8B9", () => ChangeImage(id)));
        menu.Items.Add(Menus.Choice("Set status", "\uE7C1", StatusNames.Select((name, i) => (name, (int)project.Status == i, (Action)(() => Change(id, p => ProjectList.SetStatus(App.Data.Data, p, (ProjectStatus)i)))))));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Menus.Item("Delete…", "\uE74D", () => Delete(id)));
        return menu;
    }

    private static Project? Find(Guid id) => App.Data.Data.Projects.Find(p => p.Id == id);

    private static void Change(Guid id, Action<Project> change)
    {
        if (Find(id) is not { } project) return;
        change(project);
        App.Data.MarkChanged();
    }

    private static async void ChangeImage(Guid id)
    {
        if (await ImageImport.PickAsync() is { } asset) Change(id, p => p.ImageAsset = asset);
    }

    private static async void Delete(Guid id)
    {
        if (Find(id) is not { } project) return;
        var tasks = ProjectList.Tasks(App.Data.Data, id).Count;
        var epics = ProjectList.Epics(App.Data.Data, id).Count;
        var documents = App.Data.Data.Documents.Count(d => d.ProjectId == id);
        if (await DataDialogs.ConfirmAsync(App.Window.XamlRoot, $"Delete {project.Name}?",
                $"This also deletes its {Plural(tasks, "task")} (with their time), {Plural(epics, "epic")} and {Plural(documents, "document")}. You can undo it until you close the dashboard.", "Delete"))
        {
            App.Window.ViewModel.Timer.StopFor(ProjectList.Tasks(App.Data.Data, id).Select(t => t.Id));
            Change(id, p => ProjectList.Delete(App.Data.Data, p));
            App.Window.ViewModel.ShowDeleted($"“{project.Name}”");
        }
    }

    private static string Plural(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";
}
