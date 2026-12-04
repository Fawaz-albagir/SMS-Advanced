using CommunityToolkit.Mvvm.ComponentModel;
using SMS.Presentation.Localization;

namespace SMS.Presentation.ViewModels;

/// <summary>Shared language switching and localized error display for window ViewModels.</summary>
public abstract class LocalizedViewModel : ObservableObject, IDisposable
{
    private string? _errorCode;

    protected LocalizedViewModel(ILocalizationService loc)
    {
        Loc = loc;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    protected ILocalizationService Loc { get; }

    /// <summary>0 = Arabic, 1 = English (index of the language ComboBox).</summary>
    public int LanguageIndex
    {
        get => Loc.CurrentLanguage == "ar" ? 0 : 1;
        set
        {
            var code = value == 0 ? "ar" : "en";
            if (code != Loc.CurrentLanguage) Loc.SetLanguage(code);
        }
    }

    public string ErrorText => _errorCode is null ? "" : Loc.Error(_errorCode);
    public bool HasError => _errorCode is not null;

    protected void SetError(string? errorCode)
    {
        _errorCode = errorCode;
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
    }

    protected virtual void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(LanguageIndex));
        OnPropertyChanged(nameof(ErrorText));
    }

    public void Dispose() => Loc.LanguageChanged -= OnLanguageChanged;
}
