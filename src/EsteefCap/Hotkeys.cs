using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace EsteefCap;

/// <summary>
/// Global hotkeys through RegisterHotKey: the standard Windows API, no keyboard hook, nothing for
/// anticheat to object to. MOD_NOREPEAT means holding a key does not count as several taps.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    const int WM_HOTKEY = 0x0312;
    const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

    readonly HwndSource _src;
    readonly Dictionary<int, Action> _actions = new();
    int _nextId = 1;

    public HotkeyManager()
    {
        _src = new HwndSource(new HwndSourceParameters("EsteefCapHotkeys") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) });
        _src.AddHook(WndProc);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WM_HOTKEY && _actions.TryGetValue(w.ToInt32(), out var a)) { handled = true; a(); }
        return IntPtr.Zero;
    }

    /// <summary>Returns an error message, or null when the key is registered.</summary>
    public string? Register(string combo, Action action)
    {
        if (!TryParse(combo, out uint mods, out uint vk)) return $"\"{combo}\" is not a key";
        int id = _nextId++;
        if (!RegisterHotKey(_src.Handle, id, mods | MOD_NOREPEAT, vk))
            return $"{combo} is already used by another app";
        _actions[id] = action;
        return null;
    }

    public void Clear()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(_src.Handle, id);
        _actions.Clear();
    }

    public void Dispose() { Clear(); _src.Dispose(); }

    public static bool TryParse(string combo, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        if (string.IsNullOrWhiteSpace(combo)) return false;
        var parts = combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var p in parts.Take(parts.Length - 1))
        {
            switch (p.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= MOD_CONTROL; break;
                case "alt": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case "win": mods |= MOD_WIN; break;
                default: return false;
            }
        }
        if (!Enum.TryParse(parts[^1], true, out Key key) || key == Key.None) return false;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return vk != 0;
    }

    /// <summary>Text for a key press in the settings window, e.g. "Ctrl+Shift+F9". Null while only modifiers are down.</summary>
    public static string? Describe(Key key, ModifierKeys mods)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
            return null;
        var s = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) s.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) s.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) s.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) s.Add("Win");
        s.Add(key.ToString());
        return string.Join("+", s);
    }
}
