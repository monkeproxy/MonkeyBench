using MonkeyBench.Core.Models;
using MonkeyBench.Core.Services;
using Xunit;

namespace MonkeyBench.Core.Tests;

public sealed class SessionTimerTests
{
    private sealed class FakeTimeProvider : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan span) => _ticks += span.Ticks;
    }

    [Fact]
    public void StartPauseResumeStop_TracksElapsedAccurately()
    {
        var clock = new FakeTimeProvider();
        var timer = new SessionTimer(clock);

        Assert.Equal(SessionRunState.Stopped, timer.State);
        Assert.Equal("00:00:00", timer.FormatElapsed());

        timer.Start();
        clock.Advance(TimeSpan.FromSeconds(75));
        Assert.Equal(SessionRunState.Running, timer.State);
        Assert.Equal("00:01:15", timer.FormatElapsed());

        timer.Pause();
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(SessionRunState.Paused, timer.State);
        Assert.Equal("00:01:15", timer.FormatElapsed());

        timer.Start();
        clock.Advance(TimeSpan.FromHours(26) + TimeSpan.FromMinutes(4));
        Assert.Equal("26:05:15", timer.FormatElapsed());

        timer.Reset();
        Assert.Equal(SessionRunState.Running, timer.State);
        Assert.Equal("00:00:00", timer.FormatElapsed());

        timer.Stop();
        Assert.Equal(SessionRunState.Stopped, timer.State);
        Assert.Equal("00:00:00", timer.FormatElapsed());
    }
}
