using MonkeyBench.Core.Services;
using Xunit;

namespace MonkeyBench.Core.Tests;

public sealed class FrameMetricsAndHistoryTests
{
    [Fact]
    public void FrameMetricsTracker_DetectsSteadyFpsAndOnePercentLowStutters()
    {
        var tracker = new FrameMetricsTracker(100);

        // 99 frames at 100 FPS (10 ms) + 1 severe stutter frame at 20 FPS (50 ms)
        for (int i = 0; i < 99; i++)
        {
            tracker.RecordFrame(0.010);
        }
        tracker.RecordFrame(0.050);

        var snap = tracker.GetSnapshot();
        Assert.Equal(100, snap.TotalFrames);
        Assert.InRange(snap.OnePercentLowFps, 19.5, 20.5);
        Assert.True(snap.AverageFps > 90.0);
        Assert.Equal(50.0, snap.CurrentFrametimeMs, 2);

        tracker.Reset();
        Assert.Equal(0, tracker.GetSnapshot().TotalFrames);
    }

    [Fact]
    public void TelemetryHistoryBuffer_RollsOverPreservingChronologicalOrder()
    {
        var buf = new TelemetryHistoryBuffer(3);
        buf.Push(50f, 55f, 30f);
        buf.Push(60f, 65f, 60f);
        buf.Push(70f, 75f, 90f);
        buf.Push(80f, 85f, 120f);

        Assert.Equal(3, buf.Count);
        Assert.Equal(new[] { 60f, 70f, 80f }, buf.CpuTemp);
        Assert.Equal(new[] { 65f, 75f, 85f }, buf.GpuTemp);
        Assert.Equal(new[] { 60f, 90f, 120f }, buf.Fps);

        buf.Clear();
        Assert.Equal(0, buf.Count);
    }
}
