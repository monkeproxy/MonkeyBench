using System.Runtime.InteropServices;
using MonkeyBench.Core.Models;
using MonkeyBench.Telemetry.Native;

namespace MonkeyBench.Telemetry;

public sealed class BasicTelemetryService : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _workerThread;
    private volatile HardwareSnapshot _currentSnapshot = HardwareSnapshot.Empty;
    private Func<(ulong UsedBytes, ulong TotalBytes)?>? _vramProvider;

    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasCpuSample;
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

    public void Start()
    {
        if (!_workerThread.IsAlive)
        {
            SampleOnce();
            _workerThread.Start();
        }
    }

    private void PollLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                SampleOnce();
            }
            catch
            {
                // Keep telemetry loop resilient even if a sensor fails.
            }

            _cts.Token.WaitHandle.WaitOne(1000);
        }
    }

    private void SampleOnce()
    {
        float? cpuLoad = SampleCpuLoadPercent();
        (ulong ramUsed, ulong ramTotal) = SampleRam();
        BatteryStatus battery = SampleBattery();

        ulong? vramUsed = null;
        ulong? vramTotal = null;
        try
        {
            var vram = _vramProvider?.Invoke();
            if (vram.HasValue)
            {
                vramUsed = vram.Value.UsedBytes;
                vramTotal = vram.Value.TotalBytes;
            }
        }
        catch
        {
            // VRAM query may not be supported on older/WARP adapters.
        }

        _currentSnapshot = new HardwareSnapshot(
            TimestampUtc: DateTime.UtcNow,
            CpuLoadPercent: cpuLoad,
            CpuClockMhz: null,
            CpuTempC: null,
            CpuTempMinC: null,
            CpuTempMaxC: null,
            CpuPowerWatts: null,
            GpuLoadPercent: null,
            GpuCoreClockMhz: null,
            GpuMemoryClockMhz: null,
            GpuTempC: null,
            GpuTempMinC: null,
            GpuTempMaxC: null,
            GpuHotSpotTempC: null,
            GpuPowerWatts: null,
            VramUsedBytes: vramUsed,
            VramTotalBytes: vramTotal,
            RamUsedBytes: ramUsed,
            RamTotalBytes: ramTotal,
            FanRpm: null,
            Battery: battery,
            ThrottlingLevel: ThrottlingLevel.Normal,
            ThrottlingReason: null,
            ThrottlingEventCount: 0);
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
        _cts.Dispose();
    }
}
