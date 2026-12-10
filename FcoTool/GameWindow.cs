using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace FcoTool;

internal readonly record struct GameWindowInfo(
    IntPtr Hwnd,
    uint ProcessId,
    int ClientWidth,
    int ClientHeight,
    bool IsMinimized,
    bool RequiresAdminWarning);

internal static class GameWindow
{
    public static bool IsCurrentProcessAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool IsProcessElevated(uint pid)
    {
        IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero) return true;
        try
        {
            if (!NativeMethods.OpenProcessToken(hProc, NativeMethods.TOKEN_QUERY, out IntPtr hTok))
                return false;
            try
            {
                return NativeMethods.GetTokenInformation(hTok, NativeMethods.TokenElevation,
                    out int elev, sizeof(int), out _) && elev != 0;
            }
            finally { NativeMethods.CloseHandle(hTok); }
        }
        finally { NativeMethods.CloseHandle(hProc); }
    }

    public static GameWindowInfo? Find(string? titleSubstr = "FC ONLINE")
    {
        IntPtr hwnd = NativeMethods.FindWindowW("FIFAKC", null);

        if (hwnd == IntPtr.Zero && !string.IsNullOrWhiteSpace(titleSubstr))
        {
            string needle = titleSubstr.Trim().ToLowerInvariant();
            IntPtr found = IntPtr.Zero;
            var sb = new StringBuilder(256);
            NativeMethods.EnumWindows((w, _) =>
            {
                if (!NativeMethods.IsWindowVisible(w)) return true;
                sb.Clear();
                NativeMethods.GetWindowTextW(w, sb, sb.Capacity);
                if (sb.ToString().ToLowerInvariant().Contains(needle))
                {
                    found = w;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            hwnd = found;
        }

        if (hwnd == IntPtr.Zero)
        {
            var procs = Process.GetProcessesByName("fczf");
            var pids = new HashSet<uint>(procs.Select(p => (uint)p.Id));
            foreach (var p in procs) p.Dispose();

            if (pids.Count > 0)
            {
                IntPtr found = IntPtr.Zero;
                NativeMethods.EnumWindows((w, _) =>
                {
                    if (!NativeMethods.IsWindowVisible(w)) return true;
                    NativeMethods.GetWindowThreadProcessId(w, out uint pid);
                    if (pids.Contains(pid))
                    {
                        NativeMethods.GetClientRect(w, out var rc);
                        if (rc.Width >= 320 && rc.Height >= 200)
                        {
                            found = w;
                            return false;
                        }
                    }
                    return true;
                }, IntPtr.Zero);
                hwnd = found;
            }
        }

        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return null;

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint procId);
        bool iconic = NativeMethods.IsIconic(hwnd);
        NativeMethods.GetClientRect(hwnd, out var clientRect);
        bool needAdmin = !IsCurrentProcessAdmin() && IsProcessElevated(procId);
        return new GameWindowInfo(hwnd, procId, clientRect.Width, clientRect.Height, iconic, needAdmin);
    }

    public static void Focus(IntPtr hwnd)
    {
        try { NativeMethods.SetForegroundWindow(hwnd); } catch { }
    }

    public static Point GetCursorClientPos(IntPtr hwnd)
    {
        NativeMethods.GetCursorPos(out var pt);
        NativeMethods.ScreenToClient(hwnd, ref pt);
        return new Point(pt.X, pt.Y);
    }

    public static Bitmap? CaptureFullClient(GameWindowInfo game, string method = "print_window")
    {
        if (game.IsMinimized || game.ClientWidth < 100 || game.ClientHeight < 100)
            return null;
        var full = new Rectangle(0, 0, game.ClientWidth, game.ClientHeight);
        CaptureMode mode = method.Equals("bitblt", StringComparison.OrdinalIgnoreCase)
            ? CaptureMode.WindowBitBlt
            : CaptureMode.Auto;
        return CaptureRegion(game, full, mode, out _);
    }

    public static Bitmap? CaptureRegion(GameWindowInfo game, Rectangle clientRoi, CaptureMode mode, out string usedMethod)
    {
        usedMethod = string.Empty;
        if (game.IsMinimized || game.ClientWidth < 100 || game.ClientHeight < 100)
            return null;

        if (mode == CaptureMode.PrintWindow)
        {
            usedMethod = "PrintWindow";
            return CaptureViaPrintWindow(game.Hwnd, clientRoi);
        }
        if (mode == CaptureMode.WindowBitBlt)
        {
            usedMethod = "WindowBitBlt";
            return CaptureViaWindowDc(game.Hwnd, clientRoi);
        }
        if (mode == CaptureMode.DesktopBitBlt)
        {
            usedMethod = "DesktopBitBlt";
            return CaptureViaDesktopDc(game.Hwnd, clientRoi);
        }

        Bitmap? bmp = CaptureViaPrintWindow(game.Hwnd, clientRoi);
        if (bmp != null && HasVisibleContent(bmp))
        {
            usedMethod = "PrintWindow";
            return bmp;
        }
        bmp?.Dispose();

        bmp = CaptureViaWindowDc(game.Hwnd, clientRoi);
        if (bmp != null && HasVisibleContent(bmp))
        {
            usedMethod = "WindowBitBlt";
            return bmp;
        }
        bmp?.Dispose();

        bmp = CaptureViaDesktopDc(game.Hwnd, clientRoi);
        if (bmp != null)
        {
            usedMethod = "DesktopBitBlt";
            return bmp;
        }
        return null;
    }

    private static Bitmap? CaptureViaWindowDc(IntPtr hwnd, Rectangle clientRoi)
    {
        IntPtr srcDc = NativeMethods.GetDC(hwnd);
        if (srcDc == IntPtr.Zero) return null;

        var bmp = new Bitmap(clientRoi.Width, clientRoi.Height, PixelFormat.Format32bppArgb);
        try
        {
            using Graphics g = Graphics.FromImage(bmp);
            IntPtr dstDc = g.GetHdc();
            try
            {
                if (!NativeMethods.BitBlt(dstDc, 0, 0, clientRoi.Width, clientRoi.Height,
                        srcDc, clientRoi.X, clientRoi.Y, NativeMethods.SRCCOPY))
                {
                    bmp.Dispose();
                    return null;
                }
            }
            finally { g.ReleaseHdc(dstDc); }
            return bmp;
        }
        catch { bmp.Dispose(); return null; }
        finally { NativeMethods.ReleaseDC(hwnd, srcDc); }
    }

    private static Bitmap? CaptureViaPrintWindow(IntPtr hwnd, Rectangle clientRoi)
    {
        if (!NativeMethods.GetWindowRect(hwnd, out var winRect) || winRect.Width <= 0 || winRect.Height <= 0)
            return null;
        var pt = new NativeMethods.POINT { X = 0, Y = 0 };
        if (!NativeMethods.ClientToScreen(hwnd, ref pt))
            return null;

        int clientOffX = pt.X - winRect.Left;
        int clientOffY = pt.Y - winRect.Top;

        using var fullWin = new Bitmap(winRect.Width, winRect.Height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(fullWin))
        {
            IntPtr hdc = g.GetHdc();
            try
            {
                if (!NativeMethods.PrintWindow(hwnd, hdc, NativeMethods.PW_RENDERFULLCONTENT))
                    return null;
            }
            finally { g.ReleaseHdc(hdc); }
        }

        var crop = new Rectangle(clientOffX + clientRoi.X, clientOffY + clientRoi.Y,
            clientRoi.Width, clientRoi.Height);
        crop.Intersect(new Rectangle(0, 0, fullWin.Width, fullWin.Height));
        if (crop.Width < 2 || crop.Height < 2) return null;
        return fullWin.Clone(crop, PixelFormat.Format32bppArgb);
    }

    private static Bitmap? CaptureViaDesktopDc(IntPtr hwnd, Rectangle clientRoi)
    {
        var pt = new NativeMethods.POINT { X = clientRoi.X, Y = clientRoi.Y };
        if (!NativeMethods.ClientToScreen(hwnd, ref pt)) return null;

        IntPtr deskDc = NativeMethods.GetDC(IntPtr.Zero);
        if (deskDc == IntPtr.Zero) return null;

        var bmp = new Bitmap(clientRoi.Width, clientRoi.Height, PixelFormat.Format32bppArgb);
        try
        {
            using Graphics g = Graphics.FromImage(bmp);
            IntPtr dstDc = g.GetHdc();
            try
            {
                if (!NativeMethods.BitBlt(dstDc, 0, 0, clientRoi.Width, clientRoi.Height,
                        deskDc, pt.X, pt.Y, NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
                {
                    bmp.Dispose();
                    return null;
                }
            }
            finally { g.ReleaseHdc(dstDc); }
            return bmp;
        }
        catch { bmp.Dispose(); return null; }
        finally { NativeMethods.ReleaseDC(IntPtr.Zero, deskDc); }
    }

    private static bool HasVisibleContent(Bitmap bmp)
    {
        int stepX = Math.Max(1, bmp.Width / 16);
        int stepY = Math.Max(1, bmp.Height / 8);
        int nonBlack = 0;
        for (int y = 0; y < bmp.Height; y += stepY)
        {
            for (int x = 0; x < bmp.Width; x += stepX)
            {
                Color c = bmp.GetPixel(x, y);
                if (c.R > 8 || c.G > 8 || c.B > 8)
                {
                    if (++nonBlack >= 4) return true;
                }
            }
        }
        return false;
    }

    public static bool ClickClient(IntPtr hwnd, int x, int y, ClickMode mode, int holdMs = 40, int afterMs = 0, bool restoreCursor = true)
    {
        bool ok;
        if (mode == ClickMode.PostMessageNofocus)
        {
            IntPtr lParam = (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
            NativeMethods.PostMessageW(hwnd, NativeMethods.WM_MOUSEMOVE, IntPtr.Zero, lParam);
            Thread.Sleep(15);
            bool d = NativeMethods.PostMessageW(hwnd, NativeMethods.WM_LBUTTONDOWN, (IntPtr)1, lParam);
            if (holdMs > 0) Thread.Sleep(holdMs);
            bool u = NativeMethods.PostMessageW(hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, lParam);
            ok = d && u;
        }
        else
        {
            var screenPt = new NativeMethods.POINT { X = x, Y = y };
            if (!NativeMethods.ClientToScreen(hwnd, ref screenPt)) return false;

            NativeMethods.GetCursorPos(out var oldPos);

            int vx = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
            int vy = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
            int vw = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN) - 1);
            int vh = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN) - 1);

            int nx = (int)Math.Round(((screenPt.X - vx) * 65535.0) / vw);
            int ny = (int)Math.Round(((screenPt.Y - vy) * 65535.0) / vh);

            int sz = Marshal.SizeOf<NativeMethods.INPUT>();
            var moveDown = new NativeMethods.INPUT[2];
            moveDown[0].type = NativeMethods.INPUT_MOUSE;
            moveDown[0].U.mi = new NativeMethods.MOUSEINPUT
            {
                dx = nx,
                dy = ny,
                dwFlags = NativeMethods.MOUSEEVENTF_MOVE | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK
            };
            moveDown[1].type = NativeMethods.INPUT_MOUSE;
            moveDown[1].U.mi = new NativeMethods.MOUSEINPUT { dwFlags = NativeMethods.MOUSEEVENTF_LEFTDOWN };

            uint s1 = NativeMethods.SendInput(2, moveDown, sz);
            if (holdMs > 0) Thread.Sleep(holdMs);

            var up = new NativeMethods.INPUT[1];
            up[0].type = NativeMethods.INPUT_MOUSE;
            up[0].U.mi = new NativeMethods.MOUSEINPUT { dwFlags = NativeMethods.MOUSEEVENTF_LEFTUP };
            uint s2 = NativeMethods.SendInput(1, up, sz);

            if (restoreCursor)
                NativeMethods.SetCursorPos(oldPos.X, oldPos.Y);

            ok = s1 == 2 && s2 == 1;
        }

        if (afterMs > 0) Thread.Sleep(afterMs);
        return ok;
    }

    public static void PressVk(ushort vk, int delayMs = 80)
    {
        int sz = Marshal.SizeOf<NativeMethods.INPUT>();
        var inputs = new NativeMethods.INPUT[2];
        inputs[0].type = NativeMethods.INPUT_KEYBOARD;
        inputs[0].U.ki = new NativeMethods.KEYBDINPUT { wVk = vk };
        inputs[1].type = NativeMethods.INPUT_KEYBOARD;
        inputs[1].U.ki = new NativeMethods.KEYBDINPUT { wVk = vk, dwFlags = NativeMethods.KEYEVENTF_KEYUP };
        NativeMethods.SendInput(2, inputs, sz);
        if (delayMs > 0) Thread.Sleep(delayMs);
    }

    public static void ClearAndType(string text, int delayMs = 80)
    {
        int sz = Marshal.SizeOf<NativeMethods.INPUT>();
        var ctrlA = new NativeMethods.INPUT[4];
        ctrlA[0].type = NativeMethods.INPUT_KEYBOARD;
        ctrlA[0].U.ki = new NativeMethods.KEYBDINPUT { wVk = NativeMethods.VK_CONTROL };
        ctrlA[1].type = NativeMethods.INPUT_KEYBOARD;
        ctrlA[1].U.ki = new NativeMethods.KEYBDINPUT { wVk = NativeMethods.VK_A };
        ctrlA[2].type = NativeMethods.INPUT_KEYBOARD;
        ctrlA[2].U.ki = new NativeMethods.KEYBDINPUT { wVk = NativeMethods.VK_A, dwFlags = NativeMethods.KEYEVENTF_KEYUP };
        ctrlA[3].type = NativeMethods.INPUT_KEYBOARD;
        ctrlA[3].U.ki = new NativeMethods.KEYBDINPUT { wVk = NativeMethods.VK_CONTROL, dwFlags = NativeMethods.KEYEVENTF_KEYUP };
        NativeMethods.SendInput(4, ctrlA, sz);
        Thread.Sleep(30);
        PressVk(NativeMethods.VK_BACK, 30);

        foreach (char ch in text)
        {
            var k = new NativeMethods.INPUT[2];
            k[0].type = NativeMethods.INPUT_KEYBOARD;
            k[0].U.ki = new NativeMethods.KEYBDINPUT { wScan = ch, dwFlags = NativeMethods.KEYEVENTF_UNICODE };
            k[1].type = NativeMethods.INPUT_KEYBOARD;
            k[1].U.ki = new NativeMethods.KEYBDINPUT { wScan = ch, dwFlags = NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP };
            NativeMethods.SendInput(2, k, sz);
            Thread.Sleep(15);
        }

        if (delayMs > 0) Thread.Sleep(delayMs);
    }
}
