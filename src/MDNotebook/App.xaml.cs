using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.Services;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.App.Views;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;

namespace Com.MdNotebook.App;

public sealed partial class App : Application
{
    private ServiceProvider? _serviceProvider;
    private readonly SingleInstanceService _singleInstance;
    private MainWindow? _mainWindow;
    private int _recoverySaved;

    public static IServiceProvider Services => ((App)Current)._serviceProvider
        ?? throw new InvalidOperationException("應用程式服務尚未初始化。");

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        _singleInstance = new SingleInstanceService();
    }

    private ServiceProvider BuildServiceProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.ClearProviders();
#if DEBUG
            logging.AddDebug();
#endif
            logging.AddProvider(new FileLoggerProvider(AppPaths.LogDirectory));
        });

        services.AddSingleton<SettingsService>();
        services.AddSingleton(new CrashRecoveryService(AppPaths.RecoveryDirectory));
        services.AddSingleton<MarkdownParserService>();
        services.AddSingleton<VaultService>();
        services.AddSingleton<VaultIndexService>();
        services.AddSingleton<TemplateService>();
        services.AddSingleton<DailyNoteService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<WindowStateService>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        return services.BuildServiceProvider();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            if (!_singleInstance.TryAcquirePrimaryInstance())
            {
                Exit();
                return;
            }

            _serviceProvider = BuildServiceProvider();
            await _serviceProvider.GetRequiredService<SettingsService>().LoadAsync();

            _mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            _singleInstance.ActivateRequested += OnActivateRequested;
            _mainWindow.Closed += OnMainWindowClosed;
            _mainWindow.Activate();
        }
        catch (Exception ex)
        {
            var logger = _serviceProvider?.GetService<ILogger<App>>();
            logger?.LogCritical(ex, "應用程式啟動失敗");
            Exit();
        }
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
        var logger = _serviceProvider?.GetService<ILogger<App>>();
        logger?.LogCritical(e.Exception, "未處理的應用程式例外：{Message}", e.Message);
        SaveRecoverySnapshot();
    }

    private void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        var logger = _serviceProvider?.GetService<ILogger<App>>();
        if (e.ExceptionObject is Exception ex)
        {
            logger?.LogCritical(ex, "AppDomain 未處理的例外（即將終止：{IsTerminating}）", e.IsTerminating);
        }
        else
        {
            logger?.LogCritical("AppDomain 未處理的非例外物件（即將終止：{IsTerminating}）：{Object}", e.IsTerminating, e.ExceptionObject);
        }

        SaveRecoverySnapshot();
    }

    /// <summary>程式即將結束，先把未儲存的內容另存副本。</summary>
    private void SaveRecoverySnapshot()
    {
        // 啟動完成前沒有可搶救的內容；兩個例外事件也只需處理一次。
        if (_mainWindow is null || Interlocked.Exchange(ref _recoverySaved, 1) != 0)
        {
            return;
        }

        try
        {
            var viewModel = _serviceProvider!.GetRequiredService<MainViewModel>();
            var notes = viewModel.Tabs.ToArray()
                .Where(t => t.Kind == TabKind.Note && t.IsDirty && !string.IsNullOrEmpty(t.RelativePath))
                .Select(t => new RecoveryNote(viewModel.CurrentVaultPath, t.RelativePath!, t.Content))
                .ToList();
            _serviceProvider!.GetRequiredService<CrashRecoveryService>().SaveSnapshot(notes, DateTime.Now);
        }
        catch (Exception ex)
        {
            _serviceProvider?.GetService<ILogger<App>>()?.LogError(ex, "保存未儲存內容失敗");
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        var logger = _serviceProvider?.GetService<ILogger<App>>();
        logger?.LogError(e.Exception, "未觀察的背景工作例外");
        e.SetObserved();
    }

    private void OnMainWindowClosed(object sender, WindowEventArgs args)
    {
        UnhandledException -= OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        _singleInstance.ActivateRequested -= OnActivateRequested;
        _singleInstance.Dispose();
        _serviceProvider?.GetRequiredService<VaultService>().Dispose();
        _serviceProvider?.Dispose();
    }
}
