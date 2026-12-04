using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using SMS.Application.Security;
using SMS.Presentation.ViewModels;

namespace SMS.Presentation.Views;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(15) };

    public MainWindow(MainViewModel viewModel, UserSession session)
    {
        InitializeComponent();
        DataContext = viewModel;

        viewModel.SignOutRequested += (_, _) =>
        {
            SignOutChosen = true;
            Close();
        };

        // Any input counts as activity; the timer signs the user out after the configured idle period.
        PreviewMouseMove += (_, _) => session.Touch();
        PreviewKeyDown += (_, e) =>
        {
            session.Touch();
            // Keyboard shortcuts: Ctrl+K jumps to the search box, Ctrl+B shows or hides the menu.
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.K && GlobalSearchBox.IsVisible)
            {
                GlobalSearchBox.Focus();
                GlobalSearchBox.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.B)
            {
                viewModel.ToggleSidebarCommand.Execute(null);
                e.Handled = true;
            }
        };

        // The user menu is a context menu opened by a normal click on its button.
        UserMenuButton.Click += (_, _) =>
        {
            if (UserMenuButton.ContextMenu is not { } menu) return;
            menu.PlacementTarget = UserMenuButton;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        _idleTimer.Tick += (_, _) =>
        {
            if (session.IsExpired(viewModel.SessionTimeout))
            {
                ExpiredByTimeout = true;
                Close();
            }
        };

        Loaded += async (_, _) =>
        {
            await viewModel.LoadCommand.ExecuteAsync(null);
            _idleTimer.Start();
        };
        Closed += (_, _) =>
        {
            _idleTimer.Stop();
            viewModel.Dispose();
        };
    }

    public bool SignOutChosen { get; private set; }
    public bool ExpiredByTimeout { get; private set; }
}
