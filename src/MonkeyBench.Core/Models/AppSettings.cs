namespace MonkeyBench.Core.Models;

public sealed class AppSettings
{
    public const int MinRenderScalePercent = 50;
    public const int MaxRenderScalePercent = 200;

    private FpsLimitMode _fpsLimit = FpsLimitMode.Limit30;

    public TestMode ActiveMode { get; private set; } = TestMode.Stability;
    public CpuAuxLoadLevel CpuAuxLoad { get; set; } = CpuAuxLoadLevel.Off;
    public bool RamTestEnabled { get; set; }
    public int RenderScalePercent { get; private set; } = 100;
    public FpsLimitMode FpsLimit
    {
        get => _fpsLimit;
        set => _fpsLimit = (ActiveMode == TestMode.Stability && value == FpsLimitMode.VSync)
            ? FpsLimitMode.Limit30
            : value;
    }
    public RenderDensity Density { get; set; } = RenderDensity.Low;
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

        Density = mode == TestMode.Stability ? RenderDensity.Low : RenderDensity.Standard;
        RenderScalePercent = 100;
    }

    public void SetRenderScalePercent(int percent)
    {
        RenderScalePercent = Math.Clamp(percent, MinRenderScalePercent, MaxRenderScalePercent);
    }

    public (int Width, int Height) ComputeScaledResolution(int viewportWidth, int viewportHeight)
    {
        float scale = RenderScalePercent / 100f;
        int targetW = Math.Max(64, (int)(Math.Max(64, viewportWidth) * scale));
        int targetH = Math.Max(64, (int)(Math.Max(64, viewportHeight) * scale));
        return (targetW, targetH);
    }

    public static string FormatApproximateResolutionTier(int width, int height)
    {
        int safeW = Math.Max(1, width);
        int safeH = Math.Max(1, height);
        // Equivalent 16:9 vertical height based on actual rendered pixel count (GPU fillrate load)
        double eqHeight = Math.Sqrt((double)safeW * safeH * 9.0 / 16.0);

        return eqHeight switch
        {
            < 300.0 => "~240p",
            < 420.0 => "~360p",
            < 510.0 => "~480p SD",
            < 630.0 => "~540p qHD",
            < 810.0 => "~720p HD",
            < 990.0 => "~900p HD+",
            < 1260.0 => "~1080p Full HD",
            < 1620.0 => "~1440p QHD",
            < 1980.0 => "~1800p QHD+",
            < 2520.0 => "~2160p 4K UHD",
            _ => "~4K+ UHD"
        };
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

    public void CycleFpsLimit()
    {
        if (ActiveMode == TestMode.Stability)
        {
            FpsLimit = FpsLimit switch
            {
                FpsLimitMode.Limit30 => FpsLimitMode.Limit60,
                FpsLimitMode.Limit60 => FpsLimitMode.Unlimited,
                _ => FpsLimitMode.Limit30
            };
            return;
        }

        FpsLimit = FpsLimit switch
        {
            FpsLimitMode.Limit30 => FpsLimitMode.Limit60,
            FpsLimitMode.Limit60 => FpsLimitMode.VSync,
            FpsLimitMode.VSync => FpsLimitMode.Unlimited,
            _ => FpsLimitMode.Limit30
        };
    }

    public void CycleDensity()
    {
        Density = Density switch
        {
            RenderDensity.Low => RenderDensity.Standard,
            RenderDensity.Standard => RenderDensity.High,
            _ => RenderDensity.Low
        };
    }

    public void CycleGamingSubcycle()
    {
        GamingSubcycle = GamingSubcycle switch
        {
            GamingSubcycleMode.Auto => GamingSubcycleMode.Fps,
            GamingSubcycleMode.Fps => GamingSubcycleMode.Horde,
            _ => GamingSubcycleMode.Auto
        };
    }
}
