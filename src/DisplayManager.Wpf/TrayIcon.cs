using System.Windows;
using DisplayManager.Core;
using Forms = System.Windows.Forms;

namespace DisplayManager.Wpf;

internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private System.Drawing.Icon? monitorIcon;
    private System.Drawing.Size iconSize;
    private readonly Action open;
    private readonly Action settings;
    private readonly Action exit;
    private readonly Action refresh;
    private readonly Action<ShortcutAction> invoke;
    private TrayPopup? popup;
    private bool disposed;
    private TrayState state = new([], false, false, false, "");

    public TrayIcon(Action open, Action settings, Action exit, Action<ShortcutAction> invoke, Action refresh)
    {
        this.open = open;
        this.settings = settings;
        this.exit = exit;
        this.invoke = invoke;
        this.refresh = refresh;
        icon = new Forms.NotifyIcon { Text = "DisplayManager" };
        UpdateIcon();
        icon.Visible = true;
        icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Right)
            {
                var anchor = Forms.Cursor.Position;
                Application.Current.Dispatcher.InvokeAsync(() => ShowMenu(anchor));
            }
        };
        icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                popup?.Close();
                open();
            }
        };
        icon.BalloonTipClicked += (_, _) => open();
    }

    private void UpdateIcon()
    {
        var size = DesktopWindow.NotificationIconSize();
        if (monitorIcon is not null && size == iconSize)
            return;
        using var stream = Application.GetResourceStream(ApplicationIcon.Resource).Stream;
        var next = new System.Drawing.Icon(stream, size);
        icon.Icon = next;
        monitorIcon?.Dispose();
        monitorIcon = next;
        iconSize = size;
    }

    public void Update(ManagedProfile[] profiles, bool enabled, bool pending, bool loadError, string counts)
    {
        UpdateIcon();
        var next = new TrayState(profiles, enabled, pending, loadError, counts);
        if (state == next)
            return;
        state = next;
        popup?.Update(state);
    }

    private void ShowMenu(System.Drawing.Point anchor)
    {
        if (disposed || popup is not null)
            return;
        popup = new TrayPopup(anchor, state, open, settings, exit, invoke);
        popup.Closed += (_, _) => popup = null;
        popup.Show();
        refresh();
    }

    public void ShowStatus(string message) => icon.ShowBalloonTip(4000, "DisplayManager", message, Forms.ToolTipIcon.Info);

    public void Dispose()
    {
        disposed = true;
        popup?.Close();
        icon.Visible = false;
        icon.Dispose();
        monitorIcon?.Dispose();
    }
}

internal sealed record TrayState(ManagedProfile[] Profiles, bool Enabled, bool Pending, bool LoadError, string Counts);
