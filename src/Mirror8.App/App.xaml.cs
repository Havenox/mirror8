using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Mirror8.App.Services;
using Mirror8.App.ViewModels;
using Mirror8.App.Views;
using Mirror8.Audio;
using Mirror8.Core.Models;
using Mirror8.Core.Persistence;

namespace Mirror8.App;

public sealed partial class App : Application, IDisposable
{
    private SingleInstanceGuard? _singleInstance;
    private SettingsStore? _settingsStore;
    private AudioEngine? _audioEngine;
    private MainViewModel? _mainViewModel;
    private FlyoutWindow? _flyoutWindow;
    private TrayIconService? _trayIcon;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        RegisterGlobalExceptionHandlers();

        _singleInstance = new SingleInstanceGuard();
        if (!_singleInstance.IsPrimaryInstance)
        {
            _singleInstance.SignalExistingInstance();
            _singleInstance.Dispose();
            Shutdown(0);
            return;
        }

        _singleInstance.ActivationRequested += () => Dispatcher.BeginInvoke(() => _flyoutWindow?.ShowFlyout());
        _singleInstance.StartListening();

        string? customSettingsPath = Environment.GetEnvironmentVariable("MIRROR8_SETTINGS_PATH");
        _settingsStore = new SettingsStore(customSettingsPath);
        Mirror8Settings settings = _settingsStore.Load();

        _audioEngine = new AudioEngine();
        _audioEngine.Start(settings);

        _mainViewModel = new MainViewModel(_audioEngine, _settingsStore, settings, Dispatcher, RequestExit);
        _flyoutWindow = new FlyoutWindow(_mainViewModel);

        _trayIcon = new TrayIconService();
        _trayIcon.UpdateState(_audioEngine.Status);
        _trayIcon.ToggleFlyoutRequested += () => _flyoutWindow?.ToggleFromTray();
        _trayIcon.TogglePauseRequested += () => _mainViewModel?.TogglePause();
        _trayIcon.DisableAllRequested += () => _mainViewModel?.DisableAllDestinations();
        _trayIcon.ExitRequested += RequestExit;

        _audioEngine.StatusChanged += OnEngineStatusChanged;
    }

    public void Dispose()
    {
        CleanupResources();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CleanupResources();
        base.OnExit(e);
    }

    private void OnEngineStatusChanged(object? sender, EngineStatusSnapshot status)
    {
        _ = Dispatcher.BeginInvoke(() => _trayIcon?.UpdateState(status));
    }

    private void RequestExit()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        CleanupResources();
        Shutdown(0);
    }

    private void CleanupResources()
    {
        if (_audioEngine is not null)
        {
            _audioEngine.StatusChanged -= OnEngineStatusChanged;
        }

        _mainViewModel?.Detach();
        _mainViewModel = null;

        _flyoutWindow?.ForceClose();
        _flyoutWindow = null;

        _trayIcon?.Dispose();
        _trayIcon = null;

        _audioEngine?.Dispose();
        _audioEngine = null;

        _settingsStore?.Dispose();
        _settingsStore = null;

        _singleInstance?.Dispose();
        _singleInstance = null;
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError("DispatcherUnhandledException", e.Exception);
        e.Handled = true;
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            LogError("AppDomainUnhandledException", ex);
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogError("UnobservedTaskException", e.Exception);
        e.SetObserved();
    }

    private static void LogError(string source, Exception exception)
    {
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string logDir = Path.Combine(appData, "Mirror8", "logs");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "mirror8.log");
            string line = string.Create(
                CultureInfo.InvariantCulture,
                $"[{DateTime.UtcNow:O}] {source}: {exception}{Environment.NewLine}");
            File.AppendAllText(logPath, line);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
