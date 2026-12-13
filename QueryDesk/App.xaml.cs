using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using QueryDesk.Core.Providers;
using QueryDesk.Core.Security;
using QueryDesk.Core.Services;
using QueryDesk.Core.Storage;
using QueryDesk.Providers.SqlServer;
using QueryDesk.Services;
using QueryDesk.ViewModels;
using QueryDesk.Views;

namespace QueryDesk;

/// <summary>
/// Composition root. Uses Microsoft.Extensions.DependencyInjection directly (no Generic Host:
/// hosting, configuration and logging stacks would add assemblies and startup time for
/// nothing a desktop client needs).
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;

    public App()
    {
        // Multi-core JIT: records which methods run at startup and pre-compiles them on a
        // background thread next launch. Complements ReadyToRun for code R2R can't cover.
        var paths = AppPaths.ForCurrentUser();
        try
        {
            Directory.CreateDirectory(paths.CacheDirectory);
            ProfileOptimization.SetProfileRoot(paths.CacheDirectory);
            ProfileOptimization.StartProfile("startup.jitprofile");
        }
        catch (IOException)
        {
            // Optimisation only.
        }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        try
        {
            _services = ConfigureServices();

            var shell = _services.GetRequiredService<MainViewModel>();
            await shell.InitializeAsync(e.Args);

            var window = _services.GetRequiredService<MainWindow>();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"QueryDesk could not start.\n\n{ex.Message}", "QueryDesk", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        var paths = AppPaths.ForCurrentUser();

        // Storage
        services.AddSingleton(paths);
        services.AddSingleton(_ => new JsonFileStore<AppSettings>(paths.SettingsFile, QueryDeskJson.Settings));
        services.AddSingleton(_ => new JsonFileStore<ConnectionsDocument>(paths.ConnectionsFile, QueryDeskJson.Connections));
        services.AddSingleton(_ => new JsonFileStore<WorkspaceState>(paths.WorkspaceFile, QueryDeskJson.Workspace));
        services.AddSingleton<ISecretProtector, DpapiSecretProtector>();

        // Providers: add future engines here — nothing else in the app changes.
        services.AddSingleton<IDataProvider, SqlServerProvider>();
        services.AddSingleton<ProviderRegistry>();

        // Core services
        services.AddSingleton<SettingsService>();
        services.AddSingleton<ConnectionService>();

        // UI services
        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<EditorPreferences>();

        // View models & views
        services.AddSingleton<QueryDocumentFactory>();
        services.AddSingleton<QuickPickViewModel>();
        services.AddSingleton<ConnectionsViewModel>();
        services.AddSingleton<ExplorerViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        services.AddSingleton<ScratchFiles>(sp =>
            new ScratchFiles(
                sp.GetRequiredService<AppPaths>(),
                () => sp.GetRequiredService<SettingsService>().Current.ScratchFolder));

        return services.BuildServiceProvider();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Keep the editor (and the user's unsaved work) alive; report instead of crashing.
        e.Handled = true;
        MessageBox.Show(e.Exception.Message, "QueryDesk – unexpected error", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
