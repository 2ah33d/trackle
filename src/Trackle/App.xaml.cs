using System.Linq;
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
            System.Windows.MessageBox.Show(
                "Trackle is already running in your Windows System Tray!\n\nHold Alt anywhere to bring up the Control Pad.",
                "Trackle",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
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

        _hudWindow.EnsureInitializedHidden();

        _inputHook = new GlobalInputHook(Dispatcher);
        _inputHook.SetTouchpadCursorLockPredicate(() =>
            _hudWindow.IsHudActive &&
            _settingsService.Current.ActivationMode == ActivationMode.PrecisionTouchpad &&
            _touchpadReader.IsPrecisionTouchpadAvailable &&
            _touchpadReader.IsFingerTouching);

        var cur = _settingsService.Current;
        _inputHook.Configure(cur.IsEnabled, cur.TriggerAction, cur.TriggerModifier);
        _inputHook.HudActivated += (x, y) => _hudWindow.ShowAtTriggerPoint(x, y);
        _inputHook.HudDeactivated += () => _hudWindow.DismissHud();
        _inputHook.Start();

        _settingsService.SettingsChanged += OnSettingsChanged;

        _trayIconManager = new TrayIconManager(
            cur.IsEnabled,
            _startupService.IsStartupEnabled());

        _trayIconManager.PreviewHudRequested += () => _hudWindow.PreviewHud();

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

        // When launched directly by the user (not via --startup at Windows boot),
        // open the Settings / Quick Guide window immediately so it never looks invisible!
        bool silentStartup = e.Args.Any(a => string.Equals(a, "--startup", StringComparison.OrdinalIgnoreCase));
        if (!silentStartup)
        {
            OpenSettingsWindow();
            _trayIconManager.ShowBackgroundHint();
        }
    }

    private void OnSettingsChanged(AppSettings updated)
    {
        _inputHook?.Configure(updated.IsEnabled, updated.TriggerAction, updated.TriggerModifier);
        _trayIconManager?.UpdateEnabledState(updated.IsEnabled);
        _hudWindow?.ApplySettings(updated);
    }

    private void OpenSettingsWindow()
    {
        if (_settingsService == null || _startupService == null || _touchpadReader == null || _hudWindow == null)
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
            _touchpadReader.IsPrecisionTouchpadAvailable,
            () => _hudWindow.PreviewHud());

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
