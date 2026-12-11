using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

public partial class MainWindow : Window
{
    private readonly MainViewModel viewModel;
    private readonly string placementFile;
    private WindowState restoredState = WindowState.Normal;
    private Window? modal;
    private bool opening;
    private bool positioned;
    private App Controller => (App)Application.Current;

    internal MainViewModel ViewModel => viewModel;
    internal bool HasModal => modal is not null;

    internal MainWindow(string directory, bool allowDisplayChanges)
    {
        viewModel = new(directory, allowDisplayChanges);
        placementFile = Path.Combine(directory, "window-placement.json");
        InitializeComponent();
        Language = L.MarkupLanguage;
        DataContext = viewModel;
    }

    internal void Open()
    {
        if (modal is { IsVisible: true })
        {
            modal.Activate();
            return;
        }

        var restoreTo = restoredState;
        opening = true;
        try
        {
            var handle = new WindowInteropHelper(this).EnsureHandle();
            if (!positioned)
            {
                HwndSource.FromHwnd(handle)?.AddHook(OnWindowMessage);
                PlaceWindow(handle, ReadPlacement());
                positioned = true;
            }
            if (!IsVisible)
                Show();
            if (WindowState == WindowState.Minimized || DesktopWindow.IsMinimized(handle))
            {
                DesktopWindow.Restore(handle);
                WindowState = restoreTo;
            }
        }
        finally
        {
            opening = false;
        }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (WindowState == WindowState.Normal && !DesktopWindow.IsOnScreen(hwnd))
            PlaceWindow(hwnd, null);
        Activate();
    }

    private void PlaceWindow(nint handle, WindowPlacement? saved)
    {
        var cursorScreen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        var screen = saved is null ? cursorScreen : System.Windows.Forms.Screen.AllScreens
            .OrderByDescending(candidate => saved.IntersectionArea(candidate.Bounds))
            .FirstOrDefault(candidate => saved.IntersectionArea(candidate.Bounds) > 0) ?? cursorScreen;
        var area = screen.WorkingArea;
        DesktopWindow.PlaceWindow(handle, area.Left, area.Top, 1, 1);
        double scale = DesktopWindow.PixelsToDips(1, handle);
        double availableWidth = Math.Floor(area.Width * scale);
        double availableHeight = Math.Floor(area.Height * scale);
        MinWidth = Math.Min(660, availableWidth);
        MinHeight = Math.Min(570, availableHeight);
        Width = Math.Clamp(saved?.Width ?? 900, MinWidth, availableWidth);
        WindowContent.Measure(new Size(Width, double.PositiveInfinity));
        Height = Math.Clamp(saved?.Height ?? Math.Max(700, WindowContent.DesiredSize.Height + 2), MinHeight, availableHeight);

        int width = Math.Min(area.Width, (int)Math.Ceiling(Width / scale));
        int height = Math.Min(area.Height, (int)Math.Ceiling(Height / scale));
        var bounds = WindowPlacement.Fit(area, saved, width, height);
        Left = bounds.X * scale;
        Top = bounds.Y * scale;
        DesktopWindow.PlaceWindow(handle, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    private nint OnWindowMessage(nint handle, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int ExitSizeMove = 0x0232;
        if (message == ExitSizeMove && WindowState == WindowState.Normal &&
            DesktopWindow.GetBounds(handle) is { } bounds)
        {
            var placement = new WindowPlacement(bounds.X, bounds.Y, ActualWidth, ActualHeight, bounds.Width, bounds.Height);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(placementFile)!);
                ConfigurationFile.Write(placementFile, placement, overwrite: true);
            }
            catch (Exception error) when (App.IsSettingsError(error))
            {
                viewModel.ReportShortcut($"Settings could not be saved. {error.Message}");
            }
        }
        return 0;
    }

    private WindowPlacement? ReadPlacement()
    {
        try
        {
            return ConfigurationFile.Read<WindowPlacement>(placementFile) is { IsValid: true } saved ? saved : null;
        }
        catch (Exception error) when (App.IsSettingsError(error))
        {
            return null;
        }
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await viewModel.RefreshAsync();

    private void OnSettings(object sender, RoutedEventArgs e) => Controller.OpenSettings();

    private async void OnToggleDisplay(object sender, RoutedEventArgs e) => await ChangeAsync(recovery: false);

    private async void OnRecoveryDetails(object sender, RoutedEventArgs e)
    {
        await viewModel.RefreshAsync();
        if (!viewModel.CanRecover || viewModel.Recovery is not { } recovery || Controller.IsExiting)
            return;
        var dialog = new RecoveryDialog(this, recovery, viewModel.AllowDisplayChanges);
        if (ShowModal(dialog) == true)
            await ChangeAsync(recovery: true, recoveryStamp: recovery.Stamp, acceptCurrent: dialog.AcceptCurrent);
    }

    internal async Task ChangeAsync(bool recovery, ManagedProfile? profile = null, DisplayTarget? target = null,
        string? recoveryStamp = null, bool acceptCurrent = false)
    {
        try
        {
            await viewModel.ChangeAsync(recovery, profile, target, Confirm, recoveryStamp, acceptCurrent);
        }
        finally
        {
            Controller.ChangeFinished();
        }
    }

    private bool Confirm(ManagementDiscovery preview, ConfirmationDeadline deadline, CancellationToken cancellation)
    {
        ConfirmationDialog? dialog = null;
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (!deadline.CanKeep(cancellation))
                {
                    decision.TrySetResult(false);
                    return;
                }

                viewModel.ShowConfirmation(preview);
                var area = DesktopWindow.PrimaryWorkArea();
                dialog = new ConfirmationDialog(deadline, cancellation)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = area.Left + Math.Max(0, (area.Width - 440) / 2),
                    Top = area.Top + Math.Max(0, (area.Height - 220) / 2),
                    Topmost = true
                };
                if (IsVisible && WindowState != WindowState.Minimized)
                    dialog.Owner = this;
                decision.TrySetResult(ShowModal(dialog) == true);
            }
            catch (Exception error)
            {
                decision.TrySetException(error);
            }
        });

        try
        {
            return decision.Task.WaitAsync(deadline.Remaining, cancellation).GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            return false;
        }
        finally
        {
            Dispatcher.InvokeAsync(() => dialog?.Revert());
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (Controller.IsExiting)
            return;

        e.Cancel = true;
        Dispatcher.InvokeAsync(Controller.CloseMainWindow);
    }

    internal void RequestRollback() => viewModel.CancelChange();

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Minimized)
            restoredState = WindowState;
        else if (!opening && Controller.Settings.MinimizeToTray && IsVisible)
            Hide();
    }

    private bool? ShowModal(Window dialog)
    {
        modal = dialog;
        try
        {
            return dialog.ShowDialog();
        }
        finally
        {
            modal = null;
        }
    }

    private async void OnNewProfile(object sender, RoutedEventArgs e)
    {
        var dialog = new PreferencesDialog(this, L.Get("New profile"), L.Get("Profile name"), null);
        if (ShowModal(dialog) == true)
            await viewModel.CreateProfileAsync(dialog.EnteredName!);
    }

    private async void OnApplyProfile(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ProfileRow profile })
            await ChangeAsync(recovery: false, profile.Model);
    }

    private void OnProfileMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is { } menu)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private async void OnRenameProfile(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ProfileRow profile })
            return;

        var dialog = new PreferencesDialog(this, L.Get("Rename profile"), L.Get("Profile name"), profile.Name);
        if (ShowModal(dialog) == true)
            await viewModel.RenameProfileAsync(profile.Id, dialog.EnteredName!);
    }

    private async void OnUpdateProfile(object sender, RoutedEventArgs e)
    {
        if (viewModel.CanSaveProfile && sender is FrameworkElement { DataContext: ProfileRow profile })
            await viewModel.UpdateProfileAsync(profile.Id);
    }

    private async void OnDeleteProfile(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ProfileRow profile })
            return;

        var dialog = new PreferencesDialog(this, L.Get("Delete profile"), L.Format("Delete “{0}”?", profile.Name), null, deleting: true);
        if (ShowModal(dialog) == true)
            await viewModel.DeleteProfileAsync(profile.Id);
    }

    private async void OnNameDisplay(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanNameDisplay || viewModel.Selected is not { Target.MonitorDevicePath: { } path } tile)
            return;

        var dialog = new PreferencesDialog(this, L.Get("Display name"), L.Get("Custom name"), tile.Alias ?? tile.HardwareName,
            canReset: tile.Alias is not null);
        if (ShowModal(dialog) == true)
            await viewModel.SetAliasAsync(path, dialog.EnteredName);
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximizeOrRestore(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void OnClose(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void OnSelectDisplay(object sender, RoutedEventArgs e)
    {
        if (!viewModel.IsChanging && sender is FrameworkElement { DataContext: DisplayTile tile })
            viewModel.Selected = tile;
    }
}
