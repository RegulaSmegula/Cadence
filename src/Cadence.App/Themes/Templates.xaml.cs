using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Cadence.Views;

namespace Cadence.Themes;

public sealed partial class Templates : ResourceDictionary
{
    public Templates() => InitializeComponent();

    private void OnCardPointerEntered(object sender, PointerRoutedEventArgs e) => SetHot(sender, true);
    private void OnCardPointerLeft(object sender, PointerRoutedEventArgs e) => SetHot(sender, false);
    private void OnCardGotFocus(object sender, RoutedEventArgs e) => SetHot(sender, true);
    private void OnCardLostFocus(object sender, RoutedEventArgs e) => SetHot(sender, false);

    private static void SetHot(object card, bool hot)
    {
        if (((FrameworkElement)card).DataContext is TaskCardViewModel vm) vm.IsHot = hot;
    }

    /// <summary>The running card's outline pulses, on the compositor, unless animations are off in Windows.</summary>
    private void OnRunningOutlineLoaded(object sender, RoutedEventArgs e)
    {
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual((UIElement)sender);
        var pulse = visual.Compositor.CreateScalarKeyFrameAnimation();
        pulse.InsertKeyFrame(0, 1);
        pulse.InsertKeyFrame(0.5f, 0.35f);
        pulse.InsertKeyFrame(1, 1);
        pulse.Duration = TimeSpan.FromSeconds(2);
        pulse.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation("Opacity", pulse);
    }

    private void OnTaskRowContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is TaskRowViewModel row) Menus.Show(TaskMenu.Create(row.MenuIds), sender, e);
    }

    private void OnChipClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not PlannerChip chip) return;
        if (chip.IsSprint) App.Window.OpenSprint(chip.Id);
        else App.Window.OpenEpic(chip.Id);
    }
}
