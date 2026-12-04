using System.Windows;
using SMS.Presentation.ViewModels;

namespace SMS.Presentation.Views;

public partial class StudentFormWindow : Window
{
    public StudentFormWindow(StudentFormViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += (_, ok) => DialogResult = ok;
        Loaded += async (_, _) => await viewModel.InitializeCommand.ExecuteAsync(null);
        Closed += (_, _) => viewModel.Dispose();
    }
}
