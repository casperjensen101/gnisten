using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Gnisten.Widgets;

/// <summary>
/// Settings inside the open island (opened from the gear). The same choices as the Settings window,
/// in compact rows under four tabs. Changes apply straight away through <see cref="Settings"/>.
/// </summary>
public sealed class SettingsWidget : UserControl, IIslandWidget
{
    public string Title => "Settings";
    public string Glyph => "\uE713";

    private const double TabsH = 30, RowH = 34;
    public double ContentHeight => TabsH + 4 * RowH; // four rows at a time; the rest scrolls

    private readonly IReadOnlyList<IIslandWidget> _allWidgets;
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _scroll;
    private string _tab = "Look";

    // Same tabs, icons and order as the Settings window.
    private static readonly (string Name, string Glyph)[] TabList =
    [
        ("Look", "\uE790"), ("Pill", "\uE70A"), ("Gestures", "\uE815"), ("Widgets", "\uE74C"), ("General", "\uE713"),
    ];

    public SettingsWidget(IReadOnlyList<IIslandWidget> allWidgets)
    {
        _allWidgets = allWidgets;

        // The card is narrow: the chosen tab shows its icon and name, the others just their icon.
        foreach (var (name, glyph) in TabList)
        {
            var icon = new TextBlock { Text = glyph, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            var label = new TextBlock { Text = name, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var tab = new RadioButton
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, label } },
                GroupName = "IslandSettingsTabs", IsChecked = name == _tab, ToolTip = name,
            };
            System.Windows.Automation.AutomationProperties.SetName(tab, name);
            tab.SetResourceReference(StyleProperty, "MiniSegment");
            label.Visibility = name == _tab ? Visibility.Visible : Visibility.Collapsed;
            tab.Checked += (_, _) => { _tab = name; label.Visibility = Visibility.Visible; Build(); };
            tab.Unchecked += (_, _) => label.Visibility = Visibility.Collapsed;
            _tabs.Children.Add(tab);
        }

        _scroll = new ScrollViewer
        {
            Content = _rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            PanningMode = PanningMode.VerticalOnly,
            Focusable = false,
        };

        var tabsHost = new Border
        {
            Child = _tabs,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        tabsHost.SetResourceReference(Border.BackgroundProperty, "SubtleFill");

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TabsH) });
        root.RowDefinitions.Add(new RowDefinition());
        root.Children.Add(tabsHost);
        Grid.SetRow(_scroll, 1);
        root.Children.Add(_scroll);
        Content = root;
    }

    public void OnOpened() => Build(); // pick up changes made elsewhere (the Settings window, the tray)

    private void Build()
    {
        _rows.Children.Clear();
        _scroll.ScrollToTop();
        switch (_tab)
        {
            case "Look": BuildLook(); break;
            case "Pill": BuildPill(); break;
            case "Gestures": BuildGestures(); break;
            case "Widgets": BuildWidgets(); break;
            default: BuildGeneral(); break;
        }
    }

    // ---- Tabs ----

    private void BuildLook()
    {
        AddRow("Size", Choice(Settings.PillSize, v => Settings.PillSize = v,
            (PillSize.Small, "S"), (PillSize.Medium, "M"), (PillSize.Large, "L")));
        AddRow("Position", Choice(Settings.Position, v => Settings.Position = v,
            (PillPosition.Left, "Left"), (PillPosition.Middle, "Middle"), (PillPosition.Right, "Right")));
        AddRow("Style", Choice(Settings.Dock, v => Settings.Dock = v,
            (PillDock.Floating, "Floating"), (PillDock.Attached, "Attached")));
        AddRow("Screen", Choice(Settings.Screen, v => Settings.Screen = v,
            (ScreenMode.Main, "Main"), (ScreenMode.FollowMouse, "Follow mouse")));
        AddRow("Shrink over windows", Choice(Settings.ShrinkOver, v => Settings.ShrinkOver = v,
            (ShrinkMode.Off, "Off"), (ShrinkMode.Maximized, "Max"), (ShrinkMode.AnyWindow, "Any")));
        AddRow("Glow while music plays", Switch(Settings.Glow, v => Settings.Glow = v));
        AddRow("Glow pulses with the music", Switch(Settings.GlowPulse, v => { Settings.GlowPulse = v; Dispatcher.BeginInvoke(Build); }));
        if (Settings.GlowPulse) // the strength only matters while the pulse is on
            AddRow("Pulse strength", Choice(Settings.GlowPulseStrength, v => Settings.GlowPulseStrength = v,
                (PulseStrength.Subtle, "Subtle"), (PulseStrength.Medium, "Medium"), (PulseStrength.Strong, "Strong")));
        AddRow("Bounce on song change", Switch(Settings.SongBounce, v => Settings.SongBounce = v));
        AddRow("Cover color background", Switch(Settings.CoverBackground, v => Settings.CoverBackground = v));
    }

    private void BuildPill()
    {
        // Only the setting for the chosen kind shows, so the page is rebuilt when it changes.
        AddRow("While music plays", Choice(Settings.PillMusic, v => { Settings.PillMusic = v; Dispatcher.BeginInvoke(Build); },
            (PillMusic.Visualizer, "Bars"), (PillMusic.Cover, "Cover")));
        if (Settings.PillMusic == PillMusic.Visualizer)
            AddRow("Visualizer style", Choice(Settings.Visualizer, v => Settings.Visualizer = v,
                (VisualizerStyle.Bars, "Bars"), (VisualizerStyle.Wave, "Wave"), (VisualizerStyle.Dots, "Dots")));
        else
            AddRow("Spinning cover", Switch(Settings.SpinningCover, v => Settings.SpinningCover = v));
        AddRow("Clock", Switch(Settings.ShowClock, v => Settings.ShowClock = v));
        AddRow("Song name", Switch(Settings.SongName, v => Settings.SongName = v));
        AddRow("Extra info", PickerChip(Settings.Label(Settings.PillExtra), () => BuildPicker("Extra info",
            Enum.GetValues<PillExtra>(), Settings.Label, Settings.PillExtra, extra => Settings.PillExtra = extra)));
        AddRow("Song progress", Choice(Settings.PillProgress, v => Settings.PillProgress = v,
            (PillProgressStyle.Off, "Off"), (PillProgressStyle.Line, "Line"), (PillProgressStyle.Fill, "Fill")));
        AddRow("Show song changes", Switch(Settings.SongPopup, v => Settings.SongPopup = v));
    }

    private void BuildGestures()
    {
        AddRow("Scroll to change volume", Switch(Settings.ScrollForVolume, v => Settings.ScrollForVolume = v));
        foreach (var direction in Swipes.Directions)
        {
            var chip = PickerChip(Swipes.Label(Settings.GetSwipe(direction)), () => BuildPicker(Swipes.Label(direction),
                Enum.GetValues<SwipeAction>(), Swipes.Label, Settings.GetSwipe(direction), action => Settings.SetSwipe(direction, action)));
            AddRow(Swipes.Label(direction), chip, Swipes.Glyph(direction));
        }
    }

    /// <summary>A button showing the current choice; it opens the list of choices.</summary>
    private static Button PickerChip(string current, Action open)
    {
        var chip = new Button { Content = current + "  \u203A", Padding = new Thickness(10, 0, 10, 0), FontSize = 11, MinWidth = 120, Margin = new Thickness(0) };
        chip.SetResourceReference(StyleProperty, "ChipButton");
        chip.Click += (_, _) => open();
        return chip;
    }

    /// <summary>A list of choices in place of the rows (a swipe's action, the extra info). Picking one goes back.</summary>
    private void BuildPicker<T>(string title, IEnumerable<T> choices, Func<T, string> label, T current, Action<T> set) where T : struct, Enum
    {
        _rows.Children.Clear();
        _scroll.ScrollToTop();

        var back = PickerRow("\u2039  " + title, secondary: true);
        back.Click += (_, _) => Build();
        _rows.Children.Add(back);

        foreach (var choice in choices)
        {
            var row = PickerRow(label(choice), secondary: false);
            if (choice.Equals(current)) row.SetResourceReference(ForegroundProperty, "AccentBrush");
            row.Click += (_, _) => { set(choice); Build(); };
            _rows.Children.Add(row);
        }
    }

    private void BuildWidgets()
    {
        var ordered = SettingsWindow.Ordered(_allWidgets);
        var hidden = Settings.HiddenWidgets;
        for (int i = 0; i < ordered.Count; i++)
        {
            var widget = ordered[i];
            int index = i;

            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            controls.Children.Add(SmallButton("\uE70E", "Move up", i > 0, () => Move(ordered, index, -1)));
            controls.Children.Add(SmallButton("\uE70D", "Move down", i < ordered.Count - 1, () => Move(ordered, index, +1)));
            var show = Switch(!hidden.Contains(widget.Title), on =>
            {
                var set = Settings.HiddenWidgets;
                if (on) set.Remove(widget.Title); else set.Add(widget.Title);
                Settings.HiddenWidgets = set;
            });
            show.Margin = new Thickness(8, 0, 0, 0);
            show.ToolTip = "Show in the island";
            controls.Children.Add(show);

            AddRow(widget.Title, controls, widget.Glyph);
        }
    }

    private void BuildGeneral()
    {
        AddRow("Start with Windows", Switch(Settings.StartWithWindows, v => Settings.StartWithWindows = v));

        var more = new Button { Content = "Open", FontSize = 11, MinWidth = 64, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0) };
        more.SetResourceReference(StyleProperty, "ChipButton");
        more.Click += (_, _) => ((App)Application.Current).ShowSettings();
        AddRow("Settings window", more);

        var keys = new Button { Content = "Edit", FontSize = 11, MinWidth = 64, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0) };
        keys.SetResourceReference(StyleProperty, "ChipButton");
        keys.Click += (_, _) => ((App)Application.Current).ShowSettings("GeneralSection");
        AddRow("Keyboard shortcuts", keys);
    }

    private void Move(List<IIslandWidget> ordered, int index, int by)
    {
        int to = index + by;
        if (to < 0 || to >= ordered.Count) return;
        (ordered[index], ordered[to]) = (ordered[to], ordered[index]);
        Settings.WidgetOrder = ordered.Select(w => w.Title).ToList();
        Build();
    }

    // ---- Building blocks ----

    private void AddRow(string label, FrameworkElement control, string? glyph = null)
    {
        if (_rows.Children.Count > 0)
        {
            var divider = new Rectangle { Height = 1 };
            divider.SetResourceReference(Shape.FillProperty, "Divider");
            _rows.Children.Add(divider);
        }

        var text = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (glyph != null)
        {
            var icon = new TextBlock { Text = glyph, FontSize = 12, Width = 22, VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            icon.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            text.Children.Add(icon);
        }
        text.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });

        control.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { Height = RowH - 1, LastChildFill = false };
        DockPanel.SetDock(text, Dock.Left);
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(text);
        row.Children.Add(control);
        _rows.Children.Add(row);
    }

    private static FrameworkElement Choice<T>(T current, Action<T> set, params (T Value, string Label)[] options) where T : struct
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        string group = "IslandChoice" + Guid.NewGuid().ToString("N");
        foreach (var (value, label) in options)
        {
            var option = new RadioButton { Content = label, GroupName = group, IsChecked = value.Equals(current) };
            option.SetResourceReference(StyleProperty, "MiniSegment");
            option.Checked += (_, _) => set(value);
            panel.Children.Add(option);
        }
        var host = new Border { Child = panel, CornerRadius = new CornerRadius(7), Padding = new Thickness(1) };
        host.SetResourceReference(Border.BackgroundProperty, "SubtleFill");
        return host;
    }

    private static CheckBox Switch(bool on, Action<bool> set)
    {
        var box = new CheckBox { IsChecked = on };
        box.SetResourceReference(StyleProperty, "MiniSwitch");
        box.Click += (_, _) => set(box.IsChecked == true);
        return box;
    }

    private static Button SmallButton(string glyph, string tip, bool enabled, Action onClick)
    {
        var button = new Button { Content = glyph, ToolTip = tip, IsEnabled = enabled, Width = 26, Height = 26, FontSize = 11 };
        button.SetResourceReference(StyleProperty, "SubtleButton");
        button.Click += (_, _) => onClick();
        return button;
    }

    private static Button PickerRow(string text, bool secondary)
    {
        var row = new Button
        {
            Content = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(6, 0, 0, 0) },
            Height = 28,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        row.SetResourceReference(StyleProperty, "RowButton");
        if (secondary) row.SetResourceReference(ForegroundProperty, "TextSecondary");
        return row;
    }
}
