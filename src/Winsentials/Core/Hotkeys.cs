using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Winsentials.Native;

namespace Winsentials.Core;

[Flags]
internal enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x1,   // MOD_ALT
    Ctrl = 0x2,  // MOD_CONTROL
    Shift = 0x4, // MOD_SHIFT
    Win = 0x8,   // MOD_WIN
}

/// <summary>Key names for the subset of virtual keys usable in a global shortcut.</summary>
internal static class VirtualKeys
{
    private static readonly Dictionary<int, string> Names = new();
    private static readonly Dictionary<string, int> Codes = new(StringComparer.OrdinalIgnoreCase);

    static VirtualKeys()
    {
        for (int c = 'A'; c <= 'Z'; c++) Add(c, ((char)c).ToString());
        for (int c = '0'; c <= '9'; c++) Add(c, ((char)c).ToString());
        for (int i = 1; i <= 24; i++) Add(0x6F + i, "F" + i);
        for (int i = 0; i <= 9; i++) Add(0x60 + i, "Num" + i);

        Add(0x08, "Backspace"); Add(0x09, "Tab"); Add(0x0D, "Enter"); Add(0x13, "Pause");
        Add(0x1B, "Esc"); Add(0x20, "Space"); Add(0x21, "PageUp"); Add(0x22, "PageDown");
        Add(0x23, "End"); Add(0x24, "Home"); Add(0x25, "Left"); Add(0x26, "Up");
        Add(0x27, "Right"); Add(0x28, "Down"); Add(0x2C, "PrintScreen"); Add(0x2D, "Insert");
        Add(0x2E, "Delete");
        Add(0xBA, ";"); Add(0xBB, "="); Add(0xBC, ","); Add(0xBD, "-"); Add(0xBE, ".");
        Add(0xBF, "/"); Add(0xC0, "`"); Add(0xDB, "["); Add(0xDC, "\\"); Add(0xDD, "]"); Add(0xDE, "'");

        Codes["Escape"] = 0x1B;
        Codes["Return"] = 0x0D;
        Codes["Del"] = 0x2E;
        Codes["Ins"] = 0x2D;
        Codes["PgUp"] = 0x21;
        Codes["PgDn"] = 0x22;
    }

    private static void Add(int vk, string name)
    {
        Names[vk] = name;
        Codes[name] = vk;
    }

    public static string? GetName(int vk) => Names.TryGetValue(vk, out string? name) ? name : null;

    public static bool TryParse(string name, out int vk) => Codes.TryGetValue(name, out vk);
}

/// <summary>A global shortcut such as Ctrl+Alt+C. Stored in settings as its text form.</summary>
internal readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
{
    /// <summary>Needs a known key and at least one of Ctrl, Alt or Win (Shift alone would hijack normal typing).</summary>
    public bool IsValid =>
        (Modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0
        && VirtualKeys.GetName(VirtualKey) is not null;

    public override string ToString()
    {
        var sb = new StringBuilder();
        if ((Modifiers & HotkeyModifiers.Ctrl) != 0) sb.Append("Ctrl+");
        if ((Modifiers & HotkeyModifiers.Alt) != 0) sb.Append("Alt+");
        if ((Modifiers & HotkeyModifiers.Shift) != 0) sb.Append("Shift+");
        if ((Modifiers & HotkeyModifiers.Win) != 0) sb.Append("Win+");
        sb.Append(VirtualKeys.GetName(VirtualKey) ?? $"0x{VirtualKey:X2}");
        return sb.ToString();
    }

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string[] parts = text.Split('+', StringSplitOptions.TrimEntries);
        // A "+" key itself would split into empty parts; it is not a supported shortcut key, so reject.
        if (parts.Length < 2) return false;

        var modifiers = HotkeyModifiers.None;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            HotkeyModifiers flag = parts[i].ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyModifiers.Ctrl,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "win" or "windows" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };
            if (flag == HotkeyModifiers.None || (modifiers & flag) != 0) return false;
            modifiers |= flag;
        }

        if (!VirtualKeys.TryParse(parts[^1], out int vk)) return false;
        var candidate = new HotkeyGesture(modifiers, vk);
        if (!candidate.IsValid) return false;

        gesture = candidate;
        return true;
    }
}

internal readonly record struct HotkeyResult(bool Success, string? Error)
{
    public static readonly HotkeyResult Ok = new(true, null);
    public static HotkeyResult Fail(string error) => new(false, error);
}

/// <summary>
/// Owns every RegisterHotKey registration for the process. Registrations are keyed by an owner id (the utility id),
/// conflicts with other winsentials utilities are reported by name, and everything is unregistered on Dispose.
/// WM_HOTKEY arrives on the UI thread through the host window; no polling or extra threads are involved.
/// </summary>
internal sealed class HotkeyManager : IDisposable
{
    private const uint ModNoRepeat = 0x4000;
    private const int ProbeId = 0xBFFF;

    private sealed class Entry
    {
        public int Id;
        public string Owner = "";
        public string OwnerName = "";
        public HotkeyGesture Gesture;
        public Action Callback = null!;
        public bool Registered;
    }

    private readonly nint _hwnd;
    private readonly Dictionary<string, Entry> _byOwner = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Entry> _byId = new();
    private int _nextId = 1;
    private bool _suspended;
    private bool _disposed;

    public HotkeyManager(nint windowHandle) => _hwnd = windowHandle;

    /// <summary>Registers (or replaces) the owner's shortcut. On failure the previous shortcut stays active.</summary>
    public HotkeyResult Register(string owner, string ownerName, HotkeyGesture gesture, Action callback)
    {
        HotkeyResult conflict = CheckInternalConflict(owner, gesture);
        if (!conflict.Success) return conflict;

        _byOwner.TryGetValue(owner, out Entry? previous);
        bool previousWasRegistered = previous is { Registered: true };
        if (previous is not null) UnregisterOs(previous);

        var entry = new Entry { Id = _nextId++, Owner = owner, OwnerName = ownerName, Gesture = gesture, Callback = callback };
        HotkeyResult result = RegisterOs(entry);
        if (!result.Success)
        {
            if (previous is not null && previousWasRegistered && !RegisterOs(previous).Success)
                Log.Warn($"Could not restore the previous shortcut {previous.Gesture} for {owner}");
            return result;
        }

        // While suspended (the user is typing a new shortcut) we only wanted the validation above.
        if (_suspended) UnregisterOs(entry);

        if (previous is not null) _byId.Remove(previous.Id);
        _byOwner[owner] = entry;
        _byId[entry.Id] = entry;
        return HotkeyResult.Ok;
    }

    /// <summary>Checks whether a shortcut could be registered right now without keeping it.</summary>
    public HotkeyResult Probe(string owner, HotkeyGesture gesture)
    {
        HotkeyResult conflict = CheckInternalConflict(owner, gesture);
        if (!conflict.Success) return conflict;

        if (!NativeMethods.RegisterHotKey(_hwnd, ProbeId, (uint)gesture.Modifiers | ModNoRepeat, (uint)gesture.VirtualKey))
            return Describe(gesture, Marshal.GetLastPInvokeError());
        NativeMethods.UnregisterHotKey(_hwnd, ProbeId);
        return HotkeyResult.Ok;
    }

    public void Unregister(string owner)
    {
        if (!_byOwner.Remove(owner, out Entry? entry)) return;
        _byId.Remove(entry.Id);
        UnregisterOs(entry);
    }

    /// <summary>Releases all shortcuts while the user is capturing a new one, so the old combo reaches the text box.</summary>
    public void Suspend()
    {
        if (_suspended) return;
        _suspended = true;
        foreach (Entry entry in _byOwner.Values) UnregisterOs(entry);
    }

    public void Resume()
    {
        if (!_suspended) return;
        _suspended = false;
        foreach (Entry entry in _byOwner.Values)
        {
            HotkeyResult result = RegisterOs(entry);
            if (!result.Success) Log.Warn($"Could not re-register shortcut for {entry.Owner}: {result.Error}");
        }
    }

    /// <summary>Called for WM_HOTKEY. Exceptions never escape into the message loop.</summary>
    public void HandleHotkey(int id)
    {
        if (!_byId.TryGetValue(id, out Entry? entry)) return;
        try
        {
            entry.Callback();
        }
        catch (Exception ex)
        {
            Log.Error($"Shortcut handler for {entry.Owner} failed", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (Entry entry in _byOwner.Values) UnregisterOs(entry);
        _byOwner.Clear();
        _byId.Clear();
    }

    private HotkeyResult CheckInternalConflict(string owner, HotkeyGesture gesture)
    {
        if (!gesture.IsValid) return HotkeyResult.Fail($"{gesture} isn't a valid shortcut. Use Ctrl, Alt or Win together with a key.");
        foreach (Entry other in _byOwner.Values)
        {
            if (other.Owner != owner && other.Gesture == gesture)
                return HotkeyResult.Fail($"{gesture} is already used by {other.OwnerName}.");
        }
        return HotkeyResult.Ok;
    }

    private HotkeyResult RegisterOs(Entry entry)
    {
        bool ok = NativeMethods.RegisterHotKey(_hwnd, entry.Id, (uint)entry.Gesture.Modifiers | ModNoRepeat, (uint)entry.Gesture.VirtualKey);
        if (ok)
        {
            entry.Registered = true;
            return HotkeyResult.Ok;
        }
        return Describe(entry.Gesture, Marshal.GetLastPInvokeError());
    }

    private void UnregisterOs(Entry entry)
    {
        if (!entry.Registered) return;
        if (!NativeMethods.UnregisterHotKey(_hwnd, entry.Id))
            Log.Warn($"UnregisterHotKey failed for {entry.Gesture} (error {Marshal.GetLastPInvokeError()})");
        entry.Registered = false;
    }

    private static HotkeyResult Describe(HotkeyGesture gesture, int error) =>
        error == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
            ? HotkeyResult.Fail($"{gesture} is already in use by another application or reserved by Windows.")
            : HotkeyResult.Fail($"Windows could not register {gesture} (error {error}).");
}
