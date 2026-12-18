using MonkeyBench.Core.Models;
using MonkeyBench.Core.Services;
using Xunit;

namespace MonkeyBench.Core.Tests;

public sealed class ThrottlingAndAuxiliaryTests
{
    [Fact]
    public void ThrottlingDetector_TriggersOnProchotAndCountsRisingEdges()
    {
        var detector = new ThrottlingDetector();

        var r1 = detector.Evaluate(60f, 3200f, 70f, 30f, false, 80f, 1600f, 68f, false);
        Assert.Equal(ThrottlingLevel.Normal, r1.Level);
        Assert.Equal(0, r1.EventCount);

        var r2 = detector.Evaluate(90f, 3200f, 86f, 14f, false, 80f, 1600f, 72f, false);
        Assert.Equal(ThrottlingLevel.Warning, r2.Level);
        Assert.Equal(0, r2.EventCount);

        var r3 = detector.Evaluate(95f, 2100f, 94f, 6f, true, 80f, 1600f, 75f, false);
        Assert.Equal(ThrottlingLevel.Active, r3.Level);
        Assert.Equal(1, r3.EventCount);

        // Staying active should NOT double-count the same event
        var r4 = detector.Evaluate(95f, 2100f, 95f, 5f, true, 80f, 1600f, 75f, false);
        Assert.Equal(ThrottlingLevel.Active, r4.Level);
        Assert.Equal(1, r4.EventCount);

        // Return to normal, then trigger heuristic clock drop under high load + high temp
        detector.Evaluate(50f, 3200f, 70f, 30f, false, 50f, 1600f, 65f, false);
        detector.Evaluate(85f, 2200f, 89f, 11f, false, 50f, 1600f, 65f, false); // tick 1
        var r5 = detector.Evaluate(85f, 2200f, 89f, 11f, false, 50f, 1600f, 65f, false); // tick 2 sustained
        Assert.Equal(ThrottlingLevel.Active, r5.Level);
        Assert.Equal(2, r5.EventCount);
    }

    [Fact]
    public void ComputeSafeRamAllocationMb_ProtectsLowRamAndCapsLargeSystems()
    {
        // Critically low free RAM (256 MB available) -> 0 MB (never crash OS)
        Assert.Equal(0, AuxiliaryWorkloadService.ComputeSafeRamAllocationMb(256UL * 1024 * 1024));

        // 2 GB laptop with ~900 MB free -> safely leaves >= 384 MB free
        int alloc2Gb = AuxiliaryWorkloadService.ComputeSafeRamAllocationMb(900UL * 1024 * 1024);
        Assert.InRange(alloc2Gb, 128, 300);
        Assert.Equal(0, alloc2Gb % 16);

        // 16 GB laptop with ~10 GB free -> capped at 2048 MB
        int alloc16Gb = AuxiliaryWorkloadService.ComputeSafeRamAllocationMb(10UL * 1024 * 1024 * 1024);
        Assert.Equal(2048, alloc16Gb);
    }

    [Fact]
    public void AuxiliaryWorkloadService_EnforcesStabilityOnlyAndReleasesCleanly()
    {
        using var svc = new AuxiliaryWorkloadService(() => 600UL * 1024 * 1024);

        // Outside Stability mode -> never starts
        svc.Apply(TestMode.Gaming, CpuAuxLoadLevel.High, true, isSessionRunning: true);
        var st1 = svc.GetStatus();
        Assert.Equal(CpuAuxLoadLevel.Off, st1.CpuLevel);
        Assert.False(st1.RamTestActive);

        // Inside Stability mode -> starts both safely
        svc.Apply(TestMode.Stability, CpuAuxLoadLevel.Medium, true, isSessionRunning: true);
        var st2 = svc.GetStatus();
        Assert.Equal(CpuAuxLoadLevel.Medium, st2.CpuLevel);
        Assert.True(st2.ActiveCpuWorkers >= 1);
        Assert.True(st2.RamTestActive);

        // Leaving Stability mode -> immediately stops both
        svc.Apply(TestMode.Performance, CpuAuxLoadLevel.Off, false, isSessionRunning: true);
        var st3 = svc.GetStatus();
        Assert.Equal(CpuAuxLoadLevel.Off, st3.CpuLevel);
        Assert.Equal(0, st3.ActiveCpuWorkers);
        Assert.False(st3.RamTestActive);
    }
}
