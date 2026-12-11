using System.ComponentModel;

namespace DisplayManager;

internal static class Program
{
    private const string Unavailable = "Unavailable";

    public static int Main()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("DisplayManager requires Windows.");
            return 1;
        }

        try
        {
            var (targets, warnings) = DisplayDiscovery.Enumerate();
            int activeCount = targets.Count(target => target.IsActive);
            Console.WriteLine($"Windows display targets: {targets.Count} ({activeCount} active, {targets.Count - activeCount} inactive)");

            foreach (var target in targets)
                WriteTarget(target);

            foreach (var warning in warnings)
                Console.Error.WriteLine($"Warning: {warning}");

            return 0;
        }
        catch (Win32Exception error)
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
