using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Presentation.Localization;
using SMS.Presentation.Services;

namespace SMS.Presentation.ViewModels;

public sealed partial class LoginViewModel : LocalizedViewModel
{
    private readonly IScopedExecutor _exec;
    private readonly UserSession _session;
    private readonly ILogger<LoginViewModel> _log;

    public LoginViewModel(ILocalizationService loc, IScopedExecutor exec, UserSession session, ILogger<LoginViewModel> log) : base(loc)
    {
        _exec = exec;
        _session = session;
        _log = log;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string _username = "";

    /// <summary>Set from the PasswordBox (WPF does not allow binding it). Cleared after every attempt.</summary>
    public string Password { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private bool _isBusy;

    public event EventHandler? LoginSucceeded;

    private bool CanLogin() => !IsBusy && !string.IsNullOrWhiteSpace(Username);

    [RelayCommand(CanExecute = nameof(CanLogin))]
    private async Task LoginAsync()
    {
        SetError(null);
        IsBusy = true;
        try
        {
            var password = Password;
            var result = await _exec.RunAsync(sp => sp.GetRequiredService<IAuthService>().LoginAsync(Username, password));
            if (result.IsFailure)
            {
                SetError(result.ErrorCode);
                return;
            }

            _session.SignIn(result.Value!);
            Loc.SetLanguage(result.Value!.Language);
            LoginSucceeded?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Login failed unexpectedly");
            SetError("Generic");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
