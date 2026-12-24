using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Trackle.Interop;

public sealed class PrecisionTouchpadReader : IDisposable
{
    private sealed class DeviceCalibration
    {
        public required byte[] PreparsedData { get; init; }
        public int XMin { get; init; }
        public int XMax { get; init; }
        public int YMin { get; init; }
        public int YMax { get; init; }
        public ushort XLinkCollection { get; init; }
        public ushort YLinkCollection { get; init; }
        public ushort ContactCountLinkCollection { get; init; }
        public bool HasContactCount { get; init; }
    }

    private readonly Dictionary<IntPtr, DeviceCalibration?> _deviceCache = new();
    private HwndSource? _hwndSource;
    private bool _isRegistered;
    private bool _isCapturing;
    private bool _disposed;

    public bool IsPrecisionTouchpadAvailable { get; private set; }

    public bool IsFingerTouching { get; private set; }

    public event Action<double, double, bool>? TouchContactUpdated;

    public PrecisionTouchpadReader()
    {
        IsPrecisionTouchpadAvailable = DetectPrecisionTouchpad();
    }

    public void Attach(HwndSource hwndSource)
    {
        if (_hwndSource != null)
        {
            return;
        }

        _hwndSource = hwndSource;
        _hwndSource.AddHook(WndProc);

        if (IsPrecisionTouchpadAvailable)
        {
            var devices = new[]
            {
                new NativeMethods.RAWINPUTDEVICE
                {
                    usUsagePage = NativeMethods.HID_USAGE_PAGE_DIGITIZER,
                    usUsage = NativeMethods.HID_USAGE_DIGITIZER_TOUCH_PAD,
                    dwFlags = NativeMethods.RIDEV_INPUTSINK,
                    hwndTarget = hwndSource.Handle
                }
            };

            _isRegistered = NativeMethods.RegisterRawInputDevices(
                devices,
                (uint)devices.Length,
                (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>());
        }
    }

    public void SetCapturing(bool capturing)
    {
        _isCapturing = capturing && _isRegistered && IsPrecisionTouchpadAvailable;
        if (!_isCapturing)
        {
            IsFingerTouching = false;
        }
    }

    private static bool DetectPrecisionTouchpad()
    {
        uint deviceCount = 0;
        uint structSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICELIST>();

        if (NativeMethods.GetRawInputDeviceList(null, ref deviceCount, structSize) != 0 || deviceCount == 0)
        {
            return false;
        }

        var list = new NativeMethods.RAWINPUTDEVICELIST[deviceCount];
        if (NativeMethods.GetRawInputDeviceList(list, ref deviceCount, structSize) == uint.MaxValue)
        {
            return false;
        }

        uint infoSize = (uint)Marshal.SizeOf<NativeMethods.RID_DEVICE_INFO>();
        IntPtr infoBuffer = Marshal.AllocHGlobal((int)infoSize);
        try
        {
            foreach (var dev in list)
            {
                if (dev.dwType != NativeMethods.RIM_TYPEHID)
                {
                    continue;
                }

                Marshal.WriteInt32(infoBuffer, (int)infoSize);
                uint size = infoSize;
                if (NativeMethods.GetRawInputDeviceInfo(dev.hDevice, NativeMethods.RIDI_DEVICEINFO, infoBuffer, ref size) != uint.MaxValue)
                {
                    var info = Marshal.PtrToStructure<NativeMethods.RID_DEVICE_INFO>(infoBuffer);
                    if (info.hid.usUsagePage == NativeMethods.HID_USAGE_PAGE_DIGITIZER &&
                        info.hid.usUsage == NativeMethods.HID_USAGE_DIGITIZER_TOUCH_PAD)
                    {
                        return true;
                    }
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(infoBuffer);
        }

        return false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_INPUT && _isCapturing)
        {
            ProcessRawInput(lParam);
        }

        return IntPtr.Zero;
    }

    private void ProcessRawInput(IntPtr hRawInput)
    {
        uint headerSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUTHEADER>();
        uint dataSize = 0;

        if (NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, IntPtr.Zero, ref dataSize, headerSize) != 0 || dataSize == 0)
        {
            return;
        }

        IntPtr buffer = Marshal.AllocHGlobal((int)dataSize);
        try
        {
            if (NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, buffer, ref dataSize, headerSize) != dataSize)
            {
                return;
            }

            var header = Marshal.PtrToStructure<NativeMethods.RAWINPUTHEADER>(buffer);
            if (header.dwType != NativeMethods.RIM_TYPEHID)
            {
                return;
            }

            var calibration = GetOrLoadCalibration(header.hDevice);
            if (calibration == null)
            {
                return;
            }

            IntPtr rawHidPtr = IntPtr.Add(buffer, (int)headerSize);
            var rawHid = Marshal.PtrToStructure<NativeMethods.RAWHID>(rawHidPtr);
            if (rawHid.dwSizeHid == 0 || rawHid.dwCount == 0)
            {
                return;
            }

            IntPtr reportBasePtr = IntPtr.Add(rawHidPtr, Marshal.SizeOf<NativeMethods.RAWHID>());
            byte[] report = new byte[rawHid.dwSizeHid];
            ushort[] buttonUsages = new ushort[16];

            GCHandle preparsedHandle = GCHandle.Alloc(calibration.PreparsedData, GCHandleType.Pinned);
            try
            {
                IntPtr preparsedPtr = preparsedHandle.AddrOfPinnedObject();

                for (uint idx = 0; idx < rawHid.dwCount; idx++)
                {
                    IntPtr singleReportPtr = IntPtr.Add(reportBasePtr, (int)(idx * rawHid.dwSizeHid));
                    Marshal.Copy(singleReportPtr, report, 0, (int)rawHid.dwSizeHid);

                    int xStatus = NativeMethods.HidP_GetUsageValue(
                        0,
                        NativeMethods.HID_USAGE_PAGE_GENERIC,
                        calibration.XLinkCollection,
                        NativeMethods.HID_USAGE_GENERIC_X,
                        out uint rawX,
                        preparsedPtr,
                        report,
                        rawHid.dwSizeHid);

                    int yStatus = NativeMethods.HidP_GetUsageValue(
                        0,
                        NativeMethods.HID_USAGE_PAGE_GENERIC,
                        calibration.YLinkCollection,
                        NativeMethods.HID_USAGE_GENERIC_Y,
                        out uint rawY,
                        preparsedPtr,
                        report,
                        rawHid.dwSizeHid);

                    if (xStatus != NativeMethods.HIDP_STATUS_SUCCESS || yStatus != NativeMethods.HIDP_STATUS_SUCCESS)
                    {
                        continue;
                    }

                    // Determine whether Finger 1 TipSwitch (0x42) is active in its link collection.
                    uint usageCount = (uint)buttonUsages.Length;
                    int btnStatus = NativeMethods.HidP_GetUsages(
                        0,
                        NativeMethods.HID_USAGE_PAGE_DIGITIZER,
                        calibration.XLinkCollection,
                        buttonUsages,
                        ref usageCount,
                        preparsedPtr,
                        report,
                        rawHid.dwSizeHid);

                    bool tipDown = false;
                    if (btnStatus == NativeMethods.HIDP_STATUS_SUCCESS)
                    {
                        for (uint u = 0; u < usageCount; u++)
                        {
                            if (buttonUsages[u] == NativeMethods.HID_USAGE_DIGITIZER_TIP_SWITCH)
                            {
                                tipDown = true;
                                break;
                            }
                        }
                    }
                    else if (calibration.HasContactCount)
                    {
                        int ccStatus = NativeMethods.HidP_GetUsageValue(
                            0,
                            NativeMethods.HID_USAGE_PAGE_DIGITIZER,
                            calibration.ContactCountLinkCollection,
                            NativeMethods.HID_USAGE_DIGITIZER_CONTACT_COUNT,
                            out uint contactCount,
                            preparsedPtr,
                            report,
                            rawHid.dwSizeHid);

                        tipDown = ccStatus == NativeMethods.HIDP_STATUS_SUCCESS && contactCount > 0;
                    }

                    double xRange = Math.Max(1.0, calibration.XMax - calibration.XMin);
                    double yRange = Math.Max(1.0, calibration.YMax - calibration.YMin);
                    double normX = Math.Clamp(((int)rawX - calibration.XMin) / xRange, 0.0, 1.0);
                    double normY = Math.Clamp(((int)rawY - calibration.YMin) / yRange, 0.0, 1.0);

                    IsFingerTouching = tipDown;
                    TouchContactUpdated?.Invoke(normX, normY, tipDown);
                }
            }
            finally
            {
                preparsedHandle.Free();
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private DeviceCalibration? GetOrLoadCalibration(IntPtr hDevice)
    {
        if (_deviceCache.TryGetValue(hDevice, out var cached))
        {
            return cached;
        }

        return LoadCalibrationCore(hDevice);
    }

    private DeviceCalibration? LoadCalibrationCore(IntPtr hDevice)
    {
        uint preparsedSize = 0;
        if (NativeMethods.GetRawInputDeviceInfo(hDevice, NativeMethods.RIDI_PREPARSEDDATA, IntPtr.Zero, ref preparsedSize) != 0 || preparsedSize == 0)
        {
            _deviceCache[hDevice] = null;
            return null;
        }

        byte[] preparsedData = new byte[preparsedSize];
        GCHandle handle = GCHandle.Alloc(preparsedData, GCHandleType.Pinned);
        try
        {
            IntPtr ptr = handle.AddrOfPinnedObject();
            if (NativeMethods.GetRawInputDeviceInfo(hDevice, NativeMethods.RIDI_PREPARSEDDATA, ptr, ref preparsedSize) == uint.MaxValue)
            {
                _deviceCache[hDevice] = null;
                return null;
            }

            if (NativeMethods.HidP_GetCaps(ptr, out var caps) != NativeMethods.HIDP_STATUS_SUCCESS)
            {
                _deviceCache[hDevice] = null;
                return null;
            }

            // Ensure this device is actually the Precision Touchpad collection (0x0D / 0x05)
            if (caps.UsagePage != NativeMethods.HID_USAGE_PAGE_DIGITIZER ||
                caps.Usage != NativeMethods.HID_USAGE_DIGITIZER_TOUCH_PAD)
            {
                _deviceCache[hDevice] = null;
                return null;
            }

            ushort valueCapsCount = caps.NumberInputValueCaps;
            if (valueCapsCount == 0)
            {
                _deviceCache[hDevice] = null;
                return null;
            }

            var valueCaps = new NativeMethods.HIDP_VALUE_CAPS[valueCapsCount];
            if (NativeMethods.HidP_GetValueCaps(0, valueCaps, ref valueCapsCount, ptr) != NativeMethods.HIDP_STATUS_SUCCESS)
            {
                _deviceCache[hDevice] = null;
                return null;
            }

            bool foundX = false, foundY = false, foundContactCount = false;
            int xMin = 0, xMax = 1, yMin = 0, yMax = 1;
            ushort xLink = 0, yLink = 0, ccLink = 0;

            for (int i = 0; i < valueCapsCount; i++)
            {
                var vc = valueCaps[i];
                if (vc.UsagePage == NativeMethods.HID_USAGE_PAGE_GENERIC && vc.UsageMin == NativeMethods.HID_USAGE_GENERIC_X && !foundX)
                {
                    foundX = true;
                    xMin = vc.LogicalMin;
                    xMax = vc.LogicalMax > vc.LogicalMin ? vc.LogicalMax : 4095;
                    xLink = vc.LinkCollection;
                }
                else if (vc.UsagePage == NativeMethods.HID_USAGE_PAGE_GENERIC && vc.UsageMin == NativeMethods.HID_USAGE_GENERIC_Y && !foundY)
                {
                    foundY = true;
                    yMin = vc.LogicalMin;
                    yMax = vc.LogicalMax > vc.LogicalMin ? vc.LogicalMax : 4095;
                    yLink = vc.LinkCollection;
                }
                else if (vc.UsagePage == NativeMethods.HID_USAGE_PAGE_DIGITIZER && vc.UsageMin == NativeMethods.HID_USAGE_DIGITIZER_CONTACT_COUNT && !foundContactCount)
                {
                    foundContactCount = true;
                    ccLink = vc.LinkCollection;
                }
            }

            if (!foundX || !foundY)
            {
                _deviceCache[hDevice] = null;
                return null;
            }

            var cal = new DeviceCalibration
            {
                PreparsedData = preparsedData,
                XMin = xMin,
                XMax = xMax,
                YMin = yMin,
                YMax = yMax,
                XLinkCollection = xLink,
                YLinkCollection = yLink,
                ContactCountLinkCollection = ccLink,
                HasContactCount = foundContactCount
            };

            _deviceCache[hDevice] = cal;
            return cal;
        }
        finally
        {
            handle.Free();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _isCapturing = false;
        IsFingerTouching = false;

        if (_isRegistered && _hwndSource != null)
        {
            var devices = new[]
            {
                new NativeMethods.RAWINPUTDEVICE
                {
                    usUsagePage = NativeMethods.HID_USAGE_PAGE_DIGITIZER,
                    usUsage = NativeMethods.HID_USAGE_DIGITIZER_TOUCH_PAD,
                    dwFlags = NativeMethods.RIDEV_REMOVE,
                    hwndTarget = IntPtr.Zero
                }
            };
            NativeMethods.RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>());
            _isRegistered = false;
        }

        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        _deviceCache.Clear();
    }
}
