using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SMS.Application.Academics;
using SMS.Application.Common;
using SMS.Application.Students;
using SMS.Domain.Common;
using SMS.Domain.Students;
using SMS.Presentation.Localization;
using SMS.Presentation.Services;

namespace SMS.Presentation.ViewModels;

/// <summary>Registers a new student (StudentId = 0) or edits an existing one. The window sets StudentId before it is shown.</summary>
public sealed partial class StudentFormViewModel : LocalizedViewModel
{
    private readonly IScopedExecutor _exec;
    private readonly IDialogService _dialogs;
    private readonly ILogger<StudentFormViewModel> _log;
    private StudentDto? _loaded;

    public StudentFormViewModel(ILocalizationService loc, IScopedExecutor exec, IDialogService dialogs, ILogger<StudentFormViewModel> log) : base(loc)
    {
        _exec = exec;
        _dialogs = dialogs;
        _log = log;
        RebuildOptions();
    }

    public long StudentId { get; set; }
    public bool IsNew => StudentId == 0;
    public bool IsEdit => StudentId != 0;
    public event EventHandler<bool>? RequestClose;

    public ObservableCollection<Option<Gender>> GenderOptions { get; } = new();
    public ObservableCollection<Option<GuardianRelationship>> RelationOptions { get; } = new();
    public ObservableCollection<Option<long?>> ClassOptions { get; } = new();
    public ObservableCollection<GuardianDto> GuardianResults { get; } = new();

    [ObservableProperty] private string _studentNumber = "";
    [ObservableProperty] private string _fullNameAr = "";
    [ObservableProperty] private string _fullNameEn = "";
    [ObservableProperty] private Option<Gender>? _selectedGender;
    [ObservableProperty] private DateTime? _dateOfBirth;
    [ObservableProperty] private string _placeOfBirth = "";
    [ObservableProperty] private string _nationality = "";
    [ObservableProperty] private string _nationalId = "";
    [ObservableProperty] private string _phone = "";
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private DateTime? _admissionDate = DateTime.Today;
    [ObservableProperty] private Option<long?>? _selectedClass;
    [ObservableProperty] private string? _photoPath;

    // Guardian section (registration only; more guardians are managed from the student's profile).
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowNewGuardian), nameof(ShowExistingGuardian))] private bool _useExistingGuardian;
    [ObservableProperty] private string _guardianName = "";
    [ObservableProperty] private string _guardianPhone = "";
    [ObservableProperty] private Option<GuardianRelationship>? _selectedRelation;
    [ObservableProperty] private string _guardianSearch = "";
    [ObservableProperty] private GuardianDto? _selectedGuardian;

    [ObservableProperty] private bool _isBusy;

    public bool ShowGuardianSection => IsNew;
    public bool ShowNewGuardian => IsNew && !UseExistingGuardian;
    public bool ShowExistingGuardian => IsNew && UseExistingGuardian;
    public bool ShowClassPicker => IsNew;
    public bool HasPhoto => PhotoPath is not null;
    public string WindowTitle => IsNew ? Loc["SF_NewTitle"] : Loc["SF_EditTitle"];

    private void RebuildOptions()
    {
        var gender = SelectedGender?.Value ?? Gender.Male;
        var relation = SelectedRelation?.Value ?? GuardianRelationship.Father;
        var cls = SelectedClass?.Value;

        GenderOptions.Clear();
        foreach (var g in Enum.GetValues<Gender>()) GenderOptions.Add(new Option<Gender>(g, Loc["Gender_" + g]));
        SelectedGender = GenderOptions.First(o => o.Value == gender);

        RelationOptions.Clear();
        foreach (var r in Enum.GetValues<GuardianRelationship>()) RelationOptions.Add(new Option<GuardianRelationship>(r, Loc["Rel_" + r]));
        SelectedRelation = RelationOptions.First(o => o.Value == relation);

        var classes = ClassOptions.Skip(1).ToList();
        ClassOptions.Clear();
        ClassOptions.Add(new Option<long?>(null, Loc["SF_NoClass"]));
        foreach (var c in classes) ClassOptions.Add(c);
        SelectedClass = ClassOptions.FirstOrDefault(o => o.Value == cls) ?? ClassOptions[0];
        OnPropertyChanged(nameof(WindowTitle));
    }

    protected override void OnLanguageChanged(object? sender, EventArgs e)
    {
        base.OnLanguageChanged(sender, e);
        RebuildOptions();
    }

    [RelayCommand]
    private async Task InitializeAsync()
    {
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(IsEdit));
        OnPropertyChanged(nameof(ShowGuardianSection));
        OnPropertyChanged(nameof(ShowNewGuardian));
        OnPropertyChanged(nameof(ShowClassPicker));
        OnPropertyChanged(nameof(WindowTitle));
        try
        {
            if (IsNew)
            {
                var years = await _exec.RunAsync(sp => sp.GetRequiredService<IAcademicStructureService>().GetYearsAsync());
                if (years.IsSuccess && years.Value!.FirstOrDefault(y => y.IsCurrent) is { } year)
                {
                    var classes = await _exec.RunAsync(sp => sp.GetRequiredService<IAcademicStructureService>().GetClassesAsync(year.Id));
                    if (classes.IsSuccess)
                        foreach (var c in classes.Value!) ClassOptions.Add(new Option<long?>(c.Id, $"{c.GradeNameAr} - {c.Name}"));
                }
                return;
            }

            var id = StudentId;
            var detail = await _exec.RunAsync(sp => sp.GetRequiredService<IStudentService>().GetAsync(id));
            if (detail.IsFailure) { SetError(detail.ErrorCode); return; }
            var s = detail.Value!.Student;
            _loaded = s;
            StudentNumber = s.StudentNumber;
            FullNameAr = s.FullNameAr;
            FullNameEn = s.FullNameEn ?? "";
            SelectedGender = GenderOptions.First(o => o.Value == s.Gender);
            DateOfBirth = s.DateOfBirth.ToDateTime(TimeOnly.MinValue);
            PlaceOfBirth = s.PlaceOfBirth ?? "";
            Nationality = s.Nationality ?? "";
            NationalId = s.NationalId ?? "";
            Phone = s.Phone ?? "";
            Address = s.Address ?? "";
            AdmissionDate = s.AdmissionDate.ToDateTime(TimeOnly.MinValue);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Student form could not load");
            SetError("Generic");
        }
    }

    [RelayCommand]
    private void ChoosePhoto()
    {
        if (_dialogs.PickImage() is { } path)
        {
            PhotoPath = path;
            OnPropertyChanged(nameof(HasPhoto));
        }
    }

    [RelayCommand]
    private async Task FindGuardianAsync()
    {
        var text = GuardianSearch;
        var result = await _exec.RunAsync(sp => sp.GetRequiredService<IGuardianService>().SearchAsync(text, 1, 20));
        GuardianResults.Clear();
        if (result.IsFailure) { SetError(result.ErrorCode); return; }
        foreach (var g in result.Value!.Items) GuardianResults.Add(g);
    }

    private StudentDto BuildDto() => new(
        StudentId, StudentNumber, FullNameAr, FullNameEn, SelectedGender?.Value ?? Gender.Male,
        DateOfBirth is { } d ? DateOnly.FromDateTime(d) : default, PlaceOfBirth, Nationality, NationalId, Address, Phone,
        _loaded?.Email, _loaded?.BloodType, _loaded?.MedicalNotes, _loaded?.PreviousSchool,
        AdmissionDate is { } a ? DateOnly.FromDateTime(a) : default, _loaded?.PhotoPath,
        _loaded?.Status ?? StudentStatus.Active, _loaded?.StatusChangedOn, _loaded?.StatusReason, _loaded?.Version ?? 0);

    private bool CanSave() => !IsBusy;
    partial void OnIsBusyChanged(bool value) => SaveCommand.NotifyCanExecuteChanged();

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        IsBusy = true;
        try
        {
            SetError(null);
            var dto = BuildDto();
            if (dto.DateOfBirth == default) { SetError(ErrorCodes.StudentDobInvalid); return; }
            if (dto.AdmissionDate == default) { SetError(ErrorCodes.StudentDobInvalid); return; }

            long studentId = StudentId;
            if (IsNew)
            {
                if (!BuildGuardianInput(out var link, out var linkError)) { SetError(linkError); return; }
                var classId = SelectedClass?.Value;
                var request = new RegisterStudentRequest(dto, new[] { link! }, classId, classId is null ? null : DateOnly.FromDateTime(DateTime.Today));
                var result = await _exec.RunAsync(sp => sp.GetRequiredService<IStudentService>().RegisterAsync(request));

                if (result.IsFailure && result.ErrorCode == ErrorCodes.StudentPossibleDuplicate)
                {
                    // Same name and birth date already exist: let the operator decide.
                    if (!_dialogs.Confirm(Loc["SF_ConfirmDupTitle"], Loc.Error(result.ErrorCode))) return;
                    result = await _exec.RunAsync(sp => sp.GetRequiredService<IStudentService>().RegisterAsync(request with { AllowPossibleDuplicate = true }));
                }
                if (result.IsFailure) { SetError(result.ErrorCode); return; }
                studentId = result.Value!.StudentId;
            }
            else
            {
                var result = await _exec.RunAsync(sp => sp.GetRequiredService<IStudentService>().UpdateAsync(dto));
                if (result.IsFailure) { SetError(result.ErrorCode); return; }
            }

            if (PhotoPath is { } photo)
            {
                var photoResult = await _exec.RunAsync(sp => sp.GetRequiredService<IStudentService>().SetPhotoAsync(studentId, photo));
                if (photoResult.IsFailure)
                {
                    // The student is already saved; tell the user the photo failed and keep the window open for another try.
                    StudentId = studentId;
                    SetError(photoResult.ErrorCode);
                    PhotoPath = null;
                    OnPropertyChanged(nameof(HasPhoto));
                    _loaded = (await _exec.RunAsync(sp => sp.GetRequiredService<IStudentService>().GetAsync(studentId))).Value?.Student;
                    return;
                }
            }
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Saving student failed");
            SetError("Generic");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool BuildGuardianInput(out GuardianLinkInput? link, out string? error)
    {
        link = null;
        error = null;
        var relation = SelectedRelation?.Value ?? GuardianRelationship.Father;
        if (UseExistingGuardian)
        {
            if (SelectedGuardian is null) { error = ErrorCodes.GuardianNameRequired; return false; }
            link = new GuardianLinkInput(SelectedGuardian.Id, null, relation, null, true, true, true);
        }
        else
        {
            var g = new GuardianDto(0, GuardianName, null, null, GuardianPhone, null, null, null, null, 0);
            link = new GuardianLinkInput(null, g, relation, null, true, true, true);
        }
        return true;
    }

    [RelayCommand] private void Cancel() => RequestClose?.Invoke(this, false);
}
