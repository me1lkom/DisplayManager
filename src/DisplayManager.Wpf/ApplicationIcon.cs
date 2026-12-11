using System.Windows.Media.Imaging;

namespace DisplayManager.Wpf;

internal static class ApplicationIcon
{
    internal static readonly Uri Resource = new("pack://application:,,,/DisplayManager.Wpf;component/Assets/displaymanager.ico");

    // Keep the ICO decoder attached so WPF can select a frame for each native icon size.
    public static BitmapFrame Window { get; } = BitmapFrame.Create(Resource, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
}
