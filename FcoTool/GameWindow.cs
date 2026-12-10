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
    bool IsMinimized);

internal static class GameWindow
{
    public static volatile bool LastPostBlockedByUipi;

    public static bool IsCurrentProcessAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// Human-like triangular-distributed timing jitter around baseMs.
    /// </summary>
    public static int JitterMs(int baseMs, bool enabled, double ratio = 0.25)
    {
        if (!enabled || baseMs <= 0) return Math.Max(0, baseMs);
        double u = (Random.Shared.NextDouble() + Random.Shared.NextDouble()) - 1.0; // [-1, +1], peaked at 0
        int delta = (int)Math.Round(baseMs * ratio * u);
        return Math.Max(10, baseMs + delta);
    }

    /// <summary>
    /// Human-like small pixel offset (default +-maxDelta px, peaked near center).
    /// </summary>
    public static int JitterPx(int val, bool enabled, int maxDelta = 3)
    {
        if (!enabled || maxDelta <= 0) return val;
        double u = (Random.Shared.NextDouble() + Random.Shared.NextDouble()) - 1.0;
        return val + (int)Math.Round(maxDelta * u);
    }

    /// <summary>
    /// Finds FC Online window strictly via FindWindowW / EnumWindows (ZERO OpenProcess calls).
    /// </summary>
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

        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return null;

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint procId);
        bool iconic = NativeMethods.IsIconic(hwnd);
        NativeMethods.GetClientRect(hwnd, out var clientRect);
        return new GameWindowInfo(hwnd, procId, clientRect.Width, clientRect.Height, iconic);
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

    public const double BaseWidth = 1280.0;
    public const double BaseHeight = 720.0;

    /// <summary>
    /// Exact AutoMua.exe ScalePt (0x164d0): maps 1280x720 base coordinates to actual client size.
    /// </summary>
    public static Point ScalePt(int clientW, int clientH, int baseX, int baseY)
    {
        double sx = clientW / BaseWidth;
        double sy = clientH / BaseHeight;
        int x = Math.Clamp((int)Math.Round(baseX * sx), 0, Math.Max(0, clientW - 1));
        int y = Math.Clamp((int)Math.Round(baseY * sy), 0, Math.Max(0, clientH - 1));
        return new Point(x, y);
    }

    /// <summary>
    /// Exact AutoMua.exe ScaleRect (0x16540): maps 1280x720 base rect to actual client rect.
    /// </summary>
    public static Rectangle ScaleRect(int clientW, int clientH, int x, int y, int w, int h)
    {
        double sx = clientW / BaseWidth;
        double sy = clientH / BaseHeight;
        int rx = Math.Clamp((int)Math.Round(x * sx), 0, Math.Max(0, clientW - 1));
        int ry = Math.Clamp((int)Math.Round(y * sy), 0, Math.Max(0, clientH - 1));
        int rw = Math.Max(1, (int)Math.Round(w * sx));
        int rh = Math.Max(1, (int)Math.Round(h * sy));
        if (rx + rw > clientW) rw = Math.Max(1, clientW - rx);
        if (ry + rh > clientH) rh = Math.Max(1, clientH - ry);
        return new Rectangle(rx, ry, rw, rh);
    }

    public static Bitmap? CaptureFullClient(GameWindowInfo game, string method = "print_window", int retries = 3)
    {
        if (game.IsMinimized || game.ClientWidth < 100 || game.ClientHeight < 100)
            return null;
        var full = new Rectangle(0, 0, game.ClientWidth, game.ClientHeight);
        CaptureMode mode = method.Equals("bitblt", StringComparison.OrdinalIgnoreCase)
            ? CaptureMode.WindowBitBlt
            : CaptureMode.Auto;
        int attempts = Math.Max(1, retries);
        for (int i = 0; i < attempts; i++)
        {
            var bmp = CaptureRegion(game, full, mode, out _);
            if (bmp != null) return bmp;
            if (i + 1 < attempts) Thread.Sleep(25);
        }
        return null;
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

    public static bool ScrollClient(
        IntPtr hwnd,
        int clientX,
        int clientY,
        int wheelDelta,
        bool nofocus = true,
        bool jitter = true)
    {
        int x = clientX + (jitter ? Random.Shared.Next(-8, 9) : 0);
        int y = clientY + (jitter ? Random.Shared.Next(-8, 9) : 0);
        var pt = new NativeMethods.POINT { X = x, Y = y };
        if (!NativeMethods.ClientToScreen(hwnd, ref pt)) return false;

        if (nofocus)
        {
            IntPtr moveLp = (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
            PostMsgChecked(hwnd, NativeMethods.WM_MOUSEMOVE, IntPtr.Zero, moveLp);
            // WM_MOUSEWHEEL lParam uses SCREEN coordinates; high word of wParam is signed wheel delta
            IntPtr wheelLp = (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
            int notches = Math.Max(1, Math.Abs(wheelDelta) / 120);
            int stepDelta = wheelDelta < 0 ? -120 : 120;
            IntPtr stepWp = (IntPtr)((stepDelta & 0xFFFF) << 16);
            for (int i = 0; i < notches; i++)
            {
                if (!PostMsgChecked(hwnd, NativeMethods.WM_MOUSEWHEEL, stepWp, wheelLp))
                    return false;
                Thread.Sleep(JitterMs(35, jitter, 0.25));
            }
            return true;
        }

        NativeMethods.SetCursorPos(pt.X, pt.Y);
        Thread.Sleep(25);
        var inp = new NativeMethods.INPUT[1];
        inp[0].type = NativeMethods.INPUT_MOUSE;
        inp[0].U.mi.mouseData = unchecked((uint)wheelDelta);
        inp[0].U.mi.dwFlags = NativeMethods.MOUSEEVENTF_WHEEL;
        NativeMethods.SendInput(1, inp, Marshal.SizeOf<NativeMethods.INPUT>());
        return true;
    }

    private static bool PostMsgChecked(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        bool ok = NativeMethods.PostMessageW(hwnd, msg, wParam, lParam);
        if (!ok && Marshal.GetLastWin32Error() == NativeMethods.ERROR_ACCESS_DENIED)
            LastPostBlockedByUipi = true;
        else if (ok)
            LastPostBlockedByUipi = false;
        return ok;
    }

    public static bool ClickClient(IntPtr hwnd, int x, int y, ClickMode mode, int holdMs = 40,
        int afterMs = 0, bool jitter = true, int pxJitter = 3, bool restoreCursor = true)
    {
        int tx = Math.Max(0, JitterPx(x, jitter, pxJitter));
        int ty = Math.Max(0, JitterPx(y, jitter, pxJitter));
        int actualHold = JitterMs(holdMs, jitter, 0.30);

        bool ok;
        if (mode == ClickMode.PostMessageNofocus)
        {
            // Exact AutoMua.exe ClickFunc_1a100: WM_ACTIVATE(1, lParam) -> WM_LBUTTONDOWN -> WM_LBUTTONUP
            IntPtr lParam = (IntPtr)(((ty & 0xFFFF) << 16) | (tx & 0xFFFF));
            PostMsgChecked(hwnd, NativeMethods.WM_ACTIVATE, (IntPtr)1, lParam);
            PostMsgChecked(hwnd, NativeMethods.WM_MOUSEMOVE, IntPtr.Zero, lParam);
            bool d = PostMsgChecked(hwnd, NativeMethods.WM_LBUTTONDOWN, (IntPtr)1, lParam);
            if (actualHold > 0) Thread.Sleep(actualHold);
            bool u = PostMsgChecked(hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, lParam);
            ok = d && u;
        }
        else
        {
            var screenPt = new NativeMethods.POINT { X = tx, Y = ty };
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
            if (actualHold > 0) Thread.Sleep(actualHold);

            var up = new NativeMethods.INPUT[1];
            up[0].type = NativeMethods.INPUT_MOUSE;
            up[0].U.mi = new NativeMethods.MOUSEINPUT { dwFlags = NativeMethods.MOUSEEVENTF_LEFTUP };
            uint s2 = NativeMethods.SendInput(1, up, sz);

            if (restoreCursor)
                NativeMethods.SetCursorPos(oldPos.X, oldPos.Y);

            ok = s1 == 2 && s2 == 1;
        }

        if (afterMs > 0) Thread.Sleep(JitterMs(afterMs, jitter, 0.25));
        return ok;
    }

    /// <summary>
    /// Exact AutoMua.exe fn_58280 -> ClickFunc_1a100:
    /// Applies jitter in 1280x720 base space, scales to client size, and sends clickCount clicks
    /// with WM_ACTIVATE(1, lParam) + WM_LBUTTONDOWN + WM_LBUTTONUP (supports clickCount=1, 2, 20).
    /// </summary>
    public static bool ClickBase(
        GameWindowInfo game,
        int baseX,
        int baseY,
        bool nofocus = true,
        int jx = 0,
        int jy = 0,
        int clickCount = 1,
        bool jitter = true)
    {
        int bx = baseX + (jitter && jx > 0 ? Random.Shared.Next(-jx, jx + 1) : 0);
        int by = baseY + (jitter && jy > 0 ? Random.Shared.Next(-jy, jy + 1) : 0);
        Point pt = ScalePt(game.ClientWidth, game.ClientHeight, bx, by);
        IntPtr lParam = (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));

        int count = Math.Max(1, clickCount);
        if (nofocus)
        {
            bool ok = true;
            for (int i = 0; i < count; i++)
            {
                PostMsgChecked(game.Hwnd, NativeMethods.WM_ACTIVATE, (IntPtr)1, lParam);
                bool d = PostMsgChecked(game.Hwnd, NativeMethods.WM_LBUTTONDOWN, (IntPtr)1, lParam);
                bool u = PostMsgChecked(game.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, lParam);
                ok &= d && u;
                if (count > 1 && i + 1 < count)
                    Thread.Sleep(count >= 10 ? 12 : 25);
            }
            return ok;
        }

        bool allOk = true;
        for (int i = 0; i < count; i++)
        {
            allOk &= ClickClient(game.Hwnd, pt.X, pt.Y, ClickMode.SendInputMouse, holdMs: 25,
                afterMs: count > 1 ? 20 : 0, jitter: false, pxJitter: 0, restoreCursor: true);
        }
        return allOk;
    }

    /// <summary>
    /// Exact AutoMua.exe ScrollFunc_1a020 -> fn_19f70:
    /// Scales base (x,y), converts to screen coords for WM_MOUSEWHEEL lParam,
    /// posts |notches| steps of +-120 with 10ms interval.
    /// </summary>
    public static bool ScrollBase(GameWindowInfo game, int baseX, int baseY, int notches, bool nofocus = true)
    {
        if (notches == 0) return true;
        Point clientPt = ScalePt(game.ClientWidth, game.ClientHeight, baseX, baseY);
        var screenPt = new NativeMethods.POINT { X = clientPt.X, Y = clientPt.Y };
        if (!NativeMethods.ClientToScreen(game.Hwnd, ref screenPt)) return false;

        int steps = Math.Abs(notches);
        int delta = notches > 0 ? 120 : -120;
        if (nofocus)
        {
            IntPtr wheelLp = (IntPtr)(((screenPt.Y & 0xFFFF) << 16) | (screenPt.X & 0xFFFF));
            IntPtr wp = (IntPtr)((delta & 0xFFFF) << 16);
            for (int i = 0; i < steps; i++)
            {
                if (!PostMsgChecked(game.Hwnd, NativeMethods.WM_MOUSEWHEEL, wp, wheelLp))
                    return false;
                Thread.Sleep(10);
            }
            return true;
        }

        NativeMethods.SetCursorPos(screenPt.X, screenPt.Y);
        Thread.Sleep(20);
        var inp = new NativeMethods.INPUT[1];
        inp[0].type = NativeMethods.INPUT_MOUSE;
        inp[0].U.mi.dwFlags = NativeMethods.MOUSEEVENTF_WHEEL;
        for (int i = 0; i < steps; i++)
        {
            inp[0].U.mi.mouseData = unchecked((uint)delta);
            NativeMethods.SendInput(1, inp, Marshal.SizeOf<NativeMethods.INPUT>());
            Thread.Sleep(10);
        }
        return true;
    }

    /// <summary>
    /// Exact AutoMua.exe drag:
    /// stepped=false -> fn_19ef0 (BP slider drag: LBUTTONDOWN -> 50ms -> MOUSEMOVE -> 50ms -> LBUTTONUP).
    /// stepped=true  -> fn_1a1e0 (Chat icon drag: WM_ACTIVATE + LBUTTONDOWN -> stepped MOUSEMOVE -> LBUTTONUP).
    /// </summary>
    public static bool DragBase(
        GameWindowInfo game,
        int baseX1, int baseY1,
        int baseX2, int baseY2,
        bool nofocus = true,
        bool stepped = false)
    {
        Point p1 = ScalePt(game.ClientWidth, game.ClientHeight, baseX1, baseY1);
        Point p2 = ScalePt(game.ClientWidth, game.ClientHeight, baseX2, baseY2);
        return DragClient(game.Hwnd, p1.X, p1.Y, p2.X, p2.Y, nofocus, stepped);
    }

    public static bool DragClient(
        IntPtr hwnd,
        int x1, int y1,
        int x2, int y2,
        bool nofocus = true,
        bool stepped = false)
    {
        IntPtr lp1 = (IntPtr)(((y1 & 0xFFFF) << 16) | (x1 & 0xFFFF));
        IntPtr lp2 = (IntPtr)(((y2 & 0xFFFF) << 16) | (x2 & 0xFFFF));

        if (nofocus)
        {
            PostMsgChecked(hwnd, NativeMethods.WM_ACTIVATE, (IntPtr)1, lp1);
            bool d = PostMsgChecked(hwnd, NativeMethods.WM_LBUTTONDOWN, (IntPtr)1, lp1);
            if (stepped)
            {
                int steps = Math.Max(8, Math.Max(Math.Abs(x2 - x1) / 15, Math.Abs(y2 - y1) / 15));
                for (int i = 1; i <= steps; i++)
                {
                    int mx = x1 + (x2 - x1) * i / steps;
                    int my = y1 + (y2 - y1) * i / steps;
                    IntPtr mlp = (IntPtr)(((my & 0xFFFF) << 16) | (mx & 0xFFFF));
                    PostMsgChecked(hwnd, NativeMethods.WM_MOUSEMOVE, (IntPtr)1, mlp);
                    Thread.Sleep(10);
                }
            }
            else
            {
                Thread.Sleep(50);
                PostMsgChecked(hwnd, NativeMethods.WM_MOUSEMOVE, (IntPtr)1, lp2);
                Thread.Sleep(50);
            }
            bool u = PostMsgChecked(hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, lp2);
            return d && u;
        }

        var sp1 = new NativeMethods.POINT { X = x1, Y = y1 };
        var sp2 = new NativeMethods.POINT { X = x2, Y = y2 };
        if (!NativeMethods.ClientToScreen(hwnd, ref sp1) || !NativeMethods.ClientToScreen(hwnd, ref sp2))
            return false;
        NativeMethods.GetCursorPos(out var oldPos);
        NativeMethods.SetCursorPos(sp1.X, sp1.Y);
        Thread.Sleep(30);
        int sz = Marshal.SizeOf<NativeMethods.INPUT>();
        var down = new NativeMethods.INPUT[1];
        down[0].type = NativeMethods.INPUT_MOUSE;
        down[0].U.mi.dwFlags = NativeMethods.MOUSEEVENTF_LEFTDOWN;
        NativeMethods.SendInput(1, down, sz);
        Thread.Sleep(50);
        int moveSteps = stepped ? 12 : 4;
        for (int i = 1; i <= moveSteps; i++)
        {
            NativeMethods.SetCursorPos(sp1.X + (sp2.X - sp1.X) * i / moveSteps,
                sp1.Y + (sp2.Y - sp1.Y) * i / moveSteps);
            Thread.Sleep(15);
        }
        var up = new NativeMethods.INPUT[1];
        up[0].type = NativeMethods.INPUT_MOUSE;
        up[0].U.mi.dwFlags = NativeMethods.MOUSEEVENTF_LEFTUP;
        NativeMethods.SendInput(1, up, sz);
        NativeMethods.SetCursorPos(oldPos.X, oldPos.Y);
        return true;
    }

    /// <summary>
    /// Exact AutoMua.exe SendKey (0x14001a360): WM_ACTIVATE(1,0) -> WM_KEYDOWN(vk,1) -> WM_KEYUP(vk,0).
    /// </summary>
    public static void SendKeyAutoMua(IntPtr hwnd, ushort vk, bool nofocus = true)
    {
        if (nofocus)
        {
            PostMsgChecked(hwnd, NativeMethods.WM_ACTIVATE, (IntPtr)1, IntPtr.Zero);
            PostMsgChecked(hwnd, NativeMethods.WM_KEYDOWN, (IntPtr)vk, (IntPtr)1);
            PostMsgChecked(hwnd, NativeMethods.WM_KEYUP, (IntPtr)vk, IntPtr.Zero);
        }
        else
        {
            PressVk(hwnd, vk, nofocus: false, jitter: false, delayMs: 0);
        }
    }

    /// <summary>
    /// Exact AutoMua.exe TypeNumMN_d5480 -> fn_1a3c0:
    /// Sends each digit via WM_ACTIVATE(1,0) + WM_CHAR(ch, 0) with 50ms delay between chars.
    /// </summary>
    public static void TypeNumAutoMua(IntPtr hwnd, string digits, bool nofocus = true, int charDelayMs = 50)
    {
        if (nofocus)
        {
            foreach (char ch in digits)
            {
                PostMsgChecked(hwnd, NativeMethods.WM_ACTIVATE, (IntPtr)1, IntPtr.Zero);
                PostMsgChecked(hwnd, NativeMethods.WM_CHAR, (IntPtr)(ch & 0xFFFF), IntPtr.Zero);
                if (charDelayMs > 0) Thread.Sleep(charDelayMs);
            }
        }
        else
        {
            int sz = Marshal.SizeOf<NativeMethods.INPUT>();
            foreach (char ch in digits)
            {
                var k = new NativeMethods.INPUT[2];
                k[0].type = NativeMethods.INPUT_KEYBOARD;
                k[0].U.ki = new NativeMethods.KEYBDINPUT { wScan = ch, dwFlags = NativeMethods.KEYEVENTF_UNICODE };
                k[1].type = NativeMethods.INPUT_KEYBOARD;
                k[1].U.ki = new NativeMethods.KEYBDINPUT { wScan = ch, dwFlags = NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP };
                NativeMethods.SendInput(2, k, sz);
                if (charDelayMs > 0) Thread.Sleep(charDelayMs);
            }
        }
    }

    /// <summary>
    /// Sends a key press directly to game window via PostMessageW (FFZik.dll @ 0x41be0) when nofocus=true,
    /// avoiding focus steal and SendInput LLKHF_INJECTED flags.
    /// </summary>
    public static void PressVk(IntPtr hwnd, ushort vk, bool nofocus = true, bool jitter = true, int delayMs = 80)
    {
        int hold = JitterMs(38, jitter, 0.30);
        if (nofocus)
        {
            uint scan = NativeMethods.MapVirtualKeyW(vk, 0);
            uint lpDown = (scan << 16) | 1u;
            uint lpUp = lpDown | 0xC0000000u;
            PostMsgChecked(hwnd, NativeMethods.WM_KEYDOWN, (IntPtr)vk, (IntPtr)lpDown);
            Thread.Sleep(hold);
            PostMsgChecked(hwnd, NativeMethods.WM_KEYUP, (IntPtr)vk, (IntPtr)lpUp);
        }
        else
        {
            int sz = Marshal.SizeOf<NativeMethods.INPUT>();
            var inputs = new NativeMethods.INPUT[2];
            inputs[0].type = NativeMethods.INPUT_KEYBOARD;
            inputs[0].U.ki = new NativeMethods.KEYBDINPUT { wVk = vk };
            inputs[1].type = NativeMethods.INPUT_KEYBOARD;
            inputs[1].U.ki = new NativeMethods.KEYBDINPUT { wVk = vk, dwFlags = NativeMethods.KEYEVENTF_KEYUP };
            NativeMethods.SendInput(2, inputs, sz);
        }

        if (delayMs > 0) Thread.Sleep(JitterMs(delayMs, jitter, 0.25));
    }

    /// <summary>
    /// Clears a Scaleform text box and types text in background (exact FFZik.dll @ 0x3f1f0 message sequence)
    /// when nofocus=true — never steals keyboard or window focus.
    /// </summary>
    public static void ClearAndType(IntPtr hwnd, string text, bool nofocus = true, bool jitter = true, int delayMs = 80)
    {
        if (nofocus)
        {
            // Move caret to end (VK_DOWN), select to start (Shift+Home), Backspace, then WM_CHAR per char
            PostMsgChecked(hwnd, NativeMethods.WM_KEYDOWN, (IntPtr)NativeMethods.VK_DOWN, (IntPtr)0x00500001);
            Thread.Sleep(JitterMs(45, jitter, 0.25));
            PostMsgChecked(hwnd, NativeMethods.WM_KEYUP, (IntPtr)NativeMethods.VK_DOWN, unchecked((IntPtr)0xC0500001u));

            PostMsgChecked(hwnd, NativeMethods.WM_KEYDOWN, (IntPtr)NativeMethods.VK_SHIFT, (IntPtr)0x00360001);
            PostMsgChecked(hwnd, NativeMethods.WM_KEYDOWN, (IntPtr)NativeMethods.VK_HOME, (IntPtr)0x01470001);
            Thread.Sleep(JitterMs(45, jitter, 0.25));
            PostMsgChecked(hwnd, NativeMethods.WM_KEYUP, (IntPtr)NativeMethods.VK_HOME, unchecked((IntPtr)0xC1470001u));
            PostMsgChecked(hwnd, NativeMethods.WM_KEYUP, (IntPtr)NativeMethods.VK_SHIFT, unchecked((IntPtr)0xC0360001u));
            Thread.Sleep(JitterMs(35, jitter, 0.25));

            PressVk(hwnd, NativeMethods.VK_BACK, nofocus: true, jitter: jitter, delayMs: 30);

            foreach (char ch in text)
            {
                PostMsgChecked(hwnd, NativeMethods.WM_CHAR, (IntPtr)(ch & 0xFFFF), IntPtr.Zero);
                Thread.Sleep(JitterMs(42, jitter, 0.35));
            }
        }
        else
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
            Thread.Sleep(JitterMs(30, jitter, 0.25));
            PressVk(hwnd, NativeMethods.VK_BACK, nofocus: false, jitter: jitter, delayMs: 30);

            foreach (char ch in text)
            {
                var k = new NativeMethods.INPUT[2];
                k[0].type = NativeMethods.INPUT_KEYBOARD;
                k[0].U.ki = new NativeMethods.KEYBDINPUT { wScan = ch, dwFlags = NativeMethods.KEYEVENTF_UNICODE };
                k[1].type = NativeMethods.INPUT_KEYBOARD;
                k[1].U.ki = new NativeMethods.KEYBDINPUT { wScan = ch, dwFlags = NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP };
                NativeMethods.SendInput(2, k, sz);
                Thread.Sleep(JitterMs(22, jitter, 0.35));
            }
        }

        if (delayMs > 0) Thread.Sleep(JitterMs(delayMs, jitter, 0.25));
    }
}
