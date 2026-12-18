using LibreHardwareMonitor.Hardware;

namespace MonkeyBench.Telemetry;

internal readonly record struct SensorReading(
    float? CpuLoadPercent,
    float? CpuClockMhz,
    float? CpuTempC,
    float? CpuDistToTjMaxC,
    float? CpuPowerWatts,
    bool CpuProchot,
    float? GpuLoadPercent,
    float? GpuCoreClockMhz,
    float? GpuMemoryClockMhz,
    float? GpuTempC,
    float? GpuHotSpotTempC,
    float? GpuPowerWatts,
    ulong? GpuVramUsedBytes,
    ulong? GpuVramTotalBytes,
    bool GpuThrottle,
    int? FanRpm);

internal sealed class HardwareSensorReader : IDisposable
{
    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);

        public void VisitHardware(IHardware hardware)
        {
            try
            {
                hardware.Update();
                foreach (IHardware sub in hardware.SubHardware)
                {
                    sub.Accept(this);
                }
            }
            catch
            {
                // Ignore individual hardware read failures (e.g. WinPE / restricted EC).
            }
        }

        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }

    private readonly UpdateVisitor _visitor = new();
    private Computer? _computer;
    private bool _disposed;

    public bool IsInitialized => _computer is not null;

    public void TryInitialize()
    {
        if (_computer is not null || _disposed) return;

        try
        {
            var computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMotherboardEnabled = true,
                IsControllerEnabled = true,
                IsMemoryEnabled = false,
                IsNetworkEnabled = false,
                IsStorageEnabled = false,
                IsBatteryEnabled = false
            };

            computer.Open();
            _computer = computer;
        }
        catch
        {
            // Keep running cleanly with Win32-only telemetry if kernel driver/sensors are unavailable.
            _computer = null;
        }
    }

    public SensorReading Sample(string? activeGpuName)
    {
        if (_computer is null)
        {
            return default;
        }

        try
        {
            _computer.Accept(_visitor);
        }
        catch
        {
            return default;
        }

        float? cpuLoad = null;
        float? cpuClockMax = null;
        float? cpuTempPkg = null;
        float? cpuTempFallback = null;
        float? cpuDistTjMax = null;
        float? cpuPower = null;
        bool cpuProchot = false;

        IHardware? selectedGpu = SelectMatchingGpu(activeGpuName);
        float? gpuLoad = null;
        float? gpuCoreClk = null;
        float? gpuMemClk = null;
        float? gpuTemp = null;
        float? gpuHotSpot = null;
        float? gpuPower = null;
        ulong? gpuVramUsed = null;
        ulong? gpuVramTotal = null;
        bool gpuThrottle = false;

        int? fanRpm = null;

        foreach (IHardware hw in _computer.Hardware)
        {
            if (hw.HardwareType == HardwareType.Cpu)
            {
                foreach (ISensor s in EnumerateSensors(hw))
                {
                    if (!s.Value.HasValue || float.IsNaN(s.Value.Value)) continue;
                    float val = s.Value.Value;
                    string name = s.Name;

                    switch (s.SensorType)
                    {
                        case SensorType.Load when name.Contains("Total", StringComparison.OrdinalIgnoreCase):
                            cpuLoad = val;
                            break;

                        case SensorType.Clock when !name.Contains("Bus", StringComparison.OrdinalIgnoreCase) && val > 100f:
                            cpuClockMax = cpuClockMax.HasValue ? MathF.Max(cpuClockMax.Value, val) : val;
                            break;

                        case SensorType.Temperature:
                            if (name.Contains("Distance", StringComparison.OrdinalIgnoreCase) && name.Contains("TjMax", StringComparison.OrdinalIgnoreCase))
                            {
                                cpuDistTjMax = cpuDistTjMax.HasValue ? MathF.Min(cpuDistTjMax.Value, val) : val;
                            }
                            else if (name.Contains("Package", StringComparison.OrdinalIgnoreCase)
                                || name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                                || name.Contains("Tdie", StringComparison.OrdinalIgnoreCase)
                                || name.Contains("Core Average", StringComparison.OrdinalIgnoreCase))
                            {
                                cpuTempPkg = val;
                            }
                            else if (val > 5f && val < 130f)
                            {
                                cpuTempFallback = cpuTempFallback.HasValue ? MathF.Max(cpuTempFallback.Value, val) : val;
                            }
                            break;

                        case SensorType.Power when name.Contains("Package", StringComparison.OrdinalIgnoreCase) && val > 0.1f:
                            cpuPower = val;
                            break;

                        case SensorType.Factor when name.Contains("PROCHOT", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Thermal", StringComparison.OrdinalIgnoreCase):
                            if (val > 0.5f) cpuProchot = true;
                            break;
                    }
                }
            }
            else if (hw == selectedGpu)
            {
                foreach (ISensor s in EnumerateSensors(hw))
                {
                    if (!s.Value.HasValue || float.IsNaN(s.Value.Value)) continue;
                    float val = s.Value.Value;
                    string name = s.Name;

                    switch (s.SensorType)
                    {
                        case SensorType.Load when name.Contains("Core", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase):
                            gpuLoad = gpuLoad.HasValue ? MathF.Max(gpuLoad.Value, val) : val;
                            break;

                        case SensorType.Clock when name.Contains("Core", StringComparison.OrdinalIgnoreCase) && val > 50f:
                            gpuCoreClk = val;
                            break;

                        case SensorType.Clock when name.Contains("Memory", StringComparison.OrdinalIgnoreCase) && val > 50f:
                            gpuMemClk = val;
                            break;

                        case SensorType.Temperature when (name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("HotSpot", StringComparison.OrdinalIgnoreCase)) && val is > 5f and < 130f:
                            gpuHotSpot = val;
                            break;

                        case SensorType.Temperature when (name.Contains("Core", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("GPU", StringComparison.OrdinalIgnoreCase)) && val is > 5f and < 130f:
                            gpuTemp ??= val;
                            break;

                        case SensorType.Power when (name.Contains("Package", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Core", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("GPU", StringComparison.OrdinalIgnoreCase)) && val > 0.1f:
                            gpuPower ??= val;
                            break;

                        case SensorType.SmallData when name.Contains("Memory Used", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Dedicated Memory Used", StringComparison.OrdinalIgnoreCase):
                            gpuVramUsed = (ulong)(Math.Max(0f, val) * 1024f * 1024f);
                            break;

                        case SensorType.SmallData when name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase):
                            gpuVramTotal = (ulong)(Math.Max(0f, val) * 1024f * 1024f);
                            break;

                        case SensorType.Fan when val >= 100f:
                            fanRpm ??= (int)MathF.Round(val);
                            break;

                        case SensorType.Factor when name.Contains("Throttle", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Thermal", StringComparison.OrdinalIgnoreCase):
                            if (val > 0.5f) gpuThrottle = true;
                            break;
                    }
                }
            }
            else if (hw.HardwareType is HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController)
            {
                foreach (ISensor s in EnumerateSensors(hw))
                {
                    if (s.SensorType == SensorType.Fan && s.Value is >= 100f and < 20000f)
                    {
                        fanRpm ??= (int)MathF.Round(s.Value.Value);
                    }
                }
            }
        }

        return new SensorReading(
            CpuLoadPercent: cpuLoad,
            CpuClockMhz: cpuClockMax,
            CpuTempC: cpuTempPkg ?? cpuTempFallback,
            CpuDistToTjMaxC: cpuDistTjMax,
            CpuPowerWatts: cpuPower,
            CpuProchot: cpuProchot,
            GpuLoadPercent: gpuLoad,
            GpuCoreClockMhz: gpuCoreClk,
            GpuMemoryClockMhz: gpuMemClk,
            GpuTempC: gpuTemp,
            GpuHotSpotTempC: gpuHotSpot,
            GpuPowerWatts: gpuPower,
            GpuVramUsedBytes: gpuVramUsed,
            GpuVramTotalBytes: gpuVramTotal,
            GpuThrottle: gpuThrottle,
            FanRpm: fanRpm);
    }

    private IHardware? SelectMatchingGpu(string? activeGpuName)
    {
        if (_computer is null) return null;

        IHardware? firstGpu = null;
        foreach (IHardware hw in _computer.Hardware)
        {
            if (hw.HardwareType is not (HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel))
            {
                continue;
            }

            firstGpu ??= hw;
            if (!string.IsNullOrWhiteSpace(activeGpuName)
                && (hw.Name.Contains(activeGpuName, StringComparison.OrdinalIgnoreCase)
                    || activeGpuName.Contains(hw.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return hw;
            }
        }

        return firstGpu;
    }

    private static IEnumerable<ISensor> EnumerateSensors(IHardware hw)
    {
        foreach (ISensor s in hw.Sensors)
        {
            yield return s;
        }

        foreach (IHardware sub in hw.SubHardware)
        {
            foreach (ISensor s in EnumerateSensors(sub))
            {
                yield return s;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _computer?.Close();
        }
        catch
        {
            // Ignore shutdown errors.
        }
        _computer = null;
    }
}
