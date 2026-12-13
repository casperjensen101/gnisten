using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Gnisten;

/// <summary>Things a keyboard shortcut can do from anywhere in Windows.</summary>
public enum HotkeyAction { ToggleIsland, PlayPause, NextSong, PreviousSong, PickColour, OpenNotes, OpenClipboard, ShowHide }

/// <summary>A key with modifiers, such as Win + Alt + I.</summary>
public readonly record struct Shortcut(ModifierKeys Modifiers, Key Key)
{
    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(KeyName(Key));
        return string.Join(" + ", parts);
    }

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (key - Key.NumPad0),
        Key.Left => "←", Key.Right => "→", Key.Up => "↑", Key.Down => "↓",
        Key.Space => "Space", Key.Return => "Enter", Key.Back => "Backspace",
        Key.OemComma => ",", Key.OemPeriod => ".", Key.OemMinus => "-", Key.OemPlus => "+",
        Key.PageUp => "Page Up", Key.PageDown => "Page Down",
        _ => key.ToString(),
    };

    /// <summary>Stored as "Alt, Windows|I".</summary>
    public string Save() => $"{Modifiers}|{Key}";

    public static Shortcut? Load(string? text)
    {
        var parts = text?.Split('|');
        if (parts is not { Length: 2 } || !Enum.TryParse(parts[0], out ModifierKeys mods) || !Enum.TryParse(parts[1], out Key key)) return null;
        return new Shortcut(mods, key);
    }
}

/// <summary>
/// Registers the shortcuts with Windows (RegisterHotKey), so they work whichever app is in front.
/// Windows sends WM_HOTKEY to the island's window; a combination another app already owns can't be
/// registered and is listed in <see cref="Failed"/>, so the settings can say it's in use.
/// </summary>
public static class Hotkeys
{
    public const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    public static readonly HotkeyAction[] All = Enum.GetValues<HotkeyAction>();

    public static string Label(HotkeyAction action) => action switch
    {
        HotkeyAction.ToggleIsland => "Open or close the island",
        HotkeyAction.PlayPause => "Play / pause",
        HotkeyAction.NextSong => "Next song",
        HotkeyAction.PreviousSong => "Previous song",
        HotkeyAction.PickColour => "Pick a colour",
        HotkeyAction.OpenNotes => "Open Notes",
        HotkeyAction.OpenClipboard => "Open Clipboard",
        HotkeyAction.ShowHide => "Hide or show the island",
        _ => action.ToString(),
    };

    private const ModifierKeys WinAlt = ModifierKeys.Windows | ModifierKeys.Alt;

    /// <summary>Win + Alt combinations: Ctrl + Alt is AltGr on many keyboards (typing @, €, { }).
    /// Win + Alt + P, arrows and M belong to Windows already.</summary>
    public static Shortcut? Default(HotkeyAction action) => action switch
    {
        HotkeyAction.ToggleIsland => new Shortcut(WinAlt, Key.I),
        HotkeyAction.PlayPause => new Shortcut(WinAlt, Key.Space),
        HotkeyAction.NextSong => new Shortcut(WinAlt, Key.OemPeriod),  // the > key
        HotkeyAction.PreviousSong => new Shortcut(WinAlt, Key.OemComma), // the < key
        HotkeyAction.PickColour => new Shortcut(WinAlt, Key.C),
        HotkeyAction.OpenNotes => new Shortcut(WinAlt, Key.N),
        HotkeyAction.OpenClipboard => new Shortcut(WinAlt, Key.V),
        _ => null,
    };

    /// <summary>Shortcuts that couldn't be registered (another app has them).</summary>
    public static readonly HashSet<HotkeyAction> Failed = [];

    /// <summary>Raised after registering, so the settings can show which ones failed.</summary>
    public static event Action? StatusChanged;

    private static IntPtr _hwnd;
    private static bool _paused;

    public static void Attach(IntPtr hwnd)
    {
        _hwnd = hwnd;
        Register();
    }

    /// <summary>Off while a new shortcut is being typed in the settings, so the keys reach the settings
    /// instead of running the current shortcut.</summary>
    public static bool Paused
    {
        get => _paused;
        set { if (_paused == value) return; _paused = value; Register(); }
    }

    public static void Register()
    {
        if (_hwnd == IntPtr.Zero) return;
        foreach (var action in All) UnregisterHotKey(_hwnd, Id(action));
        Failed.Clear();
        if (!_paused)
        {
            foreach (var action in All)
            {
                if (Settings.GetHotkey(action) is not Shortcut shortcut) continue;
                uint vk = (uint)KeyInterop.VirtualKeyFromKey(shortcut.Key);
                if (!RegisterHotKey(_hwnd, Id(action), (uint)shortcut.Modifiers | MOD_NOREPEAT, vk)) Failed.Add(action);
            }
        }
        StatusChanged?.Invoke();
    }

    public static HotkeyAction? FromId(int id) => id >= 1 && id <= All.Length ? All[id - 1] : null;
    private static int Id(HotkeyAction action) => Array.IndexOf(All, action) + 1;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
