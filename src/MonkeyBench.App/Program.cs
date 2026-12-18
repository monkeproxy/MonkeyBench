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

        ISceneMode activeScene = CreateSceneForMode(settings.ActiveMode, gfx.Device);

        var dashboard = new DashboardUI(theme);

        void SwitchScene(TestMode newMode)
        {
            settings.SetMode(newMode);
            // Immediately release auxiliary CPU/RAM workloads when leaving Stability mode
            auxWorkload.Apply(settings.ActiveMode, settings.CpuAuxLoad, settings.RamTestEnabled, timer.State == SessionRunState.Running);

            // Cleanly Dispose previous scene GPU/RAM resources BEFORE allocating the new mode
            activeScene.Dispose();
            activeScene = CreateSceneForMode(newMode, gfx.Device);
            frameTracker.Reset();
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
            activeScene = CreateSceneForMode(settings.ActiveMode, gfx.Device);
            frameTracker.Reset();
        }

        dashboard.ModeSelected += SwitchScene;
        dashboard.GpuSelected += SwitchGpu;
        dashboard.StartRequested += () =>
        {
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
        };
        dashboard.ResetTimerRequested += () =>
        {
            timer.Reset();
            frameTracker.Reset();
            telemetry.ResetSessionStats();
            history.Clear();
        };

        window.Resized += (w, h) => gfx.Resize(w, h);

        timer.Start();
        keepAwake.SetKeepAwake(true);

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

                activeScene.Update(dt, settings, isRunning);

                // Compute scaled offscreen 3D viewport size
                float scale = settings.RenderScalePercent / 100f;
                int targetW = Math.Max(64, (int)(dashboard.LastViewportWidth * scale));
                int targetH = Math.Max(64, (int)(dashboard.LastViewportHeight * scale));
                viewportTarget.EnsureSize(gfx.Device, targetW, targetH);

                // Render active 3D scene into offscreen viewport target
                viewportTarget.BindAndClear(gfx.Context, new Color4(0.03f, 0.045f, 0.075f, 1.0f));
                activeScene.Render(gfx.Context, viewportTarget.Width, viewportTarget.Height);
                imGuiRenderer.RegisterExternalSrv(viewportTarget.ShaderResourceNativePointer, viewportTarget.ShaderResourceView);

                // Record FPS metrics and 1 Hz chart history
                frameTracker.RecordFrame(dt);
                FrameMetricsSnapshot fpsSnap = frameTracker.GetSnapshot();
                HardwareSnapshot hwSnap = telemetry.CurrentSnapshot;

                if (nowSec - lastHistoryPushSec >= 1.0)
                {
                    lastHistoryPushSec = nowSec;
                    history.Push(hwSnap.CpuTempC ?? 0f, hwSnap.GpuTempC ?? 0f, (float)fpsSnap.CurrentFps);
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

                bool useVsync = settings.FpsLimit == FpsLimitMode.VSync;
                gfx.Present(useVsync);

                ApplySoftwareFrameCap(settings.FpsLimit, frameClock, nowSec);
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

    private static ISceneMode CreateSceneForMode(TestMode mode, Vortice.Direct3D11.ID3D11Device device)
    {
        ISceneMode scene = mode switch
        {
            TestMode.Stability => new StabilityScene(),
            TestMode.Performance => new PerformanceScene(),
            TestMode.Gaming => new GamingScene(),
            _ => new StabilityScene()
        };
        scene.Initialize(device);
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
