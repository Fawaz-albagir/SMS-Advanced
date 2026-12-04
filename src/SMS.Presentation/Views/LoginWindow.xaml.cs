using System.Windows;
using SMS.Presentation.ViewModels;

namespace SMS.Presentation.Views;

public partial class LoginWindow : Window
{
    public LoginWindow(LoginViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        PasswordInput.PasswordChanged += (_, _) => viewModel.Password = PasswordInput.Password;
        viewModel.LoginSucceeded += (_, _) => DialogResult = true;
        Loaded += (_, _) => UsernameInput.Focus();
        Closed += (_, _) => viewModel.Dispose();
    }
}
