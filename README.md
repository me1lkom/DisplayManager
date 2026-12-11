# DisplayManager

**English** · [Русский](README.ru.md)

DisplayManager is a Windows utility for managing a multi-monitor desktop. Turn individual displays on or off, save complete layouts as profiles, and switch between them from the main window, notification area, or a keyboard shortcut.

For example, you can remove a shared monitor from the Windows desktop while you use it with another computer, then bring it back without unplugging the cable. Select the physical input on the monitor itself.

![DisplayManager in Dark mode showing four displays and two saved profiles](docs/screenshots/main.png)

## Features

- View the current Windows layout and inspect each display’s resolution, refresh rate, and position.
- Name similar monitors and keep disabled displays visible at their last known positions.
- Save and restore profiles with the active displays, positions, refresh rates, and primary display.
- Use notification-area controls, global shortcuts, and optional per-user startup.
- Choose Dark or Light appearance and English or Russian.

## Download and launch

Build the portable app from source using the instructions below. Double-click `DisplayManager.exe` in `artifacts/publish/win-x64`. You can move the single executable to a permanent folder. It includes the .NET runtime and requires no installer.

Use a local Windows x64 desktop session with displays accessible to Windows. Windows 10 Pro 22H2 x64 has been used for project verification, but Microsoft does not list that edition and version as supported by .NET 10. Display changes can be unavailable in remote or restricted sessions. [Microsoft .NET Windows support](https://learn.microsoft.com/dotnet/core/install/windows)

## Getting started

1. Open DisplayManager and select a monitor on the map. Use **Refresh** to read the current layout from Windows.
2. Select **New profile** to save the current layout. Use **Edit name** to give a monitor a recognizable label.
3. Enable or disable a display, or choose **Apply** on a profile. Check the proposed layout and select **Keep changes** within the confirmation period.
4. Open **Settings** to choose appearance, language, tray behavior, or a shortcut. Preferences are saved as you change them.

## Safety and privacy

DisplayManager saves the original layout before applying a change and prevents changes that would leave zero active displays. The confirmation deadline is 20 seconds from the apply attempt. Choose **Revert**, press **Esc**, or let the deadline expire to request rollback. The app reads the resulting layout back from Windows.

An unresolved operation blocks new display changes in the app and CLI. Open **Recovery details** or run `recover --status` in the CLI. You can restore the saved layout or explicitly keep the current desktop after verification. Both choices archive the journal when resolved. [Recovery procedures](docs/USAGE.md#resolve-the-shared-recovery-journal)

Settings, profiles, custom names, monitor history, and recovery snapshots live in `%LOCALAPPDATA%\DisplayManager`. The app works offline without telemetry or runtime AI services. The repository link in **About** opens your browser when selected.

## Build from source

From the repository root on Windows x64 with the .NET 10 SDK:

```powershell
dotnet build DisplayManager.slnx -c Release
dotnet run --project tests/DisplayManager.Tests -c Release --no-build
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish.ps1
```

The publish script builds the self-contained WPF application and writes `artifacts/publish/win-x64/DisplayManager.exe`. The execution policy argument applies only to the PowerShell process running the script. The separate CLI is available with `dotnet run --project src/DisplayManager -c Release --no-build -- list`.

## Built with Codex

DisplayManager began as an experiment in AI-assisted software engineering using OpenAI Codex. The application uses C#, .NET 10, WPF, and the Win32 Display Configuration APIs.

[Usage and recovery](docs/USAGE.md) · [Verification](docs/TESTING.md) · [Roadmap](docs/ROADMAP.md)
