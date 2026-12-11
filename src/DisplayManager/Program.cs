using System.ComponentModel;
using DisplayManager.Core;

namespace DisplayManager;

internal static class Program
{
    private const string Unavailable = "Unavailable";

    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("DisplayManager requires Windows.");
            return 1;
        }

        try
        {
            if (args is ["--help"] or ["-h"])
            {
                Console.WriteLine("""
                    DisplayManager list
                    DisplayManager capture <new-snapshot-file>
                    DisplayManager disable <monitor-device-path> --dry-run | --apply <new-snapshot-file>
                    DisplayManager enable <monitor-device-path> <saved-file> --dry-run | --apply <new-snapshot-file>
                    DisplayManager restore <saved-file> --dry-run | --apply <new-snapshot-file>
                    DisplayManager recover --status | --restore | --accept-current
                    """);
                return 0;
            }

            if (args is ["capture", var file])
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(file),
                    new ManagedRecovery(ManagedRecovery.DefaultDirectory).PendingFile))
                    throw new ArgumentException("The managed recovery journal is reserved. Choose another snapshot path.");
                var original = ConfigurationPlanner.Capture(DisplayConfiguration.Read());
                RecoverySnapshot.Save(file, original);
                Console.WriteLine($"Recovery snapshot saved to {Path.GetFullPath(file)}");
                return 0;
            }

            if (args is ["recover", var option])
                return ConfigurationCommand.Recover(option);

            if (args.Length != 0 && args is not ["list"])
                return ConfigurationCommand.Parse(args).Run();

            var (targets, warnings) = DisplayDiscovery.Enumerate();
            int activeCount = targets.Count(target => target.IsActive);
            Console.WriteLine($"Windows display targets: {targets.Count} ({activeCount} active, {targets.Count - activeCount} inactive)");

            foreach (var target in targets)
                WriteTarget(target);

            foreach (var warning in warnings)
                Console.Error.WriteLine($"Warning: {warning}");

            return 0;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or ArgumentException or
                                      IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static void WriteTarget(DisplayTarget target)
    {
        Console.WriteLine();
        Console.WriteLine($"{target.MonitorName ?? "Unnamed target"} [{target.TargetId}]");
        Console.WriteLine($"  Active: {YesNo(target.IsActive)}");
        Console.WriteLine($"  Available to Windows: {YesNo(target.IsAvailable)}");
        Console.WriteLine($"  Monitor device path: {target.MonitorDevicePath ?? Unavailable}");
        Console.WriteLine($"  Connection: {target.ConnectionType ?? Unavailable}");
        Console.WriteLine($"  Active source ID: {target.ActiveSourceId ?? Unavailable}");
        Console.WriteLine($"  Desktop device: {target.DesktopDeviceName ?? Unavailable}");
        Console.WriteLine($"  Desktop resolution: {FormatResolution(target.Desktop?.Resolution)}");
        Console.WriteLine($"  Desktop position: {(target.Desktop is { } desktop ? $"({desktop.X}, {desktop.Y})" : Unavailable)}");
        Console.WriteLine($"  Primary desktop source: {(target.Desktop is { } mode ? YesNo(mode.IsPrimary) : Unavailable)}");
        Console.WriteLine($"  Signal resolution: {FormatResolution(target.SignalResolution)}");
        Console.WriteLine($"  Refresh rate: {(target.RefreshRateHz is { } hz ? FormattableString.Invariant($"{hz:0.###} Hz") : Unavailable)}");
    }

    private static string FormatResolution(Resolution? value) =>
        value is { } resolution ? $"{resolution.Width} x {resolution.Height}" : Unavailable;

    private static string YesNo(bool value) => value ? "Yes" : "No";
}
