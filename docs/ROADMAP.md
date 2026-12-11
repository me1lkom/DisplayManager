# DisplayManager roadmap

Build and verify each implementation stage before moving on. Record results on the current Windows 10 Pro 22H2 x64 machine and report unavailable hardware and unverified scenarios. Get explicit user approval before running any operation that changes display configuration.

## 1. Project foundation and read-only discovery

Set up the .NET 10 solution and a Windows integration layer that can be used without WPF. Enumerate Win32 display paths, active state, source and target identifiers, hardware names when available, and desktop bounds.

**Acceptance criteria**

- The solution builds with the installed .NET 10 SDK.
- Read-only diagnostics account for all four monitors in the current setup, including the shared monitor. Identical models are distinguishable when Windows provides sufficient identifiers.
- Repeated discovery leaves the display configuration unchanged and reports native API failures clearly.

## 2. Safe enable, disable, and recovery

Capture the current topology and modes in a local recovery snapshot before applying a change. Validate the proposed configuration with Win32 and refuse any operation that would leave zero active displays. Plan a timed confirmation with automatic rollback, plus a recovery path that can use the saved snapshot after restart.

**Acceptance criteria**

- A proposed last-display disable is rejected before the native apply call. A failed snapshot also prevents applying the change.
- In an approved hardware test, the shared display can be disabled and re-enabled without unplugging the cable. The remaining displays stay active.
- If confirmation expires or post-apply verification fails, the application attempts to restore the saved configuration and verifies the result. If restoration fails, it reports the error and retains the snapshot. Restart recovery is verified in an approved test.

## 3. WPF layout and configuration profiles

Show the current layout in WPF, including inactive displays when detectable. Save named profiles locally with display identities, active states, positions, and mode information. Route profile restoration through the same safety and recovery logic as single-display changes.

**Acceptance criteria**

- The layout reflects confirmed Windows state, including displays positioned to the left of or above the primary display.
- Profiles survive application restart. In an approved test, a saved profile restores the intended layout.
- Unavailable displays and ambiguous matches are reported before applying a profile.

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
