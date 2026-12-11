using System.IO;
using Microsoft.Win32;

namespace DisplayManager.Wpf;

internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DisplayManager.Wpf";

    public static string? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) switch
        {
            null => null,
            string value => value,
            _ => throw new InvalidOperationException("The DisplayManager startup entry is invalid.")
        };
    }

    public static void Write(string? command)
    {
        if (command is null)
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        else
        {
            if (command.Length > 260)
                throw new InvalidOperationException("The application path is too long for Windows startup registration.");
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }
    }

    public static string CurrentCommand()
    {
        string entryFile = typeof(StartupRegistration).Assembly.GetName().Name + ".dll";
        return CommandFor(Environment.ProcessPath, Path.Combine(AppContext.BaseDirectory, entryFile));
    }

    internal static string CommandFor(string? process, string? entry)
    {
        if (string.IsNullOrEmpty(process))
            throw new InvalidOperationException("The application path is unavailable.");
        if (!Path.GetFileName(process).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            return $"\"{process}\"";

        if (string.IsNullOrEmpty(entry))
            throw new InvalidOperationException("The application path is unavailable.");
        return $"\"{process}\" \"{entry}\"";
    }
}
