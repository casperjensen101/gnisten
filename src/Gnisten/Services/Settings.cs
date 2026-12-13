using Microsoft.Win32;

namespace Gnisten;

public enum PillSize { Small, Medium, Large }

/// <summary>Where along the top of the screen the island sits.</summary>
public enum PillPosition { Left, Middle, Right }

/// <summary>Floating: a small gap below the top of the screen. Attached: flush with the top edge, like a notch.</summary>
public enum PillDock { Floating, Attached }

/// <summary>Which screen the island is on: always the main one, or whichever the mouse is on.</summary>
public enum ScreenMode { Main, FollowMouse }

/// <summary>What the pill shows on the left while music plays.</summary>
public enum PillMusic { Visualizer, Cover }
public enum VisualizerStyle { Bars, Wave, Dots }
public enum PulseStrength { Subtle, Medium, Strong }

/// <summary>Extra info on the right of the pill while no timer runs.</summary>
public enum PillExtra { Off, Date, Cpu, Memory, Network, Battery, Volume }

/// <summary>When the pill shrinks to a line: never, over a maximised window, or over any window under it.</summary>
public enum ShrinkMode { Off, Maximized, AnyWindow }

/// <summary>How song progress shows in the collapsed pill.</summary>
public enum PillProgressStyle { Off, Line, Fill }

/// <summary>User preferences, kept per user in the registry (HKCU\Software\Gnisten).</summary>
internal static class Settings
{
    private const string KeyPath = @"Software\Gnisten";

    /// <summary>Raised after any setting changes, so the island can apply it straight away.</summary>
    public static event Action? Changed;

    public static PillSize PillSize
    {
        get => Enum.TryParse(Read("PillSize"), out PillSize size) ? size : PillSize.Medium;
        set => Write("PillSize", value.ToString());
    }

    /// <summary>Scrolling over the collapsed pill changes the system volume.</summary>
    public static bool ScrollForVolume
    {
        get => Read("ScrollForVolume") != "0";
        set => Write("ScrollForVolume", value ? "1" : "0");
    }

    /// <summary>The pill briefly shows the cover and title when the song changes.</summary>
    /// <summary>The song's title beside the visualizer while music plays.</summary>
    public static bool SongName
    {
        get => Read("SongName") == "1";
        set => Write("SongName", value ? "1" : "0");
    }

    /// <summary>The time in the collapsed pill.</summary>
    public static bool ShowClock
    {
        get => Read("ShowClock") != "0";
        set => Write("ShowClock", value ? "1" : "0");
    }

    public static bool SongPopup
    {
        get => Read("SongPopup") != "0";
        set => Write("SongPopup", value ? "1" : "0");
    }

    /// <summary>When the pill shrinks to a thin line so what's underneath (like browser tabs) stays clickable.</summary>
    public static ShrinkMode ShrinkOver
    {
        get => Enum.TryParse(Read("ShrinkOver"), out ShrinkMode mode) ? mode
            : Read("ShrinkWhenMaximized") == "0" ? ShrinkMode.Off // from when this was an on/off switch
            : ShrinkMode.AnyWindow;
        set => Write("ShrinkOver", value.ToString());
    }

    public static PillExtra PillExtra
    {
        get => Enum.TryParse(Read("PillExtra"), out PillExtra extra) ? extra : PillExtra.Off;
        set => Write("PillExtra", value.ToString());
    }

    public static string Label(PillExtra extra) => extra switch
    {
        PillExtra.Off => "Nothing",
        PillExtra.Date => "Date",
        PillExtra.Cpu => "CPU",
        PillExtra.Memory => "Memory",
        PillExtra.Network => "Download speed",
        PillExtra.Battery => "Battery",
        PillExtra.Volume => "Volume",
        _ => extra.ToString(),
    };

    /// <summary>How the visualizer in the pill looks: bars (default), a wave, or dots.</summary>
    public static VisualizerStyle Visualizer
    {
        get => Enum.TryParse(Read("Visualizer"), out VisualizerStyle style) ? style : VisualizerStyle.Bars;
        set => Write("Visualizer", value.ToString());
    }

    /// <summary>The pill's cover turns like a record while music plays (off by default).</summary>
    public static bool SpinningCover
    {
        get => Read("SpinningCover") == "1";
        set => Write("SpinningCover", value ? "1" : "0");
    }

    public static PillMusic PillMusic
    {
        get => Enum.TryParse(Read("PillMusic"), out PillMusic music) ? music : PillMusic.Visualizer;
        set => Write("PillMusic", value.ToString());
    }

    public static ScreenMode Screen
    {
        get => Enum.TryParse(Read("Screen"), out ScreenMode screen) ? screen : ScreenMode.Main;
        set => Write("Screen", value.ToString());
    }

    /// <summary>A keyboard shortcut, or null for none. Not set yet: the default (see Hotkeys.Default).</summary>
    public static Shortcut? GetHotkey(HotkeyAction action)
    {
        string? stored = Read("Hotkey" + action);
        return stored == null ? Hotkeys.Default(action) : Shortcut.Load(stored);
    }

    public static void SetHotkey(HotkeyAction action, Shortcut? shortcut) =>
        Write("Hotkey" + action, shortcut?.Save() ?? ""); // "" = none, unlike missing = default

    public static PillDock Dock
    {
        get => Enum.TryParse(Read("Dock"), out PillDock dock) ? dock : PillDock.Floating;
        set => Write("Dock", value.ToString());
    }

    public static PillPosition Position
    {
        get => Enum.TryParse(Read("Position"), out PillPosition position) ? position : PillPosition.Middle;
        set => Write("Position", value.ToString());
    }

    /// <summary>A soft glow in the cover's colour around the pill while music plays.</summary>
    public static bool Glow
    {
        get => Read("Glow") != "0";
        set => Write("Glow", value ? "1" : "0");
    }

    /// <summary>The glow gets brighter and a little wider on the beat (off by default).</summary>
    /// <summary>How strongly the glow reacts to the beat (medium by default).</summary>
    public static PulseStrength GlowPulseStrength
    {
        get => Enum.TryParse(Read("GlowPulseStrength"), out PulseStrength strength) ? strength : PulseStrength.Medium;
        set => Write("GlowPulseStrength", value.ToString());
    }

    public static bool GlowPulse
    {
        get => Read("GlowPulse") == "1";
        set => Write("GlowPulse", value ? "1" : "0");
    }

    /// <summary>The island gives a small springy bounce when the song changes (on by default).</summary>
    public static bool SongBounce
    {
        get => Read("SongBounce") != "0";
        set => Write("SongBounce", value ? "1" : "0");
    }

    /// <summary>The cover's colour, darkened, behind the island instead of black (off by default).</summary>
    public static bool CoverBackground
    {
        get => Read("CoverBackground") == "1";
        set => Write("CoverBackground", value ? "1" : "0");
    }

    /// <summary>Song progress in the pill: off, a thin line along the bottom edge, or a faint fill behind everything.</summary>
    public static PillProgressStyle PillProgress
    {
        get => Read("PillProgress") switch
        {
            "0" => PillProgressStyle.Off,  // from when this was an on/off switch
            "1" => PillProgressStyle.Line,
            var s => Enum.TryParse(s, out PillProgressStyle style) ? style : PillProgressStyle.Fill,
        };
        set => Write("PillProgress", value.ToString());
    }

    /// <summary>The action for a swipe on the pill in this direction.</summary>
    public static SwipeAction GetSwipe(SwipeDirection direction) =>
        Enum.TryParse(Read("Swipe" + direction), out SwipeAction action) ? action : Swipes.Default(direction);

    public static void SetSwipe(SwipeDirection direction, SwipeAction action) => Write("Swipe" + direction, action.ToString());

    /// <summary>Widget titles in toolbar order. Widgets missing from the list are added at the end.</summary>
    /// <summary>Widgets saved under an older name: the Colours widget is now Colors.</summary>
    private static string Renamed(string widget) => widget == "Colours" ? "Colors" : widget;

    public static List<string> WidgetOrder
    {
        get => (Read("WidgetOrder") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(Renamed).ToList();
        set => Write("WidgetOrder", string.Join('|', value));
    }

    /// <summary>Widget titles the user turned off.</summary>
    public static HashSet<string> HiddenWidgets
    {
        get => (Read("HiddenWidgets") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(Renamed).ToHashSet();
        set => Write("HiddenWidgets", string.Join('|', value));
    }

    // Start with Windows lives in the standard Run key, so Windows' Startup apps page agrees with it.
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Gnisten";

    public static bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) != null;
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
                if (value) key.SetValue(RunValueName, $"\"{Environment.ProcessPath}\"");
                else key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
            catch
            {
            }
            Changed?.Invoke();
        }
    }

    private static string? Read(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            return key?.GetValue(name) as string;
        }
        catch
        {
            return null;
        }
    }

    private static void Write(string name, string value)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            key.SetValue(name, value);
        }
        catch
        {
            // Not fatal: the choice just won't be remembered.
        }
        Changed?.Invoke();
    }
}
