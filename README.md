# OVR Tracker Smoothing
<div align="center">
    <img src="screenshot01.png" width="500px">
</div>

⚠️Disclaimer⚠️: This app was created with the help of Claude. 
If you don't like vibe coded programs, don't use it. Please report any bugs you find, and feel free to suggest new features.
<br/>
<br/>
<br/>

OVR Tracker Smoothing is a Windows app and SteamVR driver. It smooths tracking for each VR device, such as controllers and trackers. It is for VR users who want less jitter in their tracked devices.

## Features

- **Per-device smoothing**: set smoothing values for each device or device category.
- **Split values**: use separate settings for position and rotation.
- **Adaptive smoothing**: less lag when a device moves fast. On by default.
- **Named profiles**: copy, rename, import, export, and switch between settings.
- **Disable devices**: leave a device unsmoothed while you adjust the others.
- **Shake highlight**: shake a controller or tracker to find it in the list.
- **SteamVR dashboard**: change settings from inside VR with a controller.
- **Live edits**: changes apply right away. Profile autosave is optional.
- **Accent color**: pick your own color for the desktop app and VR.
- **Tray and startup**: start minimized, or open in the tray with SteamVR.
- **Crash logs**: session and crash logs are saved automatically.
- **Portable folder**: move or rename the folder. The driver registers again on the next start.

## Requirements

- Windows 64-bit.
- A current version of SteamVR, started at least once.
- No .NET install needed. The .NET 10 runtime is bundled.

## Install

1. Download `OVR.Tracker.Smoothing-v1.1.0-win64.zip` from the Releases page.
2. Unzip the whole folder. Keep the folder together.
3. Start `OVR Tracker Smoothing.exe`.
4. The app sets up the SteamVR driver on first start. Restart SteamVR if it was running. If the driver is not set up, open **Settings** and click **Install / repair driver**.
5. Open **Devices**. Connected devices are found automatically.
6. Select a device or category and set a value above 0 ms. 0 ms means no smoothing. Start around 20 to 50 ms.

To remove it: open **Settings**, click **Remove driver**, then restart SteamVR.

## Good to know

- Use only one smoothing tool on the same devices.
- It may not work together with every other tool that changes poses, such as Space Calibrator, Virtual Desktop, or Steam Link.
- Headsets and hands are hidden by default. Turn on **Headset smoothing** or **Hand smoothing** in **Settings** to use them.
- The app closes when SteamVR closes. Closing the window only hides it to the tray. Use the tray icon to quit.
- This is an independent project, not a modification of Yuumu's OVR-SmoothTracking.
- Logs are in `app/logs`. They contain the program path, which usually includes your Windows user name. Remove it before you post a log.

## Build from source

Needs Visual Studio 2022 (Desktop development with C++ and Windows SDK), CMake 3.24+, and the .NET 10 SDK. `cmake` and `dotnet` must be on PATH.

```powershell
./build.ps1
```

If PowerShell blocks the script, run `powershell -ExecutionPolicy Bypass -File build.ps1`.

The runnable program ends up in the `build` folder.

## License

PolyForm Noncommercial License 1.0.0. See `LICENSE.txt`. You may use, change and share this project for noncommercial purposes.

This project includes OpenVR (BSD 3-clause) and MinHook (BSD 2-clause). Their licenses are in `third_party`.
