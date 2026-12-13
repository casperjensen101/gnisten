using System.Windows.Controls;
using System.Windows.Media;

namespace Gnisten.Widgets;

/// <summary>CPU, memory and network at a glance. Samples once a second, open or not, so the trend is ready.</summary>
public partial class StatsWidget : UserControl, IIslandWidget
{
    public string Title => "System";
    public string Glyph => "\uE9D9";
    public double ContentHeight => 84;

    private const int HistoryLength = 60; // one minute of CPU history

    private static readonly SolidColorBrush Warning = Frozen(0xFC, 0xE1, 0x00);  // Windows 11 caution (dark)
    private static readonly SolidColorBrush Critical = Frozen(0xFF, 0x99, 0xA4); // Windows 11 critical (dark)

    private readonly SystemSampler _sampler = new();
    private readonly Queue<double> _cpuHistory = new(), _memHistory = new(), _downHistory = new();
    private bool _open;
    private int _ticks;

    public StatsWidget()
    {
        InitializeComponent();
        _sampler.Sample(); // prime the counters so the first real sample has a baseline
    }

    public void OnOpened()
    {
        _open = true;
        Render();
    }

    public void OnClosed() => _open = false;

    /// <summary>The latest readings (also shown in the pill, if chosen there).</summary>
    internal SystemSampler Sampler => _sampler;

    public void Tick()
    {
        if (++_ticks % 4 != 0) return; // every second

        _sampler.Sample();
        Push(_cpuHistory, _sampler.CpuPercent);
        Push(_memHistory, _sampler.MemoryPercent);
        Push(_downHistory, _sampler.DownBytesPerSec);

        if (_open) Render();
    }

    private void Render()
    {
        CpuText.Text = $"{_sampler.CpuPercent:0}%";
        CpuSpark.SetValues(_cpuHistory);
        CpuTile.ToolTip = $"CPU {_sampler.CpuPercent:0}% · last minute";

        double mem = _sampler.MemoryPercent;
        MemText.Text = $"{mem:0}%";
        MemDetail.Text = $"{_sampler.MemoryUsedGb:0.0} of {_sampler.MemoryTotalGb:0} GB";
        MemSpark.SetValues(_memHistory);
        // Running low on memory: the value turns caution yellow, then critical red.
        if (mem >= 95) MemText.Foreground = Critical;
        else if (mem >= 85) MemText.Foreground = Warning;
        else MemText.ClearValue(TextBlock.ForegroundProperty);
        MemTile.ToolTip = $"Memory {_sampler.MemoryUsedGb:0.0} GB of {_sampler.MemoryTotalGb:0.0} GB in use";

        DownText.Text = FormatSpeed(_sampler.DownBytesPerSec);
        UpText.Text = FormatSpeed(_sampler.UpBytesPerSec) + " up";
        NetSpark.SetValues(_downHistory);
        NetTile.ToolTip = $"Download {DownText.Text} · Upload {FormatSpeed(_sampler.UpBytesPerSec)} · last minute";
    }

    private static void Push(Queue<double> history, double value)
    {
        history.Enqueue(value);
        while (history.Count > HistoryLength) history.Dequeue();
    }

    public static string FormatSpeed(double bytesPerSec) =>
        bytesPerSec >= 1024 * 1024 ? $"{bytesPerSec / (1024 * 1024):0.0} MB/s" : $"{bytesPerSec / 1024:0} KB/s";

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
