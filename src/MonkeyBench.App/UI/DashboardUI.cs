using System.Numerics;
using Hexa.NET.ImGui;
using MonkeyBench.Core.Models;
using MonkeyBench.Core.Services;

namespace MonkeyBench.App.UI;

public sealed unsafe class DashboardUI
{
    private const float TopBarZoneHeight = 48f;
    private const float FooterHeight = 30f;
    private const float SidebarWidthNormal = 310f;
    private const float SidebarWidthCompact = 278f;

    private readonly ThemeManager _theme;
    private Vector2 _settingsAnchorPos;

    public int LastViewportWidth { get; private set; } = 800;
    public int LastViewportHeight { get; private set; } = 600;

    public event Action<TestMode>? ModeSelected;
    public event Action<int>? GpuSelected;
    public event Action? StartRequested;
    public event Action? PauseRequested;
    public event Action? StopRequested;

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
            float sidebarWidth = windowWidth < 920 ? SidebarWidthCompact : SidebarWidthNormal;

            RenderTopBar(windowWidth, TopBarZoneHeight, settings, timer, adapters, activeAdapter);

            float middleHeight = Math.Max(200f, windowHeight - TopBarZoneHeight - FooterHeight);
            float viewportWidth = Math.Max(240f, windowWidth - sidebarWidth);

            RenderLeftSidebar(sidebarWidth, middleHeight, settings, timer, frameMetrics, hw, auxStatus);
            ImGui.SameLine(0f, 0f);
            RenderViewportZone(viewportWidth, middleHeight, timer.State, viewportSrvPtr, subtleViewportTag);

            RenderFooter(windowWidth, identity, activeAdapter, isWarpFallback, hw);
        }

        ImGui.End();
        ImGui.PopStyleVar(2);
    }

    private void RenderTopBar(
        float width,
        float height,
        AppSettings settings,
        SessionTimer timer,
        IReadOnlyList<GpuAdapterInfo> adapters,
        GpuAdapterInfo activeAdapter)
    {
        const float outerMargin = 3f;
        const float controlH = 28f;
        float cardW = Math.Max(200f, width - outerMargin * 2f);
        float cardH = Math.Max(36f, height - outerMargin * 2f);
        float innerPadY = MathF.Max(2f, (cardH - controlH) * 0.5f);

        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.BgWindow);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);

        if (ImGui.BeginChild("##TopBarZone", new Vector2(width, height), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            // Exact 3px outer margin on all four edges (left, right, top, bottom)
            ImGui.SetCursorPos(new Vector2(outerMargin, outerMargin));

            // Floating rounded card slightly lighter than the general window background
            ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.Hex(0x1B2230));
            ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.Hex(0x2B3648));
            ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 8f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, innerPadY));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 0f));
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10f, 6.5f));

            if (ImGui.BeginChild("##TopBarCard", new Vector2(cardW, cardH), ImGuiChildFlags.Borders,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            {
                // Standardized font across both combo boxes and their dropdown lists
                ImGui.PushFont(_theme.FontRegular, 13.5f);

                // Compute exact content widths so combo dropdowns show all options comfortably
                const float itemH = 26f;
                const float itemGapY = 6f;
                const float scrollbarSpace = 18f;

                float maxModeTextW = MathF.Max(
                    ImGui.CalcTextSize(FormatModeLabel(TestMode.Stability)).X,
                    MathF.Max(
                        ImGui.CalcTextSize(FormatModeLabel(TestMode.Performance)).X,
                        ImGui.CalcTextSize(FormatModeLabel(TestMode.Gaming)).X));
                float modeComboW = MathF.Max(160f, maxModeTextW + 52f);
                float modeListW = MathF.Max(modeComboW - 12f, maxModeTextW + scrollbarSpace + 18f);
                float modeListH = 3 * itemH + 2 * itemGapY + 4f;

                // Left: Mode Combo Box (ESTABILIDADE / DESEMPENHO / GAMING) — only changeable when Stopped
                bool canSwitchMode = timer.State == SessionRunState.Stopped;
                ImGui.BeginDisabled(!canSwitchMode);
                ImGui.SetNextItemWidth(modeComboW);
                ImGui.SetNextWindowSizeConstraints(
                    new Vector2(modeListW + 16f, 0f),
                    new Vector2(MathF.Max(modeListW + 24f, 260f), 260f));
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f, 8f));
                ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, itemGapY));
                if (ImGui.BeginCombo("##ModeCombo", FormatModeLabel(settings.ActiveMode), ImGuiComboFlags.None))
                {
                    ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
                    if (ImGui.BeginChild("##ModeComboScroll", new Vector2(modeListW, modeListH), ImGuiChildFlags.None,
                        ImGuiWindowFlags.AlwaysVerticalScrollbar))
                    {
                        RenderModeComboItem(TestMode.Stability, settings.ActiveMode, itemH);
                        RenderModeComboItem(TestMode.Performance, settings.ActiveMode, itemH);
                        RenderModeComboItem(TestMode.Gaming, settings.ActiveMode, itemH);
                    }
                    ImGui.EndChild();
                    ImGui.PopStyleColor();
                    ImGui.EndCombo();
                }
                ImGui.PopStyleVar(2);
                ImGui.EndDisabled();
                if (!canSwitchMode && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    ImGui.SetTooltip("Pare o teste (Stop) para alternar o modo");
                }

                // Right: GPU Combo Box + Play/Pause toggle + Stop + Gear
                float maxGpuTextW = 0f;
                for (int i = 0; i < adapters.Count; i++)
                {
                    maxGpuTextW = MathF.Max(maxGpuTextW, ImGui.CalcTextSize(adapters[i].DisplayLabel).X);
                }

                const float btnSize = controlH;
                const float mediaGap = 5f;
                const float sectionGap = 8f;
                const float controlsW = btnSize + mediaGap + btnSize + sectionGap + btnSize;
                float availableForGpu = MathF.Max(170f, cardW - modeComboW - controlsW - 44f);
                float gpuComboW = Math.Clamp(maxGpuTextW + 46f, 200f, MathF.Min(280f, availableForGpu));
                float rightGroupW = gpuComboW + sectionGap + controlsW;

                float rightStartX = Math.Max(ImGui.GetCursorPosX() + 12f, cardW - rightGroupW - 10f);
                ImGui.SameLine();
                ImGui.SetCursorPosX(rightStartX);

                int visibleGpuRows = Math.Clamp(adapters.Count, 1, 6);
                float gpuListW = MathF.Max(gpuComboW - 12f, maxGpuTextW + scrollbarSpace + 18f);
                float gpuListH = visibleGpuRows * itemH + Math.Max(0, visibleGpuRows - 1) * itemGapY + 4f;

                ImGui.SetNextItemWidth(gpuComboW);
                ImGui.SetNextWindowSizeConstraints(
                    new Vector2(gpuListW + 16f, 0f),
                    new Vector2(MathF.Max(gpuListW + 24f, 360f), 260f));
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f, 8f));
                ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, itemGapY));
                if (ImGui.BeginCombo("##GpuCombo", activeAdapter.DisplayLabel, ImGuiComboFlags.None))
                {
                    ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
                    if (ImGui.BeginChild("##GpuComboScroll", new Vector2(gpuListW, gpuListH), ImGuiChildFlags.None,
                        ImGuiWindowFlags.AlwaysVerticalScrollbar))
                    {
                        for (int i = 0; i < adapters.Count; i++)
                        {
                            bool selected = adapters[i].Index == activeAdapter.Index;
                            if (ImGui.Selectable(adapters[i].DisplayLabel, selected, ImGuiSelectableFlags.None, new Vector2(0f, itemH)))
                            {
                                if (!selected)
                                {
                                    GpuSelected?.Invoke(adapters[i].Index);
                                }
                                ImGui.CloseCurrentPopup();
                            }

                            if (selected)
                            {
                                ImGui.SetItemDefaultFocus();
                            }
                        }
                    }
                    ImGui.EndChild();
                    ImGui.PopStyleColor();
                    ImGui.EndCombo();
                }
                ImGui.PopStyleVar(2);

                ImGui.PopFont();

                // Play / Pause toggle button (square icon button)
                ImGui.SameLine(0f, sectionGap);
                bool isRunning = timer.State == SessionRunState.Running;
                bool isPaused = timer.State == SessionRunState.Paused;
                if (isRunning)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, ThemeManager.AccentBlue);
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThemeManager.AccentBlueHover);
                    ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.AccentCyan);
                }
                else if (isPaused)
                {
                    ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.StatusAmber);
                }

                if (ImGui.Button("##PlayPauseBtn", new Vector2(btnSize, btnSize)))
                {
                    if (isRunning)
                    {
                        PauseRequested?.Invoke();
                    }
                    else
                    {
                        StartRequested?.Invoke();
                    }
                }

                bool ppHovered = ImGui.IsItemHovered();
                Vector2 ppCenter = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) * 0.5f;
                ImDrawListPtr cardDl = ImGui.GetWindowDrawList();
                if (isRunning)
                {
                    DrawPauseIcon(cardDl, ppCenter, ThemeManager.TextPrimary);
                }
                else
                {
                    Vector4 playCol = ppHovered
                        ? ThemeManager.StatusGreen
                        : (isPaused ? ThemeManager.StatusAmber : ThemeManager.TextPrimary);
                    DrawPlayIcon(cardDl, ppCenter, playCol);
                }

                if (ppHovered)
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    ImGui.SetTooltip(isRunning ? "Pausar" : (isPaused ? "Retomar" : "Iniciar"));
                }

                if (isRunning)
                {
                    ImGui.PopStyleColor(3);
                }
                else if (isPaused)
                {
                    ImGui.PopStyleColor(1);
                }

                // Stop button (square icon button — stops and resets everything)
                ImGui.SameLine(0f, mediaGap);
                bool canStop = timer.State != SessionRunState.Stopped;
                if (ImGui.Button("##StopBtn", new Vector2(btnSize, btnSize)))
                {
                    StopRequested?.Invoke();
                }

                bool stopHovered = ImGui.IsItemHovered();
                Vector2 stopCenter = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) * 0.5f;
                Vector4 stopCol = stopHovered
                    ? ThemeManager.StatusRed
                    : (canStop ? ThemeManager.TextPrimary : ThemeManager.TextMuted);
                DrawStopIcon(cardDl, stopCenter, stopCol);
                if (stopHovered)
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    ImGui.SetTooltip("Parar e zerar");
                }

                // Gear button (Settings popover)
                ImGui.SameLine(0f, sectionGap);
                bool settingsOpen = ImGui.IsPopupOpen("##SettingsPopover");
                if (settingsOpen)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, ThemeManager.AccentBlue);
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThemeManager.AccentBlueHover);
                    ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.AccentCyan);
                }
                if (ImGui.Button("##SettingsGearBtn", new Vector2(btnSize, btnSize)))
                {
                    Vector2 btnMax = ImGui.GetItemRectMax();
                    _settingsAnchorPos = new Vector2(btnMax.X, btnMax.Y + 8f);
                    ImGui.OpenPopup("##SettingsPopover");
                }
                bool gearHovered = ImGui.IsItemHovered();
                Vector2 gearCenter = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) * 0.5f;
                DrawGearIcon(
                    cardDl,
                    gearCenter,
                    settingsOpen ? ThemeManager.TextPrimary : (gearHovered ? ThemeManager.AccentCyan : ThemeManager.TextSecondary),
                    settingsOpen ? ThemeManager.AccentBlue : ThemeManager.Hex(0x1B2230));
                if (gearHovered)
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    ImGui.SetTooltip("Ajustes gráficos");
                }
                if (settingsOpen)
                {
                    ImGui.PopStyleColor(3);
                }

                RenderSettingsPopover(settings, width);
            }

            ImGui.EndChild();
            ImGui.PopStyleVar(4);
            ImGui.PopStyleColor(2);
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private void RenderModeComboItem(TestMode mode, TestMode current, float itemHeight)
    {
        bool selected = mode == current;
        if (ImGui.Selectable(FormatModeLabel(mode), selected, ImGuiSelectableFlags.None, new Vector2(0f, itemHeight)))
        {
            if (!selected)
            {
                ModeSelected?.Invoke(mode);
            }
            ImGui.CloseCurrentPopup();
        }
        if (selected)
        {
            ImGui.SetItemDefaultFocus();
        }
    }

    private static string FormatModeLabel(TestMode mode) => mode switch
    {
        TestMode.Stability => "ESTABILIDADE",
        TestMode.Performance => "DESEMPENHO",
        TestMode.Gaming => "GAMING",
        _ => "ESTABILIDADE"
    };

    private static void DrawPlayIcon(ImDrawListPtr dl, Vector2 center, Vector4 color)
    {
        uint col = ImGui.ColorConvertFloat4ToU32(color);
        // Optically centered right-pointing triangle
        Vector2 p1 = new(center.X - 4.2f, center.Y - 6.0f);
        Vector2 p2 = new(center.X - 4.2f, center.Y + 6.0f);
        Vector2 p3 = new(center.X + 6.0f, center.Y);
        dl.AddTriangleFilled(p1, p2, p3, col);
    }

    private static void DrawPauseIcon(ImDrawListPtr dl, Vector2 center, Vector4 color)
    {
        uint col = ImGui.ColorConvertFloat4ToU32(color);
        const float barW = 3.2f;
        const float halfH = 5.6f;
        const float gapHalf = 1.9f;
        dl.AddRectFilled(
            new Vector2(center.X - gapHalf - barW, center.Y - halfH),
            new Vector2(center.X - gapHalf, center.Y + halfH),
            col,
            1.2f);
        dl.AddRectFilled(
            new Vector2(center.X + gapHalf, center.Y - halfH),
            new Vector2(center.X + gapHalf + barW, center.Y + halfH),
            col,
            1.2f);
    }

    private static void DrawStopIcon(ImDrawListPtr dl, Vector2 center, Vector4 color)
    {
        uint col = ImGui.ColorConvertFloat4ToU32(color);
        const float half = 5.0f;
        dl.AddRectFilled(
            new Vector2(center.X - half, center.Y - half),
            new Vector2(center.X + half, center.Y + half),
            col,
            1.6f);
    }

    private void RenderSettingsPopover(AppSettings settings, float windowWidth)
    {
        const float popoverW = 286f;
        const float pad = 10f;
        const float innerW = popoverW - pad * 2f;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(pad, pad));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 7f));
        ImGui.SetNextWindowSize(new Vector2(popoverW, 0f), ImGuiCond.Appearing);
        float popupX = Math.Clamp(_settingsAnchorPos.X - popoverW, 8f, Math.Max(8f, windowWidth - popoverW - 8f));
        ImGui.SetNextWindowPos(new Vector2(popupX, _settingsAnchorPos.Y), ImGuiCond.Appearing);

        if (ImGui.BeginPopup("##SettingsPopover"))
        {
            // Centered title: "Ajustes gráficos"
            const string title = "Ajustes gráficos";
            ImGui.PushFont(_theme.FontBold, 14.5f);
            float titleW = ImGui.CalcTextSize(title).X;
            ImGui.SetCursorPosX(pad + Math.Max(0f, (innerW - titleW) * 0.5f));
            TextColoredUnformatted(ThemeManager.TextPrimary, title);
            ImGui.PopFont();
            ImGui.Separator();

            // Card 1: Pill percentage (left) + bold white resolution readout (right) + free neon slider
            RenderResolutionCard(settings, innerW);

            // Row 2: Two compact full-card clickable cycle buttons side by side (Trava FPS | Qualidade)
            float halfW = (innerW - 8f) * 0.5f;
            const float cardH = 44f;

            string fpsVal = settings.FpsLimit switch
            {
                FpsLimitMode.Limit30 => "30 FPS",
                FpsLimitMode.Limit60 => "60 FPS",
                FpsLimitMode.VSync => "V-Sync",
                _ => "Livre"
            };
            Vector4 fpsCol = settings.FpsLimit == FpsLimitMode.Unlimited
                ? ThemeManager.StatusGreen
                : ThemeManager.AccentCyan;

            RenderCycleCard(
                "##CycleFpsCard",
                "Trava FPS",
                fpsVal,
                fpsCol,
                halfW,
                cardH,
                settings.CycleFpsLimit);

            ImGui.SameLine(0f, 8f);

            string qualityVal = settings.Density switch
            {
                RenderDensity.Low => "Baixa",
                RenderDensity.High => "Alta",
                _ => "Padrão"
            };
            Vector4 qualityCol = settings.Density switch
            {
                RenderDensity.Low => ThemeManager.TextPrimary,
                RenderDensity.High => ThemeManager.AccentPurple,
                _ => ThemeManager.AccentCyan
            };

            RenderCycleCard(
                "##CycleQualityCard",
                "Qualidade",
                qualityVal,
                qualityCol,
                halfW,
                cardH,
                settings.CycleDensity);

            if (settings.ActiveMode == TestMode.Gaming)
            {
                string subVal = settings.GamingSubcycle switch
                {
                    GamingSubcycleMode.Fps => "FPS",
                    GamingSubcycleMode.Horde => "Horda",
                    _ => "Auto"
                };
                RenderCycleCard(
                    "##CycleGamingSubCard",
                    "Subciclo Gaming",
                    subVal,
                    ThemeManager.AccentCyan,
                    innerW,
                    42f,
                    settings.CycleGamingSubcycle);
            }

            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
    }

    private void RenderResolutionCard(AppSettings settings, float cardW)
    {
        int rs = settings.RenderScalePercent;
        (int scaledW, int scaledH) = settings.ComputeScaledResolution(LastViewportWidth, LastViewportHeight);
        string approxTier = AppSettings.FormatApproximateResolutionTier(scaledW, scaledH);

        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.BgCard);
        ImGui.PushStyleColor(ImGuiCol.Border, ThemeManager.BorderSubtle);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(9f, 7f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0f, 5f));

        if (ImGui.BeginChild("##ResolutionCard", new Vector2(cardW, 56f), ImGuiChildFlags.Borders,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            float contentW = ImGui.GetContentRegionAvail().X;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 rowOrigin = ImGui.GetCursorScreenPos();

            const float rowH = 20f;
            string pctStr = $"{rs}%";
            string rightStr = $"{scaledW}×{scaledH} | {approxTier}";

            // Left: Non-clickable rounded-square badge with bold white text, neon-blue border, and 50% translucent fill
            ImGui.PushFont(_theme.FontBold, 12f);
            Vector2 pctSz = ImGui.CalcTextSize(pctStr);
            float pillW = MathF.Max(42f, pctSz.X + 12f);
            float pillH = rowH;
            Vector2 pillMin = rowOrigin;
            Vector2 pillMax = pillMin + new Vector2(pillW, pillH);

            const float badgeRounding = 4.5f;
            dl.AddRectFilled(pillMin, pillMax, ThemeManager.HexU32(0x1E40AFu, 0.50f), badgeRounding);
            dl.AddRect(pillMin, pillMax, ThemeManager.HexU32(0x38BDF8u), badgeRounding, ImDrawFlags.None, 1.25f);
            Vector2 pctPos = new(
                pillMin.X + (pillW - pctSz.X) * 0.5f,
                pillMin.Y + (pillH - pctSz.Y) * 0.5f);
            dl.AddText(pctPos, ThemeManager.HexU32(0xFFFFFFu), pctStr);

            // Right: Resolution + approximate scale tier in standardized bold white font
            Vector2 rightSz = ImGui.CalcTextSize(rightStr);
            Vector2 rightPos = new(
                rowOrigin.X + MathF.Max(pillW + 8f, contentW - rightSz.X),
                rowOrigin.Y + (rowH - rightSz.Y) * 0.5f);
            dl.AddText(rightPos, ThemeManager.HexU32(0xFFFFFFu), rightStr);
            ImGui.PopFont();

            ImGui.Dummy(new Vector2(contentW, rowH));

            RenderNeonResolutionSlider(settings, contentW);
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(2);
    }

    private static void RenderNeonResolutionSlider(AppSettings settings, float width)
    {
        const float sliderH = 18f;
        const float padX = 7f;

        Vector2 pos = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##RenderScaleNeonSlider", new Vector2(width, sliderH));

        bool hovered = ImGui.IsItemHovered();
        bool active = ImGui.IsItemActive();
        if (hovered || active)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        float trackLeft = pos.X + padX;
        float trackRight = pos.X + Math.Max(padX + 10f, width - padX);
        float trackLen = Math.Max(1f, trackRight - trackLeft);
        float centerY = pos.Y + sliderH * 0.5f;

        if (active)
        {
            float mouseX = ImGui.GetIO().MousePos.X;
            float t = Math.Clamp((mouseX - trackLeft) / trackLen, 0f, 1f);
            int freePercent = (int)MathF.Round(
                AppSettings.MinRenderScalePercent +
                t * (AppSettings.MaxRenderScalePercent - AppSettings.MinRenderScalePercent));
            settings.SetRenderScalePercent(freePercent);
        }

        float norm = (settings.RenderScalePercent - AppSettings.MinRenderScalePercent) /
                     (float)(AppSettings.MaxRenderScalePercent - AppSettings.MinRenderScalePercent);
        norm = Math.Clamp(norm, 0f, 1f);
        float knobX = trackLeft + norm * trackLen;

        ImDrawListPtr dl = ImGui.GetWindowDrawList();

        // Smooth thin dark track (free scale, no detent ticks)
        const float trackHalfH = 1.8f;
        dl.AddRectFilled(
            new Vector2(trackLeft, centerY - trackHalfH),
            new Vector2(trackRight, centerY + trackHalfH),
            ThemeManager.HexU32(0x233044u),
            2f);

        // Neon-blue filled portion with outer glow
        if (knobX > trackLeft + 1f)
        {
            dl.AddRectFilled(
                new Vector2(trackLeft, centerY - 4.2f),
                new Vector2(knobX, centerY + 4.2f),
                ThemeManager.HexU32(0x38BDF8u, 0.24f),
                4f);
            dl.AddRectFilled(
                new Vector2(trackLeft, centerY - trackHalfH),
                new Vector2(knobX, centerY + trackHalfH),
                ThemeManager.HexU32(0x38BDF8u),
                2f);
        }

        // Clean "||" handle (no text inside)
        const float handleHalfW = 5.5f;
        const float handleHalfH = 7f;
        Vector2 hMin = new(knobX - handleHalfW, centerY - handleHalfH);
        Vector2 hMax = new(knobX + handleHalfW, centerY + handleHalfH);

        if (hovered || active)
        {
            dl.AddRectFilled(hMin - new Vector2(2f, 2f), hMax + new Vector2(2f, 2f), ThemeManager.HexU32(0x38BDF8u, 0.24f), 5f);
        }

        dl.AddRectFilled(hMin, hMax, ThemeManager.HexU32(active ? 0x1A2C46u : 0x131D2Eu), 3.5f);
        dl.AddRect(hMin, hMax, ThemeManager.HexU32(hovered || active ? 0x7DD3FCu : 0x38BDF8u), 3.5f, ImDrawFlags.None, 1.25f);

        // Twin vertical grip bars "||"
        uint barCol = ThemeManager.HexU32(hovered || active ? 0xE6F7FFu : 0x7DD3FCu);
        dl.AddLine(new Vector2(knobX - 1.8f, centerY - 3.8f), new Vector2(knobX - 1.8f, centerY + 3.8f), barCol, 1.4f);
        dl.AddLine(new Vector2(knobX + 1.8f, centerY - 3.8f), new Vector2(knobX + 1.8f, centerY + 3.8f), barCol, 1.4f);
    }

    private void RenderCycleCard(
        string id,
        string title,
        string value,
        Vector4 valueColor,
        float width,
        float height,
        Action onClick)
    {
        Vector2 pos = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(id, new Vector2(width, height)))
        {
            onClick();
        }

        bool hovered = ImGui.IsItemHovered();
        bool active = ImGui.IsItemActive();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Vector2 max = pos + new Vector2(width, height);
        ImDrawListPtr dl = ImGui.GetWindowDrawList();

        uint bgCol = active
            ? ThemeManager.HexU32(0x1E2D45u)
            : (hovered ? ThemeManager.HexU32(0x1D2534u) : ImGui.ColorConvertFloat4ToU32(ThemeManager.BgCard));
        uint borderCol = (hovered || active)
            ? ThemeManager.HexU32(0x38BDF8u, 0.80f)
            : ImGui.ColorConvertFloat4ToU32(ThemeManager.BorderSubtle);

        dl.AddRectFilled(pos, max, bgCol, 7f);
        dl.AddRect(pos, max, borderCol, 7f, ImDrawFlags.None, 1f);

        // Standardized LiberationSans title (centered upper row)
        ImGui.PushFont(_theme.FontRegular, 11.5f);
        Vector2 titleSz = ImGui.CalcTextSize(title);
        Vector2 titlePos = new(
            pos.X + (width - titleSz.X) * 0.5f,
            pos.Y + height * 0.27f - titleSz.Y * 0.5f);
        dl.AddText(titlePos, ImGui.ColorConvertFloat4ToU32(ThemeManager.TextSecondary), title);
        ImGui.PopFont();

        // Standardized LiberationSans bold colored value (centered lower row)
        ImGui.PushFont(_theme.FontBold, 14f);
        Vector2 valSz = ImGui.CalcTextSize(value);
        Vector2 valPos = new(
            pos.X + (width - valSz.X) * 0.5f,
            pos.Y + height * 0.70f - valSz.Y * 0.5f);
        dl.AddText(valPos, ImGui.ColorConvertFloat4ToU32(valueColor), value);
        ImGui.PopFont();
    }

    private void RenderSidebarWorkloadCard(
        string id,
        string title,
        string value,
        Vector4 valueColor,
        Vector4? activeBorderColor,
        float width,
        float height,
        bool enabled,
        Action onClick)
    {
        Vector2 pos = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(id, new Vector2(width, height)) && enabled)
        {
            onClick();
        }

        bool hovered = enabled && ImGui.IsItemHovered();
        bool active = enabled && ImGui.IsItemActive();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Vector2 max = pos + new Vector2(width, height);
        ImDrawListPtr dl = ImGui.GetWindowDrawList();

        uint bgCol = !enabled
            ? ThemeManager.HexU32(0x131822u)
            : (active
                ? ThemeManager.HexU32(0x1E2D45u)
                : (hovered ? ThemeManager.HexU32(0x1F2838u) : ThemeManager.HexU32(0x1B2230u)));

        uint borderCol;
        if (!enabled)
        {
            borderCol = ThemeManager.HexU32(0x1F2735u);
        }
        else if (activeBorderColor.HasValue)
        {
            Vector4 bc = activeBorderColor.Value;
            borderCol = ImGui.ColorConvertFloat4ToU32(new Vector4(bc.X, bc.Y, bc.Z, hovered ? 0.95f : 0.65f));
        }
        else
        {
            borderCol = hovered
                ? ThemeManager.HexU32(0x38BDF8u, 0.78f)
                : ImGui.ColorConvertFloat4ToU32(ThemeManager.BorderSubtle);
        }

        dl.AddRectFilled(pos, max, bgCol, 6f);
        dl.AddRect(pos, max, borderCol, 6f, ImDrawFlags.None, 1f);

        ImGui.PushFont(_theme.FontRegular, 11.5f);
        Vector2 titleSz = ImGui.CalcTextSize(title);
        Vector2 titlePos = new(
            pos.X + (width - titleSz.X) * 0.5f,
            pos.Y + height * 0.28f - titleSz.Y * 0.5f);
        dl.AddText(titlePos, ImGui.ColorConvertFloat4ToU32(enabled ? ThemeManager.TextSecondary : ThemeManager.TextMuted), title);
        ImGui.PopFont();

        ImGui.PushFont(_theme.FontBold, 13.5f);
        Vector2 valSz = ImGui.CalcTextSize(value);
        Vector2 valPos = new(
            pos.X + (width - valSz.X) * 0.5f,
            pos.Y + height * 0.70f - valSz.Y * 0.5f);
        dl.AddText(valPos, ImGui.ColorConvertFloat4ToU32(valueColor), value);
        ImGui.PopFont();
    }

    private static void DrawGearIcon(ImDrawListPtr dl, Vector2 center, Vector4 color, Vector4 holeColor)
    {
        uint col = ImGui.ColorConvertFloat4ToU32(color);
        uint hole = ImGui.ColorConvertFloat4ToU32(holeColor);

        const int teeth = 8;
        const float innerR = 5.4f;
        const float outerR = 8.4f;

        for (int i = 0; i < teeth; i++)
        {
            float angle = (i * MathF.PI * 2f) / teeth;
            float cos = MathF.Cos(angle);
            float sin = MathF.Sin(angle);
            Vector2 p0 = new(center.X + cos * innerR, center.Y + sin * innerR);
            Vector2 p1 = new(center.X + cos * outerR, center.Y + sin * outerR);
            dl.AddLine(p0, p1, col, 2.4f);
        }

        dl.AddCircleFilled(center, 5.7f, col, 24);
        dl.AddCircleFilled(center, 2.7f, hole, 18);
    }

    private void RenderLeftSidebar(
        float width,
        float height,
        AppSettings settings,
        SessionTimer timer,
        FrameMetricsSnapshot fps,
        HardwareSnapshot hw,
        AuxiliaryWorkloadStatus auxStatus)
    {
        bool compactV = height < 525f;
        float pad = compactV ? 6f : 8f;
        float gap = compactV ? 4f : 6f;

        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.BgSidebar);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(pad, pad));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, gap));

        if (ImGui.BeginChild("##Sidebar", new Vector2(width, height), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            float cardW = width - pad * 2f;

            // 1. Timer Card (Large tabular monospace clock + tinted status pill)
            BeginMetricCard("##TimerCard", cardW, compactV ? 54f : 66f, compactPadding: compactV);
            ImGui.PushFont(_theme.FontRegular, compactV ? 11.5f : 12f);
            TextColoredUnformatted(ThemeManager.TextMuted, "CRONÔMETRO");
            ImGui.PopFont();

            (string badgeText, Vector4 badgeColor) = timer.State switch
            {
                SessionRunState.Running => ("ATIVO", ThemeManager.StatusGreen),
                SessionRunState.Paused => ("PAUSADO", ThemeManager.StatusAmber),
                _ => ("PARADO", ThemeManager.TextMuted)
            };
            DrawRightAlignedPill(cardW - 8f, badgeText, badgeColor);

            ImGui.PushFont(_theme.FontTimerLarge, compactV ? 22f : 28f);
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
            BeginMetricCard("##ThrottleCard", cardW, compactV ? 42f : 48f, thBorder, compactPadding: compactV);
            ImDrawListPtr tdl = ImGui.GetWindowDrawList();
            Vector2 dotPos = ImGui.GetCursorScreenPos() + new Vector2(5f, compactV ? 13f : 16f);
            tdl.AddCircleFilled(dotPos, 5f, ImGui.ColorConvertFloat4ToU32(thColor));
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 16f);
            ImGui.BeginGroup();
            ImGui.PushFont(_theme.FontRegular, compactV ? 11.5f : 12f);
            TextColoredUnformatted(ThemeManager.TextMuted, "Thermal Throttling");
            ImGui.PopFont();
            ImGui.PushFont(_theme.FontBold, compactV ? 12.5f : 13.5f);
            TextColoredUnformatted(thColor, thLabel);
            ImGui.PopFont();
            ImGui.EndGroup();

            ImGui.SameLine(cardW - 58f);
            ImGui.PushFont(_theme.FontMono, 12f);
            TextColoredUnformatted(ThemeManager.TextSecondary, $"{hw.ThrottlingEventCount} ev.");
            ImGui.PopFont();
            EndMetricCard();

            // 3. FPS Card
            BeginMetricCard("##FpsCard", cardW, compactV ? 48f : 56f, compactPadding: compactV);
            ImGui.PushFont(_theme.FontBold, compactV ? 12.5f : 13.5f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "FPS");
            ImGui.PopFont();
            ImGui.SameLine(cardW - 204f);
            ImGui.PushFont(_theme.FontMono, compactV ? 14.5f : 16f);
            TextColoredUnformatted(ThemeManager.AccentCyan, $"{fps.CurrentFps,4:0}");
            ImGui.PopFont();
            ImGui.SameLine(0f, 7f);
            ImGui.PushFont(_theme.FontMono, compactV ? 12f : 13f);
            TextColoredUnformatted(ThemeManager.TextSecondary, $"1% {fps.OnePercentLowFps,3:0}");
            ImGui.SameLine(0f, 7f);
            TextColoredUnformatted(ThemeManager.TextMuted, $"{fps.CurrentFrametimeMs,5:0.0}ms");

            TextColoredUnformatted(ThemeManager.TextMuted,
                $"Mín {fps.MinFps:0}   Méd {fps.AverageFps:0}   Máx {fps.MaxFps:0}");
            ImGui.PopFont();
            EndMetricCard();

            // 4. CPU Card
            BeginMetricCard("##CpuCard", cardW, compactV ? 54f : 64f, compactPadding: compactV);
            ImGui.PushFont(_theme.FontBold, compactV ? 12.5f : 13.5f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "CPU");
            ImGui.PopFont();
            ImGui.SameLine(cardW - 182f);
            ImGui.PushFont(_theme.FontMono, compactV ? 12.5f : 13.5f);
            TextColoredUnformatted(ThemeManager.AccentCyan, hw.CpuLoadPercent.HasValue ? $"{hw.CpuLoadPercent.Value,3:0}%" : "N/D ");
            ImGui.SameLine(0f, 7f);
            TextColoredUnformatted(ThemeManager.StatusAmber, hw.CpuTempC.HasValue ? $"{hw.CpuTempC.Value,3:0}°C" : " N/D");
            ImGui.SameLine(0f, 7f);
            TextColoredUnformatted(ThemeManager.TextMuted, hw.CpuPowerWatts.HasValue ? $"{hw.CpuPowerWatts.Value,3:0}W" : " N/D");
            ImGui.PopFont();

            DrawThinBar((hw.CpuLoadPercent ?? 0f) / 100f, ThemeManager.AccentBlue);
            ImGui.PushFont(_theme.FontMono, compactV ? 11f : 12f);
            string cpuClock = hw.CpuClockMhz.HasValue ? $"{hw.CpuClockMhz.Value:0} MHz" : "Clock N/D";
            string cpuMinMax = (hw.CpuTempMinC.HasValue && hw.CpuTempMaxC.HasValue)
                ? $"Mín {hw.CpuTempMinC:0}° Máx {hw.CpuTempMaxC:0}°"
                : "Temp N/D (PawnIO)";
            TextColoredUnformatted(ThemeManager.TextMuted, $"{cpuClock} | {cpuMinMax}");
            ImGui.PopFont();
            EndMetricCard();

            // 5. GPU Card
            BeginMetricCard("##GpuCard", cardW, compactV ? 54f : 64f, compactPadding: compactV);
            ImGui.PushFont(_theme.FontBold, compactV ? 12.5f : 13.5f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "GPU");
            ImGui.PopFont();
            ImGui.SameLine(cardW - 182f);
            ImGui.PushFont(_theme.FontMono, compactV ? 12.5f : 13.5f);
            TextColoredUnformatted(ThemeManager.StatusGreen, hw.GpuLoadPercent.HasValue ? $"{hw.GpuLoadPercent.Value,3:0}%" : "N/D ");
            ImGui.SameLine(0f, 7f);
            TextColoredUnformatted(ThemeManager.StatusOrange, hw.GpuTempC.HasValue ? $"{hw.GpuTempC.Value,3:0}°C" : " N/D");
            ImGui.SameLine(0f, 7f);
            TextColoredUnformatted(ThemeManager.TextMuted, hw.GpuPowerWatts.HasValue ? $"{hw.GpuPowerWatts.Value,3:0}W" : " N/D");
            ImGui.PopFont();

            DrawThinBar((hw.GpuLoadPercent ?? 0f) / 100f, ThemeManager.StatusGreen);
            ImGui.PushFont(_theme.FontMono, compactV ? 11f : 12f);
            string gpuClock = hw.GpuCoreClockMhz.HasValue
                ? (hw.GpuMemoryClockMhz.HasValue ? $"{hw.GpuCoreClockMhz:0}/{hw.GpuMemoryClockMhz:0} MHz" : $"{hw.GpuCoreClockMhz:0} MHz")
                : "Clock N/D";
            string hotSpot = hw.GpuHotSpotTempC.HasValue ? $"HotSpot {hw.GpuHotSpotTempC:0}°" : "HotSpot N/D";
            TextColoredUnformatted(ThemeManager.TextMuted, $"{gpuClock} | {hotSpot}");
            ImGui.PopFont();
            EndMetricCard();

            // 6. VRAM & RAM Dual Cards
            float halfW = (cardW - 6f) * 0.5f;

            // VRAM
            BeginMetricCard("##VramCard", halfW, compactV ? 50f : 58f, compactPadding: compactV);
            float vramRatio = (hw.VramUsedBytes.HasValue && hw.VramTotalBytes is > 0)
                ? (float)Math.Clamp((double)hw.VramUsedBytes.Value / hw.VramTotalBytes.Value, 0.0, 1.0)
                : 0f;
            ImGui.PushFont(_theme.FontBold, compactV ? 12f : 13f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "VRAM");
            ImGui.PopFont();
            ImGui.SameLine(halfW - 44f);
            ImGui.PushFont(_theme.FontMono, compactV ? 12f : 13f);
            TextColoredUnformatted(ThemeManager.AccentPurple, hw.VramTotalBytes is > 0 ? $"{vramRatio * 100f,3:0}%" : " N/D");
            ImGui.PopFont();
            DrawThinBar(vramRatio, ThemeManager.AccentPurple);
            ImGui.PushFont(_theme.FontMono, compactV ? 10.5f : 11.5f);
            string vramLabel = (hw.VramUsedBytes.HasValue && hw.VramTotalBytes is > 0)
                ? $"{FormatGb(hw.VramUsedBytes.Value)} / {FormatGb(hw.VramTotalBytes.Value)}"
                : "N/D";
            TextColoredUnformatted(ThemeManager.TextMuted, vramLabel);
            ImGui.PopFont();
            EndMetricCard();

            ImGui.SameLine(0f, 6f);

            // RAM
            BeginMetricCard("##RamCard", halfW, compactV ? 50f : 58f, compactPadding: compactV);
            float ramRatio = hw.RamTotalBytes > 0
                ? (float)Math.Clamp((double)hw.RamUsedBytes / hw.RamTotalBytes, 0.0, 1.0)
                : 0f;
            ImGui.PushFont(_theme.FontBold, compactV ? 12f : 13f);
            TextColoredUnformatted(ThemeManager.TextSecondary, "RAM");
            ImGui.PopFont();
            ImGui.SameLine(halfW - 44f);
            ImGui.PushFont(_theme.FontMono, compactV ? 12f : 13f);
            TextColoredUnformatted(ThemeManager.AccentCyan, hw.RamTotalBytes > 0 ? $"{ramRatio * 100f,3:0}%" : " N/D");
            ImGui.PopFont();
            DrawThinBar(ramRatio, ThemeManager.AccentCyan);
            ImGui.PushFont(_theme.FontMono, compactV ? 10.5f : 11.5f);
            string ramLabel = hw.RamTotalBytes > 0
                ? $"{FormatGb(hw.RamUsedBytes)} / {FormatGb(hw.RamTotalBytes)}"
                : "N/D";
            TextColoredUnformatted(ThemeManager.TextMuted, ramLabel);
            ImGui.PopFont();
            EndMetricCard();

            // 7. Auxiliary Workloads Card (replaces removed 60s History chart)
            float remainingH = Math.Max(compactV ? 88f : 104f, ImGui.GetContentRegionAvail().Y);
            BeginMetricCard("##AuxWorkloadCard", cardW, remainingH, compactPadding: compactV);

            ImGui.PushFont(_theme.FontRegular, compactV ? 11.5f : 12f);
            TextColoredUnformatted(ThemeManager.TextMuted, "CARGAS EXTRAS");
            ImGui.PopFont();

            string fanText = hw.FanRpm.HasValue ? $"Fan: {hw.FanRpm.Value} RPM" : "Fan: N/D";
            ImGui.PushFont(_theme.FontMono, 11.5f);
            float fanW = ImGui.CalcTextSize(fanText).X;
            ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 6f, cardW - fanW - (compactV ? 14f : 18f)));
            TextColoredUnformatted(ThemeManager.TextMuted, fanText);
            ImGui.PopFont();

            bool isStability = settings.ActiveMode == TestMode.Stability;
            float availW = ImGui.GetContentRegionAvail().X;
            float btnW = (availW - 6f) * 0.5f;
            float btnH = compactV ? 42f : 46f;

            string cpuVal = settings.CpuAuxLoad switch
            {
                CpuAuxLoadLevel.Medium => "Média",
                CpuAuxLoadLevel.High => "Alta",
                _ => "Off"
            };
            Vector4 cpuValCol = settings.CpuAuxLoad switch
            {
                CpuAuxLoadLevel.Medium => ThemeManager.StatusAmber,
                CpuAuxLoadLevel.High => ThemeManager.StatusOrange,
                _ => isStability ? ThemeManager.TextSecondary : ThemeManager.TextMuted
            };
            Vector4? cpuBorder = settings.CpuAuxLoad switch
            {
                CpuAuxLoadLevel.Medium => ThemeManager.StatusAmber,
                CpuAuxLoadLevel.High => ThemeManager.StatusOrange,
                _ => null
            };

            RenderSidebarWorkloadCard(
                "##SidebarCpuAuxBtn",
                "Carga CPU",
                cpuVal,
                cpuValCol,
                cpuBorder,
                btnW,
                btnH,
                enabled: isStability,
                settings.CycleCpuAuxLoad);

            ImGui.SameLine(0f, 6f);

            bool ramActive = settings.RamTestEnabled;
            string ramVal = ramActive ? "Ativo" : "Off";
            Vector4 ramValCol = ramActive
                ? ThemeManager.StatusGreen
                : (isStability ? ThemeManager.TextSecondary : ThemeManager.TextMuted);
            Vector4? ramBorder = ramActive ? ThemeManager.StatusGreen : null;

            RenderSidebarWorkloadCard(
                "##SidebarRamTestBtn",
                "Teste RAM",
                ramVal,
                ramValCol,
                ramBorder,
                btnW,
                btnH,
                enabled: isStability,
                settings.ToggleRamTest);

            ImGui.PushFont(_theme.FontMono, 11f);
            if (!isStability)
            {
                TextColoredUnformatted(ThemeManager.TextMuted, "Disponível no modo Estabilidade");
            }
            else if (auxStatus.RamTestActive)
            {
                string ramStat = auxStatus.RamIntegrityErrors == 0
                    ? $"RAM OK {auxStatus.RamAllocatedMb}MB ({auxStatus.RamPassesCompleted}p)"
                    : $"ERRO RAM: {auxStatus.RamIntegrityErrors}!";
                Vector4 ramCol = auxStatus.RamIntegrityErrors == 0 ? ThemeManager.StatusGreen : ThemeManager.StatusRed;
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

            if (runState == SessionRunState.Paused || runState == SessionRunState.Stopped)
            {
                string statusMsg = runState == SessionRunState.Paused
                    ? "Execução Pausada"
                    : "Teste Parado — Clique em Iniciar";
                Vector2 txtSize = ImGui.CalcTextSize(statusMsg);
                Vector2 center = origin + avail * 0.5f;
                Vector2 boxMin = center - txtSize * 0.5f - new Vector2(18f, 10f);
                Vector2 boxMax = center + txtSize * 0.5f + new Vector2(18f, 10f);
                dl.AddRectFilled(origin, origin + avail, ThemeManager.HexU32(0x080C12, runState == SessionRunState.Paused ? 0.48f : 0.36f));
                dl.AddRectFilled(boxMin, boxMax, ThemeManager.HexU32(0x141B26, 0.94f), 8f);
                dl.AddRect(boxMin, boxMax, ThemeManager.HexU32(0x2E3B50), 8f);
                dl.AddText(center - txtSize * 0.5f, ThemeManager.HexU32(0xDCE5F0), statusMsg);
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

    private static void BeginMetricCard(string id, float width, float height, Vector4? customBorder = null, bool compactPadding = false)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ThemeManager.BgCard);
        ImGui.PushStyleColor(ImGuiCol.Border, customBorder ?? ThemeManager.BorderSubtle);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, compactPadding ? new Vector2(7f, 4f) : new Vector2(9f, 6f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, compactPadding ? new Vector2(5f, 2f) : new Vector2(6f, 3f));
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
