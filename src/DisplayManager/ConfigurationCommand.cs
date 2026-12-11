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

    public int Run() => ConfigurationLock.Run(() =>
    {
        var change = ConfigurationChange.Prepare(Action, Identity, From);

        if (Snapshot is null)
        {
            Console.WriteLine($"Dry run passed. Windows validated the proposed {change.DisplayCount}-display configuration and its rollback.");
            return 0;
        }

        if (Console.IsInputRedirected || Console.IsOutputRedirected)
            throw new InvalidOperationException("Applying a configuration requires an interactive console for confirmation.");

        change.SaveRecovery(Snapshot);
        Console.WriteLine($"Recovery snapshot saved to {Snapshot}");
        var (proposed, rollback) = change.Recheck(Snapshot);
        return ApplyWithConfirmation(proposed, rollback);
    });

    private int ApplyWithConfirmation(DisplayPlan proposed, SavedDisplay[] rollback)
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

            var outcome = ConfigurationChange.Apply(proposed, rollback, deadline =>
            {
                Console.WriteLine("Press Y to keep the verified configuration, or N / Esc to roll back.");
                Console.WriteLine($"The configuration rolls back {ConfirmationDeadline.Duration.TotalSeconds:0} seconds after the apply attempt unless confirmed.");
                return WaitForConfirmation(deadline, cancel.Token);
            }, cancel.Token);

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
                return 1;
            }

            Console.Error.WriteLine($"Rollback failed: {outcome.RollbackError.Message}");
            Console.Error.WriteLine($"Recovery snapshot retained at {Snapshot}");
            return 2;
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
