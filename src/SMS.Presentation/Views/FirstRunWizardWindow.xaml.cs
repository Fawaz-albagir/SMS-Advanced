using System.Windows;
using SMS.Presentation.Localization;
using SMS.Presentation.Services;
using SMS.Presentation.ViewModels;

namespace SMS.Presentation.Views;

public partial class FirstRunWizardWindow : Window
{
    public FirstRunWizardWindow(FirstRunWizardViewModel viewModel, IDialogService dialogs, ILocalizationService loc)
    {
        InitializeComponent();
        DataContext = viewModel;

        AdminPasswordBox.PasswordChanged += (_, _) => viewModel.AdminPassword = AdminPasswordBox.Password;
        AdminConfirmBox.PasswordChanged += (_, _) => viewModel.AdminConfirm = AdminConfirmBox.Password;
        viewModel.Completed += (_, _) => DialogResult = true;

        Closing += (_, e) =>
        {
            if (!viewModel.IsCompleted && !dialogs.Confirm(loc["Dlg_CancelSetupTitle"], loc["Dlg_CancelSetup"]))
                e.Cancel = true;
        };
        Closed += (_, _) => viewModel.Dispose();
    }
}
