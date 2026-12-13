using System.Windows;
using System.Windows.Controls;

namespace Gnisten.Widgets;

/// <summary>Countdown timer widget: presets, start/pause, reset.</summary>
public partial class TimerWidget : UserControl, IIslandWidget
{
    public string Title => "Timer";
    public string Glyph => "\uE916";
    public double ContentHeight => 76;

    public TimerService Timer { get; } = new();

    /// <summary>Raised when the user changes the timer (start, pause, reset, preset).</summary>
    public event Action? Changed;

    /// <summary>Raised once when the countdown reaches zero.</summary>
    public event Action? Finished;

    public TimerWidget()
    {
        InitializeComponent();
        Timer.Finished += () => { Refresh(); Finished?.Invoke(); };
        Refresh();
    }

    /// <summary>Whether there's a timer worth showing in the collapsed island.</summary>
    public bool IsActive => Timer.State != TimerState.Idle;

    public void Tick()
    {
        Timer.Tick();
        Refresh();
    }

    public void Refresh()
    {
        var state = Timer.State;

        TimerText.Text = Format(Timer.Remaining);
        TimerText.SetResourceReference(TextBlock.ForegroundProperty, state switch
        {
            TimerState.Done => "AccentBrush",
            TimerState.Paused => "TextSecondary",
            _ => "TextPrimary",
        });

        (StartIcon.Text, StartLabel.Text) = state switch
        {
            TimerState.Running => ("\uE769", "Pause"),
            TimerState.Paused => ("\uE768", "Resume"),
            TimerState.Done => ("\uE72C", "Restart"),
            _ => ("\uE768", "Start"),
        };
        ResetBtn.IsEnabled = state != TimerState.Idle;
        bool adjustable = state is TimerState.Idle or TimerState.Done;
        AdjustPanel.Visibility = adjustable ? Visibility.Visible : Visibility.Collapsed;
        TimerText.ToolTip = adjustable ? "Scroll to change the length" : null;
    }

    public static string Format(TimeSpan t)
    {
        t = TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string minutes })
            Apply(() => Timer.Start(TimeSpan.FromMinutes(int.Parse(minutes))));
    }

    private const int MaxMinutes = 180;

    /// <summary>Changes the length by whole minutes (1 to 180) while no countdown is running.</summary>
    private void AdjustMinutes(int by)
    {
        if (Timer.State is TimerState.Running or TimerState.Paused) return;
        int minutes = Math.Clamp((int)Math.Round(Timer.Duration.TotalMinutes) + by, 1, MaxMinutes);
        Apply(() => Timer.SetDuration(TimeSpan.FromMinutes(minutes)));
    }

    private void Adjust_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string by }) AdjustMinutes(int.Parse(by));
    }

    private void Time_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        AdjustMinutes(e.Delta > 0 ? 1 : -1);
        e.Handled = true;
    }

    private void StartPause_Click(object sender, RoutedEventArgs e) => Apply(Timer.StartOrPause);

    private void Reset_Click(object sender, RoutedEventArgs e) => Apply(Timer.Reset);

    private void Apply(Action change)
    {
        change();
        Refresh();
        Changed?.Invoke();
    }
}
