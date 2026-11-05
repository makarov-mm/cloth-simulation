using System.Runtime.InteropServices;

namespace Cloth.Native;

/// <summary>The Win32, GDI and WGL entry points the studio needs. Nothing else is linked.</summary>
internal static class Win32
{
    public const uint CsVRedraw = 0x0001, CsHRedraw = 0x0002, CsOwnDc = 0x0020;
    public const uint WsOverlappedWindow = 0x00CF0000, WsVisible = 0x10000000;
    public const int CwUseDefault = unchecked((int)0x80000000);
    public const int IdcArrow = 32512;
    public const uint PmRemove = 0x0001;
    public const uint MbIconError = 0x10;
    public const int SizeMinimized = 1;
    public const nint DpiAwarenessContextPerMonitorAwareV2 = -4;

    public const uint WmDestroy = 0x0002, WmSize = 0x0005, WmKillFocus = 0x0008, WmQuit = 0x0012;
    public const uint WmGetMinMaxInfo = 0x0024, WmKeyDown = 0x0100;
    public const uint WmMouseMove = 0x0200, WmLButtonDown = 0x0201, WmLButtonUp = 0x0202;
    public const uint WmRButtonDown = 0x0204, WmRButtonUp = 0x0205, WmMouseWheel = 0x020A, WmCaptureChanged = 0x0215;

    public const uint PfdDoubleBuffer = 0x00000001, PfdDrawToWindow = 0x00000004, PfdSupportOpenGl = 0x00000020;

    // Virtual-key codes used by the studio.
    public const int VkTab = 0x09, VkReturn = 0x0D, VkSpace = 0x20, VkLeft = 0x25, VkUp = 0x26, VkRight = 0x27, VkDown = 0x28;

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MinMaxInfo
    {
        public Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WindowClass
    {
        public uint Size;
        public uint Style;
        public nint WindowProc;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        [MarshalAs(UnmanagedType.LPWStr)] public string? MenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Message
    {
        public nint Window;
        public uint Id;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public Point Cursor;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PixelFormatDescriptor
    {
        public ushort Size;
        public ushort Version;
        public uint Flags;
        public byte PixelType;
        public byte ColorBits;
        public byte RedBits, RedShift, GreenBits, GreenShift, BlueBits, BlueShift;
        public byte AlphaBits, AlphaShift;
        public byte AccumBits, AccumRedBits, AccumGreenBits, AccumBlueBits, AccumAlphaBits;
        public byte DepthBits, StencilBits, AuxBuffers;
        public byte LayerType, Reserved;
        public uint LayerMask, VisibleMask, DamageMask;
    }

    /// <summary>BITMAPINFOHEADER, enough for a top-down 32-bit DIB section.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Size
    {
        public int Width, Height;
    }

    public static int LowWord(nint value) => (short)((long)value & 0xFFFF);
    public static int HighWord(nint value) => (short)(((long)value >> 16) & 0xFFFF);

    [DllImport("kernel32.dll")] public static extern nint GetModuleHandleW(nint moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern ushort RegisterClassExW(ref WindowClass windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y,
                                              int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")] public static extern nint DefWindowProcW(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] public static extern void PostQuitMessage(int exitCode);
    [DllImport("user32.dll")] public static extern nint LoadCursorW(nint instance, nint cursorName);
    [DllImport("user32.dll")] public static extern nint GetDC(nint window);
    [DllImport("user32.dll")] public static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] public static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32.dll")] public static extern nint SetCapture(nint window);
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern bool PeekMessageW(out Message message, nint window, uint filterMin, uint filterMax, uint remove);
    [DllImport("user32.dll")] public static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] public static extern nint DispatchMessageW(ref Message message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SetWindowTextW(nint window, string text);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int MessageBoxW(nint window, string text, string caption, uint flags);

    [DllImport("gdi32.dll")] public static extern int ChoosePixelFormat(nint dc, ref PixelFormatDescriptor descriptor);
    [DllImport("gdi32.dll")] public static extern bool SetPixelFormat(nint dc, int format, ref PixelFormatDescriptor descriptor);
    [DllImport("gdi32.dll")] public static extern bool SwapBuffers(nint dc);
    [DllImport("gdi32.dll")] public static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] public static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint pixels, nint section, uint offset);
    [DllImport("gdi32.dll")] public static extern nint SelectObject(nint dc, nint handle);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] public static extern bool GdiFlush();
    [DllImport("gdi32.dll")] public static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32.dll")] public static extern uint SetBkColor(nint dc, uint color);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    public static extern nint CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic,
                                         uint underline, uint strikeOut, uint charSet, uint outPrecision, uint clipPrecision,
                                         uint quality, uint pitchAndFamily, string face);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] public static extern bool TextOutW(nint dc, int x, int y, string text, int length);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] public static extern bool GetTextExtentPoint32W(nint dc, string text, int length, out Size size);

    [DllImport("opengl32.dll")] public static extern nint wglCreateContext(nint dc);
    [DllImport("opengl32.dll")] public static extern bool wglMakeCurrent(nint dc, nint context);
    [DllImport("opengl32.dll")] public static extern bool wglDeleteContext(nint context);
    [DllImport("opengl32.dll", CharSet = CharSet.Ansi)] public static extern nint wglGetProcAddress(string name);
}
