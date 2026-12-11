using System.ComponentModel;
using System.Reflection;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

internal sealed record DiscoveryStatus(string MessageKey, string? Diagnostic = null, string Tone = "Neutral",
    bool NeedsRefresh = false)
{
    public string Message => NeedsRefresh ? L.Format("{0} Refresh to update the display list.", L.Diagnostic(MessageKey))
        : L.Diagnostic(MessageKey)!;
    public string? Detail => Diagnostic is null ? null
        : string.Join(Environment.NewLine, Diagnostic.Split(Environment.NewLine).Select(L.Diagnostic));
}

internal sealed record ProfileRow(ManagedProfile Model)
{
    public Guid Id => Model.Id;
    public string Name => Model.Name;
    public bool IsCurrent => Model.IsCurrent;
    public bool CanApply => Model.CanApply;
    public string? BlockReason => L.Diagnostic(Model.BlockReason);
    public string Summary => L.Format("{0} active", Model.Profile.ActiveCount) + (IsCurrent ? $" · {L.Get("Current")}" : "");
    public string ApplyLabel => L.Format("Apply {0}", Name);
    public string ActionsLabel => L.Format("Actions for {0}", Name);
}

internal sealed class MainViewModel(string directory, bool allowDisplayChanges = true) : ObservableObject
{
    private DisplayTile[] tiles = [];
    private DisplayTile? selected;
    private readonly DisplayManagement management = new(directory, allowDisplayChanges: allowDisplayChanges);
    private CancellationTokenSource? activeChange;
    private bool busy;
    private bool current;
    private bool verified;
    private bool profilesLoaded;
    private string? profileError;

    public DisplayTile[] MapTiles { get; private set; } = [];
    public DisplayTile[] OtherTiles { get; private set; } = [];
    public bool HasMap => MapTiles.Length > 0;
    public bool HasOtherTargets => OtherTiles.Length > 0;
    public bool CanRefresh => !busy;
    public bool IsChanging => activeChange is not null;
    public bool HasPending { get; private set; }
    public bool ShowRecovery => HasPending && !IsChanging;
    public bool CanRecover => HasPending && !busy;
    internal bool AllowDisplayChanges => allowDisplayChanges;
    internal RecoveryStatus? Recovery { get; private set; }
    public ManagedProfile[] Profiles { get; private set; } = [];
    public ProfileRow[] ProfileRows { get; private set; } = [];
    public string? ProfileError => L.Diagnostic(profileError);
    public bool HasProfileError => ProfileError is not null;
    public bool ShowEmptyProfiles => Profiles.Length == 0 && !HasProfileError;
    public bool CanSaveProfile => !busy && verified && !HasPending && profilesLoaded;
    public bool CanNameDisplay => !busy && current && Selected?.CanName == true;
    public bool CanToggle => allowDisplayChanges && !busy && current && !HasPending && Selected is { BlockReason: null };
    public string? ToggleReason => L.Diagnostic(HasPending ? "Resolve the recovery journal before making another display change."
        : !allowDisplayChanges ? "Display changes are unavailable with isolated test data."
        : !current ? "Refresh to read the current display configuration." : Selected?.BlockReason);
    public bool HasToggleReason => ToggleReason is not null;
    public string ToggleLabel => L.Get(Selected?.Target.IsActive == true ? "Disable display" : "Enable display");
    public string ConnectedCount => current
        ? L.Plural(tiles.Count(tile => tile.Target.IsAvailable), "{0} connected display", "{0} connected displays", "{0} connected displays (few)")
        : L.Get("— connected");
    public string ActiveCount => current
        ? L.Plural(tiles.Count(tile => tile.Target.IsActive), "{0} active display", "{0} active displays", "{0} active displays (few)")
        : L.Get("— active");
    public string TrayCounts => L.Format("Connected: {0} · Active: {1}",
        current ? tiles.Count(tile => tile.Target.IsAvailable) : "—",
        current ? tiles.Count(tile => tile.Target.IsActive) : "—");
    public string Version { get; } = "v" + (typeof(MainWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(MainWindow).Assembly.GetName().Version!.ToString(3));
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
    internal ManagedDisplay[] Displays { get; private set; } = [];

    public async Task RefreshAsync()
    {
        if (!CanRefresh)
            return;

        SetBusy(true);
        try
        {
            SetStatus(await DiscoverAsync());
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task ChangeAsync(bool recovery, ManagedProfile? profile, DisplayTarget? externalTarget,
        Func<ManagementDiscovery, ConfirmationDeadline, CancellationToken, bool> confirm,
        string? recoveryStamp = null, bool acceptCurrent = false)
    {
        if (!allowDisplayChanges || (profile is not null ? !CanRefresh || HasPending || !profile.CanApply
            : recovery ? !CanRecover : externalTarget is null ? !CanToggle : !CanRefresh || !current || HasPending))
            return;

        var target = recovery || profile is not null ? null : externalTarget ?? Selected!.Target;
        using var cancellation = new CancellationTokenSource();
        activeChange = cancellation;
        SetBusy(true);
        SetStatus(new(acceptCurrent ? "Verifying the current desktop…" :
            recovery ? "Restoring the saved layout…" : "Applying display change…"));
        try
        {
            DiscoveryStatus report;
            try
            {
                var result = await Task.Run(() =>
                {
                    if (acceptCurrent)
                        return management.AcceptCurrent(recoveryStamp!, cancellation.Token);
                    if (recovery)
                        return management.Restore(ConfirmVerified, cancellation.Token, recoveryStamp);
                    return profile is null
                        ? management.Change(target!, ConfirmVerified, cancellation.Token)
                        : management.ApplyProfile(profile.Id, ConfirmVerified, cancellation.Token);
                });
                report = Report(result);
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
                    : profile is not null ? "The profile could not be applied."
                    : "The change could not start. Check the display and try again.", error.Message, "Error");
            }

            var discovery = await DiscoverAsync();
            if (discovery.Tone is "Error" or "Warning")
            {
                report = new DiscoveryStatus(report.MessageKey, JoinDetails(report.Diagnostic, discovery.Diagnostic),
                    report.Tone == "Error" ? "Error" : discovery.Tone, NeedsRefresh: !current);
            }
            SetStatus(report);
        }
        finally
        {
            activeChange = null;
            SetBusy(false);
        }

        bool ConfirmVerified(ConfirmationDeadline deadline)
        {
            var preview = management.Discover();
            if (!preview.HasVerifiedConfiguration)
                throw new InvalidOperationException("The changed layout could not be read for confirmation.");
            return confirm(preview, deadline, cancellation.Token);
        }
    }

    public void CancelChange() => activeChange?.Cancel();

    public void RefreshLanguage()
    {
        foreach (var tile in tiles)
            tile.RefreshLanguage();
        ProfileRows = Profiles.Select(profile => new ProfileRow(profile)).ToArray();
        Status = Status with { };
        Notify("");
    }

    internal ResolvedShortcut Resolve(ShortcutAction action)
    {
        var result = action.Resolve(Profiles, Displays);
        if (!allowDisplayChanges && action.Kind != ShortcutKind.OpenWindow)
            return result with { BlockReason = "Display changes are unavailable with isolated test data." };
        return current || action.Kind == ShortcutKind.OpenWindow ? result
            : result with { BlockReason = "Refresh to read the current display configuration." };
    }

    internal void ReportShortcut(string message) => SetStatus(new(message, Tone: "Warning"));

    public void ShowConfirmation(ManagementDiscovery result)
    {
        UpdateDiscovery(result);
        SetStatus(new("Windows verified this layout. Confirmation is pending.", Tone: "Warning"));
    }

    public Task CreateProfileAsync(string name) =>
        EditAsync(() => management.CreateProfile(name), "Profile saved.", profileEdit: true);

    public Task RenameProfileAsync(Guid id, string name) =>
        EditAsync(() => management.RenameProfile(id, name), "Profile renamed.", profileEdit: true);

    public Task UpdateProfileAsync(Guid id) =>
        EditAsync(() => management.UpdateProfile(id), "Profile updated.", profileEdit: true);

    public Task DeleteProfileAsync(Guid id) =>
        EditAsync(() => management.DeleteProfile(id), "Profile deleted.", profileEdit: true);

    public Task SetAliasAsync(string path, string? name) =>
        EditAsync(() => management.SetAlias(path, name), name is null ? "Display name reset." : "Display name saved.",
            profileEdit: false);

    private async Task EditAsync(Action edit, string success, bool profileEdit)
    {
        if (busy)
            return;

        SetBusy(true);
        try
        {
            await Task.Run(edit);
            var discovery = await DiscoverAsync();
            SetStatus(discovery.Tone is "Warning" or "Error" ? discovery : new(success, Tone: "Success"));
        }
        catch (Exception error) when (DisplayManagement.IsOperationError(error))
        {
            if (profileEdit)
                SetProfileError(error.Message);
            SetStatus(new(error.Message, Tone: "Error"));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task<DiscoveryStatus> DiscoverAsync()
    {
        try
        {
            var result = await Task.Run(() => management.Discover());
            UpdateDiscovery(result);
            if (HasPending)
                return new("A display change has an unresolved recovery journal.",
                    JoinDetails(management.PendingFile, JoinDetails(Recovery?.Reason, Recovery?.Detail)), "Warning");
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
            verified = false;
            UpdateProfiles(Profiles.Select(row => row with
                { IsCurrent = false, BlockReason = "Refresh to read the current display configuration." }).ToArray());
            Notify(nameof(ConnectedCount));
            Notify(nameof(ActiveCount));
            Recovery = await Task.Run(management.InspectRecovery);
            HasPending = Recovery.IsPending;

            return new(error is Win32Exception { NativeErrorCode: 5 }
                ? "Discovery denied. Open the app in a local desktop session."
                : "Discovery failed. Use Refresh to retry.", error.Message, "Error");
        }
    }

    internal void UpdateDiscovery(ManagementDiscovery result)
    {
        current = true;
        verified = result.HasVerifiedConfiguration;
        HasPending = result.HasPending;
        Recovery = result.Recovery;
        profilesLoaded = result.ProfileError is null;
        UpdateProfiles(result.Profiles);
        SetProfileError(result.ProfileError);
        UpdateTiles(result.Displays);
    }

    private void SetProfileError(string? error)
    {
        if (profileError == error)
            return;
        profileError = error;
        Notify(nameof(ProfileError));
        Notify(nameof(HasProfileError));
        Notify(nameof(ShowEmptyProfiles));
    }

    private void UpdateProfiles(ManagedProfile[] next)
    {
        Profiles = next;
        if (ProfileRows.Length != next.Length ||
            ProfileRows.Where((row, index) => !SamePresentation(row.Model, next[index])).Any())
        {
            ProfileRows = next.Select(profile => new ProfileRow(profile)).ToArray();
            Notify(nameof(Profiles));
            Notify(nameof(ProfileRows));
            Notify(nameof(ShowEmptyProfiles));
        }

        static bool SamePresentation(ManagedProfile first, ManagedProfile second) =>
            first.Id == second.Id && first.Name == second.Name && first.IsCurrent == second.IsCurrent &&
            first.BlockReason == second.BlockReason && first.Profile.ActiveCount == second.Profile.ActiveCount;
    }

    private DiscoveryStatus Report(ManagementOutcome result)
    {
        var change = result.Change;
        if (change.RollbackError is not null)
            return new("Rollback failed. Open recovery details.", JoinDetails(change.RollbackError.Message,
                JoinDetails(management.PendingFile, result.AttemptSnapshot)), "Error");
        if (result.CleanupError is not null)
            return new("Windows verified the layout. Recovery file cleanup failed.", result.CleanupError.Message, "Warning");
        if (result.Resolution != RecoveryResolution.None)
            return new(result.Resolution switch
            {
                RecoveryResolution.Restored => "Saved layout restored and verified.",
                RecoveryResolution.AlreadyMatches => "The saved layout already matches the verified desktop.",
                _ => "The current desktop was verified and accepted."
            }, JoinDetails(result.Archive, result.AttemptSnapshot), "Success");
        if (change.Confirmed)
            return new("Display change kept and verified.", Tone: "Success");
        if (!change.Started)
            return new("Display change canceled.");
        return change.ApplyError is not null
            ? new("Change failed. The previous layout was verified.", JoinDetails(change.ApplyError.Message, result.AttemptSnapshot), "Warning")
            : new("Previous display layout restored and verified.", result.AttemptSnapshot, "Success");
    }

    private static string? JoinDetails(string? first, string? second) =>
        first is null ? second : second is null ? first : $"{first}{Environment.NewLine}{second}";

    private void UpdateTiles(ManagedDisplay[] displays)
    {
        Displays = displays;
        var existing = tiles.ToDictionary(tile => TileKey(tile.Target));
        var next = displays.Select(display =>
        {
            if (!existing.TryGetValue(TileKey(display.Target), out var tile))
                return new DisplayTile(display);
            tile.Update(display);
            return tile;
        }).ToArray();
        var selection = MatchSelection(next);
        tiles = next;
        var map = tiles.Where(tile => tile.Placement is not null).ToArray();
        var shared = map.GroupBy(tile => tile.Placement)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        var other = tiles.Where(tile => tile.Placement is null ||
            (tile.Target.IsActive && shared.Contains(tile.Placement))).ToArray();
        if (!MapTiles.SequenceEqual(map))
        {
            MapTiles = map;
            Notify(nameof(MapTiles));
            Notify(nameof(HasMap));
        }
        if (!OtherTiles.SequenceEqual(other))
        {
            OtherTiles = other;
            Notify(nameof(OtherTiles));
            Notify(nameof(HasOtherTargets));
        }
        Selected = selection ?? MapTiles.FirstOrDefault(tile => tile.Target.Desktop?.IsPrimary == true) ??
            MapTiles.FirstOrDefault() ?? OtherTiles.FirstOrDefault();

        Notify(nameof(ConnectedCount));
        Notify(nameof(ActiveCount));

        static (string TargetId, string? Path) TileKey(DisplayTarget target) =>
            (target.TargetId, target.MonitorDevicePath?.ToUpperInvariant());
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
        Notify(nameof(ShowRecovery));
        Notify(nameof(CanSaveProfile));
        Notify(nameof(CanNameDisplay));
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
        if (Status == status)
            return;
        Status = status;
        Notify(nameof(Status));
    }
}
