using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The Overview tab of a project: two cards, side by side where there's room.</summary>
public sealed partial class OverviewTab : UserControl
{
    internal OverviewTab(OverviewViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= 900;
            SecondColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Cards.ColumnSpacing = wide ? 16 : 0;
            Grid.SetColumn(TotalsCard, wide ? 1 : 0);
            Grid.SetRow(TotalsCard, wide ? 0 : 1);
        };
    }

    public OverviewViewModel ViewModel { get; }

    /// <summary>Red when more was spent than estimated.</summary>
    public static Style HoursStyle(bool over) => (Style)Application.Current.Resources[over ? "OverdueTextStyle" : "BodyTextBlockStyle"];
}
