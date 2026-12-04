using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SMS.Application.Abstractions;
using SMS.Application.Navigation;
using SMS.Application.Security;
using SMS.Presentation.Localization;
using SMS.Presentation.Services;

namespace SMS.Presentation.ViewModels;

/// <summary>One sidebar entry. It exists only when the user may see the page AND a page is registered for it (no dead links).</summary>
public sealed partial class NavItem : ObservableObject
{
    private readonly ILocalizationService _loc;
    private readonly NavEntry _entry;
    private readonly NavGroupDef _group;

    public NavItem(ILocalizationService loc, NavEntry entry, NavGroupDef group, Func<ObservableObject>? pageFactory)
    {
        _loc = loc;
        _entry = entry;
        _group = group;
        PageFactory = pageFactory;
    }

    public string Id => _entry.Id;
    public string RequiredPermission => _entry.PermissionCode;
    /// <summary>Creates the page view model. Null for Home, which is the built-in start page.</summary>
    public Func<ObservableObject>? PageFactory { get; }
    public string Title => _loc[_entry.TitleKey];
    public string GroupTitle => _loc[_group.TitleKey];

    [ObservableProperty] private bool _isSelected;

    public void Refresh()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(GroupTitle));
    }
}

/// <summary>A collapsible group of sidebar entries.</summary>
public sealed partial class NavSectionViewModel : ObservableObject
{
    private readonly ILocalizationService _loc;
    private readonly NavGroupDef _group;

    public NavSectionViewModel(ILocalizationService loc, NavGroupDef group, IReadOnlyList<NavItem> items)
    {
        _loc = loc;
        _group = group;
        Items = items;
    }

    public string Title => _loc[_group.TitleKey];
    public IReadOnlyList<NavItem> Items { get; }

    [ObservableProperty] private bool _isExpanded = true;

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;

    public void Refresh() => OnPropertyChanged(nameof(Title));
}

public sealed partial class MainViewModel : LocalizedViewModel
{
    private readonly IScopedExecutor _exec;
    private readonly UserSession _session;
    private readonly IAppPaths _paths;
    private readonly ILogger<MainViewModel> _log;
    private readonly List<NavItem> _items = new();

    public MainViewModel(ILocalizationService loc, IScopedExecutor exec, UserSession session, IAppPaths paths, ILogger<MainViewModel> log, IServiceProvider services)
        : base(loc)
    {
        _exec = exec;
        _session = session;
        _paths = paths;
        _log = log;

        // The registry of pages that really exist. Adding a module = adding one line here (its entry, group and permission are in NavigationCatalog).
        var pages = new Dictionary<string, Func<ObservableObject>?>
        {
            [NavIds.Home] = null,
            [NavIds.Students] = () => services.GetRequiredService<StudentsViewModel>(),
            [NavIds.AcademicStructure] = () => services.GetRequiredService<AcademicStructureViewModel>()
        };

        foreach (var section in NavigationCatalog.Build(session.Has, pages.Keys.ToHashSet()))
        {
            var items = section.Entries.Select(e => new NavItem(loc, e, section.Group, pages[e.Id])).ToList();
            _items.AddRange(items);
            Sections.Add(new NavSectionViewModel(loc, section.Group, items));
        }

        CurrentItem = _items.FirstOrDefault(i => i.Id == NavIds.Home);
        if (CurrentItem is not null) CurrentItem.IsSelected = true;
    }

    public ObservableCollection<NavSectionViewModel> Sections { get; } = new();

    [ObservableProperty] private string _schoolName = "";
    [ObservableProperty] private string _academicYear = "";
    [ObservableProperty] private string _databaseStatus = "";
    [ObservableProperty] private ImageSource? _logo;

    public string UserFullName => _session.User?.FullName ?? "";
    public string DataFolder => _paths.Root;
    public string ModeText => _paths.IsPortable ? Loc["Main_ModePortable"] : Loc["Main_ModeInstalled"];
    public TimeSpan SessionTimeout { get; private set; } = TimeSpan.FromMinutes(30);

    public event EventHandler? SignOutRequested;

    // ---- shell state
    /// <summary>The module page being shown, or null for the Home page.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHomeVisible), nameof(IsPageVisible))]
    private ObservableObject? _currentPage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageTitle), nameof(ShowBreadcrumb), nameof(BreadcrumbGroup))]
    private NavItem? _currentItem;

    [ObservableProperty] private bool _isSidebarVisible = true;
    [ObservableProperty] private string _globalSearchText = "";

    public bool IsHomeVisible => CurrentPage is null;
    public bool IsPageVisible => CurrentPage is not null;
    public string PageTitle => CurrentItem?.Title ?? Loc["Main_Home"];
    public bool ShowBreadcrumb => CurrentItem is not null && CurrentItem.Id != NavIds.Home;
    public string BreadcrumbGroup => CurrentItem?.GroupTitle ?? "";
    /// <summary>Points the way the reader's eye travels: a left-pointing mark in right-to-left Arabic, right-pointing in English.</summary>
    public string BreadcrumbSeparator => Loc.FlowDirection == FlowDirection.RightToLeft ? "\u2039" : "\u203A";
    /// <summary>The search box is shown only to users who can open the Students page.</summary>
    public bool CanSearchStudents => _items.Any(i => i.Id == NavIds.Students);

    [RelayCommand]
    private void Navigate(NavItem? item)
    {
        if (item is not null) Open(item, null);
    }

    private void Open(NavItem item, Action<ObservableObject>? configure)
    {
        if (ReferenceEquals(CurrentItem, item) && configure is null) return;
        var previous = CurrentPage;
        var page = item.PageFactory?.Invoke();
        if (page is not null) configure?.Invoke(page);
        CurrentPage = page;
        foreach (var i in _items) i.IsSelected = ReferenceEquals(i, item);
        CurrentItem = item;
        (previous as IDisposable)?.Dispose();
    }

    [RelayCommand]
    private void GoHome()
    {
        if (_items.FirstOrDefault(i => i.Id == NavIds.Home) is { } home)
        {
            Open(home, null);
            return;
        }
        // A user without the dashboard permission still lands on the start page.
        var previous = CurrentPage;
        CurrentPage = null;
        foreach (var i in _items) i.IsSelected = false;
        CurrentItem = null;
        (previous as IDisposable)?.Dispose();
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarVisible = !IsSidebarVisible;

    /// <summary>Global search: finds students by name or number, using the Students page (and its own permission and paging).</summary>
    [RelayCommand]
    private void Search()
    {
        var text = GlobalSearchText.Trim();
        if (text.Length == 0) return;
        if (_items.FirstOrDefault(i => i.Id == NavIds.Students) is not { } students) return;

        if (CurrentPage is StudentsViewModel open)
        {
            open.SearchText = text;
            _ = open.SearchCommand.ExecuteAsync(null);
            return;
        }
        Open(students, page => ((StudentsViewModel)page).SearchText = text);
    }

    [RelayCommand]
    private void SignOut() => SignOutRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private async Task LoadAsync()
    {
        try
        {
            var info = await _exec.RunAsync(sp => sp.GetRequiredService<ISchoolInfoService>().GetAsync());
            var health = await _exec.RunAsync(sp => sp.GetRequiredService<IDatabaseInitializer>().VerifyIntegrityAsync());

            SchoolName = Loc.CurrentLanguage == "en" && !string.IsNullOrWhiteSpace(info.NameEn) ? info.NameEn : info.Name;
            _healthy = health.IsHealthy;
            _yearName = info.CurrentAcademicYear;
            SessionTimeout = TimeSpan.FromMinutes(Math.Max(1, info.SessionTimeoutMinutes));
            Logo = LoadLogo(info.LogoRelativePath);
            RefreshLocalized();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Home page could not load");
            SetError("Generic");
        }
    }

    private bool _healthy = true;
    private string? _yearName;

    private ImageSource? LoadLogo(string? relative)
    {
        if (relative is null) return null;
        var path = Path.Combine(_paths.Attachments, relative);
        if (!File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = 120;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException)
        {
            _log.LogWarning(ex, "School logo could not be read");
            return null;
        }
    }

    private void RefreshLocalized()
    {
        AcademicYear = string.IsNullOrWhiteSpace(_yearName) ? Loc["Main_NoYear"] : _yearName!;
        DatabaseStatus = _healthy ? Loc["Main_DbOk"] : Loc["Main_DbBad"];
        OnPropertyChanged(nameof(ModeText));
        foreach (var item in _items) item.Refresh();
        foreach (var section in Sections) section.Refresh();
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(BreadcrumbGroup));
        OnPropertyChanged(nameof(BreadcrumbSeparator));
    }

    protected override void OnLanguageChanged(object? sender, EventArgs e)
    {
        base.OnLanguageChanged(sender, e);
        RefreshLocalized();
    }
}
