using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Windows.Foundation;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Cadence.Controls;

public enum OverlayKind
{
    Page,
    /// <summary>A page with an image under the close button.</summary>
    Banner,
    /// <summary>A form with its own Save and Cancel: as tall as its content, and a click on the scrim doesn't close it (that would lose what was typed).</summary>
    Form,
}

/// <summary>
/// Overlays over the dashboard: settings, projects and task details open here as stacked
/// layers. Esc, a click on the scrim or the close button closes the top one.
/// </summary>
public sealed partial class OverlayHost : Grid
{
    private readonly UISettings _uiSettings = new();
    private readonly Dictionary<OverlayLayer, UIElement?> _returnFocus = [];
    private readonly Dictionary<OverlayLayer, Action> _closed = [];

    public OverlayHost()
    {
        Visibility = Visibility.Collapsed;
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (sender, e) =>
        {
            if (Top is null) return;
            _ = CloseAsync(Top);
            e.Handled = true;
        };
        KeyboardAccelerators.Add(escape);
    }

    /// <summary>Blurs the dashboard while any overlay is open.</summary>
    public ElementBlur? Blur { get; set; }

    /// <summary>False when "Animation effects" is off in Windows.</summary>
    public bool AnimationsEnabled => _uiSettings.AnimationsEnabled;

    private OverlayLayer? Top => Children.Count == 0 ? null : (OverlayLayer)Children[^1];

    public bool IsShowing(UIElement content) => Children.OfType<OverlayLayer>().Any(l => l.OverlayContent == content);

    /// <summary>It's the top overlay, and not closing.</summary>
    public bool IsOnTop(UIElement content) => Top is { IsHitTestVisible: true } top && top.OverlayContent == content;

    /// <summary>Opens <paramref name="content"/> on top, in a panel of at most <paramref name="maxSize"/>.</summary>
    public void Show(UIElement content, Size maxSize, OverlayKind kind = OverlayKind.Page, Action? closed = null)
    {
        var layer = new OverlayLayer(content, maxSize, kind, stacked: Children.Any(c => c.IsHitTestVisible)); // not on one that is closing
        layer.CloseRequested += () => _ = CloseAsync(layer);
        if (closed is not null) _closed[layer] = closed;
        _returnFocus[layer] = XamlRoot is null ? null : FocusManager.GetFocusedElement(XamlRoot) as UIElement;
        if (Children.Count == 0) Blur?.Show();
        Children.Add(layer);
        Visibility = Visibility.Visible;
        layer.Open(_uiSettings.AnimationsEnabled);
    }

    /// <summary>Closes the overlay that shows <paramref name="content"/>, if it's open.</summary>
    public void Close(UIElement content)
    {
        if (Children.OfType<OverlayLayer>().FirstOrDefault(l => l.OverlayContent == content) is { } layer) _ = CloseAsync(layer);
    }

    private async Task CloseAsync(OverlayLayer layer)
    {
        if (!Children.Contains(layer) || !layer.IsHitTestVisible) return; // closing already
        layer.CommitFocusedField();
        // Layers above it go with it.
        for (var i = Children.Count - 1; Children[i] != layer; i--) Remove((OverlayLayer)Children[i]);
        await layer.FadeOutAsync(_uiSettings.AnimationsEnabled);
        if (Children.Count == 1) Blur?.Hide(); // the panel goes first, then the dashboard sharpens
        Remove(layer);
        await Task.Delay(500);
        // A closed panel's native memory (4 MB for a project) is only freed by a garbage collection.
        if (Children.Count == 0) Ui.FreeMemory();
    }

    private void Remove(OverlayLayer layer)
    {
        var wasTop = layer == Top;
        Children.Remove(layer);
        layer.Detach();
        if (_closed.Remove(layer, out var closed)) closed();
        if (Children.Count == 0) Visibility = Visibility.Collapsed;
        if (_returnFocus.Remove(layer, out var focus) && focus is not null && wasTop)
            _ = FocusManager.TryFocusAsync(focus, FocusState.Programmatic);
    }
}
