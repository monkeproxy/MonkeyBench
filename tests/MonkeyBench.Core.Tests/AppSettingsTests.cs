using MonkeyBench.Core.Models;
using Xunit;

namespace MonkeyBench.Core.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void SetMode_AppliesExpectedDefaultsPerMode()
    {
        var settings = new AppSettings();

        settings.SetMode(TestMode.Stability);
        Assert.Equal(FpsLimitMode.Limit30, settings.FpsLimit);
        Assert.Equal(100, settings.RenderScalePercent);

        settings.SetMode(TestMode.Performance);
        Assert.Equal(FpsLimitMode.Limit60, settings.FpsLimit);

        settings.SetMode(TestMode.Gaming);
        Assert.Equal(FpsLimitMode.Unlimited, settings.FpsLimit);
    }

    [Fact]
    public void SetMode_DisablesAuxiliaryWorkloadsWhenLeavingStability()
    {
        var settings = new AppSettings();
        settings.SetMode(TestMode.Stability);
        settings.CycleCpuAuxLoad();
        settings.ToggleRamTest();

        Assert.Equal(CpuAuxLoadLevel.Medium, settings.CpuAuxLoad);
        Assert.True(settings.RamTestEnabled);

        settings.SetMode(TestMode.Performance);

        Assert.Equal(CpuAuxLoadLevel.Off, settings.CpuAuxLoad);
        Assert.False(settings.RamTestEnabled);
    }

    [Fact]
    public void AuxiliaryToggles_IgnoredOutsideStabilityMode()
    {
        var settings = new AppSettings();
        settings.SetMode(TestMode.Gaming);

        settings.CycleCpuAuxLoad();
        settings.ToggleRamTest();

        Assert.Equal(CpuAuxLoadLevel.Off, settings.CpuAuxLoad);
        Assert.False(settings.RamTestEnabled);
    }

    [Fact]
    public void RenderScalePercent_ClampedWithinValidRange()
    {
        var settings = new AppSettings();
        settings.SetRenderScalePercent(10);
        Assert.Equal(AppSettings.MinRenderScalePercent, settings.RenderScalePercent);

        settings.SetRenderScalePercent(500);
        Assert.Equal(AppSettings.MaxRenderScalePercent, settings.RenderScalePercent);

        settings.SetRenderScalePercent(150);
        Assert.Equal(150, settings.RenderScalePercent);
    }
}
