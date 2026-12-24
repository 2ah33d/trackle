using System.Threading;
using System.Windows;
using Trackle.Interop;
using Trackle.Models;
using Trackle.Services;
using Trackle.Views;

namespace Trackle;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsService? _settingsService;
    private AudioService? _audioService;
    private BrightnessService? _brightnessService;
    private MediaService? _mediaService;
    private StartupService? _startupService;
    private GlobalInputHook? _inputHook;
    private PrecisionTouchpadReader? _touchpadReader;
    private TrayIconManager? _trayIconManager;
    private ControlPadWindow? _hudWindow;
    private SettingsWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "Trackle_SingleInstance_Mutex_v1", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        _settingsService = new SettingsService();
        _audioService = new AudioService();
        _brightnessService = new BrightnessService();
        _mediaService = new MediaService();
        _startupService = new StartupService();
        _touchpadReader = new PrecisionTouchpadReader();

        _hudWindow = new ControlPadWindow(
            _settingsService,
            _audioService,
            _brightnessService,
            _mediaService,
            _touchpadReader);

        // Pre-create HWND silently so hooks, Raw Input, and zero-focus styles attach immediately.
        _hudWindow.EnsureInitializedHidden();

        _inputHook = new GlobalInputHook(Dispatcher);
        _inputHook.Configure(_settingsService.Current.IsEnabled, _settingsService.Current.TriggerModifier);
        _inputHook.HudActivated += (x, y) => _hudWindow.ShowAtTriggerPoint(x, y);
        _inputHook.HudDeactivated += () => _hudWindow.DismissHud();
        _inputHook.Start();

        _settingsService.SettingsChanged += OnSettingsChanged;

        _trayIconManager = new TrayIconManager(
            _settingsService.Current.IsEnabled,
            _startupService.IsStartupEnabled());

        _trayIconManager.ToggleEnabledRequested += enabled =>
        {
            var next = _settingsService.Current.Clone();
            next.IsEnabled = enabled;
            _settingsService.Save(next);
        };

        _trayIconManager.OpenSettingsRequested += OpenSettingsWindow;

        _trayIconManager.ToggleStartupRequested += enabled =>
        {
            _startupService.SetStartupEnabled(enabled);
        };

        _trayIconManager.ExitRequested += () => Shutdown();
    }

    private void OnSettingsChanged(AppSettings updated)
    {
        _inputHook?.Configure(updated.IsEnabled, updated.TriggerModifier);
        _trayIconManager?.UpdateEnabledState(updated.IsEnabled);
        _hudWindow?.ApplySettings(updated);
    }

    private void OpenSettingsWindow()
    {
        if (_settingsService == null || _startupService == null || _touchpadReader == null)
        {
            return;
        }

        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _settingsService,
            _startupService,
            _touchpadReader.IsPrecisionTouchpadAvailable);

        _settingsWindow.Closed += (_, _) =>
        {
            _trayIconManager?.UpdateStartupState(_startupService.IsStartupEnabled());
            _settingsWindow = null;
        };

        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _inputHook?.Dispose();
        _touchpadReader?.Dispose();
        _trayIconManager?.Dispose();
        _brightnessService?.Dispose();
        _audioService?.Dispose();
        _hudWindow?.Close();

        if (_singleInstanceMutex != null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if mutex was not owned.
            }
            _singleInstanceMutex.Dispose();
        }

        base.OnExit(e);
    }
}

