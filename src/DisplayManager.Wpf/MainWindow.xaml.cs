using System.ComponentModel;
using System.Windows;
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

    private async Task ChangeAsync(bool recovery)
    {
        await viewModel.ChangeAsync(recovery, Confirm);
        if (closeAfterChange && !viewModel.IsChanging)
            Close();
    }

    private bool Confirm(ConfirmationDeadline deadline, CancellationToken cancellation)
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
