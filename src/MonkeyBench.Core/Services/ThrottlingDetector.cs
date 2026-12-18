using MonkeyBench.Core.Models;

namespace MonkeyBench.Core.Services;

public sealed class ThrottlingDetector
{
    private float _peakCpuClockMhz;
    private float _peakGpuClockMhz;
    private int _sustainedDropTicks;
    private bool _wasActive;

    public ThrottlingLevel CurrentLevel { get; private set; } = ThrottlingLevel.Normal;
    public string? CurrentReason { get; private set; }
    public int EventCount { get; private set; }

    public (ThrottlingLevel Level, string? Reason, int EventCount) Evaluate(
        float? cpuLoadPercent,
        float? cpuClockMhz,
        float? cpuTempC,
        float? cpuDistToTjMaxC,
        bool hardwareProchotFlag,
        float? gpuLoadPercent,
        float? gpuClockMhz,
        float? gpuTempC,
        bool gpuHardwareThrottleFlag)
    {
        if (cpuClockMhz is > 400f && cpuLoadPercent is >= 40f)
        {
            if (cpuClockMhz.Value > _peakCpuClockMhz)
            {
                _peakCpuClockMhz = cpuClockMhz.Value;
            }
        }

        if (gpuClockMhz is > 200f && gpuLoadPercent is >= 50f)
        {
            if (gpuClockMhz.Value > _peakGpuClockMhz)
            {
                _peakGpuClockMhz = gpuClockMhz.Value;
            }
        }

        bool heuristicCpuThrottle = false;
        if (_peakCpuClockMhz > 1000f
            && cpuClockMhz.HasValue
            && cpuLoadPercent is >= 65f
            && cpuTempC is >= 86f
            && cpuClockMhz.Value <= _peakCpuClockMhz * 0.78f)
        {
            _sustainedDropTicks++;
            if (_sustainedDropTicks >= 2)
            {
                heuristicCpuThrottle = true;
            }
        }
        else
        {
            _sustainedDropTicks = 0;
        }

        bool criticalTemp = (cpuTempC is >= 95f)
            || (cpuDistToTjMaxC.HasValue && cpuDistToTjMaxC.Value <= 3f)
            || (gpuTempC is >= 90f);

        bool active = hardwareProchotFlag || gpuHardwareThrottleFlag || heuristicCpuThrottle || criticalTemp;
        bool warning = !active && ((cpuTempC is >= 84f) || (gpuTempC is >= 82f) || (cpuDistToTjMaxC.HasValue && cpuDistToTjMaxC.Value <= 10f));

        if (active)
        {
            CurrentLevel = ThrottlingLevel.Active;
            CurrentReason = hardwareProchotFlag
                ? "PROCHOT"
                : gpuHardwareThrottleFlag
                    ? "GPU Thermal/Power"
                    : heuristicCpuThrottle
                        ? "Queda de Clock sob Carga"
                        : "Temperatura Crítica";

            if (!_wasActive)
            {
                EventCount++;
            }
        }
        else if (warning)
        {
            CurrentLevel = ThrottlingLevel.Warning;
            CurrentReason = "Temp. Elevada";
        }
        else
        {
            CurrentLevel = ThrottlingLevel.Normal;
            CurrentReason = null;
        }

        _wasActive = active;
        return (CurrentLevel, CurrentReason, EventCount);
    }

    public void Reset()
    {
        _peakCpuClockMhz = 0f;
        _peakGpuClockMhz = 0f;
        _sustainedDropTicks = 0;
        _wasActive = false;
        CurrentLevel = ThrottlingLevel.Normal;
        CurrentReason = null;
        EventCount = 0;
    }
}
