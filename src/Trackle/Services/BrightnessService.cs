using System.Management;
using Trackle.Interop;

namespace Trackle.Services;

public sealed class BrightnessService : IDisposable
{
    private enum BackendKind
    {
        None,
        Wmi,
        DdcCi
    }

    private readonly object _sync = new();
    private BackendKind _activeBackend = BackendKind.None;
    private IntPtr _activeMonitor = IntPtr.Zero;
    private uint _ddcMax = 100;

    private int? _pendingTarget;
    private bool _workerRunning;
    private bool _disposed;

    public bool IsSupported => _activeBackend != BackendKind.None;

    public string BackendLabel => _activeBackend switch
    {
        BackendKind.Wmi => "WMI (Internal Display)",
        BackendKind.DdcCi => "DDC/CI (External Monitor)",
        _ => "Unsupported Display"
    };

    public int CurrentBrightness { get; private set; } = 50;

    public Task<(int Brightness, bool IsSupported)> RefreshForMonitorAsync(IntPtr hMonitor)
    {
        return Task.Run(() =>
        {
            lock (_sync)
            {
                _activeMonitor = hMonitor;
            }

            if (TryReadWmiBrightness(out int wmiLevel))
            {
                lock (_sync)
                {
                    _activeBackend = BackendKind.Wmi;
                    CurrentBrightness = wmiLevel;
                }
                return (wmiLevel, true);
            }

            if (hMonitor != IntPtr.Zero && TryReadDdcBrightness(hMonitor, out int ddcLevel, out uint ddcMax))
            {
                lock (_sync)
                {
                    _activeBackend = BackendKind.DdcCi;
                    _ddcMax = Math.Max(1u, ddcMax);
                    CurrentBrightness = ddcLevel;
                }
                return (ddcLevel, true);
            }

            lock (_sync)
            {
                _activeBackend = BackendKind.None;
            }
            return (CurrentBrightness, false);
        });
    }

    public void SetBrightnessThrottled(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        CurrentBrightness = clamped;

        lock (_sync)
        {
            if (_disposed || _activeBackend == BackendKind.None)
            {
                return;
            }

            _pendingTarget = clamped;
            if (_workerRunning)
            {
                return;
            }

            _workerRunning = true;
        }

        _ = Task.Run(ProcessPendingWritesAsync);
    }

    private async Task ProcessPendingWritesAsync()
    {
        while (true)
        {
            int target;
            BackendKind backend;
            IntPtr monitor;
            uint ddcMax;

            lock (_sync)
            {
                if (_disposed || !_pendingTarget.HasValue)
                {
                    _workerRunning = false;
                    return;
                }

                target = _pendingTarget.Value;
                _pendingTarget = null;
                backend = _activeBackend;
                monitor = _activeMonitor;
                ddcMax = _ddcMax;
            }

            if (backend == BackendKind.Wmi)
            {
                TryWriteWmiBrightness((byte)target);
            }
            else if (backend == BackendKind.DdcCi && monitor != IntPtr.Zero)
            {
                uint rawVal = (uint)Math.Round(target / 100.0 * ddcMax);
                TryWriteDdcBrightness(monitor, rawVal);
            }

            // 30ms debounce/throttle so rapid drags stay silky smooth and never stall hardware.
            await Task.Delay(30).ConfigureAwait(false);
        }
    }

    private static bool TryReadWmiBrightness(out int level)
    {
        level = 50;
        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            var query = new SelectQuery("WmiMonitorBrightness");
            using var searcher = new ManagementObjectSearcher(scope, query);
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    if (obj["CurrentBrightness"] is byte b)
                    {
                        level = Math.Clamp((int)b, 0, 100);
                        return true;
                    }
                }
            }
        }
        catch
        {
            // WMI brightness is unavailable on desktops or unsupported displays.
        }

        return false;
    }

    private static void TryWriteWmiBrightness(byte level)
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            var query = new SelectQuery("WmiMonitorBrightnessMethods");
            using var searcher = new ManagementObjectSearcher(scope, query);
            using var results = searcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    obj.InvokeMethod("WmiSetBrightness", new object[] { 1u, level });
                    return;
                }
            }
        }
        catch
        {
            // Ignore transient WMI failures.
        }
    }

    private static bool TryReadDdcBrightness(IntPtr hMonitor, out int percent, out uint maxVal)
    {
        percent = 50;
        maxVal = 100;

        if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
        {
            return false;
        }

        var monitors = new NativeMethods.PHYSICAL_MONITOR[count];
        if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
        {
            return false;
        }

        try
        {
            foreach (var mon in monitors)
            {
                if (NativeMethods.GetVCPFeatureAndVCPFeatureReply(
                    mon.hPhysicalMonitor,
                    NativeMethods.VCP_BRIGHTNESS,
                    out _,
                    out uint current,
                    out uint maximum) && maximum > 0)
                {
                    maxVal = maximum;
                    percent = (int)Math.Clamp(Math.Round(current * 100.0 / maximum), 0, 100);
                    return true;
                }
            }
        }
        catch
        {
            // Monitor does not support DDC/CI.
        }
        finally
        {
            NativeMethods.DestroyPhysicalMonitors(count, monitors);
        }

        return false;
    }

    private static void TryWriteDdcBrightness(IntPtr hMonitor, uint value)
    {
        if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
        {
            return;
        }

        var monitors = new NativeMethods.PHYSICAL_MONITOR[count];
        if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
        {
            return;
        }

        try
        {
            foreach (var mon in monitors)
            {
                NativeMethods.SetVCPFeature(mon.hPhysicalMonitor, NativeMethods.VCP_BRIGHTNESS, value);
            }
        }
        catch
        {
            // Ignore DDC/CI write errors.
        }
        finally
        {
            NativeMethods.DestroyPhysicalMonitors(count, monitors);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _pendingTarget = null;
        }
    }
}

