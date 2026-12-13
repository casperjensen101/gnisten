using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Gnisten.Controls;

namespace Gnisten.Widgets;

/// <summary>
/// Favourite apps, folders, files and websites as icons, one click to open. Add with + (a file picker
/// that starts in the Start menu's apps) or by dragging things onto the page. Right-click to remove.
/// Kept in %AppData%\Gnisten\launch.txt.
/// </summary>
public sealed class LaunchWidget : UserControl, IIslandWidget
{
    public string Title => "Launch";
    public string Glyph => "\uE8A9";

    private const double TileW = 56, TileH = 60;
    private const int PerRow = 6;
    public double ContentHeight => Math.Clamp((int)Math.Ceiling((_items.Count + 1) / (double)PerRow), 1, 3) * TileH
                                   + (_items.Count == 0 ? 22 : 0);

    /// <summary>Something was opened (the island closes again).</summary>
    public event Action? Launched;

    private sealed record Item(string Target, string Name)
    {
        public bool IsWeb => Target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                             || Target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Gnisten", "launch.txt");

    private readonly List<Item> _items = [];
    private readonly WrapPanel _tiles = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _hint;
    private bool _editing;

    public LaunchWidget()
    {
        try
        {
            if (File.Exists(StorePath))
                foreach (var line in File.ReadAllLines(StorePath))
                {
                    var parts = line.Split('\t');
                    if (parts[0].Length > 0) _items.Add(new Item(parts[0], parts.Length > 1 ? parts[1] : NameFor(parts[0])));
                }
        }
        catch { }

        _hint = new TextBlock
        {
            Text = "Press + to add apps, or drag apps, folders, files or links onto the island",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 4, 0, 0),
        };
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");

        var stack = new StackPanel();
        stack.Children.Add(_tiles);
        stack.Children.Add(_hint);
        Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        Build();
    }

    public void OnClosed()
    {
        if (_editing) { _editing = false; Build(); }
    }

    // ---- Adding by drag and drop (onto the island's Launch drop zone) ----

    public static bool CanAccept(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop) || UrlFrom(data) != null;

    public void AddFrom(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is string[] paths)
            foreach (var path in paths) Add(path, NameFor(path));
        else if (UrlFrom(data) is string url)
            Add(url, NameFor(url));
        Save();
        Build();
    }

    private void Add(string target, string name)
    {
        if (!_items.Any(i => string.Equals(i.Target, target, StringComparison.OrdinalIgnoreCase)))
            _items.Add(new Item(target, name));
    }

    /// <summary>A link dragged from a browser's address bar or page.</summary>
    private static string? UrlFrom(IDataObject data)
    {
        try
        {
            string? text = null;
            if (data.GetDataPresent("UniformResourceLocatorW") && data.GetData("UniformResourceLocatorW") is MemoryStream w)
                text = Encoding.Unicode.GetString(w.ToArray());
            else if (data.GetDataPresent(DataFormats.UnicodeText))
                text = data.GetData(DataFormats.UnicodeText) as string;
            text = text?.Trim('\0', ' ', '\r', '\n');
            return text != null && Uri.TryCreate(text, UriKind.Absolute, out var uri)
                   && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? text : null;
        }
        catch { return null; }
    }

    private static string NameFor(string target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return uri.Host.StartsWith("www.") ? uri.Host[4..] : uri.Host;
        try
        {
            if (Directory.Exists(target)) return Path.GetFileName(target.TrimEnd('\\')) is { Length: > 0 } n ? n : target;
            string ext = Path.GetExtension(target).ToLowerInvariant();
            if (ext == ".exe")
            {
                string? description = FileVersionInfo.GetVersionInfo(target).FileDescription;
                if (!string.IsNullOrWhiteSpace(description)) return description.Trim();
            }
            return ext is ".lnk" or ".url" or ".exe" ? Path.GetFileNameWithoutExtension(target) : Path.GetFileName(target);
        }
        catch { return Path.GetFileName(target); }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            File.WriteAllLines(StorePath, _items.Select(i => i.Target + "\t" + i.Name));
        }
        catch { }
    }

    // ---- Tiles ----

    private void Build()
    {
        _tiles.Children.Clear();
        foreach (var item in _items) _tiles.Children.Add(BuildTile(item));
        _tiles.Children.Add(_editing ? ActionTile("\uE73E", "Done", () => { _editing = false; Build(); })
                                     : ActionTile("\uE710", "Add", AddWithPicker));
        _hint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement BuildTile(Item item)
    {
        FrameworkElement icon;
        if (item.IsWeb)
        {
            var globe = new TextBlock { Text = "\uE774", FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            globe.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            globe.SetResourceReference(TextBlock.ForegroundProperty, "MediaAccent");
            icon = new Grid { Width = 28, Height = 28, Children = { globe } };
        }
        else
        {
            var image = new Image { Source = ShellIcons.For(item.Target), Width = 28, Height = 28 };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            icon = image;
        }

        var content = new Grid();
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(icon);
        stack.Children.Add(Caption(item.Name));
        content.Children.Add(stack);

        if (_editing)
        {
            var badge = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, -2, 0),
                Child = new TextBlock { Text = "\uE711", FontSize = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            badge.SetResourceReference(Border.BackgroundProperty, "TrackBrush");
            ((TextBlock)badge.Child).SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            content.Children.Add(badge);
        }

        var tile = Tile(content);
        tile.ToolTip = _editing ? "Remove " + item.Name : item.Name + "\nRight-click to remove items";
        tile.Click += (_, _) =>
        {
            if (_editing) { _items.Remove(item); Save(); Build(); return; }
            try
            {
                Process.Start(new ProcessStartInfo(item.Target) { UseShellExecute = true });
                Launched?.Invoke();
            }
            catch { tile.ToolTip = "Couldn't open " + item.Target; }
        };
        tile.MouseRightButtonUp += (_, e) => { _editing = !_editing; Build(); e.Handled = true; };
        return tile;
    }

    private Button ActionTile(string glyph, string label, Action onClick)
    {
        var symbol = new TextBlock { Text = glyph, FontSize = 16, Height = 28, Padding = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        symbol.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        symbol.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(symbol);
        var caption = Caption(label);
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        stack.Children.Add(caption);
        var tile = Tile(stack);
        tile.Click += (_, _) => onClick();
        return tile;
    }

    private static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
        Margin = new Thickness(0, 5, 0, 0), MaxWidth = TileW - 6,
    };

    private Button Tile(object content)
    {
        var tile = new Button { Content = content, Width = TileW, Height = TileH, Margin = new Thickness(0, 0, 2, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
        tile.SetResourceReference(StyleProperty, "RowButton");
        return tile;
    }

    private void AddWithPicker()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add to Launch",
            Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.appref-ms|All files|*.*",
            Multiselect = true,
            DereferenceLinks = false, // keep the shortcut, so it opens the app the way the Start menu does
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        foreach (var path in dialog.FileNames) Add(path, NameFor(path));
        Save();
        Build();
    }
}
