using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DisplayManager.Core;

internal sealed class GlobalHotkeys(nint window) : IDisposable
{
    private const uint NoRepeat = 0x4000;
    private const int AlreadyRegistered = 1409;
    private readonly Dictionary<int, ShortcutBinding> registered = [];
    private readonly Dictionary<ShortcutKeys, string> errors = [];
    private int nextId;

    public IReadOnlyDictionary<ShortcutKeys, string> Errors => errors;

    public void Register(IEnumerable<ShortcutBinding> bindings)
    {
        Clear();
        foreach (var binding in bindings)
            if (!TryAdd(binding, out string? error))
                errors[binding.Keys] = error!;
    }

    public bool TryAdd(ShortcutBinding binding, out string? error)
    {
        var keys = binding.Keys;
        if (registered.Count == 0xBFFF)
        {
            error = "The shortcut list is invalid.";
            return false;
        }
        do { nextId = nextId % 0xBFFF + 1; }
        while (registered.ContainsKey(nextId));
        if (!RegisterHotKey(window, nextId, (uint)keys.Modifiers | NoRepeat, keys.VirtualKey))
        {
            int code = Marshal.GetLastWin32Error();
            error = code == AlreadyRegistered ? $"Conflict: shortcut is already in use by Windows or another app. (Win32 {code})"
                : $"Registration failed. Win32 {code}: {new Win32Exception(code).Message}";
            return false;
        }
        registered.Add(nextId, binding);
        error = null;
        return true;
    }

    public void Remove(ShortcutKeys keys)
    {
        int id = registered.FirstOrDefault(entry => entry.Value.Keys == keys).Key;
        if (id != 0)
        {
            UnregisterHotKey(window, id);
            registered.Remove(id);
        }
    }

    public void ClearError(ShortcutKeys keys) => errors.Remove(keys);

    public ShortcutAction? Resolve(int id, nint payload)
    {
        uint packed = unchecked((uint)payload);
        return registered.TryGetValue(id, out var binding) &&
            (packed & 0xF) == (uint)binding.Keys.Modifiers && (packed >> 16) == binding.Keys.VirtualKey
            ? binding.Action : null;
    }

    public void Clear()
    {
        foreach (int id in registered.Keys)
            UnregisterHotKey(window, id);
        registered.Clear();
        errors.Clear();
    }

    public void Dispose() => Clear();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
