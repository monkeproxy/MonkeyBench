using System.Runtime.InteropServices;
using MonkeyBench.Core.Models;
using MonkeyBench.Core.Services;
using MonkeyBench.Telemetry.Native;

namespace MonkeyBench.Telemetry;

public sealed class BasicTelemetryService : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _workerThread;
    private readonly HardwareSensorReader _sensors = new();
    private readonly AcpiThermalReader _acpiThermal = new();
    private readonly ThrottlingDetector _throttling = new();

    private volatile HardwareSnapshot _currentSnapshot = HardwareSnapshot.Empty;
    private Func<(ulong UsedBytes, ulong TotalBytes)?>? _vramProvider;
    private volatile string? _activeGpuName;

    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasCpuSample;

    private float? _cpuTempMin;
    private float? _cpuTempMax;
    private float? _gpuTempMin;
    private float? _gpuTempMax;
    private bool _disposed;

    public BasicTelemetryService()
    {
        Identity = SystemIdentityReader.Read();
        _workerThread = new Thread(PollLoop)
        {
            Name = "MonkeyBench.Telemetry",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
        };
    }

    public SystemIdentity Identity { get; }

    public HardwareSnapshot CurrentSnapshot => _currentSnapshot;

    public void SetVramProvider(Func<(ulong UsedBytes, ulong TotalBytes)?>? provider)
    {
        _vramProvider = provider;
    }

    public void SetActiveGpuName(string? gpuName)
    {
        _activeGpuName = gpuName;
        _gpuTempMin = null;
        _gpuTempMax = null;
    }

    public void ResetSessionStats()
    {
        _cpuTempMin = null;
        _cpuTempMax = null;
        _gpuTempMin = null;
        _gpuTempMax = null;
        _throttling.Reset();
    }

    public static ulong GetAvailablePhysicalRamBytes()
    {
        var mem = new Win32SystemNative.MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<Win32SystemNative.MemoryStatusEx>()
        };
        return Win32SystemNative.GlobalMemoryStatusEx(ref mem) ? mem.AvailPhys : 0;
    }

    public void Start()
    {
        if (!_workerThread.IsAlive)
        {
            SampleOnce(includeSensors: false);
            _workerThread.Start();
        }
    }

    private void PollLoop()
    {
        // Initialize LibreHardwareMonitorLib off the UI thread so startup is instant!
        _sensors.TryInitialize();

        while (!_cts.IsCancellationRequested)
        {
            try
            {
                SampleOnce(includeSensors: true);
            }
            catch
            {
                // Keep telemetry loop resilient even if a sensor fails.
            }

            _cts.Token.WaitHandle.WaitOne(1000);
        }
    }

    private void SampleOnce(bool includeSensors)
    {
        float? win32CpuLoad = SampleCpuLoadPercent();
        float? win32CpuClock = SampleWin32CpuClockMhz();
        (ulong ramUsed, ulong ramTotal) = SampleRam();
        BatteryStatus battery = SampleBattery();

        SensorReading sr = includeSensors ? _sensors.Sample(_activeGpuName) : default;

        float? cpuLoad = win32CpuLoad ?? sr.CpuLoadPercent;
        float? cpuClock = sr.CpuClockMhz ?? win32CpuClock;
        float? cpuTemp = sr.CpuTempC ?? (includeSensors ? _acpiThermal.TryReadTemperatureCelsius() : null);
        if (cpuTemp.HasValue)
        {
            _cpuTempMin = _cpuTempMin.HasValue ? MathF.Min(_cpuTempMin.Value, cpuTemp.Value) : cpuTemp.Value;
            _cpuTempMax = _cpuTempMax.HasValue ? MathF.Max(_cpuTempMax.Value, cpuTemp.Value) : cpuTemp.Value;
        }

        float? gpuTemp = sr.GpuTempC;
        if (gpuTemp.HasValue)
        {
            _gpuTempMin = _gpuTempMin.HasValue ? MathF.Min(_gpuTempMin.Value, gpuTemp.Value) : gpuTemp.Value;
            _gpuTempMax = _gpuTempMax.HasValue ? MathF.Max(_gpuTempMax.Value, gpuTemp.Value) : gpuTemp.Value;
        }

        ulong? vramUsed = sr.GpuVramUsedBytes;
        ulong? vramTotal = sr.GpuVramTotalBytes;
        if (!vramUsed.HasValue || !vramTotal.HasValue || vramTotal == 0)
        {
            try
            {
                var vram = _vramProvider?.Invoke();
                if (vram.HasValue)
                {
                    vramUsed ??= vram.Value.UsedBytes;
                    if (!vramTotal.HasValue || vramTotal == 0)
                    {
                        vramTotal = vram.Value.TotalBytes;
                    }
                }
            }
            catch
            {
                // Ignore DXGI VRAM query error.
            }
        }

        var (thLevel, thReason, thEvents) = _throttling.Evaluate(
            cpuLoadPercent: cpuLoad,
            cpuClockMhz: cpuClock,
            cpuTempC: cpuTemp,
            cpuDistToTjMaxC: sr.CpuDistToTjMaxC,
            hardwareProchotFlag: sr.CpuProchot,
            gpuLoadPercent: sr.GpuLoadPercent,
            gpuClockMhz: sr.GpuCoreClockMhz,
            gpuTempC: gpuTemp,
            gpuHardwareThrottleFlag: sr.GpuThrottle);

        _currentSnapshot = new HardwareSnapshot(
            TimestampUtc: DateTime.UtcNow,
            CpuLoadPercent: cpuLoad,
            CpuClockMhz: cpuClock,
            CpuTempC: cpuTemp,
            CpuTempMinC: _cpuTempMin,
            CpuTempMaxC: _cpuTempMax,
            CpuPowerWatts: sr.CpuPowerWatts,
            GpuLoadPercent: sr.GpuLoadPercent,
            GpuCoreClockMhz: sr.GpuCoreClockMhz,
            GpuMemoryClockMhz: sr.GpuMemoryClockMhz,
            GpuTempC: gpuTemp,
            GpuTempMinC: _gpuTempMin,
            GpuTempMaxC: _gpuTempMax,
            GpuHotSpotTempC: sr.GpuHotSpotTempC,
            GpuPowerWatts: sr.GpuPowerWatts,
            VramUsedBytes: vramUsed,
            VramTotalBytes: vramTotal,
            RamUsedBytes: ramUsed,
            RamTotalBytes: ramTotal,
            FanRpm: sr.FanRpm,
            Battery: battery,
            ThrottlingLevel: thLevel,
            ThrottlingReason: thReason,
            ThrottlingEventCount: thEvents);
    }

    private float? SampleCpuLoadPercent()
    {
        if (!Win32SystemNative.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return null;
        }

        ulong idleNow = idle.ToUInt64();
        ulong kernelNow = kernel.ToUInt64();
        ulong userNow = user.ToUInt64();

        if (!_hasCpuSample)
        {
            _prevIdle = idleNow;
            _prevKernel = kernelNow;
            _prevUser = userNow;
            _hasCpuSample = true;
            return null;
        }

        ulong idleDelta = idleNow - _prevIdle;
        ulong kernelDelta = kernelNow - _prevKernel;
        ulong userDelta = userNow - _prevUser;

        _prevIdle = idleNow;
        _prevKernel = kernelNow;
        _prevUser = userNow;

        ulong total = kernelDelta + userDelta;
        if (total == 0)
        {
            return 0f;
        }

        double busy = total > idleDelta ? (total - idleDelta) : 0;
        return (float)Math.Clamp((busy / total) * 100.0, 0.0, 100.0);
    }

    private static float? SampleWin32CpuClockMhz()
    {
        try
        {
            int count = Math.Max(1, Environment.ProcessorCount);
            var infos = new Win32SystemNative.ProcessorPowerInformation[count];
            uint size = (uint)(count * Marshal.SizeOf<Win32SystemNative.ProcessorPowerInformation>());
            uint status = Win32SystemNative.CallNtPowerInformation(
                Win32SystemNative.ProcessorInformationLevel,
                nint.Zero,
                0,
                infos,
                size);

            if (status == 0)
            {
                uint maxMhz = 0;
                for (int i = 0; i < infos.Length; i++)
                {
                    if (infos[i].CurrentMhz > maxMhz)
                    {
                        maxMhz = infos[i].CurrentMhz;
                    }
                }

                if (maxMhz > 100)
                {
                    return maxMhz;
                }
            }
        }
        catch
        {
            // Ignore powrprof failure on restricted hosts.
        }

        return null;
    }

    private static (ulong Used, ulong Total) SampleRam()
    {
        var mem = new Win32SystemNative.MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<Win32SystemNative.MemoryStatusEx>()
        };

        if (!Win32SystemNative.GlobalMemoryStatusEx(ref mem))
        {
            return (0, 0);
        }

        ulong used = mem.TotalPhys >= mem.AvailPhys ? mem.TotalPhys - mem.AvailPhys : 0;
        return (used, mem.TotalPhys);
    }

    private static BatteryStatus SampleBattery()
    {
        if (!Win32SystemNative.GetSystemPowerStatus(out var status))
        {
            return BatteryStatus.Unavailable;
        }

        bool noBattery = (status.BatteryFlag & 128) != 0 || status.BatteryFlag == 255;
        bool acOnline = status.ACLineStatus == 1;
        int? pct = (!noBattery && status.BatteryLifePercent <= 100) ? status.BatteryLifePercent : null;
        bool charging = (status.BatteryFlag & 8) != 0;
        bool discharging = !acOnline && !noBattery;

        return new BatteryStatus(
            IsAvailable: !noBattery || status.ACLineStatus != 255,
            IsAcOnline: acOnline,
            ChargePercent: pct,
            IsCharging: charging,
            IsDischarging: discharging);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        if (_workerThread.IsAlive)
        {
            _workerThread.Join(1500);
        }
        _sensors.Dispose();
        _cts.Dispose();
    }
}
