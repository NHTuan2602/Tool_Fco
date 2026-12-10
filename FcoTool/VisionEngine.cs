using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace FcoTool;

/// <summary>
/// Direct P/Invoke wrapper for AutoMua's bundled tesseract55.dll + tessdata.
/// </summary>
internal sealed class Tesseract55 : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr FnCreate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FnDelete(IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FnInit3(IntPtr handle, byte[] dataPath, byte[] lang);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FnSetVariable(IntPtr handle, byte[] name, byte[] val);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FnSetPsm(IntPtr handle, int mode);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FnSetImage(IntPtr handle, IntPtr data, int w, int h, int bpp, int bpl);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr FnGetUtf8Text(IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FnDeleteText(IntPtr textPtr);

    private IntPtr _lib;
    private IntPtr _handle;
    private readonly FnDelete _fnDelete;
    private readonly FnSetVariable _fnSetVar;
    private readonly FnSetImage _fnSetImage;
    private readonly FnGetUtf8Text _fnGetText;
    private readonly FnDeleteText _fnDeleteText;

    public Tesseract55(string autoMuaRoot, string lang = "eng")
    {
        (string dllPath, string libsDir, string tessDataDir) = ResolvePaths(autoMuaRoot);
        if (!File.Exists(dllPath))
            throw new FileNotFoundException($"Không tìm thấy tesseract55.dll tại '{dllPath}'.");

        NativeMethods.SetDllDirectoryW(libsDir);
        _lib = NativeLibrary.Load(dllPath);

        var fnCreate = GetFn<FnCreate>("TessBaseAPICreate");
        _fnDelete = GetFn<FnDelete>("TessBaseAPIDelete");
        var fnInit3 = GetFn<FnInit3>("TessBaseAPIInit3");
        _fnSetVar = GetFn<FnSetVariable>("TessBaseAPISetVariable");
        var fnSetPsm = GetFn<FnSetPsm>("TessBaseAPISetPageSegMode");
        _fnSetImage = GetFn<FnSetImage>("TessBaseAPISetImage");
        _fnGetText = GetFn<FnGetUtf8Text>("TessBaseAPIGetUTF8Text");
        _fnDeleteText = GetFn<FnDeleteText>("TessDeleteText");

        _handle = fnCreate();
        int rc = fnInit3(_handle, ToNullUtf8(tessDataDir), ToNullUtf8(lang));
        if (rc != 0)
        {
            _fnDelete(_handle);
            _handle = IntPtr.Zero;
            throw new InvalidOperationException($"TessBaseAPIInit3 lỗi (rc={rc}), tessdata={tessDataDir}");
        }

        fnSetPsm(_handle, 7); // PSM_SINGLE_LINE
    }

    private T GetFn<T>(string name) where T : Delegate
    {
        IntPtr addr = NativeLibrary.GetExport(_lib, name);
        return Marshal.GetDelegateForFunctionPointer<T>(addr);
    }

    private static byte[] ToNullUtf8(string s)
    {
        byte[] b = Encoding.UTF8.GetBytes(s);
        byte[] z = new byte[b.Length + 1];
        Buffer.BlockCopy(b, 0, z, 0, b.Length);
        return z;
    }

    private static (string dll, string libs, string tessdata) ResolvePaths(string autoMuaRoot)
    {
        string localLibs = Path.Combine(AppContext.BaseDirectory, "libs");
        string localDll = Path.Combine(localLibs, "tesseract55.dll");
        string localData = Path.Combine(AppContext.BaseDirectory, "tessdata");
        if (File.Exists(localDll) && Directory.Exists(localData))
            return (localDll, localLibs, localData);

        string root = string.IsNullOrWhiteSpace(autoMuaRoot) ? @"C:\Program Files\AutoMua" : autoMuaRoot;
        return (
            Path.Combine(root, "libs", "tesseract55.dll"),
            Path.Combine(root, "libs"),
            Path.Combine(root, "tessdata")
        );
    }

    public string ReadText(byte[] gray, int w, int h, string? whitelist = null)
    {
        if (_handle == IntPtr.Zero) return string.Empty;

        if (whitelist != null)
            _fnSetVar(_handle, ToNullUtf8("tessedit_char_whitelist"), ToNullUtf8(whitelist));

        GCHandle pin = GCHandle.Alloc(gray, GCHandleType.Pinned);
        try
        {
            _fnSetImage(_handle, pin.AddrOfPinnedObject(), w, h, 1, w);
            IntPtr ptr = _fnGetText(_handle);
            if (ptr == IntPtr.Zero) return string.Empty;
            try
            {
                return (Marshal.PtrToStringUTF8(ptr) ?? string.Empty).Trim();
            }
            finally
            {
                _fnDeleteText(ptr);
            }
        }
        finally
        {
            pin.Free();
        }
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            _fnDelete(_handle);
            _handle = IntPtr.Zero;
        }
        if (_lib != IntPtr.Zero)
        {
            NativeLibrary.Free(_lib);
            _lib = IntPtr.Zero;
        }
    }
}

/// <summary>
/// Port of AutoUpgradeTool vision.py: template matching (TM_CCOEFF_NORMED),
/// RGB pixel color check, fodder variance check, and Tesseract55 OCR.
/// </summary>
internal sealed class VisionEngine : IDisposable
{
    private sealed record RgbImage(int Width, int Height, byte[] Bgr);

    private readonly object _lock = new();
    private Tesseract55? _tess;
    private bool _tessFailed;
    private readonly Dictionary<string, Dictionary<int, RgbImage>> _levelTemplates = new();
    private readonly Dictionary<string, Dictionary<string, RgbImage>> _miscTemplates = new();

    public string Scale { get; set; } = "Scale_100";
    public string AutoMuaRoot { get; set; } = @"C:\Program Files\AutoMua";

    public void ResetCache()
    {
        lock (_lock)
        {
            _levelTemplates.Clear();
            _miscTemplates.Clear();
            _tess?.Dispose();
            _tess = null;
            _tessFailed = false;
        }
    }

    private Tesseract55? GetTesseract()
    {
        lock (_lock)
        {
            if (_tess != null) return _tess;
            if (_tessFailed) return null;
            try
            {
                _tess = new Tesseract55(AutoMuaRoot, "eng");
                return _tess;
            }
            catch
            {
                _tessFailed = true;
                return null;
            }
        }
    }

    private static RgbImage BitmapToRgb(Bitmap bmp)
    {
        int w = bmp.Width;
        int h = bmp.Height;
        byte[] bgr = new byte[w * h * 3];
        var rect = new Rectangle(0, 0, w, h);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            unsafe
            {
                byte* scan0 = (byte*)data.Scan0;
                int stride = data.Stride;
                for (int y = 0; y < h; y++)
                {
                    byte* row = scan0 + y * stride;
                    int dst = y * w * 3;
                    for (int x = 0; x < w; x++)
                    {
                        bgr[dst + x * 3 + 0] = row[x * 4 + 0];
                        bgr[dst + x * 3 + 1] = row[x * 4 + 1];
                        bgr[dst + x * 3 + 2] = row[x * 4 + 2];
                    }
                }
            }
        }
        finally { bmp.UnlockBits(data); }
        return new RgbImage(w, h, bgr);
    }

    private string? FindTemplatesDir(string scale)
    {
        string local = Path.Combine(AppContext.BaseDirectory, "templates", scale);
        if (Directory.Exists(local)) return local;
        string root = string.IsNullOrWhiteSpace(AutoMuaRoot) ? @"C:\Program Files\AutoMua" : AutoMuaRoot;
        string automua = Path.Combine(root, "_dump", "images", scale, "templates");
        if (Directory.Exists(automua)) return automua;
        return null;
    }

    private static RgbImage? LoadEmbeddedTemplate(string scale, string fileName)
    {
        var asm = typeof(VisionEngine).Assembly;
        string resName = $"FcoTool.Resources.{scale}.{fileName}";
        using Stream? stream = asm.GetManifestResourceStream(resName);
        if (stream == null) return null;
        using var bmp = new Bitmap(stream);
        return BitmapToRgb(bmp);
    }

    private void LoadScaleTemplates(string scale)
    {
        if (_levelTemplates.ContainsKey(scale)) return;

        var levels = new Dictionary<int, RgbImage>();
        var misc = new Dictionary<string, RgbImage>();
        string? dir = FindTemplatesDir(scale);

        for (int lvl = 1; lvl <= 12; lvl++)
        {
            string fname = $"the{lvl}.bmp";
            RgbImage? img = LoadEmbeddedTemplate(scale, fname);
            if (img == null && dir != null)
            {
                string p = Path.Combine(dir, fname);
                if (File.Exists(p))
                {
                    using var bmp = new Bitmap(p);
                    img = BitmapToRgb(bmp);
                }
            }
            if (img != null) levels[lvl] = img;
        }

        foreach (string name in new[] { "check.bmp", "arrow_up.bmp", "icon_chat.bmp" })
        {
            RgbImage? img = LoadEmbeddedTemplate(scale, name);
            if (img == null && dir != null)
            {
                string p = Path.Combine(dir, name);
                if (File.Exists(p))
                {
                    using var bmp = new Bitmap(p);
                    img = BitmapToRgb(bmp);
                }
            }
            if (img != null) misc[name] = img;
        }

        _levelTemplates[scale] = levels;
        _miscTemplates[scale] = misc;
    }

    public static Bitmap Crop(Bitmap frame, int[] roi)
    {
        int x = roi.Length > 0 ? roi[0] : 0;
        int y = roi.Length > 1 ? roi[1] : 0;
        int w = roi.Length > 2 ? roi[2] : 1;
        int h = roi.Length > 3 ? roi[3] : 1;

        int x1 = Math.Clamp(x, 0, Math.Max(0, frame.Width - 1));
        int y1 = Math.Clamp(y, 0, Math.Max(0, frame.Height - 1));
        int x2 = Math.Clamp(x + w, x1 + 1, frame.Width);
        int y2 = Math.Clamp(y + h, y1 + 1, frame.Height);
        return frame.Clone(new Rectangle(x1, y1, x2 - x1, y2 - y1), PixelFormat.Format32bppArgb);
    }

    /// <summary>
    /// Exact OpenCV TM_CCOEFF_NORMED (zero-mean normalized cross-correlation over all 3 BGR channels).
    /// </summary>
    public static (double bestScore, int bestX, int bestY) MatchTemplateNcc(Bitmap patchBmp, Bitmap tmplBmp)
    {
        return MatchTemplateNcc(BitmapToRgb(patchBmp), BitmapToRgb(tmplBmp));
    }

    private static (double bestScore, int bestX, int bestY) MatchTemplateNcc(RgbImage img, RgbImage tmpl)
    {
        int iw = img.Width, ih = img.Height;
        int tw = tmpl.Width, th = tmpl.Height;
        if (ih < th || iw < tw || tw <= 0 || th <= 0)
            return (-1.0, 0, 0);

        int n = tw * th;
        // Precompute zero-mean template per channel
        double meanB = 0, meanG = 0, meanR = 0;
        for (int i = 0; i < n; i++)
        {
            meanB += tmpl.Bgr[i * 3 + 0];
            meanG += tmpl.Bgr[i * 3 + 1];
            meanR += tmpl.Bgr[i * 3 + 2];
        }
        meanB /= n; meanG /= n; meanR /= n;

        double[] tzm = new double[n * 3];
        double tNormSq = 0.0;
        for (int i = 0; i < n; i++)
        {
            double db = tmpl.Bgr[i * 3 + 0] - meanB;
            double dg = tmpl.Bgr[i * 3 + 1] - meanG;
            double dr = tmpl.Bgr[i * 3 + 2] - meanR;
            tzm[i * 3 + 0] = db;
            tzm[i * 3 + 1] = dg;
            tzm[i * 3 + 2] = dr;
            tNormSq += db * db + dg * dg + dr * dr;
        }
        if (tNormSq < 1e-9) return (-1.0, 0, 0);

        double bestScore = -1.0;
        int bestX = 0, bestY = 0;
        int maxY = ih - th;
        int maxX = iw - tw;
        byte[] ib = img.Bgr;

        for (int oy = 0; oy <= maxY; oy++)
        {
            for (int ox = 0; ox <= maxX; ox++)
            {
                double sumB = 0, sumG = 0, sumR = 0;
                double sumB2 = 0, sumG2 = 0, sumR2 = 0;
                double dot = 0;
                int tIdx = 0;

                for (int ty = 0; ty < th; ty++)
                {
                    int rowBase = ((oy + ty) * iw + ox) * 3;
                    for (int tx = 0; tx < tw; tx++)
                    {
                        int p = rowBase + tx * 3;
                        double b = ib[p + 0];
                        double g = ib[p + 1];
                        double r = ib[p + 2];
                        sumB += b; sumG += g; sumR += r;
                        sumB2 += b * b; sumG2 += g * g; sumR2 += r * r;
                        dot += b * tzm[tIdx] + g * tzm[tIdx + 1] + r * tzm[tIdx + 2];
                        tIdx += 3;
                    }
                }

                // Variance of image patch = sum(x^2) - (sum(x))^2 / n
                double iNormSq = (sumB2 - sumB * sumB / n)
                               + (sumG2 - sumG * sumG / n)
                               + (sumR2 - sumR * sumR / n);
                if (iNormSq < 1e-9) continue;

                double score = dot / Math.Sqrt(tNormSq * iNormSq);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestX = ox;
                    bestY = oy;
                }
            }
        }

        return (bestScore, bestX, bestY);
    }

    public (int? level, double score) DetectCardLevel(Bitmap frame, int[] roi, string? scale = null, double threshold = 0.78)
    {
        string sc = scale ?? Scale;
        LoadScaleTemplates(sc);
        if (!_levelTemplates.TryGetValue(sc, out var map) || map.Count == 0)
            return (null, 0.0);

        (int? bestLvl, double bestScore) ScanRoi(int[] r)
        {
            using Bitmap patch = Crop(frame, r);
            RgbImage patchRgb = BitmapToRgb(patch);
            int? lvlBest = null;
            double scBest = -1.0;
            foreach (var (lvl, tmpl) in map)
            {
                var (score, _, _) = MatchTemplateNcc(patchRgb, tmpl);
                if (score > scBest) { scBest = score; lvlBest = lvl; }
            }
            return (lvlBest, scBest);
        }

        var (bestLvl, bestScore) = ScanRoi(roi);
        if (bestScore >= threshold)
            return (bestLvl, bestScore);

        // Fallback: wider left-card zone scaled from 1280x720 so slight window/ROI drift never misses
        double sx = frame.Width / 1280.0;
        double sy = frame.Height / 720.0;
        int[] wideRoi =
        {
            (int)Math.Round(175 * sx),
            (int)Math.Round(195 * sy),
            (int)Math.Round(110 * sx),
            (int)Math.Round(95 * sy)
        };
        var (fbLvl, fbScore) = ScanRoi(wideRoi);
        if (fbScore > bestScore) { bestLvl = fbLvl; bestScore = fbScore; }

        if (bestScore < threshold) return (null, bestScore);
        return (bestLvl, bestScore);
    }

    public List<Point> FindUncheckedFodderRows(Bitmap frame, string? scale = null, double threshold = 0.85)
    {
        var results = new List<Point>();
        string sc = scale ?? Scale;
        LoadScaleTemplates(sc);
        if (!_miscTemplates.TryGetValue(sc, out var map) || !map.TryGetValue("check.bmp", out var tmpl))
            return results;

        double sx = frame.Width / 1280.0;
        double sy = frame.Height / 720.0;
        int colX = Math.Clamp((int)Math.Round(1062 * sx), 0, Math.Max(0, frame.Width - tmpl.Width - 2));
        int colW = Math.Clamp((int)Math.Round(48 * sx), tmpl.Width + 2, frame.Width - colX);
        int startY = Math.Clamp((int)Math.Round(245 * sy), 0, Math.Max(0, frame.Height - tmpl.Height - 2));
        int endY = Math.Clamp((int)Math.Round(612 * sy), startY + tmpl.Height + 2, frame.Height);
        int bandStep = Math.Max(14, (int)Math.Round(36 * sy));
        int bandH = Math.Max(tmpl.Height + 6, (int)Math.Round(42 * sy));

        for (int y = startY; y + tmpl.Height <= endY; y += bandStep)
        {
            int h = Math.Min(bandH, endY - y);
            if (h < tmpl.Height) break;
            using Bitmap band = Crop(frame, new[] { colX, y, colW, h });
            var (score, bx, by) = MatchTemplateNcc(BitmapToRgb(band), tmpl);
            if (score >= threshold)
            {
                int cx = colX + bx + tmpl.Width / 2;
                int cy = y + by + tmpl.Height / 2;
                if (results.Count == 0 || Math.Abs(cy - results[^1].Y) >= (int)Math.Round(22 * sy))
                    results.Add(new Point(cx, cy));
            }
        }
        return results;
    }

    public int? OcrRowOvr(Bitmap frame, int rowCenterY)
    {
        double sx = frame.Width / 1280.0;
        double sy = frame.Height / 720.0;
        int rx = (int)Math.Round(855 * sx);
        int rw = (int)Math.Round(56 * sx);
        int rh = (int)Math.Round(28 * sy);
        int ry = Math.Max(0, rowCenterY - rh / 2);

        var (val, _) = OcrInt(frame, new[] { rx, ry, rw, rh });
        if (val.HasValue && val.Value >= 50 && val.Value <= 160)
            return (int)val.Value;
        return null;
    }

    public static ulong ComputeRoiSignature(Bitmap frame, int[] roi)
    {
        using Bitmap patch = Crop(frame, roi);
        byte[] gray = DigitOcr.BitmapToGray(patch);
        ulong hash = 14695981039346656037UL;
        int step = Math.Max(1, gray.Length / 1024);
        for (int i = 0; i < gray.Length; i += step)
        {
            hash ^= (byte)(gray[i] >> 3);
            hash *= 1099511628211UL;
        }
        return hash;
    }

    public (bool matched, double score, Point center) MatchNamedTemplate(
        Bitmap frame, string templateName, int[]? roi = null, string? scale = null, double threshold = 0.80)
    {
        string sc = scale ?? Scale;
        LoadScaleTemplates(sc);
        if (!_miscTemplates.TryGetValue(sc, out var map) || !map.TryGetValue(templateName, out var tmpl))
            return (false, 0.0, Point.Empty);

        int ox = roi != null && roi.Length > 0 ? roi[0] : 0;
        int oy = roi != null && roi.Length > 1 ? roi[1] : 0;

        Bitmap? cropped = roi != null ? Crop(frame, roi) : null;
        try
        {
            RgbImage patchRgb = BitmapToRgb(cropped ?? frame);
            var (score, bx, by) = MatchTemplateNcc(patchRgb, tmpl);
            var center = new Point(ox + bx + tmpl.Width / 2, oy + by + tmpl.Height / 2);
            return (score >= threshold, score, center);
        }
        finally
        {
            cropped?.Dispose();
        }
    }

    public static (bool ok, Color seen) CheckColor(Bitmap frame, int x, int y, int[] rgb, int tol = 35)
    {
        if (x < 0 || y < 0 || x >= frame.Width || y >= frame.Height || rgb.Length < 3)
            return (false, Color.Black);
        Color c = frame.GetPixel(x, y);
        bool ok = Math.Abs(c.R - rgb[0]) <= tol && Math.Abs(c.G - rgb[1]) <= tol && Math.Abs(c.B - rgb[2]) <= tol;
        return (ok, c);
    }

    public static bool HasFodderContent(Bitmap frame, int[] roi, double varianceThresh = 120.0)
    {
        using Bitmap patch = Crop(frame, roi);
        byte[] gray = DigitOcr.BitmapToGray(patch);
        if (gray.Length == 0) return false;
        double mean = 0;
        for (int i = 0; i < gray.Length; i++) mean += gray[i];
        mean /= gray.Length;
        double varSum = 0;
        for (int i = 0; i < gray.Length; i++)
        {
            double d = gray[i] - mean;
            varSum += d * d;
        }
        return (varSum / gray.Length) >= varianceThresh;
    }

    private static (byte[] buf, int w, int h) PreprocessForTesseract(Bitmap patch, bool invert)
    {
        int uw = Math.Max(1, patch.Width * 3);
        int uh = Math.Max(1, patch.Height * 3);
        using var up = new Bitmap(uw, uh, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(up))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(patch, 0, 0, uw, uh);
        }

        byte[] gray = DigitOcr.BitmapToGray(up);
        byte t = DigitOcr.ComputeOtsuOnly(gray);

        const int pad = 10;
        int outW = uw + pad * 2;
        int outH = uh + pad * 2;
        byte[] outBuf = new byte[outW * outH];
        Array.Fill(outBuf, (byte)255);

        for (int y = 0; y < uh; y++)
        {
            int srcRow = y * uw;
            int dstRow = (y + pad) * outW + pad;
            for (int x = 0; x < uw; x++)
            {
                bool fg = gray[srcRow + x] > t;
                byte val = fg ? (byte)255 : (byte)0;
                if (invert) val = (byte)(255 - val);
                outBuf[dstRow + x] = val;
            }
        }

        return (outBuf, outW, outH);
    }

    public (long? value, string raw) OcrInt(Bitmap frame, int[] roi)
    {
        Tesseract55? tess = GetTesseract();
        if (tess == null) return (null, string.Empty);

        using Bitmap patch = Crop(frame, roi);
        foreach (bool inv in new[] { true, false })
        {
            var (buf, w, h) = PreprocessForTesseract(patch, inv);
            string txt = tess.ReadText(buf, w, h, "0123456789,.");
            string digits = Regex.Replace(txt, "[^0-9]", "");
            if (digits.Length > 0 && long.TryParse(digits, out long parsed))
                return (parsed, txt);
        }
        return (null, string.Empty);
    }

    public string OcrText(Bitmap frame, int[] roi)
    {
        Tesseract55? tess = GetTesseract();
        if (tess == null) return string.Empty;
        using Bitmap patch = Crop(frame, roi);
        var (buf, w, h) = PreprocessForTesseract(patch, invert: true);
        return tess.ReadText(buf, w, h, string.Empty);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _tess?.Dispose();
            _tess = null;
        }
    }
}
