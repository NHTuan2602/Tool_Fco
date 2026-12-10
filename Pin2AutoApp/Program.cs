using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace FcoPin2Auto;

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

    /// <summary>
    /// Renders a synthetic 286x126 FC Online-style 2x5 randomized numeric keypad
    /// and verifies DigitOCR segmentation + 10x257 linear model + Hungarian bijection.
    /// </summary>
    private static int RunSelfTest()
    {
        int[] expected = { 7, 2, 9, 0, 4, 5, 1, 8, 3, 6 };
        const int w = 286;
        const int h = 126;

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(238, 240, 244));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using var btnBrush = new SolidBrush(Color.FromArgb(245, 246, 248));
            using var txtBrush = new SolidBrush(Color.FromArgb(28, 32, 38));
            using var font = new Font("Arial", 20f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };

            for (int i = 0; i < 10; i++)
            {
                int col = i % 5;
                int row = i / 5;
                int cx = (Pin2Engine.KeyBaseX0 - Pin2Engine.RoiBaseX1) + col * Pin2Engine.KeyBasePitch;
                int cy = (Pin2Engine.KeyBaseY0 - Pin2Engine.RoiBaseY1) + row * Pin2Engine.KeyBasePitch;
                var rect = new Rectangle(cx - 22, cy - 22, 44, 44);
                g.FillRectangle(btnBrush, rect);
                g.DrawString(expected[i].ToString(), font, txtBrush, rect, sf);
            }
        }

        KeypadOcrResult res = DigitOcr.RecognizeKeypad(bmp);
        int rawMatches = 0;
        int assignedMatches = 0;
        for (int i = 0; i < Math.Min(10, res.RawDigits.Length); i++)
        {
            if (res.RawDigits[i] == expected[i]) rawMatches++;
            if (res.AssignedDigits[i] == expected[i]) assignedMatches++;
        }

        string report = $"SELFTEST boxes={res.Boxes.Count} thresh={res.Threshold} valid={res.IsValidKeypad} " +
                        $"raw={rawMatches}/10 assigned={assignedMatches}/10 " +
                        $"pred=[{string.Join(",", res.AssignedDigits)}] exp=[{string.Join(",", expected)}] reason={res.Reason}";
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "selftest_result.txt"), report);
        return (res.IsValidKeypad && assignedMatches == 10) ? 0 : 1;
    }
}
