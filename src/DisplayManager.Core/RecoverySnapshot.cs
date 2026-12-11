namespace DisplayManager.Core;

internal sealed record RecoverySnapshot(int Version, SavedDisplay[] Displays)
{
    private const int CurrentVersion = 1;
    public static void Save(string file, DisplayPlan original) =>
        ConfigurationFile.Write(file, new RecoverySnapshot(CurrentVersion, original.Displays.Select(display => display.Settings).ToArray()));

    public static SavedDisplay[] Load(string file)
    {
        using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Load(stream);
    }

    public static SavedDisplay[] Load(Stream stream)
    {
        var snapshot = ConfigurationFile.Read<RecoverySnapshot>(stream);
        if (snapshot is null || snapshot.Version != CurrentVersion || snapshot.Displays is null)
            throw new InvalidOperationException("Invalid or unsupported recovery snapshot.");

        ConfigurationPlanner.CheckSnapshot(snapshot.Displays);
        return snapshot.Displays;
    }
}
