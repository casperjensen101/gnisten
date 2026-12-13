using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shapes;
using Gnisten.Widgets;

namespace Gnisten;

/// <summary>The island's settings. Every change applies immediately; there's no Save button.</summary>
public partial class SettingsWindow : Window
{
    private readonly IReadOnlyList<IIslandWidget> _allWidgets;
    private bool _loading;

    public SettingsWindow(IReadOnlyList<IIslandWidget> allWidgets)
    {
        _allWidgets = allWidgets;
        InitializeComponent();

        _loading = true;
        foreach (RadioButton option in SizeChoice.Children)
            option.IsChecked = (string)option.Tag == Settings.PillSize.ToString();
        ScrollSwitch.IsChecked = Settings.ScrollForVolume;
        SongSwitch.IsChecked = Settings.SongPopup;
        SongNameSwitch.IsChecked = Settings.SongName;
        ClockSwitch.IsChecked = Settings.ShowClock;
        SpinningCoverSwitch.IsChecked = Settings.SpinningCover;
        ShowMusicOptions(Settings.PillMusic);
        foreach (RadioButton option in PositionChoice.Children)
            option.IsChecked = (string)option.Tag == Settings.Position.ToString();
        foreach (RadioButton option in DockChoice.Children)
            option.IsChecked = (string)option.Tag == Settings.Dock.ToString();
        foreach (RadioButton option in ScreenChoice.Children)
            option.IsChecked = (string)option.Tag == Settings.Screen.ToString();
        foreach (RadioButton option in MusicChoice.Children)
            option.IsChecked = (string)option.Tag == Settings.PillMusic.ToString();
        foreach (RadioButton option in VisualizerChoice.Children)
            option.IsChecked = (string)option.Tag == Settings.Visualizer.ToString();
        foreach (RadioButton option in ProgressChoice.Children)
            option.IsChecked = (string)option.Tag == Settings.PillProgress.ToString();
        foreach (RadioButton option in ShrinkChoice.Children)
            option.IsChecked = (string)option.Tag == Settings.ShrinkOver.ToString();
        GlowSwitch.IsChecked = Settings.Glow;
        CoverBackgroundSwitch.IsChecked = Settings.CoverBackground;
        GlowPulseSwitch.IsChecked = Settings.GlowPulse;
        foreach (RadioButton option in PulseStrengthChoice.Children)
            option.IsChecked = (string)option.Tag == Settings.GlowPulseStrength.ToString();
        ShowPulseStrength();
        SongBounceSwitch.IsChecked = Settings.SongBounce;
        StartupSwitch.IsChecked = Settings.StartWithWindows;
        foreach (var extra in Enum.GetValues<PillExtra>())
        {
            var item = new ComboBoxItem { Content = Settings.Label(extra), Tag = extra };
            ExtraChoice.Items.Add(item);
            if (extra == Settings.PillExtra) ExtraChoice.SelectedItem = item;
        }
        _loading = false;

        BuildWidgetList();
        BuildSwipeList();
        SourceInitialized += (_, _) => UseDarkTitleBar();
        BuildShortcutList();
        Hotkeys.StatusChanged += OnHotkeyStatus;
        PreviewKeyDown += OnRecordKey;
        Deactivated += (_, _) => StopRecording();
        Closed += (_, _) => { StopRecording(); Hotkeys.StatusChanged -= OnHotkeyStatus; };
    }

    private void Size_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loading && Enum.TryParse((string)((RadioButton)sender).Tag, out PillSize size)) Settings.PillSize = size;
    }

    private void Scroll_Click(object sender, RoutedEventArgs e) => Settings.ScrollForVolume = ScrollSwitch.IsChecked == true;
    private void Song_Click(object sender, RoutedEventArgs e) => Settings.SongPopup = SongSwitch.IsChecked == true;
    private void SongName_Click(object sender, RoutedEventArgs e) => Settings.SongName = SongNameSwitch.IsChecked == true;
    private void SpinningCover_Click(object sender, RoutedEventArgs e) => Settings.SpinningCover = SpinningCoverSwitch.IsChecked == true;
    private void Clock_Click(object sender, RoutedEventArgs e) => Settings.ShowClock = ClockSwitch.IsChecked == true;
    private void Position_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loading && Enum.TryParse((string)((RadioButton)sender).Tag, out PillPosition position)) Settings.Position = position;
    }

    private void Music_Checked(object sender, RoutedEventArgs e)
    {
        if (!Enum.TryParse((string)((RadioButton)sender).Tag, out PillMusic music)) return;
        if (!_loading) Settings.PillMusic = music;
        ShowMusicOptions(music);
    }

    /// <summary>Only the setting for the chosen kind: the visualizer's style, or the spinning cover.</summary>
    private void ShowMusicOptions(PillMusic music)
    {
        if (VisualizerStyleRow == null || SpinningCoverSwitch == null) return; // still loading the page
        var bars = music == PillMusic.Visualizer ? Visibility.Visible : Visibility.Collapsed;
        var cover = music == PillMusic.Cover ? Visibility.Visible : Visibility.Collapsed;
        VisualizerStyleRow.Visibility = VisualizerStyleDivider.Visibility = bars;
        SpinningCoverSwitch.Visibility = SpinningCoverDivider.Visibility = cover;
    }

    private void Visualizer_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loading && Enum.TryParse((string)((RadioButton)sender).Tag, out VisualizerStyle style)) Settings.Visualizer = style;
    }

    private void Screen_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loading && Enum.TryParse((string)((RadioButton)sender).Tag, out ScreenMode screen)) Settings.Screen = screen;
    }

    private void Dock_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loading && Enum.TryParse((string)((RadioButton)sender).Tag, out PillDock dock)) Settings.Dock = dock;
    }

    private void Progress_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loading && Enum.TryParse((string)((RadioButton)sender).Tag, out PillProgressStyle style)) Settings.PillProgress = style;
    }
    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (Sections == null) return; // the first tab is checked while the window is still being built
        string show = (string)((RadioButton)sender).Tag;
        foreach (FrameworkElement section in Sections.Children)
            section.Visibility = section.Name == show ? Visibility.Visible : Visibility.Hidden;
    }

    private void Shrink_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loading && Enum.TryParse((string)((RadioButton)sender).Tag, out ShrinkMode mode)) Settings.ShrinkOver = mode;
    }
    private void Glow_Click(object sender, RoutedEventArgs e) => Settings.Glow = GlowSwitch.IsChecked == true;
    private void GlowPulse_Click(object sender, RoutedEventArgs e)
    {
        Settings.GlowPulse = GlowPulseSwitch.IsChecked == true;
        ShowPulseStrength();
    }

    /// <summary>The strength only matters while the pulse is on.</summary>
    private void ShowPulseStrength() =>
        PulseStrengthRow.Visibility = PulseStrengthDivider.Visibility = GlowPulseSwitch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private void PulseStrength_Checked(object sender, RoutedEventArgs e)
    {
        if (!_loading && Enum.TryParse((string)((RadioButton)sender).Tag, out PulseStrength strength)) Settings.GlowPulseStrength = strength;
    }
    private void SongBounce_Click(object sender, RoutedEventArgs e) => Settings.SongBounce = SongBounceSwitch.IsChecked == true;
    private void CoverBackground_Click(object sender, RoutedEventArgs e) => Settings.CoverBackground = CoverBackgroundSwitch.IsChecked == true;
    private void Extra_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && ExtraChoice.SelectedItem is ComboBoxItem { Tag: PillExtra extra }) Settings.PillExtra = extra;
    }

    private void Startup_Click(object sender, RoutedEventArgs e) => Settings.StartWithWindows = StartupSwitch.IsChecked == true;

    // ---- Widgets: on/off and order ----

    /// <summary>All widgets in the user's order (unknown or new ones at the end).</summary>
    public static List<IIslandWidget> Ordered(IEnumerable<IIslandWidget> widgets)
    {
        var order = Settings.WidgetOrder;
        return widgets.OrderBy(w => order.IndexOf(w.Title) is int i && i >= 0 ? i : int.MaxValue).ToList();
    }

    /// <summary>One row per swipe direction: arrow, name, and a dropdown of actions.</summary>
    private void BuildSwipeList()
    {
        SwipeList.Children.Clear();
        var comboStyle = (Style)FindResource("DarkCombo");
        var icons = (System.Windows.Media.FontFamily)FindResource("IconFont");

        foreach (var direction in Swipes.Directions)
        {
            if (SwipeList.Children.Count > 0)
                SwipeList.Children.Add(new Rectangle { Height = 1, Fill = (System.Windows.Media.Brush)FindResource("Divider") });

            var combo = new ComboBox { Style = comboStyle, VerticalAlignment = VerticalAlignment.Center };
            var current = Settings.GetSwipe(direction);
            foreach (var action in Enum.GetValues<SwipeAction>())
            {
                var item = new ComboBoxItem { Content = Swipes.Label(action), Tag = action };
                combo.Items.Add(item);
                if (action == current) combo.SelectedItem = item;
            }
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is ComboBoxItem { Tag: SwipeAction action }) Settings.SetSwipe(direction, action);
            };

            var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock
            {
                Text = Swipes.Glyph(direction), FontFamily = icons, FontSize = 13,
                Width = 28, VerticalAlignment = VerticalAlignment.Center,
            });
            label.Children.Add(new TextBlock { Text = Swipes.Label(direction), VerticalAlignment = VerticalAlignment.Center });

            var row = new DockPanel { MinHeight = 48, LastChildFill = false };
            DockPanel.SetDock(label, Dock.Left);
            DockPanel.SetDock(combo, Dock.Right);
            row.Children.Add(label);
            row.Children.Add(combo);
            SwipeList.Children.Add(row);
        }
    }

    private void BuildWidgetList()
    {
        WidgetList.Children.Clear();
        var ordered = Ordered(_allWidgets);
        var hidden = Settings.HiddenWidgets;
        var buttonStyle = (Style)FindResource("ToolbarButton");

        for (int i = 0; i < ordered.Count; i++)
        {
            var widget = ordered[i];
            if (i > 0) WidgetList.Children.Add(new Rectangle { Height = 1, Fill = (System.Windows.Media.Brush)FindResource("Divider") });

            var toggle = new CheckBox
            {
                Style = (Style)FindResource("ToggleSwitch"),
                MinHeight = 48,
                IsChecked = !hidden.Contains(widget.Title),
                ToolTip = "Show in the island",
            };
            toggle.Click += (_, _) =>
            {
                var set = Settings.HiddenWidgets;
                if (toggle.IsChecked == true) set.Remove(widget.Title); else set.Add(widget.Title);
                Settings.HiddenWidgets = set;
            };

            var up = new Button { Style = buttonStyle, Content = "\uE70E", ToolTip = "Move up", IsEnabled = i > 0 };
            var down = new Button { Style = buttonStyle, Content = "\uE70D", ToolTip = "Move down", IsEnabled = i < ordered.Count - 1 };
            int index = i;
            up.Click += (_, _) => Move(ordered, index, -1);
            down.Click += (_, _) => Move(ordered, index, +1);
            if (!up.IsEnabled) up.Opacity = 0.3;
            if (!down.IsEnabled) down.Opacity = 0.3;

            var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock
            {
                Text = widget.Glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"), FontSize = 15,
                Width = 28, VerticalAlignment = VerticalAlignment.Center,
            });
            label.Children.Add(new TextBlock { Text = widget.Title, Width = 110, VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(up);
            label.Children.Add(down);

            // Name and arrows on the left; the switch lines up with the others on the right.
            up.Margin = new Thickness(12, 0, 0, 0);
            toggle.Content = label;
            WidgetList.Children.Add(toggle);
        }
    }

    private void Move(List<IIslandWidget> ordered, int index, int by)
    {
        int to = index + by;
        if (to < 0 || to >= ordered.Count) return;
        (ordered[index], ordered[to]) = (ordered[to], ordered[index]);
        Settings.WidgetOrder = ordered.Select(w => w.Title).ToList();
        BuildWidgetList();
    }

    // ---- Dark title bar, to match the window ----

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void UseDarkTitleBar()
    {
        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        int on = 1;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
    }

    // ---- Keyboard shortcuts ----

    private HotkeyAction? _recording;
    private readonly Dictionary<HotkeyAction, Button> _shortcutButtons = [];

    /// <summary>Shows a tab, e.g. "GeneralSection" (the island's settings open this one for shortcuts).</summary>
    public void SelectTab(string section)
    {
        foreach (var child in Tabs.Children)
            if (child is RadioButton tab && (string)tab.Tag == section) tab.IsChecked = true;
    }

    private void BuildShortcutList()
    {
        ShortcutList.Children.Clear();
        _shortcutButtons.Clear();
        for (int i = 0; i < Hotkeys.All.Length; i++)
        {
            var action = Hotkeys.All[i];
            if (i > 0) ShortcutList.Children.Add(new Rectangle { Height = 1, Fill = (System.Windows.Media.Brush)FindResource("Divider") });

            var row = new DockPanel { MinHeight = 42, LastChildFill = false };
            var button = new Button { MinWidth = 130, Padding = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            button.SetResourceReference(StyleProperty, "ChipButton");
            button.Click += (_, _) => StartRecording(action);
            AutomationProperties.SetName(button, Hotkeys.Label(action));
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);

            var label = new TextBlock { Text = Hotkeys.Label(action), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(label, Dock.Left);
            row.Children.Add(label);

            _shortcutButtons[action] = button;
            ShortcutList.Children.Add(row);
        }
        ShowShortcuts();
    }

    /// <summary>Each button shows its shortcut, "None", "Press keys…" while recording, or that it's in use.</summary>
    private void ShowShortcuts()
    {
        foreach (var (action, button) in _shortcutButtons)
        {
            var shortcut = Settings.GetHotkey(action);
            bool failed = Hotkeys.Failed.Contains(action) && !Hotkeys.Paused;
            if (_recording == action)
            {
                button.Content = "Press keys…";
                button.SetResourceReference(ForegroundProperty, "AccentBrush");
                button.ToolTip = null;
            }
            else
            {
                button.Content = shortcut?.ToString() ?? "None";
                if (failed) button.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x99, 0x80));
                else if (shortcut == null) button.SetResourceReference(ForegroundProperty, "TextSecondary");
                else button.SetResourceReference(ForegroundProperty, "TextPrimary");
                button.ToolTip = failed ? "In use by Windows or another app: pick other keys" : null;
                if (failed) button.Content += "  ⚠";
            }
        }
    }

    private void OnHotkeyStatus() => Dispatcher.BeginInvoke(ShowShortcuts);

    private void StartRecording(HotkeyAction action)
    {
        _recording = action;
        Hotkeys.Paused = true; // so pressing a current shortcut reaches this window instead of running it
        ShowShortcuts();
    }

    private void StopRecording()
    {
        if (_recording == null) return;
        _recording = null;
        Hotkeys.Paused = false;
        ShowShortcuts();
    }

    private void OnRecordKey(object sender, KeyEventArgs e)
    {
        if (_recording is not HotkeyAction action) return;
        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin) return; // wait for the actual key

        if (mods == ModifierKeys.None && key == Key.Escape) { StopRecording(); return; }
        if (mods == ModifierKeys.None && key is Key.Back or Key.Delete)
        {
            Settings.SetHotkey(action, null);
            StopRecording();
            return;
        }
        // A plain key would stop that key working everywhere else; F-keys alone are fine.
        bool functionKey = key >= Key.F1 && key <= Key.F24;
        if (mods == ModifierKeys.None && !functionKey) return;
        if (mods == ModifierKeys.Shift && !functionKey) return; // Shift + letter is typing a capital

        var shortcut = new Shortcut(mods, key);
        foreach (var other in Hotkeys.All) // one shortcut, one action: take it from the other
            if (other != action && Settings.GetHotkey(other) == shortcut) Settings.SetHotkey(other, null);
        _recording = null;
        Settings.SetHotkey(action, shortcut);
        Hotkeys.Paused = false; // registers again, which reports whether it worked
        ShowShortcuts();
    }
}
