using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SMS.Application.Academics;
using SMS.Application.Security;
using SMS.Presentation.Localization;
using SMS.Presentation.Services;
using SMS.Shared;

namespace SMS.Presentation.ViewModels;

/// <summary>Shared plumbing for the tabs: permissions, busy flag, one place that calls the service and reports errors.</summary>
public abstract partial class AcademicTabBase : LocalizedViewModel
{
    private readonly UserSession _session;
    private readonly ILogger _log;

    protected AcademicTabBase(ILocalizationService loc, IScopedExecutor exec, UserSession session, IDialogService dialogs, ILogger log) : base(loc)
    {
        Exec = exec;
        Dialogs = dialogs;
        _session = session;
        _log = log;
    }

    protected IScopedExecutor Exec { get; }
    protected IDialogService Dialogs { get; }

    public bool CanCreate => _session.Has("Academics.Create");
    public bool CanEdit => _session.Has("Academics.Edit");
    public bool CanDelete => _session.Has("Academics.Delete");
    public bool CanApprove => _session.Has("Academics.Approve");

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _infoText = "";

    /// <summary>Calls the academic service. Returns the result on success; on failure shows the error and returns null.</summary>
    protected async Task<TR?> CallAsync<TR>(Func<IAcademicStructureService, Task<TR>> operation) where TR : Result
    {
        try
        {
            IsBusy = true;
            SetError(null);
            var result = await Exec.RunAsync(sp => operation(sp.GetRequiredService<IAcademicStructureService>()));
            if (result.IsFailure)
            {
                SetError(result.ErrorCode);
                return null;
            }
            return result;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Academic structure operation failed");
            SetError("Generic");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    protected void Say(string key) => InfoText = Loc[key];

    protected bool ConfirmDelete() => Dialogs.Confirm(Loc["Msg_ConfirmDeleteTitle"], Loc["Msg_ConfirmDelete"]);

    protected static DateTime? ToDateTime(DateOnly d) => d == default ? null : d.ToDateTime(TimeOnly.MinValue);
    protected static DateOnly ToDateOnly(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : default;
}

// ====================================================================== years and terms
public sealed partial class YearsTabViewModel : AcademicTabBase
{
    public YearsTabViewModel(ILocalizationService loc, IScopedExecutor exec, UserSession session, IDialogService dialogs, ILogger<YearsTabViewModel> log)
        : base(loc, exec, session, dialogs, log) { }

    public ObservableCollection<YearDto> Years { get; } = new();
    public ObservableCollection<TermDto> Terms { get; } = new();

    [ObservableProperty] private YearDto? _selectedYear;
    [ObservableProperty] private string _yearName = "";
    [ObservableProperty] private DateTime? _yearStart;
    [ObservableProperty] private DateTime? _yearEnd;

    [ObservableProperty] private TermDto? _selectedTerm;
    [ObservableProperty] private string _termName = "";
    [ObservableProperty] private DateTime? _termStart;
    [ObservableProperty] private DateTime? _termEnd;
    [ObservableProperty] private int _termOrder = 1;

    partial void OnSelectedYearChanged(YearDto? value)
    {
        if (value is null) return;
        YearName = value.Name;
        YearStart = ToDateTime(value.StartDate);
        YearEnd = ToDateTime(value.EndDate);
        _ = LoadTermsAsync(value.Id);
    }

    partial void OnSelectedTermChanged(TermDto? value)
    {
        if (value is null) return;
        TermName = value.Name;
        TermStart = ToDateTime(value.StartDate);
        TermEnd = ToDateTime(value.EndDate);
        TermOrder = value.SortOrder;
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        var keep = SelectedYear?.Id;
        if (await CallAsync(s => s.GetYearsAsync()) is not { Value: { } years }) return;
        Years.Clear();
        foreach (var y in years) Years.Add(y);
        SelectedYear = Years.FirstOrDefault(y => y.Id == keep) ?? Years.FirstOrDefault(y => y.IsCurrent) ?? Years.FirstOrDefault();
        if (SelectedYear is null) Terms.Clear();
    }

    private async Task LoadTermsAsync(long yearId)
    {
        if (await CallAsync(s => s.GetTermsAsync(yearId)) is not { Value: { } terms }) return;
        Terms.Clear();
        foreach (var t in terms) Terms.Add(t);
        NewTerm();
    }

    [RelayCommand]
    private void NewYear()
    {
        SelectedYear = null;
        YearName = "";
        YearStart = null;
        YearEnd = null;
        Terms.Clear();
        InfoText = "";
    }

    [RelayCommand]
    private async Task SaveYearAsync()
    {
        var current = SelectedYear;
        var dto = new YearDto(current?.Id ?? 0, YearName, ToDateOnly(YearStart), ToDateOnly(YearEnd), current?.IsCurrent ?? false, current?.Version ?? 0);
        long id;
        if (current is null)
        {
            if (await CallAsync(s => s.CreateYearAsync(dto)) is not { Value: var newId }) return;
            id = newId;
        }
        else
        {
            if (await CallAsync(s => s.UpdateYearAsync(dto)) is null) return;
            id = current.Id;
        }
        Say("Msg_Saved");
        SelectedYear = null;
        await LoadAsyncSelecting(id);
    }

    private async Task LoadAsyncSelecting(long id)
    {
        if (await CallAsync(s => s.GetYearsAsync()) is not { Value: { } years }) return;
        Years.Clear();
        foreach (var y in years) Years.Add(y);
        SelectedYear = Years.FirstOrDefault(y => y.Id == id);
    }

    [RelayCommand]
    private async Task SetCurrentAsync()
    {
        if (SelectedYear is not { } year) return;
        if (await CallAsync(s => s.SetCurrentYearAsync(year.Id)) is null) return;
        Say("Msg_Saved");
        await LoadAsyncSelecting(year.Id);
    }

    [RelayCommand]
    private void NewTerm()
    {
        SelectedTerm = null;
        TermName = "";
        TermStart = null;
        TermEnd = null;
        TermOrder = Terms.Count + 1;
    }

    [RelayCommand]
    private async Task SaveTermAsync()
    {
        if (SelectedYear is not { } year) { SetError("Common.NotFound"); return; }
        var t = SelectedTerm;
        var dto = new TermDto(t?.Id ?? 0, year.Id, TermName, ToDateOnly(TermStart), ToDateOnly(TermEnd), TermOrder, t?.Version ?? 0);
        var ok = t is null ? await CallAsync(s => s.CreateTermAsync(dto)) is not null : await CallAsync(s => s.UpdateTermAsync(dto)) is not null;
        if (!ok) return;
        Say("Msg_Saved");
        await LoadTermsAsync(year.Id);
    }

    [RelayCommand]
    private async Task DeleteTermAsync()
    {
        if (SelectedTerm is not { } t || SelectedYear is not { } year || !ConfirmDelete()) return;
        if (await CallAsync(s => s.DeleteTermAsync(t.Id)) is null) return;
        Say("Msg_Deleted");
        await LoadTermsAsync(year.Id);
    }
}

// ====================================================================== stages and grades
public sealed partial class StagesGradesTabViewModel : AcademicTabBase
{
    private IReadOnlyList<GradeDto> _allGrades = Array.Empty<GradeDto>();

    public StagesGradesTabViewModel(ILocalizationService loc, IScopedExecutor exec, UserSession session, IDialogService dialogs, ILogger<StagesGradesTabViewModel> log)
        : base(loc, exec, session, dialogs, log) { }

    public ObservableCollection<StageDto> Stages { get; } = new();
    public ObservableCollection<GradeDto> Grades { get; } = new();
    public ObservableCollection<Option<long?>> NextGradeOptions { get; } = new();

    [ObservableProperty] private StageDto? _selectedStage;
    [ObservableProperty] private string _stageNameAr = "";
    [ObservableProperty] private string _stageNameEn = "";
    [ObservableProperty] private int _stageOrder = 1;
    [ObservableProperty] private bool _stageActive = true;

    [ObservableProperty] private GradeDto? _selectedGrade;
    [ObservableProperty] private string _gradeNameAr = "";
    [ObservableProperty] private string _gradeNameEn = "";
    [ObservableProperty] private int _gradeOrder = 1;
    [ObservableProperty] private bool _gradeActive = true;
    [ObservableProperty] private Option<long?>? _selectedNextGrade;

    partial void OnSelectedStageChanged(StageDto? value)
    {
        if (value is null) return;
        StageNameAr = value.NameAr;
        StageNameEn = value.NameEn;
        StageOrder = value.SortOrder;
        StageActive = value.IsActive;
        FillGrades();
    }

    partial void OnSelectedGradeChanged(GradeDto? value)
    {
        if (value is null) return;
        GradeNameAr = value.NameAr;
        GradeNameEn = value.NameEn;
        GradeOrder = value.SortOrder;
        GradeActive = value.IsActive;
        RebuildNextGradeOptions();   // the list excludes the grade being edited, so rebuild before choosing
        SelectedNextGrade = NextGradeOptions.FirstOrDefault(o => o.Value == value.NextGradeId) ?? NextGradeOptions[0];
    }

    protected override void OnLanguageChanged(object? sender, EventArgs e)
    {
        base.OnLanguageChanged(sender, e);
        RebuildNextGradeOptions();
    }

    private void RebuildNextGradeOptions()
    {
        var keep = SelectedNextGrade?.Value;
        NextGradeOptions.Clear();
        NextGradeOptions.Add(new Option<long?>(null, Loc["F_FinalGrade"]));
        foreach (var g in _allGrades.Where(g => g.Id != SelectedGrade?.Id)) NextGradeOptions.Add(new Option<long?>(g.Id, g.NameAr));
        SelectedNextGrade = NextGradeOptions.FirstOrDefault(o => o.Value == keep) ?? NextGradeOptions[0];
    }

    private void FillGrades()
    {
        Grades.Clear();
        foreach (var g in _allGrades.Where(g => g.StageId == SelectedStage?.Id)) Grades.Add(g);
        NewGrade();
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        var stageId = SelectedStage?.Id;
        if (await CallAsync(s => s.GetStagesAsync()) is not { Value: { } stages }) return;
        if (await CallAsync(s => s.GetGradesAsync(null)) is not { Value: { } grades }) return;
        _allGrades = grades;
        Stages.Clear();
        foreach (var s in stages) Stages.Add(s);
        SelectedStage = Stages.FirstOrDefault(s => s.Id == stageId) ?? Stages.FirstOrDefault();
        if (SelectedStage is null) { Grades.Clear(); RebuildNextGradeOptions(); }
    }

    [RelayCommand]
    private void NewStage()
    {
        SelectedStage = null;
        StageNameAr = "";
        StageNameEn = "";
        StageOrder = Stages.Count + 1;
        StageActive = true;
        Grades.Clear();
    }

    [RelayCommand]
    private async Task SaveStageAsync()
    {
        var cur = SelectedStage;
        var dto = new StageDto(cur?.Id ?? 0, StageNameAr, StageNameEn, StageOrder, StageActive, cur?.Version ?? 0);
        var ok = cur is null ? await CallAsync(s => s.CreateStageAsync(dto)) is not null : await CallAsync(s => s.UpdateStageAsync(dto)) is not null;
        if (!ok) return;
        Say("Msg_Saved");
        SelectedStage = null;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteStageAsync()
    {
        if (SelectedStage is not { } st || !ConfirmDelete()) return;
        if (await CallAsync(s => s.DeleteStageAsync(st.Id)) is null) return;
        Say("Msg_Deleted");
        SelectedStage = null;
        await LoadAsync();
    }

    [RelayCommand]
    private void NewGrade()
    {
        SelectedGrade = null;
        GradeNameAr = "";
        GradeNameEn = "";
        GradeOrder = Grades.Count + 1;
        GradeActive = true;
        RebuildNextGradeOptions();
        SelectedNextGrade = NextGradeOptions[0];
    }

    [RelayCommand]
    private async Task SaveGradeAsync()
    {
        if (SelectedStage is not { } stage) { SetError("Common.NotFound"); return; }
        var cur = SelectedGrade;
        var dto = new GradeDto(cur?.Id ?? 0, stage.Id, GradeNameAr, GradeNameEn, GradeOrder, SelectedNextGrade?.Value, GradeActive, cur?.Version ?? 0);
        var ok = cur is null ? await CallAsync(s => s.CreateGradeAsync(dto)) is not null : await CallAsync(s => s.UpdateGradeAsync(dto)) is not null;
        if (!ok) return;
        Say("Msg_Saved");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteGradeAsync()
    {
        if (SelectedGrade is not { } g || !ConfirmDelete()) return;
        if (await CallAsync(s => s.DeleteGradeAsync(g.Id)) is null) return;
        Say("Msg_Deleted");
        await LoadAsync();
    }
}

// ====================================================================== classes
public sealed partial class ClassesTabViewModel : AcademicTabBase
{
    public ClassesTabViewModel(ILocalizationService loc, IScopedExecutor exec, UserSession session, IDialogService dialogs, ILogger<ClassesTabViewModel> log)
        : base(loc, exec, session, dialogs, log) { }

    public ObservableCollection<Option<long>> YearOptions { get; } = new();
    public ObservableCollection<Option<long>> GradeOptions { get; } = new();
    public ObservableCollection<ClassDto> Classes { get; } = new();

    [ObservableProperty] private Option<long>? _selectedYear;
    [ObservableProperty] private Option<long>? _copySourceYear;
    [ObservableProperty] private ClassDto? _selectedClass;
    [ObservableProperty] private Option<long>? _selectedGrade;
    [ObservableProperty] private string _className = "";
    [ObservableProperty] private int? _capacity;

    partial void OnSelectedYearChanged(Option<long>? value) { if (value is not null) _ = LoadClassesAsync(); }

    partial void OnSelectedClassChanged(ClassDto? value)
    {
        if (value is null) return;
        ClassName = value.Name;
        Capacity = value.Capacity;
        SelectedGrade = GradeOptions.FirstOrDefault(o => o.Value == value.GradeId);
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (await CallAsync(s => s.GetYearsAsync()) is not { Value: { } years }) return;
        if (await CallAsync(s => s.GetGradesAsync(null)) is not { Value: { } grades }) return;
        var keep = SelectedYear?.Value;
        YearOptions.Clear();
        foreach (var y in years) YearOptions.Add(new Option<long>(y.Id, y.IsCurrent ? $"{y.Name} ({Loc["F_Current"]})" : y.Name));
        GradeOptions.Clear();
        foreach (var g in grades) GradeOptions.Add(new Option<long>(g.Id, g.NameAr));
        var current = years.FirstOrDefault(y => y.IsCurrent)?.Id;
        SelectedYear = YearOptions.FirstOrDefault(o => o.Value == keep) ?? YearOptions.FirstOrDefault(o => o.Value == current) ?? YearOptions.FirstOrDefault();
        CopySourceYear = YearOptions.FirstOrDefault(o => o.Value != SelectedYear?.Value);
        if (SelectedYear is null) Classes.Clear();
    }

    private async Task LoadClassesAsync()
    {
        if (SelectedYear is not { } year) return;
        if (await CallAsync(s => s.GetClassesAsync(year.Value, null)) is not { Value: { } list }) return;
        Classes.Clear();
        foreach (var c in list) Classes.Add(c);
        NewClass();
    }

    [RelayCommand]
    private void NewClass()
    {
        SelectedClass = null;
        ClassName = "";
        Capacity = null;
        SelectedGrade = GradeOptions.FirstOrDefault();
    }

    [RelayCommand]
    private async Task SaveClassAsync()
    {
        if (SelectedYear is not { } year) { SetError("Common.NotFound"); return; }
        if (SelectedGrade is not { } grade) { SetError("Common.NotFound"); return; }
        var cur = SelectedClass;
        // Classroom and homeroom teacher are kept as they are; they are managed elsewhere.
        var dto = new ClassDto(cur?.Id ?? 0, year.Value, grade.Value, "", "", ClassName, cur?.ClassroomId, Capacity, cur?.HomeroomTeacherId, 0, cur?.Version ?? 0);
        var ok = cur is null ? await CallAsync(s => s.CreateClassAsync(dto)) is not null : await CallAsync(s => s.UpdateClassAsync(dto)) is not null;
        if (!ok) return;
        Say("Msg_Saved");
        await LoadClassesAsync();
    }

    [RelayCommand]
    private async Task DeleteClassAsync()
    {
        if (SelectedClass is not { } c || !ConfirmDelete()) return;
        if (await CallAsync(s => s.DeleteClassAsync(c.Id)) is null) return;
        Say("Msg_Deleted");
        await LoadClassesAsync();
    }

    [RelayCommand]
    private async Task CopyClassesAsync()
    {
        if (SelectedYear is not { } to || CopySourceYear is not { } from) { SetError("Common.NotFound"); return; }
        if (await CallAsync(s => s.CopyClassesAsync(from.Value, to.Value)) is not { Value: var count }) return;
        InfoText = $"{Loc["Msg_Copied"]} {count}";
        await LoadClassesAsync();
    }
}

// ====================================================================== subjects
public sealed partial class GradeSubjectRow : ObservableObject
{
    public GradeSubjectRow(long subjectId, string name) { SubjectId = subjectId; Name = name; }
    public long SubjectId { get; }
    public string Name { get; }
    [ObservableProperty] private bool _included;
    [ObservableProperty] private int _periods;
    [ObservableProperty] private bool _compulsory = true;
}

public sealed partial class SubjectsTabViewModel : AcademicTabBase
{
    private IReadOnlyList<SubjectDto> _subjects = Array.Empty<SubjectDto>();

    public SubjectsTabViewModel(ILocalizationService loc, IScopedExecutor exec, UserSession session, IDialogService dialogs, ILogger<SubjectsTabViewModel> log)
        : base(loc, exec, session, dialogs, log) { }

    public ObservableCollection<SubjectDto> Subjects { get; } = new();
    public ObservableCollection<Option<long>> GradeOptions { get; } = new();
    public ObservableCollection<GradeSubjectRow> GradeRows { get; } = new();

    [ObservableProperty] private SubjectDto? _selectedSubject;
    [ObservableProperty] private string _code = "";
    [ObservableProperty] private string _nameAr = "";
    [ObservableProperty] private string _nameEn = "";
    [ObservableProperty] private bool _active = true;
    [ObservableProperty] private Option<long>? _selectedGrade;

    partial void OnSelectedSubjectChanged(SubjectDto? value)
    {
        if (value is null) return;
        Code = value.Code;
        NameAr = value.NameAr;
        NameEn = value.NameEn;
        Active = value.IsActive;
    }

    partial void OnSelectedGradeChanged(Option<long>? value) { if (value is not null) _ = LoadGradeRowsAsync(value.Value); }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (await CallAsync(s => s.GetSubjectsAsync()) is not { Value: { } subjects }) return;
        if (await CallAsync(s => s.GetGradesAsync(null)) is not { Value: { } grades }) return;
        _subjects = subjects;
        Subjects.Clear();
        foreach (var s in subjects) Subjects.Add(s);
        var keep = SelectedGrade?.Value;
        GradeOptions.Clear();
        foreach (var g in grades) GradeOptions.Add(new Option<long>(g.Id, g.NameAr));
        SelectedGrade = GradeOptions.FirstOrDefault(o => o.Value == keep) ?? GradeOptions.FirstOrDefault();
        NewSubject();
    }

    private async Task LoadGradeRowsAsync(long gradeId)
    {
        if (await CallAsync(s => s.GetGradeSubjectsAsync(gradeId)) is not { Value: { } existing }) return;
        GradeRows.Clear();
        foreach (var subject in _subjects.Where(s => s.IsActive || existing.Any(e => e.SubjectId == s.Id)))
        {
            var row = new GradeSubjectRow(subject.Id, subject.NameAr);
            if (existing.FirstOrDefault(e => e.SubjectId == subject.Id) is { } e)
            {
                row.Included = true;
                row.Periods = e.WeeklyPeriods;
                row.Compulsory = e.IsCompulsory;
            }
            GradeRows.Add(row);
        }
    }

    [RelayCommand]
    private void NewSubject()
    {
        SelectedSubject = null;
        Code = "";
        NameAr = "";
        NameEn = "";
        Active = true;
    }

    [RelayCommand]
    private async Task SaveSubjectAsync()
    {
        var cur = SelectedSubject;
        var dto = new SubjectDto(cur?.Id ?? 0, Code, NameAr, NameEn, Active, cur?.Version ?? 0);
        var ok = cur is null ? await CallAsync(s => s.CreateSubjectAsync(dto)) is not null : await CallAsync(s => s.UpdateSubjectAsync(dto)) is not null;
        if (!ok) return;
        Say("Msg_Saved");
        SelectedSubject = null;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteSubjectAsync()
    {
        if (SelectedSubject is not { } sub || !ConfirmDelete()) return;
        if (await CallAsync(s => s.DeleteSubjectAsync(sub.Id)) is null) return;
        Say("Msg_Deleted");
        SelectedSubject = null;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SaveGradeSubjectsAsync()
    {
        if (SelectedGrade is not { } grade) { SetError("Common.NotFound"); return; }
        var list = GradeRows.Where(r => r.Included).Select(r => new GradeSubjectDto(r.SubjectId, "", "", r.Periods, r.Compulsory)).ToList();
        if (await CallAsync(s => s.SetGradeSubjectsAsync(grade.Value, list)) is null) return;
        Say("Msg_Saved");
        await LoadGradeRowsAsync(grade.Value);
    }
}

/// <summary>The page: four independent tabs.</summary>
public sealed class AcademicStructureViewModel : LocalizedViewModel
{
    public AcademicStructureViewModel(ILocalizationService loc, YearsTabViewModel years, StagesGradesTabViewModel stages,
        ClassesTabViewModel classes, SubjectsTabViewModel subjects) : base(loc)
    {
        Years = years;
        Stages = stages;
        Classes = classes;
        Subjects = subjects;
    }

    public YearsTabViewModel Years { get; }
    public StagesGradesTabViewModel Stages { get; }
    public ClassesTabViewModel Classes { get; }
    public SubjectsTabViewModel Subjects { get; }
}
