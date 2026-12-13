using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Gnisten.Widgets;

/// <summary>
/// A shelf for files: drop files or folders on the island to park them, then click to open or drag
/// them out into any app. Only the paths are kept (in %AppData%\Gnisten\shelf.txt); nothing is copied.
/// </summary>
public sealed class ShelfWidget : UserControl, IIslandWidget
{
    public string Title => "Shelf";
    public string Glyph => "\uE7B8";

    private const double RowH = 34;
    public double ContentHeight => Math.Clamp(_paths.Count, 2, 5) * RowH;

    private static readonly string ShelfPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Gnisten", "shelf.txt");

    private readonly List<string> _paths = [];
    private readonly StackPanel _rows = new();
    private readonly Border _dropZone;
    private readonly TextBlock _dropText, _dropIcon, _dropDetail;
    private Point _pressAt;
    private string? _pressed;

    public ShelfWidget()
    {
        try
        {
            if (File.Exists(ShelfPath))
                _paths.AddRange(File.ReadAllLines(ShelfPath).Where(p => File.Exists(p) || Directory.Exists(p)).Distinct());
        }
        catch { }

        _dropIcon = new TextBlock { Text = "\uE896", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center }; // download arrow
        _dropIcon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        _dropText = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        _dropDetail = new TextBlock { FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        _dropDetail.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
        var dropContent = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        dropContent.Children.Add(_dropIcon);
        dropContent.Children.Add(_dropText);
        dropContent.Children.Add(_dropDetail);
        _dropZone = new Border
        {
            Child = dropContent,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1.5),
            Visibility = Visibility.Collapsed,
        };
        _dropZone.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");

        var grid = new Grid();
        grid.Children.Add(new ScrollViewer
        {
            Content = _rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            PanningMode = PanningMode.VerticalOnly,
            Focusable = false,
        });
        grid.Children.Add(_dropZone);
        Content = grid;
        Build();
    }

    public int Count => _paths.Count;

    public void OnOpened() => Prune();

    /// <summary>Shows the drop zone (in the cover colour) while files are being dragged over the island.</summary>
    public void SetDropHighlight(bool on, int count = 0)
    {
        if (on)
        {
            _dropZone.SetResourceReference(Border.BorderBrushProperty, "MediaAccent");
            _dropZone.SetResourceReference(Border.BackgroundProperty, "SubtleFill");
            _dropIcon.SetResourceReference(TextBlock.ForegroundProperty, "MediaAccent");
            _dropText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            _dropText.Text = "Drop to save to Shelf";
            _dropDetail.Text = count > 1 ? $"{count} items \u00B7 they stay where they are, only links are kept" : "Stays where it is, only a link is kept";
            _dropZone.Visibility = Visibility.Visible;
        }
        else
        {
            _dropZone.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");
            _dropZone.Background = null;
            _dropIcon.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            _dropText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            _dropText.Text = "Drag files onto the island to keep them handy";
            _dropDetail.Text = "";
            _dropZone.Visibility = _paths.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public void Add(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            if (!_paths.Contains(path, StringComparer.OrdinalIgnoreCase)) _paths.Add(path);
        Save();
        Build();
    }

    private void Remove(string path)
    {
        _paths.Remove(path);
        Save();
        Build();
    }

    /// <summary>Drops entries whose file was moved or deleted since.</summary>
    private void Prune()
    {
        int before = _paths.Count;
        _paths.RemoveAll(p => !File.Exists(p) && !Directory.Exists(p));
        if (_paths.Count != before) Save();
        Build();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ShelfPath)!);
            File.WriteAllLines(ShelfPath, _paths);
        }
        catch { }
    }

    private void Build()
    {
        _rows.Children.Clear();
        foreach (var path in _paths) _rows.Children.Add(BuildRow(path));
        SetDropHighlight(false);
    }

    private FrameworkElement BuildRow(string path)
    {
        bool isFolder = Directory.Exists(path);
        string name = Path.GetFileName(path.TrimEnd('\\'));
        if (string.IsNullOrEmpty(name)) name = path;

        var icon = new Image { Source = Gnisten.Controls.ShellIcons.For(path), Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0) };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);

        var title = new TextBlock { Text = name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        var detail = new TextBlock { Text = isFolder ? "Folder" : Size(path), FontSize = 10 };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(title);
        text.Children.Add(detail);

        var remove = new Button { Content = "\uE711", Width = 24, Height = 24, FontSize = 10, ToolTip = "Remove from shelf" };
        remove.SetResourceReference(StyleProperty, "SubtleButton");
        remove.Click += (_, e) => { Remove(path); e.Handled = true; };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(remove, 2);
        grid.Children.Add(remove);

        var row = new Button { Content = grid, Height = RowH, ToolTip = path + "\nClick to open, or drag it into an app" };
        row.SetResourceReference(StyleProperty, "RowButton");

        // Press and move: drag the file out. Press and release without moving: open it.
        row.PreviewMouseLeftButtonDown += (_, e) => { _pressAt = e.GetPosition(this); _pressed = path; };
        row.PreviewMouseMove += (_, e) =>
        {
            if (_pressed != path || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - _pressAt;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            _pressed = null;
            DragOut(row, path);
        };
        row.Click += (_, _) =>
        {
            if (_pressed != path) return;
            _pressed = null;
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
        };
        return row;
    }

    private void DragOut(DependencyObject source, string path)
    {
        var data = new DataObject(DataFormats.FileDrop, new[] { path });
        DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        if (!File.Exists(path) && !Directory.Exists(path)) Remove(path); // it was moved somewhere else
    }

    private static string Size(string path)
    {
        try
        {
            double bytes = new FileInfo(path).Length;
            string[] units = ["B", "KB", "MB", "GB"];
            int unit = 0;
            while (bytes >= 1024 && unit < units.Length - 1) { bytes /= 1024; unit++; }
            return unit == 0 ? $"{bytes:0} B" : $"{bytes:0.#} {units[unit]}";
        }
        catch { return ""; }
    }
}
