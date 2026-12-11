using System.ComponentModel;
using System.Text.Json;

namespace DisplayManager.Core;

internal sealed record ManagedDisplay(DisplayTarget Target, DisplayTarget? LastKnown, string? BlockReason);

internal sealed record ManagementDiscovery(
    ManagedDisplay[] Displays, bool HasPending, string[] Warnings);

internal sealed record ManagementOutcome(ConfigurationOutcome Change, Exception? CleanupError);

internal sealed class DisplayManagement(DisplayManagementStore store)
{
    private static readonly StringComparer Identity = StringComparer.OrdinalIgnoreCase;
    public string PendingFile => store.PendingFile;
    public bool HasPending => store.HasPending;

    public ManagementDiscovery Discover()
    {
        var (targets, warnings) = DisplayDiscovery.Enumerate();
        bool pending = false;
        var history = new Dictionary<string, DisplayHistory>(Identity);
        string? blocked = null;
        try
        {
            pending = store.HasPending;
            history = store.ReadHistory();
        }
        catch (Exception error) when (IsOperationError(error))
        {
            blocked = "Display history or recovery data could not be read.";
            warnings.Add(error.Message);
        }

        DisplayConfiguration? current = null;
        if (!pending && blocked is null && targets.Any(target => target.IsActive))
        {
            try
            {
                var configuration = DisplayConfiguration.Read();
                ConfigurationPlanner.Capture(configuration);
                current = configuration;
            }
            catch (Exception error) when (IsOperationError(error))
            {
                blocked = error.Message;
            }
        }

        return new ManagementDiscovery(BuildDisplayList(targets, history, pending, current, blocked),
            pending, warnings.ToArray());
    }

    public ManagementOutcome Change(DisplayTarget? target, Func<ConfirmationDeadline, bool> confirm,
        CancellationToken cancellation) => ConfigurationLock.Run(() =>
    {
        cancellation.ThrowIfCancellationRequested();
        bool recovery = target is null;
        if (store.HasPending != recovery)
            throw new InvalidOperationException(recovery ? "No interrupted change is available to recover."
                : "Restore the interrupted configuration before making another change.");

        string action = recovery ? "restore" : target!.IsActive ? "disable" : "enable";
        string? identity = target?.MonitorDevicePath;
        SavedDisplay[] saved = recovery ? RecoverySnapshot.Load(store.PendingFile) : [];
        if (!recovery)
        {
            if (string.IsNullOrWhiteSpace(identity))
                throw new InvalidOperationException("Windows did not report a unique monitor identity.");
            var history = store.ReadHistory();
            if (action == "enable")
            {
                if (!history.TryGetValue(identity, out var record))
                    throw new InvalidOperationException("No saved mode is available for this monitor.");
                saved = record.Configuration;
            }
        }

        var change = ConfigurationChange.Prepare(action, identity, saved);
        if (action == "disable")
            store.Remember(target!, change.OriginalDisplays);

        cancellation.ThrowIfCancellationRequested();
        string snapshot = store.SnapshotPath(recovery);
        change.SaveRecovery(snapshot);
        (DisplayPlan Proposed, SavedDisplay[] Rollback) plans;
        try
        {
            plans = change.Recheck(snapshot);
        }
        catch
        {
            // Recheck failed before any native apply attempt.
            store.Finish(snapshot, recovery, new ConfigurationOutcome(false, null, null, Started: false));
            throw;
        }

        var outcome = ConfigurationChange.Apply(plans.Proposed, plans.Rollback, confirm, cancellation);
        try
        {
            store.Finish(snapshot, recovery, outcome);
            return new ManagementOutcome(outcome, null);
        }
        catch (Exception error) when (IsOperationError(error))
        {
            return new ManagementOutcome(outcome, error);
        }
    });

    internal static ManagedDisplay[] BuildDisplayList(IReadOnlyCollection<DisplayTarget> targets,
        Dictionary<string, DisplayHistory> history, bool pending, DisplayConfiguration? current, string? blocked)
    {
        var matches = targets.Where(target => !string.IsNullOrWhiteSpace(target.MonitorDevicePath))
            .ToLookup(target => target.MonitorDevicePath!, Identity);
        var result = new List<ManagedDisplay>();

        foreach (var target in targets.Where(target => target.IsAvailable || target.IsActive ||
                     target.MonitorDevicePath is not null || target.MonitorName is not null))
        {
            var path = target.MonitorDevicePath;
            var record = path is not null && matches[path].Count() == 1 ? history.GetValueOrDefault(path) : null;
            result.Add(new ManagedDisplay(target, record?.LastKnown, GetReason(target, record)));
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
            result.Add(new ManagedDisplay(missing, record.LastKnown, "Windows cannot currently access this display."));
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
