using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SMS.Application.Students;
using SMS.Domain.Students;
using SMS.Presentation.Localization;
using SMS.Presentation.Services;

namespace SMS.Presentation.ViewModels;

public sealed partial class StatusChangeViewModel : LocalizedViewModel
{
    private readonly IScopedExecutor _exec;
    private readonly ILogger<StatusChangeViewModel> _log;
    private long _studentId;

    public StatusChangeViewModel(ILocalizationService loc, IScopedExecutor exec, ILogger<StatusChangeViewModel> log) : base(loc)
    {
        _exec = exec;
        _log = log;
    }

    public event EventHandler<bool>? RequestClose;

    public ObservableCollection<Option<StudentStatus>> StatusOptions { get; } = new();
    [ObservableProperty] private string _studentName = "";
    [ObservableProperty] private string _currentStatusText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOtherSchool))]
    private Option<StudentStatus>? _selectedStatus;
    [ObservableProperty] private DateTime? _date = DateTime.Today;
    [ObservableProperty] private string _reason = "";
    [ObservableProperty] private string _otherSchool = "";
    [ObservableProperty] private bool _isBusy;

    public bool HasOptions => StatusOptions.Count > 0;
    public bool ShowOtherSchool => SelectedStatus?.Value == StudentStatus.TransferredOut;

    /// <summary>Lists only the status changes the rules allow from the student's current status.</summary>
    public void Initialize(StudentListItem student)
    {
        _studentId = student.Id;
        StudentName = $"{student.StudentNumber} - {student.FullNameAr}";
        CurrentStatusText = Loc["Stu_Status_" + student.Status];
        StatusOptions.Clear();
        foreach (var s in Enum.GetValues<StudentStatus>().Where(s => StudentStatusRules.CanTransition(student.Status, s)))
            StatusOptions.Add(new Option<StudentStatus>(s, Loc["Stu_Status_" + s]));
        SelectedStatus = StatusOptions.FirstOrDefault();
        OnPropertyChanged(nameof(HasOptions));
    }

    private bool CanApply() => !IsBusy && SelectedStatus is not null;
    partial void OnSelectedStatusChanged(Option<StudentStatus>? value) => ApplyCommand.NotifyCanExecuteChanged();
    partial void OnIsBusyChanged(bool value) => ApplyCommand.NotifyCanExecuteChanged();

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (SelectedStatus is null) return;
        IsBusy = true;
        try
        {
            SetError(null);
            var change = new StatusChange(SelectedStatus.Value, Date is { } d ? DateOnly.FromDateTime(d) : default, Reason, OtherSchool);
            var id = _studentId;
            var result = await _exec.RunAsync(sp => sp.GetRequiredService<IStudentService>().ChangeStatusAsync(id, change));
            if (result.IsFailure) { SetError(result.ErrorCode); return; }
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Status change failed");
            SetError("Generic");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand] private void Cancel() => RequestClose?.Invoke(this, false);
}
