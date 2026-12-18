using System.Numerics;
using Hexa.NET.ImGui;
using Hexa.NET.ImPlot;
using MonkeyBench.Core.Models;
using MonkeyBench.Core.Services;

namespace MonkeyBench.App.UI;

public sealed unsafe class DashboardUI
{
    private const float TopBarHeight = 46f;
    private const float FooterHeight = 30f;
    private const float SidebarWidth = 310f;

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
        AuxiliaryWorkloadStatus auxStatus,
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

            RenderLeftSidebar(SidebarWidth, middleHeight, timer, frameMetrics, hw, auxStatus, history);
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
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 8f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 0f));

        if (ImGui.BeginChild("##TopBar", new Vector2(width, TopBarHeight), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            // Segmented mode pill tray
            ImDrawListPtr topDl = ImGui.GetWindowDrawList();
            Vector2 trayMin = ImGui.GetCursorScreenPos() - new Vector2(3f, 2f);

            RenderModeButton("Estabilidade", TestMode.Stability, settings.ActiveMode);
            ImGui.SameLine(0f, 4f);
            RenderModeButton("Desempenho", TestMode.Performance, settings.ActiveMode);
            ImGui.SameLine(0f, 4f);
            RenderModeButton("Gaming", TestMode.Gaming, settings.ActiveMode);

            Vector2 trayMax = new(ImGui.GetItemRectMax().X + 3f, ImGui.GetItemRectMax().Y + 2f);
            topDl.AddRect(trayMin, trayMax, ThemeManager.HexU32(0x283344), 7f);

            // Contextual auxiliary workload toggles (ONLY visible in Stability mode)
            if (settings.ActiveMode == TestMode.Stability)
            {
                ImGui.SameLine(0f, 12f);
                Vector2 sepPos = ImGui.GetCursorScreenPos();
                topDl.AddLine(new Vector2(sepPos.X - 6f, sepPos.Y + 3f), new Vector2(sepPos.X - 6f, sepPos.Y + 25f), ThemeManager.HexU32(0x263040));

                string cpuLabel = settings.CpuAuxLoad switch
                {
                    CpuAuxLoadLevel.Medium => "Carga CPU: Média",
                    CpuAuxLoadLevel.High => "Carga CPU: Alta",
                    _ => "Carga CPU: Off"
                };

                bool cpuActive = settings.CpuAuxLoad != CpuAuxLoadLevel.Off;
                if (cpuActive)
                {
                    Vector4 cCol = settings.CpuAuxLoad == CpuAuxLoadLevel.High ? ThemeManager.StatusOrange : ThemeManager.StatusAmber;
                    ImGui.PushStyleColor(ImGuiCol.Border, cCol);
                    ImGui.PushStyleColor(ImGuiCol.Text, cCol);
                }

                if (ImGui.Button(cpuLabel, new Vector2(0f, 29f)))
                {
                    settings.CycleCpuAuxLoad();
                }

                if (cpuActive)
                {
                    ImGui.PopStyleColor(2);
                }

                ImGui.SameLine(0f, 6f);
                // Capture state BEFORE button click to guarantee balanced PushStyleColor/PopStyleColor!
                bool ramActive = settings.RamTestEnabled;
                string ramLabel = ramActive ? "Teste RAM: Ativo" : "Teste RAM: Off";
                if (ramActive)
                {
                    ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.StatusGreen);
                    ImGui.PushStyleColor(ImGuiCol.Text, ThemeManager.StatusGreen);
                }

                if (ImGui.Button(ramLabel, new Vector2(0f, 29f)))
                {
                    settings.ToggleRamTest();
                }

                if (ramActive)
                {
                    ImGui.PopStyleColor(2);
                }
            }

            // Right-side controls with exact computed width so "Ajustes" never clips
            const float gpuComboW = 192f;
            const float btnStartW = 60f;
            const float btnPauseW = 60f;
            const float btnStopW = 52f;
            const float btnResetW = 52f;
            const float btnSettingsW = 68f;
            // Total = combo + 8 + 60 + 4 + 60 + 4 + 52 + 4 + 52 + 8 + 68 = 512f
            const float rightGroupW = gpuComboW + 8f + btnStartW + 4f + btnPauseW + 4f + btnStopW + 4f + btnResetW + 8f + btnSettingsW;

            float rightStartX = Math.Max(ImGui.GetCursorPosX() + 10f, width - rightGroupW - 12f);
            ImGui.SameLine();
            ImGui.SetCursorPosX(rightStartX);

            // GPU Selector dropdown
            ImGui.SetNextItemWidth(gpuComboW);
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

            bool isRunning = timer.State == SessionRunState.Running;
            if (isRunning)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, ThemeManager.AccentBlue);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThemeManager.AccentBlueHover);
            }
            if (ImGui.Button("Iniciar", new Vector2(btnStartW, 29f)))
            {
                StartRequested?.Invoke();
            }
            if (isRunning)
            {
                ImGui.PopStyleColor(2);
            }

            ImGui.SameLine(0f, 4f);
            bool isPaused = timer.State == SessionRunState.Paused;
            if (isPaused)
            {
                ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.StatusAmber);
                ImGui.PushStyleColor(ImGuiCol.Text, ThemeManager.StatusAmber);
            }
            if (ImGui.Button("Pausar", new Vector2(btnPauseW, 29f)))
            {
                PauseRequested?.Invoke();
            }
            if (isPaused)
            {
                ImGui.PopStyleColor(2);
            }

            ImGui.SameLine(0f, 4f);
            if (ImGui.Button("Parar", new Vector2(btnStopW, 29f)))
            {
                StopRequested?.Invoke();
            }

            ImGui.SameLine(0f, 4f);
            if (ImGui.Button("Zerar", new Vector2(btnResetW, 29f)))
            {
                ResetTimerRequested?.Invoke();
            }

            ImGui.SameLine(0f, 8f);
            if (ImGui.Button("Ajustes", new Vector2(btnSettingsW, 29f)))
            {
                ImGui.OpenPopup("##SettingsPopover");
            }

            RenderSettingsPopover(settings);
        }

        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        Vector2 pMin = ImGui.GetWindowPos();
        Vector2 pMax = pMin + ImGui.GetWindowSize();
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
            ImGui.PushFont(_theme.FontBold, 14f);
        }

        if (ImGui.Button(label, new Vector2(0f, 29f)))
        {
            if (!active)
            {
                ModeSelected?.Invoke(mode);
            }
        }

        if (active)
        {
            ImGui.PopFont();
            ImGui.PopStyleColor(3);
        }
    }

    private void RenderSettingsPopover(AppSettings settings)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12f, 12f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 8f));
        ImGui.SetNextWindowSize(new Vector2(286f, 0f), ImGuiCond.Appearing);

        if (ImGui.BeginPopup("##SettingsPopover"))
        {
            ImGui.PushFont(_theme.FontBold, 14.5f);
            TextColoredUnformatted(ThemeManager.TextPrimary, "Ajustes do Modo Ativo");
            ImGui.PopFont();
            ImGui.Separator();

            int rs = settings.RenderScalePercent;
            TextColoredUnformatted(ThemeManager.TextSecondary, $"Escala de Resolução: {rs}%");
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.SliderInt("##RenderScale", ref rs, AppSettings.MinRenderScalePercent, AppSettings.MaxRenderScalePercent, "%d%%"))
            {
                int snapped = ((rs + 12) / 25) * 25;
                settings.SetRenderScalePercent(snapped);
            }

            TextColoredUnformatted(ThemeManager.TextSecondary, "Limite de FPS / V-Sync");
            RenderOptionChip("30", settings.FpsLimit == FpsLimitMode.Limit30, () => settings.FpsLimit = FpsLimitMode.Limit30, 59f);
            ImGui.SameLine();
            RenderOptionChip("60", settings.FpsLimit == FpsLimitMode.Limit60, () => settings.FpsLimit = FpsLimitMode.Limit60, 59f);
            ImGui.SameLine();
            RenderOptionChip("V-Sync", settings.FpsLimit == FpsLimitMode.VSync, () => settings.FpsLimit = FpsLimitMode.VSync, 66f);
            ImGui.SameLine();
            RenderOptionChip("Livre", settings.FpsLimit == FpsLimitMode.Unlimited, () => settings.FpsLimit = FpsLimitMode.Unlimited, 59f);

            TextColoredUnformatted(ThemeManager.TextSecondary, "Qualidade / Densidade");
            RenderOptionChip("Baixa", settings.Density == RenderDensity.Low, () => settings.Density = RenderDensity.Low, 82f);
            ImGui.SameLine();
            RenderOptionChip("Padrão", settings.Density == RenderDensity.Standard, () => settings.Density = RenderDensity.Standard, 84f);
            ImGui.SameLine();
            RenderOptionChip("Alta", settings.Density == RenderDensity.High, () => settings.Density = RenderDensity.High, 82f);

            if (settings.ActiveMode == TestMode.Gaming)
            {
                ImGui.Separator();
                TextColoredUnformatted(ThemeManager.TextSecondary, "Subciclo do Modo Gaming");
                RenderOptionChip("Auto", settings.GamingSubcycle == GamingSubcycleMode.Auto, () => settings.GamingSubcycle = GamingSubcycleMode.Auto, 82f);
                ImGui.SameLine();
                RenderOptionChip("FPS", settings.GamingSubcycle == GamingSubcycleMode.Fps, () => settings.GamingSubcycle = GamingSubcycleMode.Fps, 84f);
                ImGui.SameLine();
                RenderOptionChip("Horda", settings.GamingSubcycle == GamingSubcycleMode.Horde, () => settings.GamingSubcycle = GamingSubcycleMode.Horde, 82f);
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
        SessionTimer timer,
        FrameMetricsSnapshot fps,
        HardwareSnapshot hw,
        AuxiliaryWorkloadStatus auxStatus,
        TelemetryHistoryBuffer history)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.BgSidebar);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f, 8f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 6f));

        if (ImGui.BeginChild("##Sidebar", new Vector2(width, height), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            float cardW = width - 16f;

            // 1. Timer Card (Large 28px tabular monospace clock + tinted status pill)
            BeginMetricCard("##TimerCard", cardW, 66f);
            ImGui.PushFont(_theme.FontRegular, 12f);
            TextColoredUnformatted(ThemeManager.TextMuted, "CRONÔMETRO");
            ImGui.PopFont();

            (string badgeText, Vector4 badgeColor) = timer.State switch
            {
                SessionRunState.Running => ("ATIVO", ThemeManager.StatusGreen),
                SessionRunState.Paused => ("PAUSADO", ThemeManager.StatusAmber),
                _ => ("PARADO", ThemeManager.TextMuted)
            };
            DrawRightAlignedPill(cardW - 10f, badgeText, badgeColor);

            ImGui.PushFont(_theme.FontTimerLarge, 28f);
            TextColoredUnformatted(ThemeManager.TextPrimary, timer.FormatElapsed());
            ImGui.PopFont();
            EndMetricCard();

            // 2. Thermal Throttling Card
            (string thLabel, Vector4 thColor) = hw.ThrottlingLevel switch
            {
                ThrottlingLevel.Active => (string.IsNullOrEmpty(hw.ThrottlingReason) ? "THROTTLING ATIVO" : $"ATIVO ({hw.ThrottlingReason})", ThemeManager.StatusRed),
                ThrottlingLevel.Warning => ("ATENÇÃO (TEMP. ALTA)", ThemeManager.StatusAmber),
                _ => ("NORMAL", ThemeManager.StatusGreen)
            };
            Vector4 thBorder = new(thColor.X, thColor.Y, thColor.Z, 0.45f);
            BeginMetricCard("##ThrottleCard", cardW, 48f, thBorder);
            ImDrawListPtr tdl = ImGui.GetWindowDrawList();
            Vector2 dotPos = ImGui.GetCursorScreenPos() + new Vector2(5f, 16f);
            tdl.AddCircleFilled(dotPos, 5f, ImGui.ColorConvertFloat4ToU32(thColor));
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 16f);
            ImGui.BeginGroup();
            ImGui.PushFont(_theme.FontRegular, 12f);
            TextColoredUnformatted(ThemeManager.TextMuted, "Thermal Throttling");
            ImGui.PopFont();
            ImGui.PushFont(_theme.FontBold, 13.5f);
            TextColoredUnformatted(thColor, thLabel);
            ImGui.PopFont();
            ImGui.EndGroup();

            ImGui.SameLine(cardW - 64f);
            ImGui.PushFont(_theme.FontMono, 12.5f);
            TextColoredUnformatted(ThemeManager.TextSecondary, $"{hw.ThrottlingEventCount} ev.");
            ImGui.PopFont();
            EndMetricCard();

            // 3. FPS Card
            BeginMetricCard("##FpsCard", cardW, 56f);
            ImGui.PushFont(_theme.FontBold, 13.5f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "FPS");
            ImGui.PopFont();
            ImGui.SameLine(cardW - 210f);
            ImGui.PushFont(_theme.FontMono, 16f);
            TextColoredUnformatted(ThemeManager.AccentCyan, $"{fps.CurrentFps,4:0}");
            ImGui.PopFont();
            ImGui.SameLine(0f, 8f);
            ImGui.PushFont(_theme.FontMono, 13f);
            TextColoredUnformatted(ThemeManager.TextSecondary, $"1% {fps.OnePercentLowFps,3:0}");
            ImGui.SameLine(0f, 8f);
            TextColoredUnformatted(ThemeManager.TextMuted, $"{fps.CurrentFrametimeMs,5:0.0}ms");

            TextColoredUnformatted(ThemeManager.TextMuted,
                $"Mín {fps.MinFps:0}    Méd {fps.AverageFps:0}    Máx {fps.MaxFps:0}");
            ImGui.PopFont();
            EndMetricCard();

            // 4. CPU Card
            BeginMetricCard("##CpuCard", cardW, 64f);
            ImGui.PushFont(_theme.FontBold, 13.5f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "CPU");
            ImGui.PopFont();
            ImGui.SameLine(cardW - 186f);
            ImGui.PushFont(_theme.FontMono, 13.5f);
            TextColoredUnformatted(ThemeManager.AccentCyan, hw.CpuLoadPercent.HasValue ? $"{hw.CpuLoadPercent.Value,3:0}%" : "N/D ");
            ImGui.SameLine(0f, 8f);
            TextColoredUnformatted(ThemeManager.StatusAmber, hw.CpuTempC.HasValue ? $"{hw.CpuTempC.Value,3:0}°C" : " N/D");
            ImGui.SameLine(0f, 8f);
            TextColoredUnformatted(ThemeManager.TextMuted, hw.CpuPowerWatts.HasValue ? $"{hw.CpuPowerWatts.Value,3:0}W" : " N/D");
            ImGui.PopFont();

            DrawThinBar((hw.CpuLoadPercent ?? 0f) / 100f, ThemeManager.AccentBlue);
            ImGui.PushFont(_theme.FontMono, 12f);
            string cpuClock = hw.CpuClockMhz.HasValue ? $"{hw.CpuClockMhz.Value:0} MHz" : "Clock N/D";
            string cpuMinMax = (hw.CpuTempMinC.HasValue && hw.CpuTempMaxC.HasValue)
                ? $"Mín {hw.CpuTempMinC:0}°  Máx {hw.CpuTempMaxC:0}°"
                : "Temp N/D (PawnIO)";
            TextColoredUnformatted(ThemeManager.TextMuted, $"{cpuClock}  |  {cpuMinMax}");
            ImGui.PopFont();
            EndMetricCard();

            // 5. GPU Card
            BeginMetricCard("##GpuCard", cardW, 64f);
            ImGui.PushFont(_theme.FontBold, 13.5f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "GPU");
            ImGui.PopFont();
            ImGui.SameLine(cardW - 186f);
            ImGui.PushFont(_theme.FontMono, 13.5f);
            TextColoredUnformatted(ThemeManager.StatusGreen, hw.GpuLoadPercent.HasValue ? $"{hw.GpuLoadPercent.Value,3:0}%" : "N/D ");
            ImGui.SameLine(0f, 8f);
            TextColoredUnformatted(ThemeManager.StatusOrange, hw.GpuTempC.HasValue ? $"{hw.GpuTempC.Value,3:0}°C" : " N/D");
            ImGui.SameLine(0f, 8f);
            TextColoredUnformatted(ThemeManager.TextMuted, hw.GpuPowerWatts.HasValue ? $"{hw.GpuPowerWatts.Value,3:0}W" : " N/D");
            ImGui.PopFont();

            DrawThinBar((hw.GpuLoadPercent ?? 0f) / 100f, ThemeManager.StatusGreen);
            ImGui.PushFont(_theme.FontMono, 12f);
            string gpuClock = hw.GpuCoreClockMhz.HasValue
                ? (hw.GpuMemoryClockMhz.HasValue ? $"{hw.GpuCoreClockMhz:0}/{hw.GpuMemoryClockMhz:0} MHz" : $"{hw.GpuCoreClockMhz:0} MHz")
                : "Clock N/D";
            string hotSpot = hw.GpuHotSpotTempC.HasValue ? $"HotSpot {hw.GpuHotSpotTempC:0}°" : "HotSpot N/D";
            TextColoredUnformatted(ThemeManager.TextMuted, $"{gpuClock}  |  {hotSpot}");
            ImGui.PopFont();
            EndMetricCard();

            // 6. VRAM & RAM Dual Cards
            float halfW = (cardW - 6f) * 0.5f;

            // VRAM
            BeginMetricCard("##VramCard", halfW, 58f);
            float vramRatio = (hw.VramUsedBytes.HasValue && hw.VramTotalBytes is > 0)
                ? (float)Math.Clamp((double)hw.VramUsedBytes.Value / hw.VramTotalBytes.Value, 0.0, 1.0)
                : 0f;
            ImGui.PushFont(_theme.FontBold, 13f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "VRAM");
            ImGui.PopFont();
            ImGui.SameLine(halfW - 48f);
            ImGui.PushFont(_theme.FontMono, 13f);
            TextColoredUnformatted(ThemeManager.AccentPurple, hw.VramTotalBytes is > 0 ? $"{vramRatio * 100f,3:0}%" : " N/D");
            ImGui.PopFont();
            DrawThinBar(vramRatio, ThemeManager.AccentPurple);
            ImGui.PushFont(_theme.FontMono, 11.5f);
            string vramLabel = (hw.VramUsedBytes.HasValue && hw.VramTotalBytes is > 0)
                ? $"{FormatGb(hw.VramUsedBytes.Value)} / {FormatGb(hw.VramTotalBytes.Value)}"
                : "N/D";
            TextColoredUnformatted(ThemeManager.TextMuted, vramLabel);
            ImGui.PopFont();
            EndMetricCard();

            ImGui.SameLine(0f, 6f);

            // RAM
            BeginMetricCard("##RamCard", halfW, 58f);
            float ramRatio = hw.RamTotalBytes > 0
                ? (float)Math.Clamp((double)hw.RamUsedBytes / hw.RamTotalBytes, 0.0, 1.0)
                : 0f;
            ImGui.PushFont(_theme.FontBold, 13f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "RAM");
            ImGui.PopFont();
            ImGui.SameLine(halfW - 48f);
            ImGui.PushFont(_theme.FontMono, 13f);
            TextColoredUnformatted(ThemeManager.AccentCyan, hw.RamTotalBytes > 0 ? $"{ramRatio * 100f,3:0}%" : " N/D");
            ImGui.PopFont();
            DrawThinBar(ramRatio, ThemeManager.AccentCyan);
            ImGui.PushFont(_theme.FontMono, 11.5f);
            string ramLabel = hw.RamTotalBytes > 0
                ? $"{FormatGb(hw.RamUsedBytes)} / {FormatGb(hw.RamTotalBytes)}"
                : "N/D";
            TextColoredUnformatted(ThemeManager.TextMuted, ramLabel);
            ImGui.PopFont();
            EndMetricCard();

            // 7. Real-Time ImPlot History Card (clean inline legend, no overlapping floating box)
            float remainingH = Math.Max(110f, ImGui.GetContentRegionAvail().Y);
            BeginMetricCard("##PlotCard", cardW, remainingH);
            ImGui.PushFont(_theme.FontRegular, 12f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "Histórico (60s)");
            ImGui.SameLine(cardW - 154f);
            TextColoredUnformatted(ThemeManager.AccentBlue, "CPU°");
            ImGui.SameLine(0f, 6f);
            TextColoredUnformatted(ThemeManager.StatusOrange, "GPU°");
            ImGui.SameLine(0f, 6f);
            TextColoredUnformatted(ThemeManager.AccentCyan, "FPS");
            ImGui.PopFont();

            float footerLineH = 18f;
            float plotHeight = Math.Max(64f, ImGui.GetContentRegionAvail().Y - footerLineH);
            ImPlotFlags plotFlags =
                ImPlotFlags.NoTitle |
                ImPlotFlags.NoLegend |
                ImPlotFlags.NoMenus |
                ImPlotFlags.NoBoxSelect |
                ImPlotFlags.NoMouseText |
                ImPlotFlags.NoInputs;

            if (ImPlot.BeginPlot("##TelemetryPlot", new Vector2(-1f, plotHeight), plotFlags))
            {
                ImPlotAxisFlags xFlags = ImPlotAxisFlags.NoLabel | ImPlotAxisFlags.NoTickLabels | ImPlotAxisFlags.NoHighlight;
                ImPlotAxisFlags yFlags = ImPlotAxisFlags.NoLabel | ImPlotAxisFlags.NoHighlight | ImPlotAxisFlags.AutoFit;

                ImPlot.SetupAxes(string.Empty, string.Empty, xFlags, yFlags);
                ImPlot.SetupAxisLimits(ImAxis.X1, 0, history.Capacity - 1, ImPlotCond.Always);
                ImPlot.SetupAxisLimitsConstraints(ImAxis.Y1, 0, 2000);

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
                            ImPlot.PlotLine("CPU", pX, pCpu, history.Count);
                            ImPlot.PopStyleColor();
                        }

                        if (hw.GpuTempC.HasValue)
                        {
                            ImPlot.PushStyleColor(ImPlotCol.Line, ThemeManager.StatusOrange);
                            ImPlot.PlotLine("GPU", pX, pGpu, history.Count);
                            ImPlot.PopStyleColor();
                        }
                    }
                }

                ImPlot.EndPlot();
            }

            // Bottom line of chart card: Fan RPM + Live RAM Integrity readout when active
            ImGui.PushFont(_theme.FontMono, 11.5f);
            string fanText = hw.FanRpm.HasValue ? $"Fan: {hw.FanRpm.Value} RPM" : "Fan: N/D";
            TextColoredUnformatted(ThemeManager.TextMuted, fanText);

            if (auxStatus.RamTestActive)
            {
                string ramStat = auxStatus.RamIntegrityErrors == 0
                    ? $"RAM OK {auxStatus.RamAllocatedMb}MB ({auxStatus.RamPassesCompleted}p)"
                    : $"ERRO RAM: {auxStatus.RamIntegrityErrors}!";
                Vector4 ramCol = auxStatus.RamIntegrityErrors == 0 ? ThemeManager.StatusGreen : ThemeManager.StatusRed;
                float textW = ImGui.CalcTextSize(ramStat).X;
                ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 6f, cardW - textW - 14f));
                TextColoredUnformatted(ramCol, ramStat);
            }
            ImGui.PopFont();
            EndMetricCard();
        }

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
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 6f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 0f));

        if (ImGui.BeginChild("##FooterBar", new Vector2(width, FooterHeight), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 pMin = ImGui.GetWindowPos();
            Vector2 pMax = pMin + ImGui.GetWindowSize();
            dl.AddLine(new Vector2(pMin.X, pMin.Y), new Vector2(pMax.X, pMin.Y), ThemeManager.HexU32(0x222A35));

            // Compute right & center widths first so left hardware string never overlaps them
            string clockText = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
            ImGui.PushFont(_theme.FontMono, 13f);
            float clockW = ImGui.CalcTextSize(clockText).X;
            ImGui.PopFont();

            string powerText = FormatPowerBadge(hw.Battery);
            string envText = identity.OsDisplayName;
            string? warnText = isWarpFallback
                ? "WARP (Software)"
                : (!identity.IsWinPe && !identity.IsElevated ? "Sem Admin" : null);

            float badgesW = ImGui.CalcTextSize(powerText).X + ImGui.CalcTextSize(envText).X + 42f;
            if (warnText is not null)
            {
                badgesW += ImGui.CalcTextSize(warnText).X + 24f;
            }

            float badgesStartX = Math.Max(width * 0.52f, width - clockW - badgesW - 22f);

            // Left: Automatic machine identification (clipped safely before badgesStartX)
            string totalRam = identity.TotalRamBytes > 0 ? FormatGb(identity.TotalRamBytes) : "RAM N/D";
            string hwText = $"{identity.MachineModel}  •  {identity.CpuName}  •  {totalRam}  •  {activeAdapter.Name}";
            ImGui.PushClipRect(pMin, new Vector2(pMin.X + badgesStartX - 10f, pMax.Y), true);
            TextColoredUnformatted(ThemeManager.TextPrimary, hwText);
            ImGui.PopClipRect();

            // Center badges
            ImGui.SameLine();
            ImGui.SetCursorPosX(badgesStartX);

            Vector4 powerColor = hw.Battery.IsAcOnline ? ThemeManager.StatusGreen : ThemeManager.StatusAmber;
            TextColoredUnformatted(powerColor, powerText);
            ImGui.SameLine();
            TextColoredUnformatted(ThemeManager.TextMuted, "|");
            ImGui.SameLine();
            TextColoredUnformatted(ThemeManager.TextSecondary, envText);

            if (warnText is not null)
            {
                ImGui.SameLine();
                TextColoredUnformatted(ThemeManager.TextMuted, "|");
                ImGui.SameLine();
                TextColoredUnformatted(ThemeManager.StatusAmber, warnText);
            }

            // Right: Real system date/time
            ImGui.SameLine();
            ImGui.SetCursorPosX(width - clockW - 12f);
            ImGui.PushFont(_theme.FontMono, 13f);
            TextColoredUnformatted(ThemeManager.TextPrimary, clockText);
            ImGui.PopFont();
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private static void TextColoredUnformatted(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    private void DrawRightAlignedPill(float rightEdgeLocalX, string text, Vector4 color)
    {
        ImGui.PushFont(_theme.FontBold, 11.5f);
        Vector2 sz = ImGui.CalcTextSize(text);
        float pillW = sz.X + 12f;
        float pillH = sz.Y + 4f;
        ImGui.SameLine(rightEdgeLocalX - pillW);
        Vector2 p0 = ImGui.GetCursorScreenPos() - new Vector2(0f, 1f);
        Vector2 p1 = p0 + new Vector2(pillW, pillH);
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(p0, p1, ImGui.ColorConvertFloat4ToU32(new Vector4(color.X, color.Y, color.Z, 0.16f)), 5f);
        dl.AddRect(p0, p1, ImGui.ColorConvertFloat4ToU32(new Vector4(color.X, color.Y, color.Z, 0.45f)), 5f);
        dl.AddText(p0 + new Vector2(6f, 2f), ImGui.ColorConvertFloat4ToU32(color), text);
        ImGui.Dummy(new Vector2(pillW, pillH));
        ImGui.PopFont();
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
