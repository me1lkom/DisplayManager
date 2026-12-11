using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using DisplayManager;
using DisplayManager.Core;
using DisplayManager.Wpf;
using static DisplayManager.Core.WindowsDisplayApi;

const string leftPath = @"\\?\DISPLAY#MODEL#left";
const string primaryPath = @"\\?\DISPLAY#MODEL#primary";
const string rightPath = @"\\?\DISPLAY#MODEL#right";
var adapter = new AdapterId(20, 1);
var left = Active(leftPath, targetId: 10, sourceId: 0, x: -2560);
var primary = Active(primaryPath, targetId: 11, sourceId: 1, x: 0);
var right = Active(rightPath, targetId: 12, sourceId: 2, x: 2560);
var baseline = Inventory(left, primary, right);
var saved = baseline.Active.Select(display => display.Settings).ToArray();

if (args is ["--interrupt-recovery-test", var phase, var testDirectory])
    return InterruptRecoveryChild(phase, testDirectory);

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
    ("command requires an explicit dry-run or apply with a new snapshot path", Commands),
    ("desktop map centers and scales displays above and left of the primary", MapNegativeCoordinates),
    ("desktop map adapts to the viewport without distorting cloned or portrait displays", MapResize),
    ("desktop map handles missing geometry and large desktop extents", MapEmptyAndLarge),
    ("disabled display history survives restart and restores freshly captured modes", HistoryRoundTrip),
    ("remembered unavailable displays stay visible and ambiguous targets cannot be changed", ManagedDisplays),
    ("the last active display and changes during pending recovery are disabled", ManagedGuards),
    ("configuration lock rejects a second worker", ConcurrentChange),
    ("keeping a confirmed configuration verifies it twice", ConfirmationKeeps),
    ("late confirmation, rejection and cancellation roll back", ConfirmationReverts),
    ("initial verification failure rolls back without prompting", ConfirmationVerifyFailure),
    ("CLI and WPF share the unresolved journal gate, and CLI retains its user snapshot", SharedRecoveryGate),
    ("managed recovery verifies and archives the original while retaining the attempt snapshot", RecoveryJournal),
    ("failed rollback retains the original journal and the recovery attempt", FailedRecovery),
    ("corrupt and unavailable recovery data require verified acceptance and preserve original bytes", UnrecoverableJournal),
    ("an already matching desktop resolves an old snapshot without native apply", ResolveMatchingJournal),
    ("cleanup failure keeps the journal and isolated WPF cannot apply or resolve it", RecoveryCleanupFailure),
    ("abrupt exits preserve the correct snapshots through ordinary and recovery phases", InterruptedJournals),
    ("profiles persist across restarts and support create, rename, update and delete", ProfileRoundTrip),
    ("profile matching compares live modes, primary position, identities and active states", ProfileMatching),
    ("profile plans restore the complete active set and reject unavailable or ambiguous identities", ProfilePlanning),
    ("profile storage rejects invalid and corrupted documents and treats missing storage as empty", InvalidProfiles),
    ("display aliases persist by device path, preserve hardware names and can be reset", DisplayAliases),
    ("application settings round-trip and missing or invalid settings use safe defaults", SettingsPersistence),
    ("shortcut validation rejects reserved keys, duplicate assignments and invalid targets", ShortcutValidation),
    ("shortcut actions resolve stable identities and block unavailable, deleted, or ambiguous targets", ShortcutResolution),
    ("Windows reports a competing global shortcut and releases it after disposal", NativeShortcutConflict),
    ("incremental shortcut registration retains the previous assignment on conflict", IncrementalShortcutConflict),
    ("refresh reuses tiles, retains selection, and updates changed placement", RefreshTiles),
    ("window bounds fit the work area even for disconnected monitors", Placement),
    ("startup command points at the portable executable", StartupCommand),
    ("the secondary instance forwards activation and a new instance can take over after exit", InstanceActivation),
    ("theme and language persist without changing general settings or shortcuts", AppearancePersistence),
    ("legacy settings inherit safe appearance defaults and retain all existing preferences", AppearanceMigration),
    ("Russian UI resources preserve format fields, user data, and native diagnostics", LocalizedText)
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

void HistoryRoundTrip() => WithStore((directory, store) =>
{
    var remembered = Visible(left) with { Desktop = new DesktopMode(new Resolution(800, 600), -800, 0), RefreshRateHz = 60 };
    store.Remember(remembered, saved);

    var reloaded = new DisplayManagementStore(directory).ReadHistory()[leftPath.ToUpperInvariant()];
    Check(reloaded.LastKnown.Desktop is { X: -2560, Resolution.Width: 2560 } && reloaded.LastKnown.RefreshRateHz == 180,
        "History should use the current native snapshot, not stale discovery.");
    Check(reloaded.Configuration.SequenceEqual(saved), "History lost the native mode or clone information.");

    var inactive = Inactive(left, left.Route.Source);
    var present = Visible(left) with { IsActive = false, Desktop = null, RefreshRateHz = null };
    var displays = DisplayManagement.BuildDisplayList([Visible(primary), present],
        new DisplayManagementStore(directory).ReadHistory(), false, new([primary.Route, inactive], [primary]), null);
    var selected = displays.Single(display => display.Target.MonitorDevicePath == leftPath);
    Check(!selected.Target.IsActive && selected.LastKnown?.Desktop?.X == -2560 && selected.BlockReason is null,
        "A known inactive display did not retain its mode or enable eligibility.");
});

void ManagedDisplays() => WithStore((_, store) =>
{
    store.Remember(Visible(left), saved);
    var history = store.ReadHistory();
    var anonymous = Visible(right) with { MonitorDevicePath = null, MonitorName = null, IsActive = false, IsAvailable = false };
    var missing = DisplayManagement.BuildDisplayList([Visible(primary), anonymous], history, false, Inventory(primary), null);
    var unavailable = missing.Single(display => display.Target.MonitorDevicePath == leftPath);
    Check(missing.Length == 2 && !unavailable.Target.IsAvailable && unavailable.Target.Desktop is null &&
        unavailable.LastKnown?.Desktop?.X == -2560 && unavailable.BlockReason is not null,
        "Expected an unavailable history tile and no anonymous output.");

    var duplicate = Visible(right) with { MonitorDevicePath = leftPath.ToUpperInvariant() };
    var ambiguous = DisplayManagement.BuildDisplayList([Visible(left), duplicate], history, false, baseline, null);
    Check(ambiguous.Length == 2 && ambiguous.All(display => display.LastKnown is null &&
        display.BlockReason?.Contains("unique monitor identity", StringComparison.Ordinal) == true),
        "Ambiguous device paths must not inherit history or permit a change.");
});

void ManagedGuards()
{
    var last = DisplayManagement.BuildDisplayList([Visible(primary)], [], false, Inventory(primary), null).Single();
    Check(last.BlockReason?.Contains("at least one", StringComparison.Ordinal) == true, "The last active display can be disabled.");
    var pending = DisplayManagement.BuildDisplayList([Visible(left)], [], true, baseline, null).Single();
    Check(pending.BlockReason?.Contains("interrupted", StringComparison.Ordinal) == true, "A pending recovery permits another change.");
}

void ProfileRoundTrip() => WithStore((directory, _) =>
{
    var file = new DisplayPreferences(directory);
    Check(file.ReadProfiles().Length == 0, "Missing profile file should give an empty list.");
    var inactive = Inactive(right, right.Route.Source);
    var layout = new DisplayConfiguration([left.Route, primary.Route, inactive], [left, primary]);
    var profile = DisplayProfile.Capture(Guid.NewGuid(), "  Work  ", layout);
    file.Add(profile);
    Refuse(() => file.Add(profile with { Id = Guid.NewGuid(), Name = "work" }), "already exists");

    var reopened = new DisplayPreferences(directory);
    var persisted = reopened.ReadProfiles().Single();
    Check(persisted.Id == profile.Id && persisted.Name == "Work" && persisted.Active.SequenceEqual(saved[..2]) &&
        persisted.Inactive.SequenceEqual([rightPath]), "Profile data did not survive reopening.");

    reopened.Rename(profile.Id, "Desk");
    reopened.Update(profile.Id, baseline);
    var updated = file.ReadProfiles().Single();
    Check(updated.Id == profile.Id && updated.Name == "Desk" && updated.Active.SequenceEqual(saved) &&
        updated.Inactive.Length == 0, "Updating the configuration lost the name, ID, or modes.");
    file.Delete(profile.Id);
    Check(reopened.ReadProfiles().Length == 0, "The deleted profile returned after reopening.");
    Refuse(() => reopened.Rename(profile.Id, "Gone"), "no longer saved");
});

void ProfileMatching()
{
    var profile = DisplayProfile.Capture(Guid.NewGuid(), "Work", baseline);
    var rebound = Active(leftPath.ToUpperInvariant(), 25, 5, -2560);
    Check(profile.Matches(Inventory(right, primary, rebound)), "Transient route IDs, order, or casing affected matching.");
    Check(!profile.Matches(Inventory(primary, right)), "A missing active display matched.");

    var slower = left with { Settings = left.Settings with { RefreshRate = new Rational { Numerator = 60, Denominator = 1 } } };
    Check(!profile.Matches(Inventory(slower, primary, right)), "A different refresh rate matched.");
    var equivalent = left with { Settings = left.Settings with { RefreshRate = new Rational { Numerator = 180, Denominator = 1 } } };
    Check(profile.Matches(Inventory(equivalent, primary, right)), "Equivalent rational refresh rates did not match.");
    Check(!profile.Matches(Inventory(Active(leftPath, 10, 0, 0), Active(primaryPath, 11, 1, -2560), right)),
        "A different primary display matched.");

    var inactive = Inactive(left, left.Route.Source);
    var secondary = new DisplayConfiguration([primary.Route, right.Route, inactive], [primary, right]);
    var reduced = DisplayProfile.Capture(Guid.NewGuid(), "Reduced", secondary);
    Check(reduced.Matches(secondary) && !reduced.Matches(baseline) && !reduced.Matches(Inventory(primary, right)),
        "Matching ignored an active-state difference or an unavailable saved display.");
}

void ProfilePlanning()
{
    var inactive = Inactive(left, left.Route.Source);
    var reduced = new DisplayConfiguration([primary.Route, right.Route, inactive], [primary, right]);
    var profile = DisplayProfile.Capture(Guid.NewGuid(), "Full", baseline);
    Check(profile.Plan(reduced).Displays.Select(display => display.Settings).SequenceEqual(saved),
        "A profile plan should restore the full active set together.");
    var smaller = DisplayProfile.Capture(Guid.NewGuid(), "Reduced", reduced);
    Check(smaller.Plan(baseline).Displays.Select(display => display.Settings).SequenceEqual(saved[1..]),
        "A profile plan should omit every display saved as inactive.");

    Refuse(() => profile.Plan(Inventory(primary, right)), "did not expose");
    var unavailable = Inactive(left, left.Route.Source, available: false);
    var unplugged = new DisplayConfiguration([primary.Route, right.Route, unavailable], [primary, right]);
    Refuse(() => profile.Plan(unplugged), "unavailable");
    Refuse(() => smaller.Plan(unplugged), "unavailable");
    var duplicate = inactive with { Path = right.Route.Path };
    var ambiguous = new DisplayConfiguration([.. reduced.Routes, duplicate], reduced.Active);
    Refuse(() => profile.Plan(ambiguous), "ambiguous");
    Refuse(() => DisplayProfile.Capture(Guid.NewGuid(), "Ambiguous", ambiguous), "ambiguous");
}

void InvalidProfiles() => WithStore((directory, _) =>
{
    var preferences = new DisplayPreferences(directory);
    var valid = DisplayProfile.Capture(Guid.NewGuid(), "Work", baseline);
    Refuse(() => preferences.Add(valid with { Name = " " }), "incomplete");
    Refuse(() => preferences.Add(valid with { Active = [] }), "at least one");
    Refuse(() => preferences.Add(valid with { Inactive = [leftPath.ToUpperInvariant()] }), "ambiguous");
    var noPrimary = valid with { Active = [left.Settings] };
    Refuse(() => preferences.Add(noPrimary), "primary display");
    string file = Path.Combine(directory, "profiles.json");
    File.WriteAllText(file, """{"Version":2,"Profiles":[]}""");
    Refuse(() => preferences.ReadProfiles(), "unsupported version");
    File.WriteAllText(file, """{"Version":1,"Profiles":[null]}""");
    Refuse(() => preferences.ReadProfiles(), "missing or duplicate");

    foreach (string corrupted in new[] { """{"Version":1}""", """{"Version":1,"Profiles":[""" })
    {
        File.WriteAllText(file, corrupted);
        try
        {
            preferences.Add(valid);
            throw new Exception("Invalid profile data was silently replaced.");
        }
        catch (JsonException)
        {
            Check(File.ReadAllText(file) == corrupted, "An unsuccessful edit changed the profile file.");
        }
    }
});

void DisplayAliases() => WithStore((directory, _) =>
{
    var preferences = new DisplayPreferences(directory);
    Check(preferences.ReadAliases().Count == 0, "Missing aliases should give an empty list.");
    preferences.SetAlias(leftPath, "  Shared monitor  ");
    var aliases = new DisplayPreferences(directory).ReadAliases();
    var displays = DisplayManagement.BuildDisplayList([Visible(left), Visible(right)], [], false, baseline, null, aliases);
    Check(displays[0].Alias == "Shared monitor" && displays[0].CanName && displays[0].Target.MonitorName == Visible(left).MonitorName &&
        displays[1].Alias is null, "A device alias must preserve its hardware name and stay scoped to its identity.");
    var duplicate = Visible(right) with { MonitorDevicePath = leftPath.ToUpperInvariant() };
    Check(DisplayManagement.BuildDisplayList([Visible(left), duplicate], [], false, baseline, null, aliases)
        .All(display => display.Alias is null && !display.CanName), "Ambiguous displays inherited an alias.");
    Refuse(() => preferences.SetAlias(leftPath, " "), "Enter a name");
    preferences.SetAlias(leftPath.ToUpperInvariant(), null);
    Check(new DisplayPreferences(directory).ReadAliases().Count == 0, "Reset did not persist.");
});

void SettingsPersistence() => WithStore((directory, _) =>
{
    var file = new ApplicationSettingsStore(directory);
    var (defaults, warning) = file.Read();
    Check(!defaults.StartWithWindows && !defaults.StartInTray && !defaults.CloseToTray && !defaults.MinimizeToTray &&
        defaults.Shortcuts.Length == 0 && warning is null, "Missing settings should use safe defaults.");
    var shortcuts = new[]
    {
        new ShortcutBinding(ShortcutAction.Open, new(ShortcutModifiers.Control, 0x41)),
        new ShortcutBinding(ShortcutAction.Apply(Guid.NewGuid()), new(ShortcutModifiers.Control, 0x42)),
        new ShortcutBinding(ShortcutAction.Toggle(leftPath), new(ShortcutModifiers.Alt, 0x43))
    };
    var savedSettings = new ApplicationSettings(true, true, true, true, shortcuts);
    file.Save(savedSettings);
    var (reopened, readError) = new ApplicationSettingsStore(directory).Read();
    Check(reopened.StartWithWindows && reopened.StartInTray && reopened.CloseToTray && reopened.MinimizeToTray &&
        reopened.Shortcuts.SequenceEqual(shortcuts) && readError is null, "Settings lost preferences after reopening.");

    foreach (string damaged in new[] { "{", """{"Version":2,"Settings":{}}""", """{"Version":1,"Settings":null}""" })
    {
        string path = Path.Combine(directory, "settings.json");
        File.WriteAllText(path, damaged);
        var (settings, error) = file.Read();
        Check(!settings.StartWithWindows && settings.Shortcuts.Length == 0 && error is not null &&
            File.ReadAllText(path) == damaged, "Invalid settings were used or overwritten during startup.");
    }
});

void ShortcutValidation()
{
    var key = new ShortcutKeys(ShortcutModifiers.Control, 0x41);
    void Validate(params ShortcutBinding[] bindings) => (ApplicationSettings.Default with { Shortcuts = bindings }).Check();
    Validate(new ShortcutBinding(ShortcutAction.Open, key));
    Refuse(() => Validate(new ShortcutBinding(ShortcutAction.Open, key with { Modifiers = 0 })), "Include Ctrl");
    Refuse(() => Validate(new ShortcutBinding(ShortcutAction.Open, key with { VirtualKey = 0x7B })), "F12");
    Refuse(() => Validate(new ShortcutBinding(ShortcutAction.Open, key with { Modifiers = ShortcutModifiers.Windows })), "reserved");
    Refuse(() => Validate(new ShortcutBinding(ShortcutAction.Open, key), new(ShortcutAction.Toggle(leftPath), key)), "already assigned");
    Refuse(() => Validate(new ShortcutBinding(ShortcutAction.Toggle(leftPath), key),
        new(ShortcutAction.Toggle(leftPath.ToUpperInvariant()), key with { VirtualKey = 0x42 })), "only one");
    Refuse(() => Validate(new ShortcutBinding(ShortcutAction.Apply(Guid.Empty), key)), "invalid");
    Refuse(() => Validate(new ShortcutBinding(ShortcutAction.Toggle(" "), key)), "invalid");
}

void ShortcutResolution()
{
    var profile = DisplayProfile.Capture(Guid.NewGuid(), "Office", baseline);
    var action = ShortcutAction.Apply(profile.Id);
    var renamed = new ManagedProfile(profile with { Name = "Desk" }, false, null);
    Check(action.Resolve([renamed], []).Profile == renamed && action.Resolve([renamed], []).Name == "Apply Desk",
        "A rename changed the shortcut's profile identity.");
    Check(action.Resolve([renamed with { IsCurrent = true }], []).BlockReason is not null &&
        action.Resolve([renamed with { BlockReason = "Display unavailable" }], []).BlockReason is not null &&
        action.Resolve([renamed with { Profile = profile with { Id = Guid.NewGuid() } }], []).Profile is null,
        "A current, blocked, or deleted profile could be applied.");

    var toggle = ShortcutAction.Toggle(leftPath.ToUpperInvariant());
    var display = new ManagedDisplay(Visible(left), null, null, "Shared");
    var currentDisplay = toggle.Resolve([], [display]);
    Check(currentDisplay.Display == display.Target && currentDisplay.BlockReason is null &&
        currentDisplay.Name.Contains("Shared", StringComparison.Ordinal), "The monitor alias or device path did not resolve.");
    Check(toggle.Resolve([], []).BlockReason is not null &&
        toggle.Resolve([], [display, display]).BlockReason is not null &&
        toggle.Resolve([], [display with { Target = display.Target with { IsAvailable = false } }]).BlockReason is not null &&
        toggle.Resolve([], [display with { Target = display.Target with { ConnectionType = "IndirectVirtual" } }]).BlockReason is not null,
        "An unavailable, ambiguous, or virtual target could be toggled.");
    Check(ShortcutAction.Open.Resolve([], []).BlockReason is null, "The open action should be independent of discovery.");
}

static void NativeShortcutConflict()
{
    const ShortcutModifiers modifiers = ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Shift;
    ShortcutBinding? chosen = null;
    using (var owner = new GlobalHotkeys(0))
    {
        for (uint key = 0x7C; key <= 0x87; key++)
        {
            var candidate = new ShortcutBinding(ShortcutAction.Open, new(modifiers, key));
            owner.Register([candidate]);
            if (owner.Errors.Count != 0)
                continue;
            nint payload = (nint)((key << 16) | (uint)modifiers);
            Check(owner.Resolve(checked((int)(key - 0x7C + 1)), payload) == ShortcutAction.Open &&
                owner.Resolve(checked((int)(key - 0x7C + 1)), payload ^ 1) is null,
                "The Windows message did not resolve the registered combination correctly.");
            chosen = candidate;
            break;
        }
        Check(chosen is not null, "No test combination was available for native hotkey registration.");
        var collision = Task.Run(() =>
        {
            using var competitor = new GlobalHotkeys(0);
            competitor.Register([chosen!]);
            return competitor.Errors.GetValueOrDefault(chosen!.Keys);
        }).GetAwaiter().GetResult();
        Check(collision?.StartsWith("Conflict:", StringComparison.Ordinal) == true, "Windows did not report the registration conflict.");
    }

    using var afterExit = new GlobalHotkeys(0);
    afterExit.Register([chosen!]);
    Check(afterExit.Errors.Count == 0, "Exiting did not release the registered shortcut.");
}

static void IncrementalShortcutConflict()
{
    const ShortcutModifiers modifiers = ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Shift;
    using var registrations = new GlobalHotkeys(0);
    uint chosen = 0;
    for (uint key = 0x7C; key <= 0x87 && chosen == 0; key++)
        if (registrations.TryAdd(new(ShortcutAction.Open, new(modifiers, key)), out _))
            chosen = key;
    Check(chosen != 0, "No test combination was available.");
    using var ready = new ManualResetEventSlim();
    using var finished = new ManualResetEventSlim();
    uint conflicting = 0;
    var competing = Task.Run(() =>
    {
        using var other = new GlobalHotkeys(0);
        for (uint key = 0x7C; key <= 0x87 && conflicting == 0; key++)
            if (key != chosen && other.TryAdd(new(ShortcutAction.Open, new(modifiers, key)), out _))
                conflicting = key;
        ready.Set();
        finished.Wait();
    });
    try
    {
        Check(ready.Wait(TimeSpan.FromSeconds(3)) && conflicting != 0, "No test combination was reserved.");
        Check(!registrations.TryAdd(new(ShortcutAction.Open, new(modifiers, conflicting)), out string? error) &&
            error?.StartsWith("Conflict:", StringComparison.Ordinal) == true, "Windows accepted the conflicting replacement.");
        int id = (int)(chosen - 0x7C + 1);
        nint payload = (nint)((chosen << 16) | (uint)modifiers);
        Check(registrations.Resolve(id, payload) == ShortcutAction.Open, "The original shortcut was lost.");
        registrations.Remove(new(modifiers, chosen));
        Check(registrations.Resolve(id, payload) is null, "Removing a shortcut left a live registration.");
    }
    finally
    {
        finished.Set();
        competing.GetAwaiter().GetResult();
    }
}

static void RefreshTiles()
{
    var mode = new DesktopMode(new(1920, 1080), 0, 0);
    var target = new DisplayTarget("route", "source", @"\\.\DISPLAY1", "Monitor", "device", "HDMI",
        true, true, mode, mode.Resolution, 60);
    var first = new ManagedDisplay(target, null, "Primary display");
    var historical = new ManagedDisplay(target with { MonitorDevicePath = "disconnected", IsActive = false,
        IsAvailable = false, Desktop = null }, target with { Desktop = mode with { X = -1920 } }, "Unavailable");
    var model = new MainViewModel("");
    model.UpdateDiscovery(new([first, historical], false, [], true, [], null));
    var originalMap = model.MapTiles;
    var selected = model.Selected;
    model.UpdateDiscovery(new([first with { }, historical with { }], false, [], true, [], null));
    Check(ReferenceEquals(originalMap, model.MapTiles) && ReferenceEquals(selected, model.Selected),
        "Identical discovery recreated the map or selection.");
    var moved = target with { Desktop = mode with { Y = -1080 } };
    model.UpdateDiscovery(new([first with { Target = moved, Alias = "Desk" }, historical], false, [], true, [], null));
    Check(ReferenceEquals(selected, model.Selected) && model.Selected?.Placement?.Y == -1080 &&
        model.Selected.Name == "Desk", "A tile update lost the selection or kept stale display data.");
    model.UpdateDiscovery(new([first with { Target = moved with { TargetId = "new-route" } }, historical],
        false, [], true, [], null));
    Check(model.Selected?.Target.MonitorDevicePath == "device", "Changing a Windows route lost the selected monitor.");
}

static void Placement()
{
    var area = new System.Drawing.Rectangle(-1600, 20, 1600, 880);
    var saved = new WindowPlacement(-250, 800, 900, 700, 900, 700);
    var fitted = WindowPlacement.Fit(area, saved, 900, 700);
    Check(area.Contains(fitted) && fitted.Right == 0 && fitted.Bottom == 900, "The saved bounds were not clamped.");
    var disconnected = saved with { X = 5000 };
    Check(WindowPlacement.Fit(area, disconnected, 2000, 1000) == area, "Oversized bounds escaped the work area.");
    Check(WindowPlacement.Fit(area, disconnected, 900, 700).X == -1250, "A disconnected position was not centered.");
}

static void StartupCommand()
{
    const string exe = @"G:\Portable Apps\DisplayManager.exe";
    Check(StartupRegistration.CommandFor(exe, "") == $"\"{exe}\"", "Startup did not quote the portable executable.");
    Check(StartupRegistration.CommandFor(@"C:\Program Files\dotnet\dotnet.exe", "app.dll") ==
        "\"C:\\Program Files\\dotnet\\dotnet.exe\" \"app.dll\"", "Development startup lost the entry assembly.");
}

static void InstanceActivation()
{
    string name = $@"Local\DisplayManager.Test.{Guid.NewGuid():N}";
    using var activated = new ManualResetEventSlim();
    using (var primary = new SingleInstance(name))
    {
        Check(primary.IsPrimary, "The first instance could not claim ownership.");
        Task.Run(() =>
        {
            using var secondary = new SingleInstance(name);
            Check(!secondary.IsPrimary, "The second instance claimed ownership.");
            secondary.SignalPrimary();
        }).GetAwaiter().GetResult();
        primary.Listen(activated.Set);
        Check(activated.Wait(TimeSpan.FromSeconds(3)), "The activation sent during startup was lost.");
    }

    using var replacement = new SingleInstance(name);
    Check(replacement.IsPrimary, "A new instance could not start after exit.");
}

static void AppearancePersistence() => WithStore((directory, _) =>
{
    var file = new ApplicationSettingsStore(directory);
    var binding = new ShortcutBinding(ShortcutAction.Open, new(ShortcutModifiers.Control, 0x41));
    var original = new ApplicationSettings(false, true, true, false, [binding], AppTheme.Light, AppLanguage.Russian);
    file.Save(original);
    var (restored, warning) = new ApplicationSettingsStore(directory).Read();
    Check(restored.Theme == AppTheme.Light && restored.Language == AppLanguage.Russian && warning is null &&
        restored.StartInTray && restored.CloseToTray && !restored.StartWithWindows && !restored.MinimizeToTray &&
        restored.Shortcuts.SequenceEqual(original.Shortcuts), "Appearance preferences were lost or general settings were changed.");
});

static void AppearanceMigration() => WithStore((directory, _) =>
{
    var binding = new ShortcutBinding(ShortcutAction.Open, new(ShortcutModifiers.Control, 0x41));
    var previous = new { StartWithWindows = true, StartInTray = true, CloseToTray = false, MinimizeToTray = true,
        Shortcuts = new[] { binding } };
    string path = Path.Combine(directory, "settings.json");
    ConfigurationFile.Write(path, new { Version = 1, Settings = previous });
    var file = new ApplicationSettingsStore(directory);
    var (migrated, warning) = file.Read();
    Check(migrated.Theme == AppTheme.Dark && migrated.Language == AppLanguage.English && warning is null &&
        migrated.StartWithWindows && migrated.StartInTray && !migrated.CloseToTray && migrated.MinimizeToTray &&
        migrated.Shortcuts.SequenceEqual(previous.Shortcuts), "The old settings did not survive migration.");

    file.Save(migrated with { Theme = (AppTheme)99, Language = (AppLanguage)99 });
    var (fallback, fallbackWarning) = file.Read();
    Check(fallback.Theme == AppTheme.Dark && fallback.Language == AppLanguage.English && fallbackWarning is null &&
        fallback.StartWithWindows && fallback.Shortcuts.SequenceEqual(previous.Shortcuts),
        "An unknown appearance value reset unrelated preferences.");
});

static void LocalizedText()
{
    const AppLanguage russian = AppLanguage.Russian;
    string[] common =
    [
        "General", "Appearance", "Keyboard shortcuts", "About", "Built with Codex", "Project repository on GitHub",
        "Technology stack", "Open DisplayManager", "Exit",
        "Display layout", "Refresh displays", "Profiles", "New profile", "Current", "Restore saved layout",
        "Keep this display layout?", "Keep changes", "Revert", "That shortcut is already assigned to another action.",
        "Windows denied the change. Use a local desktop session.", "Apply {0}", "Toggle {0} ({1})"
    ];
    Check(common.All(UiText.Translations.ContainsKey), "A major UI surface has incomplete translations.");
    foreach (var (english, translated) in UiText.Translations)
    {
        Check(!string.IsNullOrWhiteSpace(translated) &&
            System.Text.CompositeFormat.Parse(english).MinimumArgumentCount ==
            System.Text.CompositeFormat.Parse(translated).MinimumArgumentCount, $"Missing or incompatible translation for {english}.");
    }

    string Plural(int count) => UiText.Plural(russian, count, "{0} active display", "{0} active displays", "{0} active displays (few)");
    Check(Plural(1) == "1 активный дисплей" && Plural(2) == "2 активных дисплея" && Plural(5) == "5 активных дисплеев" &&
        Plural(11) == "11 активных дисплеев" && Plural(21) == "21 активный дисплей" &&
        Plural(24) == "24 активных дисплея", "Russian plural forms do not cover the expected count ranges.");
    const string userProfile = "Travel {Lab} / Mi Monitor";
    Check(UiText.Format(russian, "Apply {0}", userProfile) == $"Применить «{userProfile}»" &&
        UiText.Format(AppLanguage.English, "Apply {0}", userProfile) == $"Apply {userProfile}", "User data was translated or written incorrectly.");
    const string native = "SetDisplayConfig failed (Win32 5): Access denied.";
    Check(UiText.Diagnostic(russian, $"Profiles could not be loaded. {native}") == $"Не удалось загрузить профили. {native}" &&
        UiText.Diagnostic(russian, "Windows did not report a usable Source mode for 123.") ==
        "Windows не сообщила подходящий режим Source для 123." &&
        UiText.Diagnostic(russian, native) == native, "A localized diagnostic lost its native details.");
}

static void ConcurrentChange()
{
    ConfigurationLock.Run(() =>
    {
        Task.Run(() => Refuse(() => ConfigurationLock.Run(() => true), "in progress")).GetAwaiter().GetResult();
        return true;
    });
    Check(ConfigurationLock.Run(() => true), "The configuration lock was not released.");
}

static void ConfirmationKeeps()
{
    var clock = new TestClock();
    int verifies = 0;
    var outcome = ConfigurationChange.Complete(() => verifies++, () => verifies++, () => throw new Exception("Unexpected revert."),
        deadline =>
        {
            clock.Advance(TimeSpan.FromSeconds(19));
            Check(deadline.Remaining == TimeSpan.FromSeconds(1), "Incorrect time left to keep.");
            return true;
        }, clock: clock);
    Check(outcome.Confirmed && verifies == 2 && outcome.RollbackError is null, "A kept configuration must be read back again.");
}

static void ConfirmationReverts()
{
    var clock = new TestClock();
    int reverts = 0;
    ConfigurationOutcome Attempt(Func<ConfirmationDeadline, bool> confirm, CancellationToken cancellation = default) =>
        ConfigurationChange.Complete(() => { }, () => throw new Exception("Unexpected keep."), () => reverts++,
            confirm, cancellation, clock);

    var late = Attempt(deadline =>
    {
        clock.Advance(ConfirmationDeadline.Duration);
        Check(deadline.Remaining == TimeSpan.Zero, "A timed-out confirmation must have no remaining time.");
        return true;
    });
    var rejected = Attempt(_ => false);
    using var cancel = new CancellationTokenSource();
    var canceled = Attempt(_ =>
    {
        cancel.Cancel();
        return true;
    }, cancel.Token);
    var skipped = ConfigurationChange.Complete(() => throw new Exception("Unexpected apply."), () => { },
        () => reverts++, _ => true, cancel.Token, clock);
    Check(!late.Confirmed && !rejected.Confirmed && !canceled.Confirmed && !skipped.Started && reverts == 3,
        "Only in-flight operations should roll back.");
}

static void ConfirmationVerifyFailure()
{
    var failure = new InvalidOperationException("Read-back mismatch.");
    int reverted = 0;
    var result = ConfigurationChange.Complete(() => throw failure, () => { }, () => reverted++,
        _ => throw new Exception("Unexpected confirmation."));
    Check(!result.Confirmed && ReferenceEquals(result.ApplyError, failure) && result.RollbackError is null && reverted == 1,
        "A verification failure must roll back without asking for confirmation.");
}

void SharedRecoveryGate() => WithStore((directory, _) =>
{
    var reduced = ConfigurationPlanner.Disable(baseline, leftPath);
    var live = baseline;
    int applies = 0;
    var access = new ConfigurationAccess(_ => live, _ => { }, plan =>
    {
        applies++;
        live = ScreenWithPlan(plan);
    });
    var recovery = new ManagedRecovery(directory, access);
    var wpf = new DisplayManagement(directory, access);
    string userSnapshot = Path.Combine(directory, "user.json");
    var cli = ConfigurationCommand.Parse(["disable", leftPath, "--apply", userSnapshot]);
    RecoverySnapshot.Save(recovery.PendingFile, ConfigurationPlanner.Capture(baseline));
    Refuse(() => cli.Apply(recovery, _ => true, default), "Resolve the recovery journal");
    Refuse(() => wpf.Change(Visible(left), _ => true, default), "Resolve the recovery journal");
    Refuse(() => wpf.ApplyProfile(Guid.NewGuid(), _ => true, default), "Resolve the recovery journal");
    Check(ConfigurationCommand.Parse(["disable", leftPath, "--dry-run"]).DryRun(access) == 2 && recovery.HasPending,
        "A pending journal must leave dry-run planning available.");
    Check(applies == 0 && !File.Exists(userSnapshot), "A blocked ordinary operation touched the desktop or user snapshot.");

    recovery.Restore(_ => throw new Exception("No confirmation expected."), default);
    var result = cli.Apply(recovery, _ =>
    {
        Check(File.Exists(recovery.PendingFile) && File.Exists(userSnapshot), "Both snapshots must precede confirmation.");
        return true;
    }, default);
    Check(result.Change.Confirmed && !recovery.HasPending && applies == 1, "The verified CLI change left a blocking journal.");
    Check(RecoverySnapshot.Load(userSnapshot).SequenceEqual(saved), "CLI user snapshot was not preserved.");
    Check(live.Active.Length == reduced.Displays.Length, "The fake CLI operation did not apply the proposed layout.");
});

void RecoveryJournal() => WithStore((directory, _) =>
{
    var live = ScreenWithPlan(ConfigurationPlanner.Disable(baseline, leftPath));
    var access = new ConfigurationAccess(_ => live, _ => { }, plan => live = ScreenWithPlan(plan));
    var recovery = new ManagedRecovery(directory, access);
    var original = ConfigurationPlanner.Capture(baseline);
    RecoverySnapshot.Save(recovery.PendingFile, original);
    string bytes = File.ReadAllText(recovery.PendingFile);
    var reverted = recovery.Restore(_ => false, default);
    Check(!reverted.Change.Confirmed && reverted.Change.RollbackError is null &&
        recovery.HasPending && File.Exists(reverted.AttemptSnapshot), "A reverted attempt lost a recovery file.");
    Check(live.Active.Length == 2, "Reverting recovery did not restore the desktop from before the attempt.");

    var result = recovery.Restore(_ => true, default);
    Check(result.Resolution == RecoveryResolution.Restored && !recovery.HasPending &&
        File.ReadAllText(result.Archive!) == bytes && File.Exists(result.AttemptSnapshot),
        "Verified recovery failed to archive the original or preserve the attempt.");
    ConfigurationPlanner.Verify(original, live);
});

void FailedRecovery() => WithStore((directory, _) =>
{
    var live = ScreenWithPlan(ConfigurationPlanner.Disable(baseline, leftPath));
    var access = new ConfigurationAccess(_ => live, _ => { }, _ => throw new IOException("Fake apply/rollback failure."));
    var recovery = new ManagedRecovery(directory, access);
    RecoverySnapshot.Save(recovery.PendingFile, ConfigurationPlanner.Capture(baseline));
    string bytes = File.ReadAllText(recovery.PendingFile);
    var result = recovery.Restore(_ => throw new Exception("Failed application must not prompt."), default);
    Check(result.Change.ApplyError is IOException && result.Change.RollbackError is IOException &&
        recovery.HasPending && File.ReadAllText(recovery.PendingFile) == bytes && File.Exists(result.AttemptSnapshot),
        "A failed recovery lost a snapshot or unblocked other operations.");
});

void UnrecoverableJournal() => WithStore((directory, _) =>
{
    var live = Inventory(primary, right);
    int reads = 0;
    var access = new ConfigurationAccess(_ => { reads++; return live; }, _ => { },
        _ => throw new Exception("Accept current must never apply a layout."));
    var recovery = new ManagedRecovery(directory, access);
    File.WriteAllText(recovery.PendingFile, "{truncated");
    var corrupt = recovery.Inspect(readCurrent: true);
    Check(corrupt.IsPending && corrupt.CanAccept && corrupt.Stamp is not null &&
        corrupt.Reason == "The saved recovery snapshot is invalid.", "Corruption was hidden or failed to offer verified acceptance.");
    live = Inventory();
    Refuse(() => recovery.AcceptCurrent(corrupt.Stamp!, default), "at least one");
    Check(File.ReadAllText(recovery.PendingFile) == "{truncated", "Unverified desktop acceptance discarded original bytes.");

    live = Inventory(primary, right);
    int before = reads;
    var accepted = recovery.AcceptCurrent(corrupt.Stamp!, default);
    Check(accepted.Resolution == RecoveryResolution.AcceptedCurrent && reads == before + 2 && !recovery.HasPending &&
        File.ReadAllText(accepted.Archive!) == "{truncated", "Verified acceptance failed to archive the corrupted journal.");

    RecoverySnapshot.Save(recovery.PendingFile, ConfigurationPlanner.Capture(baseline));
    var missing = recovery.Inspect(readCurrent: true);
    Check(missing.IsPending && missing.CanAccept && missing.Reason == "The saved layout is unavailable.",
        "A missing target was not reported.");
    Refuse(() => recovery.AcceptCurrent(corrupt.Stamp!, default), "journal changed");
    Refuse(() => recovery.Restore(_ => true, default), "did not expose");
    Check(recovery.HasPending, "A restore with a missing target released the gate.");
    var replacement = recovery.AcceptCurrent(missing.Stamp!, default);
    Check(RecoverySnapshot.Load(replacement.Archive!).SequenceEqual(saved), "Accepting after a missing target lost the v1 snapshot.");
});

void ResolveMatchingJournal() => WithStore((directory, _) =>
{
    var access = new ConfigurationAccess(_ => baseline, _ => { }, _ => throw new Exception("Unexpected native apply."));
    var recovery = new ManagedRecovery(directory, access);
    RecoverySnapshot.Save(recovery.PendingFile, ConfigurationPlanner.Capture(baseline));
    Check(recovery.Inspect(readCurrent: true).MatchesOriginal, "A legacy snapshot did not match its desktop.");
    var result = recovery.Restore(_ => throw new Exception("Unexpected confirmation."), default);
    Check(result.Resolution == RecoveryResolution.AlreadyMatches && !result.Change.Started && !recovery.HasPending &&
        RecoverySnapshot.Load(result.Archive!).SequenceEqual(saved), "No-op recovery applied, discarded or failed to archive the journal.");
});

void RecoveryCleanupFailure() => WithStore((directory, _) =>
{
    var live = ScreenWithPlan(ConfigurationPlanner.Disable(baseline, leftPath));
    var access = new ConfigurationAccess(_ => live, _ => { }, plan => live = ScreenWithPlan(plan));
    var recovery = new ManagedRecovery(directory, access);
    RecoverySnapshot.Save(recovery.PendingFile, ConfigurationPlanner.Capture(baseline));
    var isolated = new DisplayManagement(directory, access, allowDisplayChanges: false);
    Refuse(() => isolated.Change(Visible(right), _ => true, default), "isolated test data");
    Refuse(() => isolated.Restore(_ => true, default, null), "isolated test data");
    Refuse(() => isolated.AcceptCurrent(recovery.Inspect().Stamp!, default), "isolated test data");
    using (File.Open(recovery.PendingFile, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        var result = recovery.Restore(_ => true, default);
        Check(result.Change.Confirmed && result.CleanupError is IOException && recovery.HasPending,
            "A failed archive must leave the journal even when restoration has been verified.");
    }
    var resolved = recovery.Restore(_ => throw new Exception("A matching desktop must not prompt again."), default);
    Check(resolved.Resolution == RecoveryResolution.AlreadyMatches && !recovery.HasPending,
        "A cleanup retry should be able to resolve the already verified desktop.");
});

void InterruptedJournals() => WithStore((directory, _) =>
{
    var recovery = new ManagedRecovery(directory);
    var baselinePlan = ConfigurationPlanner.Capture(baseline);
    foreach (string phase in new[] { "before-apply", "during-apply", "confirmation", "rollback", "after-keep", "during-recovery" })
    {
        if (phase == "during-recovery")
            RecoverySnapshot.Save(recovery.PendingFile, baselinePlan);
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileName(start.FileName).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--interrupt-recovery-test");
        start.ArgumentList.Add(phase);
        start.ArgumentList.Add(directory);
        using var child = Process.Start(start)!;
        if (!child.WaitForExit(10_000))
        {
            child.Kill();
            throw new InvalidOperationException($"Interruption test timed out: {phase}.");
        }
        Check(child.ExitCode == 72 && recovery.HasPending && RecoverySnapshot.Load(recovery.PendingFile).SequenceEqual(saved),
            $"The child did not reach the interruption phase or the original snapshot was lost: {phase}.");
        if (phase == "during-recovery")
            Check(recovery.Inspect().RelatedFiles.Any(file => RecoverySnapshot.Load(file).Length == 2),
                "Interrupted recovery did not preserve the layout from before the attempt.");
        var inspector = new ManagedRecovery(directory, new ConfigurationAccess(_ => baseline, _ => { }, _ => { }));
        inspector.Restore(_ => throw new Exception("Unexpected confirmation."), default);
    }
});

int InterruptRecoveryChild(string phase, string directory)
{
    var live = phase == "during-recovery" ? ScreenWithPlan(ConfigurationPlanner.Disable(baseline, leftPath)) : baseline;
    bool kept = false;
    int applyCalls = 0;
    var access = new ConfigurationAccess(_ =>
    {
        if (kept && phase == "after-keep")
            Environment.Exit(72);
        return live;
    }, _ =>
    {
        if (phase == "before-apply" && File.Exists(Path.Combine(directory, "pending.json")))
            Environment.Exit(72);
    }, plan =>
    {
        applyCalls++;
        if (phase is "during-apply" or "during-recovery" || (phase == "rollback" && applyCalls == 2))
            Environment.Exit(72);
        live = ScreenWithPlan(plan);
    });
    var recovery = new ManagedRecovery(directory, access);
    if (phase == "during-recovery")
        recovery.Restore(_ => true, default);
    else
        recovery.Change(backend => ConfigurationChange.Prepare(next => ConfigurationPlanner.Disable(next, leftPath), backend),
            _ =>
            {
                if (phase == "confirmation")
                    Environment.Exit(72);
                kept = phase != "rollback";
                return kept;
            }, default);
    return 17;
}

DisplayConfiguration ScreenWithPlan(DisplayPlan plan)
{
    var active = plan.Displays.Select(display =>
        display with { Route = display.Route with { Path = display.Route.Path with { Flags = ActivePath } } }).ToArray();
    var inactive = baseline.Routes.Where(route => active.All(display => display.Route.Target != route.Target))
        .Select(route => route with { Path = route.Path with { Flags = 0 } });
    return new DisplayConfiguration([.. active.Select(display => display.Route), .. inactive], active);
}

static void WithStore(Action<string, DisplayManagementStore> run)
{
    string directory = Directory.CreateTempSubdirectory("DisplayManager-Management-").FullName;
    try
    {
        run(directory, new DisplayManagementStore(directory));
    }
    finally
    {
        foreach (string file in Directory.GetFiles(directory))
            File.Delete(file);
        Directory.Delete(directory);
    }
}

static DisplayTarget Visible(BoundDisplay display)
{
    var desktop = display.Settings.Desktop;
    return new DisplayTarget(display.Route.Target.Id.ToString(), display.Route.Source.Id.ToString(), @"\.DISPLAY1",
        "Monitor", display.Settings.DevicePath, "DisplayPort", true, true,
        new DesktopMode(new Resolution(desktop.Width, desktop.Height), desktop.X, desktop.Y),
        new Resolution(display.Settings.Signal.ActiveWidth, display.Settings.Signal.ActiveHeight),
        display.Settings.RefreshRate.Hertz);
}

static void MapNegativeCoordinates()
{
    var left = new DesktopMode(new Resolution(1920, 1080), -1920, 0);
    var primary = new DesktopMode(new Resolution(2560, 1440), 0, 0);
    var above = new DesktopMode(new Resolution(1920, 1080), 640, -1080);
    var map = DesktopMap.Fit([primary, above, left], 896, 600) ?? throw new Exception("No layout.");

    CheckRectangle(map.Project(left), new MapRectangle(0, 264, 384, 216));
    CheckRectangle(map.Project(primary), new MapRectangle(384, 264, 512, 288));
    CheckRectangle(map.Project(above), new MapRectangle(512, 48, 384, 216));
}

static void MapResize()
{
    var portrait = new DesktopMode(new Resolution(900, 1600), 0, 0);
    var landscape = new DesktopMode(new Resolution(1600, 900), 900, 500);
    DesktopMode[] displays = [portrait, landscape, landscape];
    var tall = DesktopMap.Fit(displays, 800, 640) ?? throw new Exception("No tall layout.");
    var wide = DesktopMap.Fit(displays, 1250, 320) ?? throw new Exception("No wide layout.");

    CheckRectangle(tall.Project(portrait), new MapRectangle(0, 64, 288, 512));
    CheckRectangle(tall.Project(landscape), new MapRectangle(288, 224, 512, 288));
    CheckRectangle(wide.Project(portrait), new MapRectangle(375, 0, 180, 320));
    CheckRectangle(wide.Project(landscape), new MapRectangle(555, 100, 320, 180));
    CheckRectangle(wide.Project(displays[1]), wide.Project(displays[2]));
}

static void MapEmptyAndLarge()
{
    var missing = new DesktopMode(new Resolution(0, 1080), int.MinValue, 0);
    var far = new DesktopMode(new Resolution(1024, 1024), int.MaxValue, 10);
    Check(DesktopMap.Fit([], 400, 400) is null && DesktopMap.Fit([missing], 400, 400) is null &&
        DesktopMap.Fit([far], double.PositiveInfinity, 400) is null && DesktopMap.Fit([far], 0, 400) is null,
        "Expected no map for an empty layout or unusable viewport.");
    var map = DesktopMap.Fit([missing, far], 400, 300) ?? throw new Exception("No layout.");
    CheckRectangle(map.Project(far), new MapRectangle(50, 0, 300, 300));
}

static void CheckRectangle(MapRectangle actual, MapRectangle expected)
{
    const double tolerance = 0.000001;
    Check(Math.Abs(actual.X - expected.X) < tolerance && Math.Abs(actual.Y - expected.Y) < tolerance &&
        Math.Abs(actual.Width - expected.Width) < tolerance && Math.Abs(actual.Height - expected.Height) < tolerance,
        $"Expected {expected}, got {actual}.");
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

sealed class TestClock : TimeProvider
{
    private long timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => timestamp;
    public void Advance(TimeSpan amount) => timestamp += amount.Ticks;
}
