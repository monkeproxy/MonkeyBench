using MonkeyBench.Core.Models;

namespace MonkeyBench.Core.Services;

public sealed class SessionTimer
{
    private readonly TimeProvider _timeProvider;
    private TimeSpan _accumulated = TimeSpan.Zero;
    private long _startedTimestamp;

    public SessionTimer(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public SessionRunState State { get; private set; } = SessionRunState.Stopped;

    public TimeSpan Elapsed
    {
        get
        {
            if (State == SessionRunState.Running)
            {
                return _accumulated + _timeProvider.GetElapsedTime(_startedTimestamp);
            }

            return _accumulated;
        }
    }

    public void Start()
    {
        if (State == SessionRunState.Running)
        {
            return;
        }

        _startedTimestamp = _timeProvider.GetTimestamp();
        State = SessionRunState.Running;
    }

    public void Pause()
    {
        if (State != SessionRunState.Running)
        {
            return;
        }

        _accumulated += _timeProvider.GetElapsedTime(_startedTimestamp);
        State = SessionRunState.Paused;
    }

    public void Stop()
    {
        _accumulated = TimeSpan.Zero;
        _startedTimestamp = 0;
        State = SessionRunState.Stopped;
    }

    public void Reset()
    {
        _accumulated = TimeSpan.Zero;
        if (State == SessionRunState.Running)
        {
            _startedTimestamp = _timeProvider.GetTimestamp();
        }
    }

    public string FormatElapsed()
    {
        TimeSpan e = Elapsed;
        int totalHours = (int)e.TotalHours;
        return $"{totalHours:00}:{e.Minutes:00}:{e.Seconds:00}";
    }
}
