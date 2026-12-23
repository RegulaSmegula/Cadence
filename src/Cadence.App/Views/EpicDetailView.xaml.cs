using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The epic overlay: description and documents. Name, due date and colour are in the form.</summary>
public sealed partial class EpicDetailView : UserControl
{
    internal EpicDetailView(EpicDetailViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public EpicDetailViewModel ViewModel { get; }

    public EpicViewModel Epic => ViewModel.Epic;

    private void OnEdit(object sender, RoutedEventArgs e) => App.Window.EditEpic(ViewModel.ProjectId, ViewModel.Epic.Id);
}
