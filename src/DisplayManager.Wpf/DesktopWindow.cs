using System.Runtime.InteropServices;
using System.Windows;

namespace DisplayManager.Wpf;

internal static class DesktopWindow
{
    public static bool IsOnScreen(nint window) => MonitorFromWindow(window, 0) != 0;
    public static bool IsMinimized(nint window) => IsIconic(window);
    public static void Restore(nint window) => ShowWindow(window, 9); // SW_RESTORE
    public static double PixelsToDips(int pixels, nint window = 0)
    {
        uint dpi = window == 0 ? 0 : GetDpiForWindow(window);
        return pixels * 96d / (dpi == 0 ? GetDpiForSystem() : dpi);
    }
    public static void MovePopup(nint window, int x, int y)
    {
        const uint NoResizeZOrderOrActivation = 0x0015;
        SetWindowPos(window, 0, x, y, 0, 0, NoResizeZOrderOrActivation);
    }

    public static void PlaceWindow(nint window, int x, int y, int width, int height)
    {
        const uint NoZOrderOrActivation = 0x0014;
        SetWindowPos(window, 0, x, y, width, height, NoZOrderOrActivation);
    }

    public static System.Drawing.Rectangle? GetBounds(nint window) =>
        GetWindowRect(window, out var rect) ? System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom) : null;

    public static System.Drawing.Size NotificationIconSize()
    {
        uint dpi = GetDpiForWindow(FindWindow("Shell_TrayWnd", null));
        if (dpi == 0)
            dpi = GetDpiForSystem();
        return new System.Drawing.Size(GetSystemMetricsForDpi(49, dpi), GetSystemMetricsForDpi(50, dpi));
    }

    public static void PlacePopup(nint window, System.Drawing.Point anchor, System.Drawing.Rectangle workArea)
    {
        if (!GetWindowRect(window, out var popup))
            return;
        int width = popup.Right - popup.Left;
        int height = popup.Bottom - popup.Top;
        int x = anchor.X + width <= workArea.Right ? anchor.X : anchor.X - width;
        int y = anchor.Y + height <= workArea.Bottom ? anchor.Y : anchor.Y - height;
        x = Math.Clamp(x, workArea.Left, Math.Max(workArea.Left, workArea.Right - width));
        y = Math.Clamp(y, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - height));
        MovePopup(window, x, y);
    }

    public static Rect PrimaryWorkArea()
    {
        const uint GetWorkArea = 0x0030;
        if (!SystemParametersInfo(GetWorkArea, 0, out var area, 0))
            return new Rect(0, 0, 480, 300);
        double scale = 96d / GetDpiForSystem();
        return new Rect(area.Left * scale, area.Top * scale,
            (area.Right - area.Left) * scale, (area.Bottom - area.Top) * scale);
    }

    public static void GiveActivationPermission(string messageWindowName)
    {
        nint window = FindWindow(null, messageWindowName);
        if (window != 0 && GetWindowThreadProcessId(window, out uint processId) != 0)
            AllowSetForegroundWindow(processId);
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRectangle rectangle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out NativeRectangle value, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
