using System.ComponentModel;
using System.Runtime.InteropServices;
using static DisplayManager.Core.WindowsDisplayApi;

namespace DisplayManager.Core;

public static class DisplayDiscovery
{
    public static (List<DisplayTarget> Targets, List<string> Warnings) Enumerate() => Enumerate(ReadPaths());

    internal static (List<DisplayTarget> Targets, List<string> Warnings) Enumerate(
        (ArraySegment<PathInfo> Paths, ModeInfo[] Modes, uint ModeCount) snapshot)
    {
        var (paths, modes, modeCount) = snapshot;
        var targets = new List<DisplayTarget>();
        var warnings = new List<string>();
        var seen = new HashSet<(AdapterId Adapter, uint Id)>();

        // Windows puts active paths first, followed by possible inactive paths.
        // Several sources can route to the same target, so emit each target once.
        foreach (var path in paths)
        {
            var target = path.Target;
            if (!seen.Add((target.Adapter, target.Id)))
                continue;

            var targetId = $"{target.Adapter}/{target.Id}";
            int status = ReadTargetName(target, out var targetName);
            if (status != 0)
                warnings.Add(DescribeError($"DisplayConfigGetDeviceInfo (target {targetId})", status));

            bool active = (path.Flags & ActivePath) != 0;
            // Inactive paths can carry default data for the connector and mode.
            OutputTechnology? technology = active ? target.Technology : null;
            if (status == 0 && (technology is null || technology == OutputTechnology.Other))
                technology = targetName.Technology;

            string? sourceId = null;
            string? desktopDeviceName = null;
            DesktopMode? desktop = null;
            Resolution? signalResolution = null;
            double? refreshRate = null;

            if (active)
            {
                var source = path.Source;
                sourceId = $"{source.Adapter}/{source.Id}";
                var sourceName = new SourceDeviceName
                {
                    Header = CreateHeader<SourceDeviceName>(DeviceInfoType.GetSourceName, source.Adapter, source.Id)
                };
                int sourceStatus = DisplayConfigGetDeviceInfo(ref sourceName);
                if (sourceStatus == 0)
                    desktopDeviceName = TextOrNull(sourceName.Name);
                else
                    warnings.Add(DescribeError($"DisplayConfigGetDeviceInfo (source {sourceId})", sourceStatus));

                // Without QDC_VIRTUAL_MODE_AWARE, both paths carry full mode indices.
                if (source.ModeIndex < modeCount &&
                    modes[source.ModeIndex] is { Type: ModeType.Source } sourceMode &&
                    sourceMode.Adapter == source.Adapter && sourceMode.Id == source.Id)
                {
                    var mode = sourceMode.Source;
                    desktop = new DesktopMode(new Resolution(mode.Width, mode.Height), mode.X, mode.Y);
                }

                refreshRate = target.RefreshRate.Hertz;
                if (target.ModeIndex < modeCount &&
                    modes[target.ModeIndex] is { Type: ModeType.Target } targetMode &&
                    targetMode.Adapter == target.Adapter && targetMode.Id == target.Id)
                {
                    var mode = targetMode.Target;
                    if (mode.ActiveWidth != 0 && mode.ActiveHeight != 0)
                        signalResolution = new Resolution(mode.ActiveWidth, mode.ActiveHeight);
                    refreshRate ??= mode.VSync.Hertz;
                }
            }

            targets.Add(new DisplayTarget(
                targetId, sourceId, desktopDeviceName,
                status == 0 ? TextOrNull(targetName.FriendlyName) : null,
                status == 0 ? TextOrNull(targetName.DevicePath) : null,
                technology?.ToString(), active, target.Available != 0, desktop, signalResolution, refreshRate));
        }

        return (targets, warnings);
    }

    internal static int ReadTargetName(PathTargetInfo target, out TargetDeviceName name)
    {
        name = new TargetDeviceName
        {
            Header = CreateHeader<TargetDeviceName>(DeviceInfoType.GetTargetName, target.Adapter, target.Id)
        };
        return DisplayConfigGetDeviceInfo(ref name);
    }

    internal static (ArraySegment<PathInfo> Paths, ModeInfo[] Modes, uint ModeCount) ReadPaths()
    {
        const int maxAttempts = 5;
        for (int attempt = 1; ; attempt++)
        {
            int status = GetDisplayConfigBufferSizes(AllPaths, out uint pathCount, out uint modeCount);
            if (status != 0)
                throw new Win32Exception(status, DescribeError(nameof(GetDisplayConfigBufferSizes), status));

            // The API requires non-null buffers, even when there are no modes.
            var paths = new PathInfo[Math.Max(1u, pathCount)];
            var modes = new ModeInfo[Math.Max(1u, modeCount)];
            status = QueryDisplayConfig(AllPaths, ref pathCount, paths, ref modeCount, modes, 0);
            if (status == 0)
                return (new ArraySegment<PathInfo>(paths, 0, (int)pathCount), modes, modeCount);

            // The topology may have changed since we sized the buffers.
            if (status != InsufficientBuffer || attempt == maxAttempts)
                throw new Win32Exception(status, DescribeError(nameof(QueryDisplayConfig), status));
        }
    }

    private static DeviceInfoHeader CreateHeader<T>(DeviceInfoType type, AdapterId adapter, uint id)
        where T : struct => new() { Type = type, Size = (uint)Marshal.SizeOf<T>(), Adapter = adapter, Id = id };

    private static string? TextOrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    internal static string DescribeError(string operation, int status) =>
        $"{operation} failed (Win32 {status}): {new Win32Exception(status).Message}";
}
