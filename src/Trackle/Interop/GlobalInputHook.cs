using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Trackle.Models;

namespace Trackle.Interop;

public sealed class GlobalInputHook : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly NativeMethods.LowLevelHookProc _keyboardProc;
    private readonly NativeMethods.LowLevelHookProc _mouseProc;

    private IntPtr _keyboardHookId = IntPtr.Zero;
    private IntPtr _mouseHookId = IntPtr.Zero;

    private bool _isEnabled = true;
    private TriggerModifier _triggerModifier = TriggerModifier.LeftAlt;

    private bool _isHudActive;
    private bool _altGestureConsumed;
    private bool _swallowNextLeftUp;
    private bool _disposed;

    public event Action<int, int>? HudActivated;
    public event Action? HudDeactivated;

    public GlobalInputHook(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
    }

    public void Configure(bool isEnabled, TriggerModifier triggerModifier)
    {
        _isEnabled = isEnabled;
        _triggerModifier = triggerModifier;
        if (!isEnabled && _isHudActive)
        {
            _isHudActive = false;
            _altGestureConsumed = false;
            _swallowNextLeftUp = false;
            _dispatcher.BeginInvoke(() => HudDeactivated?.Invoke());
        }
    }

    public void Start()
    {
        if (_keyboardHookId != IntPtr.Zero || _mouseHookId != IntPtr.Zero)
        {
            return;
        }

        using var process = Process.GetCurrentProcess();
        using var module = process.MainModule;
        IntPtr moduleHandle = NativeMethods.GetModuleHandle(module?.ModuleName);

        _keyboardHookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
        _mouseHookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
    }

    public void NotifyHudClosedExternally()
    {
        _isHudActive = false;
        _swallowNextLeftUp = false;
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            var kb = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            ushort vk = (ushort)kb.vkCode;

            bool isKeyUp = msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP;

            if (isKeyUp && IsRelevantModifierKey(vk))
            {
                if (_isHudActive || _altGestureConsumed)
                {
                    // Mask Alt release so Windows does not focus the active window's menu bar.
                    if (vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU)
                    {
                        NativeMethods.SendMaskedKey();
                    }

                    bool wasActive = _isHudActive;
                    _isHudActive = false;
                    _altGestureConsumed = false;
                    _swallowNextLeftUp = false;

                    if (wasActive)
                    {
                        _dispatcher.BeginInvoke(() => HudDeactivated?.Invoke());
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _isEnabled)
        {
            int msg = wParam.ToInt32();

            if (msg == NativeMethods.WM_LBUTTONDOWN)
            {
                if (!_isHudActive && IsTriggerModifierHeld())
                {
                    var ms = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                    _isHudActive = true;
                    _altGestureConsumed = true;
                    _swallowNextLeftUp = true;

                    // Pre-emptively inject masked key so Windows cancels menu activation.
                    NativeMethods.SendMaskedKey();

                    int ptX = ms.pt.X;
                    int ptY = ms.pt.Y;
                    _dispatcher.BeginInvoke(() => HudActivated?.Invoke(ptX, ptY));

                    // Swallow the activation click so the underlying app is never disturbed.
                    return (IntPtr)1;
                }
            }
            else if (msg == NativeMethods.WM_LBUTTONUP && _swallowNextLeftUp)
            {
                _swallowNextLeftUp = false;
                return (IntPtr)1;
            }
        }

        return NativeMethods.CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    private bool IsTriggerModifierHeld()
    {
        bool leftAlt = IsKeyDown(NativeMethods.VK_LMENU);
        bool rightAlt = IsKeyDown(NativeMethods.VK_RMENU);
        bool anyCtrl = IsKeyDown(NativeMethods.VK_LCONTROL) || IsKeyDown(NativeMethods.VK_RCONTROL);

        return _triggerModifier switch
        {
            TriggerModifier.LeftAlt => leftAlt && !anyCtrl,
            TriggerModifier.RightAlt => rightAlt && !anyCtrl,
            TriggerModifier.AnyAlt => (leftAlt || rightAlt) && !anyCtrl,
            TriggerModifier.AltCtrl => (leftAlt || rightAlt) && anyCtrl,
            _ => leftAlt
        };
    }

    private bool IsRelevantModifierKey(ushort vk) => _triggerModifier switch
    {
        TriggerModifier.LeftAlt => vk == NativeMethods.VK_LMENU,
        TriggerModifier.RightAlt => vk == NativeMethods.VK_RMENU,
        TriggerModifier.AnyAlt => vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU,
        TriggerModifier.AltCtrl => vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU ||
                                   vk == NativeMethods.VK_LCONTROL || vk == NativeMethods.VK_RCONTROL,
        _ => vk == NativeMethods.VK_LMENU
    };

    private static bool IsKeyDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_keyboardHookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHookId);
            _keyboardHookId = IntPtr.Zero;
        }

        if (_mouseHookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHookId);
            _mouseHookId = IntPtr.Zero;
        }
    }
}

