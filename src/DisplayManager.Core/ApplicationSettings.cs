namespace DisplayManager.Core;

internal enum ShortcutKind { OpenWindow, ApplyProfile, ToggleDisplay }
internal enum AppTheme { Dark, Light }
internal enum AppLanguage { English, Russian }

[Flags]
internal enum ShortcutModifiers : uint { Alt = 1, Control = 2, Shift = 4, Windows = 8 }

internal readonly record struct ShortcutKeys(ShortcutModifiers Modifiers, uint VirtualKey)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Error
    {
        get
        {
            const ShortcutModifiers supported = ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Shift;
            if ((Modifiers & ShortcutModifiers.Windows) != 0)
                return "Windows key shortcuts are reserved by Windows.";
            if ((Modifiers & ~supported) != 0)
                return "The shortcut contains an unsupported modifier.";
            if (Modifiers == 0)
                return "Include Ctrl, Alt, or Shift.";
            return VirtualKey switch
            {
                0x7B => "F12 is reserved by Windows.",
                >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x70 and <= 0x87 or
                >= 0x21 and <= 0x28 or 0x2D or 0x2E or >= 0x60 and <= 0x6F or
                0x20 or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDE => null,
                _ => "Choose a letter, number, function key, or supported navigation key."
            };
        }
    }
}

internal sealed record ShortcutAction(ShortcutKind Kind, Guid? ProfileId, string? DevicePath)
{
    public static ShortcutAction Open { get; } = new(ShortcutKind.OpenWindow, null, null);
    public static ShortcutAction Apply(Guid id) => new(ShortcutKind.ApplyProfile, id, null);
    public static ShortcutAction Toggle(string path) => new(ShortcutKind.ToggleDisplay, null, path);

    public bool SameAs(ShortcutAction other) => Kind == other.Kind && ProfileId == other.ProfileId &&
        StringComparer.OrdinalIgnoreCase.Equals(DevicePath, other.DevicePath);

    public void Check()
    {
        bool valid = Kind switch
        {
            ShortcutKind.OpenWindow => ProfileId is null && DevicePath is null,
            ShortcutKind.ApplyProfile => ProfileId is { } id && id != Guid.Empty && DevicePath is null,
            ShortcutKind.ToggleDisplay => ProfileId is null && !string.IsNullOrWhiteSpace(DevicePath),
            _ => false
        };
        if (!valid)
            throw new InvalidOperationException("The shortcut action is invalid.");
    }

    public ResolvedShortcut Resolve(IReadOnlyCollection<ManagedProfile> profiles, IReadOnlyCollection<ManagedDisplay> displays)
    {
        if (Kind == ShortcutKind.OpenWindow)
            return new("Open DisplayManager", null);
        if (Kind == ShortcutKind.ApplyProfile)
        {
            var profile = profiles.SingleOrDefault(profile => profile.Id == ProfileId);
            return profile is null ? new("Apply profile", "The saved profile is missing.")
                : new("Apply {0}", profile.IsCurrent ? "This profile is already current." : profile.BlockReason, profile,
                    NameArguments: [profile.Name]);
        }

        var matches = displays.Where(display =>
            StringComparer.OrdinalIgnoreCase.Equals(DevicePath, display.Target.MonitorDevicePath)).ToArray();
        if (matches.Length != 1)
            return new("Toggle display", matches.Length == 0 ? "The display is unavailable." : "The display identity is ambiguous.");
        var display = matches[0];
        if (display.Target.ConnectionType == "IndirectVirtual")
            return new("Toggle display", "The shortcut requires a physical display.");
        string? name = display.Alias ?? display.Target.MonitorName;
        string label = display.Target.DesktopDeviceName ?? display.LastKnown?.DesktopDeviceName ?? display.Target.TargetId;
        return new("Toggle {0} ({1})", display.Target.IsAvailable ? display.BlockReason : "The display is unavailable.",
            Display: display.Target, NameArguments: [name, label]);
    }
}

internal sealed record ResolvedShortcut(string NameKey, string? BlockReason, ManagedProfile? Profile = null,
    DisplayTarget? Display = null, object?[]? NameArguments = null)
{
    public string Name => string.Format(NameKey, NameArguments?.Select(value => value ?? "Unnamed display").ToArray() ?? []);
}

internal sealed record ShortcutBinding(ShortcutAction Action, ShortcutKeys Keys);

internal sealed record ApplicationSettings(bool StartWithWindows, bool StartInTray, bool CloseToTray, bool MinimizeToTray,
    ShortcutBinding[] Shortcuts, AppTheme Theme = AppTheme.Dark, AppLanguage Language = AppLanguage.English)
{
    public static ApplicationSettings Default => new(false, false, false, false, []);

    public void Check()
    {
        if (Shortcuts is null || Shortcuts.Length > 0xBFFF)
            throw new InvalidOperationException("The shortcut list is invalid.");
        var combinations = new HashSet<ShortcutKeys>();
        var actions = new HashSet<(ShortcutKind Kind, Guid? Profile, string? Path)>();
        foreach (var binding in Shortcuts)
        {
            if (binding?.Action is not { } action)
                throw new InvalidOperationException("The shortcut action is missing.");
            action.Check();
            if (binding.Keys.Error is { } error)
                throw new InvalidOperationException(error);
            if (!combinations.Add(binding.Keys))
                throw new InvalidOperationException("That shortcut is already assigned to another action.");
            if (!actions.Add((action.Kind, action.ProfileId, action.DevicePath?.ToUpperInvariant())))
                throw new InvalidOperationException("Each action can have only one shortcut.");
        }
    }
}

internal sealed class ApplicationSettingsStore(string directory)
{
    private string FilePath => Path.Combine(directory, "settings.json");

    public (ApplicationSettings Settings, string? Warning) Read()
    {
        try
        {
            var document = ConfigurationFile.Read<SettingsDocument>(FilePath);
            if (document is not { Version: 1, Settings: not null })
                throw new InvalidOperationException("The settings file is invalid or uses an unsupported version.");
            document.Settings.Check();
            return (document.Settings with
            {
                Theme = Enum.IsDefined(document.Settings.Theme) ? document.Settings.Theme : AppTheme.Dark,
                Language = Enum.IsDefined(document.Settings.Language) ? document.Settings.Language : AppLanguage.English
            }, null);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return (ApplicationSettings.Default, null);
        }
        catch (Exception error) when (DisplayManagement.IsOperationError(error))
        {
            return (ApplicationSettings.Default, $"Settings could not be loaded. Defaults are in use. {error.Message}");
        }
    }

    public void Save(ApplicationSettings settings)
    {
        settings.Check();
        Directory.CreateDirectory(directory);
        ConfigurationFile.Write(FilePath, new SettingsDocument(1, settings), overwrite: true);
    }

    private sealed record SettingsDocument(int Version, ApplicationSettings Settings);
}
