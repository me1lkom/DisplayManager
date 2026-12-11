namespace DisplayManager.Core;

internal sealed class ConfigurationChange(
    Func<DisplayConfiguration, DisplayPlan> plan, DisplayPlan original, DisplayPlan proposed)
{
    public int DisplayCount => proposed.Paths.Length;
    public SavedDisplay[] OriginalDisplays => original.Displays.Select(display => display.Settings).ToArray();
    public SavedDisplay[] RemovedDisplays => original.Displays
        .Where(display => !proposed.Displays.Any(candidate => candidate.Route.Target == display.Route.Target))
        .Select(display => display.Settings).ToArray();

    public static ConfigurationChange Prepare(string action, string? identity, string? from)
    {
        var saved = from is null ? [] : RecoverySnapshot.Load(from);
        return Prepare(action, identity, saved);
    }

    public static ConfigurationChange Prepare(string action, string? identity, SavedDisplay[] saved) =>
        Prepare(current => Plan(current, action, identity, saved));

    public static ConfigurationChange Prepare(Func<DisplayConfiguration, DisplayPlan> plan, ConfigurationAccess? access = null)
    {
        access ??= ConfigurationAccess.Windows;
        var current = access.Read(true);
        var original = ConfigurationPlanner.Capture(current);
        var proposed = plan(current);
        access.Validate(original);
        access.Validate(proposed);
        return new ConfigurationChange(plan, original, proposed);
    }

    public void SaveRecovery(string file) => RecoverySnapshot.Save(file, original);

    public (DisplayPlan Proposed, SavedDisplay[] Rollback) Recheck(string file, ConfigurationAccess access)
    {
        var rollback = RecoverySnapshot.Load(file);
        // A display can reconnect or be changed by another program while the snapshot is written.
        var current = access.Read(true);
        ConfigurationPlanner.Verify(original, current);
        var recovery = ConfigurationPlanner.Restore(current, rollback);
        ConfigurationPlanner.Verify(recovery, current);
        access.Validate(recovery);
        var refreshed = plan(current);
        access.Validate(refreshed);
        return (refreshed, rollback);
    }

    public static ConfigurationOutcome Apply(DisplayPlan proposed, SavedDisplay[] rollback,
        Func<ConfirmationDeadline, bool> confirm, CancellationToken cancellation, ConfigurationAccess access) =>
        Complete(
            () =>
            {
                access.Apply(proposed);
                ConfigurationPlanner.Verify(proposed, access.Read(true));
            },
            () => ConfigurationPlanner.Verify(proposed, access.Read(true)),
            () =>
            {
                var recovery = ConfigurationPlanner.Restore(access.Read(false), rollback);
                access.Validate(recovery);
                access.Apply(recovery);
                ConfigurationPlanner.Verify(recovery, access.Read(true));
            },
            confirm, cancellation);

    internal static ConfigurationOutcome Complete(Action applyAndVerify, Action verifyKept, Action restoreAndVerify,
        Func<ConfirmationDeadline, bool> confirm, CancellationToken cancellation = default, TimeProvider? clock = null)
    {
        if (cancellation.IsCancellationRequested)
            return new ConfigurationOutcome(Confirmed: false, null, null, Started: false);

        Exception? applyError = null;
        try
        {
            var deadline = new ConfirmationDeadline(clock);
            applyAndVerify();
            if (deadline.CanKeep(cancellation) && confirm(deadline) && deadline.CanKeep(cancellation))
            {
                verifyKept();
                if (!cancellation.IsCancellationRequested)
                    return new ConfigurationOutcome(Confirmed: true, null, null);
            }
        }
        catch (Exception error)
        {
            // A failed native call can still leave the configuration uncertain.
            applyError = error;
        }

        try
        {
            restoreAndVerify();
            return new ConfigurationOutcome(Confirmed: false, applyError, null);
        }
        catch (Exception error)
        {
            return new ConfigurationOutcome(Confirmed: false, applyError, error);
        }
    }

    internal static DisplayPlan Plan(DisplayConfiguration current, string action, string? identity, SavedDisplay[] saved) =>
        action switch
        {
            "disable" => ConfigurationPlanner.Disable(current, identity!),
            "enable" => ConfigurationPlanner.Enable(current, identity!, saved),
            "restore" => ConfigurationPlanner.Restore(current, saved),
            _ => throw new InvalidOperationException($"Unknown configuration action: {action}.")
        };
}

internal sealed record ConfigurationOutcome(bool Confirmed, Exception? ApplyError, Exception? RollbackError, bool Started = true);

internal sealed record ConfigurationAccess(Func<bool, DisplayConfiguration> Read, Action<DisplayPlan> Validate,
    Action<DisplayPlan> Apply)
{
    public static ConfigurationAccess Windows { get; } =
        new(DisplayConfiguration.Read, DisplayConfiguration.ValidatePlan, DisplayConfiguration.ApplyPlan);
}
