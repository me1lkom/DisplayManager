using System.Windows;
using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Interop;
using DisplayManager.Core;
using Forms = System.Windows.Forms;

namespace DisplayManager.Wpf;

public partial class TrayPopup : Window
{
    private readonly System.Drawing.Point anchor;
    private readonly System.Drawing.Rectangle workArea;
    private readonly Action open;
    private readonly Action settings;
    private readonly Action exit;
    private readonly Action<ShortcutAction> invoke;
    private bool closing;

    internal TrayPopup(System.Drawing.Point anchor, TrayState state, Action open, Action settings, Action exit,
        Action<ShortcutAction> invoke)
    {
        this.anchor = anchor;
        workArea = Forms.Screen.FromPoint(anchor).WorkingArea;
        this.open = open;
        this.settings = settings;
        this.exit = exit;
        this.invoke = invoke;
        InitializeComponent();
        Language = L.MarkupLanguage;
        MaxHeight = Math.Min(460, DesktopWindow.PixelsToDips(workArea.Height));
        MaxWidth = DesktopWindow.PixelsToDips(workArea.Width);
        Update(state);
        SourceInitialized += (_, _) => DesktopWindow.MovePopup(new WindowInteropHelper(this).Handle, anchor.X, anchor.Y);
    }

    internal void Update(TrayState state)
    {
        Counts.Text = state.Counts;
        string? note = state.Pending ? "A display change has an unresolved recovery journal."
            : state.Profiles.Length == 0 ? state.LoadError ? "Profiles could not be loaded" : "No profiles saved" : null;
        Notice.Text = note is null ? "" : L.Get(note);
        Notice.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
        Profiles.ItemsSource = state.Profiles.Select(profile => new TrayProfile(new ProfileRow(profile), state.Enabled)).ToArray();
    }

    private void OnContentRendered(object? sender, EventArgs e)
    {
        if (Opacity != 0)
            return;
        nint handle = new WindowInteropHelper(this).Handle;
        MaxHeight = Math.Min(460, DesktopWindow.PixelsToDips(workArea.Height, handle));
        MaxWidth = DesktopWindow.PixelsToDips(workArea.Width, handle);
        UpdateLayout();
        DesktopWindow.PlacePopup(handle, anchor, workArea);
        if (!IsActive && !Activate())
        {
            Close();
            return;
        }
        Opacity = 1;
        OpenButton.Focus();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        closing = true;
        base.OnClosing(e);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (!closing)
            Close();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key is Key.Up or Key.Down && Keyboard.FocusedElement is UIElement focused)
        {
            e.Handled = focused.MoveFocus(new TraversalRequest(e.Key == Key.Up
                ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
        }
    }

    private void OnProfile(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrayProfile { CanApply: true } profile })
            Select(() => invoke(ShortcutAction.Apply(profile.Row.Id)));
    }

    private void OnOpen(object sender, RoutedEventArgs e) => Select(open);
    private void OnSettings(object sender, RoutedEventArgs e) => Select(settings);
    private void OnExit(object sender, RoutedEventArgs e) => Select(exit);

    private void Select(Action action)
    {
        Close();
        action();
    }

    private sealed record TrayProfile(ProfileRow Row, bool Enabled)
    {
        public bool CanApply => Enabled && Row.CanApply;
        public string Tooltip => Row.BlockReason ?? Row.Summary;
        public string AccessibleName => Row.IsCurrent ? $"{Row.Name} · {L.Get("Current")}" : Row.ApplyLabel;
    }
}
