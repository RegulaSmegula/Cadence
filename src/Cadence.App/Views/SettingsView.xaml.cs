using Microsoft.UI.Xaml.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The Settings overlay: one page per SelectorBar item.</summary>
public sealed partial class SettingsView : UserControl
{
    public enum Page { Appearance, Data }

    private readonly AppearanceSettingsView _appearance;
    private readonly StartupSettingsView _startup = new();
    private readonly TimerSettingsView _timer;
    private readonly DataSettingsView _data;
    private readonly AboutSettingsView _about = new();

    internal SettingsView(AppearanceSettingsViewModel appearance, TimerSettingsViewModel timer, DataSettingsViewModel data)
    {
        InitializeComponent();
        _appearance = new AppearanceSettingsView(appearance);
        _timer = new TimerSettingsView(timer);
        _data = new DataSettingsView(data);
    }

    public void Show(Page page)
    {
        if (page == Page.Data) _data.ViewModel.Refresh();
        var item = page == Page.Data ? DataItem : AppearanceItem;
        if (Pages.SelectedItem == item) PageHost.Content = PageFor(item);
        else Pages.SelectedItem = item;
    }

    private void OnPageChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem == DataItem) _data.ViewModel.Refresh();
        PageHost.Content = PageFor(sender.SelectedItem);
    }

    private UserControl PageFor(SelectorBarItem item) =>
        item == StartupItem ? _startup : item == TimerItem ? _timer : item == DataItem ? _data : item == AboutItem ? _about : _appearance;
}
