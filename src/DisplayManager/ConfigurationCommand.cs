using System.Diagnostics;

namespace DisplayManager;

internal sealed record ConfigurationCommand(string Action, string? Identity, string? From, string? Snapshot)
{
    private static readonly TimeSpan ConfirmationTimeout = TimeSpan.FromSeconds(20);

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
        using var mutex = new Mutex(false, @"Local\DisplayManager.Configuration");
        try
        {
            if (!mutex.WaitOne(0))
                throw new InvalidOperationException("Another DisplayManager configuration command is in progress.");
        }
        catch (AbandonedMutexException)
        {
            // The previous process exited. This process owns the mutex now.
        }

        try
        {
            var saved = From is null ? [] : RecoverySnapshot.Load(From);
            var current = DisplayConfiguration.Read();
            var original = ConfigurationPlanner.Capture(current);
            var proposed = Plan(current, saved);
            DisplayConfiguration.ValidatePlan(original);
            DisplayConfiguration.ValidatePlan(proposed);

            if (Snapshot is null)
            {
                Console.WriteLine($"Dry run passed. Windows validated the proposed {proposed.Paths.Length}-display configuration and its rollback.");
                return 0;
            }

            if (Console.IsInputRedirected || Console.IsOutputRedirected)
                throw new InvalidOperationException("Applying a configuration requires an interactive console for confirmation.");

            RecoverySnapshot.Save(Snapshot, original);
            Console.WriteLine($"Recovery snapshot saved to {Snapshot}");
            var rollback = RecoverySnapshot.Load(Snapshot);

            // A display can reconnect or be changed by another program while the snapshot is written.
            current = DisplayConfiguration.Read();
            ConfigurationPlanner.Verify(original, current);
            var recovery = ConfigurationPlanner.Restore(current, rollback);
            ConfigurationPlanner.Verify(recovery, current);
            DisplayConfiguration.ValidatePlan(recovery);
            proposed = Plan(current, saved);
            DisplayConfiguration.ValidatePlan(proposed);

            return ApplyWithRollback(proposed, rollback);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private DisplayPlan Plan(DisplayConfiguration current, SavedDisplay[] saved) => Action switch
    {
        "disable" => ConfigurationPlanner.Disable(current, Identity!),
        "enable" => ConfigurationPlanner.Enable(current, Identity!, saved),
        "restore" => ConfigurationPlanner.Restore(current, saved),
        _ => throw new InvalidOperationException($"Unknown configuration action: {Action}.")
    };

    private int ApplyWithRollback(DisplayPlan proposed, SavedDisplay[] rollback)
    {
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

            Exception? applyError = null;
            try
            {
                var elapsed = Stopwatch.StartNew();
                DisplayConfiguration.ApplyPlan(proposed);
                ConfigurationPlanner.Verify(proposed, DisplayConfiguration.Read());
                Console.WriteLine("Press Y to keep the verified configuration, or N / Esc to roll back.");
                Console.WriteLine($"The configuration rolls back {ConfirmationTimeout.TotalSeconds:0} seconds after the apply attempt unless confirmed.");

                if (WaitForConfirmation(elapsed, cancel.Token))
                {
                    ConfigurationPlanner.Verify(proposed, DisplayConfiguration.Read());
                    Console.WriteLine("Configuration confirmed and verified.");
                    return 0;
                }
            }
            catch (Exception error)
            {
                // A failed native call can still leave the configuration uncertain.
                applyError = error;
            }

            Exception? rollbackError = null;
            try
            {
                var recovery = ConfigurationPlanner.Restore(DisplayConfiguration.Read(readActiveModes: false), rollback);
                DisplayConfiguration.ValidatePlan(recovery);
                DisplayConfiguration.ApplyPlan(recovery);
                ConfigurationPlanner.Verify(recovery, DisplayConfiguration.Read());
            }
            catch (Exception error)
            {
                rollbackError = error;
            }

            Console.Error.WriteLine(applyError is null
                ? "Configuration was not confirmed."
                : $"Apply or verification failed: {applyError.Message}");
            if (rollbackError is null)
            {
                Console.WriteLine("Original configuration restored and verified.");
                return 1;
            }

            Console.Error.WriteLine($"Rollback failed: {rollbackError.Message}");
            Console.Error.WriteLine($"Recovery snapshot retained at {Snapshot}");
            return 2;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static bool WaitForConfirmation(Stopwatch elapsed, CancellationToken cancel)
    {
        while (elapsed.Elapsed < ConfirmationTimeout && !cancel.IsCancellationRequested)
        {
            if (Console.KeyAvailable)
            {
                switch (Console.ReadKey(intercept: true).Key)
                {
                    case ConsoleKey.Y:
                        return elapsed.Elapsed < ConfirmationTimeout && !cancel.IsCancellationRequested;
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
