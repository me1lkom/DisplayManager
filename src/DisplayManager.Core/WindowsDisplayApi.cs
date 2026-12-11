using System.Runtime.InteropServices;

namespace DisplayManager.Core;

internal static class WindowsDisplayApi
{
    internal const uint AllPaths = 0x00000001;
    internal const uint ActivePath = 0x00000001;
    internal const int InsufficientBuffer = 122;
    internal const uint UseSuppliedDisplayConfig = 0x00000020;
    internal const uint Validate = 0x00000040;
    internal const uint Apply = 0x00000080;

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int QueryDisplayConfig(
        uint flags,
        ref uint pathCount,
        [Out] PathInfo[] paths,
        ref uint modeCount,
        [Out] ModeInfo[] modes,
        nint topologyId);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int SetDisplayConfig(
        uint pathCount, [In] PathInfo[] paths, uint modeCount, [In] ModeInfo[] modes, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName request);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName request);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct AdapterId(uint LowPart, int HighPart)
    {
        public override string ToString() => $"{HighPart:X8}:{LowPart:X8}";
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rational
    {
        public uint Numerator;
        public uint Denominator;

        internal readonly double? Hertz =>
            Numerator == 0 || Denominator == 0 ? null : (double)Numerator / Denominator;
    }

    internal enum OutputTechnology : uint
    {
        VGA = 0,
        SVideo = 1,
        Composite = 2,
        Component = 3,
        DVI = 4,
        HDMI = 5,
        LVDS = 6,
        DJpn = 8,
        SDI = 9,
        DisplayPort = 10,
        EmbeddedDisplayPort = 11,
        ExternalUDI = 12,
        EmbeddedUDI = 13,
        SdTvDongle = 14,
        Miracast = 15,
        IndirectWired = 16,
        IndirectVirtual = 17,
        DisplayPortUsbTunnel = 18,
        Internal = 0x80000000,
        Other = 0xffffffff
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PathSourceInfo
    {
        public AdapterId Adapter;
        public uint Id;
        public uint ModeIndex;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PathTargetInfo
    {
        public AdapterId Adapter;
        public uint Id;
        public uint ModeIndex;
        public OutputTechnology Technology;
        public uint Rotation;
        public uint Scaling;
        public Rational RefreshRate;
        public uint ScanLineOrdering;
        public int Available; // Win32 BOOL occupies four bytes.
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PathInfo
    {
        public PathSourceInfo Source;
        public PathTargetInfo Target;
        public uint Flags;
    }

    internal enum ModeType : uint
    {
        Source = 1,
        Target = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SourceMode
    {
        public uint Width;
        public uint Height;
        public uint PixelFormat;
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TargetMode
    {
        public ulong PixelRate;
        public Rational HSync;
        public Rational VSync;
        public uint ActiveWidth;
        public uint ActiveHeight;
        public uint TotalWidth;
        public uint TotalHeight;
        public uint VideoStandard;
        public uint ScanLineOrdering;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct ModeInfo
    {
        [FieldOffset(0)] public ModeType Type;
        [FieldOffset(4)] public uint Id;
        [FieldOffset(8)] public AdapterId Adapter;
        [FieldOffset(16)] public SourceMode Source;
        [FieldOffset(16)] public TargetMode Target;
    }

    internal enum DeviceInfoType : uint
    {
        GetSourceName = 1,
        GetTargetName = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceInfoHeader
    {
        public DeviceInfoType Type;
        public uint Size;
        public AdapterId Adapter;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SourceDeviceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string? Name;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public OutputTechnology Technology;
        public ushort EdidManufacturerId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? DevicePath;
    }
}
