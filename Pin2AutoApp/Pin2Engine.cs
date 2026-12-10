using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace FcoPin2Auto;

internal readonly record struct GameWindowInfo(
    IntPtr Hwnd,
    uint ProcessId,
    int ClientWidth,
    int ClientHeight,
    bool IsMinimized,
    bool RequiresAdminWarning);

internal sealed class Pin2Engine
{
    // Exact base 1280x720 coordinates extracted from FFZik.dll @ 0x38ded & 0x38f94
    public const double BaseWidth = 1280.0;
    public const double BaseHeight = 720.0;

    public const int RoiBaseX1 = 606; // 0x25e
    public const int RoiBaseY1 = 340; // 0x154
    public const int RoiBaseX2 = 891; // 0x37b
    public const int RoiBaseY2 = 465; // 0x1d1

    public const int KeyBaseX0 = 640; // 0x280
    public const int KeyBaseY0 = 375; // 0x177
    public const int KeyBasePitch = 55; // 0x37

    public const int ClearBaseX = 836; // 0x344
    public const int ClearBaseY = 326; // 0x146

    public static bool IsCurrentProcessAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(id);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool IsProcessElevated(uint pid)
    {
        IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero)
            return true; // Access denied usually implies elevated target when we are standard user
        try
        {
            if (!NativeMethods.OpenProcessToken(hProc, NativeMethods.TOKEN_QUERY, out IntPtr hTok))
                return false;
            try
            {
                if (NativeMethods.GetTokenInformation(hTok, NativeMethods.TokenElevation, out int elev, sizeof(int), out _))
                    return elev != 0;
                return false;
            }
            finally
            {
                NativeMethods.CloseHandle(hTok);
            }
        }
        finally
        {
            NativeMethods.CloseHandle(hProc);
        }
    }

    public static GameWindowInfo? FindGameWindow()
    {
        IntPtr hwnd = NativeMethods.FindWindowW("FIFAKC", null);
        if (hwnd == IntPtr.Zero)
        {
            // Fallback: locate visible main window belonging to fczf.exe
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

    /// <summary>
    /// Maps FFZik's 1280x720 Scaleform coordinates to game client pixels (preserving 16:9 viewport).
    /// </summary>
    public static Point BaseToClient(double baseX, double baseY, int clientW, int clientH, int offsetX = 0, int offsetY = 0)
    {
        const double targetAspect = BaseWidth / BaseHeight;
        double curAspect = (double)clientW / Math.Max(1, clientH);

        double vpW, vpH, padX, padY;
        if (curAspect > targetAspect + 0.001)
        {
            vpH = clientH;
            vpW = vpH * targetAspect;
            padX = (clientW - vpW) * 0.5;
            padY = 0.0;
        }
        else if (curAspect < targetAspect - 0.001)
        {
            vpW = clientW;
            vpH = vpW / targetAspect;
            padX = 0.0;
            padY = (clientH - vpH) * 0.5;
        }
        else
        {
            vpW = clientW;
            vpH = clientH;
            padX = 0.0;
            padY = 0.0;
        }

        int cx = (int)Math.Round(padX + (baseX + offsetX) * vpW / BaseWidth);
        int cy = (int)Math.Round(padY + (baseY + offsetY) * vpH / BaseHeight);
        return new Point(cx, cy);
    }

    public static Rectangle GetKeypadClientRect(int clientW, int clientH, int offsetX = 0, int offsetY = 0)
    {
        Point p1 = BaseToClient(RoiBaseX1, RoiBaseY1, clientW, clientH, offsetX, offsetY);
        Point p2 = BaseToClient(RoiBaseX2, RoiBaseY2, clientW, clientH, offsetX, offsetY);
        int x = Math.Clamp(p1.X, 0, Math.Max(0, clientW - 2));
        int y = Math.Clamp(p1.Y, 0, Math.Max(0, clientH - 2));
        int w = Math.Clamp(p2.X - x + 1, 2, Math.Max(2, clientW - x));
        int h = Math.Clamp(p2.Y - y + 1, 2, Math.Max(2, clientH - y));
        return new Rectangle(x, y, w, h);
    }

    public static Bitmap? CaptureKeypadRoi(GameWindowInfo game, CaptureMode mode, int offsetX, int offsetY,
        out Rectangle clientRoi, out string usedMethod)
    {
        clientRoi = GetKeypadClientRect(game.ClientWidth, game.ClientHeight, offsetX, offsetY);
        usedMethod = string.Empty;

        if (game.IsMinimized || game.ClientWidth < 320 || game.ClientHeight < 200)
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

        // Auto fallback chain: PrintWindow (works occluded) -> WindowDC (FFZik native) -> DesktopDC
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
                bool ok = NativeMethods.BitBlt(dstDc, 0, 0, clientRoi.Width, clientRoi.Height,
                    srcDc, clientRoi.X, clientRoi.Y, NativeMethods.SRCCOPY);
                if (!ok)
                {
                    bmp.Dispose();
                    return null;
                }
            }
            finally
            {
                g.ReleaseHdc(dstDc);
            }
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            return null;
        }
        finally
        {
            NativeMethods.ReleaseDC(hwnd, srcDc);
        }
    }

    private static Bitmap? CaptureViaPrintWindow(IntPtr hwnd, Rectangle clientRoi)
    {
        if (!NativeMethods.GetWindowRect(hwnd, out var winRect))
            return null;
        if (winRect.Width <= 0 || winRect.Height <= 0)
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
            finally
            {
                g.ReleaseHdc(hdc);
            }
        }

        var crop = new Rectangle(clientOffX + clientRoi.X, clientOffY + clientRoi.Y,
            clientRoi.Width, clientRoi.Height);
        crop.Intersect(new Rectangle(0, 0, fullWin.Width, fullWin.Height));
        if (crop.Width < 10 || crop.Height < 10)
            return null;

        return fullWin.Clone(crop, PixelFormat.Format32bppArgb);
    }

    private static Bitmap? CaptureViaDesktopDc(IntPtr hwnd, Rectangle clientRoi)
    {
        var pt = new NativeMethods.POINT { X = clientRoi.X, Y = clientRoi.Y };
        if (!NativeMethods.ClientToScreen(hwnd, ref pt))
            return null;

        IntPtr deskDc = NativeMethods.GetDC(IntPtr.Zero);
        if (deskDc == IntPtr.Zero) return null;

        var bmp = new Bitmap(clientRoi.Width, clientRoi.Height, PixelFormat.Format32bppArgb);
        try
        {
            using Graphics g = Graphics.FromImage(bmp);
            IntPtr dstDc = g.GetHdc();
            try
            {
                bool ok = NativeMethods.BitBlt(dstDc, 0, 0, clientRoi.Width, clientRoi.Height,
                    deskDc, pt.X, pt.Y, NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT);
                if (!ok)
                {
                    bmp.Dispose();
                    return null;
                }
            }
            finally
            {
                g.ReleaseHdc(dstDc);
            }
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            return null;
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, deskDc);
        }
    }

    private static bool HasVisibleContent(Bitmap bmp)
    {
        int w = bmp.Width;
        int h = bmp.Height;
        int stepX = Math.Max(1, w / 16);
        int stepY = Math.Max(1, h / 8);
        int nonBlack = 0;

        for (int y = 0; y < h; y += stepY)
        {
            for (int x = 0; x < w; x += stepX)
            {
                Color c = bmp.GetPixel(x, y);
                if (c.R > 8 || c.G > 8 || c.B > 8)
                {
                    nonBlack++;
                    if (nonBlack >= 4) return true;
                }
            }
        }
        return false;
    }

    public static bool ClickClientPoint(IntPtr hwnd, Point clientPt, ClickMode mode, int holdMs)
    {
        if (mode == ClickMode.PostMessageNofocus)
        {
            IntPtr lParam = (IntPtr)(((clientPt.Y & 0xFFFF) << 16) | (clientPt.X & 0xFFFF));
            NativeMethods.PostMessageW(hwnd, NativeMethods.WM_MOUSEMOVE, IntPtr.Zero, lParam);
            Thread.Sleep(15);
            bool okDown = NativeMethods.PostMessageW(hwnd, NativeMethods.WM_LBUTTONDOWN, (IntPtr)1, lParam);
            if (holdMs > 0) Thread.Sleep(holdMs);
            bool okUp = NativeMethods.PostMessageW(hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, lParam);
            return okDown && okUp;
        }
        else
        {
            var screenPt = new NativeMethods.POINT { X = clientPt.X, Y = clientPt.Y };
            if (!NativeMethods.ClientToScreen(hwnd, ref screenPt))
                return false;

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
            moveDown[1].U.mi = new NativeMethods.MOUSEINPUT
            {
                dwFlags = NativeMethods.MOUSEEVENTF_LEFTDOWN
            };

            uint sent1 = NativeMethods.SendInput(2, moveDown, sz);
            if (holdMs > 0) Thread.Sleep(holdMs);

            var up = new NativeMethods.INPUT[1];
            up[0].type = NativeMethods.INPUT_MOUSE;
            up[0].U.mi = new NativeMethods.MOUSEINPUT
            {
                dwFlags = NativeMethods.MOUSEEVENTF_LEFTUP
            };
            uint sent2 = NativeMethods.SendInput(1, up, sz);

            NativeMethods.SetCursorPos(oldPos.X, oldPos.Y);
            return sent1 == 2 && sent2 == 1;
        }
    }

    public static Point ResolveDigitClickPoint(GameWindowInfo game, Rectangle clientRoi, KeypadOcrResult ocr,
        int slotIndex, bool useDetectedBoxCenter, int offsetX, int offsetY)
    {
        if (useDetectedBoxCenter && slotIndex >= 0 && slotIndex < ocr.Boxes.Count)
        {
            DigitBox b = ocr.Boxes[slotIndex];
            return new Point(
                clientRoi.X + (int)Math.Round(b.CenterX),
                clientRoi.Y + (int)Math.Round(b.CenterY));
        }

        // Exact FFZik.dll @ 0x39062..0x390e7 grid formula
        int col = slotIndex % 5;
        int row = slotIndex / 5;
        double bx = KeyBaseX0 + col * KeyBasePitch;
        double by = KeyBaseY0 + row * KeyBasePitch;
        return BaseToClient(bx, by, game.ClientWidth, game.ClientHeight, offsetX, offsetY);
    }

    /// <summary>
    /// Draws recognized boxes and digit labels onto a copy of the ROI bitmap for live UI preview.
    /// </summary>
    public static Bitmap RenderPreview(Bitmap rawRoi, KeypadOcrResult ocr)
    {
        var annotated = new Bitmap(rawRoi.Width, rawRoi.Height, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(annotated);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawImageUnscaled(rawRoi, 0, 0);

        using var boxPen = new Pen(ocr.IsValidKeypad ? Color.FromArgb(220, 46, 213, 115) : Color.FromArgb(220, 255, 165, 2), 2f);
        using var font = new Font("Consolas", Math.Max(9f, rawRoi.Height / 11f), FontStyle.Bold);
        using var bgBrush = new SolidBrush(Color.FromArgb(190, 15, 23, 42));
        using var fgBrush = new SolidBrush(ocr.IsValidKeypad ? Color.FromArgb(80, 250, 123) : Color.FromArgb(255, 200, 60));

        for (int i = 0; i < ocr.Boxes.Count; i++)
        {
            DigitBox b = ocr.Boxes[i];
            g.DrawRectangle(boxPen, b.X0, b.Y0, b.Width, b.Height);

            string label = i < ocr.AssignedDigits.Length ? ocr.AssignedDigits[i].ToString() : "?";
            SizeF sz = g.MeasureString(label, font);
            float tx = Math.Max(0, b.X0);
            float ty = Math.Max(0, b.Y0 - sz.Height);
            g.FillRectangle(bgBrush, tx, ty, sz.Width, sz.Height);
            g.DrawString(label, font, fgBrush, tx, ty);
        }

        return annotated;
    }

    /// <summary>
    /// Enters the full PIN2 sequence, re-capturing and re-OCRing before every single digit
    /// (matches FFZik.dll's per-digit OCR loop, safe against reshuffled keypads).
    /// </summary>
    public static (bool success, string message) EnterPinSequence(
        string pin,
        AppConfig cfg,
        CancellationToken ct,
        Action<string> log,
        Action<Bitmap, KeypadOcrResult>? onPreview = null)
    {
        if (string.IsNullOrEmpty(pin) || !pin.All(char.IsDigit))
            return (false, "Mã PIN2 không hợp lệ (chỉ nhập số 0-9).");

        for (int step = 0; step < pin.Length; step++)
        {
            ct.ThrowIfCancellationRequested();
            int targetDigit = pin[step] - '0';

            GameWindowInfo? game = FindGameWindow();
            if (game == null || game.Value.IsMinimized)
                return (false, $"Mất cửa sổ FC Online ở bước {step + 1}/{pin.Length}.");

            KeypadOcrResult? ocr = null;
            Rectangle roiRect = default;
            string capMethod = string.Empty;

            // Allow up to 3 quick retries per digit in case of frame transition/blink
            for (int tries = 0; tries < 3; tries++)
            {
                ct.ThrowIfCancellationRequested();
                using Bitmap? roi = CaptureKeypadRoi(game.Value, cfg.CaptureMode, cfg.RoiOffsetX, cfg.RoiOffsetY,
                    out roiRect, out capMethod);
                if (roi == null)
                {
                    Thread.Sleep(80);
                    continue;
                }

                ocr = DigitOcr.RecognizeKeypad(roi);
                onPreview?.Invoke(RenderPreview(roi, ocr), ocr);

                if (ocr.IsValidKeypad)
                    break;

                Thread.Sleep(100);
            }

            if (ocr == null || !ocr.IsValidKeypad)
                return (false, $"Không nhận diện được bàn phím PIN2 ở số thứ {step + 1} ({ocr?.Reason ?? "capture fail"}).");

            int slot = Array.IndexOf(ocr.AssignedDigits, targetDigit);
            if (slot < 0)
                return (false, $"Không tìm thấy phím số ở bước {step + 1}.");

            Point clickPt = ResolveDigitClickPoint(game.Value, roiRect, ocr, slot,
                cfg.UseDetectedBoxCenter, cfg.RoiOffsetX, cfg.RoiOffsetY);

            bool clicked = ClickClientPoint(game.Value.Hwnd, clickPt, cfg.ClickMode, cfg.ClickHoldMs);
            if (!clicked)
                return (false, $"Click thất bại ở số thứ {step + 1} (thử chạy quyền Admin nếu game chạy Admin).");

            log($"[{step + 1}/{pin.Length}] Nhấn ô #{slot + 1} (hàng {slot / 5 + 1}, cột {slot % 5 + 1}) @ ({clickPt.X},{clickPt.Y}) [{capMethod}]");

            if (step + 1 < pin.Length)
                Thread.Sleep(Math.Max(50, cfg.DigitDelayMs));
        }

        return (true, $"Đã nhập xong {pin.Length} số PIN2.");
    }
}
