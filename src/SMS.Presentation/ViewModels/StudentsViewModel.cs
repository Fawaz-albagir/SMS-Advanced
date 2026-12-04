using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SMS.Application.Academics;
using SMS.Application.Security;
using SMS.Application.Students;
using SMS.Domain.Students;
using SMS.Presentation.Localization;
using SMS.Presentation.Services;
using SMS.Presentation.Views;

namespace SMS.Presentation.ViewModels;

/// <summary>A grid row: the list item plus text already localized for display.</summary>
public sealed record StudentRow(StudentListItem Item, string GenderText, string StatusText, string DobText)
{
    public string Number => Item.StudentNumber;
    public string Name => Item.FullNameAr;
    public string ClassName => Item.ClassName ?? "";
    public string Guardian => Item.PrimaryGuardianName ?? "";
    public string Phone => Item.PrimaryGuardianPhone ?? "";
}

public sealed partial class StudentsViewModel : LocalizedViewModel
{
    private const int PageSize = 25;
    private readonly IScopedExecutor _exec;
    private readonly UserSession _session;
    private readonly IDialogService _dialogs;
    private readonly ILogger<StudentsViewModel> _log;
    private IReadOnlyList<StudentListItem> _items = Array.Empty<StudentListItem>();
    private IReadOnlyList<ClassDto> _classes = Array.Empty<ClassDto>();
    private bool _loadingFilters;

    public StudentsViewModel(ILocalizationService loc, IScopedExecutor exec, UserSession session, IDialogService dialogs, ILogger<StudentsViewModel> log)
        : base(loc)
    {
        _exec = exec;
        _session = session;
        _dialogs = dialogs;
        _log = log;
        RebuildOptions();
    }

    public ObservableCollection<StudentRow> Rows { get; } = new();
    public ObservableCollection<Option<StudentStatus?>> StatusOptions { get; } = new();
    public ObservableCollection<Option<long?>> ClassOptions { get; } = new();

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _includeArchived;
    [ObservableProperty] private Option<StudentStatus?>? _selectedStatus;
    [ObservableProperty] private Option<long?>? _selectedClass;
    [ObservableProperty] private StudentRow? _selectedRow;
    [ObservableProperty] private int _page = 1;
    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private int _totalPages = 1;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _infoText = "";

    public bool CanCreate => _session.Has("Students.Create");
    public bool CanEdit => _session.Has("Students.Edit");
    public bool CanExport => _session.Has("Students.Export");
    public bool HasRows => Rows.Count > 0;
    public string PageText => $"{Loc["Stu_Page"]} {Page} / {Math.Max(1, TotalPages)}   |   {Loc["Stu_Total"]}: {TotalCount}";

    partial void OnSelectedStatusChanged(Option<StudentStatus?>? value) { if (!_loadingFilters) _ = SearchAsync(); }
    partial void OnSelectedClassChanged(Option<long?>? value) { if (!_loadingFilters) _ = SearchAsync(); }
    partial void OnIncludeArchivedChanged(bool value) { if (!_loadingFilters) _ = SearchAsync(); }
    partial void OnPageChanged(int value) => OnPropertyChanged(nameof(PageText));
    partial void OnTotalCountChanged(int value) => OnPropertyChanged(nameof(PageText));
    partial void OnTotalPagesChanged(int value) => OnPropertyChanged(nameof(PageText));

    private void RebuildOptions()
    {
        _loadingFilters = true;
        var status = SelectedStatus?.Value;
        var cls = SelectedClass?.Value;

        StatusOptions.Clear();
        StatusOptions.Add(new Option<StudentStatus?>(null, Loc["Stu_AllStatuses"]));
        foreach (var s in Enum.GetValues<StudentStatus>())
            StatusOptions.Add(new Option<StudentStatus?>(s, Loc["Stu_Status_" + s]));
        SelectedStatus = StatusOptions.First(o => o.Value == status);

        ClassOptions.Clear();
        ClassOptions.Add(new Option<long?>(null, Loc["Stu_AllClasses"]));
        foreach (var c in _classes) ClassOptions.Add(new Option<long?>(c.Id, $"{c.GradeNameAr} - {c.Name}"));
        SelectedClass = ClassOptions.FirstOrDefault(o => o.Value == cls) ?? ClassOptions[0];
        _loadingFilters = false;
    }

    private StudentRow ToRow(StudentListItem i) =>
        new(i, Loc["Gender_" + i.Gender], Loc["Stu_Status_" + i.Status], i.DateOfBirth.ToString("yyyy-MM-dd"));

    private void Repopulate()
    {
        Rows.Clear();
        foreach (var i in _items) Rows.Add(ToRow(i));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(PageText));
    }

    protected override void OnLanguageChanged(object? sender, EventArgs e)
    {
        base.OnLanguageChanged(sender, e);
        RebuildOptions();
        Repopulate();
    }

    private StudentQuery BuildQuery(int page) => new(
        Text: SearchText, Status: SelectedStatus?.Value, ClassId: SelectedClass?.Value,
        IncludeArchived: IncludeArchived, Page: page, PageSize: PageSize);

    [RelayCommand]
    private async Task LoadAsync()
    {
        try
        {
            // The class filter lists the classes of the current academic year (needs Academics.View; otherwise it stays empty).
            var years = await _exec.RunAsync(sp => sp.GetRequiredService<IAcademicStructureService>().GetYearsAsync());
            if (years.IsSuccess && years.Value!.FirstOrDefault(y => y.IsCurrent) is { } current)
            {
                var classes = await _exec.RunAsync(sp => sp.GetRequiredService<IAcademicStructureService>().GetClassesAsync(current.Id));
                if (classes.IsSuccess) _classes = classes.Value!;
            }
            RebuildOptions();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not load class filter");
        }
        await SearchAsync();
    }

    [RelayCommand]
    private async Task SearchAsync() => await LoadPageAsync(1);

    private async Task LoadPageAsync(int page)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            SetError(null);
            var query = BuildQuery(page);
            var result = await _exec.RunAsync(sp => sp.GetRequiredService<IStudentService>().SearchAsync(query));
            if (result.IsFailure)
            {
                SetError(result.ErrorCode);
                return;
            }
            var paged = result.Value!;
            _items = paged.Items;
            Page = paged.Page;
            TotalCount = paged.TotalCount;
            TotalPages = Math.Max(1, paged.TotalPages);
            Repopulate();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Student search failed");
            SetError("Generic");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand] private async Task PreviousPageAsync() { if (Page > 1) await LoadPageAsync(Page - 1); }
    [RelayCommand] private async Task NextPageAsync() { if (Page < TotalPages) await LoadPageAsync(Page + 1); }

    [RelayCommand]
    private async Task NewStudentAsync()
    {
        if (_dialogs.ShowWindow<StudentFormWindow>() == true) await LoadPageAsync(Page);
    }

    [RelayCommand]
    private async Task EditStudentAsync()
    {
        if (SelectedRow is not { } row) return;
        if (_dialogs.ShowWindow<StudentFormWindow>(w => ((StudentFormViewModel)w.DataContext).StudentId = row.Item.Id) == true) await LoadPageAsync(Page);
    }

    [RelayCommand]
    private async Task ChangeStatusAsync()
    {
        if (SelectedRow is not { } row) return;
        var item = row.Item;
        if (_dialogs.ShowWindow<StatusChangeWindow>(w => ((StatusChangeViewModel)w.DataContext).Initialize(item)) == true) await LoadPageAsync(Page);
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        try
        {
            SetError(null);
            var query = BuildQuery(1);
            var result = await _exec.RunAsync(sp => sp.GetRequiredService<IStudentService>().ExportCsvAsync(query));
            if (result.IsFailure) { SetError(result.ErrorCode); return; }
            _dialogs.ShowInfo($"{Loc["Stu_ExportDone"]}\n{result.Value}");
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Student export failed");
            SetError("Generic");
        }
    }
}
