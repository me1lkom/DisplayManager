using static DisplayManager.Core.WindowsDisplayApi;

namespace DisplayManager.Core;

internal static class ConfigurationPlanner
{
    private static readonly StringComparer IdentityComparer = StringComparer.OrdinalIgnoreCase;

    public static DisplayPlan Disable(DisplayConfiguration current, string identity)
    {
        var routes = Resolve(current, identity);
        var target = routes[0].Target;
        if (!current.Active.Any(display => display.Route.Target == target))
            throw new InvalidOperationException("The selected display is already inactive.");

        return Build(current.Active.Where(display => display.Route.Target != target));
    }

    public static DisplayPlan Enable(DisplayConfiguration current, string identity, SavedDisplay[] saved)
    {
        var routes = Resolve(current, identity);
        if (routes.Any(route => route.IsActive))
            throw new InvalidOperationException("The selected display is already active.");

        var settings = saved.SingleOrDefault(display => IdentityComparer.Equals(display.DevicePath, identity))
            ?? throw new InvalidOperationException("The snapshot has no active mode for the selected display.");
        var clonePeers = saved.Where(display => display.Source == settings.Source &&
            !IdentityComparer.Equals(display.DevicePath, identity)).ToArray();

        var livePeers = current.Active.Where(display => clonePeers.Any(peer =>
            IdentityComparer.Equals(peer.DevicePath, display.Settings.DevicePath))).ToArray();
        DisplayRoute? route;

        if (livePeers.Length > 0)
        {
            var source = livePeers[0].Route.Source;
            if (livePeers.Any(peer => peer.Route.Source != source || !peer.Settings.Desktop.Equals(settings.Desktop)))
                throw new InvalidOperationException("The saved clone group conflicts with the current desktop.");
            route = routes.FirstOrDefault(candidate => candidate.Source == source);
        }
        else
        {
            var used = current.Active.Select(display => display.Route.Source).ToHashSet();
            route = routes.Where(candidate => !used.Contains(candidate.Source))
                .OrderByDescending(candidate => candidate.Source.Id == settings.Source.Id).FirstOrDefault();
        }

        if (route is null)
            throw new InvalidOperationException("No compatible display source is available for the selected monitor.");

        return Build(current.Active.Append(new BoundDisplay(settings, route)));
    }

    public static DisplayPlan Restore(DisplayConfiguration current, SavedDisplay[] saved)
    {
        var displays = new List<BoundDisplay>();
        var sourceMap = new Dictionary<Endpoint, Endpoint>();
        var boundSources = new HashSet<Endpoint>();

        foreach (var settings in saved)
        {
            var routes = Resolve(current, settings.DevicePath);
            DisplayRoute? route;
            if (sourceMap.TryGetValue(settings.Source, out var source))
            {
                route = routes.FirstOrDefault(candidate => candidate.Source == source);
            }
            else
            {
                // Match the monitor first, then use a route exposed by its current adapter.
                // The saved LUID is only used to identify source groups within the snapshot.
                route = routes.FirstOrDefault(candidate => candidate.Source.Id == settings.Source.Id &&
                    !boundSources.Contains(candidate.Source));
                if (route is not null)
                {
                    sourceMap.Add(settings.Source, route.Source);
                    boundSources.Add(route.Source);
                }
            }

            if (route is null)
                throw new InvalidOperationException($"The saved source route is unavailable for {settings.DevicePath}.");
            displays.Add(new BoundDisplay(settings, route));
        }

        return Build(displays);
    }

    public static DisplayPlan Capture(DisplayConfiguration current)
    {
        foreach (var display in current.Active)
        {
            if (display.Route.Path.Target.Available == 0 ||
                Resolve(current, display.Settings.DevicePath)[0].Target != display.Route.Target)
                throw new InvalidOperationException("The active display identity changed during discovery.");
        }

        return Build(current.Active);
    }

    public static void Verify(DisplayPlan expected, DisplayConfiguration actual)
    {
        // Check identities against inactive routes too so aliases cannot pass verification.
        var verified = Capture(actual).Displays;
        if (expected.Displays.Length != verified.Length)
            throw new InvalidOperationException("Windows reported a different number of active displays.");

        foreach (var display in expected.Displays)
        {
            var observed = verified.SingleOrDefault(candidate =>
                IdentityComparer.Equals(candidate.Settings.DevicePath, display.Settings.DevicePath));
            if (observed is null || observed.Route.Source != display.Route.Source ||
                observed.Route.Target != display.Route.Target || !SameSettings(display.Settings, observed.Settings))
                throw new InvalidOperationException($"Windows reported a different active route or mode for {display.Settings.DevicePath}.");
        }
    }

    public static void CheckSnapshot(SavedDisplay[] displays)
    {
        if (displays.Length == 0)
            throw new InvalidOperationException("A configuration must leave at least one display active.");

        var identities = new HashSet<string>(IdentityComparer);
        foreach (var display in displays)
        {
            if (display is null || string.IsNullOrWhiteSpace(display.DevicePath) || !identities.Add(display.DevicePath))
                throw new InvalidOperationException("The configuration has missing or ambiguous monitor identities.");
            if (display.Desktop.Width == 0 || display.Desktop.Height == 0 ||
                display.Signal.ActiveWidth == 0 || display.Signal.ActiveHeight == 0 ||
                display.Signal.VSync.Hertz is null)
                throw new InvalidOperationException($"The configuration has incomplete mode information for {display.DevicePath}.");
        }
    }

    internal static bool MatchesSnapshot(DisplayConfiguration current, SavedDisplay[] saved)
    {
        if (saved.Length != current.Active.Length)
            return false;

        var observed = Capture(current).Displays;
        var sources = new Dictionary<Endpoint, Endpoint>();
        var liveSources = new HashSet<Endpoint>();
        foreach (var expected in saved)
        {
            var actual = observed.SingleOrDefault(display =>
                IdentityComparer.Equals(expected.DevicePath, display.Settings.DevicePath));
            if (actual is null || !SameSettings(expected, actual.Settings))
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

    private static bool MatchesIdentity(string? candidate, string requested) =>
        !string.IsNullOrWhiteSpace(requested) && IdentityComparer.Equals(candidate, requested);

    internal static DisplayRoute[] Resolve(DisplayConfiguration current, string identity)
    {
        var matches = current.Routes.Where(route => MatchesIdentity(route.DevicePath, identity)).ToArray();
        if (matches.Length == 0)
            throw new InvalidOperationException($"Windows did not expose a target with monitor device path {identity}.");
        if (matches.Any(route => route.Target != matches[0].Target))
            throw new InvalidOperationException($"The monitor device path is ambiguous: {identity}.");

        var available = matches.Where(route => route.Path.Target.Available != 0).ToArray();
        if (available.Length == 0)
            throw new InvalidOperationException($"Windows reports that the monitor target is unavailable: {identity}.");
        return available;
    }

    private static DisplayPlan Build(IEnumerable<BoundDisplay> configuration)
    {
        var displays = configuration.ToArray();
        CheckSnapshot(displays.Select(display => display.Settings).ToArray());
        var paths = new PathInfo[displays.Length];
        var modes = new List<ModeInfo>();
        var sources = new Dictionary<Endpoint, uint>();

        for (int i = 0; i < displays.Length; i++)
        {
            var (settings, route) = displays[i];
            var path = route.Path;
            path.Flags = ActivePath;
            path.Source.StatusFlags = 0;
            path.Target.StatusFlags = 0;
            path.Target.Available = 0;
            path.Target.Technology = settings.Technology;
            path.Target.Rotation = settings.Rotation;
            path.Target.Scaling = settings.Scaling;
            path.Target.RefreshRate = settings.RefreshRate;
            path.Target.ScanLineOrdering = settings.ScanLineOrdering;

            if (!sources.TryGetValue(route.Source, out uint sourceIndex))
            {
                sourceIndex = (uint)modes.Count;
                sources.Add(route.Source, sourceIndex);
                modes.Add(new ModeInfo
                {
                    Type = ModeType.Source, Id = route.Source.Id, Adapter = route.Source.Adapter, Source = settings.Desktop
                });
            }
            else if (!modes[(int)sourceIndex].Source.Equals(settings.Desktop))
            {
                throw new InvalidOperationException("Cloned displays require the same desktop mode.");
            }

            path.Source.ModeIndex = sourceIndex;
            path.Target.ModeIndex = (uint)modes.Count;
            modes.Add(new ModeInfo
            {
                Type = ModeType.Target, Id = route.Target.Id, Adapter = route.Target.Adapter, Target = settings.Signal
            });
            paths[i] = path;
        }

        DesktopLayout.Check(sources.Values.Select(index => modes[(int)index].Source).ToArray());
        return new DisplayPlan(displays, paths, modes.ToArray());
    }

    internal static bool SameSettings(SavedDisplay expected, SavedDisplay actual) =>
        expected.Desktop.Equals(actual.Desktop) && expected.Rotation == actual.Rotation &&
        expected.Technology == actual.Technology &&
        expected.Signal.ActiveWidth == actual.Signal.ActiveWidth && expected.Signal.ActiveHeight == actual.Signal.ActiveHeight &&
        SameRate(expected.RefreshRate, actual.RefreshRate) && SameRate(expected.Signal.VSync, actual.Signal.VSync);

    private static bool SameRate(Rational a, Rational b) =>
        a.Hertz is not null && b.Hertz is not null
            ? (ulong)a.Numerator * b.Denominator == (ulong)b.Numerator * a.Denominator
            : a.Hertz is null && b.Hertz is null;
}
