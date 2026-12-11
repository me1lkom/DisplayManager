using System.Windows;
using System.Windows.Controls;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

internal sealed class DisplayMapPanel : Panel
{
    public static readonly DependencyProperty PlacementProperty = DependencyProperty.RegisterAttached(
        "Placement", typeof(DesktopMode?), typeof(DisplayMapPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsParentMeasure |
            FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static DesktopMode? GetPlacement(DependencyObject element) => (DesktopMode?)element.GetValue(PlacementProperty);
    public static void SetPlacement(DependencyObject element, DesktopMode? value) => element.SetValue(PlacementProperty, value);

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
            .Select(element => (Element: element, Placement: GetPlacement(element)))
            .Where(item => item.Placement.HasValue)
            .Select(item => (item.Element, item.Placement!.Value))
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
