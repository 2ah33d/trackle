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
    private readonly DispatcherTimer _holdTimer;

    private IntPtr _keyboardHookId = IntPtr.Zero;
    private IntPtr _mouseHookId = IntPtr.Zero;

    private bool _isEnabled = true;
    private TriggerAction _triggerAction = TriggerAction.HoldAltOnly;
    private TriggerModifier _triggerModifier = TriggerModifier.AnyAlt;
    private Func<bool>? _shouldLockTouchpadCursor;

    private bool _isHudActive;
    private bool _altGestureConsumed;
    private bool _swallowNextLeftUp;
    private bool _otherKeyPressedDuringHold;
    private bool _disposed;

    public event Action<int, int>? HudActivated;
    public event Action? HudDeactivated;

    public GlobalInputHook(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;

        _holdTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        _holdTimer.Tick += OnHoldTimerTick;
    }

    public void SetTouchpadCursorLockPredicate(Func<bool> predicate)
    {
        _shouldLockTouchpadCursor = predicate;
    }

    public void Configure(bool isEnabled, TriggerAction triggerAction, TriggerModifier triggerModifier)
    {
        _isEnabled = isEnabled;
        _triggerAction = triggerAction;
        _triggerModifier = triggerModifier;

        if (!isEnabled)
        {
            _holdTimer.Stop();
            if (_isHudActive)
            {
                _isHudActive = false;
                _altGestureConsumed = false;
                _swallowNextLeftUp = false;
                _dispatcher.BeginInvoke(() => HudDeactivated?.Invoke());
            }
        }
    }

    public void MarkGestureInteracted()
    {
        _altGestureConsumed = true;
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

    private void OnHoldTimerTick(object? sender, EventArgs e)
    {
        _holdTimer.Stop();

        if (!_isEnabled || _isHudActive || _otherKeyPressedDuringHold || _triggerAction != TriggerAction.HoldAltOnly)
        {
            return;
        }

        if (IsTriggerModifierHeld())
        {
            _isHudActive = true;
            _altGestureConsumed = true;
            NativeMethods.SendMaskedKey();

            NativeMethods.GetCursorPos(out var pt);
            HudActivated?.Invoke(pt.X, pt.Y);
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _isEnabled)
        {
            int msg = wParam.ToInt32();
            var kb = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            ushort vk = (ushort)kb.vkCode;

            // Ignore our own synthetic masked key event (0xE8)
            if (vk == NativeMethods.VK_MASK_UNASSIGNED)
            {
                return NativeMethods.CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
            }

            bool isKeyDown = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
            bool isKeyUp = msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP;

            if (isKeyDown)
            {
                if (IsModifierKey(vk))
                {
                    if (_triggerAction == TriggerAction.HoldAltOnly &&
                        !_isHudActive &&
                        !_otherKeyPressedDuringHold &&
                        !_holdTimer.IsEnabled &&
                        WillSatisfyModifierOnDown(vk))
                    {
                        _dispatcher.BeginInvoke(() =>
                        {
                            if (!_isHudActive && !_otherKeyPressedDuringHold)
                            {
                                _holdTimer.Stop();
                                _holdTimer.Start();
                            }
                        });
                    }
                }
                else
                {
                    // Another key was pressed (e.g., Alt+Tab, Alt+F4, Alt+Space) -> cancel hold trigger
                    // and dismiss HUD if open so native Windows shortcuts work seamlessly.
                    _otherKeyPressedDuringHold = true;
                    _dispatcher.BeginInvoke(() => _holdTimer.Stop());

                    if (_isHudActive)
                    {
                        _isHudActive = false;
                        _altGestureConsumed = false;
                        _swallowNextLeftUp = false;
                        _dispatcher.BeginInvoke(() => HudDeactivated?.Invoke());
                    }
                }
            }
            else if (isKeyUp && IsRelevantModifierKey(vk))
            {
                _otherKeyPressedDuringHold = false;
                _dispatcher.BeginInvoke(() => _holdTimer.Stop());

                if (_isHudActive || _altGestureConsumed)
                {
                    if (vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU || vk == NativeMethods.VK_MENU)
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

            // While HUD is open and finger is actively touching the Precision Touchpad in 1:1 mode,
            // keep the desktop cursor locked in place and swallow accidental touchpad tap-clicks.
            if (_isHudActive && _shouldLockTouchpadCursor != null && _shouldLockTouchpadCursor())
            {
                if (msg == NativeMethods.WM_MOUSEMOVE ||
                    msg == NativeMethods.WM_LBUTTONDOWN ||
                    msg == NativeMethods.WM_LBUTTONUP)
                {
                    return (IntPtr)1;
                }
            }

            if (msg == NativeMethods.WM_LBUTTONDOWN)
            {
                if (!_isHudActive && IsTriggerModifierHeld())
                {
                    var ms = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                    _isHudActive = true;
                    _altGestureConsumed = true;
                    _swallowNextLeftUp = true;
                    _dispatcher.BeginInvoke(() => _holdTimer.Stop());

                    NativeMethods.SendMaskedKey();

                    int ptX = ms.pt.X;
                    int ptY = ms.pt.Y;
                    _dispatcher.BeginInvoke(() => HudActivated?.Invoke(ptX, ptY));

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

    private static bool IsModifierKey(ushort vk) =>
        vk == NativeMethods.VK_LMENU ||
        vk == NativeMethods.VK_RMENU ||
        vk == NativeMethods.VK_MENU ||
        vk == NativeMethods.VK_LCONTROL ||
        vk == NativeMethods.VK_RCONTROL ||
        vk == NativeMethods.VK_CONTROL;

    private bool WillSatisfyModifierOnDown(ushort newlyPressedVk)
    {
        bool leftAlt = IsKeyDown(NativeMethods.VK_LMENU) || newlyPressedVk == NativeMethods.VK_LMENU;
        bool rightAlt = IsKeyDown(NativeMethods.VK_RMENU) || newlyPressedVk == NativeMethods.VK_RMENU;
        bool genericAlt = IsKeyDown(NativeMethods.VK_MENU) || newlyPressedVk == NativeMethods.VK_MENU;
        bool anyAlt = leftAlt || rightAlt || genericAlt;
        bool anyCtrl = IsKeyDown(NativeMethods.VK_LCONTROL) || IsKeyDown(NativeMethods.VK_RCONTROL) ||
                       IsKeyDown(NativeMethods.VK_CONTROL) ||
                       newlyPressedVk == NativeMethods.VK_LCONTROL || newlyPressedVk == NativeMethods.VK_RCONTROL;

        return _triggerModifier switch
        {
            TriggerModifier.LeftAlt => leftAlt && !anyCtrl,
            TriggerModifier.RightAlt => rightAlt,
            TriggerModifier.AnyAlt => anyAlt,
            TriggerModifier.AltCtrl => anyAlt && anyCtrl,
            _ => anyAlt
        };
    }

    private bool IsTriggerModifierHeld()
    {
        bool leftAlt = IsKeyDown(NativeMethods.VK_LMENU);
        bool rightAlt = IsKeyDown(NativeMethods.VK_RMENU);
        bool anyAlt = leftAlt || rightAlt || IsKeyDown(NativeMethods.VK_MENU);
        bool anyCtrl = IsKeyDown(NativeMethods.VK_LCONTROL) || IsKeyDown(NativeMethods.VK_RCONTROL) || IsKeyDown(NativeMethods.VK_CONTROL);

        return _triggerModifier switch
        {
            TriggerModifier.LeftAlt => leftAlt && !anyCtrl,
            TriggerModifier.RightAlt => rightAlt,
            TriggerModifier.AnyAlt => anyAlt,
            TriggerModifier.AltCtrl => anyAlt && anyCtrl,
            _ => anyAlt
        };
    }

    private bool IsRelevantModifierKey(ushort vk) => _triggerModifier switch
    {
        TriggerModifier.LeftAlt => vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_MENU,
        TriggerModifier.RightAlt => vk == NativeMethods.VK_RMENU || vk == NativeMethods.VK_MENU,
        TriggerModifier.AnyAlt => vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU || vk == NativeMethods.VK_MENU,
        TriggerModifier.AltCtrl => IsModifierKey(vk),
        _ => vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU || vk == NativeMethods.VK_MENU
    };

    private static bool IsKeyDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _holdTimer.Stop();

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
