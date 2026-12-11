using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Navigation;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

public partial class SettingsWindow : Window
{
    private readonly App app;
    private ShortcutRow[] rows = [];
    private string? feedback;
    private bool updatingControls = true;

    internal SettingsWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        Language = L.MarkupLanguage;
        RefreshGeneral();
        VersionText.Text = $"DisplayManager {app.ViewModel.Version}";
        SetFeedback(app.StartupWarning ?? app.SettingsWarning);
        RefreshAppearance();
    }

    internal void RefreshActions()
    {
        var choices = new List<ShortcutAction> { ShortcutAction.Open };
        choices.AddRange(app.ViewModel.Profiles.Select(profile => ShortcutAction.Apply(profile.Id)));
        var paths = app.ViewModel.Displays.Where(display => !string.IsNullOrWhiteSpace(display.Target.MonitorDevicePath))
            .GroupBy(display => display.Target.MonitorDevicePath!, StringComparer.OrdinalIgnoreCase);
        foreach (var group in paths)
        {
            if (group.Count() == 1 && group.First().Target.IsAvailable && group.First().Target.ConnectionType != "IndirectVirtual")
                choices.Add(ShortcutAction.Toggle(group.Key));
        }
        var shortcuts = app.Settings.Shortcuts;
        choices.AddRange(shortcuts.Select(binding => binding.Action).Where(action => !choices.Any(action.SameAs)));
        var updated = choices.Select(action =>
        {
            var row = rows.FirstOrDefault(row => row.Action.SameAs(action)) ?? new ShortcutRow(action);
            var resolved = app.ViewModel.Resolve(action);
            var binding = shortcuts.FirstOrDefault(binding => binding.Action.SameAs(action));
            string status = binding is null ? L.Get("Unassigned")
                : L.Diagnostic(app.RegistrationError(binding.Keys)) ?? L.Get("Registered");
            if (binding is not null && resolved.BlockReason is { } blocked)
                status += $" · {L.Diagnostic(blocked)}";
            row.Update(L.Format(resolved.NameKey, resolved.NameArguments?.Select(value => value ?? L.Get("Unnamed display")).ToArray() ?? []),
                binding?.Keys, status);
            return row;
        }).ToArray();
        if (!rows.SequenceEqual(updated))
            Actions.ItemsSource = rows = updated;
    }

    internal void RefreshAppearance()
    {
        updatingControls = true;
        DarkTheme.IsChecked = app.Settings.Theme == AppTheme.Dark;
        LightTheme.IsChecked = app.Settings.Theme == AppTheme.Light;
        English.IsChecked = app.Settings.Language == AppLanguage.English;
        Russian.IsChecked = app.Settings.Language == AppLanguage.Russian;
        updatingControls = false;
        SetFeedback(feedback);
        RefreshActions();
    }

    private void OnTheme(object sender, RoutedEventArgs e)
    {
        if (!updatingControls)
            ChangeAppearance(sender == LightTheme ? AppTheme.Light : AppTheme.Dark, app.Settings.Language);
    }

    private void OnLanguage(object sender, RoutedEventArgs e)
    {
        if (!updatingControls)
            ChangeAppearance(app.Settings.Theme, sender == Russian ? AppLanguage.Russian : AppLanguage.English);
    }

    private void ChangeAppearance(AppTheme theme, AppLanguage language)
    {
        try
        {
            app.SaveAppearance(theme, language);
            SetFeedback(null);
        }
        catch (Exception error) when (App.IsSettingsError(error))
        {
            SetFeedback($"Settings could not be saved. {error.Message}");
        }
        RefreshAppearance();
    }

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ShortcutRow row })
            return;
        var dialog = new ShortcutDialog(this, row.Name, row.Assignment, keys =>
            app.Settings.Shortcuts.Any(binding => binding.Keys == keys && !binding.Action.SameAs(row.Action))
                ? "That shortcut is already assigned to another action." : null);
        app.SetRecording(true);
        try
        {
            if (dialog.ShowDialog() == true)
                ChangeShortcut(row.Action, dialog.Assignment);
        }
        finally
        {
            app.SetRecording(false);
        }
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ShortcutRow row })
            return;
        ChangeShortcut(row.Action, null);
    }

    private void ChangeShortcut(ShortcutAction action, ShortcutKeys? keys)
    {
        try
        {
            app.SaveShortcut(action, keys);
            SetFeedback(null);
            RefreshActions();
        }
        catch (Exception error) when (App.IsSettingsError(error))
        {
            SetFeedback(error.Message);
        }
    }

    private void OnGeneralChanged(object sender, RoutedEventArgs e)
    {
        if (updatingControls)
            return;
        try
        {
            app.SaveGeneralSettings(app.Settings with
            {
                StartWithWindows = Startup.IsChecked == true,
                StartInTray = StartInTray.IsChecked == true,
                CloseToTray = CloseToTray.IsChecked == true,
                MinimizeToTray = MinimizeToTray.IsChecked == true
            });
            SetFeedback(app.StartupWarning);
        }
        catch (Exception error) when (App.IsSettingsError(error))
        {
            SetFeedback($"Settings could not be saved. {error.Message}");
        }
        RefreshGeneral();
    }

    private void RefreshGeneral()
    {
        updatingControls = true;
        Startup.IsChecked = app.Settings.StartWithWindows;
        Startup.IsEnabled = app.CanSetStartup;
        StartInTray.IsChecked = app.Settings.StartInTray;
        CloseToTray.IsChecked = app.Settings.CloseToTray;
        MinimizeToTray.IsChecked = app.Settings.MinimizeToTray;
        updatingControls = false;
    }

    private void OnRepository(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception error) when (App.IsSettingsError(error))
        {
            SetFeedback($"The repository link could not be opened. {error.Message}");
        }
        e.Handled = true;
    }

    private void SetFeedback(string? text)
    {
        feedback = text;
        Feedback.Text = L.Diagnostic(text);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Close();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private sealed class ShortcutRow(ShortcutAction action) : ObservableObject
    {
        public ShortcutAction Action { get; } = action;
        public string Name { get; private set; } = "";
        public ShortcutKeys? Assignment { get; private set; }
        public string Keys => Assignment is { } shortcut ? ShortcutDialog.Format(shortcut) : "—";
        public string Status { get; private set; } = "";
        public bool HasShortcut => Assignment.HasValue;
        public string EditLabel => L.Format("Edit shortcut for {0}", Name);
        public string RemoveLabel => L.Format("Remove shortcut for {0}", Name);

        public void Update(string name, ShortcutKeys? keys, string status)
        {
            Name = name;
            Assignment = keys;
            Status = status;
            Notify("");
        }
    }
}
