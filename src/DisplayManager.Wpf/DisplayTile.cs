using DisplayManager.Core;

namespace DisplayManager.Wpf;

internal sealed class DisplayTile(ManagedDisplay display) : ObservableObject
{
    private const string Unknown = "Unavailable";
    private bool isSelected;

    public DisplayTarget Target { get; } = display.Target;
    public string? BlockReason { get; } = display.BlockReason;
    private DisplayTarget Mode => Target.IsActive ? Target : display.LastKnown ?? Target;
    public DesktopMode? Placement => Mode.Desktop is { Resolution.Width: > 0, Resolution.Height: > 0 } desktop ? desktop : null;
    public bool HasLastKnownMode => !Target.IsActive && display.LastKnown is not null;
    public string? Alias => display.Alias;
    public bool HasAlias => Alias is not null;
    public bool CanName => display.CanName;
    public string HardwareName => Target.MonitorName ?? display.LastKnown?.MonitorName ?? "Unnamed display";
    public string Name => Alias ?? HardwareName;
    public string Identifier => Mode.DesktopDeviceName ?? Unknown;
    public string Connection => (Target.ConnectionType ?? display.LastKnown?.ConnectionType) switch
    {
        "EmbeddedDisplayPort" => "Embedded DisplayPort",
        "DisplayPortUsbTunnel" => "DisplayPort over USB",
        "IndirectWired" => "Indirect wired",
        "IndirectVirtual" => "Indirect virtual",
        var type => type ?? Unknown
    };
    public string State => !Target.IsAvailable ? "Unavailable" : Target.IsActive ? "Active" : "Disabled";
    public string Availability => Target.IsAvailable ? "Available" : "Unavailable";
    public string Activity => Target.IsActive ? "Active" : Target.IsAvailable ? "Disabled" : "Inactive";
    public string MapState => Target.Desktop?.IsPrimary == true ? $"Primary · {State}" : State;
    public string Resolution => (Mode.Desktop?.Resolution ?? Mode.SignalResolution) is { } size
        ? $"{size.Width} × {size.Height}" : Unknown;
    public string RefreshRate => Mode.RefreshRateHz is { } hertz
        ? FormattableString.Invariant($"{hertz:0.###} Hz") : Unknown;
    public string Position => Mode.Desktop is { } desktop ? $"({desktop.X}, {desktop.Y})" : Unknown;
    public string Primary => Mode.Desktop is { } desktop ? desktop.IsPrimary ? "Yes" : "No" : Unknown;
    public string DisplayNumber => GetDisplayNumber(Mode.DesktopDeviceName) ?? "—";
    public string ChoiceLabel => DisplayNumber != "—"
        ? $"Display {DisplayNumber} · {Name}"
        : $"{Name} · Target {Target.TargetId[(Target.TargetId.LastIndexOf('/') + 1)..]}";
    public string Description => HasLastKnownMode
        ? $"{ChoiceLabel} ({MapState}, last known position)"
        : $"{ChoiceLabel} ({MapState})";

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (isSelected == value)
                return;
            isSelected = value;
            Notify();
        }
    }

    private static string? GetDisplayNumber(string? deviceName)
    {
        const string prefix = "DISPLAY";
        if (deviceName is null)
            return null;

        string name = deviceName[(deviceName.LastIndexOf('\\') + 1)..];
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;

        string number = name[prefix.Length..];
        return number.Length > 0 && number.All(char.IsAsciiDigit) ? number : null;
    }
}
