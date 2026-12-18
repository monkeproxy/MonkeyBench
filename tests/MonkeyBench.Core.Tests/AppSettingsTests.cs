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
        Assert.Equal(RenderDensity.Low, settings.Density);

        settings.SetMode(TestMode.Performance);
        Assert.Equal(FpsLimitMode.Limit60, settings.FpsLimit);
        Assert.Equal(RenderDensity.Standard, settings.Density);

        settings.SetMode(TestMode.Gaming);
        Assert.Equal(FpsLimitMode.Unlimited, settings.FpsLimit);
        Assert.Equal(RenderDensity.Standard, settings.Density);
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

    [Fact]
    public void ComputeScaledResolution_AppliesScaleAndMinimumClamp()
    {
        var settings = new AppSettings();
        settings.SetRenderScalePercent(75);
        (int w, int h) = settings.ComputeScaledResolution(1600, 960);
        Assert.Equal(1200, w);
        Assert.Equal(720, h);

        settings.SetRenderScalePercent(50);
        (int minW, int minH) = settings.ComputeScaledResolution(80, 80);
        Assert.Equal(64, minW);
        Assert.Equal(64, minH);
    }

    [Theory]
    [InlineData(854, 480, "~480p SD")]
    [InlineData(1280, 720, "~720p HD")]
    [InlineData(1610, 964, "~900p HD+")]
    [InlineData(1920, 1080, "~1080p Full HD")]
    [InlineData(2560, 1440, "~1440p QHD")]
    [InlineData(3840, 2160, "~2160p 4K UHD")]
    public void FormatApproximateResolutionTier_MapsStandardResolutionsAccurately(int width, int height, string expected)
    {
        Assert.Equal(expected, AppSettings.FormatApproximateResolutionTier(width, height));
    }

    [Fact]
    public void FpsLimit_DisallowsVSyncInStabilityModeOnly()
    {
        var settings = new AppSettings();
        settings.SetMode(TestMode.Stability);

        settings.FpsLimit = FpsLimitMode.VSync;
        Assert.Equal(FpsLimitMode.Limit30, settings.FpsLimit);

        settings.FpsLimit = FpsLimitMode.Limit60;
        Assert.Equal(FpsLimitMode.Limit60, settings.FpsLimit);

        settings.FpsLimit = FpsLimitMode.Unlimited;
        Assert.Equal(FpsLimitMode.Unlimited, settings.FpsLimit);

        settings.SetMode(TestMode.Performance);
        settings.FpsLimit = FpsLimitMode.VSync;
        Assert.Equal(FpsLimitMode.VSync, settings.FpsLimit);

        settings.SetMode(TestMode.Gaming);
        settings.FpsLimit = FpsLimitMode.VSync;
        Assert.Equal(FpsLimitMode.VSync, settings.FpsLimit);
    }

    [Fact]
    public void CycleMethods_AdvanceOptionsCorrectlyPerMode()
    {
        var settings = new AppSettings();
        settings.SetMode(TestMode.Stability);
        Assert.Equal(FpsLimitMode.Limit30, settings.FpsLimit);
        settings.CycleFpsLimit();
        Assert.Equal(FpsLimitMode.Limit60, settings.FpsLimit);
        settings.CycleFpsLimit();
        Assert.Equal(FpsLimitMode.Unlimited, settings.FpsLimit);
        settings.CycleFpsLimit();
        Assert.Equal(FpsLimitMode.Limit30, settings.FpsLimit);

        settings.SetMode(TestMode.Performance);
        settings.FpsLimit = FpsLimitMode.Limit30;
        settings.CycleFpsLimit();
        Assert.Equal(FpsLimitMode.Limit60, settings.FpsLimit);
        settings.CycleFpsLimit();
        Assert.Equal(FpsLimitMode.VSync, settings.FpsLimit);
        settings.CycleFpsLimit();
        Assert.Equal(FpsLimitMode.Unlimited, settings.FpsLimit);
        settings.CycleFpsLimit();
        Assert.Equal(FpsLimitMode.Limit30, settings.FpsLimit);

        Assert.Equal(RenderDensity.Standard, settings.Density);
        settings.CycleDensity();
        Assert.Equal(RenderDensity.High, settings.Density);
        settings.CycleDensity();
        Assert.Equal(RenderDensity.Low, settings.Density);
        settings.CycleDensity();
        Assert.Equal(RenderDensity.Standard, settings.Density);
    }
}
