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
    private const double BaseFrameWidth = 420.0;
    private const double BaseFrameHeight = 260.0;
    private const double ShadowMargin = 20.0;

    private static readonly SolidColorBrush TileDefaultBrush = new(System.Windows.Media.Color.FromRgb(0x2A, 0x2A, 0x2E));
    private static readonly SolidColorBrush TileHoverBrush = new(System.Windows.Media.Color.FromRgb(0x3A, 0x3A, 0x40));
    private static readonly SolidColorBrush TilePressedBrush = new(System.Windows.Media.Color.FromRgb(0x48, 0x48, 0x52));
    private static readonly SolidColorBrush VolumeActiveBrush = new(System.Windows.Media.Color.FromRgb(0x3B, 0x82, 0xF6));
    private static readonly SolidColorBrush VolumeMutedBrush = new(System.Windows.Media.Color.FromRgb(0x4B, 0x55, 0x63));
    private static readonly SolidColorBrush BrightnessRestBrush = new(System.Windows.Media.Color.FromRgb(0x52, 0x52, 0x5B));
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
    private bool _ptpWasTouching;
    private double _ptpStartX;
    private double _ptpLastX;
    private double _ptpLastY;
    private bool _ptpCenterSwipeFired;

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
            Interval = TimeSpan.FromMilliseconds(550)
        };
        _readoutHideTimer.Tick += (_, _) =>
        {
            _readoutHideTimer.Stop();
            FadeReadout(false);
        };

        _touchpadReader.TouchContactUpdated += OnPrecisionTouchpadUpdated;

        ApplySettings(_settings);
        Loaded += (_, _) =>
        {
            UpdateVolumeVisuals();
            UpdateBrightnessVisuals(showThumb: false);
        };
    }

    public void EnsureInitializedHidden()
    {
        // Force handle creation and attach Win32 styles + Raw Input without flashing on screen.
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

        if (_isVisibleState)
        {
            RootHost.Opacity = _settings.Opacity;
            UpdateVolumeVisuals();
            UpdateBrightnessVisuals(showThumb: _isDraggingBrightness);
        }
    }

    public void ShowAtTriggerPoint(int cursorX, int cursorY)
    {
        var cursorPx = new NativeMethods.POINT { X = cursorX, Y = cursorY };
        _isVisibleState = true;
        _isDraggingVolume = false;
        _isDraggingBrightness = false;
        _isDraggingCenter = false;
        _ptpWasTouching = false;
        _ptpCenterSwipeFired = false;

        PositionOnActiveMonitor(cursorPx);

        // Read audio state synchronously (instant COM call).
        var (volume, isMuted, _) = _audioService.GetState();
        _currentVolume = volume;
        _isMuted = isMuted;

        // Show immediately with smooth 110ms fade-in + subtle scale.
        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        UpdateVolumeVisuals();
        UpdateBrightnessVisuals(showThumb: false);

        AnimateShow();

        // Refresh brightness asynchronously for the active monitor so UI thread is never blocked.
        IntPtr hMonitor = NativeMethods.MonitorFromPoint(cursorPx, NativeMethods.MONITOR_DEFAULTTONEAREST);
        _ = RefreshBrightnessAsync(hMonitor);

        // Enable Precision Touchpad 1:1 capture if selected and supported.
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

            BrightnessRailHost.Opacity = supported ? 1.0 : 0.35;
            BrightnessRailHost.Cursor = supported ? System.Windows.Input.Cursors.SizeNS : System.Windows.Input.Cursors.No;
            BrightnessRailHost.ToolTip = supported
                ? $"Brightness ({_brightnessService.BackendLabel})"
                : "Brightness control is not supported on this monitor";

            UpdateBrightnessVisuals(showThumb: _isDraggingBrightness);
        });
    }

    public void DismissHud()
    {
        if (!_isVisibleState)
        {
            return;
        }

        _isVisibleState = false;
        _isDraggingVolume = false;
        _isDraggingBrightness = false;
        _isDraggingCenter = false;
        _touchpadReader.SetCapturing(false);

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

        double dpiScale = 1.0;
        if (NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
        {
            dpiScale = dpiX / 96.0;
        }

        double workLeft = 0, workTop = 0, workRight = SystemParameters.WorkArea.Right, workBottom = SystemParameters.WorkArea.Bottom;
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
            case HudPosition.BottomCenter:
                targetLeft = workLeft + ((workRight - workLeft - Width) / 2.0);
                targetTop = workBottom - Height - 28.0;
                break;

            case HudPosition.CenterOfScreen:
                targetLeft = workLeft + ((workRight - workLeft - Width) / 2.0);
                targetTop = workTop + ((workBottom - workTop - Height) / 2.0);
                break;

            case HudPosition.NearCursor:
            default:
                // Center the neutral pad directly over the cursor so starting a gesture is effortless.
                targetLeft = cursorDipX - (Width / 2.0);
                targetTop = cursorDipY - (Height * 0.56);
                break;
        }

        // Clamp inside active monitor work area.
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
        var anim = new DoubleAnimation(visible ? 1.0 : 0.0, TimeSpan.FromMilliseconds(visible ? 80 : 180));
        ReadoutPanel.BeginAnimation(OpacityProperty, anim);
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

        // Position thumb knob centered horizontally at the top edge of the fill level.
        double thumbSize = VolumeThumbGroup.Width;
        double thumbCenterY = trackHeight - fillHeight;
        thumbCenterY = Math.Clamp(thumbCenterY, thumbSize / 2.0, trackHeight - (thumbSize / 2.0));

        Canvas.SetLeft(VolumeThumbGroup, (trackWidth - thumbSize) / 2.0);
        Canvas.SetTop(VolumeThumbGroup, thumbCenterY - (thumbSize / 2.0));
        VolumeThumbHalo.Fill = _isMuted
            ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x38, 0x9C, 0xA3, 0xAF))
            : new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x52, 0x93, 0xC5, 0xFD));

        // Update speaker icon state.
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

    private void UpdateBrightnessVisuals(bool showThumb)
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
        BrightnessFill.Background = showThumb ? BrightnessActiveBrush : BrightnessRestBrush;

        double thumbSize = BrightnessThumbGroup.Width;
        double thumbCenterY = trackHeight - fillHeight;
        thumbCenterY = Math.Clamp(thumbCenterY, thumbSize / 2.0, trackHeight - (thumbSize / 2.0));

        Canvas.SetLeft(BrightnessThumbGroup, (trackWidth - thumbSize) / 2.0);
        Canvas.SetTop(BrightnessThumbGroup, thumbCenterY - (thumbSize / 2.0));

        var thumbAnim = new DoubleAnimation(showThumb && _isBrightnessSupported ? 1.0 : 0.0, TimeSpan.FromMilliseconds(90));
        BrightnessThumbGroup.BeginAnimation(OpacityProperty, thumbAnim);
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
        ShowReadout("⏮", "PREVIOUS");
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
        ShowReadout("⏭", "NEXT");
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
            UpdateBrightnessVisuals(showThumb: false);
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
        SetBrightnessNormalized(_currentBrightness + step, showThumb: true);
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
        SetBrightnessNormalized(ratio, showThumb: true);
    }

    private void SetBrightnessNormalized(double ratio, bool showThumb)
    {
        _currentBrightness = Math.Clamp(ratio, 0.0, 1.0);
        int pct = (int)Math.Round(_currentBrightness * 100);
        _brightnessService.SetBrightnessThrottled(pct);
        UpdateBrightnessVisuals(showThumb: showThumb);
        ShowReadout($"{pct}%", "BRIGHTNESS");
    }

    // --- Center Pad Handlers (Neutral Dead Zone / Optional Horizontal Seek) ---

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
                ShowReadout("⏭", "NEXT");
            }
            else
            {
                _mediaService.PreviousTrack();
                ShowReadout("⏮", "PREVIOUS");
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

    // --- Precision Touchpad 1:1 Absolute Mapping ---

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
                if (!_ptpWasTouching)
                {
                    _ptpWasTouching = true;
                    _ptpStartX = normX;
                    _ptpCenterSwipeFired = false;
                }

                _ptpLastX = normX;
                _ptpLastY = normY;

                // Top Row (~24% height): highlight targeted media button
                if (normY < 0.24)
                {
                    PrevTile.Background = normX < 0.33 ? TileHoverBrush : TileDefaultBrush;
                    PlayPauseTile.Background = normX is >= 0.33 and <= 0.67 ? TileHoverBrush : TileDefaultBrush;
                    NextTile.Background = normX > 0.67 ? TileHoverBrush : TileDefaultBrush;
                    return;
                }

                ResetTileHighlights();

                double railRatio = 1.0 - Math.Clamp((normY - 0.24) / 0.76, 0.0, 1.0);

                // Left Edge (~17% width): Screen Brightness
                if (normX <= 0.17)
                {
                    if (_isBrightnessSupported)
                    {
                        SetBrightnessNormalized(railRatio, showThumb: true);
                    }
                    return;
                }

                // Right Edge (~17% width): Master Volume
                if (normX >= 0.83)
                {
                    SetVolumeNormalized(railRatio);
                    return;
                }

                // Center Zone: Optional horizontal media seek
                if (_settings.CenterPadBehavior == CenterPadBehavior.HorizontalMediaSeek && !_ptpCenterSwipeFired)
                {
                    double dx = normX - _ptpStartX;
                    if (Math.Abs(dx) >= 0.22)
                    {
                        _ptpCenterSwipeFired = true;
                        if (dx > 0)
                        {
                            _mediaService.NextTrack();
                            ShowReadout("⏭", "NEXT");
                        }
                        else
                        {
                            _mediaService.PreviousTrack();
                            ShowReadout("⏮", "PREVIOUS");
                        }
                    }
                }
            }
            else if (_ptpWasTouching)
            {
                _ptpWasTouching = false;
                UpdateBrightnessVisuals(showThumb: false);

                // Finger lifted in Top Row -> fire media action
                if (_ptpLastY < 0.24)
                {
                    ResetTileHighlights();
                    if (_ptpLastX < 0.33)
                    {
                        _mediaService.PreviousTrack();
                        ShowReadout("⏮", "PREVIOUS");
                    }
                    else if (_ptpLastX <= 0.67)
                    {
                        _mediaService.PlayPause();
                        ShowReadout("⏯", "PLAY / PAUSE");
                    }
                    else
                    {
                        _mediaService.NextTrack();
                        ShowReadout("⏭", "NEXT");
                    }
                }
            }
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        _touchpadReader.TouchContactUpdated -= OnPrecisionTouchpadUpdated;
        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
        base.OnClosed(e);
    }
}

