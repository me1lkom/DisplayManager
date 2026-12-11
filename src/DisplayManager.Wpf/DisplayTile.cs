using DisplayManager.Core;

namespace DisplayManager.Wpf;

internal sealed class DisplayTile(ManagedDisplay model) : ObservableObject
{
    private ManagedDisplay display = model;
    private static string Unknown => L.Get("Unavailable");
    private bool isSelected;

    public DisplayTarget Target => display.Target;
    public string? BlockReason => display.BlockReason;
    private DisplayTarget Mode => Target.IsActive ? Target : display.LastKnown ?? Target;
    public DesktopMode? Placement => Mode.Desktop is { Resolution.Width: > 0, Resolution.Height: > 0 } desktop ? desktop : null;
    public bool HasLastKnownMode => !Target.IsActive && display.LastKnown is not null;
    public string? Alias => display.Alias;
    public bool HasAlias => Alias is not null;
    public bool CanName => display.CanName;
    public string HardwareName => Target.MonitorName ?? display.LastKnown?.MonitorName ?? L.Get("Unnamed display");
    public string Name => Alias ?? HardwareName;
    public string Identifier => Mode.DesktopDeviceName ?? Unknown;
    public string Connection => (Target.ConnectionType ?? display.LastKnown?.ConnectionType) switch
    {
        "EmbeddedDisplayPort" => L.Get("Embedded DisplayPort"),
        "DisplayPortUsbTunnel" => L.Get("DisplayPort over USB"),
        "IndirectWired" => L.Get("Indirect wired"),
        "IndirectVirtual" => L.Get("Indirect virtual"),
        var type => type is null ? Unknown : L.Get(type)
    };
    public string State => !Target.IsAvailable ? "Unavailable" : Target.IsActive ? "Active" : "Disabled";
    public string StateText => L.Get(State);
    public string Availability => L.Get(Target.IsAvailable ? "Available" : "Unavailable");
    public string Activity => L.Get(Target.IsActive ? "Active" : Target.IsAvailable ? "Disabled" : "Inactive");
    public string MapState => Target.Desktop?.IsPrimary == true ? L.Format("Primary · {0}", StateText) : StateText;
    public string Resolution => (Mode.Desktop?.Resolution ?? Mode.SignalResolution) is { } size
        ? $"{size.Width} × {size.Height}" : Unknown;
    public string RefreshRate => Mode.RefreshRateHz is { } hertz
        ? L.Format("{0:0.###} Hz", hertz) : Unknown;
    public string Position => Mode.Desktop is { } desktop ? $"({desktop.X}, {desktop.Y})" : Unknown;
    public string Primary => Mode.Desktop is { } desktop ? L.Get(desktop.IsPrimary ? "Yes" : "No") : Unknown;
    public string DisplayNumber => GetDisplayNumber(Mode.DesktopDeviceName) ?? "—";
    public string ChoiceLabel => DisplayNumber != "—"
        ? L.Format("Display {0} · {1}", DisplayNumber, Name)
        : L.Format("{0} · Target {1}", Name, Target.TargetId[(Target.TargetId.LastIndexOf('/') + 1)..]);
    public string Description => HasLastKnownMode
        ? L.Format("{0} ({1}, last known position)", ChoiceLabel, MapState)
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

    public void RefreshLanguage() => Notify("");

    public void Update(ManagedDisplay updated)
    {
        if (display == updated)
            return;
        display = updated;
        Notify("");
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
