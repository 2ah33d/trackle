# Trackle

We brought back the touchbar — control your Windows laptop or desktop using trackpad and mouse gestures.

Hold **`Alt`** anywhere to summon a sleek, translucent, zero-focus-stealing Control Pad HUD for instant **media playback**, **system volume**, and **screen brightness** control. Release **`Alt`** to dismiss.

See [PRD.md](PRD.md) for the full product requirements and architecture specification.

## Download

Grab the standalone **`Trackle.exe`** (no .NET installation required) from [**GitHub Releases**](https://github.com/2ah33d/trackle/releases/latest) and run it on any Windows 10/11 (x64) PC.

## Features

- **Hold-`Alt` Translucent Control Pad HUD**: Dark matte glass overlay (`PerMonitorV2` DPI-aware) with live gesture guide labels, smooth fade/scale animations, and `WS_EX_NOACTIVATE` so active apps, full-screen videos, and games never lose focus.
- **1:1 Precision Touchpad Mapping + Live Finger Indicator**: Maps your laptop's physical trackpad 1:1 onto the HUD with a live glowing finger pointer (automatically falls back to Universal Cursor/Mouse Overlay mode on desktops).
- **Master Volume Rail (Right Edge)**: Core Audio (`NAudio`) real-time volume slider with bright blue fill, glowing white thumb handle, scroll-wheel support, and click/middle-click mute toggle.
- **Screen Brightness Rail (Left Edge)**: Dual-backend support — WMI (`root\WMI`) for laptop internal panels with 30ms async throttling, plus native `dxva2.dll` DDC/CI fallback for external monitors.
- **Media Controls (Top Row & Center Swipe)**: Previous Track, Play/Pause, and Next Track via system-wide Win32 `SendInput`.
- **System Tray & Settings**: Live HUD preview, customizable trigger/position/scale/opacity (`%AppData%\AltControlPad\settings.json`), and Start with Windows toggle.

## Build, Run & Publish from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10/11 (x64).

```powershell
# Build (Release)
dotnet build Trackle.sln -c Release

# Run
dotnet run --project src/Trackle/Trackle.csproj

# Publish standalone single-file executable
dotnet publish src/Trackle/Trackle.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```
