using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FcoTool;

internal static class Pin2Engine
{
    public const double BaseWidth = 1280.0;
    public const double BaseHeight = 720.0;

    public const int RoiBaseX1 = 606; // 0x25e
    public const int RoiBaseY1 = 340; // 0x154
    public const int RoiBaseX2 = 891; // 0x37b
    public const int RoiBaseY2 = 465; // 0x1d1

    public const int KeyBaseX0 = 640; // 0x280
    public const int KeyBaseY0 = 375; // 0x177
    public const int KeyBasePitch = 55; // 0x37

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

    public static Bitmap? CaptureKeypadRoi(GameWindowInfo game, Pin2Config cfg, out Rectangle clientRoi, out string usedMethod)
    {
        clientRoi = GetKeypadClientRect(game.ClientWidth, game.ClientHeight, cfg.RoiOffsetX, cfg.RoiOffsetY);
        return GameWindow.CaptureRegion(game, clientRoi, cfg.CaptureMode, out usedMethod);
    }

    public static Point ResolveDigitClickPoint(GameWindowInfo game, Rectangle clientRoi, KeypadOcrResult ocr,
        int slotIndex, Pin2Config cfg)
    {
        if (cfg.UseDetectedBoxCenter && slotIndex >= 0 && slotIndex < ocr.Boxes.Count)
        {
            DigitBox b = ocr.Boxes[slotIndex];
            return new Point(
                clientRoi.X + (int)Math.Round(b.CenterX),
                clientRoi.Y + (int)Math.Round(b.CenterY));
        }

        int col = slotIndex % 5;
        int row = slotIndex / 5;
        return BaseToClient(KeyBaseX0 + col * KeyBasePitch, KeyBaseY0 + row * KeyBasePitch,
            game.ClientWidth, game.ClientHeight, cfg.RoiOffsetX, cfg.RoiOffsetY);
    }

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

    public static (bool success, string message) EnterPinSequence(
        string pin,
        AppConfig cfg,
        CancellationToken ct,
        Action<string> log,
        Action<Bitmap, KeypadOcrResult>? onPreview = null)
    {
        if (string.IsNullOrEmpty(pin) || !pin.All(char.IsDigit))
            return (false, "Mã PIN2 không hợp lệ (chỉ nhập số 0-9).");

        Pin2Config pcfg = cfg.Pin2;

        for (int step = 0; step < pin.Length; step++)
        {
            ct.ThrowIfCancellationRequested();
            int targetDigit = pin[step] - '0';

            GameWindowInfo? game = GameWindow.Find(cfg.Coords.WindowTitleSubstr);
            if (game == null || game.Value.IsMinimized)
                return (false, $"Mất cửa sổ FC Online ở bước {step + 1}/{pin.Length}.");

            KeypadOcrResult? ocr = null;
            Rectangle roiRect = default;
            string capMethod = string.Empty;

            for (int tries = 0; tries < 3; tries++)
            {
                ct.ThrowIfCancellationRequested();
                using Bitmap? roi = CaptureKeypadRoi(game.Value, pcfg, out roiRect, out capMethod);
                if (roi == null)
                {
                    Thread.Sleep(80);
                    continue;
                }

                ocr = DigitOcr.RecognizeKeypad(roi);
                onPreview?.Invoke(RenderPreview(roi, ocr), ocr);

                if (ocr.IsValidKeypad) break;
                Thread.Sleep(100);
            }

            if (ocr == null || !ocr.IsValidKeypad)
                return (false, $"Không nhận diện được bàn phím PIN2 ở số thứ {step + 1} ({ocr?.Reason ?? "capture fail"}).");

            int slot = Array.IndexOf(ocr.AssignedDigits, targetDigit);
            if (slot < 0)
                return (false, $"Không tìm thấy phím số ở bước {step + 1}.");

            Point clickPt = ResolveDigitClickPoint(game.Value, roiRect, ocr, slot, pcfg);
            bool jitter = cfg.Coords.HumanJitter;
            bool clicked = GameWindow.ClickClient(game.Value.Hwnd, clickPt.X, clickPt.Y,
                pcfg.ClickMode, pcfg.ClickHoldMs, 0, jitter: jitter, pxJitter: 2, restoreCursor: true);
            if (!clicked)
                return (false, $"Click thất bại ở số thứ {step + 1} (nếu game chạy Admin, bấm nút Chạy Admin).");

            log($"[PIN2 {step + 1}/{pin.Length}] Nhấn ô #{slot + 1} (hàng {slot / 5 + 1}, cột {slot % 5 + 1}) @ ({clickPt.X},{clickPt.Y}) [{capMethod}]");

            if (step + 1 < pin.Length)
                Thread.Sleep(GameWindow.JitterMs(Math.Max(60, pcfg.DigitDelayMs), jitter, 0.30));
        }

        return (true, $"Đã nhập xong {pin.Length} số PIN2.");
    }
}
