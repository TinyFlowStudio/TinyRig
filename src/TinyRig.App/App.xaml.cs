using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using TinyRig.App.Services;
using TinyRig.App.ViewModels;
using TinyRig.App.Views;
using TinyRig.Core.Abstractions;
using TinyRig.Core.Backends.Fallback;
using TinyRig.Core.Backends.ThinkPad;
using TinyRig.Core.Backends.Universal;
using TinyRig.Core.Control;
using TinyRig.Core.Logging;
using TinyRig.Core.Models;
using TinyRig.Core.Monitoring;
using TinyRig.Core.Power;
using TinyRig.Core.StressTest;
using TinyRig.Core.SystemInfo;

namespace TinyRig.App;

public partial class App : Application, IAppActions
{
    private const string InstanceMutexName = @"Local\TinyRig.SingleInstance";
    private const string ShowEventName = @"Local\TinyRig.ShowWindow";
    private const int PbtApmSuspend = 0x0004;
    private const int PbtApmResumeCritical = 0x0006;
    private const int PbtApmResumeSuspend = 0x0007;
    private const int PbtApmPowerStatusChange = 0x000A;
    private const int PbtApmResumeAutomatic = 0x0012;

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;
    private bool _ownsMutex;

    private SettingsStore? _settingsStore;
    private LogStore? _logStore;
    private AppSettings? _settings;
    private AutoStartService? _autoStartService;
    private ThemeManager? _themeManager;
    private LocalizationService? _localization;
    private DispatcherTimer? _themeTimer;

    private HardwareMonitorService? _monitorService;
    private CpuPowerService? _powerService;
    private HardwareSpecsService? _specsService;
    private CpuStressService? _stressService;
    private BackendBundle? _backend;
    private FanControlEngine? _engine;
    private MainViewModel? _viewModel;
    private MainWindow? _mainWindow;
    private TrayIconService? _tray;

    private bool _exiting;
    private bool _startHidden;

    public bool IsExiting => _exiting;

    public bool IsDarkTheme => _themeManager?.IsDark ?? false;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args ?? Array.Empty<string>();
        _startHidden = args.Any(a =>
            a.Equals("--autostart", StringComparison.OrdinalIgnoreCase)
            || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        if (!AcquireSingleInstance())
        {
            Shutdown();
            return;
        }

        try
        {
            InitializeApplication();
        }
        catch (Exception ex)
        {
            _logStore?.Error($"TinyRig 启动失败：{ex}");
            try
            {
                MessageBox.Show(
                    $"TinyRig 启动失败：{ex.Message}",
                    "TinyRig 启动失败",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch
            {
                // Ignore.
            }

            _exiting = true;
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        base.OnExit(e);
    }

    // ================= IAppActions =================

    public Task ShowMessageAsync(string title, string message)
    {
        return Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (_mainWindow is { IsVisible: true })
                {
                    MessageBox.Show(_mainWindow, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch
            {
                // Ignore.
            }
        }).Task;
    }

    public void OpenDataFolder()
    {
        try
        {
            var directory = _settingsStore?.DataDirectory;
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }

            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo { FileName = directory, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logStore?.Error($"打开配置目录失败：{ex.Message}");
        }
    }

    public async Task<AutoStartResult> SetAutoStartAsync(bool enabled)
    {
        if (_autoStartService is null)
        {
            return new AutoStartResult(false, true, "应用尚未初始化完成。");
        }

        var admin = IsAdministrator();
        var exePath = CurrentExecutablePath();
        return await Task.Run(() => _autoStartService.Apply(enabled, admin, exePath));
    }

    public void PersistSettings(AppSettings settings)
    {
        if (_settingsStore is null)
        {
            return;
        }

        var clone = settings.Clone();
        clone.Normalize();
        if (_settingsStore.Save(clone, out var error))
        {
            _settings = clone;
        }
        else
        {
            _logStore?.Error($"保存配置失败：{error}");
        }
    }

    public void ApplyTheme(ThemePreference preference) => _themeManager?.SetPreference(preference);

    public void ApplyLanguage(AppLanguage language)
    {
        if (_localization is not null)
        {
            _localization.Language = language;
        }
    }

    public void UpdateMonitorPollingInterval(int intervalMs)
    {
        if (_monitorService is not null)
        {
            _monitorService.PollingIntervalMs = intervalMs;
        }
    }

    public void UpdateTrayPinnedSummary(string summary) => _tray?.UpdatePinnedSummary(summary);

    // ================= Init =================

    private void InitializeApplication()
    {
        _settingsStore = new SettingsStore();
        _logStore = new LogStore(_settingsStore.LogDirectory);
        _autoStartService = new AutoStartService();
        _localization = new LocalizationService();

        _logStore.Info("TinyRig 启动。");
        var (loadedSettings, loadWarning) = _settingsStore.Load();
        _settings = loadedSettings;
        if (loadWarning is not null)
        {
            _logStore.Warn(loadWarning);
        }

        _localization.Language = _settings.Language;

        _themeManager = new ThemeManager();
        _themeManager.Initialize(_settings.Theme);
        _themeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _themeTimer.Tick += (_, _) =>
        {
            _themeManager?.RefreshSystemTheme();
            _viewModel?.Power.RefreshPowerSourceIndicator();
        };
        _themeTimer.Start();

        _monitorService = new HardwareMonitorService(_logStore);
        _monitorService.Start(_settings.PollingIntervalMs);

        // 等待首次传感器扫描完成（最多 3 秒），以识别通用主板/GPU/控制器 PWM 通道。
        try
        {
            _monitorService.WaitForInitialScanAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        }
        catch
        {
            // Keep starting even if initial scan is slow.
        }

        _powerService = new CpuPowerService(_logStore);
        _specsService = new HardwareSpecsService();
        _stressService = new CpuStressService();

        // 优先启用通用 Windows PC 风扇控制（主板 SuperIO / GPU / 水冷控制器）；
        // 若未检测到通用 PWM 通道，再尝试笔记本 ThinkPad EC 专用后端；最后安全降级为只读监控。
        BackendBundle bundle;
        if (UniversalFanBackend.TryCreate(_monitorService, out var universalBundle, out var universalReason)
            && universalBundle is not null)
        {
            bundle = universalBundle;
            _logStore.Info($"已启用通用 Windows PC 风扇控制：{bundle.TransportDescription}");
        }
        else if (ThinkPadBackend.TryCreate(ThinkPadBackend.DefaultModulesDirectory, _logStore, out var thinkPadBundle, out var hardwareError)
                 && thinkPadBundle is not null)
        {
            bundle = thinkPadBundle;
        }
        else
        {
            var fallbackReason = $"{universalReason}（补充检测：{hardwareError}）";
            _logStore.Warn($"未检测到可写入的风扇控制接口：{fallbackReason}");
            bundle = ReadOnlyHardwareBackend.Create(_monitorService, fallbackReason);
        }

        _backend = bundle;
        _engine = new FanControlEngine(bundle, _settings, _logStore, startInBiosAuto: true);
        _settings = _engine.CurrentSettings;

        var monitorVm = new MonitorViewModel(_monitorService, _settings, this);
        var powerVm = new PowerViewModel(_powerService, _settings, this, () => _viewModel?.GetCurrentSettings() ?? _settings!);
        var specsVm = new SpecsAndStressViewModel(
            _specsService,
            _stressService,
            _settings,
            this,
            () => _monitorService?.LatestSnapshot?.CpuPackageTempCelsius,
            () => _viewModel?.GetCurrentSettings() ?? _settings!);

        _viewModel = new MainViewModel(_engine, bundle, _logStore, this, _localization, monitorVm, powerVm, specsVm);
        _mainWindow = new MainWindow(_viewModel);
        MainWindow = _mainWindow;

        _tray = new TrayIconService(
            ShowMainWindow,
            SetModeFromTrayAsync,
            () => _ = ExitApplicationAsync());

        _monitorService.SnapshotUpdated += OnMonitorSnapshotUpdated;
        _stressService.ProgressUpdated += OnStressProgressUpdated;
        _engine.StatusUpdated += OnEngineStatusUpdated;
        _engine.AlertRaised += OnEngineAlertRaised;
        SessionEnding += OnSessionEnding;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        PersistSettings(_settings);
        ReconcileAutoStartAtStartup();
        _engine.Start();

        if (!_startHidden)
        {
            _mainWindow.Show();
        }
    }

    private void ReconcileAutoStartAtStartup()
    {
        if (_settings is null || _autoStartService is null || !_settings.AutoStart)
        {
            return;
        }

        var admin = IsAdministrator();
        var exePath = CurrentExecutablePath();
        var service = _autoStartService;
        var log = _logStore;
        _ = Task.Run(() =>
        {
            var result = service.Apply(true, admin, exePath);
            if (!result.Success)
            {
                log?.Warn($"开机自启任务校准失败：{result.Message}");
            }
        });
    }

    private void OnMonitorSnapshotUpdated(HardwareMonitorSnapshot snapshot)
    {
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_exiting || _viewModel is null)
            {
                return;
            }

            _viewModel.Monitor.OnSnapshot(snapshot);
            _viewModel.Specs.UpdateLiveTelemetry(
                snapshot.CpuPackageTempCelsius,
                snapshot.CpuClockMhz,
                snapshot.CpuPackagePowerWatts);
        }));
    }

    private void OnStressProgressUpdated(StressProgressSnapshot snapshot)
    {
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_exiting || _viewModel is null)
            {
                return;
            }

            _viewModel.Specs.OnStressProgress(snapshot);
        }));
    }

    private void OnEngineStatusUpdated(SystemStatus status)
    {
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_exiting || _viewModel is null || _tray is null)
            {
                return;
            }

            _viewModel.OnStatus(status);
            _tray.UpdateStatus(status, _viewModel.TemperatureState, _viewModel.CanControlFan && _viewModel.CanSwitchModes);
        }));
    }

    private void OnEngineAlertRaised(ControlAlert alert)
    {
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_exiting || _tray is null)
            {
                return;
            }

            _tray.ShowBalloon(alert.Title, alert.Message, alert.IsCritical);
            if (alert.IsCritical)
            {
                ShowMainWindow();
            }
        }));
    }

    private async Task SetModeFromTrayAsync(FanControlMode mode)
    {
        if (_engine is null)
        {
            return;
        }

        var result = await _engine.SetModeAsync(mode);
        if (!result.Success)
        {
            _tray?.ShowBalloon("模式切换未完成", result.Message, isError: true);
        }
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ShowMainWindow));
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
        _mainWindow.Focus();
    }

    public void HandlePowerBroadcast(int eventType)
    {
        switch (eventType)
        {
            case PbtApmSuspend:
                _ = SuspendForSleepAsync();
                break;
            case PbtApmPowerStatusChange:
                _viewModel?.Power.RefreshPowerSourceIndicator();
                break;
            case PbtApmResumeAutomatic:
            case PbtApmResumeSuspend:
            case PbtApmResumeCritical:
                _logStore?.Info("系统已从休眠恢复。");
                _viewModel?.Power.RefreshPowerSourceIndicator();
                break;
        }
    }

    private async Task SuspendForSleepAsync()
    {
        _stressService?.Stop();
        if (_engine is null)
        {
            return;
        }

        try
        {
            await _engine.SuspendAsync();
        }
        catch (Exception ex)
        {
            _logStore?.Error($"休眠前交还 BIOS 失败：{ex.Message}");
        }
    }

    public async Task ExitApplicationAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        try
        {
            _themeTimer?.Stop();
            _stressService?.Stop();
            if (_viewModel is not null)
            {
                await _viewModel.FlushAsync();
            }

            if (_engine is not null)
            {
                await _engine.ShutdownAsync();
            }

            _logStore?.Info("TinyRig 正在退出。");
        }
        catch (Exception ex)
        {
            _logStore?.Error($"退出时交还 BIOS 异常：{ex.Message}");
            _engine?.EmergencyRestore();
        }
        finally
        {
            _mainWindow?.PrepareForExit();
            _tray?.Dispose();
            _tray = null;
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    Shutdown();
                }
                catch
                {
                    // Ignore.
                }
            }));
        }
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _themeTimer?.Stop();
        _stressService?.Stop();
        if (_engine is not null)
        {
            try
            {
                Task.Run(async () => await _engine.ShutdownAsync()).Wait(TimeSpan.FromSeconds(3));
                if (!_engine.IsShutdown)
                {
                    _engine.EmergencyRestore();
                }
            }
            catch
            {
                _engine.EmergencyRestore();
            }
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        _logStore?.Error($"未处理的界面异常：{e.Exception}");
        _stressService?.Stop();
        _engine?.EmergencyRestore();
        try
        {
            MessageBox.Show(
                $"TinyRig 遇到异常，已尝试交还 BIOS 自动控制并退出：\n\n{e.Exception.Message}",
                "TinyRig 错误",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // Ignore.
        }

        _ = ExitApplicationAsync();
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _stressService?.Stop();
        try
        {
            _engine?.EmergencyRestore();
        }
        catch
        {
            // Ignore.
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logStore?.Error($"后台任务异常：{e.Exception.GetBaseException().Message}");
        e.SetObserved();
    }

    private void Cleanup()
    {
        _themeTimer?.Stop();
        _stressService?.Dispose();
        _stressService = null;

        if (_engine is not null)
        {
            if (!_engine.IsShutdown)
            {
                try
                {
                    _engine.EmergencyRestore();
                }
                catch
                {
                    // Ignore.
                }
            }

            _engine.Dispose();
            _engine = null;
        }

        _backend?.Dispose();
        _backend = null;
        _monitorService?.Dispose();
        _monitorService = null;
        _tray?.Dispose();
        _tray = null;

        _showWait?.Unregister(null);
        _showEvent?.Dispose();
        if (_ownsMutex && _instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch
            {
                // Ignore.
            }
        }

        _instanceMutex?.Dispose();
    }

    private bool AcquireSingleInstance()
    {
        _instanceMutex = new Mutex(true, InstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ShowEventName);
                existingEvent.Set();
            }
            catch
            {
                // Ignore.
            }

            return false;
        }

        _ownsMutex = true;
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) => ShowMainWindow(),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);
        return true;
    }

    private static bool IsAdministrator()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string CurrentExecutablePath()
    {
        var path = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(path) && !Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

#pragma warning disable IL3000
        return Assembly.GetEntryAssembly()?.Location ?? AppContext.BaseDirectory;
#pragma warning restore IL3000
    }
}
