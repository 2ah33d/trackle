# Trackle — Product Requirements Document (PRD)

> **We brought back the touchbar — control your laptop using trackpad gestures.**

## 1. Overview & Vision

**Trackle** is a lightweight, native Windows 10/11 desktop utility written in **C# (.NET 8, WPF)** inspired by the sleek floating control pad aesthetic of ZincWolf Trackpad.

When the user holds down **`Alt` + Single Left-Click**, a borderless, dark-matte floating Control Pad HUD appears without stealing focus from the active application, turning pointer or Precision Touchpad input into instant **media playback**, **system volume**, and **screen brightness** controls. Releasing `Alt` dismisses the HUD immediately.

---

## 2. Target Platform & Technical Stack

- **OS**: Windows 10 (1809+) and Windows 11 (x64)
- **Framework**: .NET 8 (`net8.0-windows`) with WPF + `UseWindowsForms` (for `NotifyIcon` and `Screen` multi-monitor metrics)
- **Dependencies**: Minimal — `NAudio` (Core Audio master volume/mute) and `System.Management` (WMI internal display brightness). All hooks, Raw Input, DDC/CI, and `SendInput` use clean native P/Invoke.
- **Distribution**: Single self-contained `.exe` (`PublishSingleFile=true`, `win-x64`).

---

## 3. Visual Design & Layout Specification

The Control Pad HUD is a borderless, transparent, top-most WPF window (`AllowsTransparency="True"`, `WindowStyle="None"`, `Topmost="True"`, `ShowInTaskbar="False"`) with a 16:10 rounded-rectangle silhouette (`420 × 260` DIPs default, scalable via Settings, `PerMonitorV2` DPI-aware):

| Region | Proportion | Styling & Behavior |
|---|---|---|
| **Outer Frame** | 100% (`420 × 260` DIPs) | Deep charcoal matte (`#18181A`), subtle `1px` border (`#323236`), `CornerRadius="22"`, soft ambient drop shadow. |
| **Top Row — Media Controls** | ~22% height, 3 equal columns | Rounded tiles (`#2A2A2E`, hover/active `#3A3A40`, `CornerRadius="10"`) with crisp white vector icons: **Previous Track**, **Play/Pause**, **Next Track**. |
| **Bottom Left Rail — Brightness** | ~78% height, ~13% width | Rounded track (`#2A2A2E`, `CornerRadius="10"`). Bottom-to-top fill (warm amber/white `#EAB308` / soft `#F5F5F7` glow while active), glowing circular white thumb with translucent halo ring, centered crisp white Sun icon. Gracefully dimmed with tooltip if active display supports neither WMI nor DDC/CI. |
| **Bottom Center — Gesture / Dead Zone** | ~78% height, ~74% width | Darker matte rounded pad (`#222225`, `CornerRadius="10"`). Acts as a safe neutral zone by default; optionally supports horizontal swipe/drag for Previous/Next or media seek. Briefly displays real-time percentage readout (e.g., `64%`) while adjusting brightness or volume. |
| **Bottom Right Rail — Volume** | ~78% height, ~13% width | Rounded track (`#2A2A2E`, `CornerRadius="10"`). Dynamic bright blue fill (`#3B82F6`) rising from bottom proportional to master volume, circular white thumb knob with translucent blue/white halo ring, dynamic crisp white Speaker icon (muted / low / high). Middle-click or clicking speaker icon toggles mute. |

### Motion & Feedback
- **Show animation**: `110ms` opacity fade-in (`0 → Opacity`) + subtle scale (`0.96 → 1.0`, `CubicEase` EaseOut).
- **Hide animation**: `90ms` crisp fade-out (`Opacity → 0`) + subtle scale (`1.0 → 0.97`).
- **Live readout**: Centered bold percentage overlay inside the center pad during active slider drags, fading smoothly out after release.

---

## 4. Activation & Interaction Modes

Global low-level hooks (`SetWindowsHookEx` with `WH_KEYBOARD_LL` and `WH_MOUSE_LL`, wrapped in `IDisposable`) intercept the trigger cleanly:

1. **Trigger**: Holding configured modifier (`Left Alt` default; configurable to `Right Alt`, `Any Alt`, or `Alt + Ctrl`) + **Single Left-Click** activates the HUD immediately and **swallows the mouse-down click** so the underlying app is untouched.
2. **Mode 1 — Universal Overlay Mode (Default)**:
   - Works with any mouse or trackpad.
   - HUD spawns at configured location (*Near Cursor*, *Bottom-Center of Active Monitor*, or *Center of Active Monitor*).
   - While `Alt` remains held:
     - Click/release on any Top Row tile triggers media action with visual press feedback.
     - Click & drag vertically on Left Rail adjusts Screen Brightness in real time.
     - Click & drag vertically on Right Rail adjusts System Volume in real time.
     - Mouse wheel / two-finger scroll over either rail adjusts that rail smoothly.
     - Optional horizontal drag in Center Pad triggers Previous/Next track seek when enabled.
   - Releasing `Alt` immediately dismisses the HUD.
3. **Mode 2 — Precision Touchpad 1:1 Absolute Surface Mode**:
   - Registers via Windows **Raw Input API** (`RegisterRawInputDevices` with `RIDEV_INPUTSINK`, UsagePage `0x0D` Digitizer, Usage `0x05` Touch Pad).
   - Parses HID report usages via `HidP_GetUsageValue` / `HidP_GetValueCaps` to extract normalized `0.0–1.0` physical X/Y contact coordinates.
   - Maps physical touchpad surface 1:1 onto HUD zones (top 22% = 3 media zones, left 13% = brightness rail, right 13% = volume rail, center = dead zone / optional horizontal swipe).
   - Automatically falls back to Mode 1 if no Precision Touchpad HID device is present.

---

## 5. Critical Windows Engineering Requirements

1. **Zero Focus Stealing**: Apply `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST` on `SourceInitialized` via `SetWindowLongPtr`, plus handle `WM_MOUSEACTIVATE` returning `MA_NOACTIVATE` so clicking/dragging on the HUD never activates it or steals focus from games, browsers, or full-screen video.
2. **Alt-Menu Suppression**: Whenever Trackle consumes a trigger or gesture while `Alt` is held, inject a harmless masked key event (`0xE8` unassigned virtual key via `SendInput`) before `Alt` is released so Windows never focuses the active window's menu bar.
3. **Preserve Native Shortcuts**: Never swallow `Alt + Tab`, `Alt + F4`, `Alt + Left/Right`, or other `Alt` keyboard shortcuts. Only intercept when the mouse click trigger fires.
4. **Multi-Monitor & Per-Monitor V2 DPI**: Declare `PerMonitorV2` in `app.manifest`. Resolve the monitor under the cursor using `MonitorFromPoint` / `GetDpiForMonitor` and clamp HUD bounds cleanly inside the monitor's work area.

---

## 6. Native Windows System Control Backends

- **`AudioService`**: Uses `NAudio.CoreAudioApi` (`MMDeviceEnumerator` → default `Render`/`Multimedia` endpoint → `AudioEndpointVolume`) for instant read/write of master volume (`0.0f–1.0f`) and mute state, with safe re-acquisition if the default audio device changes.
- **`BrightnessService`**: Dual-backend architecture:
  1. **Primary (Laptops)**: WMI `root\WMI` (`WmiMonitorBrightness` & `WmiMonitorBrightnessMethods.WmiSetBrightness`) with async ~30ms throttling/coalescing so dragging never blocks the UI thread.
  2. **Fallback (External Monitors)**: Native `dxva2.dll` DDC/CI (`GetNumberOfPhysicalMonitorsFromHMONITOR`, `GetPhysicalMonitorsFromHMONITOR`, `GetVCPFeatureAndVCPFeatureReply`, `SetVCPFeature` with VCP code `0x10`, `DestroyPhysicalMonitors`), scoped to the monitor currently under the cursor.
  3. **Graceful degradation**: If neither backend is supported, exposes `IsSupported = false` so the UI dims the brightness rail with an informative tooltip.
- **`MediaService`**: Dispatches `VK_MEDIA_PREV_TRACK`, `VK_MEDIA_PLAY_PAUSE`, and `VK_MEDIA_NEXT_TRACK` via Win32 `SendInput`.

---

## 7. System Tray & Settings Persistence

- Runs silently in the background with a crisp monochrome System Tray icon (inspired by the minimalist loop-over-line trackpad icon).
- **Tray Context Menu**:
  - Enable / Pause Gestures (toggle)
  - Settings… (dark-themed WPF settings window)
  - Start with Windows (reads/writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`)
  - Exit
- **Settings File**: `%AppData%\AltControlPad\settings.json` (JSON serialized with `System.Text.Json`):
  - `ActivationMode`: `UniversalOverlay` (default) | `PrecisionTouchpad`
  - `TriggerModifier`: `LeftAlt` (default) | `RightAlt` | `AnyAlt` | `AltCtrl`
  - `HudPosition`: `NearCursor` (default) | `BottomCenter` | `CenterOfScreen`
  - `Opacity`: `0.50` – `1.00` (default `0.96`)
  - `Scale`: `0.75` – `1.50` (default `1.00`)
  - `CenterPadBehavior`: `NeutralDeadZone` (default) | `HorizontalMediaSeek`
  - `IsEnabled`: `true` (default)

---

## 8. Project Structure

```text
trackle/
├── PRD.md
├── README.md
├── Trackle.sln
└── src/
    └── Trackle/
        ├── Trackle.csproj
        ├── app.manifest
        ├── App.xaml
        ├── App.xaml.cs
        ├── Models/
        │   └── AppSettings.cs
        ├── Interop/
        │   ├── NativeMethods.cs
        │   ├── GlobalInputHook.cs
        │   └── PrecisionTouchpadReader.cs
        ├── Services/
        │   ├── SettingsService.cs
        │   ├── AudioService.cs
        │   ├── BrightnessService.cs
        │   ├── MediaService.cs
        │   ├── StartupService.cs
        │   └── TrayIconManager.cs
        └── Views/
            ├── ControlPadWindow.xaml
            ├── ControlPadWindow.xaml.cs
            ├── SettingsWindow.xaml
            └── SettingsWindow.xaml.cs
```

---

## 9. Acceptance Criteria

1. Builds cleanly with `dotnet build` and publishes cleanly with `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true` with **0 errors and 0 warnings**.
2. Holding `Alt + Single Left-Click` opens the Control Pad HUD without stealing focus or activating the underlying window's menu bar, and swallows the initial click.
3. Releasing `Alt` immediately dismisses the HUD with smooth fade-out.
4. All 3 media buttons, volume rail (with mute toggle), brightness rail (WMI + DDC/CI fallback), and center pad (dead zone / optional horizontal seek) work smoothly without UI freezes.
5. Normal `Alt + Tab` and `Alt + F4` shortcuts continue working uninterrupted.
6. System tray menu and dark Settings window persist all preferences cleanly across restarts.

