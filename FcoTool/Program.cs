using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace FcoTool;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("--selftest", StringComparison.OrdinalIgnoreCase))
            return RunSelfTest();

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }

    private static int RunSelfTest()
    {
        // 1. Test PIN2 DigitOCR (2x5 randomized keypad)
        int[] expected = { 7, 2, 9, 0, 4, 5, 1, 8, 3, 6 };
        using var kp = new Bitmap(286, 126, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(kp))
        {
            g.Clear(Color.FromArgb(238, 240, 244));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var btnBrush = new SolidBrush(Color.FromArgb(245, 246, 248));
            using var txtBrush = new SolidBrush(Color.FromArgb(28, 32, 38));
            using var font = new Font("Arial", 20f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

            for (int i = 0; i < 10; i++)
            {
                int col = i % 5, row = i / 5;
                int cx = (Pin2Engine.KeyBaseX0 - Pin2Engine.RoiBaseX1) + col * Pin2Engine.KeyBasePitch;
                int cy = (Pin2Engine.KeyBaseY0 - Pin2Engine.RoiBaseY1) + row * Pin2Engine.KeyBasePitch;
                var rect = new Rectangle(cx - 22, cy - 22, 44, 44);
                g.FillRectangle(btnBrush, rect);
                g.DrawString(expected[i].ToString(), font, txtBrush, rect, sf);
            }
        }
        KeypadOcrResult ocr = DigitOcr.RecognizeKeypad(kp);
        int pinMatches = 0;
        for (int i = 0; i < Math.Min(10, ocr.AssignedDigits.Length); i++)
            if (ocr.AssignedDigits[i] == expected[i]) pinMatches++;

        // 2. Test TM_CCOEFF_NORMED template matching
        using var scene = new Bitmap(80, 60, PixelFormat.Format32bppArgb);
        using var tmpl = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(tmpl))
        {
            g.Clear(Color.FromArgb(30, 40, 50));
            g.FillEllipse(Brushes.LimeGreen, 2, 2, 12, 12);
        }
        using (Graphics g = Graphics.FromImage(scene))
        {
            g.Clear(Color.FromArgb(15, 20, 25));
            g.DrawImageUnscaled(tmpl, 33, 21);
        }
        var (nccScore, nx, ny) = VisionEngine.MatchTemplateNcc(scene, tmpl);

        // 3. Test Tesseract55 availability if AutoMua installed
        string tessStatus = "skip";
        try
        {
            using var vis = new VisionEngine();
            using var numBmp = new Bitmap(120, 40, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(numBmp))
            {
                g.Clear(Color.FromArgb(20, 24, 30));
                using var f = new Font("Arial", 22f, FontStyle.Bold, GraphicsUnit.Pixel);
                g.DrawString("500,000", f, Brushes.White, 6, 6);
            }
            var (val, raw) = vis.OcrInt(numBmp, new[] { 0, 0, 120, 40 });
            tessStatus = $"int={val} raw='{raw}'";
        }
        catch (Exception ex) { tessStatus = $"err={ex.Message}"; }

        // 4. Verify embedded AutoMua BMP templates (45 BMPs across Scale_100/125/150)
        int embeddedBmps = typeof(Program).Assembly.GetManifestResourceNames()
            .Count(n => n.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase));

        // 5. Live FC Online screenshot verification if test_capture.png is present
        string liveCheck = "skip";
        bool liveOk = true;
        string livePath = Path.Combine(AppContext.BaseDirectory, "test_capture.png");
        if (File.Exists(livePath))
        {
            using var visLive = new VisionEngine();
            using var cap = new Bitmap(livePath);
            bool ready643 = VisionEngine.IsUpgradeScreenPixelReady(cap);
            bool blue1064 = VisionEngine.IsBlue(VisionEngine.GetPixelBase(cap, 1064, 148));
            var (lvl, lsc) = visLive.DetectCardLevelAutoMua(cap, 0.90);
            List<FodderRowInfo> rows = visLive.ScanFodderRows(cap, 0.90);
            var rowStrs = rows.Select(r => !r.HasCheck ? $"r{r.RowIndex + 1}:-" : (r.IsLocked ? $"r{r.RowIndex + 1}:LOCK" : $"r{r.RowIndex + 1}:{r.Ovr?.ToString() ?? "?"}"));
            int validOvrRows = rows.Count(r => r.HasCheck && !r.IsLocked && r.Ovr.HasValue);
            liveOk = ready643 && blue1064 && lvl == 1 && lsc >= 0.95 && validOvrRows >= 8;
            liveCheck = $"ok={liveOk} lvl=+{lvl}({lsc:F3}) ready={ready643} blue={blue1064} rows=[{string.Join(",", rowStrs)}]";
        }

        bool pass = ocr.IsValidKeypad && pinMatches == 10 && nccScore > 0.99 && nx == 33 && ny == 21 && embeddedBmps == 45 && liveOk;
        string report = $"SELFTEST pass={pass} | PIN2={pinMatches}/10 ({ocr.Reason}) | NCC={nccScore:F4}@({nx},{ny}) | TESS={tessStatus} | EMBED_BMP={embeddedBmps}/45 | LIVE={liveCheck}";
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "selftest_result.txt"), report);
        return pass ? 0 : 1;
    }
}
