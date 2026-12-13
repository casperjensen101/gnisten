using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gnisten.Audio;

namespace Gnisten.Widgets;

/// <summary>System volume plus a volume slider per app that's playing sound.</summary>
public partial class SoundWidget : UserControl, IIslandWidget
{
    public string Title => "Sound";
    public string Glyph => "\uE767";

    // System volume row + up to 4 app rows (the list scrolls past that).
    private const double MasterRowHeight = 32, AppRowHeight = 28, MaxVisibleApps = 4;
    public double ContentHeight => MasterRowHeight + Math.Clamp(_rows.Count, 1, MaxVisibleApps) * AppRowHeight;

    private sealed class AppRow
    {
        public required AppAudio App { get; set; }
        public required FrameworkElement Element { get; init; }
        public required Slider Slider { get; init; }
        public required TextBlock Value { get; init; }
        public required Button Mute { get; init; }
        public required FrameworkElement Badge { get; init; }
        public required FrameworkElement Icon { get; init; }
    }

    private readonly VolumeMixer _mixer = new();
    private readonly Dictionary<uint, AppRow> _rows = [];
    private bool _open, _updating;
    private int _ticks;

    public SoundWidget()
    {
        InitializeComponent();
    }

    public void OnOpened()
    {
        _open = true;
        _ticks = 0;
        RefreshApps();
        RefreshValues();
    }

    public void OnClosed() => _open = false;

    public void Tick()
    {
        if (!_open) return;
        if (++_ticks % 8 == 0) RefreshApps(); // pick up apps starting/stopping every ~2 s
        RefreshValues();                       // follow changes made elsewhere (keyboard keys, other mixers)
    }

    private void RefreshApps()
    {
        if (_mixer.Refresh())
        {
            _rows.Clear();
            AppsPanel.Children.Clear();
        }

        var apps = _mixer.GetApps();
        var present = apps.Select(a => a.ProcessId).ToHashSet();
        bool changed = false;

        foreach (var gone in _rows.Keys.Where(k => !present.Contains(k)).ToList())
        {
            _rows.Remove(gone);
            changed = true;
        }

        foreach (var app in apps)
        {
            if (_rows.TryGetValue(app.ProcessId, out var row)) row.App = app;
            else { _rows[app.ProcessId] = CreateRow(app); changed = true; }
        }

        if (changed)
        {
            AppsPanel.Children.Clear();
            foreach (var app in apps) AppsPanel.Children.Add(_rows[app.ProcessId].Element);
        }

        NoAppsText.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshValues()
    {
        _updating = true;
        try
        {
            if (!MasterSlider.IsMouseCaptureWithin) MasterSlider.Value = Math.Round(_mixer.MasterVolume * 100);
            MasterText.Text = $"{MasterSlider.Value:0}";
            bool muted = _mixer.Muted;
            MuteBtn.Content = muted ? "\uE74F" : "\uE767";
            MuteBtn.ToolTip = muted ? "Unmute" : "Mute";

            foreach (var row in _rows.Values)
            {
                if (!row.Slider.IsMouseCaptureWithin) row.Slider.Value = Math.Round(row.App.Volume * 100);
                bool appMuted = row.App.Muted;
                row.Icon.Opacity = row.Slider.Opacity = row.Value.Opacity = appMuted ? 0.4 : 1;
                row.Badge.Visibility = appMuted ? Visibility.Visible : Visibility.Collapsed;
                row.Value.Text = $"{row.Slider.Value:0}";
                row.Mute.ToolTip = appMuted ? $"Unmute {row.App.Name}" : $"Mute {row.App.Name}";
            }
        }
        catch
        {
            // Device or session disappeared; the next refresh rebuilds the list.
        }
        finally
        {
            _updating = false;
        }
    }

    private AppRow CreateRow(AppAudio app)
    {
        // Same columns as the system row in the XAML: icon (click to mute), name, slider, value.
        var grid = new Grid { Height = AppRowHeight };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });

        FrameworkElement icon = app.Icon != null
            ? new Image { Source = app.Icon, Width = 16, Height = 16 }
            : new TextBlock
            {
                Text = app.IsSystemSounds ? "\uE7F5" : "\uE8D6",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 13,
                Foreground = (Brush)FindResource("TextSecondary"),
            };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);

        // Muted: the app icon fades and a small crossed-speaker badge sits on its corner.
        var badge = new TextBlock
        {
            Text = "\uE74F",
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 9,
            Foreground = Brushes.White,
            Background = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 2, 2),
            Visibility = Visibility.Collapsed,
        };
        var iconHost = new Grid { Width = 22, Height = 22 };
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        iconHost.Children.Add(icon);
        iconHost.Children.Add(badge);

        var mute = new Button
        {
            Style = (Style)FindResource("SubtleButton"),
            Width = 26,
            Height = 24,
            Margin = new Thickness(-4, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = iconHost,
        };
        grid.Children.Add(mute);

        var name = new TextBlock
        {
            Text = app.Name,
            ToolTip = app.Name,
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 4, 0),
        };
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);

        var slider = new Slider { Style = (Style)FindResource("FluentSlider") };
        slider.PreviewMouseWheel += Slider_MouseWheel;
        Grid.SetColumn(slider, 2);
        grid.Children.Add(slider);

        var value = new TextBlock
        {
            FontSize = 11,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("TextSecondary"),
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        Grid.SetColumn(value, 3);
        grid.Children.Add(value);

        var row = new AppRow { App = app, Element = grid, Slider = slider, Value = value, Mute = mute, Badge = badge, Icon = icon };
        slider.ValueChanged += (_, e) =>
        {
            value.Text = $"{e.NewValue:0}";
            if (_updating) return;
            try { row.App.Volume = (float)(e.NewValue / 100); } catch { }
        };
        mute.Click += (_, _) =>
        {
            try { row.App.Muted = !row.App.Muted; } catch { }
            RefreshValues();
        };
        return row;
    }

    private void Master_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        try { _mixer.MasterVolume = (float)(e.NewValue / 100); } catch { }
        MasterText.Text = $"{e.NewValue:0}";
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        try { _mixer.Muted = !_mixer.Muted; } catch { }
        RefreshValues();
    }

    private void Slider_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is Slider slider)
        {
            slider.Value = Math.Clamp(slider.Value + (e.Delta > 0 ? 2 : -2), 0, 100);
            e.Handled = true;
        }
    }
}
