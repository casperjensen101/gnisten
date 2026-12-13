using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gnisten.Widgets;

/// <summary>
/// Picker for which app the island shows when several have media. Opened from the chip under
/// the toolbar (it has no toolbar icon of its own).
/// </summary>
public sealed class PlayersWidget : UserControl, IIslandWidget
{
    public string Title => "Players";
    public string Glyph => "\uE8AB";

    private const double RowH = 42;
    public double ContentHeight => Math.Clamp(_rows.Children.Count, 1, 3) * RowH;

    /// <summary>Raised with the id of the player the user picked.</summary>
    public event Action<string>? Picked;

    private readonly MediaService _media;
    private readonly StackPanel _rows = new();
    private bool _open;
    private int _ticks, _version;

    public PlayersWidget(MediaService media)
    {
        _media = media;
        Content = new ScrollViewer
        {
            Content = _rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            PanningMode = PanningMode.VerticalOnly,
        };
    }

    public void OnOpened()
    {
        _open = true;
        _ = RefreshAsync();
    }

    public void OnClosed() => _open = false;

    // Keep play states current while the list is open.
    public void Tick()
    {
        if (_open && ++_ticks % 8 == 0) _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        int version = ++_version;
        var players = await _media.GetPlayersAsync();
        if (version != _version) return; // a newer refresh is on its way

        _rows.Children.Clear();
        foreach (var p in players) _rows.Children.Add(BuildRow(p, p.Id == _media.PlayerId));
    }

    private Button BuildRow(MediaService.PlayerInfo p, bool current)
    {
        // Cover (or a note when there's none).
        var art = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center };
        if (p.Art != null) art.Background = new ImageBrush(p.Art) { Stretch = Stretch.UniformToFill };
        else
        {
            art.SetResourceReference(Border.BackgroundProperty, "SubtleFill");
            art.Child = Icon("\uEC4F", 12, "TextSecondary");
        }

        // Song on top; artist · app underneath.
        var song = new TextBlock
        {
            Text = string.IsNullOrEmpty(p.Title) ? p.App : p.Title,
            FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var detail = new TextBlock
        {
            Text = string.Join(" · ", new[] { p.Artist, p.App }.Where(s => !string.IsNullOrEmpty(s))),
            FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0),
        };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        var text = new StackPanel { Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(song);
        text.Children.Add(detail);

        // Right side: a tick on the one showing; otherwise whether it's playing.
        var state = current ? Icon("\uE73E", 12, "AccentBrush")
                  : p.IsPlaying ? Icon("\uE995", 12, "TextSecondary")
                  : Icon("\uE769", 11, "TextTertiary");
        ToolTipService.SetToolTip(state, current ? "Showing" : p.IsPlaying ? "Playing" : "Paused");

        var row = new DockPanel();
        DockPanel.SetDock(art, Dock.Left);
        DockPanel.SetDock(state, Dock.Right);
        row.Children.Add(art);
        row.Children.Add(state);
        row.Children.Add(text);

        var button = new Button { Style = (Style)FindResource("RowButton"), Content = row, Height = RowH - 2, Margin = new Thickness(-6, 0, -6, 2) };
        if (current) button.SetResourceReference(BackgroundProperty, "SubtleFill");
        button.Click += (_, _) => Picked?.Invoke(p.Id);
        return button;
    }

    private static TextBlock Icon(string glyph, double size, string brush)
    {
        var icon = new TextBlock
        {
            Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
        };
        icon.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return icon;
    }
}
