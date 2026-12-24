# Trackle

We brought back the touchbar — control your Windows laptop or desktop using trackpad and mouse gestures.

Hold **`Alt` + Single Left-Click** anywhere to summon a sleek, zero-focus-stealing Control Pad HUD for instant **media playback**, **system volume**, and **screen brightness** control. Release **`Alt`** to dismiss.

See [PRD.md](PRD.md) for the full product requirements and architecture specification.

## Features

- **Zero-Focus Floating HUD**: Dark matte rounded overlay (`420 × 260` DIPs, `PerMonitorV2` DPI-aware) with smooth fade/scale animations and `WS_EX_NOACTIVATE` so active apps, full-screen videos, and games never lose focus.
- **Top Media Row**: Previous Track, Play/Pause, and Next Track via system-wide Win32 `SendInput`.
- **Master Volume Rail**: Core Audio (`NAudio`) real-time volume slider with glowing white thumb handle, scroll-wheel support, and click/middle-click mute toggle.
- **Screen Brightness Rail**: Dual-backend support — WMI (`root\WMI`) for laptop internal panels with 30ms async throttling, plus native `dxva2.dll` DDC/CI fallback for external monitors.
- **Two Interaction Modes**:
  1. **Universal Overlay Mode** (default — works with any mouse or trackpad).
  2. **Precision Touchpad 1:1 Absolute Surface Mode** (Windows Raw Input HID digitizer mapping, with automatic fallback).
- **System Tray & Settings**: Pause/enable gestures, dark-themed Settings window (`%AppData%\AltControlPad\settings.json`), and Start with Windows toggle.

## Build, Run & Publish

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10/11 (x64).

```powershell
# Build (Release)
dotnet build Trackle.sln -c Release

# Run
dotnet run --project src/Trackle/Trackle.csproj

# Publish standalone single-file executable
dotnet publish src/Trackle/Trackle.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```
