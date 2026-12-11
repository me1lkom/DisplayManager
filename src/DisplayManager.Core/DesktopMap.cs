namespace DisplayManager.Core;

public readonly record struct MapRectangle(double X, double Y, double Width, double Height);

public readonly record struct DesktopMap(double Scale, int OriginX, int OriginY, double PaddingX, double PaddingY)
{
    public static DesktopMap? Fit(IReadOnlyCollection<DesktopMode> displays, double width, double height)
    {
        if (displays.Count == 0 || !double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            return null;

        int left = int.MaxValue;
        int top = int.MaxValue;
        long right = long.MinValue;
        long bottom = long.MinValue;
        foreach (var display in displays)
        {
            if (display.Resolution.Width == 0 || display.Resolution.Height == 0)
                continue;

            left = Math.Min(left, display.X);
            top = Math.Min(top, display.Y);
            right = Math.Max(right, (long)display.X + display.Resolution.Width);
            bottom = Math.Max(bottom, (long)display.Y + display.Resolution.Height);
        }

        if (right <= left || bottom <= top)
            return null;

        double desktopWidth = right - left;
        double desktopHeight = bottom - top;
        double scale = Math.Min(width / desktopWidth, height / desktopHeight);
        return new DesktopMap(scale, left, top, (width - desktopWidth * scale) / 2, (height - desktopHeight * scale) / 2);
    }

    public MapRectangle Project(DesktopMode display) => new(
        PaddingX + ((long)display.X - OriginX) * Scale,
        PaddingY + ((long)display.Y - OriginY) * Scale,
        display.Resolution.Width * Scale,
        display.Resolution.Height * Scale);
}
