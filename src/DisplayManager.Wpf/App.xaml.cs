using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

public partial class App : Application
{
    private readonly string? testDirectory = Environment.GetEnvironmentVariable("DISPLAYMANAGER_TEST_DATA");
    private ApplicationSettingsStore store = null!;
    private readonly DispatcherTimer displayRefresh = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private MainWindow? window;
    private SettingsWindow? settingsWindow;
    private SingleInstance? instance;
    private HwndSource? messages;
    private TrayIcon? tray;
    private GlobalHotkeys? hotkeys;
    private bool exitAfterChange;
    private bool hideAfterChange;
    private bool refreshPending;
    private bool runningShortcut;
    private bool recording;
    private AppTheme appliedTheme;

    internal ApplicationSettings Settings { get; private set; } = ApplicationSettings.Default;
    internal string? SettingsWarning { get; private set; }
    internal string? StartupWarning { get; private set; }
    internal bool IsExiting { get; private set; }
    internal bool CanSetStartup => testDirectory is null && StartupWarning is null;
    internal MainViewModel ViewModel => window!.ViewModel;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        using var identity = WindowsIdentity.GetCurrent();
        string suffix = identity.User!.Value;
        string directory = ManagedRecovery.DefaultDirectory;
        if (testDirectory is not null)
        {
            directory = Path.GetFullPath(testDirectory);
            suffix += "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory.ToUpperInvariant())));
        }
        string messageWindowName = "DisplayManager.Messages." + suffix;
        instance = new SingleInstance(@"Local\DisplayManager.Wpf." + suffix);
        if (!instance.IsPrimary)
        {
            DesktopWindow.GiveActivationPermission(messageWindowName);
            instance.SignalPrimary();
            Shutdown();
            return;
        }

        store = new ApplicationSettingsStore(directory);
        (Settings, SettingsWarning) = store.Read();
        ApplyAppearance();
        ReadStartupState();
        window = new MainWindow(directory, allowDisplayChanges: testDirectory is null);
        MainWindow = window;
        messages = new HwndSource(new HwndSourceParameters(messageWindowName) { WindowStyle = unchecked((int)0x80000000) });
        messages.AddHook(OnMessage);
        hotkeys = new GlobalHotkeys(messages.Handle);
        hotkeys.Register(Settings.Shortcuts);
        tray = new TrayIcon(() => Post(OpenMainWindow), () => Post(OpenSettings), () => Post(RequestExit),
            action => Post(() => InvokeShortcut(action)), QueueDisplayRefresh);
        displayRefresh.Tick += OnRefreshTimer;
        ViewModel.PropertyChanged += OnDisplayStateChanged;
        UpdateTray();

        await ViewModel.RefreshAsync();
        if (IsExiting)
            return;
        if (!Settings.StartInTray || ViewModel.HasPending)
            window.Open();
        instance.Listen(() => Post(OpenMainWindow));
        if (SettingsWarning is not null && !ViewModel.HasPending)
            ViewModel.ReportShortcut("Settings could not be loaded. Open Settings for details.");
    }

    internal void OpenSettings()
    {
        if (IsExiting || window is null)
            return;
        if (window.HasModal || ViewModel.IsChanging)
        {
            OpenMainWindow();
            return;
        }

        if (settingsWindow is null)
        {
            ReadStartupState();
            settingsWindow = new SettingsWindow(this);
            settingsWindow.Closed += (_, _) => settingsWindow = null;
            settingsWindow.Show();
        }
        if (settingsWindow.WindowState == WindowState.Minimized)
            settingsWindow.WindowState = WindowState.Normal;
        settingsWindow.Activate();
    }

    internal void SaveGeneralSettings(ApplicationSettings requested)
    {
        requested.Check();
        bool startupChanged = requested.StartWithWindows != Settings.StartWithWindows;
        string? previous = null;
        if (startupChanged)
        {
            if (!CanSetStartup)
                throw new InvalidOperationException("Windows startup is unavailable.");
            previous = StartupRegistration.Read();
            StartupRegistration.Write(requested.StartWithWindows ? StartupRegistration.CurrentCommand() : null);
        }
        try
        {
            store.Save(requested);
        }
        catch (Exception error) when (startupChanged && IsSettingsError(error))
        {
            try
            {
                StartupRegistration.Write(previous);
            }
            catch (Exception recoveryError) when (IsSettingsError(recoveryError))
            {
                ReadStartupState();
                throw new InvalidOperationException($"Could not save settings or restore the startup entry. {recoveryError.Message}", error);
            }
            throw;
        }

        Settings = requested;
        SettingsWarning = null;
        if (startupChanged)
            StartupWarning = null;
    }

    internal void SaveShortcut(ShortcutAction action, ShortcutKeys? keys)
    {
        var registrations = hotkeys!;
        var old = Settings.Shortcuts.FirstOrDefault(binding => binding.Action.SameAs(action));
        if (old?.Keys == keys && (keys is null || RegistrationError(keys.Value) is null))
            return;

        var bindings = Settings.Shortcuts.Where(binding => !binding.Action.SameAs(action)).ToList();
        var candidate = keys is { } value ? new ShortcutBinding(action, value) : null;
        if (candidate is not null)
            bindings.Add(candidate);
        var requested = Settings with { Shortcuts = bindings.ToArray() };
        requested.Check();

        if (candidate is not null && !registrations.TryAdd(candidate, out string? registrationError))
            throw new InvalidOperationException(registrationError);
        try
        {
            store.Save(requested);
        }
        catch (Exception error) when (IsSettingsError(error))
        {
            if (candidate is not null)
                registrations.Remove(candidate.Keys);
            throw new InvalidOperationException($"Settings could not be saved. {error.Message}", error);
        }
        if (old is not null && old.Keys != keys)
        {
            registrations.Remove(old.Keys);
            registrations.ClearError(old.Keys);
        }
        if (candidate is not null)
            registrations.ClearError(candidate.Keys);
        Settings = requested;
        SettingsWarning = null;
    }

    internal void SaveAppearance(AppTheme theme, AppLanguage language)
    {
        if (Settings.Theme == theme && Settings.Language == language)
            return;
        var requested = Settings with { Theme = theme, Language = language };
        store.Save(requested);
        Settings = requested;
        SettingsWarning = null;
        ApplyAppearance();
        window?.ViewModel.RefreshLanguage();
        UpdateTray();
    }

    private void ApplyAppearance()
    {
        if (appliedTheme != Settings.Theme)
        {
            string palette = Settings.Theme == AppTheme.Light ? "Light" : "Dark";
            Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"Themes/{palette}.xaml", UriKind.Relative) };
            appliedTheme = Settings.Theme;
        }
        L.SetLanguage(Settings.Language);
        foreach (Window openWindow in Windows)
            openWindow.Language = L.MarkupLanguage;
    }

    internal string? RegistrationError(ShortcutKeys keys) => hotkeys?.Errors.GetValueOrDefault(keys);

    internal void SetRecording(bool value) => recording = value;

    internal static bool IsSettingsError(Exception error) => DisplayManagement.IsOperationError(error) || error is SecurityException;

    internal void CloseMainWindow()
    {
        if (IsExiting)
            return;
        if (!Settings.CloseToTray)
        {
            RequestExit();
            return;
        }
        if (ViewModel.IsChanging)
        {
            hideAfterChange = true;
            window!.RequestRollback();
        }
        else
            window!.Hide();
    }

    internal void ChangeFinished()
    {
        if (ViewModel.IsChanging)
            return;
        if (exitAfterChange)
            RequestExit();
        else if (hideAfterChange)
        {
            hideAfterChange = false;
            window!.Hide();
        }
    }

    private void OpenMainWindow()
    {
        if (IsExiting || window is null)
            return;
        bool reopening = !window.IsVisible || window.WindowState == WindowState.Minimized;
        window.Open();
        if (reopening)
            QueueDisplayRefresh();
    }

    private void RequestExit()
    {
        if (IsExiting)
            return;
        if (ViewModel.IsChanging)
        {
            exitAfterChange = true;
            window!.RequestRollback();
            return;
        }
        IsExiting = true;
        Shutdown();
    }

    private async void InvokeShortcut(ShortcutAction action)
    {
        if (IsExiting || recording || window is null || ViewModel.IsChanging)
            return;
        if (action.Kind == ShortcutKind.OpenWindow)
        {
            OpenMainWindow();
            return;
        }
        if (runningShortcut || window.HasModal || !ViewModel.CanRefresh)
            return;

        runningShortcut = true;
        UpdateTray();
        try
        {
            await ViewModel.RefreshAsync();
            if (IsExiting || window.HasModal || recording)
                return;
            var resolved = ViewModel.Resolve(action);
            string? blocked = ViewModel.HasPending ? "Open DisplayManager to recover the saved layout." : resolved.BlockReason;
            if (blocked is not null)
            {
                ViewModel.ReportShortcut(blocked);
                if (!window.IsVisible || window.WindowState == WindowState.Minimized)
                    tray?.ShowStatus(L.Diagnostic(blocked)!);
                return;
            }

            await window.ChangeAsync(false, resolved.Profile, resolved.Display);
            if (!IsExiting && (!window.IsVisible || window.WindowState == WindowState.Minimized) &&
                ViewModel.Status.Tone is "Warning" or "Error")
                tray?.ShowStatus(ViewModel.Status.Message);
        }
        finally
        {
            runningShortcut = false;
            if (!IsExiting)
                UpdateTray();
        }
    }

    private void ReadStartupState()
    {
        if (testDirectory is not null)
            return;
        try
        {
            Settings = Settings with { StartWithWindows = StartupRegistration.Read() is not null };
            StartupWarning = null;
        }
        catch (Exception error) when (IsSettingsError(error))
        {
            StartupWarning = $"Windows startup could not be checked. {error.Message}";
        }
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int Hotkey = 0x0312, DisplayChange = 0x007E, DeviceChange = 0x0219, SettingChange = 0x001A;
        const int DeviceNodesChanged = 0x0007;
        if (message == Hotkey && hotkeys?.Resolve((int)wParam, lParam) is { } action)
        {
            handled = true;
            if (!ViewModel.IsChanging && !recording)
                Post(() => InvokeShortcut(action));
        }
        else if (message == DisplayChange || message == SettingChange || (message == DeviceChange && wParam == DeviceNodesChanged))
            QueueDisplayRefresh();
        return 0;
    }

    private void QueueDisplayRefresh()
    {
        refreshPending = true;
        displayRefresh.Stop();
        displayRefresh.Start();
    }

    private async void OnRefreshTimer(object? sender, EventArgs e)
    {
        displayRefresh.Stop();
        if (IsExiting || !ViewModel.CanRefresh || !refreshPending)
            return;
        refreshPending = false;
        await ViewModel.RefreshAsync();
    }

    private void OnDisplayStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Profiles) or nameof(MainViewModel.HasProfileError) or
            nameof(MainViewModel.CanRefresh) or nameof(MainViewModel.ConnectedCount))
            UpdateTray();
        if (e.PropertyName == nameof(MainViewModel.CanRefresh) && ViewModel.CanRefresh)
        {
            if (refreshPending && !displayRefresh.IsEnabled)
                displayRefresh.Start();
            settingsWindow?.RefreshActions();
        }
    }

    private void UpdateTray() => tray?.Update(ViewModel.Profiles,
        ViewModel.CanRefresh && !runningShortcut && !ViewModel.HasPending, ViewModel.ShowRecovery, ViewModel.HasProfileError,
        ViewModel.TrayCounts);

    private void Post(Action action) => Dispatcher.BeginInvoke(action);

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        window?.RequestRollback();
        IsExiting = true;
        base.OnSessionEnding(e);
        if (e.Cancel)
            IsExiting = false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        IsExiting = true;
        displayRefresh.Stop();
        hotkeys?.Dispose();
        tray?.Dispose();
        messages?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}
