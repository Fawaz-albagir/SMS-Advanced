using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using SMS.Presentation.Localization;

namespace SMS.Presentation.Services;

/// <summary>Runs work in a fresh DI scope (one DbContext per operation) so ViewModels never hold database connections open.</summary>
public interface IScopedExecutor
{
    Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> work);
    Task RunAsync(Func<IServiceProvider, Task> work);
}

public sealed class ScopedExecutor : IScopedExecutor
{
    private readonly IServiceScopeFactory _factory;

    public ScopedExecutor(IServiceScopeFactory factory) => _factory = factory;

    public async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = _factory.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    public async Task RunAsync(Func<IServiceProvider, Task> work)
    {
        await using var scope = _factory.CreateAsyncScope();
        await work(scope.ServiceProvider);
    }
}

public interface IDialogService
{
    void ShowError(string message);
    void ShowInfo(string message);
    bool Confirm(string title, string message);
    string? PickImage();
    /// <summary>Opens a window created by DI as a modal dialog owned by the active window. Returns the dialog result.</summary>
    bool? ShowWindow<T>(Action<T>? configure = null) where T : Window;
}

public sealed class DialogService : IDialogService
{
    private readonly ILocalizationService _loc;

    private readonly IServiceProvider _services;

    public DialogService(ILocalizationService loc, IServiceProvider services)
    {
        _loc = loc;
        _services = services;
    }

    public bool? ShowWindow<T>(Action<T>? configure = null) where T : Window
    {
        var window = _services.GetRequiredService<T>();
        // Fully qualified: inside the SMS.* namespaces the bare name "Application" is the SMS.Application layer.
        var owner = System.Windows.Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && !ReferenceEquals(w, window));
        if (owner is not null) window.Owner = owner;
        configure?.Invoke(window);
        return window.ShowDialog();
    }

    private MessageBoxOptions Options =>
        _loc.CurrentLanguage == "ar" ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : MessageBoxOptions.None;

    public void ShowError(string message) =>
        MessageBox.Show(message, _loc["Dlg_ErrorTitle"], MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK, Options);

    public void ShowInfo(string message) =>
        MessageBox.Show(message, _loc["App_Title"], MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, Options);

    public bool Confirm(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No, Options) == MessageBoxResult.Yes;

    public string? PickImage()
    {
        var dialog = new OpenFileDialog { Filter = _loc["Dlg_ImageFilter"], CheckFileExists = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
