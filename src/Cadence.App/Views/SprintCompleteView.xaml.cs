using Microsoft.UI.Xaml.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

public sealed partial class SprintCompleteView : UserControl
{
    internal SprintCompleteView(SprintCompleteViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SprintCompleteViewModel ViewModel { get; }
}
