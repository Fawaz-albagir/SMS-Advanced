using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Presentation.Localization;
using SMS.Presentation.Services;

namespace SMS.Presentation.ViewModels;

public sealed partial class FirstRunWizardViewModel : LocalizedViewModel
{
    private const int LastStep = 5;
    private static readonly Regex UsernamePattern = new("^[A-Za-z0-9._-]{3,50}$", RegexOptions.Compiled);

    private readonly IScopedExecutor _exec;
    private readonly IDialogService _dialogs;
    private readonly ILogger<FirstRunWizardViewModel> _log;

    public FirstRunWizardViewModel(ILocalizationService loc, IScopedExecutor exec, IDialogService dialogs, ILogger<FirstRunWizardViewModel> log)
        : base(loc)
    {
        _exec = exec;
        _dialogs = dialogs;
        _log = log;
    }

    public bool IsCompleted { get; private set; }
    public event EventHandler? Completed;

    // ---- step 1 / 2 ----
    [ObservableProperty] private string _schoolName = "";
    [ObservableProperty] private string _schoolNameEn = "";
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _phone = "";
    [ObservableProperty] private string _email = "";
    [ObservableProperty] private string? _logoPath;
    [ObservableProperty] private ImageSource? _logoPreview;

    // ---- step 3 (passwords are pushed from the PasswordBoxes) ----
    [ObservableProperty] private string _adminFullName = "";
    [ObservableProperty] private string _adminUsername = "";
    public string AdminPassword { get; set; } = "";
    public string AdminConfirm { get; set; } = "";

    // ---- step 4 ----
    [ObservableProperty] private string _yearName = "";
    [ObservableProperty] private DateTime? _yearStart;
    [ObservableProperty] private DateTime? _yearEnd;

    // ---- navigation ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep1), nameof(IsStep2), nameof(IsStep3), nameof(IsStep4), nameof(IsStep5),
        nameof(IsLastStep), nameof(IsNotLastStep), nameof(CanGoBack))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(BackCommand))]
    private int _step = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(BackCommand), nameof(FinishCommand))]
    private bool _isBusy;

    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool IsStep4 => Step == 4;
    public bool IsStep5 => Step == 5;
    public bool IsLastStep => Step == LastStep;
    public bool IsNotLastStep => Step != LastStep;
    public bool CanGoBack => Step > 1;
    public bool HasLogo => LogoPath is not null;

    public string ReviewSchool => string.IsNullOrWhiteSpace(SchoolNameEn) ? SchoolName : $"{SchoolName} / {SchoolNameEn}";
    public string ReviewAdmin => $"{AdminFullName} ({AdminUsername})";
    public string ReviewYear => $"{YearName}: {YearStart:yyyy-MM-dd} → {YearEnd:yyyy-MM-dd}";

    /// <summary>Suggests (does not impose) values for the academic year fields. The user must confirm or change them.</summary>
    public void SuggestAcademicYear(DateTime today)
    {
        YearStart ??= today.Date;
        YearEnd ??= today.Date.AddYears(1).AddDays(-1);
        if (string.IsNullOrWhiteSpace(YearName)) YearName = $"{YearStart:yyyy}/{YearEnd:yyyy}";
    }

    [RelayCommand]
    private void ChooseLogo()
    {
        var path = _dialogs.PickImage();
        if (path is null) return;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad; // do not keep the file locked
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = 160;
            bmp.EndInit();
            bmp.Freeze();
            LogoPreview = bmp;
            LogoPath = path;
            SetError(null);
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or UriFormatException)
        {
            _log.LogWarning(ex, "Logo could not be read");
            SetError("Setup.LogoType");
        }
        OnPropertyChanged(nameof(HasLogo));
    }

    [RelayCommand]
    private void RemoveLogo()
    {
        LogoPath = null;
        LogoPreview = null;
        OnPropertyChanged(nameof(HasLogo));
    }

    private bool CanNext() => !IsBusy && Step < LastStep;
    private bool CanBack() => !IsBusy && Step > 1;

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next()
    {
        var error = Validate(Step);
        SetError(error);
        if (error is not null) return;
        Step++;
        if (Step == 4) SuggestAcademicYear(DateTime.Today);
        if (Step == 5) RaiseReview();
    }

    [RelayCommand(CanExecute = nameof(CanBack))]
    private void Back()
    {
        SetError(null);
        Step--;
    }

    private void RaiseReview()
    {
        OnPropertyChanged(nameof(ReviewSchool));
        OnPropertyChanged(nameof(ReviewAdmin));
        OnPropertyChanged(nameof(ReviewYear));
    }

    /// <returns>An error code, or null when the step is valid.</returns>
    private string? Validate(int step)
    {
        switch (step)
        {
            case 1:
                return string.IsNullOrWhiteSpace(SchoolName) ? "Setup.SchoolNameRequired" : null;
            case 2:
                return !string.IsNullOrWhiteSpace(Email) && !Email.Contains('@') ? "Setup.EmailInvalid" : null;
            case 3:
                if (string.IsNullOrWhiteSpace(AdminFullName)) return "Setup.AdminNameRequired";
                if (!UsernamePattern.IsMatch(AdminUsername ?? "")) return "Setup.UsernameInvalid";
                var pw = PasswordPolicy.Validate(AdminPassword, AdminUsername);
                if (pw is not null) return pw;
                return AdminPassword != AdminConfirm ? "Setup.PasswordMismatch" : null;
            case 4:
                if (string.IsNullOrWhiteSpace(YearName)) return "Setup.YearNameRequired";
                return YearStart is null || YearEnd is null || YearEnd <= YearStart ? "Setup.YearDatesInvalid" : null;
            default:
                return null;
        }
    }

    private bool CanFinish() => !IsBusy && Step == LastStep;

    [RelayCommand(CanExecute = nameof(CanFinish))]
    private async Task FinishAsync()
    {
        for (var s = 1; s <= 4; s++)
        {
            var error = Validate(s);
            if (error is null) continue;
            Step = s;
            SetError(error);
            return;
        }

        SetError(null);
        IsBusy = true;
        try
        {
            var request = new FirstRunRequest
            {
                SchoolName = SchoolName,
                SchoolNameEn = SchoolNameEn,
                Address = Address,
                Phone = Phone,
                Email = Email,
                LogoSourcePath = LogoPath,
                AdminUsername = AdminUsername,
                AdminFullName = AdminFullName,
                AdminPassword = AdminPassword,
                AcademicYearName = YearName,
                AcademicYearStart = DateOnly.FromDateTime(YearStart!.Value),
                AcademicYearEnd = DateOnly.FromDateTime(YearEnd!.Value),
                Language = Loc.CurrentLanguage
            };

            var result = await _exec.RunAsync(sp => sp.GetRequiredService<IFirstRunService>().CompleteSetupAsync(request));
            if (result.IsFailure)
            {
                SetError(result.ErrorCode);
                return;
            }

            // Final step of the wizard: verify the database that was just initialised.
            var health = await _exec.RunAsync(sp => sp.GetRequiredService<IDatabaseInitializer>().VerifyIntegrityAsync());
            if (!health.IsHealthy)
            {
                _log.LogError("Integrity check failed after setup: {Detail}", health.Detail);
                _dialogs.ShowError(Loc["Dlg_DbUnhealthy"]);
                return;
            }

            AdminPassword = "";
            AdminConfirm = "";
            IsCompleted = true;
            Completed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "First-run setup failed");
            SetError("Generic");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
