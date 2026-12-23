using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>A project card: image, title and, on hover, its details and quick add.</summary>
public sealed partial class ProjectCard : UserControl
{
    private ProjectCardViewModel? _card;

    public ProjectCard()
    {
        InitializeComponent();
        TextShadow.Attach(Title, TitleShadow);
        SizeChanged += (_, e) => Root.CenterPoint = new Vector3((float)e.NewSize.Width / 2, (float)e.NewSize.Height / 2, 0);
    }

    public ProjectCardViewModel? Card
    {
        get => _card;
        set { _card = value; Bindings.Update(); }
    }

    /// <summary>The image (or gradient) without the text: the source of the connected animation.</summary>
    internal UIElement PictureElement => Picture;

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        FindName(nameof(Details));
        Details.Opacity = 1;
        Root.Scale = new Vector3(1.02f, 1.02f, 1);
    }

    private void OnPointerLeft(object sender, PointerRoutedEventArgs e)
    {
        if (Details is not null) Details.Opacity = 0;
        Root.Scale = Vector3.One;
    }

    private void OnNewTask(object sender, RoutedEventArgs e)
    {
        if (Card is { } card) App.Window.NewTask(card.Id);
    }

    private void OnNewDocument(object sender, RoutedEventArgs e)
    {
        if (Card is { } card) App.Window.NewDocument(card.Id);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e) => Root.Scale = new Vector3(0.98f, 0.98f, 1);
}
