using MonkeyBench.Core.Models;

namespace MonkeyBench.Core.Services;

public sealed class FrameMetricsTracker
{
    private readonly double[] _frameTimesMs;
    private readonly double[] _scratchSorted;
    private int _writeIndex;
    private int _count;

    private double _minFps = double.MaxValue;
    private double _maxFps;
    private double _totalSeconds;
    private long _totalFrames;
    private double _currentFrametimeMs;

    public FrameMetricsTracker(int windowCapacity = 300)
    {
        if (windowCapacity < 10)
        {
            throw new ArgumentOutOfRangeException(nameof(windowCapacity));
        }

        _frameTimesMs = new double[windowCapacity];
        _scratchSorted = new double[windowCapacity];
    }

    public void RecordFrame(double deltaSeconds)
    {
        if (deltaSeconds <= 0.0 || double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds))
        {
            return;
        }

        double frametimeMs = deltaSeconds * 1000.0;
        _currentFrametimeMs = frametimeMs;
        _frameTimesMs[_writeIndex] = frametimeMs;
        _writeIndex = (_writeIndex + 1) % _frameTimesMs.Length;
        if (_count < _frameTimesMs.Length)
        {
            _count++;
        }

        _totalFrames++;
        _totalSeconds += deltaSeconds;

        double instantFps = 1000.0 / frametimeMs;
        if (_totalFrames > 5)
        {
            if (instantFps < _minFps) _minFps = instantFps;
            if (instantFps > _maxFps) _maxFps = instantFps;
        }
    }

    public FrameMetricsSnapshot GetSnapshot()
    {
        if (_count == 0)
        {
            return default;
        }

        // Smooth current FPS over the most recent 15 frames (or fewer if warming up).
        int recentN = Math.Min(_count, 15);
        double recentSumMs = 0.0;
        for (int i = 0; i < recentN; i++)
        {
            int idx = (_writeIndex - 1 - i + _frameTimesMs.Length) % _frameTimesMs.Length;
            recentSumMs += _frameTimesMs[idx];
        }

        double currentFps = recentSumMs > 0.0 ? (recentN * 1000.0) / recentSumMs : 0.0;
        double avgFps = _totalSeconds > 0.0 ? _totalFrames / _totalSeconds : currentFps;

        // 1% Low: average of the slowest 1% frame times in the rolling window (min 1 frame).
        Array.Copy(_frameTimesMs, _scratchSorted, _count);
        Array.Sort(_scratchSorted, 0, _count);
        int slowestCount = Math.Max(1, (int)Math.Ceiling(_count * 0.01));
        double slowestSumMs = 0.0;
        for (int i = _count - slowestCount; i < _count; i++)
        {
            slowestSumMs += _scratchSorted[i];
        }

        double avgSlowestMs = slowestSumMs / slowestCount;
        double onePercentLow = avgSlowestMs > 0.0 ? 1000.0 / avgSlowestMs : 0.0;

        double minFps = _minFps == double.MaxValue ? currentFps : _minFps;
        double maxFps = _maxFps <= 0.0 ? currentFps : _maxFps;

        return new FrameMetricsSnapshot(
            CurrentFps: currentFps,
            MinFps: minFps,
            MaxFps: maxFps,
            AverageFps: avgFps,
            OnePercentLowFps: onePercentLow,
            CurrentFrametimeMs: _currentFrametimeMs,
            TotalFrames: _totalFrames);
    }

    public void Reset()
    {
        Array.Clear(_frameTimesMs);
        _writeIndex = 0;
        _count = 0;
        _minFps = double.MaxValue;
        _maxFps = 0.0;
        _totalSeconds = 0.0;
        _totalFrames = 0;
        _currentFrametimeMs = 0.0;
    }
}
