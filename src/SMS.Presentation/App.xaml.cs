using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Domain.Settings;
using SMS.Infrastructure;
using SMS.Infrastructure.Environment;
using SMS.Persistence;
using SMS.Presentation.Localization;
using SMS.Presentation.Services;
using SMS.Presentation.ViewModels;
using SMS.Presentation.Views;

namespace SMS.Presentation;

// Fully qualified base type: inside the SMS.* namespaces the bare name "Application" means the SMS.Application layer.
public partial class App : System.Windows.Application
{
    private IHost? _host;
    private Mutex? _singleInstance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // One instance per data folder protects the SQLite database from concurrent writers.
        // The installed app uses a fixed name (the installer's AppMutex checks the same name); a portable copy gets a name
        // derived from its own folder, so a portable copy and the installed app can run side by side with separate databases.
        var resolved = AppPaths.Resolve();
        var mutexName = resolved.IsPortable
            ? @"Global\SchoolManagementSystem.Portable." + Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(resolved.Root.ToLowerInvariant())), 0, 8)
            : @"Global\SchoolManagementSystem.SingleInstance";
        _singleInstance = new Mutex(true, mutexName, out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("نظام إدارة المدرسة مفتوح بالفعل على هذا الحاسوب.\nThe School Management System is already open on this computer.",
                "School Management System", MessageBoxButton.OK, MessageBoxImage.Information);
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        IAppPaths? paths = null;
        try
        {
            paths = resolved;
            paths.EnsureCreated();
            Log.Logger = LoggingSetup.CreateLogger(paths.Logs);
            Log.Information("Starting School Management System {Version}; data folder {Root}; portable={Portable}",
                typeof(App).Assembly.GetName().Version, paths.Root, paths.IsPortable);

            _host = Host.CreateDefaultBuilder()
                .UseContentRoot(AppContext.BaseDirectory)
                .UseSerilog(Log.Logger, dispose: true)
                .ConfigureServices(services =>
                {
                    services.AddInfrastructure(paths);
                    services.AddPersistence(paths.DatabaseFile);

                    services.AddSingleton<ILocalizationService, LocalizationService>();
                    services.AddSingleton<IDialogService, DialogService>();
                    services.AddSingleton<IScopedExecutor, ScopedExecutor>();

                    services.AddTransient<LoginViewModel>();
                    services.AddTransient<FirstRunWizardViewModel>();
                    services.AddTransient<MainViewModel>();
                    services.AddTransient<StudentsViewModel>();
                    services.AddTransient<StudentFormViewModel>();
                    services.AddTransient<StatusChangeViewModel>();
                    services.AddTransient<YearsTabViewModel>();
                    services.AddTransient<StagesGradesTabViewModel>();
                    services.AddTransient<ClassesTabViewModel>();
                    services.AddTransient<SubjectsTabViewModel>();
                    services.AddTransient<AcademicStructureViewModel>();
                    services.AddTransient<StudentFormWindow>();
                    services.AddTransient<StatusChangeWindow>();
                    services.AddTransient<LoginWindow>();
                    services.AddTransient<FirstRunWizardWindow>();
                    services.AddTransient<MainWindow>();
                })
                .Build();
            await _host.StartAsync();

            await RunAsync(_host.Services);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Startup failed");
            var logs = paths?.Logs ?? "";
            MessageBox.Show($"تعذّر تشغيل التطبيق / The application could not start.\n\n{ex.Message}\n\n{logs}",
                "School Management System", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task RunAsync(IServiceProvider services)
    {
        var loc = services.GetRequiredService<ILocalizationService>();
        var dialogs = services.GetRequiredService<IDialogService>();
        var exec = services.GetRequiredService<IScopedExecutor>();
        var session = services.GetRequiredService<UserSession>();

        loc.SetLanguage("ar"); // Arabic is the default until a saved preference is read

        await exec.RunAsync(sp => sp.GetRequiredService<IDatabaseInitializer>().InitializeAsync());

        var health = await exec.RunAsync(sp => sp.GetRequiredService<IDatabaseInitializer>().VerifyIntegrityAsync());
        if (!health.IsHealthy)
        {
            Log.Fatal("Database integrity check failed: {Detail}", health.Detail);
            dialogs.ShowError(loc["Dlg_DbUnhealthy"]);
            Shutdown(2);
            return;
        }

        var language = await exec.RunAsync(sp => sp.GetRequiredService<ISettingsService>().GetAsync(SettingKeys.Language, "ar"));
        loc.SetLanguage(language);

        var setupRequired = await exec.RunAsync(sp => sp.GetRequiredService<IFirstRunService>().IsSetupRequiredAsync());
        if (setupRequired)
        {
            var wizard = services.GetRequiredService<FirstRunWizardWindow>();
            if (wizard.ShowDialog() != true)
            {
                Shutdown();
                return;
            }
        }

        string? notice = null;
        while (true)
        {
            if (notice is not null)
            {
                dialogs.ShowInfo(notice);
                notice = null;
            }

            var login = services.GetRequiredService<LoginWindow>();
            if (login.ShowDialog() != true) break;

            var main = services.GetRequiredService<MainWindow>();
            main.ShowDialog();
            session.SignOut();

            if (main.ExpiredByTimeout) notice = loc["Dlg_SessionExpired"];
            else if (!main.SignOutChosen) break; // window closed with the X button: exit the application
        }

        Shutdown();
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled UI exception");
        try
        {
            var loc = _host?.Services.GetService<ILocalizationService>();
            MessageBox.Show(loc?["Dlg_Unexpected"] ?? "An unexpected error occurred. Details were saved to the log file.",
                loc?["Dlg_ErrorTitle"] ?? "School Management System", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            e.Handled = true;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _host?.StopAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            _host?.Dispose();
        }
        finally
        {
            Log.CloseAndFlush();
            try { _singleInstance?.ReleaseMutex(); } catch (ApplicationException) { /* not owned by this thread */ }
            _singleInstance?.Dispose();
        }
        base.OnExit(e);
    }
}
