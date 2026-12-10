using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.Services;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.App.Views;
using Com.MdNotebook.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace Com.MdNotebook.App;

public sealed partial class App : Application
{
    private readonly IHost _host;
    private readonly SingleInstanceService _singleInstance;
    private MainWindow? _mainWindow;

    public static IServiceProvider Services => ((App)Current)._host.Services;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;

        _singleInstance = new SingleInstanceService();
        _host = Host.CreateDefaultBuilder()
            .ConfigureLogging(logging =>
            {
                logging.ClearProviders();
#if DEBUG
                logging.AddDebug();
#endif
                var logDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "MDNotebook",
                    "logs");
                logging.AddProvider(new FileLoggerProvider(logDirectory));
            })
            .ConfigureServices(services =>
            {
                services.AddSingleton<SettingsService>();
                services.AddSingleton<MarkdownParserService>();
                services.AddSingleton<VaultService>();
                services.AddSingleton<VaultIndexService>();
                services.AddSingleton<TemplateService>();
                services.AddSingleton<DailyNoteService>();
                services.AddSingleton<ThemeService>();
                services.AddSingleton<WindowStateService>();
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (!_singleInstance.TryAcquirePrimaryInstance())
        {
            Exit();
            return;
        }

        await _host.Services.GetRequiredService<SettingsService>().LoadAsync();

        _mainWindow = _host.Services.GetRequiredService<MainWindow>();
        _singleInstance.ActivateRequested += OnActivateRequested;
        _mainWindow.Closed += OnMainWindowClosed;
        _mainWindow.Activate();
    }

    private void OnActivateRequested(object? sender, EventArgs e)
    {
        _mainWindow?.DispatcherQueue.TryEnqueue(() =>
        {
            _mainWindow?.BringToFront();
        });
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        var logger = _host?.Services.GetService<ILogger<App>>();
        logger?.LogCritical(e.Exception, "未處理的應用程式例外：{Message}", e.Message);
    }

    private void OnMainWindowClosed(object sender, WindowEventArgs args)
    {
        _singleInstance.ActivateRequested -= OnActivateRequested;
        _singleInstance.Dispose();
        _host.Services.GetRequiredService<VaultService>().Dispose();
        _host.Dispose();
    }
}
