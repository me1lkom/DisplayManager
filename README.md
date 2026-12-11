# DisplayManager

DisplayManager is a lightweight, fully offline Windows utility for managing multiple monitors. It includes a CLI and a WPF interface for inspecting the layout and enabling or disabling individual displays.

The primary setup is a Windows PC with four monitors, one of which is shared with a MacBook. The goal is to take the shared monitor out of the Windows desktop and restore it later while its cable stays connected. Windows display activation and the monitor's physical input selection are separate operations.

## Planned features

- Save configuration profiles and restore them.
- Provide global keyboard shortcuts and system tray controls.
- Offer optional startup with Windows.
- Explore optional monitor input switching via DDC/CI.

## Technical direction

The application targets Windows x64 with C# and .NET 10. It uses native Win32 display configuration APIs for discovery and changes, and runs locally without external runtime services or AI dependencies.

The CLI and WPF application share `DisplayManager.Core` for display discovery, configuration planning, Win32 integration, verification, and rollback. They share a configuration lock so only one configuration operation can run at a time in the Windows session.

Before any display change, the application preserves the original configuration for recovery. It refuses changes that would leave no active displays.

## Build, list displays, and run tests

From the repository root in an interactive Windows x64 desktop session with the .NET 10 SDK:

```powershell
dotnet build DisplayManager.slnx
dotnet run --project tests/DisplayManager.Tests --no-build
dotnet run --project src/DisplayManager --no-build -- list
```

The console prototype uses the Win32 Connecting and Configuring Displays APIs to read display paths. It prints one entry per target, with an active path taking precedence over alternative paths to the same target. The target ID and monitor device path help distinguish identical monitor models. Windows can expose unavailable targets for outputs with no detected monitor.

Each active target can have a desktop resolution and position in physical pixels, a signal resolution, and a refresh rate. The primary flag describes the desktop source at `(0, 0)`. Cloned targets can share that source. Inactive targets have no current desktop mode, and any missing properties are printed as `Unavailable`.

A failure to read display paths prints the Win32 error and exits with code 1. A failure to read an individual device's details produces a warning and leaves the rest of the listing available.

## Launch the WPF interface

From the repository root in an interactive Windows x64 desktop session with the .NET 10 SDK:

```powershell
dotnet build DisplayManager.slnx
dotnet run --project src/DisplayManager.Wpf --no-build
```

Display discovery runs at startup and when you select **Refresh**. Select a display on the map to inspect its current mode and connection. The map uses desktop coordinates and a common scale. Targets without usable coordinates appear below it when Windows supplies enough information to identify them. The connected count reflects target availability reported by Windows. The Profiles section is a placeholder for a later stage.

### Manage displays in WPF

Select a display and use **Disable display** or **Enable display**. When the planner rejects a change, the selected display card explains why. For example, disabling the last active display or moving the primary desktop is blocked. After actual application and readback, the confirmation dialog offers **Keep changes** and **Revert**. The 20-second deadline starts with the native apply attempt. The countdown and progress bar show the time remaining. Closing the confirmation dialog, pressing **Esc**, or letting it expire requests rollback. A normal app close during a change waits for rollback and verification.

The app keeps a disabled monitor on the map at its last known position and labels the stored mode as **Last known display settings**. It saves the position, resolution, refresh rate, and the native mode needed to enable that monitor again after restarting WPF. A remembered monitor that Windows cannot access stays visible as **Unavailable**. A monitor needs a uniquely matching device path, an available target, and a compatible mode to be re-enabled.

### Manual WPF hardware verification and recovery

1. Launch WPF from a local Windows session and keep its window on a monitor that will remain active. Choose the shared monitor by its displayed position and desktop identifier. Record the original layout and mode.
2. Select **Disable display** and let the timer expire. Verify that the original layout returns. Repeat and choose **Revert**, then repeat and close the dialog with **Esc**. Confirm that the app reports the restored layout each time.
3. Disable the shared monitor and select **Keep changes**. Verify that the remaining displays retain their modes and positions, the shared monitor stays selected on the map, and its card shows the last known settings. Close and relaunch WPF, select the disabled monitor, choose **Enable display**, and confirm. Compare its resolution, refresh rate, and position with the original values.
4. To test interruption recovery on purpose, disable the shared monitor again and end the WPF process while the confirmation dialog is open. Relaunch WPF, choose **Restore saved layout**, and select **Keep changes** after inspecting the restored desktop. Verify that the recovery banner clears. During a recovery attempt, **Revert** returns to the layout from before that attempt and leaves the original saved layout available.

WPF uses `%LOCALAPPDATA%\DisplayManager\monitor-history.json` for remembered monitors and `pending.json` in the same folder for the original layout of an unresolved operation. Recovery attempts also save a separate `before-recovery-*.json` snapshot of the current layout. A failed rollback or process interruption preserves the relevant snapshots. Recovery requires the saved monitors to be available with compatible routes. If WPF cannot complete recovery, check the monitor connections and validate `pending.json` in local PowerShell before using the CLI.

```powershell
$pending = Join-Path $env:LOCALAPPDATA 'DisplayManager\pending.json'
$beforeRecovery = Join-Path (Split-Path -Parent $pending) ('cli-before-recovery-' + [guid]::NewGuid() + '.json')
dotnet run --project src/DisplayManager --no-build -- restore $pending --dry-run
# Continue only if validation succeeds and you are ready for a live display change.
dotnet run --project src/DisplayManager --no-build -- restore $pending --apply $beforeRecovery
```

In the CLI, press **Y** to keep the restored layout. The WPF recovery banner is cleared by a verified, confirmed recovery in WPF. The CLI leaves its input snapshot available.

## Disable, re-enable, and recover displays

Use the full `Monitor device path` printed by `list`. The CLI matches it case-insensitively and rejects ambiguous or unavailable targets. Friendly names, `DISPLAY` numbers, and coordinates can help locate the right entry in the listing.

- `capture <new-file>` saves the current active paths and modes to a versioned JSON snapshot using read-only display queries.
- `disable <monitor-device-path>` removes one active target. Windows requires the remaining desktop sources to stay connected and retain a primary source at the origin. The planner refuses changes that would violate those constraints or leave zero active targets.
- `enable <monitor-device-path> <saved-file>` uses the selected monitor's active mode and position from a snapshot. Capture its settings while it is active, or use the snapshot from its disable operation.
- `restore <saved-file>` restores the snapshot's complete active set. It resolves the saved device paths against current targets and needs compatible source routes and modes.

End each configuration command with `--dry-run` to validate through Win32 without applying or writing a snapshot, or with `--apply <new-file>` to apply in an interactive console. The apply command writes the pre-change recovery snapshot before making any change. Use a new file in an existing writable directory. Snapshots are kept and existing files are protected from overwrite.

After applying, the CLI reads back the active routes, modes, positions and refresh rates. Press **Y** within 20 seconds of the apply attempt to confirm. **N**, **Esc**, **Ctrl+C** during the prompt, a timeout, or a failed verification triggers rollback and another readback. A verified rollback exits with code 1. A failed rollback exits with code 2 and reports the retained snapshot path. The timeout runs inside the CLI process. After a forced exit, start a new process and use `restore`. Confirmed changes apply to the current Windows session. Recovery snapshots are stored separately from the Windows display configuration database.

### Manual hardware verification

Run from the repository root in a local PowerShell window on a monitor that will stay active. Run the preflight first. Proceed to the apply commands only after the dry runs succeed and you are ready for a live display change.

```powershell
dotnet run --project src/DisplayManager --no-build -- list
$monitorPath = Read-Host 'Paste the full Monitor device path of the shared monitor'
$testDir = Join-Path (Get-Location) (Join-Path 'artifacts' ('hardware-' + [guid]::NewGuid()))
New-Item -ItemType Directory -Path $testDir | Out-Null
$baseline = Join-Path $testDir 'baseline.json'
dotnet run --project src/DisplayManager --no-build -- capture $baseline
dotnet run --project src/DisplayManager --no-build -- restore $baseline --dry-run
dotnet run --project src/DisplayManager --no-build -- disable $monitorPath --dry-run
```

1. Test the timeout by running the first command and letting the prompt expire. The command should report a verified rollback and exit with code 1. Run `list` and compare it with the original four-display layout.

   ```powershell
   dotnet run --project src/DisplayManager --no-build -- disable $monitorPath --apply (Join-Path $testDir 'before-timeout.json')
   dotnet run --project src/DisplayManager --no-build -- list
   ```

2. Confirm a disable with **Y**, then check that the other three displays retain their modes, positions and primary status. Run the enable dry run, apply it, press **Y**, and check that all four displays are back.

   ```powershell
   $beforeDisable = Join-Path $testDir 'before-disable.json'
   dotnet run --project src/DisplayManager --no-build -- disable $monitorPath --apply $beforeDisable
   dotnet run --project src/DisplayManager --no-build -- list
   dotnet run --project src/DisplayManager --no-build -- enable $monitorPath $beforeDisable --dry-run
   dotnet run --project src/DisplayManager --no-build -- enable $monitorPath $beforeDisable --apply (Join-Path $testDir 'before-enable.json')
   dotnet run --project src/DisplayManager --no-build -- list
   ```

3. Check recovery across processes by confirming another disable and letting that command exit. In a new PowerShell window, switch to the repository root and restore the baseline. For recovery after a failed rollback, supply the retained snapshot path at the prompt instead.

   ```powershell
   dotnet run --project src/DisplayManager --no-build -- disable $monitorPath --apply (Join-Path $testDir 'before-restart.json')
   $baseline
   ```

   ```powershell
   $knownGood = Read-Host 'Paste the absolute path of the recovery snapshot'
   $beforeRestore = Join-Path (Split-Path -Parent $knownGood) ('before-restore-' + [guid]::NewGuid() + '.json')
   dotnet run --project src/DisplayManager --no-build -- restore $knownGood --dry-run
   dotnet run --project src/DisplayManager --no-build -- restore $knownGood --apply $beforeRestore
   dotnet run --project src/DisplayManager --no-build -- list
   ```

   Press **Y** at the restore prompt and compare the final listing with the original layout.

## Verified status

- **Stage 1 complete.** The CLI discovered all four physical monitors on Windows 10 Pro 22H2 x64. A separate Win32 GDI query matched the active monitors' device paths, positions, resolutions, refresh rates, and primary status.
- **Stage 2 complete.** Manual verification in local PowerShell covered snapshot capture, dry runs for `disable` and `restore`, individual display disabling, automatic rollback after the confirmation timeout, confirmed disable and re-enable, and recovery from a new CLI process. The monitor returned to its original resolution, refresh rate, and desktop position.
- The shared monitor was verified in regular use with Windows over DisplayPort and the MacBook over HDMI.
- The Stage 3.2 solution built with .NET SDK 10.0.203 and passed all 27 automated tests. Read-only WPF smoke tests on Windows 10 Pro 22H2 confirmed discovery, selection, refresh, and the primary-display restriction. Live WPF toggles, timeout rollback, and recovery still require hardware verification. Win32 validation returned error 5 (`ERROR_ACCESS_DENIED`) in the Codex sandbox. Stage 2 dry runs succeeded in local PowerShell.

## Limitations and unverified cases

- Microsoft does not list Windows 10 Pro 22H2 as supported for .NET 10. [Microsoft .NET Windows support](https://learn.microsoft.com/dotnet/core/install/windows)
- Discovery of a connected monitor that was already inactive before the CLI performed a disable remains unverified. Display identifiers and available modes can change after reconnection or hardware changes. Hardware recovery with unavailable targets, ambiguous identities, or changed source routes remains unverified.
- Recovery from a new CLI process was verified in the same Windows session. Recovery after a Windows reboot, rollback after a post-apply verification failure, and the behavior after a failed rollback remain unverified on hardware.
- Physical input selection is separate from Windows display activation. DDC/CI input switching remains untested.

See the [roadmap](docs/ROADMAP.md) for milestones and acceptance criteria.
