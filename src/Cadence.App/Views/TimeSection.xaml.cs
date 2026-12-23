using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The time on the project page: a week and the totals, side by side where there's room.</summary>
public sealed partial class TimeSection : UserControl
{
    internal TimeSection(TimeViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= 760;
            SecondColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Cards.ColumnSpacing = wide ? 8 : 0;
            FirstRow.Height = wide ? new GridLength(1, GridUnitType.Star) : GridLength.Auto; // as high as the documents beside it
            Grid.SetColumn(TotalsCard, wide ? 1 : 0);
            Grid.SetRow(TotalsCard, wide ? 0 : 1);
        };
    }

    public TimeViewModel ViewModel { get; }

    /// <summary>Red when more was spent than estimated.</summary>
    public static Style HoursStyle(bool over) => (Style)Application.Current.Resources[over ? "OverdueTextStyle" : "BodyTextBlockStyle"];
}
