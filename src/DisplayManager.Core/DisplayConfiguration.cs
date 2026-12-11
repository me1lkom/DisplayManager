using System.ComponentModel;
using static DisplayManager.Core.WindowsDisplayApi;

namespace DisplayManager.Core;

internal readonly record struct Endpoint(AdapterId Adapter, uint Id);

internal sealed record SavedDisplay(
    string DevicePath, Endpoint Source, SourceMode Desktop, TargetMode Signal,
    OutputTechnology Technology, uint Rotation, uint Scaling, Rational RefreshRate, uint ScanLineOrdering);

internal sealed record DisplayRoute(string? DevicePath, PathInfo Path)
{
    public Endpoint Source => new(Path.Source.Adapter, Path.Source.Id);
    public Endpoint Target => new(Path.Target.Adapter, Path.Target.Id);
    public bool IsActive => (Path.Flags & ActivePath) != 0;
}

internal sealed record BoundDisplay(SavedDisplay Settings, DisplayRoute Route);

internal sealed record DisplayPlan(BoundDisplay[] Displays, PathInfo[] Paths, ModeInfo[] Modes);

internal sealed record DisplayConfiguration(DisplayRoute[] Routes, BoundDisplay[] Active)
{
    public static DisplayConfiguration Read(bool readActiveModes = true) => Read(DisplayDiscovery.ReadPaths(), readActiveModes);

    internal static DisplayConfiguration Read((ArraySegment<PathInfo> Paths, ModeInfo[] Modes, uint ModeCount) snapshot,
        bool readActiveModes = true)
    {
        var (paths, modes, modeCount) = snapshot;
        var names = new Dictionary<Endpoint, string?>();
        var routes = new List<DisplayRoute>();
        var active = new List<BoundDisplay>();

        foreach (var path in paths)
        {
            var target = path.Target;
            var endpoint = new Endpoint(target.Adapter, target.Id);
            if (!names.TryGetValue(endpoint, out var devicePath))
            {
                int status = DisplayDiscovery.ReadTargetName(target, out var name);
                if (status != 0 && readActiveModes && (path.Flags & ActivePath) != 0)
                    throw new Win32Exception(status, DisplayDiscovery.DescribeError("Reading an active monitor identity", status));
                devicePath = status == 0 ? name.DevicePath : null;
                names.Add(endpoint, devicePath);
            }

            var route = new DisplayRoute(devicePath, path);
            routes.Add(route);
            if (!route.IsActive || !readActiveModes)
                continue;

            if (string.IsNullOrWhiteSpace(devicePath))
                throw new InvalidOperationException("An active display has no monitor device path.");

            var desktop = GetMode(path.Source.ModeIndex, ModeType.Source, route.Source);
            var signal = GetMode(target.ModeIndex, ModeType.Target, route.Target);
            var settings = new SavedDisplay(devicePath, route.Source, desktop.Source, signal.Target,
                target.Technology, target.Rotation, target.Scaling, target.RefreshRate, target.ScanLineOrdering);
            active.Add(new BoundDisplay(settings, route));
        }

        return new DisplayConfiguration(routes.ToArray(), active.ToArray());

        ModeInfo GetMode(uint index, ModeType type, Endpoint endpoint)
        {
            if (index >= modeCount || modes[index].Type != type ||
                modes[index].Adapter != endpoint.Adapter || modes[index].Id != endpoint.Id)
                throw new InvalidOperationException($"Windows did not report a usable {type} mode for {endpoint}.");

            return modes[index];
        }
    }

    public static void ValidatePlan(DisplayPlan plan) => SubmitPlan(plan, Validate);

    public static void ApplyPlan(DisplayPlan plan) => SubmitPlan(plan, Apply);

    private static void SubmitPlan(DisplayPlan plan, uint action)
    {
        if (plan.Paths.Length == 0 || !plan.Paths.Any(path => (path.Flags & ActivePath) != 0))
            throw new InvalidOperationException("A configuration must leave at least one display active.");

        int status = SetDisplayConfig((uint)plan.Paths.Length, plan.Paths, (uint)plan.Modes.Length,
            plan.Modes, UseSuppliedDisplayConfig | action);
        if (status != 0)
        {
            string operation = action == Validate ? "SetDisplayConfig (validate)" : "SetDisplayConfig (apply)";
            string error = DisplayDiscovery.DescribeError(operation, status);
            if (status == 5)
                error += " Windows requires access to the interactive console desktop for this call.";
            throw new Win32Exception(status, error);
        }
    }
}
