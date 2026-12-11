# DisplayManager

DisplayManager is a lightweight, fully offline Windows CLI for managing multiple monitors. A WPF interface is planned.

The primary setup is a Windows PC with four monitors, one of which is shared with a MacBook. The goal is to take the shared monitor out of the Windows desktop and restore it later while its cable stays connected. Windows display activation and the monitor's physical input selection are separate operations.

## Planned features

- Visualize the desktop layout.
- Save configuration profiles and restore them.
- Provide global keyboard shortcuts and system tray controls.
- Offer optional startup with Windows.
- Explore optional monitor input switching via DDC/CI.

## Technical direction

The application targets Windows x64 with C# and .NET 10. It uses native Win32 display configuration APIs for discovery and changes, and runs locally without external runtime services or AI dependencies.

Before any display change, the CLI preserves the original configuration for recovery. It refuses changes that would leave no active displays.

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
- The solution built with .NET SDK 10.0.203 and passed all 16 automated tests. Win32 validation returned error 5 (`ERROR_ACCESS_DENIED`) in the Codex sandbox. The same dry runs succeeded in local PowerShell.

## Limitations and unverified cases

- Microsoft does not list Windows 10 Pro 22H2 as supported for .NET 10. [Microsoft .NET Windows support](https://learn.microsoft.com/dotnet/core/install/windows)
- Discovery of a connected monitor that was already inactive before the CLI performed a disable remains unverified. Display identifiers and available modes can change after reconnection or hardware changes. Hardware recovery with unavailable targets, ambiguous identities, or changed source routes remains unverified.
- Recovery from a new CLI process was verified in the same Windows session. Recovery after a Windows reboot, rollback after a post-apply verification failure, and the behavior after a failed rollback remain unverified on hardware.
- Physical input selection is separate from Windows display activation. DDC/CI input switching remains untested.

See the [roadmap](docs/ROADMAP.md) for milestones and acceptance criteria.
