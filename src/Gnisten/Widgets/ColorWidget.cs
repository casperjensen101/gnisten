using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gnisten.Widgets;

/// <summary>
/// Colour picker: pick any pixel on screen; its hex code is copied. Shows hex, RGB and HSL (click one to
/// copy it) and the last few colours. Kept in %AppData%\Gnisten\colors.txt.
/// </summary>
public sealed class ColorWidget : UserControl, IIslandWidget
{
    public string Title => "Colours";
    public string Glyph => "\uEF3C";

    public double ContentHeight => 64 + 10 + 24;

    /// <summary>About to pick: the island gets out of the way first.</summary>
    public event Action? PickStarting;
    /// <summary>A colour was picked (and copied).</summary>
    public event Action<Color>? Picked;

    private const int MaxRecent = 10;
    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Gnisten", "colors.txt");

    private readonly List<Color> _recent = [];
    private readonly Border _swatch;
    private readonly TextBlock _swatchIcon;
    private readonly Button _hexButton, _rgbButton, _hslButton;
    private readonly StackPanel _recentRow = new() { Orientation = Orientation.Horizontal };
    private bool _picking;

    public ColorWidget()
    {
        try
        {
            if (File.Exists(StorePath))
                foreach (var line in File.ReadAllLines(StorePath))
                    if (TryParse(line, out var c)) _recent.Add(c);
        }
        catch { }

        _swatchIcon = new TextBlock { Text = "\uEF3C", FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _swatchIcon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        _swatchIcon.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
        _swatch = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = _swatchIcon };
        _swatch.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");

        _hexButton = ValueButton(18, true);
        _rgbButton = ValueButton(11, false);
        _hslButton = ValueButton(11, false);
        var values = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                                      Children = { _hexButton, _rgbButton, _hslButton } };

        var pickIcon = new TextBlock { Text = "\uEF3C", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        pickIcon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        var pick = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { pickIcon, new TextBlock { Text = "Pick", VerticalAlignment = VerticalAlignment.Center } } },
            Height = 32, Width = 84, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Pick a colour anywhere on screen\nClick to pick, Esc to cancel",
        };
        pick.SetResourceReference(StyleProperty, "AccentButton");
        System.Windows.Automation.AutomationProperties.SetName(pick, "Pick");
        pick.Click += async (_, _) => await PickAsync();

        var top = new DockPanel { Height = 64 };
        DockPanel.SetDock(_swatch, Dock.Left);
        DockPanel.SetDock(pick, Dock.Right);
        top.Children.Add(_swatch);
        top.Children.Add(pick);
        top.Children.Add(values);

        var root = new StackPanel { Children = { top } };
        _recentRow.Margin = new Thickness(0, 10, 0, 0);
        _recentRow.Height = 24;
        root.Children.Add(_recentRow);
        Content = root;
        Show(_recent.Count > 0 ? _recent[0] : null);
    }

    // ---- Picking ----

    /// <summary>Starts picking (keyboard shortcut).</summary>
    public void StartPick() => _ = PickAsync();

    private async Task PickAsync()
    {
        if (_picking) return;
        _picking = true;
        try
        {
            PickStarting?.Invoke();
            await Task.Delay(300); // let the island close so it isn't in the picture
            var overlay = new ColorPickerOverlay();
            overlay.Picked += color =>
            {
                _recent.RemoveAll(c => c == color);
                _recent.Insert(0, color);
                if (_recent.Count > MaxRecent) _recent.RemoveRange(MaxRecent, _recent.Count - MaxRecent);
                Save();
                Show(color);
                Copy(Hex(color));
                Picked?.Invoke(color);
            };
            overlay.Show();
        }
        catch { }
        finally { _picking = false; }
    }

    // ---- Showing ----

    private void Show(Color? color)
    {
        if (color is Color c)
        {
            _swatch.Background = new SolidColorBrush(c);
            _swatchIcon.Visibility = Visibility.Collapsed;
            SetValue(_hexButton, Hex(c));
            SetValue(_rgbButton, $"rgb({c.R}, {c.G}, {c.B})");
            SetValue(_hslButton, Hsl(c));
            _rgbButton.Visibility = _hslButton.Visibility = Visibility.Visible;
        }
        else
        {
            _swatch.SetResourceReference(Border.BackgroundProperty, "SubtleFill");
            _swatchIcon.Visibility = Visibility.Visible;
            SetValue(_hexButton, "No colour yet");
            ((TextBlock)_hexButton.Content).FontSize = 13;
            _rgbButton.Visibility = Visibility.Visible;
            SetValue(_rgbButton, "Press Pick, then click anywhere");
            _hslButton.Visibility = Visibility.Collapsed;
        }
        _hexButton.IsHitTestVisible = _rgbButton.IsHitTestVisible = color != null;

        _recentRow.Children.Clear();
        foreach (var recent in _recent)
        {
            var chip = new Button { Width = 24, Height = 24, Margin = new Thickness(0, 0, 6, 0), ToolTip = Hex(recent) + "\nClick to copy", Cursor = System.Windows.Input.Cursors.Hand };
            chip.Template = SwatchTemplate(recent, recent == color);
            chip.Click += (_, _) => { Show(recent); Copy(Hex(recent)); Picked?.Invoke(recent); };
            _recentRow.Children.Add(chip);
        }
    }

    private static ControlTemplate SwatchTemplate(Color color, bool selected)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(color));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(selected ? 2 : 1));
        border.SetValue(Border.BorderBrushProperty, selected ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)));
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    private Button ValueButton(double size, bool bold)
    {
        var text = new TextBlock { FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        if (!bold) text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        var button = new Button
        {
            Content = text, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Click to copy", Focusable = false,
            Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(0, bold ? 0 : 2, 0, 0), Template = PlainTemplate(),
        };
        button.SetResourceReference(ForegroundProperty, "TextPrimary");
        button.Click += (_, _) => { Copy(text.Text); text.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush"); };
        button.MouseLeave += (_, _) =>
        {
            if (bold) text.ClearValue(TextBlock.ForegroundProperty);
            else text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        };
        return button;
    }

    /// <summary>Just the text: no padding or background (the values sit tight beside the swatch).</summary>
    private static ControlTemplate PlainTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    private static void SetValue(Button button, string value)
    {
        var text = (TextBlock)button.Content;
        text.Text = value;
    }

    private static void Copy(string text)
    {
        try { Clipboard.SetText(text); } catch { }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            File.WriteAllLines(StorePath, _recent.Select(Hex));
        }
        catch { }
    }

    // ---- Formats ----

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static bool TryParse(string hex, out Color color)
    {
        color = default;
        hex = hex.Trim().TrimStart('#');
        if (hex.Length != 6 || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
        color = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    private static string Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, h = 0, s = 0;
        if (max != min)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h *= 60;
        }
        return $"hsl({Math.Round(h)}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%)";
    }
}
