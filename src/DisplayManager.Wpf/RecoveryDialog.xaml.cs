using System.Windows;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

public partial class RecoveryDialog : Window
{
    internal RecoveryDialog(Window owner, RecoveryStatus status, bool allowDisplayChanges)
    {
        InitializeComponent();
        Owner = owner;
        Language = L.MarkupLanguage;
        string message = status.Reason ?? (status.MatchesOriginal
            ? "The current desktop already matches the saved layout."
            : "Review the saved layout or explicitly keep the current desktop.");
        Explanation.Text = L.Get(message);
        if (status.Detail is not null)
            Explanation.Text += Environment.NewLine + L.Diagnostic(status.Detail);
        if (!allowDisplayChanges)
            Explanation.Text += Environment.NewLine + L.Get("Display changes are unavailable with isolated test data.");
        Paths.Text = string.Join(Environment.NewLine, new[] { status.PendingFile }.Concat(status.RelatedFiles));
        RestoreButton.Content = L.Get(status.MatchesOriginal ? "Verify and archive" : "Restore saved layout");
        RestoreButton.IsEnabled = allowDisplayChanges && status.Stamp is not null && status.Reason is null;
        KeepButton.IsEnabled = allowDisplayChanges && status.Stamp is not null && status.CanAccept;
        Loaded += (_, _) => CloseButton.Focus();
    }

    internal bool AcceptCurrent { get; private set; }

    private void OnRestore(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnKeep(object sender, RoutedEventArgs e)
    {
        AcceptCurrent = true;
        DialogResult = true;
    }
}
