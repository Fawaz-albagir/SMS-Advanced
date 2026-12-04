using System.Globalization;
using System.Windows;

namespace SMS.Presentation.Localization;

public interface ILocalizationService
{
    string CurrentLanguage { get; }
    FlowDirection FlowDirection { get; }
    event EventHandler? LanguageChanged;
    void SetLanguage(string code);
    string this[string key] { get; }
    /// <summary>Localized text for a service error code such as "Login.Invalid".</summary>
    string Error(string code);
}

/// <summary>
/// Swaps the Strings.{ar|en}.xaml dictionary at runtime. XAML uses DynamicResource, so open windows update immediately.
/// Arabic is the default; the flow direction resource flips every window between RTL and LTR.
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    private ResourceDictionary? _current;

    public string CurrentLanguage { get; private set; } = "ar";
    public FlowDirection FlowDirection => CurrentLanguage == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    public event EventHandler? LanguageChanged;

    public void SetLanguage(string code)
    {
        if (code is not ("ar" or "en")) code = "ar";

        var dictionary = new ResourceDictionary { Source = new Uri($"Localization/Strings.{code}.xaml", UriKind.Relative) };
        var merged = System.Windows.Application.Current.Resources.MergedDictionaries;
        if (_current is not null) merged.Remove(_current);
        merged.Add(dictionary);
        _current = dictionary;
        CurrentLanguage = code;

        var culture = CultureInfo.GetCultureInfo(code == "ar" ? "ar-SD" : "en-US");
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;

        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    public string this[string key] => System.Windows.Application.Current.TryFindResource(key) as string ?? $"[{key}]";

    public string Error(string code)
    {
        var key = "Err_" + code.Replace('.', '_');
        return System.Windows.Application.Current.TryFindResource(key) as string ?? this["Err_Generic"];
    }
}
