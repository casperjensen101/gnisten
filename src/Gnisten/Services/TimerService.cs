namespace Gnisten;

public enum TimerState { Idle, Running, Paused, Done }

/// <summary>A countdown timer. Call <see cref="Tick"/> regularly; it raises <see cref="Finished"/> once at zero.</summary>
public sealed class TimerService
{
    private DateTime _endsAt;
    private TimeSpan _pausedRemaining;

    public TimeSpan Duration { get; private set; } = TimeSpan.FromMinutes(5);
    public TimerState State { get; private set; } = TimerState.Idle;
    public event Action? Finished;

    public TimeSpan Remaining => State switch
    {
        TimerState.Running => _endsAt > DateTime.Now ? _endsAt - DateTime.Now : TimeSpan.Zero,
        TimerState.Paused => _pausedRemaining,
        TimerState.Done => TimeSpan.Zero,
        _ => Duration,
    };

    public void Start(TimeSpan duration)
    {
        Duration = duration;
        _endsAt = DateTime.Now + duration;
        State = TimerState.Running;
    }

    public void StartOrPause()
    {
        switch (State)
        {
            case TimerState.Running:
                _pausedRemaining = Remaining;
                State = TimerState.Paused;
                break;
            case TimerState.Paused:
                _endsAt = DateTime.Now + _pausedRemaining;
                State = TimerState.Running;
                break;
            default:
                Start(Duration);
                break;
        }
    }

    public void Reset() => State = TimerState.Idle;

    /// <summary>Sets the length for the next start. Ignored while a countdown is running or paused.</summary>
    public void SetDuration(TimeSpan duration)
    {
        if (State is TimerState.Running or TimerState.Paused) return;
        Duration = duration;
        State = TimerState.Idle;
    }

    public void Tick()
    {
        if (State == TimerState.Running && DateTime.Now >= _endsAt)
        {
            State = TimerState.Done;
            Finished?.Invoke();
        }
    }
}
