using System.Windows;
using System.Windows.Input;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

public partial class ShortcutDialog : Window
{
    private readonly Func<ShortcutKeys, string?> checkConflict;
    private bool recording;

    internal ShortcutDialog(Window owner, string name, ShortcutKeys? keys, Func<ShortcutKeys, string?> checkConflict)
    {
        this.checkConflict = checkConflict;
        InitializeComponent();
        Language = L.MarkupLanguage;
        Owner = owner;
        ActionName.Text = name;
        Combination.Text = keys is { } shortcut ? Format(shortcut) : "";
        SetRecording(false);
        Loaded += (_, _) =>
        {
            Combination.Focus();
            Combination.SelectAll();
        };
    }

    internal ShortcutKeys? Assignment { get; private set; }

    private void OnRecord(object sender, RoutedEventArgs e)
    {
        SetRecording(!recording);
        Combination.Focus();
        Combination.SelectAll();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!recording)
            return;

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            SetRecording(false);
            return;
        }
        if (e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var keys = new ShortcutKeys((ShortcutModifiers)Keyboard.Modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
        if (!Validate(keys))
            return;
        Combination.Text = Format(keys);
        SetRecording(false);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!TryParse(Combination.Text, out var keys))
        {
            ShowError("Enter a combination such as Ctrl+Alt+F9.");
            return;
        }
        if (!Validate(keys))
            return;
        Assignment = keys;
        DialogResult = true;
    }

    private void SetRecording(bool value)
    {
        recording = value;
        Recorder.Content = L.Get(value ? "Cancel recording" : "Record");
        Hint.Text = L.Get(value ? "Press a shortcut. Esc cancels." : "Type a combination or select Record.");
        Error.Visibility = Visibility.Collapsed;
    }

    private bool Validate(ShortcutKeys keys)
    {
        if ((keys.Error ?? checkConflict(keys)) is not { } error)
            return true;
        ShowError(error);
        return false;
    }

    private void ShowError(string key)
    {
        Error.Text = L.Get(key);
        Error.Visibility = Visibility.Visible;
    }

    internal static string Format(ShortcutKeys keys)
    {
        var parts = new List<string>();
        if ((keys.Modifiers & ShortcutModifiers.Control) != 0) parts.Add("Ctrl");
        if ((keys.Modifiers & ShortcutModifiers.Alt) != 0) parts.Add("Alt");
        if ((keys.Modifiers & ShortcutModifiers.Shift) != 0) parts.Add("Shift");
        if (keys.VirtualKey is >= 0x30 and <= 0x39)
            parts.Add(((char)keys.VirtualKey).ToString());
        else
            parts.Add(KeyInterop.KeyFromVirtualKey((int)keys.VirtualKey).ToString());
        return string.Join("+", parts);
    }

    private static bool TryParse(string text, out ShortcutKeys keys)
    {
        keys = default;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        ShortcutModifiers modifiers = 0;
        foreach (string part in parts[..^1])
        {
            ShortcutModifiers modifier = part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => ShortcutModifiers.Control,
                "ALT" => ShortcutModifiers.Alt,
                "SHIFT" => ShortcutModifiers.Shift,
                "WIN" or "WINDOWS" => ShortcutModifiers.Windows,
                _ => 0
            };
            if (modifier == 0 || (modifiers & modifier) != 0)
                return false;
            modifiers |= modifier;
        }

        string name = parts[^1];
        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0]))
        {
            keys = new(modifiers, char.ToUpperInvariant(name[0]));
            return true;
        }
        if (name.Length > 0 && char.IsAsciiLetter(name[0]) && Enum.TryParse(name, ignoreCase: true, out Key key))
        {
            keys = new(modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
            return true;
        }
        return false;
    }
}
