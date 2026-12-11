# DisplayManager

DisplayManager is a planned lightweight, fully offline Windows desktop application for managing multiple monitors.

The primary setup is a Windows PC with four monitors, one of which is shared with a MacBook. The goal is to take the shared monitor out of the Windows desktop and restore it later while its cable stays connected. Windows display activation and the monitor's physical input selection are separate operations.

## Planned features

- Enumerate displays and identify their hardware.
- Disable and re-enable individual displays.
- Visualize the desktop layout.
- Save configuration profiles and restore them.
- Provide global keyboard shortcuts and system tray controls.
- Offer optional startup with Windows.
- Explore optional monitor input switching via DDC/CI.

## Technical direction

The application targets Windows x64 with C# and .NET 10. Native Win32 display configuration APIs will handle display discovery and changes. WPF will provide the GUI. The application will run locally without external runtime services or AI dependencies.

Before any display change, the application will preserve the original configuration for recovery. It will refuse changes that would leave no active displays.

## Build and run the read-only prototype

From the repository root in an interactive Windows x64 desktop session with the .NET 10 SDK:

```powershell
dotnet build DisplayManager.slnx
dotnet run --project src/DisplayManager --no-build
```

The console prototype uses the Win32 Connecting and Configuring Displays APIs to read display paths. It prints one entry per target, with an active path taking precedence over alternative paths to the same target. The target ID and monitor device path help distinguish identical monitor models. Windows can expose unavailable targets for outputs with no detected monitor.

Each active target can have a desktop resolution and position in physical pixels, a signal resolution, and a refresh rate. The primary flag describes the desktop source at `(0, 0)`. Cloned targets can share that source. Inactive targets have no current desktop mode, and any missing properties are printed as `Unavailable`.

A failure to read display paths prints the Win32 error and exits with code 1. A failure to read an individual device's details produces a warning and leaves the rest of the listing available.

## Status and limitations

- The read-only console prototype built with .NET SDK 10.0.203 and ran on Windows 10 Pro 22H2 x64 (build 19045.6456). It reported four active monitors and three inactive, unavailable targets. A separate Win32 GDI query matched the active monitors' device paths, desktop positions, resolutions, refresh rates, and primary status. A connected but inactive monitor remains unverified.
- Microsoft does not list Windows 10 Pro 22H2 as supported for .NET 10. [Microsoft .NET Windows support](https://learn.microsoft.com/dotnet/core/install/windows)
- Display identifiers and available modes can change after reconnection or hardware changes. Restoration must handle unavailable displays and ambiguous matches.
- Disabling a Windows display does not guarantee that the monitor switches to its MacBook input. DDC/CI input switching depends on the monitor and connection.

See the [roadmap](docs/ROADMAP.md) for milestones and acceptance criteria.
