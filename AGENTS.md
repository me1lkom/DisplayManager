# DisplayManager project instructions

- Use C#, .NET 10, and Win32 display configuration APIs on Windows x64. Use WPF for the GUI and verify compatibility on Windows 10 Pro 22H2.
- Keep the UI separate from native Windows API integration. Prefer simple code and minimize dependencies and abstractions. Keep the application fully offline, with no external runtime services or AI dependencies.
- Write code, comments, and documentation in English. Communicate with the user in Russian.
- Build and verify each implementation stage. Report failed checks, unverified behavior, and limitations. Obtain user approval before committing changes.
- Obtain explicit user approval before running any operation that changes the display configuration. Read-only diagnostics may run without approval.
- Preserve the original display configuration before applying changes. Refuse changes that would leave zero active displays. Provide a recovery path and verify it before relying on display changes.
- Request administrator privileges only when strictly necessary. Leave unrelated system settings untouched.
