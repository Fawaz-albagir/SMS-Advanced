using System.Windows.Controls;
using SMS.Presentation.ViewModels;

namespace SMS.Presentation.Views;

public partial class AcademicStructureView : UserControl
{
    public AcademicStructureView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is not AcademicStructureViewModel vm) return;
            if (vm.Years.Years.Count == 0) await vm.Years.LoadCommand.ExecuteAsync(null);
            await vm.Stages.LoadCommand.ExecuteAsync(null);
            await vm.Classes.LoadCommand.ExecuteAsync(null);
            await vm.Subjects.LoadCommand.ExecuteAsync(null);
        };
    }
}
