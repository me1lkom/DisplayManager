using System.Windows;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

public partial class PreferencesDialog : Window
{
    internal PreferencesDialog(Window owner, string title, string prompt, string? initialValue,
        bool canReset = false, bool deleting = false)
    {
        InitializeComponent();
        Language = L.MarkupLanguage;
        Owner = owner;
        Title = title;
        Prompt.Text = prompt;
        NameBox.Text = initialValue ?? "";
        NameBox.MaxLength = LocalDisplayNames.MaxLength;
        NameBox.Visibility = deleting ? Visibility.Collapsed : Visibility.Visible;
        ResetButton.Visibility = canReset ? Visibility.Visible : Visibility.Collapsed;
        if (deleting)
            SubmitButton.SetBinding(System.Windows.Controls.ContentControl.ContentProperty, L.Bind("Delete"));
        Loaded += (_, _) =>
        {
            if (deleting)
                CancelButton.Focus();
            else
            {
                NameBox.Focus();
                NameBox.SelectAll();
            }
        };
    }

    internal string? EnteredName { get; private set; }

    private void OnSubmit(object sender, RoutedEventArgs e)
    {
        if (NameBox.IsVisible)
        {
            try
            {
                EnteredName = LocalDisplayNames.Normalize(NameBox.Text);
            }
            catch (InvalidOperationException error)
            {
                ErrorText.Text = L.Diagnostic(error.Message);
                ErrorText.Visibility = Visibility.Visible;
                NameBox.Focus();
                return;
            }
        }
        DialogResult = true;
    }

    private void OnReset(object sender, RoutedEventArgs e) => DialogResult = true;
}
