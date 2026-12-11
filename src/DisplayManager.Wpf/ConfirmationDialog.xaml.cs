using System.Windows;
using System.Windows.Threading;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

public partial class ConfirmationDialog : Window
{
    private readonly ConfirmationDeadline deadline;
    private readonly CancellationToken cancellation;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    internal ConfirmationDialog(ConfirmationDeadline deadline, CancellationToken cancellation)
    {
        this.deadline = deadline;
        this.cancellation = cancellation;
        InitializeComponent();
        Language = L.MarkupLanguage;
        RemainingBar.Maximum = ConfirmationDeadline.Duration.TotalSeconds;
        timer.Tick += (_, _) => UpdateCountdown();
        Loaded += (_, _) =>
        {
            RevertButton.Focus();
            timer.Start();
            UpdateCountdown();
        };
        Closed += (_, _) => timer.Stop();
    }

    internal void Revert()
    {
        if (IsVisible)
            DialogResult = false;
    }

    private void UpdateCountdown()
    {
        double remaining = deadline.Remaining.TotalSeconds;
        RemainingBar.Value = remaining;
        string text = L.Plural((int)Math.Ceiling(remaining), "The previous layout will return in {0} second.",
            "The previous layout will return in {0} seconds.", "The previous layout will return in {0} seconds (few).");
        if (RemainingLabel.Text != text)
            RemainingLabel.Text = text;
        if (remaining <= 0 || cancellation.IsCancellationRequested)
            Revert();
    }

    private void OnKeep(object sender, RoutedEventArgs e) => DialogResult = deadline.CanKeep(cancellation);
}
