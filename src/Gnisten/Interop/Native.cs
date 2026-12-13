using System.Runtime.InteropServices;

namespace Gnisten;

/// <summary>Win32 calls for placing the island and keeping it out of the way of the app you're using.</summary>
internal static class Native
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);

    public const int SM_CXSCREEN = 0;
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOACTIVATE = 0x0010;
    public const int WM_MOUSEACTIVATE = 0x0021;
    public const int MA_NOACTIVATE = 3;

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080;   // no taskbar button, not in Alt+Tab
    private const long WS_EX_NOACTIVATE = 0x08000000;   // clicking it never steals focus

    public static void MakeToolWindow(IntPtr hwnd)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
    }

    /// <summary>Turns "never take focus" on or off (off only while typing into the island).</summary>
    public static void SetNoActivate(IntPtr hwnd, bool noActivate)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex = noActivate ? ex | WS_EX_NOACTIVATE : ex & ~WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    private const long WS_EX_TRANSPARENT = 0x00000020; // all mouse input passes through to what's below

    /// <summary>Makes the whole window ignore the mouse (or not).</summary>
    [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    public const int WM_CLIPBOARDUPDATE = 0x031D;

    public static void SetClickThrough(IntPtr hwnd, bool clickThrough)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex = clickThrough ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    /// <summary>The left or right mouse button is held down right now (also during a drag from another app).</summary>
    public static bool MouseButtonDown => (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;

    /// <summary>The mouse position in screen pixels.</summary>
    public static System.Windows.Point CursorPosition()
    {
        GetCursorPos(out var p);
        return new System.Windows.Point(p.X, p.Y);
    }

    // ---- Fullscreen detection ----

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    public static IntPtr ForegroundWindow() => GetForegroundWindow();
    public static void BringToFront(IntPtr hwnd) => SetForegroundWindow(hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);

    private const uint MONITOR_DEFAULTTONULL = 0, MONITOR_DEFAULTTOPRIMARY = 1, MONITOR_DEFAULTTONEAREST = 2;

    // ---- Screens (for following the mouse to another monitor) ----

    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    public static IntPtr PrimaryMonitor() => MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY);

    /// <summary>The n-th screen (0 = first), in Windows' order; zero if there's no such screen.</summary>
    public static IntPtr MonitorByIndex(int index)
    {
        var all = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) => { all.Add(m); return true; }, IntPtr.Zero);
        return index >= 0 && index < all.Count ? all[index] : IntPtr.Zero;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    public static IntPtr MonitorAtCursor()
    {
        GetCursorPos(out var p);
        return MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
    }

    /// <summary>A screen's area in pixels, or null if it's gone (unplugged).</summary>
    public static System.Windows.Int32Rect? MonitorBounds(IntPtr monitor)
    {
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return null;
        var r = info.Monitor;
        return new System.Windows.Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>A screen's scale (1 = 100 %, 1.5 = 150 %).</summary>
    public static double MonitorScale(IntPtr monitor) =>
        GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;

    private const int GWL_STYLE = -16;
    private const long WS_CAPTION = 0x00C00000;

    /// <summary>
    /// True when the active window fills the whole primary monitor (where the island lives):
    /// fullscreen video, games, presentations. The desktop and maximized windows don't count.
    /// </summary>
    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr parent);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    private const uint GW_HWNDNEXT = 2;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;

    /// <summary>
    /// Whether a real app window sits under the given screen area (pixels). Walks the top-level windows
    /// front to back and stops at the desktop. Skips our own window, hidden, minimised and cloaked
    /// windows (e.g. apps on other virtual desktops), and click-through overlays.
    /// </summary>
    public static bool IsWindowUnder(IntPtr self, int left, int top, int right, int bottom)
    {
        var cls = new System.Text.StringBuilder(64);
        for (IntPtr w = GetTopWindow(IntPtr.Zero); w != IntPtr.Zero; w = GetWindow(w, GW_HWNDNEXT))
        {
            if (w == self || !IsWindowVisible(w) || IsIconic(w)) continue;
            if (DwmGetWindowAttribute(w, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            if ((GetWindowLongPtr(w, GWL_EXSTYLE).ToInt64() & WS_EX_TRANSPARENT) != 0) continue;

            cls.Clear();
            GetClassName(w, cls, cls.Capacity);
            string name = cls.ToString();
            if (name is "Progman" or "WorkerW") return false; // reached the desktop: nothing above it was under us
            if (name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") continue;

            // The visible frame, without the invisible resize borders GetWindowRect includes.
            if (DwmGetWindowAttribute(w, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) != 0
                && !GetWindowRect(w, out r)) continue;
            if (r.Right - r.Left <= 1 || r.Bottom - r.Top <= 1) continue;

            if (r.Left < right && r.Right > left && r.Top < bottom && r.Bottom > top) return true;
        }
        return false;
    }

    /// <summary>Whether the window in front is maximised on the primary screen (not the desktop or taskbar).</summary>
    /// <summary>A maximised app is in front on the island's screen.</summary>
    public static bool IsMaximizedAppOnOwnScreen(IntPtr self)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == self || !IsZoomed(fg)) return false;

        var cls = new System.Text.StringBuilder(64);
        GetClassName(fg, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;

        IntPtr monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONULL);
        return monitor != IntPtr.Zero && monitor == MonitorFromWindow(self, MONITOR_DEFAULTTONEAREST);
    }

    /// <summary>A fullscreen app (video, game, presentation) is in front on the island's screen.</summary>
    public static bool IsFullscreenAppOnOwnScreen(IntPtr self)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == self) return false;

        var cls = new System.Text.StringBuilder(64);
        GetClassName(fg, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false; // desktop / taskbar

        IntPtr monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONULL);
        if (monitor == IntPtr.Zero || monitor != MonitorFromWindow(self, MONITOR_DEFAULTTONEAREST)) return false;

        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info) || !GetWindowRect(fg, out var r)) return false;

        bool coversMonitor = r.Left <= info.Monitor.Left && r.Top <= info.Monitor.Top
                          && r.Right >= info.Monitor.Right && r.Bottom >= info.Monitor.Bottom;
        if (!coversMonitor) return false;

        // With an auto-hiding taskbar a normal maximized window also covers the monitor; it still has a title bar.
        bool hasCaption = (GetWindowLongPtr(fg, GWL_STYLE).ToInt64() & WS_CAPTION) == WS_CAPTION;
        return !(IsZoomed(fg) && hasCaption);
    }
}
