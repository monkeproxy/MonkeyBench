namespace MonkeyBench.Core.Models;

public sealed record GpuAdapterInfo(
    int Index,
    string Name,
    uint VendorId,
    uint DeviceId,
    ulong DedicatedVideoMemoryBytes,
    ulong SharedSystemMemoryBytes,
    bool IsSoftwareWarp)
{
    public string DisplayLabel
    {
        get
        {
            if (IsSoftwareWarp)
            {
                return "DX11 WARP (Software)";
            }

            if (DedicatedVideoMemoryBytes >= 256UL * 1024 * 1024)
            {
                double gb = DedicatedVideoMemoryBytes / (1024.0 * 1024.0 * 1024.0);
                return $"{Name} ({gb:0.#} GB)";
            }

            return Name;
        }
    }
}

public sealed record SystemIdentity(
    string MachineModel,
    string CpuName,
    ulong TotalRamBytes,
    string OsDisplayName,
    bool IsWinPe,
    bool IsElevated);

public sealed record BatteryStatus(
    bool IsAvailable,
    bool IsAcOnline,
    int? ChargePercent,
    bool IsCharging,
    bool IsDischarging)
{
    public static BatteryStatus Unavailable { get; } = new(false, true, null, false, false);
}

public sealed record HardwareSnapshot(
    DateTime TimestampUtc,
    float? CpuLoadPercent,
    float? CpuClockMhz,
    float? CpuTempC,
    float? CpuTempMinC,
    float? CpuTempMaxC,
    float? CpuPowerWatts,
    float? GpuLoadPercent,
    float? GpuCoreClockMhz,
    float? GpuMemoryClockMhz,
    float? GpuTempC,
    float? GpuTempMinC,
    float? GpuTempMaxC,
    float? GpuHotSpotTempC,
    float? GpuPowerWatts,
    ulong? VramUsedBytes,
    ulong? VramTotalBytes,
    ulong RamUsedBytes,
    ulong RamTotalBytes,
    int? FanRpm,
    BatteryStatus Battery,
    ThrottlingLevel ThrottlingLevel,
    string? ThrottlingReason,
    int ThrottlingEventCount)
{
    public static HardwareSnapshot Empty { get; } = new(
        TimestampUtc: DateTime.UtcNow,
        CpuLoadPercent: null,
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
        VramUsedBytes: null,
        VramTotalBytes: null,
        RamUsedBytes: 0,
        RamTotalBytes: 0,
        FanRpm: null,
        Battery: BatteryStatus.Unavailable,
        ThrottlingLevel: ThrottlingLevel.Normal,
        ThrottlingReason: null,
        ThrottlingEventCount: 0);
}

public readonly record struct FrameMetricsSnapshot(
    double CurrentFps,
    double MinFps,
    double MaxFps,
    double AverageFps,
    double OnePercentLowFps,
    double CurrentFrametimeMs,
    long TotalFrames);
