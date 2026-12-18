using System.Runtime.InteropServices;
using Hexa.NET.ImGui;

namespace MonkeyBench.App.Platform;

public sealed unsafe class Win32Window : IDisposable
{
    private const uint WsOverlappedWindow = 0x00CF0000;
    private const uint WsVisible = 0x10000000;
    private const uint CsHRedraw = 0x0002;
    private const uint CsVRedraw = 0x0001;
    private const int SwShow = 5;
    private const uint PmRemove = 0x0001;

    private const uint WmDestroy = 0x0002;
    private const uint WmSize = 0x0005;
    private const uint WmSetFocus = 0x0007;
    private const uint WmKillFocus = 0x0008;
    private const uint WmQuit = 0x0012;
    private const uint WmSetCursor = 0x0020;
    private const uint WmGetMinMaxInfo = 0x0024;
    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;
    private const uint WmChar = 0x0102;
    private const uint WmSysKeyDown = 0x0104;
    private const uint WmSysKeyUp = 0x0105;
    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonDown = 0x0204;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmMButtonDown = 0x0207;
    private const uint WmMButtonUp = 0x0208;
    private const uint WmMouseWheel = 0x020A;
    private const uint WmMouseHWheel = 0x020E;

    private const int SizeMinimized = 1;
    private const int SpiGetWorkArea = 0x0030;
    private const int IdcArrow = 32512;
    private const int IdcIBeam = 32513;
    private const int IdcSizeAll = 32646;
    private const int IdcSizeNS = 32645;
    private const int IdcSizeWE = 32644;
    private const int IdcSizeNESW = 32643;
    private const int IdcSizeNWSE = 32642;
    private const int IdcHand = 32649;
    private const int IdcNo = 32648;
    private const int HtClient = 1;

    private delegate nint WndProcDelegate(nint hWnd, uint msg, nuint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint Size;
        public uint Style;
        public nint WndProc;
        public int ClsExtra;
        public int WndExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public string? MenuName;
        public string ClassName;
        public nint IconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point Reserved;
        public Point MaxSize;
        public Point MaxPosition;
        public Point MinTrackSize;
        public Point MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public Point Pt;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string className, nint hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PeekMessageW(out Msg lpMsg, nint hWnd, uint min, uint max, uint removeMsg);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DispatchMessageW(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, ref Rect pvParam, uint fWinIni);

    [DllImport("user32.dll")]
    private static extern nint LoadCursorW(nint hInstance, nint lpCursorName);

    [DllImport("user32.dll")]
    private static extern nint LoadIconW(nint hInstance, nint lpIconName);

    [DllImport("user32.dll")]
    private static extern nint SetCursor(nint hCursor);

    [DllImport("user32.dll")]
    private static extern nint SetCapture(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern nint GetCapture();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);

    private readonly string _className = "MonkeyBenchWindowClass";
    private readonly nint _hInstance;
    private readonly WndProcDelegate _wndProcDelegate;
    private int _mouseButtonsDown;
    private bool _imGuiInputEnabled;
    private bool _disposed;

    public nint Handle { get; }
    public int ClientWidth { get; private set; }
    public int ClientHeight { get; private set; }
    public bool IsMinimized { get; private set; }
    public bool ShouldClose { get; private set; }

    public const int MinWindowWidth = 1092;
    public const int MinWindowHeight = 614;

    public event Action<int, int>? Resized;

    public Win32Window(string title, int preferredWidth = MinWindowWidth, int preferredHeight = MinWindowHeight)
    {
        _hInstance = GetModuleHandleW(null);
        _wndProcDelegate = WndProc;

        // .NET embeds ApplicationIcon at Win32 resource ID 32512
        nint appIcon = LoadIconW(_hInstance, 32512);

        var wc = new WndClassEx
        {
            Size = (uint)Marshal.SizeOf<WndClassEx>(),
            Style = CsHRedraw | CsVRedraw,
            WndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            Instance = _hInstance,
            Icon = appIcon,
            IconSm = appIcon,
            Cursor = LoadCursorW(nint.Zero, IdcArrow),
            ClassName = _className
        };

        if (RegisterClassExW(ref wc) == 0)
        {
            throw new InvalidOperationException($"RegisterClassExW failed (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        // Start at 1092x614 (16:9, minimum enforced size) and center inside the monitor work area.
        int x = 0;
        int y = 0;
        int w = Math.Max(MinWindowWidth, preferredWidth);
        int h = Math.Max(MinWindowHeight, preferredHeight);

        Rect workArea = default;
        if (SystemParametersInfoW(SpiGetWorkArea, 0, ref workArea, 0))
        {
            int workW = workArea.Right - workArea.Left;
            int workH = workArea.Bottom - workArea.Top;
            x = workArea.Left + Math.Max(0, (workW - w) / 2);
            y = workArea.Top + Math.Max(0, (workH - h) / 2);
        }

        // Always windowed (WS_OVERLAPPEDWINDOW): resizable and maximizable, never exclusive fullscreen.
        Handle = CreateWindowExW(
            0,
            _className,
            title,
            WsOverlappedWindow | WsVisible,
            x, y, w, h,
            nint.Zero, nint.Zero, _hInstance, nint.Zero);

        if (Handle == nint.Zero)
        {
            throw new InvalidOperationException($"CreateWindowExW failed (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        GetClientRect(Handle, out Rect client);
        ClientWidth = Math.Max(1, client.Right - client.Left);
        ClientHeight = Math.Max(1, client.Bottom - client.Top);

        ShowWindow(Handle, SwShow);
        UpdateWindow(Handle);
    }

    public void EnableImGuiInput()
    {
        _imGuiInputEnabled = true;
    }

    public bool PumpEvents()
    {
        while (PeekMessageW(out Msg msg, nint.Zero, 0, 0, PmRemove))
        {
            if (msg.Message == WmQuit)
            {
                ShouldClose = true;
                return false;
            }

            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        return !ShouldClose;
    }

    public void UpdateMouseCursor()
    {
        if (!_imGuiInputEnabled) return;

        ImGuiMouseCursor cursor = ImGui.GetMouseCursor();
        if (cursor == ImGuiMouseCursor.None)
        {
            SetCursor(nint.Zero);
            return;
        }

        int win32Cursor = cursor switch
        {
            ImGuiMouseCursor.TextInput => IdcIBeam,
            ImGuiMouseCursor.ResizeAll => IdcSizeAll,
            ImGuiMouseCursor.ResizeEw => IdcSizeWE,
            ImGuiMouseCursor.ResizeNs => IdcSizeNS,
            ImGuiMouseCursor.ResizeNesw => IdcSizeNESW,
            ImGuiMouseCursor.ResizeNwse => IdcSizeNWSE,
            ImGuiMouseCursor.Hand => IdcHand,
            ImGuiMouseCursor.NotAllowed => IdcNo,
            _ => IdcArrow
        };

        SetCursor(LoadCursorW(nint.Zero, win32Cursor));
    }

    private nint WndProc(nint hWnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmGetMinMaxInfo:
            {
                var info = (MinMaxInfo*)lParam;
                info->MinTrackSize.X = MinWindowWidth;
                info->MinTrackSize.Y = MinWindowHeight;
                return nint.Zero;
            }

            case WmSize:
            {
                IsMinimized = ((int)wParam == SizeMinimized);
                int w = (int)(lParam & 0xFFFF);
                int h = (int)((lParam >> 16) & 0xFFFF);
                if (!IsMinimized && w > 0 && h > 0)
                {
                    ClientWidth = w;
                    ClientHeight = h;
                    Resized?.Invoke(w, h);
                }
                return nint.Zero;
            }

            case WmDestroy:
                ShouldClose = true;
                PostQuitMessage(0);
                return nint.Zero;

            case WmSetCursor:
                if (((int)lParam & 0xFFFF) == HtClient && _imGuiInputEnabled)
                {
                    UpdateMouseCursor();
                    return 1;
                }
                break;
        }

        if (_imGuiInputEnabled)
        {
            ForwardToImGui(hWnd, msg, wParam, lParam);
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ForwardToImGui(nint hWnd, uint msg, nuint wParam, nint lParam)
    {
        ImGuiIOPtr io = ImGui.GetIO();

        switch (msg)
        {
            case WmMouseMove:
            {
                short x = (short)(lParam & 0xFFFF);
                short y = (short)((lParam >> 16) & 0xFFFF);
                io.AddMousePosEvent(x, y);
                break;
            }

            case WmLButtonDown:
            case WmRButtonDown:
            case WmMButtonDown:
            {
                int button = msg == WmLButtonDown ? 0 : msg == WmRButtonDown ? 1 : 2;
                if (_mouseButtonsDown == 0 && GetCapture() == nint.Zero)
                {
                    SetCapture(hWnd);
                }
                _mouseButtonsDown |= (1 << button);
                io.AddMouseButtonEvent(button, true);
                break;
            }

            case WmLButtonUp:
            case WmRButtonUp:
            case WmMButtonUp:
            {
                int button = msg == WmLButtonUp ? 0 : msg == WmRButtonUp ? 1 : 2;
                _mouseButtonsDown &= ~(1 << button);
                if (_mouseButtonsDown == 0 && GetCapture() == hWnd)
                {
                    ReleaseCapture();
                }
                io.AddMouseButtonEvent(button, false);
                break;
            }

            case WmMouseWheel:
            {
                short delta = (short)((wParam >> 16) & 0xFFFF);
                io.AddMouseWheelEvent(0f, delta / 120f);
                break;
            }

            case WmMouseHWheel:
            {
                short delta = (short)((wParam >> 16) & 0xFFFF);
                io.AddMouseWheelEvent(delta / 120f, 0f);
                break;
            }

            case WmSetFocus:
                io.AddFocusEvent(true);
                break;

            case WmKillFocus:
                io.AddFocusEvent(false);
                break;

            case WmKeyDown:
            case WmSysKeyDown:
            case WmKeyUp:
            case WmSysKeyUp:
            {
                bool isDown = msg == WmKeyDown || msg == WmSysKeyDown;
                ImGuiKey key = MapVirtualKey((int)wParam);
                if (key != ImGuiKey.None)
                {
                    io.AddKeyEvent(key, isDown);
                }
                break;
            }

            case WmChar:
            {
                uint ch = (uint)wParam;
                if (ch > 0 && ch < 0x10000)
                {
                    io.AddInputCharacterUTF16((ushort)ch);
                }
                break;
            }
        }
    }

    private static ImGuiKey MapVirtualKey(int vk) => vk switch
    {
        0x09 => ImGuiKey.Tab,
        0x25 => ImGuiKey.LeftArrow,
        0x27 => ImGuiKey.RightArrow,
        0x26 => ImGuiKey.UpArrow,
        0x28 => ImGuiKey.DownArrow,
        0x21 => ImGuiKey.PageUp,
        0x22 => ImGuiKey.PageDown,
        0x24 => ImGuiKey.Home,
        0x23 => ImGuiKey.End,
        0x2D => ImGuiKey.Insert,
        0x2E => ImGuiKey.Delete,
        0x08 => ImGuiKey.Backspace,
        0x20 => ImGuiKey.Space,
        0x0D => ImGuiKey.Enter,
        0x1B => ImGuiKey.Escape,
        _ => ImGuiKey.None
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (Handle != nint.Zero)
        {
            DestroyWindow(Handle);
        }
        UnregisterClassW(_className, _hInstance);
    }
}
