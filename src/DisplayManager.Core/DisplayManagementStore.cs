namespace DisplayManager.Core;

internal sealed record DisplayHistory(DisplayTarget LastKnown, SavedDisplay[] Configuration);

internal sealed class DisplayManagementStore(string directory)
{
    private static readonly StringComparer Identity = StringComparer.OrdinalIgnoreCase;
    private string HistoryFile => Path.Combine(directory, "monitor-history.json");
    public string PendingFile => Path.Combine(directory, "pending.json");

    public bool HasPending => Exists(PendingFile);

    public Dictionary<string, DisplayHistory> ReadHistory()
    {
        if (!Exists(HistoryFile))
            return new(Identity);

        var document = ConfigurationFile.Read<HistoryDocument>(HistoryFile);
        if (document is not { Version: 1, Monitors: not null })
            throw new InvalidOperationException("The saved display history is invalid.");

        var result = new Dictionary<string, DisplayHistory>(Identity);
        foreach (var record in document.Monitors)
        {
            if (record?.LastKnown?.MonitorDevicePath is not { Length: > 0 } path ||
                record.LastKnown.Desktop is not { Resolution.Width: > 0, Resolution.Height: > 0 } ||
                record.Configuration is null || !result.TryAdd(path, record))
                throw new InvalidOperationException("The saved display history contains invalid or ambiguous monitor identities.");
            ConfigurationPlanner.CheckSnapshot(record.Configuration);
            if (!record.Configuration.Any(display => Identity.Equals(display.DevicePath, path)))
                throw new InvalidOperationException("A saved monitor has no matching mode in its history.");
        }

        return result;
    }

    public void Remember(DisplayTarget target, SavedDisplay[] original)
        => Remember([target], original);

    public void Remember(DisplayTarget[] targets, SavedDisplay[] original)
    {
        var history = ReadHistory();
        foreach (var target in targets)
        {
            string path = target.MonitorDevicePath!;
            var saved = original.Single(display => Identity.Equals(display.DevicePath, path));
            var desktop = saved.Desktop;
            var lastKnown = target with
            {
                Desktop = new DesktopMode(new Resolution(desktop.Width, desktop.Height), desktop.X, desktop.Y),
                SignalResolution = new Resolution(saved.Signal.ActiveWidth, saved.Signal.ActiveHeight),
                RefreshRateHz = saved.RefreshRate.Hertz ?? saved.Signal.VSync.Hertz
            };
            history[path] = new DisplayHistory(lastKnown, original);
        }
        Directory.CreateDirectory(directory);
        ConfigurationFile.Write(HistoryFile, new HistoryDocument(1, history.Values.ToArray()), overwrite: true);
    }

    public string SnapshotPath(bool isRecovery)
    {
        Directory.CreateDirectory(directory);
        return isRecovery ? Path.Combine(directory, $"before-recovery-{Guid.NewGuid():N}.json") : PendingFile;
    }

    public void Finish(string snapshot, bool isRecovery, ConfigurationOutcome outcome)
    {
        if (outcome.RollbackError is not null)
            return;

        if (isRecovery && outcome.Confirmed)
            File.Delete(PendingFile);
        File.Delete(snapshot);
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

    private sealed record HistoryDocument(int Version, DisplayHistory[] Monitors);
}
