using System.Windows;

namespace DisplayManager.Wpf;

public partial class App : Application
{
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (MainWindow is MainWindow window)
            window.RequestRollback();

        base.OnSessionEnding(e);
    }
}
