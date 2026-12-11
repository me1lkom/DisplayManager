using System.Drawing;
using System.Text.Json.Serialization;

namespace DisplayManager.Wpf;

internal sealed record WindowPlacement(int X, int Y, double Width, double Height, int PixelWidth, int PixelHeight)
{
    [JsonIgnore]
    public bool IsValid => X is > -1_000_000 and < 1_000_000 && Y is > -1_000_000 and < 1_000_000 &&
        Width is > 0 and <= 100_000 && Height is > 0 and <= 100_000 &&
        PixelWidth is > 0 and <= 100_000 && PixelHeight is > 0 and <= 100_000;

    public long IntersectionArea(Rectangle bounds)
    {
        var intersection = Rectangle.Intersect(bounds, new Rectangle(X, Y, PixelWidth, PixelHeight));
        return (long)intersection.Width * intersection.Height;
    }

    public static Rectangle Fit(Rectangle area, WindowPlacement? saved, int width, int height)
    {
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        bool onScreen = saved is not null && saved.IntersectionArea(area) > 0;
        int x = onScreen ? Math.Clamp(saved!.X, area.Left, area.Right - width) : area.Left + (area.Width - width) / 2;
        int y = onScreen ? Math.Clamp(saved!.Y, area.Top, area.Bottom - height) : area.Top + (area.Height - height) / 2;
        return new Rectangle(x, y, width, height);
    }
}
