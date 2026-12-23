using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Cadence.Controls;

public sealed partial class OverlayLayer : UserControl
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(150);
    private readonly Windows.Foundation.Size _max;

    private readonly OverlayKind _kind;

    internal OverlayLayer(UIElement content, Windows.Foundation.Size max, OverlayKind kind, bool stacked)
    {
        InitializeComponent();
        _max = max;
        _kind = kind;
        OverlayContent = content;
        Body.Content = content;
        AutomationProperties.SetName(this, AutomationProperties.GetName(content)); // Narrator says it when focus moves in
        BlurScrim.Visibility = stacked ? Visibility.Collapsed : Visibility.Visible;
        StepScrim.Visibility = stacked ? Visibility.Visible : Visibility.Collapsed;
        Opaque.Visibility = StepScrim.Visibility;
        PanelShadow.Receivers.Add(stacked ? StepScrim : BlurScrim);
        SizeChanged += (_, e) =>
        {
            // Up to the given size, and at most 90% of the window.
            Panel.Width = Math.Min(_max.Width, e.NewSize.Width * 0.9);
            var height = Math.Min(_max.Height, e.NewSize.Height * 0.9);
            if (kind == OverlayKind.Form) Panel.MaxHeight = height;
            else Panel.Height = height;
        };
        if (kind == OverlayKind.Banner)
        {
            // Over the image: light on a dark plate in both themes.
            CloseButton.RequestedTheme = ElementTheme.Dark;
            CloseButton.Style = (Style)Application.Current.Resources["OnImageButtonStyle"];
        }
    }

    /// <summary>The overlay's content.</summary>
    internal UIElement OverlayContent { get; }

    internal event Action? CloseRequested;

    /// <summary>Fades in (unless animations are off in Windows) and moves focus into the panel.</summary>
    internal void Open(bool animate)
    {
        if (animate)
        {
            Opacity = 0;
            Panel.Translation = new Vector3(0, 16, 32);
            OpacityTransition = new ScalarTransition { Duration = Duration };
            Panel.TranslationTransition = new Vector3Transition { Duration = Duration };
            DispatcherQueue.TryEnqueue(() =>
            {
                Opacity = 1;
                Panel.Translation = new Vector3(0, 0, 32);
            });
        }
        Loaded += async (_, _) =>
        {
            if (FocusManager.FindFirstFocusableElement(Body) is { } first)
                await FocusManager.TryFocusAsync(first, FocusState.Programmatic);
        };
    }

    /// <summary>Fades out; the host removes the layer afterwards.</summary>
    internal async Task FadeOutAsync(bool animate)
    {
        IsHitTestVisible = false;
        if (!animate) return;
        Opacity = 0;
        await Task.Delay(Duration);
    }

    /// <summary>Takes focus out of the content, so a field that saves when it loses focus (a NumberBox) still does.</summary>
    internal void CommitFocusedField() => CloseButton.Focus(FocusState.Programmatic);

    /// <summary>Lets go of the content so it can be shown again in a new layer.</summary>
    internal void Detach() => Body.Content = null;

    private void OnScrimTapped(object sender, TappedRoutedEventArgs e)
    {
        if (_kind != OverlayKind.Form) CloseRequested?.Invoke();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}
