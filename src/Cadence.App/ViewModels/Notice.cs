using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cadence.ViewModels;

/// <summary>One InfoBar along the bottom of the window. A new notice replaces one with the same key.</summary>
public sealed partial class Notice
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public string Message { get; init; } = "";
    public InfoBarSeverity Severity { get; init; } = InfoBarSeverity.Informational;
    /// <summary>False for notices that need an answer (closing would leave the question open).</summary>
    public bool IsClosable { get; init; } = true;
    public string? PrimaryText { get; init; }
    public IRelayCommand? PrimaryCommand { get; init; }
    public string? SecondaryText { get; init; }
    public IRelayCommand? SecondaryCommand { get; init; }
    /// <summary>The user closed the notice.</summary>
    public Action? Closed { get; init; }
    /// <summary>Removes the notice; set by <see cref="MainViewModel.Show"/>.</summary>
    public IRelayCommand CloseCommand { get; internal set; } = null!;

    public Visibility PrimaryVisibility => PrimaryText is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility SecondaryVisibility => SecondaryText is null ? Visibility.Collapsed : Visibility.Visible;
}
