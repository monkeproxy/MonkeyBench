using System.Numerics;
using Hexa.NET.ImGui;
using Hexa.NET.ImPlot;
using MonkeyBench.Core.Models;
using MonkeyBench.Core.Services;

namespace MonkeyBench.App.UI;

public sealed unsafe class DashboardUI
{
    private const float TopBarHeight = 44f;
    private const float FooterHeight = 28f;
    private const float SidebarWidth = 304f;

    private readonly ThemeManager _theme;

    public int LastViewportWidth { get; private set; } = 800;
    public int LastViewportHeight { get; private set; } = 600;

    public event Action<TestMode>? ModeSelected;
    public event Action<int>? GpuSelected;
    public event Action? StartRequested;
    public event Action? PauseRequested;
    public event Action? StopRequested;
    public event Action? ResetTimerRequested;

    public DashboardUI(ThemeManager theme)
    {
        _theme = theme;
    }

    public void Render(
        int windowWidth,
        int windowHeight,
        AppSettings settings,
        SessionTimer timer,
        FrameMetricsSnapshot frameMetrics,
        HardwareSnapshot hw,
        SystemIdentity identity,
        IReadOnlyList<GpuAdapterInfo> adapters,
        GpuAdapterInfo activeAdapter,
        bool isWarpFallback,
        TelemetryHistoryBuffer history,
        nint viewportSrvPtr,
        string? subtleViewportTag)
    {
        ImGui.SetNextWindowPos(Vector2.Zero, ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(windowWidth, windowHeight), ImGuiCond.Always);

        ImGuiWindowFlags rootFlags =
            ImGuiWindowFlags.NoTitleBar |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoBringToFrontOnFocus |
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoScrollWithMouse;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);

        if (ImGui.Begin("##RootLayout", rootFlags))
        {
            RenderTopBar(windowWidth, settings, timer, adapters, activeAdapter);

            float middleHeight = Math.Max(200f, windowHeight - TopBarHeight - FooterHeight);
            float viewportWidth = Math.Max(240f, windowWidth - SidebarWidth);

            // Middle row: Zone 2 (Left Sidebar) + Zone 3 (3D Viewport)
            RenderLeftSidebar(SidebarWidth, middleHeight, settings, timer, frameMetrics, hw, history);
            ImGui.SameLine(0f, 0f);
            RenderViewportZone(viewportWidth, middleHeight, timer.State, viewportSrvPtr, subtleViewportTag);

            RenderFooter(windowWidth, identity, activeAdapter, isWarpFallback, hw);
        }

        ImGui.End();
        ImGui.PopStyleVar(2);
    }

    private void RenderTopBar(
        float width,
        AppSettings settings,
        SessionTimer timer,
        IReadOnlyList<GpuAdapterInfo> adapters,
        GpuAdapterInfo activeAdapter)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.BgTopBar);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 7f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 0f));

        if (ImGui.BeginChild("##TopBar", new Vector2(width, TopBarHeight), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            // Mode selector buttons
            RenderModeButton("Estabilidade", TestMode.Stability, settings.ActiveMode);
            ImGui.SameLine();
            RenderModeButton("Desempenho", TestMode.Performance, settings.ActiveMode);
            ImGui.SameLine();
            RenderModeButton("Gaming", TestMode.Gaming, settings.ActiveMode);

            // Contextual auxiliary workload toggles (ONLY visible in Stability mode)
            if (settings.ActiveMode == TestMode.Stability)
            {
                ImGui.SameLine(0f, 12f);
                string cpuLabel = settings.CpuAuxLoad switch
                {
                    CpuAuxLoadLevel.Medium => "Carga CPU: Média",
                    CpuAuxLoadLevel.High => "Carga CPU: Alta",
                    _ => "Carga CPU: Off"
                };

                bool cpuActive = settings.CpuAuxLoad != CpuAuxLoadLevel.Off;
                if (cpuActive)
                {
                    ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.StatusAmber);
                    ImGui.PushStyleColor(ImGuiCol.Text, ThemeManager.StatusAmber);
                }

                if (ImGui.Button(cpuLabel, new Vector2(0f, 28f)))
                {
                    settings.CycleCpuAuxLoad();
                }

                if (cpuActive)
                {
                    ImGui.PopStyleColor(2);
                }

                ImGui.SameLine();
                string ramLabel = settings.RamTestEnabled ? "Teste RAM: Ativo" : "Teste RAM: Off";
                if (settings.RamTestEnabled)
                {
                    ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.StatusGreen);
                    ImGui.PushStyleColor(ImGuiCol.Text, ThemeManager.StatusGreen);
                }

                if (ImGui.Button(ramLabel, new Vector2(0f, 28f)))
                {
                    settings.ToggleRamTest();
                }

                if (settings.RamTestEnabled)
                {
                    ImGui.PopStyleColor(2);
                }
            }

            // Right-side controls: GPU selector + Session buttons + Settings popover (NO fullscreen button)
            float rightControlsWidth = 492f;
            float targetX = Math.Max(ImGui.GetCursorPosX() + 12f, width - rightControlsWidth - 10f);
            ImGui.SameLine();
            ImGui.SetCursorPosX(targetX);

            // GPU Selector dropdown
            ImGui.SetNextItemWidth(195f);
            if (ImGui.BeginCombo("##GpuCombo", activeAdapter.DisplayLabel, ImGuiComboFlags.None))
            {
                for (int i = 0; i < adapters.Count; i++)
                {
                    bool selected = adapters[i].Index == activeAdapter.Index;
                    if (ImGui.Selectable(adapters[i].DisplayLabel, selected))
                    {
                        if (!selected)
                        {
                            GpuSelected?.Invoke(adapters[i].Index);
                        }
                    }

                    if (selected)
                    {
                        ImGui.SetItemDefaultFocus();
                    }
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine(0f, 8f);

            // Session controls
            bool isRunning = timer.State == SessionRunState.Running;
            if (isRunning)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, ThemeManager.AccentBlue);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThemeManager.AccentBlueHover);
            }
            if (ImGui.Button("Iniciar", new Vector2(62f, 28f)))
            {
                StartRequested?.Invoke();
            }
            if (isRunning)
            {
                ImGui.PopStyleColor(2);
            }

            ImGui.SameLine();
            if (ImGui.Button("Pausar", new Vector2(60f, 28f)))
            {
                PauseRequested?.Invoke();
            }

            ImGui.SameLine();
            if (ImGui.Button("Parar", new Vector2(52f, 28f)))
            {
                StopRequested?.Invoke();
            }

            ImGui.SameLine();
            if (ImGui.Button("Zerar", new Vector2(50f, 28f)))
            {
                ResetTimerRequested?.Invoke();
            }

            ImGui.SameLine(0f, 8f);
            if (ImGui.Button("Ajustes", new Vector2(64f, 28f)))
            {
                ImGui.OpenPopup("##SettingsPopover");
            }

            RenderSettingsPopover(settings);
        }

        // Bottom hairline divider
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        Vector2 pMax = ImGui.GetWindowPos() + ImGui.GetWindowSize();
        Vector2 pMin = ImGui.GetWindowPos();
        dl.AddLine(new Vector2(pMin.X, pMax.Y - 1f), new Vector2(pMax.X, pMax.Y - 1f), ThemeManager.HexU32(0x222A35));

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private void RenderModeButton(string label, TestMode mode, TestMode current)
    {
        bool active = mode == current;
        if (active)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, ThemeManager.AccentBlue);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThemeManager.AccentBlueHover);
            ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.AccentCyan);
        }

        if (ImGui.Button(label, new Vector2(0f, 28f)))
        {
            if (!active)
            {
                ModeSelected?.Invoke(mode);
            }
        }

        if (active)
        {
            ImGui.PopStyleColor(3);
        }
    }

    private static void RenderSettingsPopover(AppSettings settings)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12f, 12f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 8f));
        ImGui.SetNextWindowSize(new Vector2(280f, 0f), ImGuiCond.Appearing);

        if (ImGui.BeginPopup("##SettingsPopover"))
        {
            ImGui.TextColored(ThemeManager.TextPrimary, "Ajustes do Modo Ativo");
            ImGui.Separator();

            // Render scale slider (50% - 200%)
            int rs = settings.RenderScalePercent;
            ImGui.TextColored(ThemeManager.TextSecondary, $"Escala de Resolução: {rs}%");
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.SliderInt("##RenderScale", ref rs, AppSettings.MinRenderScalePercent, AppSettings.MaxRenderScalePercent, "%d%%"))
            {
                // Snap in steps of 25% for crisp scaling
                int snapped = ((rs + 12) / 25) * 25;
                settings.SetRenderScalePercent(snapped);
            }

            // FPS Limit / V-Sync
            ImGui.TextColored(ThemeManager.TextSecondary, "Limite de FPS / V-Sync");
            RenderOptionChip("30", settings.FpsLimit == FpsLimitMode.Limit30, () => settings.FpsLimit = FpsLimitMode.Limit30, 58f);
            ImGui.SameLine();
            RenderOptionChip("60", settings.FpsLimit == FpsLimitMode.Limit60, () => settings.FpsLimit = FpsLimitMode.Limit60, 58f);
            ImGui.SameLine();
            RenderOptionChip("V-Sync", settings.FpsLimit == FpsLimitMode.VSync, () => settings.FpsLimit = FpsLimitMode.VSync, 64f);
            ImGui.SameLine();
            RenderOptionChip("Livre", settings.FpsLimit == FpsLimitMode.Unlimited, () => settings.FpsLimit = FpsLimitMode.Unlimited, 58f);

            // Quality / Density
            ImGui.TextColored(ThemeManager.TextSecondary, "Qualidade / Densidade");
            RenderOptionChip("Baixa", settings.Density == RenderDensity.Low, () => settings.Density = RenderDensity.Low, 80f);
            ImGui.SameLine();
            RenderOptionChip("Padrão", settings.Density == RenderDensity.Standard, () => settings.Density = RenderDensity.Standard, 82f);
            ImGui.SameLine();
            RenderOptionChip("Alta", settings.Density == RenderDensity.High, () => settings.Density = RenderDensity.High, 80f);

            // Gaming subcycle selector (only in Gaming mode)
            if (settings.ActiveMode == TestMode.Gaming)
            {
                ImGui.Separator();
                ImGui.TextColored(ThemeManager.TextSecondary, "Subciclo do Modo Gaming");
                RenderOptionChip("Auto", settings.GamingSubcycle == GamingSubcycleMode.Auto, () => settings.GamingSubcycle = GamingSubcycleMode.Auto, 80f);
                ImGui.SameLine();
                RenderOptionChip("FPS", settings.GamingSubcycle == GamingSubcycleMode.Fps, () => settings.GamingSubcycle = GamingSubcycleMode.Fps, 82f);
                ImGui.SameLine();
                RenderOptionChip("Horda", settings.GamingSubcycle == GamingSubcycleMode.Horde, () => settings.GamingSubcycle = GamingSubcycleMode.Horde, 80f);
            }

            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
    }

    private static void RenderOptionChip(string label, bool selected, Action onClick, float width)
    {
        if (selected)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, ThemeManager.AccentBlue);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThemeManager.AccentBlueHover);
        }

        if (ImGui.Button(label, new Vector2(width, 26f)))
        {
            onClick();
        }

        if (selected)
        {
            ImGui.PopStyleColor(2);
        }
    }

    private void RenderLeftSidebar(
        float width,
        float height,
        AppSettings settings,
        SessionTimer timer,
        FrameMetricsSnapshot fps,
        HardwareSnapshot hw,
        TelemetryHistoryBuffer history)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.BgSidebar);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f, 8f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 6f));

        if (ImGui.BeginChild("##Sidebar", new Vector2(width, height), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            float cardW = width - 16f;

            // 1. Timer Card
            BeginMetricCard("##TimerCard", cardW, 64f);
            ImGui.TextColored(ThemeManager.TextMuted, "CRONÔMETRO");
            ImGui.SameLine(cardW - 86f);
            (string badgeText, Vector4 badgeColor) = timer.State switch
            {
                SessionRunState.Running => ("ATIVO", ThemeManager.StatusGreen),
                SessionRunState.Paused => ("PAUSADO", ThemeManager.StatusAmber),
                _ => ("PARADO", ThemeManager.TextMuted)
            };
            ImGui.TextColored(badgeColor, badgeText);

            ImGui.PushFont(_theme.FontTimerLarge, 0f);
            ImGui.TextUnformatted(timer.FormatElapsed());
            ImGui.PopFont();
            EndMetricCard();

            // 2. Thermal Throttling Card
            (string thLabel, Vector4 thColor) = hw.ThrottlingLevel switch
            {
                ThrottlingLevel.Active => ("THROTTLING ATIVO", ThemeManager.StatusRed),
                ThrottlingLevel.Warning => ("ATENÇÃO (TEMP. ALTA)", ThemeManager.StatusAmber),
                _ => ("NORMAL", ThemeManager.StatusGreen)
            };
            BeginMetricCard("##ThrottleCard", cardW, 46f, thColor);
            ImDrawListPtr tdl = ImGui.GetWindowDrawList();
            Vector2 dotPos = ImGui.GetCursorScreenPos() + new Vector2(5f, 14f);
            tdl.AddCircleFilled(dotPos, 4.5f, ImGui.ColorConvertFloat4ToU32(thColor));
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 16f);
            ImGui.BeginGroup();
            ImGui.TextColored(ThemeManager.TextMuted, "Thermal Throttling");
            ImGui.PushFont(_theme.FontBold, 0f);
            ImGui.TextColored(thColor, thLabel);
            ImGui.PopFont();
            ImGui.EndGroup();
            ImGui.SameLine(cardW - 62f);
            ImGui.PushFont(_theme.FontMono, 0f);
            ImGui.TextColored(ThemeManager.TextSecondary, $"{hw.ThrottlingEventCount} ev.");
            ImGui.PopFont();
            EndMetricCard();

            // 3. FPS Card
            BeginMetricCard("##FpsCard", cardW, 56f);
            ImGui.PushFont(_theme.FontBold, 0f);
            ImGui.TextColored(ThemeManager.TextSecondary, "FPS");
            ImGui.PopFont();
            ImGui.SameLine(cardW - 196f);
            ImGui.PushFont(_theme.FontMono, 0f);
            ImGui.TextColored(ThemeManager.AccentCyan, $"{fps.CurrentFps,5:0}");
            ImGui.SameLine();
            ImGui.TextColored(ThemeManager.TextSecondary, $"1% {fps.OnePercentLowFps,3:0}");
            ImGui.SameLine();
            ImGui.TextColored(ThemeManager.TextMuted, $"{fps.CurrentFrametimeMs,5:0.0}ms");

            ImGui.TextColored(ThemeManager.TextMuted,
                $"Mín {fps.MinFps:0}   Méd {fps.AverageFps:0}   Máx {fps.MaxFps:0}");
            ImGui.PopFont();
            EndMetricCard();

            // 4. CPU Card
            BeginMetricCard("##CpuCard", cardW, 64f);
            ImGui.PushFont(_theme.FontBold, 0f);
            ImGui.TextColored(ThemeManager.TextSecondary, "CPU");
            ImGui.PopFont();
            ImGui.SameLine(cardW - 175f);
            ImGui.PushFont(_theme.FontMono, 0f);
            ImGui.TextColored(ThemeManager.AccentCyan, hw.CpuLoadPercent.HasValue ? $"{hw.CpuLoadPercent.Value,3:0}%" : "N/D ");
            ImGui.SameLine();
            ImGui.TextColored(ThemeManager.StatusAmber, hw.CpuTempC.HasValue ? $"{hw.CpuTempC.Value,3:0}°C" : " N/D");
            ImGui.SameLine();
            ImGui.TextColored(ThemeManager.TextMuted, hw.CpuPowerWatts.HasValue ? $"{hw.CpuPowerWatts.Value,3:0}W" : " N/D");
            ImGui.PopFont();

            DrawThinBar((hw.CpuLoadPercent ?? 0f) / 100f, ThemeManager.AccentBlue);
            ImGui.PushFont(_theme.FontMono, 0f);
            string cpuClock = hw.CpuClockMhz.HasValue ? $"{hw.CpuClockMhz.Value:0} MHz" : "Clock: N/D";
            string cpuMinMax = (hw.CpuTempMinC.HasValue && hw.CpuTempMaxC.HasValue)
                ? $"Mín {hw.CpuTempMinC:0}°  Máx {hw.CpuTempMaxC:0}°"
                : "Sensores Fase 4";
            ImGui.TextColored(ThemeManager.TextMuted, $"{cpuClock}  |  {cpuMinMax}");
            ImGui.PopFont();
            EndMetricCard();

            // 5. GPU Card
            BeginMetricCard("##GpuCard", cardW, 64f);
            ImGui.PushFont(_theme.FontBold, 0f);
            ImGui.TextColored(ThemeManager.TextSecondary, "GPU");
            ImGui.PopFont();
            ImGui.SameLine(cardW - 175f);
            ImGui.PushFont(_theme.FontMono, 0f);
            ImGui.TextColored(ThemeManager.StatusGreen, hw.GpuLoadPercent.HasValue ? $"{hw.GpuLoadPercent.Value,3:0}%" : "N/D ");
            ImGui.SameLine();
            ImGui.TextColored(ThemeManager.StatusOrange, hw.GpuTempC.HasValue ? $"{hw.GpuTempC.Value,3:0}°C" : " N/D");
            ImGui.SameLine();
            ImGui.TextColored(ThemeManager.TextMuted, hw.GpuPowerWatts.HasValue ? $"{hw.GpuPowerWatts.Value,3:0}W" : " N/D");
            ImGui.PopFont();

            DrawThinBar((hw.GpuLoadPercent ?? 0f) / 100f, ThemeManager.StatusGreen);
            ImGui.PushFont(_theme.FontMono, 0f);
            string gpuClock = hw.GpuCoreClockMhz.HasValue ? $"{hw.GpuCoreClockMhz.Value:0} MHz" : "Clock: N/D";
            string hotSpot = hw.GpuHotSpotTempC.HasValue ? $"HotSpot {hw.GpuHotSpotTempC:0}°" : "HotSpot: N/D";
            ImGui.TextColored(ThemeManager.TextMuted, $"{gpuClock}  |  {hotSpot}");
            ImGui.PopFont();
            EndMetricCard();

            // 6. VRAM & RAM Dual Cards
            float halfW = (cardW - 6f) * 0.5f;

            // VRAM
            BeginMetricCard("##VramCard", halfW, 56f);
            float vramRatio = (hw.VramUsedBytes.HasValue && hw.VramTotalBytes is > 0)
                ? (float)Math.Clamp((double)hw.VramUsedBytes.Value / hw.VramTotalBytes.Value, 0.0, 1.0)
                : 0f;
            ImGui.PushFont(_theme.FontBold, 0f);
            ImGui.TextColored(ThemeManager.TextSecondary, "VRAM");
            ImGui.PopFont();
            ImGui.SameLine(halfW - 44f);
            ImGui.PushFont(_theme.FontMono, 0f);
            ImGui.TextColored(ThemeManager.AccentPurple, hw.VramTotalBytes is > 0 ? $"{vramRatio * 100f:0}%" : "N/D");
            ImGui.PopFont();
            DrawThinBar(vramRatio, ThemeManager.AccentPurple);
            ImGui.PushFont(_theme.FontMono, 0f);
            string vramLabel = (hw.VramUsedBytes.HasValue && hw.VramTotalBytes is > 0)
                ? $"{FormatGb(hw.VramUsedBytes.Value)}/{FormatGb(hw.VramTotalBytes.Value)}"
                : "N/D";
            ImGui.TextColored(ThemeManager.TextMuted, vramLabel);
            ImGui.PopFont();
            EndMetricCard();

            ImGui.SameLine(0f, 6f);

            // RAM
            BeginMetricCard("##RamCard", halfW, 56f);
            float ramRatio = hw.RamTotalBytes > 0
                ? (float)Math.Clamp((double)hw.RamUsedBytes / hw.RamTotalBytes, 0.0, 1.0)
                : 0f;
            ImGui.PushFont(_theme.FontBold, 0f);
            ImGui.TextColored(ThemeManager.TextSecondary, "RAM");
            ImGui.PopFont();
            ImGui.SameLine(halfW - 44f);
            ImGui.PushFont(_theme.FontMono, 0f);
            ImGui.TextColored(ThemeManager.AccentCyan, hw.RamTotalBytes > 0 ? $"{ramRatio * 100f:0}%" : "N/D");
            ImGui.PopFont();
            DrawThinBar(ramRatio, ThemeManager.AccentCyan);
            ImGui.PushFont(_theme.FontMono, 0f);
            string ramLabel = hw.RamTotalBytes > 0
                ? $"{FormatGb(hw.RamUsedBytes)}/{FormatGb(hw.RamTotalBytes)}"
                : "N/D";
            ImGui.TextColored(ThemeManager.TextMuted, ramLabel);
            ImGui.PopFont();
            EndMetricCard();

            // 7. Real-Time ImPlot History Card (fills remaining vertical space cleanly)
            float remainingH = Math.Max(110f, ImGui.GetContentRegionAvail().Y);
            BeginMetricCard("##PlotCard", cardW, remainingH);
            ImGui.TextColored(ThemeManager.TextSecondary, "Histórico (60s)");
            ImGui.SameLine(cardW - 120f);
            ImGui.PushFont(_theme.FontMono, 0f);
            string fanText = hw.FanRpm.HasValue ? $"Fan {hw.FanRpm.Value} RPM" : "Fan: N/D";
            ImGui.TextColored(ThemeManager.TextMuted, fanText);
            ImGui.PopFont();

            float plotHeight = Math.Max(68f, ImGui.GetContentRegionAvail().Y - 2f);
            ImPlotFlags plotFlags =
                ImPlotFlags.NoTitle |
                ImPlotFlags.NoMenus |
                ImPlotFlags.NoBoxSelect |
                ImPlotFlags.NoMouseText |
                ImPlotFlags.NoInputs;

            if (ImPlot.BeginPlot("##TelemetryPlot", new Vector2(-1f, plotHeight), plotFlags))
            {
                ImPlotAxisFlags axisFlags =
                    ImPlotAxisFlags.NoLabel |
                    ImPlotAxisFlags.NoTickLabels |
                    ImPlotAxisFlags.NoHighlight;

                ImPlot.SetupAxes(string.Empty, string.Empty, axisFlags, ImPlotAxisFlags.NoLabel | ImPlotAxisFlags.NoHighlight);
                ImPlot.SetupAxisLimits(ImAxis.X1, 0, history.Capacity - 1, ImPlotCond.Always);
                ImPlot.SetupAxisLimits(ImAxis.Y1, 0, 160, ImPlotCond.Always);

                if (history.Count > 1)
                {
                    fixed (float* pX = history.TimeSeconds)
                    fixed (float* pFps = history.Fps)
                    fixed (float* pCpu = history.CpuTemp)
                    fixed (float* pGpu = history.GpuTemp)
                    {
                        ImPlot.PushStyleColor(ImPlotCol.Line, ThemeManager.AccentCyan);
                        ImPlot.PlotLine("FPS", pX, pFps, history.Count);
                        ImPlot.PopStyleColor();

                        if (hw.CpuTempC.HasValue)
                        {
                            ImPlot.PushStyleColor(ImPlotCol.Line, ThemeManager.AccentBlue);
                            ImPlot.PlotLine("CPU°C", pX, pCpu, history.Count);
                            ImPlot.PopStyleColor();
                        }

                        if (hw.GpuTempC.HasValue)
                        {
                            ImPlot.PushStyleColor(ImPlotCol.Line, ThemeManager.StatusOrange);
                            ImPlot.PlotLine("GPU°C", pX, pGpu, history.Count);
                            ImPlot.PopStyleColor();
                        }
                    }
                }

                ImPlot.EndPlot();
            }

            EndMetricCard();
        }

        // Right vertical divider
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        Vector2 pMin = ImGui.GetWindowPos();
        Vector2 pMax = pMin + ImGui.GetWindowSize();
        dl.AddLine(new Vector2(pMax.X - 1f, pMin.Y), new Vector2(pMax.X - 1f, pMax.Y), ThemeManager.HexU32(0x222A35));

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private void RenderViewportZone(
        float width,
        float height,
        SessionRunState runState,
        nint viewportSrvPtr,
        string? subtleCornerTag)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.Hex(0x070A0F));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);

        if (ImGui.BeginChild("##Viewport3D", new Vector2(width, height), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            Vector2 avail = ImGui.GetContentRegionAvail();
            LastViewportWidth = Math.Max(64, (int)avail.X);
            LastViewportHeight = Math.Max(64, (int)avail.Y);

            Vector2 origin = ImGui.GetCursorScreenPos();
            if (viewportSrvPtr != nint.Zero)
            {
                var texRef = new ImTextureRef(null, new ImTextureID((nuint)viewportSrvPtr));
                ImGui.Image(texRef, avail);
            }

            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            // Optional subtle corner tag (e.g. Gaming subcycle or Phase 1 preview label)
            if (!string.IsNullOrEmpty(subtleCornerTag))
            {
                Vector2 txtSize = ImGui.CalcTextSize(subtleCornerTag);
                Vector2 pad = new(10f, 5f);
                Vector2 boxMax = new(origin.X + avail.X - 12f, origin.Y + 12f + txtSize.Y + pad.Y * 2f);
                Vector2 boxMin = new(boxMax.X - txtSize.X - pad.X * 2f, origin.Y + 12f);
                dl.AddRectFilled(boxMin, boxMax, ThemeManager.HexU32(0x0C111A, 0.78f), 6f);
                dl.AddRect(boxMin, boxMax, ThemeManager.HexU32(0x2A364A, 0.85f), 6f);
                dl.AddText(boxMin + pad, ThemeManager.HexU32(0xCBD6E4), subtleCornerTag);
            }

            if (runState == SessionRunState.Paused)
            {
                const string pausedMsg = "Execução Pausada";
                Vector2 txtSize = ImGui.CalcTextSize(pausedMsg);
                Vector2 center = origin + avail * 0.5f;
                Vector2 boxMin = center - txtSize * 0.5f - new Vector2(18f, 10f);
                Vector2 boxMax = center + txtSize * 0.5f + new Vector2(18f, 10f);
                dl.AddRectFilled(origin, origin + avail, ThemeManager.HexU32(0x080C12, 0.48f));
                dl.AddRectFilled(boxMin, boxMax, ThemeManager.HexU32(0x141B26, 0.94f), 8f);
                dl.AddRect(boxMin, boxMax, ThemeManager.HexU32(0x2E3B50), 8f);
                dl.AddText(center - txtSize * 0.5f, ThemeManager.HexU32(0xDCE5F0), pausedMsg);
            }
        }

        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }

    private void RenderFooter(
        float width,
        SystemIdentity identity,
        GpuAdapterInfo activeAdapter,
        bool isWarpFallback,
        HardwareSnapshot hw)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.BgFooter);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 5f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 0f));

        if (ImGui.BeginChild("##FooterBar", new Vector2(width, FooterHeight), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 pMin = ImGui.GetWindowPos();
            Vector2 pMax = pMin + ImGui.GetWindowSize();
            dl.AddLine(new Vector2(pMin.X, pMin.Y), new Vector2(pMax.X, pMin.Y), ThemeManager.HexU32(0x222A35));

            // Left: Automatic machine identification
            string totalRam = identity.TotalRamBytes > 0 ? FormatGb(identity.TotalRamBytes) : "RAM N/D";
            string hwText = $"{identity.MachineModel}  •  {identity.CpuName}  •  {totalRam}  •  {activeAdapter.Name}";
            ImGui.TextColored(ThemeManager.TextPrimary, hwText);

            // Right: Real system date/time
            string clockText = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
            ImGui.PushFont(_theme.FontMono, 0f);
            float clockW = ImGui.CalcTextSize(clockText).X;
            ImGui.PopFont();

            // Center badges (Battery/AC + OS/WinPE + optional WARP/non-admin warning)
            string powerText = FormatPowerBadge(hw.Battery);
            string envText = identity.OsDisplayName;
            string? warnText = isWarpFallback
                ? "WARP (Software / Sem Driver GPU)"
                : (!identity.IsWinPe && !identity.IsElevated ? "Sem Admin (Sensores Limitados)" : null);

            float badgesW = ImGui.CalcTextSize(powerText).X + ImGui.CalcTextSize(envText).X + 36f;
            if (warnText is not null)
            {
                badgesW += ImGui.CalcTextSize(warnText).X + 18f;
            }

            float badgesStartX = Math.Max(width - clockW - badgesW - 24f, width * 0.50f);
            ImGui.SameLine();
            ImGui.SetCursorPosX(badgesStartX);

            Vector4 powerColor = hw.Battery.IsAcOnline ? ThemeManager.StatusGreen : ThemeManager.StatusAmber;
            ImGui.TextColored(powerColor, powerText);
            ImGui.SameLine();
            ImGui.TextColored(ThemeManager.TextMuted, "|");
            ImGui.SameLine();
            ImGui.TextColored(ThemeManager.TextSecondary, envText);

            if (warnText is not null)
            {
                ImGui.SameLine();
                ImGui.TextColored(ThemeManager.TextMuted, "|");
                ImGui.SameLine();
                ImGui.TextColored(ThemeManager.StatusAmber, warnText);
            }

            ImGui.SameLine();
            ImGui.SetCursorPosX(width - clockW - 12f);
            ImGui.PushFont(_theme.FontMono, 0f);
            ImGui.TextColored(ThemeManager.TextPrimary, clockText);
            ImGui.PopFont();
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private static void BeginMetricCard(string id, float width, float height, Vector4? customBorder = null)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.BgCard);
        ImGui.PushStyleColor(ImGuiCol.Border, customBorder ?? ThemeManager.BorderSubtle);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(9f, 6f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 3f));
        ImGui.BeginChild(id, new Vector2(width, height), ImGuiChildFlags.Borders,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
    }

    private static void EndMetricCard()
    {
        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(2);
    }

    private static void DrawThinBar(float fraction, Vector4 fillColor)
    {
        fraction = Math.Clamp(fraction, 0f, 1f);
        Vector2 avail = ImGui.GetContentRegionAvail();
        Vector2 p0 = ImGui.GetCursorScreenPos();
        float h = 5f;
        Vector2 p1 = new(p0.X + Math.Max(20f, avail.X), p0.Y + h);
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(p0, p1, ThemeManager.HexU32(0x0E131B), 3f);
        if (fraction > 0.005f)
        {
            Vector2 pf = new(p0.X + Math.Max(4f, (p1.X - p0.X) * fraction), p0.Y + h);
            dl.AddRectFilled(p0, pf, ImGui.ColorConvertFloat4ToU32(fillColor), 3f);
        }
        ImGui.Dummy(new Vector2(avail.X, h + 1f));
    }

    private static string FormatGb(ulong bytes)
    {
        double gb = bytes / (1024.0 * 1024.0 * 1024.0);
        return gb >= 10.0 ? $"{gb:0.#} GB" : $"{gb:0.0} GB";
    }

    private static string FormatPowerBadge(BatteryStatus b)
    {
        if (!b.IsAvailable)
        {
            return "AC";
        }

        string prefix = b.IsAcOnline ? "AC" : "Bateria";
        if (b.ChargePercent.HasValue)
        {
            string suffix = b.IsCharging ? " (Carreg.)" : string.Empty;
            return $"{prefix} {b.ChargePercent.Value}%{suffix}";
        }

        return prefix;
    }
}
