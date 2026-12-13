using System.IO;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Gnisten;

public partial class App : Application
{

    private Mutex? _singleInstance;
    private Forms.NotifyIcon? _tray;
    private IslandWindow? _island;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstance = new Mutex(true, @"Local\Gnisten.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        Migration.FromOldName(); // settings and files from when the app was called WinFloatBar
        base.OnStartup(e);
        Theme.Apply(Resources);
        Notifications.Register();

        // Developer options: --pin-open, --widget <title>, --test-timer <seconds>, --test-volume, --test-popup, --test-copied, --test-drop, --test-screen <n>, --snapshot <folder>, --settings
        string? ArgValue(string name)
        {
            int i = Array.IndexOf(e.Args, name);
            return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null;
        }
        _island = new IslandWindow
        {
            PinOpen = e.Args.Contains("--pin-open"),
            StartWidget = ArgValue("--widget"),
            TestTimerSeconds = int.TryParse(ArgValue("--test-timer"), out int seconds) ? seconds : 0,
            TestScreen = int.TryParse(ArgValue("--test-screen"), out int screen) ? screen : 0,
            SnapshotDir = ArgValue("--snapshot"),
            PillSize = Settings.PillSize,
            TestPopup = e.Args.Contains("--test-volume") ? "volume" : e.Args.Contains("--test-popup") ? "song"
                : e.Args.Contains("--test-copied") ? "copied" : e.Args.Contains("--test-drop") ? "drop" : null,
        };
        _island.Show();
        CreateTrayIcon();
        if (e.Args.Contains("--settings")) ShowSettings();
    }

    private void CreateTrayIcon()
    {
        var toggle = new Forms.ToolStripMenuItem("Hide island");
        toggle.Click += (_, _) => _island!.UserHidden = !_island.UserHidden;

        var settings = new Forms.ToolStripMenuItem("Settings…");
        settings.Click += (_, _) => ShowSettings();

        var exit = new Forms.ToolStripMenuItem("Exit");
        exit.Click += (_, _) => Shutdown();

        var menu = new Forms.ContextMenuStrip();
        menu.Opening += (_, _) => toggle.Text = _island!.UserHidden ? "Show island" : "Hide island"; // a shortcut may have changed it
        menu.Items.AddRange([toggle, settings, new Forms.ToolStripSeparator(), exit]);

        _tray = new Forms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "Gnisten",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowSettings();
    }

    private SettingsWindow? _settings;

    /// <summary>Opens the settings window, or brings it forward if it's already open.</summary>
    public void ShowSettings(string? tab = null)
    {
        if (_settings == null)
        {
            _settings = new SettingsWindow(_island!.AllWidgets);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        if (tab != null) _settings.SelectTab(tab);
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    /// <summary>The app icon at the tray's size (DPI-aware), falling back to the generic one.</summary>
    private static System.Drawing.Icon LoadTrayIcon()
    {
        try
        {
            return new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"),
                Forms.SystemInformation.SmallIconSize);
        }
        catch
        {
            return System.Drawing.SystemIcons.Application;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        base.OnExit(e);
    }
}
