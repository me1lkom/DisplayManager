using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

public partial class MainWindow : Window
{
    private readonly MainViewModel viewModel = new();
    private bool closeAfterChange;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await viewModel.RefreshAsync();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await viewModel.RefreshAsync();

    private async void OnToggleDisplay(object sender, RoutedEventArgs e) => await ChangeAsync(recovery: false);

    private async void OnRecover(object sender, RoutedEventArgs e) => await ChangeAsync(recovery: true);

    private async Task ChangeAsync(bool recovery, ManagedProfile? profile = null)
    {
        await viewModel.ChangeAsync(recovery, profile, Confirm);
        if (closeAfterChange && !viewModel.IsChanging)
            Close();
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
                dialog = new ConfirmationDialog(deadline, cancellation) { Owner = this };
                decision.TrySetResult(dialog.ShowDialog() == true);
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
        if (viewModel.IsChanging)
        {
            e.Cancel = true;
            closeAfterChange = true;
            RequestRollback();
        }
    }

    internal void RequestRollback() => viewModel.CancelChange();

    private async void OnNewProfile(object sender, RoutedEventArgs e)
    {
        var dialog = new PreferencesDialog(this, "New profile", "Profile name", null);
        if (dialog.ShowDialog() == true)
            await viewModel.CreateProfileAsync(dialog.EnteredName!);
    }

    private async void OnApplyProfile(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ManagedProfile profile })
            await ChangeAsync(recovery: false, profile);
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
        if (sender is not FrameworkElement { DataContext: ManagedProfile profile })
            return;

        var dialog = new PreferencesDialog(this, "Rename profile", "Profile name", profile.Name);
        if (dialog.ShowDialog() == true)
            await viewModel.RenameProfileAsync(profile.Id, dialog.EnteredName!);
    }

    private async void OnUpdateProfile(object sender, RoutedEventArgs e)
    {
        if (viewModel.CanSaveProfile && sender is FrameworkElement { DataContext: ManagedProfile profile })
            await viewModel.UpdateProfileAsync(profile.Id);
    }

    private async void OnDeleteProfile(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ManagedProfile profile })
            return;

        var dialog = new PreferencesDialog(this, "Delete profile", $"Delete “{profile.Name}”?", null, deleting: true);
        if (dialog.ShowDialog() == true)
            await viewModel.DeleteProfileAsync(profile.Id);
    }

    private async void OnNameDisplay(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanNameDisplay || viewModel.Selected is not { Target.MonitorDevicePath: { } path } tile)
            return;

        var dialog = new PreferencesDialog(this, "Display name", "Custom name", tile.Alias ?? tile.HardwareName,
            canReset: tile.Alias is not null);
        if (dialog.ShowDialog() == true)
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
        if (viewModel.CanRefresh && sender is FrameworkElement { DataContext: DisplayTile tile })
            viewModel.Selected = tile;
    }
}
