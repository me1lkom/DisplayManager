using DisplayManager.Core;

namespace DisplayManager;

internal sealed record ConfigurationCommand(string Action, string? Identity, string? From, string? Snapshot)
{
    public static ConfigurationCommand Parse(string[] args)
    {
        int operandCount = args[0] switch
        {
            "disable" or "restore" => 1,
            "enable" => 2,
            _ => throw new ArgumentException($"Unknown command: {args[0]}. Use --help.")
        };
        int option = 1 + operandCount;
        if (args.Length <= option || args[1..option].Any(value => string.IsNullOrWhiteSpace(value) || value.StartsWith("--")) ||
            !((args[option] == "--dry-run" && args.Length == option + 1) ||
              (args[option] == "--apply" && args.Length == option + 2 &&
               !string.IsNullOrWhiteSpace(args[option + 1]) && !args[option + 1].StartsWith("--"))))
            throw new ArgumentException("Expected command operands followed by --dry-run or --apply <new-snapshot-file>. Use --help.");

        return new ConfigurationCommand(args[0],
            args[0] == "restore" ? null : args[1],
            args[0] is "enable" or "restore" ? args[operandCount] : null,
            args[option] == "--apply" ? Path.GetFullPath(args[option + 1]) : null);
    }

    public int Run()
    {
        if (Snapshot is null)
        {
            int count = DryRun();
            Console.WriteLine($"Dry run passed. Windows validated the proposed {count}-display configuration and its rollback.");
            return 0;
        }

        var recovery = new ManagedRecovery(ManagedRecovery.DefaultDirectory);
        return RunInteractive((confirm, cancellation) => Apply(recovery, confirm, cancellation,
            () => Console.WriteLine($"Recovery snapshot saved to {Snapshot}")), recovery.PendingFile);
    }

    internal int DryRun(ConfigurationAccess? access = null) =>
        ConfigurationLock.Run(() => Prepare(access ?? ConfigurationAccess.Windows).DisplayCount);

    internal ManagementOutcome Apply(ManagedRecovery recovery, Func<ConfirmationDeadline, bool> confirm,
        CancellationToken cancellation, Action? snapshotSaved = null) =>
        recovery.Change(Prepare, confirm, cancellation, Snapshot, snapshotSaved);

    private ConfigurationChange Prepare(ConfigurationAccess access)
    {
        var saved = From is null ? [] : RecoverySnapshot.Load(From);
        return ConfigurationChange.Prepare(current => ConfigurationChange.Plan(current, Action, Identity, saved), access);
    }

    public static int Recover(string option)
    {
        var recovery = new ManagedRecovery(ManagedRecovery.DefaultDirectory);
        switch (option)
        {
            case "--status":
                WriteStatus(recovery.Inspect(readCurrent: true));
                return 0;
            case "--restore":
                return RunInteractive((confirm, cancellation) => recovery.Restore(confirm, cancellation), recovery.PendingFile);
            case "--accept-current":
                return RunInteractive((_, cancellation) =>
                {
                    var status = recovery.Inspect(readCurrent: true);
                    WriteStatus(status);
                    if (!status.IsPending || !status.CanAccept || status.Stamp is null)
                        throw new InvalidOperationException("There is no readable recovery journal and verified desktop to accept.");
                    Console.WriteLine("Press Y to keep the current desktop and archive the recovery journal, or N / Esc to cancel.");
                    while (!cancellation.IsCancellationRequested)
                    {
                        if (!Console.KeyAvailable)
                        {
                            Thread.Sleep(50);
                            continue;
                        }
                        var key = Console.ReadKey(intercept: true).Key;
                        if (key == ConsoleKey.Y)
                            return recovery.AcceptCurrent(status.Stamp, cancellation);
                        if (key is ConsoleKey.N or ConsoleKey.Escape)
                            break;
                    }
                    return new ManagementOutcome(new ConfigurationOutcome(false, null, null, Started: false), null);
                }, recovery.PendingFile);
            default:
                throw new ArgumentException("Expected recover --status, --restore, or --accept-current. Use --help.");
        }
    }

    private static void WriteStatus(RecoveryStatus status)
    {
        if (!status.IsPending)
        {
            Console.WriteLine("No unresolved recovery journal.");
            return;
        }
        Console.WriteLine($"Unresolved recovery journal: {status.PendingFile}");
        if (status.MatchesOriginal)
            Console.WriteLine("The current layout matches the saved layout. Use recover --restore to verify and archive the journal without applying changes.");
        if (status.Reason is not null)
            Console.WriteLine(status.Reason);
        if (status.Detail is not null)
            Console.WriteLine(status.Detail);
        foreach (string file in status.RelatedFiles)
            Console.WriteLine($"Recovery attempt snapshot: {file}");
    }

    private static int RunInteractive(Func<Func<ConfirmationDeadline, bool>, CancellationToken, ManagementOutcome> run,
        string pendingFile)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
            throw new InvalidOperationException("Recovery and configuration changes require an interactive console for confirmation.");

        using var cancel = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, args) =>
        {
            args.Cancel = true;
            cancel.Cancel();
        };
        Console.CancelKeyPress += handler;

        try
        {
            while (Console.KeyAvailable)
                Console.ReadKey(intercept: true);

            if (cancel.IsCancellationRequested)
                return 1;

            var result = run(deadline =>
            {
                Console.WriteLine("Press Y to keep the verified configuration, or N / Esc to roll back.");
                Console.WriteLine($"The configuration rolls back {ConfirmationDeadline.Duration.TotalSeconds:0} seconds after the apply attempt unless confirmed.");
                return WaitForConfirmation(deadline, cancel.Token);
            }, cancel.Token);

            var outcome = result.Change;
            if (result.CleanupError is not null)
            {
                Console.Error.WriteLine($"Recovery journal cleanup failed: {result.CleanupError.Message}");
                Console.Error.WriteLine($"Recovery journal retained at {pendingFile}");
                return 2;
            }
            if (result.Resolution != RecoveryResolution.None)
            {
                Console.WriteLine(result.Resolution switch
                {
                    RecoveryResolution.Restored => "Saved layout restored and verified.",
                    RecoveryResolution.AlreadyMatches => "The saved layout already matches the verified desktop.",
                    _ => "The current desktop was verified and accepted."
                });
                Console.WriteLine($"Recovery journal archived at {result.Archive}");
                if (result.AttemptSnapshot is not null)
                    Console.WriteLine($"Recovery attempt snapshot: {result.AttemptSnapshot}");
                return 0;
            }
            if (!outcome.Started)
                return 1;

            if (outcome.Confirmed)
            {
                Console.WriteLine("Configuration confirmed and verified.");
                return 0;
            }

            Console.Error.WriteLine(outcome.ApplyError is null
                ? "Configuration was not confirmed."
                : $"Apply or verification failed: {outcome.ApplyError.Message}");
            if (outcome.RollbackError is null)
            {
                Console.WriteLine("Original configuration restored and verified.");
                if (result.AttemptSnapshot is not null)
                    Console.WriteLine($"Recovery journal remains at {pendingFile}. Recovery attempt snapshot: {result.AttemptSnapshot}");
                return 1;
            }

            Console.Error.WriteLine($"Rollback failed: {outcome.RollbackError.Message}");
            Console.Error.WriteLine($"Recovery journal retained at {pendingFile}");
            if (result.AttemptSnapshot is not null)
                Console.Error.WriteLine($"Recovery attempt snapshot: {result.AttemptSnapshot}");
            return 2;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static bool WaitForConfirmation(ConfirmationDeadline deadline, CancellationToken cancel)
    {
        while (deadline.CanKeep(cancel))
        {
            if (Console.KeyAvailable)
            {
                switch (Console.ReadKey(intercept: true).Key)
                {
                    case ConsoleKey.Y:
                        return deadline.CanKeep(cancel);
                    case ConsoleKey.N:
                    case ConsoleKey.Escape:
                        return false;
                }
            }
            Thread.Sleep(50);
        }

        return false;
    }
}
