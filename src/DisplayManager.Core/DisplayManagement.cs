using System.ComponentModel;
using System.Text.Json;

namespace DisplayManager.Core;

internal sealed record ManagedDisplay(DisplayTarget Target, DisplayTarget? LastKnown, string? BlockReason,
    string? Alias = null, bool CanName = false);

internal sealed record ManagedProfile(DisplayProfile Profile, bool IsCurrent, string? BlockReason)
{
    public Guid Id => Profile.Id;
    public string Name => Profile.Name;
    public string Summary => IsCurrent ? $"{Profile.ActiveCount} active · Current" : $"{Profile.ActiveCount} active";
    public bool CanApply => BlockReason is null && !IsCurrent;
}

internal sealed record ManagementDiscovery(
    ManagedDisplay[] Displays, bool HasPending, string[] Warnings, bool HasVerifiedConfiguration,
    ManagedProfile[] Profiles, string? ProfileError, RecoveryStatus? Recovery = null);

internal sealed class DisplayManagement(string directory, ConfigurationAccess? access = null, bool allowDisplayChanges = true)
{
    private static readonly StringComparer Identity = StringComparer.OrdinalIgnoreCase;
    private readonly DisplayManagementStore store = new(directory);
    private readonly ManagedRecovery recovery = new(directory, access);
    private readonly DisplayPreferences preferences = new(directory);
    public string PendingFile => recovery.PendingFile;
    public RecoveryStatus InspectRecovery() => recovery.Inspect();

    public ManagementDiscovery Discover()
    {
        var snapshot = DisplayDiscovery.ReadPaths();
        var (targets, warnings) = DisplayDiscovery.Enumerate(snapshot);
        var history = new Dictionary<string, DisplayHistory>(Identity);
        string? blocked = null;
        try
        {
            history = store.ReadHistory();
        }
        catch (Exception error) when (IsOperationError(error))
        {
            blocked = "Display history could not be read.";
            warnings.Add(error.Message);
        }

        DisplayConfiguration? current = null;
        if (targets.Any(target => target.IsActive))
        {
            try
            {
                var configuration = DisplayConfiguration.Read(snapshot);
                ConfigurationPlanner.Capture(configuration);
                current = configuration;
            }
            catch (Exception error) when (IsOperationError(error))
            {
                blocked ??= error.Message;
                warnings.Add(error.Message);
            }
        }

        var recoveryStatus = recovery.Inspect(current);
        bool pending = recoveryStatus.IsPending;

        Dictionary<string, string>? aliases = null;
        try
        {
            aliases = preferences.ReadAliases();
        }
        catch (Exception error) when (IsOperationError(error))
        {
            warnings.Add($"Custom display names could not be read. {error.Message}");
        }

        ManagedProfile[] profiles = [];
        string? profileError = null;
        try
        {
            var saved = preferences.ReadProfiles();
            var match = current is null ? null : saved.FirstOrDefault(profile => profile.Matches(current));
            profiles = saved.Select(profile => new ManagedProfile(profile, profile == match, GetProfileReason(profile))).ToArray();
        }
        catch (Exception error) when (IsOperationError(error))
        {
            profileError = $"Profiles could not be loaded. {error.Message}";
        }

        return new ManagementDiscovery(BuildDisplayList(targets, history, pending, current, blocked, aliases),
            pending, warnings.ToArray(), current is not null, profiles, profileError, recoveryStatus);

        string? GetProfileReason(DisplayProfile profile)
        {
            if (pending)
                return "Resolve the pending change first.";
            if (!allowDisplayChanges)
                return "Display changes are unavailable with isolated test data.";
            if (blocked is not null || current is null)
                return "A verified desktop configuration is required.";
            try
            {
                profile.Plan(current);
                return null;
            }
            catch (InvalidOperationException error)
            {
                return error.Message;
            }
        }
    }

    public void CreateProfile(string name) => EditPreferences(() =>
        preferences.Add(DisplayProfile.Capture(Guid.NewGuid(), name, ReadConfirmedConfiguration())));

    public void RenameProfile(Guid id, string name) => EditPreferences(() => preferences.Rename(id, name));

    public void UpdateProfile(Guid id) => EditPreferences(() => preferences.Update(id, ReadConfirmedConfiguration()));

    public void DeleteProfile(Guid id) => EditPreferences(() => preferences.Delete(id));

    public void SetAlias(string devicePath, string? name) => EditPreferences(() =>
    {
        ConfigurationPlanner.Resolve(DisplayConfiguration.Read(readActiveModes: false), devicePath);
        preferences.SetAlias(devicePath, name);
    });

    private static void EditPreferences(Action edit) => ConfigurationLock.Run(() =>
    {
        edit();
        return true;
    });

    private DisplayConfiguration ReadConfirmedConfiguration()
    {
        if (recovery.HasPending)
            throw new InvalidOperationException("Resolve the pending change before saving a profile.");
        return DisplayConfiguration.Read();
    }

    public ManagementOutcome Change(DisplayTarget target, Func<ConfirmationDeadline, bool> confirm,
        CancellationToken cancellation) => CheckDisplayChanges().Change(configuration =>
    {
        string action = target.IsActive ? "disable" : "enable";
        string? identity = target.MonitorDevicePath;
        if (string.IsNullOrWhiteSpace(identity))
            throw new InvalidOperationException("Windows did not report a unique monitor identity.");
        var history = store.ReadHistory();
        SavedDisplay[] saved = [];
        if (action == "enable")
        {
            if (!history.TryGetValue(identity, out var record))
                throw new InvalidOperationException("No saved mode is available for this monitor.");
            saved = record.Configuration;
        }

        return RememberRemoved(ConfigurationChange.Prepare(current => ConfigurationChange.Plan(current, action, identity, saved),
            configuration));
    }, confirm, cancellation);

    public ManagementOutcome ApplyProfile(Guid id, Func<ConfirmationDeadline, bool> confirm,
        CancellationToken cancellation) => CheckDisplayChanges().Change(configuration =>
    {
        var profile = preferences.ReadProfiles().SingleOrDefault(profile => profile.Id == id)
            ?? throw new InvalidOperationException("This profile is no longer saved. Refresh the profile list.");
        return RememberRemoved(ConfigurationChange.Prepare(profile.Plan, configuration));
    }, confirm, cancellation);

    public ManagementOutcome Restore(Func<ConfirmationDeadline, bool> confirm, CancellationToken cancellation,
        string? stamp) => CheckDisplayChanges().Restore(confirm, cancellation, stamp);

    public ManagementOutcome AcceptCurrent(string stamp, CancellationToken cancellation) =>
        CheckDisplayChanges().AcceptCurrent(stamp, cancellation);

    private ManagedRecovery CheckDisplayChanges()
    {
        if (!allowDisplayChanges)
            throw new InvalidOperationException("Display changes are unavailable with isolated test data.");
        return recovery;
    }

    private ConfigurationChange RememberRemoved(ConfigurationChange change)
    {
        var removed = change.RemovedDisplays;
        if (removed.Length > 0)
        {
            var (targets, _) = DisplayDiscovery.Enumerate();
            var remembered = removed.Select(display => targets.SingleOrDefault(target => target.IsActive &&
                Identity.Equals(target.MonitorDevicePath, display.DevicePath))
                ?? throw new InvalidOperationException("A display changed during discovery. Refresh and try again.")).ToArray();
            store.Remember(remembered, change.OriginalDisplays);
        }

        return change;
    }

    internal static ManagedDisplay[] BuildDisplayList(IReadOnlyCollection<DisplayTarget> targets,
        Dictionary<string, DisplayHistory> history, bool pending, DisplayConfiguration? current, string? blocked,
        Dictionary<string, string>? aliases = null)
    {
        var matches = targets.Where(target => !string.IsNullOrWhiteSpace(target.MonitorDevicePath))
            .ToLookup(target => target.MonitorDevicePath!, Identity);
        var result = new List<ManagedDisplay>();

        foreach (var target in targets.Where(target => target.IsAvailable || target.IsActive ||
                     target.MonitorDevicePath is not null || target.MonitorName is not null))
        {
            var path = target.MonitorDevicePath;
            bool unique = path is not null && matches[path].Count() == 1;
            var record = unique ? history.GetValueOrDefault(path!) : null;
            result.Add(new ManagedDisplay(target, record?.LastKnown, GetReason(target, record),
                unique ? aliases?.GetValueOrDefault(path!) : null, unique && target.IsAvailable && aliases is not null));
        }

        foreach (var (path, record) in history)
        {
            if (matches.Contains(path))
                continue;
            var missing = record.LastKnown with
            {
                IsActive = false, IsAvailable = false, ActiveSourceId = null, DesktopDeviceName = null,
                Desktop = null, SignalResolution = null, RefreshRateHz = null
            };
            result.Add(new ManagedDisplay(missing, record.LastKnown, "Windows cannot currently access this display.",
                aliases?.GetValueOrDefault(path)));
        }

        return result.ToArray();

        string? GetReason(DisplayTarget target, DisplayHistory? record)
        {
            if (pending)
                return "Restore the interrupted configuration first.";
            if (!target.IsAvailable)
                return "Windows cannot currently access this display.";
            if (target.MonitorDevicePath is not { Length: > 0 } path || matches[path].Count() != 1)
                return "Windows did not report a unique monitor identity.";
            if (blocked is not null)
                return blocked;
            if (current is null)
                return "A verified desktop configuration is required.";
            if (!target.IsActive && record is null)
                return "No saved mode is available for this monitor.";

            try
            {
                ConfigurationChange.Plan(current, target.IsActive ? "disable" : "enable", path, record?.Configuration ?? []);
                return null;
            }
            catch (InvalidOperationException error)
            {
                return error.Message;
            }
        }
    }

    public static bool IsOperationError(Exception error) => error is Win32Exception or InvalidOperationException
        or IOException or UnauthorizedAccessException or JsonException or DllNotFoundException or EntryPointNotFoundException;
}
