using System.Windows;
using System.Windows.Media;

namespace Gnisten.Controls;

/// <summary>
/// A tiny trend line: a faint baseline, the history as a soft accent area under a thin line,
/// and the latest point as an accent dot. Plotted against a fixed <see cref="Maximum"/> so the
/// scale doesn't jump, or with <see cref="AutoScale"/> against the largest recent value
/// (for things without a natural ceiling, like network speed).
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    private double[] _values = [];

    public double Maximum { get; set; } = 100;

    /// <summary>Scale to the largest value shown (at least <see cref="AutoScaleFloor"/>) instead of <see cref="Maximum"/>.</summary>
    public bool AutoScale { get; set; }

    /// <summary>Smallest ceiling when auto-scaling, so near-idle noise doesn't fill the whole height.</summary>
    public double AutoScaleFloor { get; set; } = 100 * 1024;

    public void SetValues(IEnumerable<double> values)
    {
        _values = values.ToArray();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        const double pad = 3; // room for the end dot
        double w = ActualWidth - 2 * pad, h = ActualHeight - 2 * pad;
        double max = AutoScale ? Math.Max(AutoScaleFloor, _values.DefaultIfEmpty(0).Max() * 1.15) : Maximum;
        double baseline = pad + h;

        var track = TryFindResource("TrackBrush") as Brush ?? Brushes.DimGray;
        dc.DrawRectangle(track, null, new Rect(0, baseline, ActualWidth, 1));
        if (_values.Length < 2) return;

        Point At(int i) => new(
            pad + w * i / (_values.Length - 1),
            pad + h * (1 - Math.Clamp(_values[i] / max, 0, 1)));

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(At(0), isFilled: false, isClosed: false);
            for (int i = 1; i < _values.Length; i++) ctx.LineTo(At(i), isStroked: true, isSmoothJoin: true);
        }
        line.Freeze();

        var area = new StreamGeometry();
        using (var ctx = area.Open())
        {
            ctx.BeginFigure(new Point(At(0).X, baseline), isFilled: true, isClosed: true);
            for (int i = 0; i < _values.Length; i++) ctx.LineTo(At(i), isStroked: false, isSmoothJoin: false);
            ctx.LineTo(new Point(At(_values.Length - 1).X, baseline), isStroked: false, isSmoothJoin: false);
        }
        area.Freeze();

        var accent = TryFindResource("AccentBrush") as Brush ?? Brushes.DeepSkyBlue;
        dc.PushOpacity(0.18);
        dc.DrawGeometry(accent, null, area);
        dc.Pop();

        var pen = new Pen(accent, 1.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.PushOpacity(0.7);
        dc.DrawGeometry(null, pen, line);
        dc.Pop();
        dc.DrawEllipse(accent, null, At(_values.Length - 1), 2.5, 2.5);
    }
}
