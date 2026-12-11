# DisplayManager roadmap

Build and verify each implementation stage before moving on. Record results on the current Windows 10 Pro 22H2 x64 machine and report unavailable hardware and unverified scenarios. Get explicit user approval before running any operation that changes display configuration.

## 1. Project foundation and read-only discovery

**Complete. Hardware verification passed on Windows 10 Pro 22H2 x64.**

Set up the .NET 10 solution and a Windows integration layer that can be used without WPF. Enumerate Win32 display paths, active state, source and target identifiers, hardware names when available, and desktop bounds.

**Acceptance criteria**

- The solution builds with the installed .NET 10 SDK.
- Read-only diagnostics account for all four monitors in the current setup, including the shared monitor. Identical models are distinguishable when Windows provides sufficient identifiers.
- Repeated discovery leaves the display configuration unchanged and reports native API failures clearly.

**Verification results**

- The solution built with .NET SDK 10.0.203. Read-only diagnostics identified all four physical monitors, including the three identical Mi Monitor displays by their distinct device paths. Repeated discovery left the configuration unchanged.
- Discovery of a connected monitor that was already inactive before the CLI performed a disable remains unverified.

## 2. Safe enable, disable, and recovery

**Complete. Hardware verification passed on Windows 10 Pro 22H2 x64.**

Capture the current topology and modes in a local recovery snapshot before applying a change. Validate the proposed configuration with Win32 and refuse any operation that would leave zero active displays. Require timed confirmation with automatic rollback, and use the saved snapshot for recovery from a new CLI process.

**Acceptance criteria**

- A proposed last-display disable is rejected before the native apply call. A failed snapshot also prevents applying the change.
- In an approved hardware test, the shared display can be disabled and re-enabled without unplugging the cable. The remaining displays stay active.
- If confirmation expires or post-apply verification fails, the application attempts to restore the saved configuration and verifies the result. If restoration fails, it reports the error and retains the snapshot. Recovery from a new CLI process is verified in an approved test.

**Verification results**

- Local PowerShell verification passed for snapshot capture and dry runs of `disable` and `restore`. Win32 error 5 (`ERROR_ACCESS_DENIED`) occurred during validation in the Codex sandbox.
- Hardware verification passed for individual display disabling, automatic rollback after the confirmation timeout, confirmed disabling and re-enabling, and recovery from a new CLI process. The restored display returned to its original resolution, refresh rate, and desktop position.
- The shared monitor was used with Windows connected over DisplayPort and the MacBook connected over HDMI. DDC/CI input switching remains untested.
- All 16 automated tests passed. They cover configuration planning, last-display protection, identity matching, snapshot handling, and Win32 structure layouts.
- Recovery after a Windows reboot, rollback after a post-apply verification failure, and the failed-rollback path remain unverified on hardware. Recovery after reconnection or other hardware changes remains unverified when a target is missing, its identity is ambiguous, or its saved source route is unavailable.

## 3. WPF layout and configuration profiles

Show the current layout in WPF, including inactive displays when detectable. Save named profiles locally with display identities, active states, positions, and mode information. Route profile restoration through the same safety and recovery logic as single-display changes.

**Acceptance criteria**

- The layout reflects confirmed Windows state, including displays positioned to the left of or above the primary display.
- Profiles survive application restart. In an approved test, a saved profile restores the intended layout.
- Unavailable displays and ambiguous matches are reported before applying a profile.

### Stage 3.3 configuration profiles and display names

**Implemented. Build, automated tests, CLI checks, and read-only WPF smoke tests passed. Live hardware verification is pending.**

- WPF supports creating, renaming, updating, deleting, and applying saved profiles. It matches profiles against the Windows readback and shows active display counts.
- Profile application uses one configuration transaction with the existing validation, confirmation, rollback, and recovery path. Profile operations live in the shared core for future tray and shortcut actions.
- Custom display names persist by monitor device path. WPF shows the custom name in the layout and selected display card and retains the hardware name in the details.
- Disabled displays use muted colors and dashed borders. Displays with retained positions stay on the map. During confirmation, WPF shows the verified Windows layout and indicates that it is pending.
- On Windows 10 Pro 22H2 x64, the solution build and all 32 tests passed. Read-only WPF smoke testing covered the empty profiles card, name validation, display name editing without saving, map selection, and refresh. The CLI listed four active displays and captured a snapshot. The restore dry run validated the proposed layout and rollback outside the sandbox.
- Follow the [manual profile verification steps](TESTING.md#manual-profile-verification) for live profile application, confirmation, and rollback, and the [WPF hardware verification steps](TESTING.md#manual-wpf-hardware-verification-and-recovery) for interrupted-operation recovery.

## 4. Tray controls, shortcuts, settings, and startup

**Implemented. Build, automated tests, CLI checks, and read-only WPF smoke tests passed. Live hardware and startup verification are pending.**

**Acceptance criteria**

- Tray and shortcut actions use the same validation and recovery path as the main window. Shortcut conflicts are reported.
- Startup is off by default. In an approved test, enabling and disabling startup affects only DisplayManager's registration.
- DisplayManager runs as one WPF instance per user and Windows session. A second launch activates the running instance, and **Exit** releases the tray icon and global shortcuts.

**Verification results**

- An event-driven Windows message window handles shortcut and display notifications while the main window is hidden. General settings and shortcuts persist locally. The tray and shortcuts resolve the current profile or monitor identity before using the existing recovery-aware transaction.
- All 37 automated tests passed on Windows 10 Pro 22H2 x64, including a native registration conflict, hotkey cleanup, duplicate assignment validation, missing targets, settings recovery, and second-instance signaling. CLI help, listing, capture, and dry-run restore passed.
- WPF smoke tests covered isolated preferences, startup into the tray, closing and minimizing to the tray, restoring by the open shortcut and a second launch, and process exit. Use the [manual tray and shortcut verification steps](TESTING.md#manual-tray-and-shortcut-verification) to verify tray mouse actions, actual startup opt-in, external display refresh, and live display changes and recovery.

### Stage 4.1 appearance and localization

**Implemented. Build, automated tests, and isolated WPF smoke checks passed.**

- Settings uses sidebar navigation, themed switches, and inline shortcut actions. The English and Russian interface and Dark and Light palettes update while the application is open.
- Existing settings files retain their general options and shortcuts and default to Dark and English. Appearance preferences save separately from the settings editor draft.
- A themed tray popup shows display counts and profiles directly. The original ICO includes 16, 20, 24, 32, 48, 64, 128, and 256 pixel frames.
- On Windows 10 Pro 22H2 x64, the solution built without warnings and passed all 40 tests. Isolated smoke checks confirmed live appearance changes, saved preferences after restart, shortcut recording and duplicate validation, and Russian labels at minimum Settings size. The tray popup was exercised in both themes through an isolated entry point, including keyboard navigation, dismissal, and application exit.
- See the [manual appearance verification steps](TESTING.md#manual-appearance-verification) for Windows notification-area mouse gestures, mixed DPI and taskbar placement, and live profile application.

### Stage 4.2 UI polish and portable distribution

**Implemented. Release build, automated tests, CLI validation, and isolated WPF checks passed on Windows 10 Pro 22H2 x64.**

- Show a vector application icon in WPF, with localized project information and an About link to the repository. Use the existing multi-resolution icon for Windows integrations.
- Fit the initial window to content and the current monitor work area. Preserve valid user-sized bounds and keep refresh stable while the layout is unchanged.
- Unify display and profile menu outlines. Save settings when changed and keep an existing hotkey if a new assignment fails.
- Publish a self-contained Windows x64 GUI as a single file. Keep the CLI available separately for diagnostics and recovery.
- The Release solution build completed without warnings and all 44 automated tests passed. The CLI listed four displays, captured a snapshot, and validated restore and rollback in an interactive session.
- The portable executable launched from a separate working directory and loaded its bundled WPF native resources. Window placement was checked across four displays at 100% and 125%. Isolated checks covered refresh while scrolled, menu and selection states, both languages and themes, shortcut conflicts, and preferences after restart. The existing app data and startup entry were checked before and after the tests.
- Live display changes, recovery after a real interruption, startup sign-in behavior, and notification-area placement across taskbar configurations remain manual checks.
- See [Stage 4.2 verification procedures](TESTING.md#portable-build-and-isolated-ui-checks).

### Stage 4.4 recovery consistency and reliability

- CLI and WPF enforce a shared unresolved journal under the existing session mutex. CLI user snapshots and read-only diagnostics remain available.
- Verified recovery archives the original journal. An already matching layout needs no apply, and an explicit choice can keep a separately verified current layout while preserving corrupted or unavailable recovery data.
- The main window surfaces unresolved recovery at startup, including tray startup. The recovery dialog reports the reason and saved file locations in both languages.
- Automated coverage includes interrupted child processes with display doubles. See [manual shared journal verification](TESTING.md#manual-shared-journal-verification) for live apply, rollback, session ending, and power-loss cases.
- The Release solution build completed without warnings and all 50 automated tests passed. Read-only Windows 10 Pro 22H2 smoke checks covered CLI listing, snapshot capture and validation, and WPF recovery details in both languages and both themes using isolated fixtures.

## 5. Optional DDC/CI input switching

Assess whether the shared monitor and its connection support switching inputs through DDC/CI. Keep input switching optional and independent of Windows display activation.

**Acceptance criteria**

- Unsupported devices and failed commands produce a clear result. The Windows enable and disable feature works independently.
- Before offering input switching for an identified monitor, verify the intended input on actual hardware with approval and document how to return to the Windows input if DDC/CI becomes unreachable after switching.
