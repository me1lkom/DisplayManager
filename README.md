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

## Status and limitations

- The repository currently contains project documentation only.
- Windows 10 Pro 22H2 is the current compatibility test environment. Microsoft does not list that edition and version as supported for .NET 10. Compatibility remains unverified. [Microsoft .NET Windows support](https://learn.microsoft.com/dotnet/core/install/windows)
- Display identifiers and available modes can change after reconnection or hardware changes. Restoration must handle unavailable displays and ambiguous matches.
- Disabling a Windows display does not guarantee that the monitor switches to its MacBook input. DDC/CI input switching depends on the monitor and connection.

See the [roadmap](docs/ROADMAP.md) for milestones and acceptance criteria.
