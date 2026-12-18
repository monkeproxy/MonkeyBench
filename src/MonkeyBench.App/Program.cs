using System.Diagnostics;
using Hexa.NET.ImGui;
using Hexa.NET.ImPlot;
using MonkeyBench.App.Platform;
using MonkeyBench.App.Rendering;
using MonkeyBench.App.UI;
using MonkeyBench.Core.Models;
using MonkeyBench.Core.Services;
using MonkeyBench.Engine;
using MonkeyBench.Engine.Scenes;
using MonkeyBench.Telemetry;
using Vortice.Mathematics;

namespace MonkeyBench.App;

internal static class Program
{
    private const string WindowTitle = "MonkeyBench v1.0.0";

    [STAThread]
    private static void Main()
    {
        try
        {
            RunApplication();
        }
        catch (Exception ex)
        {
            Win32Window.MessageBoxW(
                nint.Zero,
                $"Erro ao iniciar o MonkeyBench:\n\n{ex.Message}",
                WindowTitle,
                0x00000010); // MB_ICONERROR
        }
    }

    private static void RunApplication()
    {
        using var window = new Win32Window(WindowTitle);
        using var keepAwake = new KeepAwakeService();
        using var telemetry = new BasicTelemetryService();
        using var auxWorkload = new AuxiliaryWorkloadService(BasicTelemetryService.GetAvailablePhysicalRamBytes);
        using var gfx = new Dx11GraphicsContext();
        using var viewportTarget = new OffscreenViewportTarget();
        using var imGuiRenderer = new ImGuiDx11Renderer();
        using var theme = new ThemeManager();

        var settings = new AppSettings();
        settings.SetMode(TestMode.Stability);

        var timer = new SessionTimer();
        var frameTracker = new FrameMetricsTracker();
        var history = new TelemetryHistoryBuffer(60);

        gfx.Initialize(window.Handle, window.ClientWidth, window.ClientHeight, settings.SelectedGpuIndex);
        telemetry.SetVramProvider(gfx.QueryVramUsage);
        telemetry.SetActiveGpuName(gfx.ActiveAdapterInfo.Name);
        telemetry.Start();

        ImGuiContextPtr imGuiCtx = ImGui.CreateContext();
        ImGui.SetCurrentContext(imGuiCtx);
        ImPlotContextPtr imPlotCtx = ImPlot.CreateContext();
        ImPlot.SetImGuiContext(imGuiCtx);
        ImPlot.SetCurrentContext(imPlotCtx);

        theme.InitializeFontsAndTheme();
        imGuiRenderer.Initialize(gfx.Device, gfx.Context);
        window.EnableImGuiInput();

        ISceneMode activeScene = CreateSceneForMode(settings.ActiveMode, gfx);

        var dashboard = new DashboardUI(theme);

        bool needsIdleSceneRedraw = true;
        RenderDensity lastRenderedDensity = settings.Density;
        GamingSubcycleMode lastRenderedSubcycle = settings.GamingSubcycle;

        void SwitchScene(TestMode newMode)
        {
            settings.SetMode(newMode);
            // Immediately release auxiliary CPU/RAM workloads when leaving Stability mode
            auxWorkload.Apply(settings.ActiveMode, settings.CpuAuxLoad, settings.RamTestEnabled, timer.State == SessionRunState.Running);

            // Cleanly Dispose previous scene GPU/RAM resources BEFORE allocating the new mode
            activeScene.Dispose();
            activeScene = CreateSceneForMode(newMode, gfx);
            frameTracker.Reset();
            needsIdleSceneRedraw = true;
        }

        void SwitchGpu(int adapterIndex)
        {
            if (adapterIndex == gfx.ActiveAdapterInfo.Index)
            {
                return;
            }

            settings.SelectedGpuIndex = adapterIndex;
            activeScene.Dispose();
            viewportTarget.Dispose();
            imGuiRenderer.Dispose();

            gfx.Initialize(window.Handle, window.ClientWidth, window.ClientHeight, adapterIndex);
            telemetry.SetVramProvider(gfx.QueryVramUsage);
            telemetry.SetActiveGpuName(gfx.ActiveAdapterInfo.Name);
            imGuiRenderer.Initialize(gfx.Device, gfx.Context);
            activeScene = CreateSceneForMode(settings.ActiveMode, gfx);
            frameTracker.Reset();
            needsIdleSceneRedraw = true;
        }

        dashboard.ModeSelected += SwitchScene;
        dashboard.GpuSelected += SwitchGpu;
        dashboard.StartRequested += () =>
        {
            if (timer.State == SessionRunState.Stopped)
            {
                frameTracker.Reset();
            }
            timer.Start();
            keepAwake.SetKeepAwake(true);
        };
        dashboard.PauseRequested += () =>
        {
            timer.Pause();
            keepAwake.SetKeepAwake(false);
        };
        dashboard.StopRequested += () =>
        {
            timer.Stop();
            keepAwake.SetKeepAwake(false);
            frameTracker.Reset();
            telemetry.ResetSessionStats();
            history.Clear();
            needsIdleSceneRedraw = true;
        };
        dashboard.ResetTimerRequested += () =>
        {
            timer.Reset();
            frameTracker.Reset();
            telemetry.ResetSessionStats();
            history.Clear();
        };

        window.Resized += (w, h) =>
        {
            gfx.Resize(w, h);
            needsIdleSceneRedraw = true;
        };

        var frameClock = Stopwatch.StartNew();
        double lastTimeSec = 0.0;
        double lastHistoryPushSec = 0.0;

        try
        {
            while (window.PumpEvents())
            {
                if (window.IsMinimized)
                {
                    Thread.Sleep(25);
                    continue;
                }

                double nowSec = frameClock.Elapsed.TotalSeconds;
                double dt = Math.Clamp(nowSec - lastTimeSec, 0.0001, 0.25);
                lastTimeSec = nowSec;

                bool isRunning = timer.State == SessionRunState.Running;

                // Keep auxiliary CPU/RAM workloads synchronized with active mode & session state
                auxWorkload.Apply(settings.ActiveMode, settings.CpuAuxLoad, settings.RamTestEnabled, isRunning);
                AuxiliaryWorkloadStatus auxStatus = auxWorkload.GetStatus();

                if (settings.Density != lastRenderedDensity || settings.GamingSubcycle != lastRenderedSubcycle)
                {
                    lastRenderedDensity = settings.Density;
                    lastRenderedSubcycle = settings.GamingSubcycle;
                    needsIdleSceneRedraw = true;
                }

                activeScene.Update(dt, settings, isRunning);

                // Compute scaled offscreen 3D viewport size
                (int targetW, int targetH) = settings.ComputeScaledResolution(dashboard.LastViewportWidth, dashboard.LastViewportHeight);
                if (viewportTarget.Width != targetW || viewportTarget.Height != targetH)
                {
                    viewportTarget.EnsureSize(gfx.Device, targetW, targetH);
                    needsIdleSceneRedraw = true;
                }

                // Render active 3D scene every frame when running, or on-demand preview when stopped/paused
                if (isRunning || needsIdleSceneRedraw)
                {
                    activeScene.Render(gfx.Context, viewportTarget);
                    needsIdleSceneRedraw = false;
                }
                imGuiRenderer.RegisterExternalSrv(viewportTarget.ShaderResourceNativePointer, viewportTarget.ShaderResourceView);

                // Record FPS metrics only while actively running
                if (isRunning)
                {
                    frameTracker.RecordFrame(dt);
                }
                FrameMetricsSnapshot fpsSnap = frameTracker.GetSnapshot();
                HardwareSnapshot hwSnap = telemetry.CurrentSnapshot;

                if (nowSec - lastHistoryPushSec >= 1.0)
                {
                    lastHistoryPushSec = nowSec;
                    history.Push(hwSnap.CpuTempC ?? 0f, hwSnap.GpuTempC ?? 0f, isRunning ? (float)fpsSnap.CurrentFps : 0f);
                }

                // Build Dear ImGui frame
                ImGuiIOPtr io = ImGui.GetIO();
                io.DisplaySize = new System.Numerics.Vector2(window.ClientWidth, window.ClientHeight);
                io.DeltaTime = (float)dt;

                ImGui.NewFrame();
                dashboard.Render(
                    window.ClientWidth,
                    window.ClientHeight,
                    settings,
                    timer,
                    fpsSnap,
                    hwSnap,
                    auxStatus,
                    telemetry.Identity,
                    gfx.AvailableAdapters,
                    gfx.ActiveAdapterInfo,
                    gfx.IsWarpFallback,
                    history,
                    viewportTarget.ShaderResourceNativePointer,
                    activeScene.SubtleCornerTag);
                ImGui.Render();

                gfx.BindAndClearBackBuffer(new Color4(0.051f, 0.063f, 0.082f, 1.0f));
                imGuiRenderer.RenderDrawData(ImGui.GetDrawData());

                bool useVsync = isRunning && settings.FpsLimit == FpsLimitMode.VSync;
                gfx.Present(useVsync);

                FpsLimitMode effectiveLimit = isRunning ? settings.FpsLimit : FpsLimitMode.Limit30;
                ApplySoftwareFrameCap(effectiveLimit, frameClock, nowSec);
            }
        }
        finally
        {
            auxWorkload.Dispose();
            keepAwake.SetKeepAwake(false);
            activeScene.Dispose();
            ImPlot.DestroyContext(imPlotCtx);
            ImGui.DestroyContext(imGuiCtx);
        }
    }

    private static ISceneMode CreateSceneForMode(TestMode mode, Dx11GraphicsContext gfx)
    {
        ISceneMode scene = mode switch
        {
            TestMode.Stability => new StabilityScene(),
            TestMode.Performance => new PerformanceScene(),
            TestMode.Gaming => new GamingScene(),
            _ => new StabilityScene()
        };
        scene.Initialize(gfx.Device, gfx.Context, gfx.ActiveAdapterInfo.DedicatedVideoMemoryBytes);
        return scene;
    }

    private static void ApplySoftwareFrameCap(FpsLimitMode limitMode, Stopwatch clock, double frameStartSec)
    {
        double targetFrameSec = limitMode switch
        {
            FpsLimitMode.Limit30 => 1.0 / 30.0,
            FpsLimitMode.Limit60 => 1.0 / 60.0,
            _ => 0.0
        };

        if (targetFrameSec <= 0.0)
        {
            return;
        }

        double elapsed = clock.Elapsed.TotalSeconds - frameStartSec;
        double remainingMs = (targetFrameSec - elapsed) * 1000.0;
        if (remainingMs > 2.0)
        {
            Thread.Sleep((int)(remainingMs - 1.0));
        }

        while ((clock.Elapsed.TotalSeconds - frameStartSec) < targetFrameSec)
        {
            Thread.SpinWait(20);
        }
    }
}
