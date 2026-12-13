using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Gnisten.Widgets;

/// <summary>
/// The last few things you copied (text, images, files). Tap one to copy it again.
/// Kept in memory only, never written to disk, and anything an app marks as private
/// (password managers do) is skipped, the same rule Windows' own clipboard history follows.
/// </summary>
public sealed class ClipboardWidget : UserControl, IIslandWidget
{
    public string Title => "Clipboard";
    public string Glyph => "\uE77F";

    private const int MaxItems = 5;
    private const double RowH = 34;
    public double ContentHeight => Math.Clamp(_items.Count, 2, MaxItems) * RowH;

    /// <summary>Something new was copied: a one-line preview, and the picture if it is an image.</summary>
    public event Action<string, BitmapSource?>? Copied;

    private sealed record Item(string? Text, BitmapSource? Image, string[]? Files, DateTime At);

    private readonly List<Item> _items = [];
    private readonly StackPanel _rows = new();
    private readonly TextBlock _empty;
    private readonly DispatcherTimer _readDelay = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private int _retries;

    public ClipboardWidget()
    {
        _empty = new TextBlock
        {
            Text = "Things you copy show up here",
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

        var grid = new Grid();
        grid.Children.Add(new ScrollViewer
        {
            Content = _rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            PanningMode = PanningMode.VerticalOnly,
            Focusable = false,
        });
        grid.Children.Add(_empty);
        Content = grid;

        _readDelay.Tick += (_, _) => { _readDelay.Stop(); Read(); };
        Build();
    }

    public void OnOpened() => Build(); // refresh the "2 min ago" times

    /// <summary>Called when Windows says the clipboard changed. Reads it a moment later, when the copying app is done.</summary>
    public void OnClipboardChanged()
    {
        _retries = 0;
        _readDelay.Stop();
        _readDelay.Start();
    }

    private void Read()
    {
        Item? item;
        try
        {
            if (IsPrivate()) return;
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().ToArray();
                item = files.Length > 0 ? new Item(null, null, files, DateTime.Now) : null;
            }
            else if (Clipboard.ContainsImage())
            {
                var image = Clipboard.GetImage();
                if (image == null) return;
                image.Freeze();
                item = new Item(null, image, null, DateTime.Now);
            }
            else if (Clipboard.ContainsText())
            {
                string text = Clipboard.GetText();
                item = string.IsNullOrWhiteSpace(text) ? null : new Item(text, null, null, DateTime.Now);
            }
            else item = null;
        }
        catch
        {
            // Another app still has the clipboard open; try again shortly.
            if (++_retries <= 3) _readDelay.Start();
            return;
        }
        if (item == null) return;

        // Copying the same thing again moves it to the top rather than adding a duplicate.
        _items.RemoveAll(i => Same(i, item));
        _items.Insert(0, item);
        if (_items.Count > MaxItems) _items.RemoveRange(MaxItems, _items.Count - MaxItems);
        Build();
        Copied?.Invoke(Preview(item), item.Image);
    }

    /// <summary>Apps mark sensitive copies (passwords) with these formats; Windows' clipboard history skips them too.</summary>
    private static bool IsPrivate()
    {
        if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing")) return true;
        if (Clipboard.ContainsData("Clipboard Viewer Ignore")) return true;
        if (Clipboard.ContainsData("CanIncludeInClipboardHistory")
            && Clipboard.GetData("CanIncludeInClipboardHistory") is MemoryStream stream
            && stream.Length >= 4 && BitConverter.ToInt32(stream.ToArray(), 0) == 0) return true;
        return false;
    }

    private static bool Same(Item a, Item b) =>
        (a.Text != null && a.Text == b.Text)
        || (a.Files != null && b.Files != null && a.Files.SequenceEqual(b.Files))
        || (a.Image != null && b.Image != null && a.Image.PixelWidth == b.Image.PixelWidth
            && a.Image.PixelHeight == b.Image.PixelHeight && a.At - b.At < TimeSpan.FromSeconds(1));

    private void CopyAgain(Item item)
    {
        try
        {
            if (item.Text != null) Clipboard.SetText(item.Text);
            else if (item.Image != null) Clipboard.SetImage(item.Image);
            else if (item.Files != null)
            {
                var list = new StringCollection();
                list.AddRange(item.Files);
                Clipboard.SetFileDropList(list);
            }
        }
        catch { }
    }

    private void Build()
    {
        _rows.Children.Clear();
        foreach (var item in _items) _rows.Children.Add(BuildRow(item));
        _empty.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement BuildRow(Item item)
    {
        FrameworkElement thumb;
        string preview;
        if (item.Image != null)
        {
            thumb = new Border
            {
                Width = 28, Height = 22, CornerRadius = new CornerRadius(4),
                Background = new ImageBrush(item.Image) { Stretch = Stretch.UniformToFill },
            };
            preview = Preview(item);
        }
        else
        {
            var glyph = new TextBlock
            {
                Text = item.Files != null ? "\uE8B7" : "\uE8C8",
                FontSize = 13, Width = 28, TextAlignment = TextAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            };
            glyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            thumb = glyph;
            preview = Preview(item);
        }
        thumb.Margin = new Thickness(0, 0, 8, 0);
        thumb.VerticalAlignment = VerticalAlignment.Center;

        var text = new TextBlock { Text = preview, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var age = new TextBlock { Text = Ago(item.At), FontSize = 10, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        age.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(thumb);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(age, 2);
        grid.Children.Add(age);

        var row = new Button { Content = grid, Height = RowH, ToolTip = item.Text is { Length: > 0 } t ? Shorten(t) + "\n\nClick to copy again" : "Click to copy again" };
        row.SetResourceReference(StyleProperty, "RowButton");
        row.Click += (_, _) =>
        {
            CopyAgain(item);
            age.Text = "Copied";
            age.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        };
        return row;
    }

    private static string Preview(Item item) =>
        item.Image != null ? $"Image  {item.Image.PixelWidth} × {item.Image.PixelHeight}"
        : item.Files != null
            ? (item.Files.Length == 1 ? Path.GetFileName(item.Files[0]) : $"{item.Files.Length} files: {string.Join(", ", item.Files.Select(Path.GetFileName))}")
            : string.Join(" ", item.Text!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)); // one line, spaces tidied

    private static string Shorten(string text) => text.Length > 400 ? text[..400] + "…" : text;

    private static string Ago(DateTime at)
    {
        var span = DateTime.Now - at;
        if (span < TimeSpan.FromMinutes(1)) return "now";
        if (span < TimeSpan.FromHours(1)) return $"{(int)span.TotalMinutes} min";
        return at.ToString("t");
    }
}
