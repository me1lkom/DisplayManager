namespace DisplayManager.Core;

public sealed record DisplayTarget(
    string TargetId,
    string? ActiveSourceId,
    string? DesktopDeviceName,
    string? MonitorName,
    string? MonitorDevicePath,
    string? ConnectionType,
    bool IsActive,
    bool IsAvailable,
    DesktopMode? Desktop,
    Resolution? SignalResolution,
    double? RefreshRateHz);

public readonly record struct Resolution(uint Width, uint Height);

public readonly record struct DesktopMode(Resolution Resolution, int X, int Y)
{
    public bool IsPrimary => X == 0 && Y == 0;
}
