namespace MonkeyBench.Core.Models;

public sealed class AppSettings
{
    public const int MinRenderScalePercent = 50;
    public const int MaxRenderScalePercent = 200;

    public TestMode ActiveMode { get; private set; } = TestMode.Stability;
    public CpuAuxLoadLevel CpuAuxLoad { get; set; } = CpuAuxLoadLevel.Off;
    public bool RamTestEnabled { get; set; }
    public int RenderScalePercent { get; private set; } = 100;
    public FpsLimitMode FpsLimit { get; set; } = FpsLimitMode.Limit30;
    public RenderDensity Density { get; set; } = RenderDensity.Standard;
    public GamingSubcycleMode GamingSubcycle { get; set; } = GamingSubcycleMode.Auto;
    public int SelectedGpuIndex { get; set; }

    public void SetMode(TestMode mode)
    {
        ActiveMode = mode;

        // Auxiliary CPU/RAM workload is strictly scoped to Stability mode.
        if (mode != TestMode.Stability)
        {
            CpuAuxLoad = CpuAuxLoadLevel.Off;
            RamTestEnabled = false;
        }

        FpsLimit = mode switch
        {
            TestMode.Stability => FpsLimitMode.Limit30,
            TestMode.Performance => FpsLimitMode.Limit60,
            TestMode.Gaming => FpsLimitMode.Unlimited,
            _ => FpsLimitMode.Limit30
        };

        Density = RenderDensity.Standard;
        RenderScalePercent = 100;
    }

    public void SetRenderScalePercent(int percent)
    {
        RenderScalePercent = Math.Clamp(percent, MinRenderScalePercent, MaxRenderScalePercent);
    }

    public void CycleCpuAuxLoad()
    {
        if (ActiveMode != TestMode.Stability)
        {
            CpuAuxLoad = CpuAuxLoadLevel.Off;
            return;
        }

        CpuAuxLoad = CpuAuxLoad switch
        {
            CpuAuxLoadLevel.Off => CpuAuxLoadLevel.Medium,
            CpuAuxLoadLevel.Medium => CpuAuxLoadLevel.High,
            _ => CpuAuxLoadLevel.Off
        };
    }

    public void ToggleRamTest()
    {
        if (ActiveMode != TestMode.Stability)
        {
            RamTestEnabled = false;
            return;
        }

        RamTestEnabled = !RamTestEnabled;
    }
}
