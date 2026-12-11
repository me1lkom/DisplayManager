# DisplayManager usage and implementation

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

Display discovery runs at startup and when you select **Refresh**. Select a display on the map to inspect its current mode, hardware name, and connection. The map uses desktop coordinates and a common scale. Disabled displays with a remembered position stay on the map with muted colors and a dashed border. Targets without usable coordinates and active displays that share a map position are available under **Additional display targets**. The connected count reflects target availability reported by Windows.

On its first launch, the main window fits the content to the work area of the monitor under the pointer. The app remembers user moves and resizes in `window-placement.json`. If a saved position falls outside the available monitors, the window opens in the current work area. Refresh keeps the selected display and scroll position while the layout stays the same.

## Manage displays in WPF

Select a display and use **Disable display** or **Enable display**. When the planner rejects a change, the selected display card explains why. For example, Windows needs an active primary display. After application and readback, the map and counts reflect the verified Windows layout while the confirmation dialog identifies the change as pending. The 20-second deadline starts with the native apply attempt. Select **Keep changes** or **Revert**. Closing the confirmation dialog, pressing **Esc**, or letting it expire requests rollback. A normal app close during a change waits for rollback and verification.

The app keeps a disabled monitor on the map at its last known position and labels the stored mode as **Last known display settings**. It saves the position, resolution, refresh rate, and the native mode needed to enable that monitor again after restarting WPF. A remembered monitor that Windows cannot access stays visible as **Unavailable**. A monitor needs a uniquely matching device path, an available target, and a compatible mode to be re-enabled.

## Save profiles and name displays

Select **New profile** to capture the verified Windows desktop. Each profile includes the active displays and their native modes, desktop positions, refresh rates, and primary source at the desktop origin. It also records inactive displays that Windows reports as available with a unique device path. The profile list shows active display counts and marks the first saved profile that matches the actual desktop.

Use **Apply** to restore the complete active set in one operation. Displays outside the saved active set are turned off as part of that operation. Each recorded monitor needs a unique, available device path and each active monitor needs a compatible route and mode. The **Apply** tooltip explains when Windows cannot resolve a saved target. Apply uses the same verification, confirmation, and recovery snapshot as individual changes. Open a profile's **⋯** menu to rename it, replace its configuration with the current layout, or delete it.

Select a display and choose **Edit name** to set a custom name. It appears on the map and in the selected display card. **Hardware name** continues to show the name reported by Windows. **Reset name** restores the hardware name as the display label.

Profiles and names are stored in `%LOCALAPPDATA%\DisplayManager\profiles.json` and `display-aliases.json` in the same folder. Windows monitor device paths identify the displays across app restarts. A port or hardware change can make a previously saved path unavailable. Profiles use their own file format. CLI recovery commands continue to use recovery snapshots.

## Tray, keyboard shortcuts, and startup

The DisplayManager icon appears in the Windows notification area. Check the hidden icons area if Windows places it there. Double-click the icon to open or restore the main window. Right-click for a menu with display counts and saved profiles. A check marks the current profile. The menu also offers **Open DisplayManager**, **Settings**, and **Exit**. Use the arrow keys or **Tab** to move between commands and **Esc** to close the menu. The app refreshes the map and profile indicators when it receives display or device change notifications from Windows.

Open **Settings** beside **Refresh** or from the tray. Under **General**, manage startup and choose whether to start, close, or minimize to the tray. **Exit** in the tray ends the process. Starting DisplayManager again activates the existing instance for your user and Windows session.

Under **Keyboard shortcuts**, edit the open-window action, a profile, or a physical monitor. Record a combination including Ctrl, Alt, or Shift, or enter it as text if Windows intercepts the keystroke. **Save** in the shortcut editor registers and persists the assignment immediately. **Remove** clears it immediately. A registration conflict leaves the previous assignment intact. Windows key combinations and F12 are reserved. Each action can have one shortcut. The list retains unavailable actions by saved monitor path or profile ID so their assignments can still be managed.

Settings are stored in `%LOCALAPPDATA%\DisplayManager\settings.json`. Startup is off by default. To enable it, check **Start with Windows**. This writes only the `DisplayManager.Wpf` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Clear the option to remove that value. Keep the executable at its registered path while startup is enabled.

Tray and keyboard display actions use the same validated apply and recovery process as the main window. The confirmation dialog opens on the active primary display even when the main window is hidden. Exiting during confirmation requests rollback and waits for verification before closing. If rollback fails or Windows interrupts the process, the saved layout remains available for recovery.

## Appearance and language

Open **Settings → Appearance** to select a theme using its preview card or to switch the interface language. Theme, language, and general preferences apply and save when changed. Dark and English are the defaults, including for settings files created before appearance preferences were added. Profile names, monitor aliases, and Windows identifiers keep their original text.

The WPF palettes and shared control styles are in `src/DisplayManager.Wpf/Themes`. The English UI text serves as the lookup key for the embedded Russian catalog in `src/DisplayManager.Core/Localization/ru.json`. Diagnostic translations keep paths, error codes, and messages reported by Windows. The header and About use a WPF vector drawing. The executable, windows, and tray use the matching multi-resolution ICO.

[Russian About page in the Light theme](screenshots/about-ru.png)

## Disable, re-enable, and recover displays

Use the full `Monitor device path` printed by `list`. The CLI matches it case-insensitively and rejects ambiguous or unavailable targets. Friendly names, `DISPLAY` numbers, and coordinates can help locate the right entry in the listing.

- `capture <new-file>` saves the current active paths and modes to a versioned JSON snapshot using read-only display queries.
- `disable <monitor-device-path>` removes one active target. Windows requires the remaining desktop sources to stay connected and retain a primary source at the origin. The planner refuses changes that would violate those constraints or leave zero active targets.
- `enable <monitor-device-path> <saved-file>` uses the selected monitor's active mode and position from a snapshot. Capture its settings while it is active, or use the snapshot from its disable operation.
- `restore <saved-file>` restores the snapshot's complete active set. It resolves the saved device paths against current targets and needs compatible source routes and modes.

End each configuration command with `--dry-run` to validate through Win32 without applying or writing a snapshot, or with `--apply <new-file>` to apply in an interactive console. An apply command writes both the managed journal and the requested pre-change snapshot before applying. Use a new file in an existing writable directory. User snapshots are kept and existing files are protected from overwrite.

After applying, the CLI reads back the active routes, modes, positions and refresh rates. Press **Y** within 20 seconds of the apply attempt to confirm. **N**, **Esc**, **Ctrl+C** during the prompt, a timeout, or a failed verification triggers rollback and another readback. A verified rollback exits with code 1. A failed rollback or journal cleanup exits with code 2 and reports the retained journal path. Confirmed changes apply to the current Windows session. Recovery snapshots are stored separately from the Windows display configuration database.

## Resolve the shared recovery journal

WPF and CLI use `%LOCALAPPDATA%\DisplayManager\pending.json` for the original layout of an unresolved operation. Both check this journal while holding the same session mutex. Display changes through the main window, tray, shortcuts, profiles, and ordinary CLI apply commands are blocked until the journal is resolved. Listing, capture to a separate file, and dry runs remain available. Existing version 1 snapshots and journals are supported.

Use the CLI and WPF from the same build. Older CLI builds can read the snapshots but do not enforce the shared journal.

WPF opens the main window when a pending journal is found, including when **Start minimized to tray** is enabled. Open **Recovery details** for the failure reason and snapshot paths. The tray menu also shows the unresolved state. Review the current desktop before choosing an action.

```powershell
dotnet run --project src/DisplayManager -c Release --no-build -- recover --status
dotnet run --project src/DisplayManager -c Release --no-build -- recover --restore
dotnet run --project src/DisplayManager -c Release --no-build -- recover --accept-current
```

- **Restore saved layout** or `recover --restore` compares the live desktop with the original snapshot. When they match, WPF offers **Verify and archive**, and the CLI verifies and archives without an apply. If the layouts differ, restoration requires compatible routes and uses the regular apply, readback and confirmation sequence.
- **Keep current layout** or `recover --accept-current` is for a desktop you want to keep, including one you repaired manually or when the snapshot is corrupted or a saved display is no longer available. The WPF button is an explicit choice. In the CLI, press **Y** after reviewing the journal. Both paths validate and read back the current desktop again. If Windows cannot verify it or the journal changed after review, the operation stays blocked.
- Resolution renames the original file to `resolved-pending-*.json` in the same directory. This preserves the original bytes, including malformed JSON, before other changes become available. An actual restore saves and retains `before-recovery-*.json` for the layout immediately before the attempt. A failed or reverted attempt leaves the original journal in place. Copies requested with CLI `--apply <new-file>` stay independent.

If Windows cannot verify the current layout, check that the displays are connected and showing the correct input, then use Windows Display Settings if needed. Refresh DisplayManager and review the existing journal again.

### What interruption means

| Point of interruption | Expected recovery behavior |
|---|---|
| Before apply | The desktop has not been changed by the operation. A journal published before interruption can be resolved without apply if the live desktop still matches. |
| During apply or while awaiting confirmation | The native result is uncertain. Check the live desktop before choosing recovery or accepting it. |
| During rollback or after failed verification | The journal stays available until rollback is verified. A failed rollback leaves it unresolved. |
| After Keep and before cleanup | A journal can remain even if the new layout passed verification. Keep the current verified layout if that is still the desired result. |
| During a managed recovery attempt | The original journal remains in place until the requested result has been verified and archived. A published attempt snapshot records the layout from before the recovery attempt. |

A normal WPF exit during a change requests rollback and waits for its result. During Windows session termination WPF requests cancellation and lets Windows proceed, so rollback may be interrupted. A forcibly terminated process cannot continue its in-process timer or rollback. The application flushes the snapshot and publishes it before any apply, but power loss or storage failure can still affect file durability. On the next launch, an available unresolved journal requires an explicit decision. DisplayManager applies temporary session changes and does not write them to the Windows display configuration database.

See [verification procedures](TESTING.md) and the [roadmap](ROADMAP.md).
