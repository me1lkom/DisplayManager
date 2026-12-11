using System.Runtime.InteropServices;
using System.Text.Json;
using DisplayManager;
using static DisplayManager.WindowsDisplayApi;

const string leftPath = @"\\?\DISPLAY#MODEL#left";
const string primaryPath = @"\\?\DISPLAY#MODEL#primary";
const string rightPath = @"\\?\DISPLAY#MODEL#right";
var adapter = new AdapterId(20, 1);
var left = Active(leftPath, targetId: 10, sourceId: 0, x: -2560);
var primary = Active(primaryPath, targetId: 11, sourceId: 1, x: 0);
var right = Active(rightPath, targetId: 12, sourceId: 2, x: 2560);
var baseline = Inventory(left, primary, right);
var saved = baseline.Active.Select(display => display.Settings).ToArray();

var tests = new (string Name, Action Run)[]
{
    ("x64 Win32 sizes and offsets", NativeLayout),
    ("disable uses a full case-insensitive identity and retains other modes", Disable),
    ("display numbers and missing identities are refused", () =>
    {
        Refuse(() => ConfigurationPlanner.Disable(baseline, "DISPLAY1"), "did not expose");
        Refuse(() => ConfigurationPlanner.Disable(baseline, "MODEL"), "did not expose");
    }),
    ("duplicate device path on different targets is refused", () =>
    {
        var collision = left.Route with { Path = right.Route.Path };
        Refuse(() => ConfigurationPlanner.Disable(new([.. baseline.Routes, collision], baseline.Active), leftPath), "ambiguous");
    }),
    ("last active display cannot be disabled", () =>
        Refuse(() => ConfigurationPlanner.Disable(Inventory(primary), primaryPath), "at least one")),
    ("disable cannot move the primary source", () =>
        Refuse(() => ConfigurationPlanner.Disable(baseline, primaryPath), "primary")),
    ("disable cannot leave a gap between remaining displays", () =>
    {
        var far = Active("far", 13, 3, 5120);
        Refuse(() => ConfigurationPlanner.Disable(Inventory(primary, right, far), rightPath), "gap");
    }),
    ("enable restores saved mode on a free route without moving the others", Enable),
    ("enable requires a saved mode and a free route", () =>
    {
        var busy = Inactive(left, primary.Route.Source);
        Refuse(() => ConfigurationPlanner.Enable(new([primary.Route, busy], [primary]), leftPath, saved), "No compatible");
        Refuse(() => ConfigurationPlanner.Enable(new([primary.Route, left.Route], [primary]), leftPath, []), "already active");
        Refuse(() => ConfigurationPlanner.Enable(new([primary.Route, Inactive(left, left.Route.Source)], [primary]), leftPath, []), "no active mode");
    }),
    ("restore rebinds a saved identity to current adapter and target IDs", Restore),
    ("restore refuses an unavailable target and an empty snapshot", () =>
    {
        var unplugged = Inactive(left, left.Route.Source, available: false);
        Refuse(() => ConfigurationPlanner.Restore(new([primary.Route, unplugged], [primary]), saved), "unavailable");
        Refuse(() => ConfigurationPlanner.Restore(baseline, []), "at least one");
    }),
    ("a cloned primary retains its source and mode when one target is disabled", Clone),
    ("verification catches drift in layout, resolution, refresh and active targets", Verify),
    ("a saved file round-trips native settings and cannot be overwritten", Snapshot),
    ("publication failure preserves existing data and removes the temporary file", SnapshotFailure),
    ("command requires an explicit dry-run or apply with a new snapshot path", Commands)
};

int failures = 0;
foreach (var (name, run) in tests)
{
    try
    {
        run();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {name}: {error.Message}");
    }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed.");
return failures == 0 ? 0 : 1;

void Disable()
{
    var plan = ConfigurationPlanner.Disable(baseline, leftPath.ToUpperInvariant());
    Check(plan.Displays.SequenceEqual([primary, right]), "The remaining paths or their settings changed.");
    Check(plan.Paths.Length == 2 && plan.Modes.Length == 4, "Expected two fully specified active paths.");
    Check(plan.Paths[0].Source.ModeIndex == 0 && plan.Paths[0].Target.ModeIndex == 1 &&
        plan.Paths[1].Source.ModeIndex == 2 && plan.Paths[1].Target.ModeIndex == 3, "Incorrect mode indices.");
    Check(plan.Modes[2].Source.X == 2560 && plan.Modes[2].Source.Width == 2560 &&
        plan.Modes[3].Target.VSync.Numerator == 180_000, "An unaffected source or signal mode changed.");
}

void Enable()
{
    var alternateSource = new Endpoint(adapter, 4);
    var inactive = Inactive(left, alternateSource);
    var plan = ConfigurationPlanner.Enable(new([primary.Route, right.Route, inactive], [primary, right]), leftPath, saved);
    Check(plan.Displays.Take(2).SequenceEqual([primary, right]), "An unaffected display changed during enable.");
    Check(plan.Paths[2].Source.Id == 4 && plan.Paths[2].Target.Technology == OutputTechnology.DisplayPort,
        "Expected the free source and saved connector settings.");
    Check(plan.Modes[4].Source.X == -2560 && plan.Modes[5].Target.Equals(left.Settings.Signal),
        "The recovered mode did not match the saved mode.");
}

void Restore()
{
    var newAdapter = new AdapterId(25, 2);
    var changed = baseline.Active.Select(display =>
    {
        var path = display.Route.Path;
        path.Source.Adapter = newAdapter;
        path.Target.Adapter = newAdapter;
        path.Target.Id += 100;
        return display with { Route = display.Route with { Path = path } };
    }).ToArray();

    var plan = ConfigurationPlanner.Restore(Inventory(changed), saved);
    Check(plan.Paths[0].Target.Adapter == newAdapter && plan.Paths[0].Target.Id == 110 &&
        plan.Modes[0].Adapter == newAdapter && plan.Modes[1].Id == 110, "Restore reused stale endpoint identifiers.");
    Check(plan.Displays.Select(display => display.Settings).SequenceEqual(saved), "Restore changed saved modes.");
}

void Clone()
{
    var clone = Active("clone", 14, primary.Route.Source.Id, 0);
    var current = Inventory(primary, clone, right);
    var before = ConfigurationPlanner.Capture(current);
    Check(before.Paths[0].Source.ModeIndex == before.Paths[1].Source.ModeIndex && before.Modes.Length == 5,
        "Clone paths should share a source mode entry.");
    var plan = ConfigurationPlanner.Disable(current, primaryPath);
    Check(plan.Displays.SequenceEqual([clone, right]), "The cloned primary source was lost.");
}

void Verify()
{
    var plan = ConfigurationPlanner.Capture(baseline);
    var refresh = new Rational { Numerator = 180, Denominator = 1 };
    ConfigurationPlanner.Verify(plan, Inventory(left with { Settings = left.Settings with { RefreshRate = refresh } }, primary, right));
    Refuse(() => ConfigurationPlanner.Verify(plan, Inventory(primary, right)), "number");
    refresh.Numerator = 60;
    Refuse(() => ConfigurationPlanner.Verify(plan, Inventory(left with { Settings = left.Settings with { RefreshRate = refresh } }, primary, right)), "different");
    var modeChange = left.Settings.Desktop;
    modeChange.Y = 1;
    Refuse(() => ConfigurationPlanner.Verify(plan, Inventory(left with { Settings = left.Settings with { Desktop = modeChange } }, primary, right)), "different");
    var signalChange = left.Settings.Signal;
    signalChange.ActiveWidth--;
    Refuse(() => ConfigurationPlanner.Verify(plan, Inventory(left with { Settings = left.Settings with { Signal = signalChange } }, primary, right)), "different");
}

void Snapshot()
{
    string directory = Directory.CreateTempSubdirectory("DisplayManager-Tests-").FullName;
    string file = Path.Combine(directory, "baseline.json");
    try
    {
        RecoverySnapshot.Save(file, ConfigurationPlanner.Capture(baseline));
        Check(RecoverySnapshot.Load(file).SequenceEqual(saved), "The snapshot round trip lost native mode data.");
        File.WriteAllText(file, "{}");
        try
        {
            RecoverySnapshot.Load(file);
            throw new Exception("Invalid snapshot accepted.");
        }
        catch (JsonException)
        {
        }
    }
    finally
    {
        File.Delete(file);
        Directory.Delete(directory);
    }
}

void SnapshotFailure()
{
    string directory = Directory.CreateTempSubdirectory("DisplayManager-Tests-").FullName;
    string file = Path.Combine(directory, "baseline.json");
    try
    {
        File.WriteAllText(file, "existing");
        try
        {
            RecoverySnapshot.Save(file, ConfigurationPlanner.Capture(baseline));
            throw new Exception("Existing snapshot was overwritten.");
        }
        catch (IOException)
        {
            Check(File.ReadAllText(file) == "existing", "The existing snapshot changed.");
            Check(Directory.GetFiles(directory).SequenceEqual([file]), "A partial snapshot remained.");
        }
    }
    finally
    {
        File.Delete(file);
        Directory.Delete(directory);
    }
}

void Commands()
{
    Check(ConfigurationCommand.Parse(["disable", leftPath, "--dry-run"]).Snapshot is null, "Dry run has an output file.");
    Check(ConfigurationCommand.Parse(["enable", leftPath, "before.json", "--apply", "new.json"]).From == "before.json",
        "Enable did not read the intended snapshot.");
    try
    {
        ConfigurationCommand.Parse(["restore", "baseline.json", "--apply"]);
        throw new Exception("Apply accepted without a new recovery snapshot.");
    }
    catch (ArgumentException)
    {
    }
}

static void NativeLayout()
{
    Check(IntPtr.Size == 8, "Tests require x64.");
    Check(Marshal.SizeOf<AdapterId>() == 8 && Marshal.SizeOf<Rational>() == 8, "Invalid LUID or rational.");
    Check(Marshal.SizeOf<PathSourceInfo>() == 20 && Marshal.SizeOf<PathTargetInfo>() == 48 &&
        Marshal.SizeOf<PathInfo>() == 72, "Invalid display path layout.");
    Check(Marshal.OffsetOf<PathTargetInfo>(nameof(PathTargetInfo.Available)).ToInt64() == 40 &&
        Marshal.OffsetOf<PathInfo>(nameof(PathInfo.Flags)).ToInt64() == 68, "Invalid display path field offsets.");
    Check(Marshal.SizeOf<SourceMode>() == 20 && Marshal.SizeOf<TargetMode>() == 48 &&
        Marshal.SizeOf<ModeInfo>() == 64 &&
        Marshal.OffsetOf<ModeInfo>(nameof(ModeInfo.Target)).ToInt64() == 16 &&
        Marshal.OffsetOf<ModeInfo>(nameof(ModeInfo.Source)).ToInt64() == 16, "Invalid display mode union.");
    Check(Marshal.SizeOf<DeviceInfoHeader>() == 20 && Marshal.SizeOf<SourceDeviceName>() == 84 &&
        Marshal.SizeOf<TargetDeviceName>() == 420, "Invalid device info packets.");
}

BoundDisplay Active(string identity, uint targetId, uint sourceId, int x)
{
    var refresh = new Rational { Numerator = 180_000, Denominator = 1000 };
    var path = new PathInfo
    {
        Flags = ActivePath,
        Source = new PathSourceInfo { Adapter = adapter, Id = sourceId },
        Target = new PathTargetInfo
        {
            Adapter = adapter, Id = targetId, Available = 1, Technology = OutputTechnology.DisplayPort,
            Rotation = 1, Scaling = 1, ScanLineOrdering = 1, RefreshRate = refresh
        }
    };
    var source = new SourceMode { X = x, Width = 2560, Height = 1440, PixelFormat = 4 };
    var target = new TargetMode
    {
        ActiveWidth = 2560, ActiveHeight = 1440, TotalWidth = 2704, TotalHeight = 1466,
        PixelRate = 713_531_520, HSync = new Rational { Numerator = 263_880, Denominator = 1 }, VSync = refresh,
        ScanLineOrdering = 1
    };
    var route = new DisplayRoute(identity, path);
    return new BoundDisplay(new SavedDisplay(identity, route.Source, source, target, path.Target.Technology,
        path.Target.Rotation, path.Target.Scaling, refresh, path.Target.ScanLineOrdering), route);
}

static DisplayRoute Inactive(BoundDisplay display, Endpoint source, bool available = true)
{
    var path = new PathInfo
    {
        Source = new PathSourceInfo { Id = source.Id, Adapter = source.Adapter, ModeIndex = uint.MaxValue },
        Target = new PathTargetInfo
        {
            Id = display.Route.Target.Id, Adapter = display.Route.Target.Adapter,
            Available = available ? 1 : 0, ModeIndex = uint.MaxValue
        }
    };
    return new DisplayRoute(display.Settings.DevicePath, path);
}

static DisplayConfiguration Inventory(params BoundDisplay[] displays) =>
    new(displays.Select(display => display.Route).ToArray(), displays);

static void Refuse(Action action, string message)
{
    try
    {
        action();
    }
    catch (InvalidOperationException error) when (error.Message.Contains(message, StringComparison.OrdinalIgnoreCase))
    {
        return;
    }
    throw new Exception($"Expected a refusal containing '{message}'.");
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}
