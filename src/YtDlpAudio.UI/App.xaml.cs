using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using YtDlpAudio.Core.Services;
using YtDlpAudio.Infrastructure.Auth;
using YtDlpAudio.Infrastructure.Dependencies;
using YtDlpAudio.Infrastructure.Process;
using YtDlpAudio.Infrastructure.Services;
using YtDlpAudio.UI.ViewModels;
using YtDlpAudio.UI.Views;

namespace YtDlpAudio.UI;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;
    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Crash safety net: persist the current queue best-effort so it can be restored.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Fatal(args.ExceptionObject as Exception, "Fatal unhandled exception (AppDomain).");
            SaveQueueBestEffort();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Unobserved task exception.");
            args.SetObserved();
        };

        try
        {
            var appPaths = new AppPathsService();
            appPaths.EnsureDirectories();

            string logFile = Path.Combine(appPaths.LogsDirectory, "log-.txt");
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.Console()
                .WriteTo.File(
                    path: logFile,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 7,
                    outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
                .CreateLogger();

            Log.Information("Starting YtDlpAudio (Portable={IsPortable}). Data directory: {DataDir}",
                appPaths.IsPortable, appPaths.BaseDataDirectory);

            var services = new ServiceCollection();

            services.AddLogging(builder =>
            {
                builder.ClearProviders();
                builder.AddSerilog(dispose: true);
            });

            services.AddSingleton<IAppPathsService>(appPaths);
            services.AddSingleton<ISettingsService, JsonSettingsService>();
            services.AddSingleton<ISavedQueueService, JsonSavedQueueService>();
            services.AddSingleton<IDependencyManager>(_ => new DependencyManager(appPaths));
            services.AddSingleton<WebView2AuthManager>(_ => new WebView2AuthManager(appPaths));
            services.AddSingleton<IAuthManager>(sp => sp.GetRequiredService<WebView2AuthManager>());
            services.AddSingleton<IYtDlpRunner, YtDlpProcessRunner>();
            services.AddSingleton<ISearchService, SearchService>();
            services.AddSingleton<IMetadataCleaner, MetadataCleaner>();
            services.AddSingleton<AudioDownloadService>();

            services.AddSingleton<MainViewModel>();
            services.AddTransient<LoginWindow>();
            services.AddSingleton<Func<LoginWindow>>(sp => () => sp.GetRequiredService<LoginWindow>());
            services.AddTransient<MainWindow>();

            _serviceProvider = services.BuildServiceProvider();

            _mainViewModel = _serviceProvider.GetRequiredService<MainViewModel>();
            var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Application startup failed.");
            Log.CloseAndFlush();
            MessageBox.Show(
                $"YtDlpAudio could not start.{Environment.NewLine}{Environment.NewLine}{ex}",
                "YtDlpAudio startup error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Fatal(e.Exception, "Fatal unhandled dispatcher exception.");
        SaveQueueBestEffort();
    }

    private void SaveQueueBestEffort()
    {
        try
        {
            _mainViewModel?.SaveQueueSnapshotBestEffort();
        }
        catch
        {
            // Best-effort only; never mask the original crash.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("Exiting YtDlpAudio application.");
        Log.CloseAndFlush();
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }
}
