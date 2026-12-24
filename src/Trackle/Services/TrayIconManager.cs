using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Trackle.Interop;

namespace Trackle.Services;

public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _enableItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly Icon _trayIcon;
    private bool _disposed;

    public event Action? PreviewHudRequested;
    public event Action<bool>? ToggleEnabledRequested;
    public event Action? OpenSettingsRequested;
    public event Action<bool>? ToggleStartupRequested;
    public event Action? ExitRequested;

    public TrayIconManager(bool initiallyEnabled, bool startupEnabled)
    {
        _trayIcon = CreateMonochromeTrackleIcon();

        _menu = new ContextMenuStrip();

        var previewItem = new ToolStripMenuItem("Preview Control Pad");
        previewItem.Click += (_, _) => PreviewHudRequested?.Invoke();

        _enableItem = new ToolStripMenuItem(initiallyEnabled ? "Pause Gestures" : "Enable Gestures")
        {
            Checked = initiallyEnabled
        };
        _enableItem.Click += (_, _) =>
        {
            bool next = !_enableItem.Checked;
            UpdateEnabledState(next);
            ToggleEnabledRequested?.Invoke(next);
        };

        var settingsItem = new ToolStripMenuItem("Settings...");
        settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke();

        _startupItem = new ToolStripMenuItem("Start with Windows")
        {
            Checked = startupEnabled
        };
        _startupItem.Click += (_, _) =>
        {
            bool next = !_startupItem.Checked;
            _startupItem.Checked = next;
            ToggleStartupRequested?.Invoke(next);
        };

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _menu.Items.Add(previewItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_enableItem);
        _menu.Items.Add(settingsItem);
        _menu.Items.Add(_startupItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "Trackle — Hold Alt for Control Pad",
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenSettingsRequested?.Invoke();
    }

    public void ShowBackgroundHint()
    {
        _notifyIcon.ShowBalloonTip(
            2500,
            "Trackle is active",
            "Hold Alt anywhere to bring up the Control Pad.",
            ToolTipIcon.None);
    }

    public void UpdateEnabledState(bool isEnabled)
    {
        _enableItem.Checked = isEnabled;
        _enableItem.Text = isEnabled ? "Pause Gestures" : "Enable Gestures";
        _notifyIcon.Text = isEnabled
            ? "Trackle — Hold Alt for Control Pad"
            : "Trackle (Paused)";
    }

    public void UpdateStartupState(bool isStartupEnabled)
    {
        _startupItem.Checked = isStartupEnabled;
    }

    private static Icon CreateMonochromeTrackleIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var basePen = new Pen(Color.FromArgb(200, 255, 255, 255), 3.2f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawLine(basePen, 5f, 24f, 27f, 24f);

            using var loopPen = new Pen(Color.White, 3.0f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };

            using var path = new GraphicsPath();
            path.AddBezier(
                new PointF(6f, 18f),
                new PointF(14f, 18f),
                new PointF(17f, 8f),
                new PointF(13f, 8f));
            path.AddBezier(
                new PointF(13f, 8f),
                new PointF(9f, 8f),
                new PointF(11f, 18f),
                new PointF(22f, 14f));
            g.DrawPath(loopPen, path);

            using var dotBrush = new SolidBrush(Color.White);
            g.FillEllipse(dotBrush, 20f, 10.5f, 5.5f, 5.5f);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _trayIcon.Dispose();
    }
}
