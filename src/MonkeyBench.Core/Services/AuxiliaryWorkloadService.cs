using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using MonkeyBench.Core.Models;

namespace MonkeyBench.Core.Services;

public readonly record struct AuxiliaryWorkloadStatus(
    CpuAuxLoadLevel CpuLevel,
    int ActiveCpuWorkers,
    bool RamTestActive,
    int RamAllocatedMb,
    long RamPassesCompleted,
    long RamIntegrityErrors);

/// <summary>
/// Safe, realistic auxiliary CPU and RAM workloads exclusively for Stability mode.
/// CPU workers run at BelowNormal priority using mixed real-world operations
/// (SHA-256 hashing, Deflate compression, integer sorting) — never FPU/AVX power-virus loops.
/// RAM tester safely reserves only a controlled portion of free RAM with pattern integrity checks.
/// </summary>
public sealed class AuxiliaryWorkloadService : IDisposable
{
    private readonly Func<ulong> _availablePhysicalRamBytesProvider;
    private readonly object _sync = new();

    private CancellationTokenSource? _cpuCts;
    private readonly List<Thread> _cpuWorkers = new();
    private CpuAuxLoadLevel _activeCpuLevel = CpuAuxLoadLevel.Off;

    private CancellationTokenSource? _ramCts;
    private Thread? _ramWorker;
    private bool _ramActive;
    private volatile int _ramAllocatedMb;
    private long _ramPassesCompleted;
    private long _ramIntegrityErrors;
    private bool _disposed;

    public AuxiliaryWorkloadService(Func<ulong>? availablePhysicalRamBytesProvider = null)
    {
        _availablePhysicalRamBytesProvider = availablePhysicalRamBytesProvider ?? DefaultAvailableRamProvider;
    }

    public AuxiliaryWorkloadStatus GetStatus()
    {
        return new AuxiliaryWorkloadStatus(
            CpuLevel: _activeCpuLevel,
            ActiveCpuWorkers: _cpuWorkers.Count,
            RamTestActive: _ramActive,
            RamAllocatedMb: _ramAllocatedMb,
            RamPassesCompleted: Interlocked.Read(ref _ramPassesCompleted),
            RamIntegrityErrors: Interlocked.Read(ref _ramIntegrityErrors));
    }

    public void Apply(TestMode mode, CpuAuxLoadLevel requestedCpu, bool requestedRam, bool isSessionRunning)
    {
        if (_disposed) return;

        bool allowed = mode == TestMode.Stability && isSessionRunning;
        CpuAuxLoadLevel targetCpu = allowed ? requestedCpu : CpuAuxLoadLevel.Off;
        bool targetRam = allowed && requestedRam;

        lock (_sync)
        {
            if (targetCpu != _activeCpuLevel)
            {
                StopCpuWorkersLocked();
                if (targetCpu != CpuAuxLoadLevel.Off)
                {
                    StartCpuWorkersLocked(targetCpu);
                }
            }

            if (targetRam != _ramActive)
            {
                if (targetRam)
                {
                    StartRamWorkerLocked();
                }
                else
                {
                    StopRamWorkerLocked();
                }
            }
        }
    }

    /// <summary>
    /// Computes safe RAM test allocation size in MB, always leaving an OS safety reserve
    /// so even 2 GB notebooks and WinPE environments never freeze or crash.
    /// </summary>
    public static int ComputeSafeRamAllocationMb(ulong availableBytes)
    {
        double availMb = availableBytes / (1024.0 * 1024.0);
        // Keep at least 384 MB free on low-RAM (< 1.5 GB avail) machines, or 640 MB on larger systems.
        double safetyMarginMb = availMb < 1536.0 ? 384.0 : 640.0;
        double usableMb = availMb - safetyMarginMb;
        if (usableMb < 32.0)
        {
            return 0;
        }

        // Reserve up to 50% of safely usable free RAM, capped at 2048 MB for responsive integrity passes.
        int targetMb = (int)(usableMb * 0.50);
        targetMb = Math.Clamp(targetMb, 32, 2048);
        // Round down to multiple of 16 MB blocks.
        return (targetMb / 16) * 16;
    }

    private void StartCpuWorkersLocked(CpuAuxLoadLevel level)
    {
        int totalCores = Math.Max(1, Environment.ProcessorCount);
        int workerCount = level == CpuAuxLoadLevel.High
            ? totalCores
            : Math.Max(1, (int)Math.Ceiling(totalCores * 0.65));

        double dutyCycle = level == CpuAuxLoadLevel.High ? 0.90 : 0.62;

        _cpuCts = new CancellationTokenSource();
        CancellationToken ct = _cpuCts.Token;
        _activeCpuLevel = level;

        for (int i = 0; i < workerCount; i++)
        {
            int workerSeed = i + 1;
            var t = new Thread(() => CpuWorkerLoop(workerSeed, dutyCycle, ct))
            {
                Name = $"MonkeyBench.CpuAux.{i}",
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal
            };
            _cpuWorkers.Add(t);
            t.Start();
        }
    }

    private void StopCpuWorkersLocked()
    {
        _activeCpuLevel = CpuAuxLoadLevel.Off;
        if (_cpuCts is not null)
        {
            _cpuCts.Cancel();
            foreach (Thread t in _cpuWorkers)
            {
                if (t.IsAlive) t.Join(500);
            }
            _cpuWorkers.Clear();
            _cpuCts.Dispose();
            _cpuCts = null;
        }
    }

    private static void CpuWorkerLoop(int seed, double dutyCycle, CancellationToken ct)
    {
        // Realistic mixed workload: compressible structured payload + SHA-256 + integer sorting.
        byte[] sourceBuf = new byte[32 * 1024];
        byte[] hashOut = new byte[32];
        int[] sortBuf = new int[2048];
        using var compressed = new MemoryStream(32 * 1024);

        uint rng = (uint)(seed * 747796405 + 2891336453);
        for (int i = 0; i < sourceBuf.Length; i++)
        {
            rng = rng * 1664525u + 1013904223u;
            sourceBuf[i] = (byte)((rng >> 24) & ((i % 7 == 0) ? 0xFF : 0x3F));
        }

        const double sliceMs = 40.0;
        double workMs = sliceMs * dutyCycle;
        double sleepMs = sliceMs - workMs;
        var sw = Stopwatch.StartNew();

        while (!ct.IsCancellationRequested)
        {
            double sliceStart = sw.Elapsed.TotalMilliseconds;
            while (!ct.IsCancellationRequested && (sw.Elapsed.TotalMilliseconds - sliceStart) < workMs)
            {
                // 1. Real SHA-256 hash pass
                SHA256.HashData(sourceBuf, hashOut);
                sourceBuf[0] ^= hashOut[0];
                sourceBuf[1024] ^= hashOut[15];

                // 2. Real Deflate compression pass
                compressed.SetLength(0);
                using (var deflate = new DeflateStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
                {
                    deflate.Write(sourceBuf, 0, 8192);
                }

                // 3. Real integer array sort
                for (int j = 0; j < sortBuf.Length; j++)
                {
                    rng = rng * 1664525u + 1013904223u;
                    sortBuf[j] = (int)rng;
                }
                Array.Sort(sortBuf);
            }

            if (sleepMs >= 2.0 && !ct.IsCancellationRequested)
            {
                ct.WaitHandle.WaitOne((int)Math.Round(sleepMs));
            }
        }
    }

    private void StartRamWorkerLocked()
    {
        _ramActive = true;
        _ramAllocatedMb = 0;
        Interlocked.Exchange(ref _ramPassesCompleted, 0);
        Interlocked.Exchange(ref _ramIntegrityErrors, 0);

        _ramCts = new CancellationTokenSource();
        CancellationToken ct = _ramCts.Token;

        _ramWorker = new Thread(() => RamWorkerLoop(ct))
        {
            Name = "MonkeyBench.RamTest",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
        };
        _ramWorker.Start();
    }

    private void StopRamWorkerLocked()
    {
        _ramActive = false;
        if (_ramCts is not null)
        {
            _ramCts.Cancel();
            if (_ramWorker is not null && _ramWorker.IsAlive)
            {
                _ramWorker.Join(1200);
            }
            _ramWorker = null;
            _ramCts.Dispose();
            _ramCts = null;
        }

        _ramAllocatedMb = 0;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
    }

    private void RamWorkerLoop(CancellationToken ct)
    {
        const int blockBytes = 16 * 1024 * 1024; // 16 MB per block
        const int intsPerBlock = blockBytes / sizeof(uint);
        var blocks = new List<uint[]>();

        try
        {
            ulong availBytes = _availablePhysicalRamBytesProvider();
            int targetMb = ComputeSafeRamAllocationMb(availBytes);
            int targetBlocks = targetMb / 16;

            for (int b = 0; b < targetBlocks && !ct.IsCancellationRequested; b++)
            {
                try
                {
                    blocks.Add(new uint[intsPerBlock]);
                    _ramAllocatedMb = blocks.Count * 16;
                }
                catch (OutOfMemoryException)
                {
                    break;
                }
            }

            if (blocks.Count == 0)
            {
                return;
            }

            uint[] patterns = [0x55AA55AAu, 0xAA55AA55u, 0x3C6996C3u, 0xA55A0FF0u];
            int passIdx = 0;

            while (!ct.IsCancellationRequested)
            {
                uint basePattern = patterns[passIdx % patterns.Length];

                // Write pass
                for (int b = 0; b < blocks.Count && !ct.IsCancellationRequested; b++)
                {
                    uint[] block = blocks[b];
                    uint blockSalt = (uint)(b * 0x9E3779B9u);
                    for (int i = 0; i < block.Length; i++)
                    {
                        block[i] = basePattern ^ blockSalt ^ (uint)i;
                    }
                    if ((b & 1) == 1) Thread.Yield();
                }

                // Read & integrity verification pass
                for (int b = 0; b < blocks.Count && !ct.IsCancellationRequested; b++)
                {
                    uint[] block = blocks[b];
                    uint blockSalt = (uint)(b * 0x9E3779B9u);
                    for (int i = 0; i < block.Length; i++)
                    {
                        uint expected = basePattern ^ blockSalt ^ (uint)i;
                        if (block[i] != expected)
                        {
                            Interlocked.Increment(ref _ramIntegrityErrors);
                        }
                    }
                    if ((b & 1) == 1) Thread.Yield();
                }

                if (!ct.IsCancellationRequested)
                {
                    Interlocked.Increment(ref _ramPassesCompleted);
                    passIdx++;
                    ct.WaitHandle.WaitOne(25);
                }
            }
        }
        finally
        {
            blocks.Clear();
            _ramAllocatedMb = 0;
        }
    }

    private static ulong DefaultAvailableRamProvider()
    {
        var gcInfo = GC.GetGCMemoryInfo();
        long avail = gcInfo.TotalAvailableMemoryBytes;
        return avail > 0 ? (ulong)avail : 512UL * 1024 * 1024;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_sync)
        {
            StopCpuWorkersLocked();
            StopRamWorkerLocked();
        }
    }
}
