using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The Settings overlay: one scrolling screen with a collapsible section per subject.</summary>
public sealed partial class SettingsView : UserControl
{
    /// <summary>In the order of the screen.</summary>
    public enum Section { Appearance, Startup, Timer, Data, About }

    private readonly DataSettingsViewModel _data;

    internal SettingsView(AppearanceSettingsViewModel appearance, StartupSettingsViewModel startup, TimerSettingsViewModel timer, DataSettingsViewModel data, UpdateViewModel update)
    {
        _data = data;
        InitializeComponent();
        UserControl[] views = [new AppearanceSettingsView(appearance), new StartupSettingsView(startup), new TimerSettingsView(timer), new DataSettingsView(data), new AboutSettingsView(update)];
        for (var i = 0; i < views.Length; i++) At((Section)i).Content = views[i];
    }

    private Expander At(Section section) => (Expander)Sections.Children[(int)section];

    /// <summary>Opens <paramref name="section"/> and scrolls to it; null: the top of the screen, with the sections as they were left.</summary>
    public void Show(Section? section)
    {
        _data.Refresh();
        if (section is { } wanted) At(wanted).IsExpanded = true;
        // Once the overlay is up and has moved focus to the first section, which scrolls to the top.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (section is not { } shown) { Scroller.ChangeView(null, 0, null, true); return; }
            (FocusManager.FindFirstFocusableElement(At(shown)) as Control)?.Focus(FocusState.Programmatic);
            UpdateLayout();
            Scroller.ChangeView(null, At(shown).TransformToVisual(Sections).TransformPoint(default).Y, null, true);
        });
    }
}
