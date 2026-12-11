# DisplayManager verification

Use a local interactive Windows x64 desktop and a Release build. Run `dotnet build DisplayManager.slnx -c Release` and `dotnet run --project tests/DisplayManager.Tests -c Release --no-build` from the repository root. Older commands below use the default Debug build. Build Debug first or add `-c Release` to those commands.

Get explicit approval before applying any display change, including changes in Windows Settings or disconnecting a monitor for testing. Obtain separate approval before testing an actual Windows startup registration.

## Portable build and isolated UI checks

1. Run `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish.ps1`. Launch `artifacts/publish/win-x64/DisplayManager.exe` from an unrelated working directory. Check for one GUI executable and a window without a console. With startup disabled for testing, inspect the process image path to verify the file that would be registered.
2. Launch with the process environment variable `DISPLAYMANAGER_TEST_DATA` set to an absolute, disposable directory under `artifacts`. If needed, copy settings, profile, alias, monitor-history, and recovery files into the directory. It uses a separate app instance and disables Windows startup integration. Hotkeys and display discovery still use the current Windows session.
3. At the default size, check that the map, selected display, and profiles fit on a typical desktop. Resize vertically until scrolling is required and scroll away from the top. Select a display and refresh repeatedly. The scroll offset, selected display, card heights, and tile positions should stay stable while the discovered layout is unchanged.
4. Move and resize the window, exit, then reopen. Check that the original bounds return. To simulate a missing monitor without changing the display configuration, edit the isolated `window-placement.json` while the test app is closed and move its saved position outside all monitor bounds. Reopen and verify that the window fits the fallback monitor work area. Repeat at available DPI scales and taskbar placements.
5. Check the icon and About page in both languages and both themes. Verify the About link and compare the version with executable properties. Inspect the taskbar and notification icons at available DPI scales.
6. Select a display with the mouse, then use Tab and Space to select a different tile. Check that selection and focus are distinguishable with one outline per tile. Open the profile menu by mouse and keyboard. Check normal, hover, keyboard focus, pressed, and disabled rows at both scales, in both languages and themes.
7. Toggle general and appearance settings, close Settings, and inspect `settings.json` before restarting. Assign or remove a shortcut and inspect the file immediately. Attempt a conflicting assignment and check that the previous shortcut still works and remains saved. Repeat with an unwritable isolated preferences directory to check error feedback and rollback. Close the test app and compare the live profile, alias, hotkey, history, and recovery files with their pre-test hashes.

## Manual profile verification

1. Launch WPF in a local Windows session and select **New profile**. Save the original layout. Verify that **Current** appears and that the active count matches Windows. Rename the profile, restart WPF, and verify the same name and current indicator.
2. Select a monitor and set a custom name. Verify the map label and the selected display card, including the original **Hardware name**. Restart WPF to check persistence, then select **Edit name** and **Reset name**.
3. When ready for a live hardware change, keep WPF on a monitor that will remain active. Disable a secondary monitor and keep the change. Verify that it stays in place on the map with a dashed border and has no duplicate in **Additional display targets**. Save this layout as a second profile.
4. Apply the original profile. While the dialog is open, verify that the map, active count, and current profile reflect the proposed layout as reported by Windows. Let the timer expire and verify that the reduced layout returns. Repeat with **Revert**, then apply again and choose **Keep changes**. Compare positions, resolutions, refresh rates, and the primary display with the original profile.
5. In the reduced layout, update the second profile and check that its active count and current indicator follow the new saved configuration. Delete the test profile when finished. To check a missing monitor, have Windows lose access to a monitor recorded by a profile and use **Refresh**. Verify that **Apply** is disabled and its tooltip identifies the unavailable or missing target. Reconnect the monitor and refresh again.

## Manual appearance verification

1. Open Settings from the main window. Move through **General**, **Appearance**, **Keyboard shortcuts**, and **About** with both the mouse and keyboard. At the smallest window size, check that labels wrap, buttons remain accessible, and the shortcut list scrolls in the content pane. Repeat in Russian.
2. Switch between Dark and Light and between English and Russian. Check the main window, Settings, the profile context menu, and the shortcut editor. Verify that profile names and monitor aliases stay the same. Exit and restart with Light and Russian selected.
3. Open the tray menu in each theme. Check display counts, the current-profile checkmark, and disabled rows for unavailable profiles. Check keyboard navigation, **Esc**, outside-click dismissal, and **Settings** from the tray. Check the icon against both light and dark taskbars and test placement on different taskbar edges and monitors with different DPI settings when available.
4. Record an open-window shortcut, try assigning it to another action to check the localized duplicate message, and verify that **Remove** releases and saves the assignment immediately. Check the localized profile and display-name dialogs by opening and canceling them.

## Manual tray and shortcut verification

1. Launch WPF twice. Verify that the second launch activates the same main window and that only one tray icon exists. Open **Settings** from both entry points. Check the application name and version under **About**.
2. Record an unused shortcut for **Open DisplayManager** and save. Try assigning the same combination to another action and check the duplicate message. Try a combination reserved by another app and check the registration status. Verify the previous assignment is still registered and stored. Free the combination and retry. Exit and restart to check persistence.
3. Use **Start minimized to tray**, **Close window to tray instead of exiting**, and **Minimize window to tray**. Verify each behavior, then restore the main window by double-clicking the tray icon or using the open-window shortcut. Choose **Exit** and check that the process and icon disappear and the shortcut is released.
4. With approval for a live display change, hide the main window, then apply a different profile from the tray. Check that the confirmation dialog appears on a remaining display. Try a second display shortcut during confirmation and verify it is ignored. Test timeout, **Revert**, and **Keep changes**, then repeat with a profile shortcut and a monitor toggle shortcut. Confirm that the map and tray checkmark follow the actual desktop. During a pending change, choose **Exit** from the tray and verify rollback before the process ends.
5. With approval, change a layout or display mode in Windows Settings while DisplayManager is running. Verify that the map and tray profile indicator update when Windows reports the change. Restore the original Windows layout. A disconnected monitor or a deleted profile should produce an unavailable action in Settings.
6. To test startup with explicit approval, check **Start with Windows**. Verify the app's per-user registry entry, then sign out and back in to check launch behavior. Clear **Start with Windows** and verify that the entry is removed. Use **Start minimized to tray** if you want to test startup without opening the main window.

## Manual WPF hardware verification and recovery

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

## Manual hardware verification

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

## Verification through Stage 4.1

- **Stage 1 complete.** The CLI discovered all four physical monitors on Windows 10 Pro 22H2 x64. A separate Win32 GDI query matched the active monitors' device paths, positions, resolutions, refresh rates, and primary status.
- **Stage 2 complete.** Manual verification in local PowerShell covered snapshot capture, dry runs for `disable` and `restore`, individual display disabling, automatic rollback after the confirmation timeout, confirmed disable and re-enable, and recovery from a new CLI process. The monitor returned to its original resolution, refresh rate, and desktop position.
- The shared monitor was verified in regular use with Windows over DisplayPort and the MacBook over HDMI.
- The Stage 3.2 solution built with .NET SDK 10.0.203 and passed all 27 automated tests. Read-only WPF smoke tests on Windows 10 Pro 22H2 confirmed discovery, selection, refresh, and the primary-display restriction. Live WPF toggles, timeout rollback, and recovery still require hardware verification. Win32 validation returned error 5 (`ERROR_ACCESS_DENIED`) in the Codex sandbox. Stage 2 dry runs succeeded in local PowerShell.
- Stage 3.3 built with .NET SDK 10.0.203 and passed all 32 automated tests. On Windows 10 Pro 22H2 x64, WPF smoke checks covered discovery, selection, refresh, the primary-display explanation, the empty profile list, profile name validation, and opening and canceling the display name dialog. CLI help, listing, capture, and dry-run restore passed. Live profile application, its confirmation screen, and rollback still require hardware verification.
- Stage 4 built with .NET SDK 10.0.203 and passed all 37 automated tests on Windows 10 Pro 22H2 x64. WPF smoke checks with isolated settings covered opening Settings, recording and persisting a shortcut, duplicate detection, start/close/minimize to tray, window activation from a second launch and a registered shortcut, and process exit. CLI help, listing, capture, and dry-run restore passed. The tray menu and its mouse actions, startup registration, external display notifications on hardware, and live display changes from tray or shortcuts require manual verification.
- Stage 4.1 built without warnings on Windows 10 Pro 22H2 x64 and passed all 40 automated tests. Isolated GUI checks covered both themes and languages, all Settings sections, readable Russian labels at the minimum Settings size, shortcut recording and duplicate validation, and persistence of Light, Russian, and a shortcut after restarting. The tray popup was checked with an isolated entry point. It showed display counts and the current-profile checkmark in both themes, opened Settings with the keyboard, closed with **Esc** and outside clicks, and ended the test process through **Exit**. The Windows notification-area icon's mouse gestures, taskbar edge placement, mixed DPI, and live profile application remain manual checks.

## Limitations and unverified cases

- Microsoft does not list Windows 10 Pro 22H2 as supported for .NET 10. [Microsoft .NET Windows support](https://learn.microsoft.com/dotnet/core/install/windows)
- Discovery of a connected monitor that was already inactive before the CLI performed a disable remains unverified. Display identifiers and available modes can change after reconnection or hardware changes. Hardware recovery with unavailable targets, ambiguous identities, or changed source routes remains unverified.
- Recovery from a new CLI process was verified in the same Windows session. Recovery after a Windows reboot, rollback after a post-apply verification failure, and the behavior after a failed rollback remain unverified on hardware.
- Physical input selection is separate from Windows display activation. DDC/CI input switching remains untested.
