using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Cadence.Controls;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Cadence.ViewModels;
using Cadence.Views;
using Windows.System;

namespace Cadence;

public sealed partial class MainWindow : Window
{
    private BackgroundMode _background;
    /// <summary>Set by --backdrop (screenshots): wins over the saved setting for this run.</summary>
    private BackgroundMode? _forcedBackground;
    private readonly TaskCompletionSource _loaded = new();

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        DashboardHost.Content = new DashboardView(viewModel.Dashboard);
        Overlays.Blur = new ElementBlur(DashboardHost, BlurLayer, BlurSurface);
        Root.Loaded += (_, _) => _loaded.TrySetResult();
        viewModel.DataSettingsRequested += () => ShowSettings(SettingsView.Section.Data);
        // With only Settings open, there's nothing half done that closing would lose.
        viewModel.Update.IsWaitedFor = () => _settings is not null && Overlays.IsOnTop(_settings) && Overlays.Children.Count == 1;
        viewModel.SessionRequested += (task, session) => OpenTask(task, session);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico")); // the current folder can be any
        SetBackground(viewModel.Appearance.Background);
        viewModel.Appearance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppearanceSettingsViewModel.Background)) SetBackground(viewModel.Appearance.Background);
        };
        CompositionTarget.Rendering += OnFirstFrame;
    }

    public MainViewModel ViewModel { get; }

    public AppearanceSettingsViewModel Appearance => ViewModel.Appearance;

    public TimerViewModel Timer => ViewModel.Timer;

    /// <summary>Completes once the content is loaded (dialogs need its XamlRoot).</summary>
    internal Task WhenLoaded => _loaded.Task;

    internal XamlRoot XamlRoot => Root.XamlRoot;

    private void OnFirstFrame(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnFirstFrame;
        Log.Info($"startup processStart->firstFrame {Log.SinceProcessStart()} ms");
    }

    /// <summary>Overrides the background setting for this run (dev/screenshots).</summary>
    public void ForceBackground(BackgroundMode mode)
    {
        _forcedBackground = mode;
        SetBackground(mode);
    }

    private void SetBackground(BackgroundMode mode)
    {
        mode = _forcedBackground ?? mode;
        _background = mode;
        // Windows makes Mica/Acrylic fall back to a solid colour while the window is inactive; that's intended.
        SystemBackdrop = mode switch
        {
            BackgroundMode.Mica => new MicaBackdrop(),
            BackgroundMode.MicaAlt => new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt },
            BackgroundMode.Acrylic => new DesktopAcrylicBackdrop(),
            _ => null,
        };
        SolidLayer.Visibility = mode is BackgroundMode.Solid or BackgroundMode.Gradient ? Visibility.Visible : Visibility.Collapsed;
        GradientLayer.Visibility = mode == BackgroundMode.Gradient ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Overrides the system theme (dev/screenshots only; the app normally follows Windows).</summary>
    public void SetTheme(ElementTheme theme)
    {
        ((FrameworkElement)Content).RequestedTheme = theme;
        AppWindow.TitleBar.PreferredTheme = theme == ElementTheme.Light ? TitleBarTheme.Light : TitleBarTheme.Dark;
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
    }

    private SettingsView? _settings;

    /// <summary>Opens Settings, at <paramref name="section"/> if there is one.</summary>
    public void ShowSettings(SettingsView.Section? section = null)
    {
        if (App.Data.Store is null) return; // still loading
        _settings ??= new SettingsView(ViewModel.Appearance, new StartupSettingsViewModel(App.Data.Machine), new TimerSettingsViewModel(App.Data), new DataSettingsViewModel(App.Data, ViewModel), ViewModel.Update);
        _settings.Show(section);
        if (section == SettingsView.Section.Data) ViewModel.Dismiss("conflict-copies"); // the section lists them
        if (!Overlays.IsShowing(_settings)) Overlays.Show(_settings, new Windows.Foundation.Size(880, 760));
    }

    // ---------------------------------------------------------------- projects

    /// <summary>Opens the form for a new project, with the status of the tab it was asked from.</summary>
    public void EditProject(Guid? id, ProjectStatus status = ProjectStatus.Active)
    {
        if (App.Data.Store is null) return; // still loading
        var viewModel = new ProjectEditViewModel(App.Data, App.Data.Data.Projects.Find(p => p.Id == id), status);
        ShowForm(new ProjectEditView(viewModel), close => viewModel.Closed += close);
    }

    /// <summary>Opens an epic: its project, with that epic expanded and in focus.</summary>
    public void OpenEpic(Guid id)
    {
        if (App.Data.Data.Epics.Find(e => e.Id == id) is { } epic) OpenProject(epic.ProjectId, epic: id);
    }

    /// <summary>Opens a sprint: its project, at the board with that sprint.</summary>
    public void OpenSprint(Guid id)
    {
        if (App.Data.Data.Sprints.Find(s => s.Id == id) is { } sprint) OpenProject(sprint.ProjectId, sprint: id);
    }

    private ProjectView? _project;

    /// <summary>Opens a project; <paramref name="picture"/> (the card's image) flies to its banner.</summary>
    public void OpenProject(Guid id, UIElement? picture = null, Guid? epic = null, Guid? sprint = null)
    {
        if (!App.Data.Data.Projects.Exists(p => p.Id == id)) return;
        if (_project is { } open && open.ViewModel.Id == id && Overlays.IsOnTop(open)) // from the search box
        {
            if (epic is { } shown) open.ShowEpic(shown);
            if (sprint is { } board) open.ShowBoard(board);
            return;
        }
        var started = System.Diagnostics.Stopwatch.StartNew();
        var viewModel = new ProjectViewModel(App.Data, Timer, id);
        var view = new ProjectView(viewModel);
        if (epic is { } e) view.ShowEpic(e);
        if (sprint is { } s) view.ShowBoard(s);
        viewModel.Gone += () => Overlays.Close(view);
        if (picture is not null && Overlays.AnimationsEnabled)
        {
            var animations = ConnectedAnimationService.GetForCurrentView();
            animations.PrepareToAnimate("project", picture);
            view.Loaded += (_, _) => animations.GetAnimation("project")?.TryStart(view.PictureElement);
        }
        Overlays.Show(view, new Windows.Foundation.Size(1600, 1240), OverlayKind.Banner, () =>
        {
            viewModel.Dispose();
            if (_project == view) _project = null;
        });
        _project = view;
        CompositionTarget.Rendering += OnShown;

        void OnShown(object? sender, object e)
        {
            CompositionTarget.Rendering -= OnShown;
            // Rendering comes before the layout of its frame; low priority comes after it.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Log.Info($"open project->firstFrame {started.ElapsedMilliseconds} ms"));
        }
    }

    private EpicDetailView? _epicDetail;

    /// <summary>Opens an epic's description and documents.</summary>
    public void OpenEpicDetail(Guid id)
    {
        if (_epicDetail is { } open && open.ViewModel.Epic.Id == id && Overlays.IsOnTop(open)) return;
        if (App.Data.Data.Epics.Find(e => e.Id == id) is not { } epic) return;
        var viewModel = new EpicDetailViewModel(App.Data, epic);
        var view = new EpicDetailView(viewModel);
        viewModel.Gone += () => Overlays.Close(view);
        Overlays.Show(view, new Windows.Foundation.Size(720, 800), OverlayKind.Page, () =>
        {
            viewModel.Dispose();
            if (_epicDetail == view) _epicDetail = null;
        });
        _epicDetail = view;
    }

    // ---------------------------------------------------------------- documents

    private DocumentView? _document;

    public void OpenDocument(Guid id)
    {
        if (_document is { } open && open.ViewModel.Id == id && Overlays.IsOnTop(open)) return;
        if (App.Data.Data.Documents.Find(d => d.Id == id) is { } document) ShowDocument(document, isNew: false);
    }

    /// <summary>Opens an empty document in a project, linked to one of its epics or tasks if given. It's kept once something is typed.</summary>
    public void NewDocument(Guid projectId, Guid? epic = null, Guid? task = null)
    {
        if (App.Data.Data.Projects.Find(p => p.Id == projectId) is not { } project) return;
        var document = DocumentList.New(project, DateTimeOffset.UtcNow);
        (document.EpicId, document.TaskId) = (epic, task);
        ShowDocument(document, isNew: true);
    }

    private void ShowDocument(Document document, bool isNew)
    {
        var viewModel = new DocumentViewModel(App.Data, document, isNew);
        var view = new DocumentView(viewModel);
        viewModel.Gone += () => Overlays.Close(view);
        Overlays.Show(view, new Windows.Foundation.Size(1000, 1000), OverlayKind.Page, () =>
        {
            viewModel.Dispose();
            if (_document == view) _document = null;
        });
        _document = view;
    }

    /// <summary>Closes the overlay with this content.</summary>
    internal void Close(UIElement content) => Overlays.Close(content);

    /// <summary>Opens the form for an epic (null: a new one); <paramref name="saved"/> gets it when it's saved.</summary>
    public void EditEpic(Guid projectId, Guid? id, Action<Epic>? saved = null)
    {
        var viewModel = new EpicEditViewModel(App.Data, projectId, App.Data.Data.Epics.Find(e => e.Id == id));
        if (saved is not null) viewModel.Saved += saved;
        ShowForm(new EpicEditView(viewModel), close => viewModel.Closed += close);
    }

    /// <summary>
    /// Opens the form for a sprint (null: a new one, with "Start now" ticked for <paramref name="start"/>);
    /// <paramref name="saved"/> can add tasks to it before the data is saved.
    /// </summary>
    public void EditSprint(Guid projectId, Guid? id, bool start = false, Action<Sprint>? saved = null)
    {
        var viewModel = new SprintEditViewModel(App.Data, projectId, App.Data.Data.Sprints.Find(s => s.Id == id), start);
        if (saved is not null) viewModel.Saved += saved;
        ShowForm(new SprintEditView(viewModel), close => viewModel.Closed += close);
    }

    public void CompleteSprint(Guid id)
    {
        if (App.Data.Data.Sprints.Find(s => s.Id == id) is not { State: SprintState.Active } sprint) return;
        var viewModel = new SprintCompleteViewModel(App.Data, sprint);
        ShowForm(new SprintCompleteView(viewModel), close => viewModel.Closed += close);
    }

    /// <summary>Opens the form for a new project task on a day of the week planner; saving it opens its detail.</summary>
    public void NewTask(DateOnly day, string title)
    {
        var viewModel = new NewTaskViewModel(App.Data, day, title);
        viewModel.Created += OpenTask;
        ShowForm(new NewTaskView(viewModel), close => viewModel.Closed += close);
    }

    private TaskDetailView? _taskDetail;

    public void OpenTask(Guid id) => OpenTask(id, null);

    /// <summary>
    /// Opens the detail of a project task or quick item. With <paramref name="session"/> (empty: the latest one), ready to
    /// correct when that session ended.
    /// </summary>
    public void OpenTask(Guid id, Guid? session)
    {
        if (_taskDetail is { } open && open.ViewModel.Id == id && Overlays.IsOnTop(open))
        {
            if (session is { } shown) open.EditSession(shown);
            return;
        }
        if (App.Data.Data.Tasks.Find(t => t.Id == id && t.Kind != TaskKind.Group) is { } task) ShowTask(task, session, isNew: false);
    }

    /// <summary>Opens an empty task for a project's backlog, in one of its epics if given. It's kept once something is filled in.</summary>
    public void NewTask(Guid projectId, Guid? epic = null)
    {
        if (App.Data.Data.Projects.Find(p => p.Id == projectId) is not { } project) return;
        var task = ProjectList.NewTask(App.Data.Data, project, DateTimeOffset.UtcNow);
        task.EpicId = epic;
        ShowTask(task, null, isNew: true);
    }

    private void ShowTask(TaskItem task, Guid? session, bool isNew)
    {
        var id = task.Id;
        var viewModel = new TaskDetailViewModel(App.Data, Timer, task, isNew);
        var view = new TaskDetailView(viewModel);
        viewModel.Gone += () => Overlays.Close(view);
        viewModel.Converted += () =>
        {
            Overlays.Close(view);
            OpenTask(id); // with all fields
        };
        var size = viewModel.IsProject ? new Windows.Foundation.Size(720, 920) : new Windows.Foundation.Size(560, 280);
        Overlays.Show(view, size, OverlayKind.Page, () =>
        {
            viewModel.Dispose();
            if (_taskDetail == view) _taskDetail = null;
        });
        _taskDetail = view;
        if (session is { } s) view.EditSession(s);
    }

    private void OnTimerChipClick(object sender, RoutedEventArgs e)
    {
        if (Timer.TaskId is { } id) OpenTask(id);
    }

    /// <summary>Opens the form for a launcher tile (null: a new one).</summary>
    public void EditLauncher(Guid? id)
    {
        if (App.Data.Store is null) return; // still loading
        var viewModel = new LauncherEditViewModel(App.Data, App.Data.Data.Launchers.Find(l => l.Id == id));
        ShowForm(new LauncherEditView(viewModel), close => viewModel.Closed += close, viewModel.Close);
    }

    private void ShowForm(UIElement view, Action<Action> onClosed, Action? closed = null)
    {
        onClosed(() => Overlays.Close(view));
        Overlays.Show(view, new Windows.Foundation.Size(520, 900), OverlayKind.Form, closed);
    }

    private void OnSearchAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e)
    {
        SearchBox.Focus(FocusState.Keyboard);
        e.Handled = true;
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) sender.ItemsSource = SearchRow.Find(App.Data.Data, sender.Text);
    }

    /// <summary>Esc empties the box and goes back to what it was opened over. Preview: the box keeps the key to itself.</summary>
    private void OnSearchPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        LeaveSearch();
        e.Handled = true;
    }

    private void LeaveSearch()
    {
        SearchBox.Text = "";
        SearchBox.ItemsSource = null;
        DependencyObject content = Overlays.Children.Count > 0 ? Overlays.Children[^1] : DashboardHost;
        (FocusManager.FindFirstFocusableElement(content) as Control)?.Focus(FocusState.Programmatic);
    }

    /// <summary>A click or Enter on a result, or Enter in the box: then the first one.</summary>
    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var row = args.ChosenSuggestion as SearchRow ?? SearchRow.Find(App.Data.Data, sender.Text).FirstOrDefault();
        if (row?.Hit is not { } hit) return;
        LeaveSearch(); // first: an overlay gives focus back to where it was when it closes
        switch (hit.Kind)
        {
            case SearchKind.Project: OpenProject(hit.Id); break;
            case SearchKind.Epic: OpenEpic(hit.Id); break;
            case SearchKind.Task: OpenTask(hit.Id); break;
            case SearchKind.Document: OpenDocument(hit.Id); break;
        }
    }

    // ---------------------------------------------------------------- undo

    private void OnUndoAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e) => e.Handled = UndoOrRedo(undo: true);

    private void OnRedoAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e) => e.Handled = UndoOrRedo(undo: false);

    /// <summary>A TextBox keeps Ctrl+Z and Ctrl+Y to itself, also when it has nothing to undo, so the accelerators don't see them.</summary>
    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Z or VirtualKey.Y) || e.OriginalSource is not TextBox || !IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu)) return;
        e.Handled = UndoOrRedo(undo: e.Key == VirtualKey.Z && !IsDown(VirtualKey.Shift));

        static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
    }

    /// <summary>In a text field its own undo goes first: false, the field does it. Otherwise the dashboard's.</summary>
    private bool UndoOrRedo(bool undo)
    {
        var box = FocusManager.GetFocusedElement(XamlRoot) as TextBox;
        if (box is not null && (undo ? box.CanUndo : box.CanRedo)) return false;
        if (undo) ViewModel.Undo();
        else App.Data.Redo();
        // If that changed the field's text, the field takes it for typing, and would put it back next time.
        box?.ClearUndoRedoHistory();
        return true;
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_settings is null || !Overlays.IsShowing(_settings)) ShowSettings();
    }
}
