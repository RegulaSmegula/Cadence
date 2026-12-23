using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Cadence.Core.Model;
using Cadence.ViewModels;

namespace Cadence.Controls;

public sealed partial class PaletteItem(NamedColor color)
{
    public string Name { get; } = color.Name;
    public string Hex { get; } = color.Hex;
    public SolidColorBrush Brush { get; } = Ui.Brush(color.Hex);
    public override string ToString() => Name;
}

/// <summary>Picks one of the palette's colours; <see cref="Color"/> is its <c>#RRGGBB</c>.</summary>
public sealed partial class PaletteField : UserControl
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(nameof(Color), typeof(string), typeof(PaletteField),
        new PropertyMetadata("", (d, e) => ((PaletteField)d).Select()));

    public PaletteField()
    {
        InitializeComponent();
        Select();
    }

    public PaletteItem[] Items { get; } = [.. Palette.Colors.Select(c => new PaletteItem(c))];

    public string Color
    {
        get => (string)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    private void Select() => Colors.SelectedIndex = Array.FindIndex(Items, i => i.Hex == Color);

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Colors.SelectedItem is PaletteItem item) Color = item.Hex;
    }
}
