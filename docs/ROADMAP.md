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
- Follow the [manual profile verification steps](../README.md#manual-profile-verification) for live profile application, confirmation, and rollback, and the [WPF hardware verification steps](../README.md#manual-wpf-hardware-verification-and-recovery) for interrupted-operation recovery.

## 4. Tray controls, shortcuts, and startup

Add tray controls and configurable global shortcuts for supported actions. Offer per-user startup as an explicit opt-in.

**Acceptance criteria**

- Tray and shortcut actions use the same validation and recovery path as the main window. Shortcut conflicts are reported.
- Startup is off by default. In an approved test, enabling and disabling startup affects only DisplayManager's registration.

## 5. Optional DDC/CI input switching

Assess whether the shared monitor and its connection support switching inputs through DDC/CI. Keep input switching optional and independent of Windows display activation.

**Acceptance criteria**

- Unsupported devices and failed commands produce a clear result. The Windows enable and disable feature works independently.
- Before offering input switching for an identified monitor, verify the intended input on actual hardware with approval and document how to return to the Windows input if DDC/CI becomes unreachable after switching.
