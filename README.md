# AudioRouter

A small Windows tray app that sends each app's audio to the output device you choose.

## Features

- **Tray popup** – left-click the tray icon to see every app that has audio open, each with a device picker.
- **Volume** – a slider and mute button per app.
- **Stuck-app note** – if an app keeps playing on its old device (some games only pick a device at startup), its card says so.
- **Hotkey** – `Ctrl+Alt+O` moves the focused app to the next output device.
- **Rules** – each choice is remembered per app and re-applied when the app restarts or the device reconnects.
- **Right-click menu** – Start with Windows, Reset all apps to system default, Exit.

## Build and run

Requires Windows 10/11 and the [.NET 9 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build -c Release
```

```powershell
.\bin\Release\net9.0-windows\AudioRouter.exe
```

To check that routing works on your Windows build without touching any app's audio:

```powershell
.\bin\Release\net9.0-windows\AudioRouter.exe --selftest report.txt
```

## Settings

Rules and the hotkey are stored in `%AppData%\AudioRouter\settings.json`. Edit `Hotkey` (for example `Ctrl+Shift+F9`) and restart the app to change it.

## How it works

Windows has no public API for per-app output routing. AudioRouter calls the undocumented
`Windows.Media.Internal.AudioPolicyConfig` interface, the same one the Settings volume mixer uses
(see `AudioPolicy.cs`). Because it is undocumented, a future Windows update could change it.

"Reset all apps to system default" clears every per-app assignment on the system, including ones made in Windows Settings.
