using System.ComponentModel;
using System.IO;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

internal sealed record DiscoveryStatus(string Message, string? Detail = null, string Tone = "Neutral");

internal sealed class MainViewModel : ObservableObject
{
    private DisplayTile[] tiles = [];
    private DisplayTile? selected;
    private readonly DisplayManagement management = new(new DisplayManagementStore(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayManager")));
    private CancellationTokenSource? activeChange;
    private bool busy;
    private bool current;

    public DisplayTile[] MapTiles { get; private set; } = [];
    public DisplayTile[] OtherTiles { get; private set; } = [];
    public bool HasMap => MapTiles.Length > 0;
    public bool HasOtherTargets => OtherTiles.Length > 0;
    public bool CanRefresh => !busy;
    public bool IsChanging => activeChange is not null;
    public bool HasPending { get; private set; }
    public bool CanRecover => HasPending && !busy;
    public bool CanToggle => !busy && current && !HasPending && Selected is { BlockReason: null };
    public string? ToggleReason => busy ? null : HasPending ? "Restore the interrupted configuration first."
        : !current ? "Refresh to read the current display configuration." : Selected?.BlockReason;
    public bool HasToggleReason => ToggleReason is not null;
    public string ToggleLabel => Selected?.Target.IsActive == true ? "Disable display" : "Enable display";
    public string ConnectedCount { get; private set; } = "— connected";
    public string ActiveCount { get; private set; } = "— active";
    public string Version { get; } = $"v{typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}";
    public DiscoveryStatus Status { get; private set; } = new("Waiting for discovery");

    public DisplayTile? Selected
    {
        get => selected;
        set
        {
            if (selected == value)
                return;
            selected?.IsSelected = false;
            selected = value;
            selected?.IsSelected = true;
            Notify();
            Notify(nameof(HasSelection));
            NotifyActions();
        }
    }

    public bool HasSelection => Selected is not null;

    public async Task RefreshAsync()
    {
        if (!CanRefresh)
            return;

        SetBusy(true);
        SetStatus(new("Discovering displays…"));
        try
        {
            SetStatus(await DiscoverAsync());
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task ChangeAsync(bool recovery, Func<ConfirmationDeadline, CancellationToken, bool> confirm)
    {
        if (recovery ? !CanRecover : !CanToggle)
            return;

        var target = recovery ? null : Selected!.Target;
        using var cancellation = new CancellationTokenSource();
        activeChange = cancellation;
        SetBusy(true);
        SetStatus(new(recovery ? "Restoring the saved layout…" : "Applying display change…"));
        try
        {
            DiscoveryStatus report;
            try
            {
                var result = await Task.Run(() => management.Change(target,
                    deadline => confirm(deadline, cancellation.Token), cancellation.Token));
                report = Report(result, recovery);
            }
            catch (OperationCanceledException)
            {
                report = new("Display change canceled.");
            }
            catch (Exception error) when (DisplayManagement.IsOperationError(error))
            {
                report = new(error is Win32Exception { NativeErrorCode: 5 }
                    ? "Windows denied the change. Use a local desktop session."
                    : recovery ? "Recovery could not start. Check the displays and try again."
                    : "The change could not start. Check the display and try again.", error.Message, "Error");
            }

            var discovery = await DiscoverAsync();
            if (discovery.Tone is "Error" or "Warning")
            {
                report = new DiscoveryStatus(current ? report.Message : $"{report.Message} Refresh to update the display list.",
                    JoinDetails(report.Detail, discovery.Detail), report.Tone == "Error" ? "Error" : discovery.Tone);
            }
            SetStatus(report);
        }
        finally
        {
            activeChange = null;
            SetBusy(false);
        }
    }

    public void CancelChange() => activeChange?.Cancel();

    private async Task<DiscoveryStatus> DiscoverAsync()
    {
        try
        {
            var result = await Task.Run(management.Discover);
            current = true;
            HasPending = result.HasPending;
            UpdateTiles(result.Displays);
            if (HasPending)
                return new("An interrupted change can be recovered.", management.PendingFile, "Warning");
            if (result.Warnings.Length > 0)
                return new("Some display details could not be read. Use Refresh to retry.",
                    string.Join(Environment.NewLine, result.Warnings), "Warning");
            return tiles.Length == 0
                ? new("No monitors detected. Check the connection and refresh.")
                : new("Display discovery complete", Tone: "Success");
        }
        catch (Exception error) when (DisplayManagement.IsOperationError(error))
        {
            current = false;
            try
            {
                HasPending = await Task.Run(() => management.HasPending);
            }
            catch (Exception storageError) when (DisplayManagement.IsOperationError(storageError))
            {
                return new("Discovery and recovery check failed. Use Refresh to retry.",
                    JoinDetails(error.Message, storageError.Message), "Error");
            }

            return new(error is Win32Exception { NativeErrorCode: 5 }
                ? "Discovery denied. Open the app in a local desktop session."
                : "Discovery failed. Use Refresh to retry.", error.Message, "Error");
        }
    }

    private DiscoveryStatus Report(ManagementOutcome result, bool recovery)
    {
        var change = result.Change;
        if (change.RollbackError is not null)
            return new("Rollback failed. Use Restore saved layout.", JoinDetails(change.RollbackError.Message, management.PendingFile), "Error");
        if (result.CleanupError is not null)
            return new("Windows verified the layout. Recovery file cleanup failed.", result.CleanupError.Message, "Warning");
        if (change.Confirmed)
            return new(recovery ? "Saved layout restored and verified." : "Display change kept and verified.", Tone: "Success");
        if (!change.Started)
            return new("Display change canceled.");
        return change.ApplyError is not null
            ? new("Change failed. The previous layout was verified.", change.ApplyError.Message, "Warning")
            : new("Previous display layout restored and verified.", Tone: "Success");
    }

    private static string? JoinDetails(string? first, string? second) =>
        first is null ? second : second is null ? first : $"{first}{Environment.NewLine}{second}";

    private void UpdateTiles(ManagedDisplay[] displays)
    {
        var next = displays.Select(target => new DisplayTile(target)).ToArray();
        var selection = MatchSelection(next);
        tiles = next;
        MapTiles = tiles.Where(tile => tile.Placement is not null).ToArray();
        var shared = MapTiles.GroupBy(tile => tile.Placement)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        OtherTiles = tiles.Where(tile => tile.Placement is null || tile.HasLastKnownMode || shared.Contains(tile.Placement)).ToArray();
        Selected = selection ?? MapTiles.FirstOrDefault(tile => tile.Target.Desktop?.IsPrimary == true) ??
            MapTiles.FirstOrDefault() ?? OtherTiles.FirstOrDefault();

        ConnectedCount = $"{tiles.Count(tile => tile.Target.IsAvailable)} connected";
        ActiveCount = $"{tiles.Count(tile => tile.Target.IsActive)} active";
        Notify(nameof(ConnectedCount));
        Notify(nameof(ActiveCount));
        Notify(nameof(MapTiles));
        Notify(nameof(OtherTiles));
        Notify(nameof(HasMap));
        Notify(nameof(HasOtherTargets));
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Notify(nameof(CanRefresh));
        NotifyActions();
    }

    private void NotifyActions()
    {
        Notify(nameof(CanToggle));
        Notify(nameof(CanRecover));
        Notify(nameof(HasPending));
        Notify(nameof(ToggleLabel));
        Notify(nameof(ToggleReason));
        Notify(nameof(HasToggleReason));
    }

    private DisplayTile? MatchSelection(DisplayTile[] next)
    {
        if (Selected is not { Target: var previous })
            return null;

        var comparer = StringComparer.OrdinalIgnoreCase;
        if (previous.MonitorDevicePath is { } path &&
            tiles.Count(tile => comparer.Equals(tile.Target.MonitorDevicePath, path)) == 1)
        {
            var matches = next.Where(tile => comparer.Equals(tile.Target.MonitorDevicePath, path)).ToArray();
            if (matches.Length == 1)
                return matches[0];
        }

        return next.SingleOrDefault(tile => tile.Target.TargetId == previous.TargetId &&
            comparer.Equals(tile.Target.MonitorDevicePath, previous.MonitorDevicePath));
    }

    private void SetStatus(DiscoveryStatus status)
    {
        Status = status;
        Notify(nameof(Status));
    }
}
