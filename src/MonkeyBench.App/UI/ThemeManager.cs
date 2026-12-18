using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using Hexa.NET.ImPlot;

namespace MonkeyBench.App.UI;

public sealed unsafe class ThemeManager : IDisposable
{
    public ImFontPtr FontRegular { get; private set; }
    public ImFontPtr FontBold { get; private set; }
    public ImFontPtr FontMono { get; private set; }
    public ImFontPtr FontTimerLarge { get; private set; }

    private readonly List<nint> _allocatedFontBuffers = new();

    public static readonly Vector4 BgWindow = Hex(0x0D1015);
    public static readonly Vector4 BgTopBar = Hex(0x131821);
    public static readonly Vector4 BgSidebar = Hex(0x11161F);
    public static readonly Vector4 BgCard = Hex(0x171D28);
    public static readonly Vector4 BgFooter = Hex(0x121720);
    public static readonly Vector4 BorderSubtle = Hex(0x252E3D);
    public static readonly Vector4 TextPrimary = Hex(0xE6EDF3);
    public static readonly Vector4 TextSecondary = Hex(0x9FB0C5);
    public static readonly Vector4 TextMuted = Hex(0x7C8CA0);
    public static readonly Vector4 AccentBlue = Hex(0x2563EB);
    public static readonly Vector4 AccentBlueHover = Hex(0x1D4ED8);
    public static readonly Vector4 AccentCyan = Hex(0x38BDF8);
    public static readonly Vector4 StatusGreen = Hex(0x34D399);
    public static readonly Vector4 StatusAmber = Hex(0xFBBF24);
    public static readonly Vector4 StatusOrange = Hex(0xFB923C);
    public static readonly Vector4 StatusRed = Hex(0xF87171);
    public static readonly Vector4 AccentPurple = Hex(0xC084FC);

    public void InitializeFontsAndTheme()
    {
        ImGuiIOPtr io = ImGui.GetIO();
        // 100% portable: never write imgui.ini onto USB drives or client disks.
        io.IniFilename = null;
        io.LogFilename = null;

        FontRegular = LoadEmbeddedFont(io, "MonkeyBench.App.Assets.Fonts.LiberationSans-Regular.ttf", 14.5f);
        FontBold = LoadEmbeddedFont(io, "MonkeyBench.App.Assets.Fonts.LiberationSans-Bold.ttf", 14.5f);
        FontMono = LoadEmbeddedFont(io, "MonkeyBench.App.Assets.Fonts.LiberationMono-Regular.ttf", 13.5f);
        FontTimerLarge = LoadEmbeddedFont(io, "MonkeyBench.App.Assets.Fonts.LiberationMono-Bold.ttf", 26.0f);

        ApplyImGuiStyle();
        ApplyImPlotStyle();
    }

    private ImFontPtr LoadEmbeddedFont(ImGuiIOPtr io, string resourceName, float sizePixels)
    {
        Assembly asm = typeof(ThemeManager).Assembly;
        using Stream? stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return io.Fonts.AddFontDefault();
        }

        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);

        // Allocate unmanaged buffer owned by ThemeManager (FontDataOwnedByAtlas = false)
        nint nativeBuf = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, nativeBuf, bytes.Length);
        _allocatedFontBuffers.Add(nativeBuf);

        ImFontConfigPtr cfg = ImGui.ImFontConfig();
        cfg.FontDataOwnedByAtlas = false;
        cfg.OversampleH = 2;
        cfg.OversampleV = 2;
        cfg.PixelSnapH = true;

        ImFontPtr font = io.Fonts.AddFontFromMemoryTTF((void*)nativeBuf, bytes.Length, sizePixels, cfg);
        cfg.Destroy();
        return font;
    }

    private static void ApplyImGuiStyle()
    {
        ImGuiStylePtr style = ImGui.GetStyle();
        style.WindowPadding = new Vector2(8, 8);
        style.FramePadding = new Vector2(10, 5);
        style.ItemSpacing = new Vector2(8, 6);
        style.ItemInnerSpacing = new Vector2(6, 4);
        style.WindowRounding = 0f;
        style.ChildRounding = 7f;
        style.FrameRounding = 6f;
        style.PopupRounding = 8f;
        style.GrabRounding = 4f;
        style.ScrollbarSize = 8f;
        style.ScrollbarRounding = 4f;
        style.SelectableTextAlign = new Vector2(0f, 0.5f);
        style.WindowBorderSize = 0f;
        style.ChildBorderSize = 1f;
        style.FrameBorderSize = 1f;
        style.PopupBorderSize = 1f;

        var colors = style.Colors;
        colors[(int)ImGuiCol.Text] = TextPrimary;
        colors[(int)ImGuiCol.TextDisabled] = TextMuted;
        colors[(int)ImGuiCol.WindowBg] = BgWindow;
        colors[(int)ImGuiCol.ChildBg] = BgCard;
        colors[(int)ImGuiCol.PopupBg] = Hex(0x161C26);
        colors[(int)ImGuiCol.Border] = BorderSubtle;
        colors[(int)ImGuiCol.BorderShadow] = new Vector4(0, 0, 0, 0);
        colors[(int)ImGuiCol.FrameBg] = Hex(0x18202C);
        colors[(int)ImGuiCol.FrameBgHovered] = Hex(0x222D3E);
        colors[(int)ImGuiCol.FrameBgActive] = Hex(0x2A384D);
        colors[(int)ImGuiCol.Button] = Hex(0x1C2432);
        colors[(int)ImGuiCol.ButtonHovered] = Hex(0x253042);
        colors[(int)ImGuiCol.ButtonActive] = Hex(0x2D3B52);
        colors[(int)ImGuiCol.Header] = Hex(0x1F2A3B);
        colors[(int)ImGuiCol.HeaderHovered] = Hex(0x29374E);
        colors[(int)ImGuiCol.HeaderActive] = AccentBlue;
        colors[(int)ImGuiCol.Separator] = BorderSubtle;
        colors[(int)ImGuiCol.SliderGrab] = AccentBlue;
        colors[(int)ImGuiCol.SliderGrabActive] = AccentCyan;
        colors[(int)ImGuiCol.CheckMark] = AccentCyan;
        colors[(int)ImGuiCol.PlotHistogram] = AccentBlue;
        colors[(int)ImGuiCol.ScrollbarBg] = Hex(0x111722);
        colors[(int)ImGuiCol.ScrollbarGrab] = Hex(0x2E3B50);
        colors[(int)ImGuiCol.ScrollbarGrabHovered] = Hex(0x3E506C);
        colors[(int)ImGuiCol.ScrollbarGrabActive] = AccentCyan;
    }

    private static void ApplyImPlotStyle()
    {
        ImPlotStylePtr plotStyle = ImPlot.GetStyle();
        plotStyle.PlotPadding = new Vector2(4, 4);
        plotStyle.LabelPadding = new Vector2(2, 2);
        plotStyle.PlotBorderSize = 1f;
        plotStyle.LineWeight = 1.7f;

        ImPlot.StyleColorsDark(plotStyle);
        plotStyle.Colors[(int)ImPlotCol.FrameBg] = new Vector4(0, 0, 0, 0);
        plotStyle.Colors[(int)ImPlotCol.Bg] = Hex(0x0C1017);
        plotStyle.Colors[(int)ImPlotCol.Border] = Hex(0x1E2736);
        plotStyle.Colors[(int)ImPlotCol.AxisGrid] = new Vector4(0.18f, 0.24f, 0.34f, 0.45f);
        plotStyle.Colors[(int)ImPlotCol.AxisText] = TextMuted;
    }

    public static Vector4 Hex(uint rgb, float alpha = 1.0f)
    {
        float r = ((rgb >> 16) & 0xFF) / 255.0f;
        float g = ((rgb >> 8) & 0xFF) / 255.0f;
        float b = (rgb & 0xFF) / 255.0f;
        return new Vector4(r, g, b, alpha);
    }

    public static uint HexU32(uint rgb, float alpha = 1.0f)
    {
        return ImGui.ColorConvertFloat4ToU32(Hex(rgb, alpha));
    }

    public void Dispose()
    {
        foreach (nint ptr in _allocatedFontBuffers)
        {
            Marshal.FreeHGlobal(ptr);
        }
        _allocatedFontBuffers.Clear();
    }
}
