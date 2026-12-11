using System.Text.Json.Serialization;

namespace DisplayManager.Core;

internal sealed record DisplayProfile(Guid Id, string Name, SavedDisplay[] Active, string[] Inactive)
{
    private static readonly StringComparer Identity = StringComparer.OrdinalIgnoreCase;
    [JsonIgnore]
    public int ActiveCount => Active.Length;

    public static DisplayProfile Capture(Guid id, string name, DisplayConfiguration configuration)
    {
        var active = ConfigurationPlanner.Capture(configuration).Displays.Select(display => display.Settings).ToArray();
        var activePaths = active.Select(display => display.DevicePath).ToHashSet(Identity);
        var inactive = configuration.Routes
            .Where(route => route.Path.Target.Available != 0 && !string.IsNullOrWhiteSpace(route.DevicePath))
            .Select(route => route.DevicePath!).Distinct(Identity).Where(path => !activePaths.Contains(path)).ToArray();

        var profile = new DisplayProfile(id, LocalDisplayNames.Normalize(name), active, inactive);
        profile.Check();
        profile.CheckInactive(configuration);
        return profile;
    }

    public void Check()
    {
        if (Id == Guid.Empty || !LocalDisplayNames.IsValid(Name) || Active is null || Inactive is null)
            throw new InvalidOperationException("The saved profile is incomplete.");
        ConfigurationPlanner.CheckSnapshot(Active);
        var identities = Active.Select(display => display.DevicePath).ToHashSet(Identity);
        if (Inactive.Any(path => string.IsNullOrWhiteSpace(path) || !identities.Add(path)))
            throw new InvalidOperationException("The profile contains missing or ambiguous monitor identities.");

        var desktops = Active.GroupBy(display => display.Source).Select(group =>
        {
            var mode = group.First().Desktop;
            if (group.Any(display => !display.Desktop.Equals(mode)))
                throw new InvalidOperationException("Cloned displays require the same desktop mode.");
            return mode;
        }).ToArray();
        DesktopLayout.Check(desktops);
    }

    public DisplayPlan Plan(DisplayConfiguration current)
    {
        Check();
        CheckInactive(current);
        return ConfigurationPlanner.Restore(current, Active);
    }

    public bool Matches(DisplayConfiguration current)
    {
        var observed = current.Active;
        if (Active.Length != observed.Length)
            return false;

        try
        {
            CheckInactive(current);
            ConfigurationPlanner.Capture(current);
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        var sources = new Dictionary<Endpoint, Endpoint>();
        var liveSources = new HashSet<Endpoint>();
        foreach (var expected in Active)
        {
            var actual = observed.SingleOrDefault(display => Identity.Equals(expected.DevicePath, display.Settings.DevicePath));
            if (actual is null || !ConfigurationPlanner.SameSettings(expected, actual.Settings))
                return false;
            if (sources.TryGetValue(expected.Source, out var source))
            {
                if (source != actual.Route.Source)
                    return false;
            }
            else
            {
                if (!liveSources.Add(actual.Route.Source))
                    return false;
                sources.Add(expected.Source, actual.Route.Source);
            }
        }

        return true;
    }

    private void CheckInactive(DisplayConfiguration current)
    {
        foreach (string path in Inactive)
            ConfigurationPlanner.Resolve(current, path);
    }
}

internal static class LocalDisplayNames
{
    public const int MaxLength = 80;

    public static bool IsValid(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxLength && name == name.Trim() && !name.Any(char.IsControl);

    public static string Normalize(string name)
    {
        string normalized = name.Trim();
        if (!IsValid(normalized))
            throw new InvalidOperationException($"Enter a name between 1 and {MaxLength} characters.");
        return normalized;
    }
}
