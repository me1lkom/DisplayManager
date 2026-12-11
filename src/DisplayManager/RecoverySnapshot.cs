using System.Text.Json;

namespace DisplayManager;

internal sealed record RecoverySnapshot(int Version, SavedDisplay[] Displays)
{
    private const int CurrentVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        IncludeFields = true,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true
    };

    public static void Save(string file, DisplayPlan original)
    {
        file = Path.GetFullPath(file);
        var snapshot = new RecoverySnapshot(CurrentVersion, original.Displays.Select(display => display.Settings).ToArray());
        string temporary = Path.Combine(Path.GetDirectoryName(file)!, $".displaymanager-{Guid.NewGuid():N}.tmp");

        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                JsonSerializer.Serialize(stream, snapshot, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, file, overwrite: false);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static SavedDisplay[] Load(string file)
    {
        using var stream = File.OpenRead(file);
        var snapshot = JsonSerializer.Deserialize<RecoverySnapshot>(stream, JsonOptions);
        if (snapshot is null || snapshot.Version != CurrentVersion || snapshot.Displays is null)
            throw new InvalidOperationException("Invalid or unsupported recovery snapshot.");

        ConfigurationPlanner.CheckSnapshot(snapshot.Displays);
        return snapshot.Displays;
    }
}
