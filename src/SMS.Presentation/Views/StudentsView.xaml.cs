using System.Windows;
using System.Windows.Controls;
using SMS.Presentation.ViewModels;

namespace SMS.Presentation.Views;

public partial class StudentsView : UserControl
{
    public StudentsView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is StudentsViewModel vm && !vm.HasRows) await vm.LoadCommand.ExecuteAsync(null);
        };
    }
}
