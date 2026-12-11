using System.Security.Cryptography;

namespace DisplayManager.Core;

internal sealed record RecoveryStatus(bool IsPending, string PendingFile, string[] RelatedFiles,
    string? Reason = null, string? Detail = null, string? Stamp = null, bool MatchesOriginal = false,
    bool CanAccept = false);

internal enum RecoveryResolution { None, Restored, AlreadyMatches, AcceptedCurrent }

internal sealed record ManagementOutcome(ConfigurationOutcome Change, Exception? CleanupError,
    RecoveryResolution Resolution = RecoveryResolution.None, string? Archive = null, string? AttemptSnapshot = null);

internal sealed class ManagedRecovery(string directory, ConfigurationAccess? configuration = null)
{
    private readonly ConfigurationAccess access = configuration ?? ConfigurationAccess.Windows;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayManager");

    public string PendingFile => Path.Combine(directory, "pending.json");

    public bool HasPending => Exists(PendingFile);

    public RecoveryStatus Inspect(DisplayConfiguration? current = null, bool readCurrent = false)
    {
        RecoveryStatus status = new(false, PendingFile, []);
        try
        {
            if (!HasPending)
                return status;
            status = status with { IsPending = true };
            status = status with
            {
                RelatedFiles = Directory.EnumerateFiles(directory, "before-recovery-*.json")
                    .OrderByDescending(File.GetLastWriteTimeUtc).ToArray()
            };
            using var stream = OpenJournal();
            status = status with { Stamp = ReadStamp(stream) };
            if (readCurrent)
            {
                try
                {
                    current = access.Read(true);
                    ConfigurationPlanner.Capture(current);
                }
                catch (Exception error) when (DisplayManagement.IsOperationError(error))
                {
                    return status with { Reason = "The current desktop could not be verified.", Detail = error.Message };
                }
            }
            status = status with { CanAccept = current is not null };
            SavedDisplay[] saved;
            try
            {
                saved = RecoverySnapshot.Load(stream);
            }
            catch (Exception error) when (DisplayManagement.IsOperationError(error))
            {
                return status with { Reason = "The saved recovery snapshot is invalid.", Detail = error.Message };
            }
            if (current is null)
                return status with { Reason = "The current desktop could not be verified." };
            if (ConfigurationPlanner.MatchesSnapshot(current, saved))
                return status with { MatchesOriginal = true };
            try
            {
                ConfigurationPlanner.Restore(current, saved);
                return status;
            }
            catch (InvalidOperationException error)
            {
                return status with { Reason = "The saved layout is unavailable.", Detail = error.Message };
            }
        }
        catch (Exception error) when (DisplayManagement.IsOperationError(error))
        {
            return status with { IsPending = true, Reason = "The recovery journal could not be read.", Detail = error.Message };
        }
    }

    public ManagementOutcome Change(Func<ConfigurationAccess, ConfigurationChange> prepare,
        Func<ConfirmationDeadline, bool> confirm, CancellationToken cancellation,
        string? userSnapshot = null, Action? snapshotSaved = null) => ConfigurationLock.Run(() =>
    {
        cancellation.ThrowIfCancellationRequested();
        if (HasPending)
            throw new InvalidOperationException("Resolve the recovery journal before making another display change.");
        return Execute(prepare(access), confirm, cancellation, recovery: false, userSnapshot, snapshotSaved);
    });

    public ManagementOutcome Restore(Func<ConfirmationDeadline, bool> confirm, CancellationToken cancellation,
        string? expectedStamp = null) => ConfigurationLock.Run(() =>
    {
        cancellation.ThrowIfCancellationRequested();
        CheckPending(expectedStamp);
        var saved = RecoverySnapshot.Load(PendingFile);
        var current = access.Read(true);
        if (ConfigurationPlanner.MatchesSnapshot(current, saved))
        {
            VerifyCurrent(current);
            cancellation.ThrowIfCancellationRequested();
            return ResolveWithoutApply(RecoveryResolution.AlreadyMatches);
        }

        var change = ConfigurationChange.Prepare(next => ConfigurationPlanner.Restore(next, saved), access);
        return Execute(change, confirm, cancellation, recovery: true);
    });

    public ManagementOutcome AcceptCurrent(string expectedStamp, CancellationToken cancellation) => ConfigurationLock.Run(() =>
    {
        cancellation.ThrowIfCancellationRequested();
        CheckPending(expectedStamp);
        VerifyCurrent(access.Read(true));
        cancellation.ThrowIfCancellationRequested();
        return ResolveWithoutApply(RecoveryResolution.AcceptedCurrent);
    });

    private void VerifyCurrent(DisplayConfiguration current)
    {
        var plan = ConfigurationPlanner.Capture(current);
        access.Validate(plan);
        ConfigurationPlanner.Verify(plan, access.Read(true));
    }

    private void CheckPending(string? expectedStamp)
    {
        if (!HasPending)
            throw new InvalidOperationException("No interrupted change is available to recover.");
        if (expectedStamp is null)
            return;
        using var stream = OpenJournal();
        if (expectedStamp != ReadStamp(stream))
            throw new InvalidOperationException("The recovery journal changed. Refresh and review it again.");
    }

    private ManagementOutcome Execute(ConfigurationChange change, Func<ConfirmationDeadline, bool> confirm,
        CancellationToken cancellation, bool recovery, string? userSnapshot = null, Action? snapshotSaved = null)
    {
        cancellation.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        string snapshot = recovery ? NewPath("before-recovery") : PendingFile;
        change.SaveRecovery(snapshot);
        (DisplayPlan Proposed, SavedDisplay[] Rollback) plans;
        try
        {
            if (userSnapshot is not null)
            {
                change.SaveRecovery(userSnapshot);
                snapshotSaved?.Invoke();
            }
            plans = change.Recheck(snapshot, access);
        }
        catch
        {
            // This process has not attempted to apply anything. Retain recovery-attempt snapshots.
            if (!recovery)
                File.Delete(snapshot);
            throw;
        }

        var outcome = ConfigurationChange.Apply(plans.Proposed, plans.Rollback, confirm, cancellation, access);
        try
        {
            if (recovery)
                return outcome.Confirmed
                    ? new(outcome, null, RecoveryResolution.Restored, ArchiveJournal(), snapshot)
                    : new(outcome, null, AttemptSnapshot: snapshot);
            if (outcome.RollbackError is null)
                File.Delete(snapshot);
            return new(outcome, null);
        }
        catch (Exception error) when (DisplayManagement.IsOperationError(error))
        {
            return new(outcome, error, AttemptSnapshot: recovery ? snapshot : null);
        }
    }

    private ManagementOutcome ResolveWithoutApply(RecoveryResolution resolution) =>
        new(new ConfigurationOutcome(true, null, null, Started: false), null, resolution, ArchiveJournal());

    // Renaming in the same directory preserves the original bytes, including unreadable JSON.
    // Until the rename succeeds, the original name continues to block new changes.
    private string ArchiveJournal()
    {
        string archive = NewPath("resolved-pending");
        File.Move(PendingFile, archive);
        return archive;
    }

    private string NewPath(string prefix) => Path.Combine(directory, $"{prefix}-{Guid.NewGuid():N}.json");

    private FileStream OpenJournal() => File.Open(PendingFile, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    private static string ReadStamp(Stream stream)
    {
        string stamp = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        return stamp;
    }

    private static bool Exists(string file)
    {
        try
        {
            File.GetAttributes(file);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }
}
