using System.Windows;
using SMS.Presentation.ViewModels;

namespace SMS.Presentation.Views;

public partial class StatusChangeWindow : Window
{
    public StatusChangeWindow(StatusChangeViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += (_, ok) => DialogResult = ok;
        Closed += (_, _) => viewModel.Dispose();
    }
}
