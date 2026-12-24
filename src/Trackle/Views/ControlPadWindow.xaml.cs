using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Trackle.Interop;
using Trackle.Models;
using Trackle.Services;

namespace Trackle.Views;

public partial class ControlPadWindow : Window
{
    private const double BaseFrameWidth = 440.0;
    private const double BaseFrameHeight = 276.0;
    private const double ShadowMargin = 20.0;

    private static readonly SolidColorBrush TileDefaultBrush = new(System.Windows.Media.Color.FromArgb(0xCC, 0x2A, 0x2A, 0x30));
    private static readonly SolidColorBrush TileHoverBrush = new(System.Windows.Media.Color.FromArgb(0xEE, 0x3B, 0x82, 0xF6));
    private static readonly SolidColorBrush TilePressedBrush = new(System.Windows.Media.Color.FromArgb(0xFF, 0x25, 0x63, 0xEB));
    private static readonly SolidColorBrush VolumeActiveBrush = new(System.Windows.Media.Color.FromRgb(0x3B, 0x82, 0xF6));
    private static readonly SolidColorBrush VolumeMutedBrush = new(System.Windows.Media.Color.FromRgb(0x4B, 0x55, 0x63));
    private static readonly SolidColorBrush BrightnessRestBrush = new(System.Windows.Media.Color.FromRgb(0x6E, 0x71, 0x7A));
    private static readonly SolidColorBrush BrightnessActiveBrush = new(System.Windows.Media.Color.FromRgb(0xEA, 0xB3, 0x08));

    private static readonly Geometry SpeakerHighGeometry = Geometry.Parse(
        "M 0,5 L 3.5,5 L 8,1.5 L 8,12.5 L 3.5,9 L 0,9 Z M 10.5,4.2 C 11.7,5.2 11.7,8.8 10.5,9.8 M 12.6,2.2 C 14.8,4.3 14.8,9.7 12.6,11.8");
    private static readonly Geometry SpeakerLowGeometry = Geometry.Parse(
        "M 0,5 L 3.5,5 L 8,1.5 L 8,12.5 L 3.5,9 L 0,9 Z M 10.5,4.4 C 11.6,5.4 11.6,8.6 10.5,9.6");
    private static readonly Geometry SpeakerMutedGeometry = Geometry.Parse(
        "M 0,5 L 3.5,5 L 8,1.5 L 8,12.5 L 3.5,9 L 0,9 Z M 10.5,4 L 15.5,10 M 15.5,4 L 10.5,10");

    private readonly SettingsService _settingsService;
    private readonly AudioService _audioService;
    private readonly BrightnessService _brightnessService;
    private readonly MediaService _mediaService;
    private readonly PrecisionTouchpadReader _touchpadReader;
    private readonly DispatcherTimer _readoutHideTimer;
    private readonly DispatcherTimer _previewDismissTimer;

    private HwndSource? _hwndSource;
    private AppSettings _settings;

    private bool _isVisibleState;
    private bool _isDraggingVolume;
    private bool _isDraggingBrightness;
    private bool _isDraggingCenter;
    private System.Windows.Point _centerDragStart;
    private bool _centerSwipeFired;

    private double _currentVolume = 0.5;
    private bool _isMuted;
    private double _currentBrightness = 0.5;
    private bool _isBrightnessSupported = true;

    // Precision Touchpad 1:1 tracking state
    private enum TouchZone
    {
        None,
        TopMedia,
        LeftBrightness,
        RightVolume,
        CenterPad
    }

    private bool _ptpWasTouching;
    private TouchZone _ptpActiveZone = TouchZone.None;
    private double _ptpStartX;
    private double _ptpLastX;
    private double _ptpLastY;
    private bool _ptpCenterSwipeFired;

    public bool IsHudActive => _isVisibleState;

    public ControlPadWindow(
        SettingsService settingsService,
        AudioService audioService,
        BrightnessService brightnessService,
        MediaService mediaService,
        PrecisionTouchpadReader touchpadReader)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _audioService = audioService;
        _brightnessService = brightnessService;
        _mediaService = mediaService;
        _touchpadReader = touchpadReader;
        _settings = settingsService.Current.Clone();

        _readoutHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(700)
        };
        _readoutHideTimer.Tick += (_, _) =>
        {
            _readoutHideTimer.Stop();
            FadeReadout(false);
        };

        _previewDismissTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3.5)
        };
        _previewDismissTimer.Tick += (_, _) =>
        {
            _previewDismissTimer.Stop();
            DismissHud();
        };

        _touchpadReader.TouchContactUpdated += OnPrecisionTouchpadUpdated;

        ApplySettings(_settings);
        Loaded += (_, _) =>
        {
            UpdateVolumeVisuals();
            UpdateBrightnessVisuals(activeHighlight: false);
        };
    }

    public void EnsureInitializedHidden()
    {
        Left = -10000;
        Top = -10000;
        Show();
        Hide();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var helper = new WindowInteropHelper(this);
        IntPtr hwnd = helper.Handle;

        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        _hwndSource = HwndSource.FromHwnd(hwnd);
        if (_hwndSource != null)
        {
            _hwndSource.AddHook(WndProc);
            _touchpadReader.Attach(_hwndSource);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }

        return IntPtr.Zero;
    }

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings.Clone();
        double scale = Math.Clamp(_settings.Scale, 0.75, 1.50);
        OuterFrame.Width = BaseFrameWidth * scale;
        OuterFrame.Height = BaseFrameHeight * scale;
        Width = OuterFrame.Width + (ShadowMargin * 2);
        Height = OuterFrame.Height + (ShadowMargin * 2);

        Visibility hintVis = _settings.ShowGestureHints ? Visibility.Visible : Visibility.Collapsed;
        PrevHintLabel.Visibility = hintVis;
        PlayHintLabel.Visibility = hintVis;
        NextHintLabel.Visibility = hintVis;
        GestureGuidePanel.Visibility = hintVis;

        Visibility centerSeekVis = _settings.CenterPadBehavior == CenterPadBehavior.HorizontalMediaSeek
            ? Visibility.Visible
            : Visibility.Collapsed;
        CenterSwipeHintLeft.Visibility = centerSeekVis;
        CenterSwipeHintRight.Visibility = centerSeekVis;

        if (_isVisibleState)
        {
            RootHost.Opacity = _settings.Opacity;
            UpdateVolumeVisuals();
            UpdateBrightnessVisuals(activeHighlight: _isDraggingBrightness);
        }
    }

    public void PreviewHud()
    {
        _previewDismissTimer.Stop();
        NativeMethods.GetCursorPos(out var pt);
        ShowAtTriggerPoint(pt.X, pt.Y);
        _previewDismissTimer.Start();
    }

    public void ShowAtTriggerPoint(int cursorX, int cursorY)
    {
        _previewDismissTimer.Stop();
        var cursorPx = new NativeMethods.POINT { X = cursorX, Y = cursorY };

        _isVisibleState = true;
        _isDraggingVolume = false;
        _isDraggingBrightness = false;
        _isDraggingCenter = false;
        _ptpWasTouching = false;
        _ptpActiveZone = TouchZone.None;
        _ptpCenterSwipeFired = false;
        TouchPointer.Opacity = 0;

        // Read audio state immediately.
        var (volume, isMuted, _) = _audioService.GetState();
        _currentVolume = volume;
        _isMuted = isMuted;

        if (!IsVisible)
        {
            Show();
        }

        PositionOnActiveMonitor(cursorPx);

        UpdateLayout();
        ReadoutPanel.BeginAnimation(OpacityProperty, null);
        ReadoutPanel.Opacity = 0;
        GestureGuidePanel.BeginAnimation(OpacityProperty, null);
        GestureGuidePanel.Opacity = _settings.ShowGestureHints ? 1.0 : 0.0;

        UpdateVolumeVisuals();
        UpdateBrightnessVisuals(activeHighlight: false);

        AnimateShow();

        IntPtr hMonitor = NativeMethods.MonitorFromPoint(cursorPx, NativeMethods.MONITOR_DEFAULTTONEAREST);
        _ = RefreshBrightnessAsync(hMonitor);

        bool usePtp = _settings.ActivationMode == ActivationMode.PrecisionTouchpad &&
                      _touchpadReader.IsPrecisionTouchpadAvailable;
        _touchpadReader.SetCapturing(usePtp);
    }

    private async Task RefreshBrightnessAsync(IntPtr hMonitor)
    {
        var (level, supported) = await _brightnessService.RefreshForMonitorAsync(hMonitor);
        await Dispatcher.InvokeAsync(() =>
        {
            _currentBrightness = level / 100.0;
            _isBrightnessSupported = supported;

            BrightnessRailHost.Opacity = supported ? 1.0 : 0.38;
            BrightnessRailHost.Cursor = supported ? System.Windows.Input.Cursors.SizeNS : System.Windows.Input.Cursors.No;
            BrightnessRailHost.ToolTip = supported
                ? $"Brightness ({_brightnessService.BackendLabel})"
                : "Brightness control is not supported on this monitor";

            UpdateBrightnessVisuals(activeHighlight: _isDraggingBrightness);
        });
    }

    public void DismissHud()
    {
        _previewDismissTimer.Stop();
        if (!_isVisibleState)
        {
            return;
        }

        _isVisibleState = false;
        _isDraggingVolume = false;
        _isDraggingBrightness = false;
        _isDraggingCenter = false;
        _ptpWasTouching = false;
        _ptpActiveZone = TouchZone.None;
        _touchpadReader.SetCapturing(false);
        TouchPointer.Opacity = 0;

        if (Mouse.Captured != null)
        {
            Mouse.Capture(null);
        }

        ResetTileHighlights();
        AnimateHide();
    }

    private void PositionOnActiveMonitor(NativeMethods.POINT cursorPx)
    {
        IntPtr hMonitor = NativeMethods.MonitorFromPoint(cursorPx, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var mi = new NativeMethods.MONITORINFO
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>()
        };

        // Use WPF's active Visual DPI scale to ensure exact pixel-to-DIP conversion on 125%/150%/200% displays.
        var wpfDpi = VisualTreeHelper.GetDpi(this);
        double dpiScale = wpfDpi.DpiScaleX > 0 ? wpfDpi.DpiScaleX : 1.0;

        if (NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out uint monDpiX, out _) == 0 && monDpiX > 0)
        {
            dpiScale = monDpiX / 96.0;
        }

        double workLeft = SystemParameters.WorkArea.Left;
        double workTop = SystemParameters.WorkArea.Top;
        double workRight = SystemParameters.WorkArea.Right;
        double workBottom = SystemParameters.WorkArea.Bottom;

        if (NativeMethods.GetMonitorInfo(hMonitor, ref mi))
        {
            workLeft = mi.rcWork.Left / dpiScale;
            workTop = mi.rcWork.Top / dpiScale;
            workRight = mi.rcWork.Right / dpiScale;
            workBottom = mi.rcWork.Bottom / dpiScale;
        }

        double cursorDipX = cursorPx.X / dpiScale;
        double cursorDipY = cursorPx.Y / dpiScale;

        double targetLeft;
        double targetTop;

        switch (_settings.HudPosition)
        {
            case HudPosition.CenterOfScreen:
                targetLeft = workLeft + ((workRight - workLeft - Width) / 2.0);
                targetTop = workTop + ((workBottom - workTop - Height) / 2.0);
                break;

            case HudPosition.NearCursor:
                targetLeft = cursorDipX - (Width / 2.0);
                targetTop = cursorDipY - (Height * 0.55);
                break;

            case HudPosition.BottomCenter:
            default:
                targetLeft = workLeft + ((workRight - workLeft - Width) / 2.0);
                targetTop = workBottom - Height - 36.0;
                break;
        }

        Left = Math.Clamp(targetLeft, workLeft - ShadowMargin + 8, workRight - Width + ShadowMargin - 8);
        Top = Math.Clamp(targetTop, workTop - ShadowMargin + 8, workBottom - Height + ShadowMargin - 8);
    }

    private void AnimateShow()
    {
        var duration = TimeSpan.FromMilliseconds(110);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var opacityAnim = new DoubleAnimation(RootHost.Opacity, _settings.Opacity, duration)
        {
            EasingFunction = ease
        };
        var scaleXAnim = new DoubleAnimation(0.96, 1.0, duration) { EasingFunction = ease };
        var scaleYAnim = new DoubleAnimation(0.96, 1.0, duration) { EasingFunction = ease };

        RootHost.BeginAnimation(OpacityProperty, opacityAnim);
        HudScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim);
        HudScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim);
    }

    private void AnimateHide()
    {
        var duration = TimeSpan.FromMilliseconds(90);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        var opacityAnim = new DoubleAnimation(RootHost.Opacity, 0.0, duration)
        {
            EasingFunction = ease
        };
        var scaleXAnim = new DoubleAnimation(HudScaleTransform.ScaleX, 0.97, duration) { EasingFunction = ease };
        var scaleYAnim = new DoubleAnimation(HudScaleTransform.ScaleY, 0.97, duration) { EasingFunction = ease };

        opacityAnim.Completed += (_, _) =>
        {
            if (!_isVisibleState)
            {
                Hide();
            }
        };

        RootHost.BeginAnimation(OpacityProperty, opacityAnim);
        HudScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim);
        HudScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim);
    }

    private void ShowReadout(string valueText, string label)
    {
        ReadoutValueText.Text = valueText;
        ReadoutLabelText.Text = label;

        _readoutHideTimer.Stop();
        FadeReadout(true);
        _readoutHideTimer.Start();
    }

    private void FadeReadout(bool visible)
    {
        var readoutAnim = new DoubleAnimation(visible ? 1.0 : 0.0, TimeSpan.FromMilliseconds(visible ? 70 : 180));
        ReadoutPanel.BeginAnimation(OpacityProperty, readoutAnim);

        if (_settings.ShowGestureHints)
        {
            var guideAnim = new DoubleAnimation(visible ? 0.08 : 1.0, TimeSpan.FromMilliseconds(visible ? 70 : 200));
            GestureGuidePanel.BeginAnimation(OpacityProperty, guideAnim);
        }
    }

    private void UpdateVolumeVisuals()
    {
        double trackHeight = VolumeTrack.ActualHeight;
        double trackWidth = VolumeTrack.ActualWidth;
        if (trackHeight <= 1 || trackWidth <= 1)
        {
            return;
        }

        double effective = _isMuted ? 0.0 : Math.Clamp(_currentVolume, 0.0, 1.0);
        double fillHeight = trackHeight * effective;
        VolumeFill.Height = fillHeight;
        VolumeFill.Background = _isMuted ? VolumeMutedBrush : VolumeActiveBrush;
        VolumeMiniLabel.Text = _isMuted ? "Mute" : $"{Math.Round(_currentVolume * 100)}%";

        double thumbSize = VolumeThumbGroup.Width;
        double thumbCenterY = trackHeight - fillHeight;
        thumbCenterY = Math.Clamp(thumbCenterY, thumbSize / 2.0, trackHeight - (thumbSize / 2.0));

        Canvas.SetLeft(VolumeThumbGroup, (trackWidth - thumbSize) / 2.0);
        Canvas.SetTop(VolumeThumbGroup, thumbCenterY - (thumbSize / 2.0));
        VolumeThumbHalo.Fill = _isMuted
            ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x38, 0x9C, 0xA3, 0xAF))
            : new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, 0x93, 0xC5, 0xFD));

        if (_isMuted || effective <= 0.005)
        {
            SpeakerIconPath.Data = SpeakerMutedGeometry;
        }
        else if (effective < 0.45)
        {
            SpeakerIconPath.Data = SpeakerLowGeometry;
        }
        else
        {
            SpeakerIconPath.Data = SpeakerHighGeometry;
        }
    }

    private void UpdateBrightnessVisuals(bool activeHighlight)
    {
        double trackHeight = BrightnessTrack.ActualHeight;
        double trackWidth = BrightnessTrack.ActualWidth;
        if (trackHeight <= 1 || trackWidth <= 1)
        {
            return;
        }

        double clamped = Math.Clamp(_currentBrightness, 0.0, 1.0);
        double fillHeight = trackHeight * clamped;
        BrightnessFill.Height = fillHeight;
        BrightnessFill.Background = activeHighlight ? BrightnessActiveBrush : BrightnessRestBrush;
        BrightnessMiniLabel.Text = _isBrightnessSupported ? $"{Math.Round(clamped * 100)}%" : "N/A";

        double thumbSize = BrightnessThumbGroup.Width;
        double thumbCenterY = trackHeight - fillHeight;
        thumbCenterY = Math.Clamp(thumbCenterY, thumbSize / 2.0, trackHeight - (thumbSize / 2.0));

        Canvas.SetLeft(BrightnessThumbGroup, (trackWidth - thumbSize) / 2.0);
        Canvas.SetTop(BrightnessThumbGroup, thumbCenterY - (thumbSize / 2.0));

        BrightnessThumbGroup.Opacity = _isBrightnessSupported ? (activeHighlight ? 1.0 : 0.78) : 0.0;
    }

    // --- Media Button Handlers ---

    private void MediaTile_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border tile)
        {
            tile.Background = TilePressedBrush;
        }
        e.Handled = true;
    }

    private void PrevTile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ResetTileStyle(PrevTile);
        _mediaService.PreviousTrack();
        ShowReadout("⏮", "PREVIOUS TRACK");
        e.Handled = true;
    }

    private void PlayPauseTile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ResetTileStyle(PlayPauseTile);
        _mediaService.PlayPause();
        ShowReadout("⏯", "PLAY / PAUSE");
        e.Handled = true;
    }

    private void NextTile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ResetTileStyle(NextTile);
        _mediaService.NextTrack();
        ShowReadout("⏭", "NEXT TRACK");
        e.Handled = true;
    }

    private static void ResetTileStyle(Border tile)
    {
        tile.ClearValue(Border.BackgroundProperty);
    }

    private void ResetTileHighlights()
    {
        ResetTileStyle(PrevTile);
        ResetTileStyle(PlayPauseTile);
        ResetTileStyle(NextTile);
    }

    // --- Volume Rail Handlers ---

    private void SpeakerIcon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ToggleMuteWithFeedback();
        e.Handled = true;
    }

    private void VolumeRail_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            ToggleMuteWithFeedback();
            e.Handled = true;
        }
    }

    private void ToggleMuteWithFeedback()
    {
        _isMuted = _audioService.ToggleMute();
        UpdateVolumeVisuals();
        ShowReadout(_isMuted ? "Muted" : $"{Math.Round(_currentVolume * 100)}%", "VOLUME");
    }

    private void VolumeRail_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingVolume = true;
        VolumeRailHost.CaptureMouse();
        ApplyVolumeFromPoint(e.GetPosition(VolumeTrack));
        e.Handled = true;
    }

    private void VolumeRail_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDraggingVolume && e.LeftButton == MouseButtonState.Pressed)
        {
            ApplyVolumeFromPoint(e.GetPosition(VolumeTrack));
        }
    }

    private void VolumeRail_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingVolume)
        {
            _isDraggingVolume = false;
            VolumeRailHost.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void VolumeRail_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        double step = e.Delta > 0 ? 0.04 : -0.04;
        SetVolumeNormalized(_currentVolume + step);
        e.Handled = true;
    }

    private void ApplyVolumeFromPoint(System.Windows.Point pt)
    {
        double height = VolumeTrack.ActualHeight;
        if (height <= 1)
        {
            return;
        }

        double ratio = 1.0 - (pt.Y / height);
        SetVolumeNormalized(ratio);
    }

    private void SetVolumeNormalized(double ratio)
    {
        _currentVolume = Math.Clamp(ratio, 0.0, 1.0);
        if (_currentVolume > 0.005)
        {
            _isMuted = false;
        }

        _audioService.SetVolume((float)_currentVolume);
        UpdateVolumeVisuals();
        ShowReadout($"{Math.Round(_currentVolume * 100)}%", "VOLUME");
    }

    // --- Brightness Rail Handlers ---

    private void BrightnessRail_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isBrightnessSupported)
        {
            ShowReadout("N/A", "BRIGHTNESS");
            return;
        }

        _isDraggingBrightness = true;
        BrightnessRailHost.CaptureMouse();
        ApplyBrightnessFromPoint(e.GetPosition(BrightnessTrack));
        e.Handled = true;
    }

    private void BrightnessRail_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDraggingBrightness && e.LeftButton == MouseButtonState.Pressed)
        {
            ApplyBrightnessFromPoint(e.GetPosition(BrightnessTrack));
        }
    }

    private void BrightnessRail_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingBrightness)
        {
            _isDraggingBrightness = false;
            BrightnessRailHost.ReleaseMouseCapture();
            UpdateBrightnessVisuals(activeHighlight: false);
            e.Handled = true;
        }
    }

    private void BrightnessRail_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_isBrightnessSupported)
        {
            return;
        }

        double step = e.Delta > 0 ? 0.05 : -0.05;
        SetBrightnessNormalized(_currentBrightness + step, activeHighlight: true);
        e.Handled = true;
    }

    private void ApplyBrightnessFromPoint(System.Windows.Point pt)
    {
        double height = BrightnessTrack.ActualHeight;
        if (height <= 1)
        {
            return;
        }

        double ratio = 1.0 - (pt.Y / height);
        SetBrightnessNormalized(ratio, activeHighlight: true);
    }

    private void SetBrightnessNormalized(double ratio, bool activeHighlight)
    {
        _currentBrightness = Math.Clamp(ratio, 0.0, 1.0);
        int pct = (int)Math.Round(_currentBrightness * 100);
        _brightnessService.SetBrightnessThrottled(pct);
        UpdateBrightnessVisuals(activeHighlight: activeHighlight);
        ShowReadout($"{pct}%", "BRIGHTNESS");
    }

    // --- Center Pad Handlers ---

    private void CenterPad_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_settings.CenterPadBehavior != CenterPadBehavior.HorizontalMediaSeek)
        {
            return;
        }

        _isDraggingCenter = true;
        _centerSwipeFired = false;
        _centerDragStart = e.GetPosition(CenterPad);
        CenterPad.CaptureMouse();
        e.Handled = true;
    }

    private void CenterPad_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingCenter || _centerSwipeFired || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var current = e.GetPosition(CenterPad);
        double dx = current.X - _centerDragStart.X;
        if (Math.Abs(dx) >= 38.0)
        {
            _centerSwipeFired = true;
            if (dx > 0)
            {
                _mediaService.NextTrack();
                ShowReadout("⏭", "NEXT TRACK");
            }
            else
            {
                _mediaService.PreviousTrack();
                ShowReadout("⏮", "PREVIOUS TRACK");
            }
        }
    }

    private void CenterPad_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingCenter)
        {
            _isDraggingCenter = false;
            CenterPad.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    // --- Precision Touchpad 1:1 Absolute Mapping + Live Finger Pointer ---

    private void OnPrecisionTouchpadUpdated(double normX, double normY, bool isContactActive)
    {
        if (!_isVisibleState || _settings.ActivationMode != ActivationMode.PrecisionTouchpad)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (!_isVisibleState)
            {
                return;
            }

            if (isContactActive)
            {
                // Update live glowing finger indicator on the Control Pad HUD
                double surfaceW = InteractiveSurface.ActualWidth;
                double surfaceH = InteractiveSurface.ActualHeight;
                if (surfaceW > 1 && surfaceH > 1)
                {
                    Canvas.SetLeft(TouchPointer, (normX * surfaceW) - (TouchPointer.Width / 2.0));
                    Canvas.SetTop(TouchPointer, (normY * surfaceH) - (TouchPointer.Height / 2.0));
                    TouchPointer.Opacity = 1.0;
                }

                if (!_ptpWasTouching)
                {
                    _ptpWasTouching = true;
                    _ptpStartX = normX;
                    _ptpCenterSwipeFired = false;

                    // Lock onto the zone where the finger first touched down so vertical swipes feel rock-solid!
                    if (normY < 0.25)
                    {
                        _ptpActiveZone = TouchZone.TopMedia;
                    }
                    else if (normX <= 0.23)
                    {
                        _ptpActiveZone = TouchZone.LeftBrightness;
                    }
                    else if (normX >= 0.77)
                    {
                        _ptpActiveZone = TouchZone.RightVolume;
                    }
                    else
                    {
                        _ptpActiveZone = TouchZone.CenterPad;
                    }
                }

                _ptpLastX = normX;
                _ptpLastY = normY;

                switch (_ptpActiveZone)
                {
                    case TouchZone.TopMedia:
                        if (normY < 0.30)
                        {
                            PrevTile.Background = normX < 0.333 ? TileHoverBrush : TileDefaultBrush;
                            PlayPauseTile.Background = normX is >= 0.333 and <= 0.667 ? TileHoverBrush : TileDefaultBrush;
                            NextTile.Background = normX > 0.667 ? TileHoverBrush : TileDefaultBrush;
                        }
                        else
                        {
                            ResetTileHighlights();
                        }
                        break;

                    case TouchZone.LeftBrightness:
                        ResetTileHighlights();
                        if (_isBrightnessSupported)
                        {
                            double brtRatio = 1.0 - Math.Clamp((normY - 0.23) / 0.74, 0.0, 1.0);
                            SetBrightnessNormalized(brtRatio, activeHighlight: true);
                        }
                        else
                        {
                            ShowReadout("N/A", "BRIGHTNESS");
                        }
                        break;

                    case TouchZone.RightVolume:
                        ResetTileHighlights();
                        double volRatio = 1.0 - Math.Clamp((normY - 0.23) / 0.74, 0.0, 1.0);
                        SetVolumeNormalized(volRatio);
                        break;

                    case TouchZone.CenterPad:
                        ResetTileHighlights();
                        if (_settings.CenterPadBehavior == CenterPadBehavior.HorizontalMediaSeek && !_ptpCenterSwipeFired)
                        {
                            double dx = normX - _ptpStartX;
                            if (Math.Abs(dx) >= 0.20)
                            {
                                _ptpCenterSwipeFired = true;
                                if (dx > 0)
                                {
                                    _mediaService.NextTrack();
                                    ShowReadout("⏭", "NEXT TRACK");
                                }
                                else
                                {
                                    _mediaService.PreviousTrack();
                                    ShowReadout("⏮", "PREVIOUS TRACK");
                                }
                            }
                        }
                        break;
                }
            }
            else if (_ptpWasTouching)
            {
                _ptpWasTouching = false;
                TouchPointer.Opacity = 0;
                UpdateBrightnessVisuals(activeHighlight: false);

                if (_ptpActiveZone == TouchZone.TopMedia && _ptpLastY < 0.30)
                {
                    ResetTileHighlights();
                    if (_ptpLastX < 0.333)
                    {
                        _mediaService.PreviousTrack();
                        ShowReadout("⏮", "PREVIOUS TRACK");
                    }
                    else if (_ptpLastX <= 0.667)
                    {
                        _mediaService.PlayPause();
                        ShowReadout("⏯", "PLAY / PAUSE");
                    }
                    else
                    {
                        _mediaService.NextTrack();
                        ShowReadout("⏭", "NEXT TRACK");
                    }
                }
                else
                {
                    ResetTileHighlights();
                }

                _ptpActiveZone = TouchZone.None;
            }
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        _previewDismissTimer.Stop();
        _readoutHideTimer.Stop();
        _touchpadReader.TouchContactUpdated -= OnPrecisionTouchpadUpdated;
        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
        base.OnClosed(e);
    }
}
