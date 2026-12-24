using System.Drawing;
using System.Runtime.InteropServices;

namespace RemoteServer;

internal static class NativeInput
{
    private const int CURSOR_SHOWING = 0x00000001;
    private const int DI_NORMAL = 0x0003;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private static readonly IntPtr DpiAwarenessContextPerMonitorAwareV2 = new(-4);

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public Point ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT mi;
        [FieldOffset(0)]
        public KEYBDINPUT ki;
        [FieldOffset(0)]
        public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public int mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(out CURSORINFO pci);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(
        IntPtr hdc,
        int xLeft,
        int yTop,
        IntPtr hIcon,
        int cxWidth,
        int cyHeight,
        int istepIfAniCur,
        IntPtr hbrFlickerFreeDraw,
        int diFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    /// <summary>
    /// Enables Per-Monitor V2 DPI awareness so screen capture and cursor coordinates use physical pixels.
    /// </summary>
    public static void EnableDpiAwareness()
    {
        try
        {
            if (!SetProcessDpiAwarenessContext(DpiAwarenessContextPerMonitorAwareV2))
            {
                SetProcessDPIAware();
            }
        }
        catch
        {
            // Fallback on older Windows versions
            try { SetProcessDPIAware(); } catch { }
        }
    }

    /// <summary>
    /// Draws the current mouse cursor onto the captured frame, compensating for the cursor hotspot.
    /// </summary>
    public static void DrawCursor(Graphics g, Rectangle screenBounds)
    {
        var pci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(out pci) || pci.flags != CURSOR_SHOWING || pci.hCursor == IntPtr.Zero)
        {
            return;
        }

        int drawX = pci.ptScreenPos.X - screenBounds.Left;
        int drawY = pci.ptScreenPos.Y - screenBounds.Top;

        if (GetIconInfo(pci.hCursor, out var iconInfo))
        {
            drawX -= iconInfo.xHotspot;
            drawY -= iconInfo.yHotspot;
            if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
            if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
        }

        IntPtr hdc = g.GetHdc();
        try
        {
            DrawIconEx(hdc, drawX, drawY, pci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }
    }

    public static void MoveMouse(int x, int y, Rectangle bounds)
    {
        var inputs = new[] { CreateAbsoluteMoveInput(x, y, bounds) };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void MouseButton(byte button, bool isDown, int x, int y, Rectangle bounds)
    {
        uint flag = (button, isDown) switch
        {
            (1, true) => MOUSEEVENTF_LEFTDOWN,
            (1, false) => MOUSEEVENTF_LEFTUP,
            (2, true) => MOUSEEVENTF_RIGHTDOWN,
            (2, false) => MOUSEEVENTF_RIGHTUP,
            (3, true) => MOUSEEVENTF_MIDDLEDOWN,
            (3, false) => MOUSEEVENTF_MIDDLEUP,
            _ => 0
        };
        if (flag == 0) return;

        var inputs = new[]
        {
            CreateAbsoluteMoveInput(x, y, bounds),
            new INPUT
            {
                type = INPUT_MOUSE,
                u = new InputUnion
                {
                    mi = new MOUSEINPUT { dwFlags = flag }
                }
            }
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void MouseWheel(int delta, int x, int y, Rectangle bounds)
    {
        var inputs = new[]
        {
            CreateAbsoluteMoveInput(x, y, bounds),
            new INPUT
            {
                type = INPUT_MOUSE,
                u = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        mouseData = delta,
                        dwFlags = MOUSEEVENTF_WHEEL
                    }
                }
            }
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void KeyEvent(int virtualKey, bool isUp)
    {
        ushort vk = (ushort)(virtualKey & 0xFFFF);
        if (vk == 0) return;

        uint flags = isUp ? KEYEVENTF_KEYUP : 0;
        if (IsExtendedKey(vk))
        {
            flags |= KEYEVENTF_EXTENDEDKEY;
        }

        var inputs = new[]
        {
            new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = (ushort)MapVirtualKey(vk, 0),
                        dwFlags = flags
                    }
                }
            }
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT CreateAbsoluteMoveInput(int x, int y, Rectangle bounds)
    {
        int clampedX = Math.Clamp(x, 0, Math.Max(0, bounds.Width - 1));
        int clampedY = Math.Clamp(y, 0, Math.Max(0, bounds.Height - 1));

        int absX = bounds.Width > 1
            ? (int)Math.Round(clampedX * 65535.0 / (bounds.Width - 1))
            : 0;
        int absY = bounds.Height > 1
            ? (int)Math.Round(clampedY * 65535.0 / (bounds.Height - 1))
            : 0;

        return new INPUT
        {
            type = INPUT_MOUSE,
            u = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = absX,
                    dy = absY,
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE
                }
            }
        };
    }

    private static bool IsExtendedKey(ushort vk) => vk is
        0x21 or // VK_PRIOR (Page Up)
        0x22 or // VK_NEXT (Page Down)
        0x23 or // VK_END
        0x24 or // VK_HOME
        0x25 or // VK_LEFT
        0x26 or // VK_UP
        0x27 or // VK_RIGHT
        0x28 or // VK_DOWN
        0x2C or // VK_SNAPSHOT (Print Screen)
        0x2D or // VK_INSERT
        0x2E or // VK_DELETE
        0x5B or // VK_LWIN
        0x5C or // VK_RWIN
        0x5D or // VK_APPS
        0x6F or // VK_DIVIDE
        0x90 or // VK_NUMLOCK
        0xA3 or // VK_RCONTROL
        0xA5;   // VK_RMENU (Right Alt)
}
