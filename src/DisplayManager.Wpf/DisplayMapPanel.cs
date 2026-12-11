using System.Windows;
using System.Windows.Controls;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

internal sealed class DisplayMapPanel : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        var entries = GetEntries();
        var map = Fit(entries, availableSize);

        foreach (var (element, desktop) in entries)
        {
            var rectangle = map?.Project(desktop);
            element.Measure(rectangle is { } area ? new Size(area.Width, area.Height) : availableSize);
        }

        return new Size();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var entries = GetEntries();
        var map = Fit(entries, finalSize);

        foreach (var (element, desktop) in entries)
        {
            if (map?.Project(desktop) is not { } area)
            {
                element.Arrange(new Rect());
                continue;
            }

            var size = new Size(area.Width, area.Height);
            element.Measure(size);
            element.Arrange(new Rect(new Point(area.X, area.Y), size));
        }

        return finalSize;
    }

    private (FrameworkElement Element, DesktopMode Desktop)[] GetEntries() =>
        InternalChildren.OfType<FrameworkElement>()
            .Select(element => (Element: element, Tile: element.DataContext as DisplayTile))
            .Where(item => item.Tile?.Placement is not null)
            .Select(item => (item.Element, item.Tile!.Placement!.Value))
            .ToArray();

    private static DesktopMap? Fit((FrameworkElement Element, DesktopMode Desktop)[] entries, Size availableSize)
    {
        if (!double.IsFinite(availableSize.Width) || !double.IsFinite(availableSize.Height))
            return null;

        double width = Math.Min(availableSize.Width, 1100);
        double height = Math.Min(availableSize.Height, 400);
        var map = DesktopMap.Fit(entries.Select(entry => entry.Desktop).ToArray(), width, height);
        return map is { } fitted ? fitted with
        {
            PaddingX = fitted.PaddingX + (availableSize.Width - width) / 2,
            PaddingY = fitted.PaddingY + (availableSize.Height - height) / 2
        } : null;
    }
}
