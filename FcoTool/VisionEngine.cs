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

internal readonly record struct FodderRowInfo(
    int RowIndex,
    bool HasCheck,
    double CheckScore,
    int CheckBaseX,
    int CheckBaseY,
    bool IsLocked,
    int? Ovr,
    Color PortraitColor);

/// <summary>
/// 1-to-1 Vision engine matching AutoMua.exe:
/// - Exact OpenCV BGR color predicates (IsWhite, IsLightGray, IsGreen, IsBlue, ColorNear)
/// - Grayscale TM_CCOEFF_NORMED template matching for the1..the12, check, arrow_up, icon_chat
/// - 10-row fodder scanner (check.bmp + Lock pixel at (955, rowY+23) + OVR OCR at (867, rowY, 32, 39) + portrait sample at (716, 230+row*40))
/// - Tesseract55 OCR for OVR, Min/Max OVR inputs, and bought count.
/// </summary>
internal sealed class VisionEngine : IDisposable
{
    private sealed record GrayImage(int Width, int Height, byte[] Gray);

    private readonly object _lock = new();
    private Tesseract55? _tess;
    private bool _tessFailed;
    private readonly Dictionary<string, Dictionary<int, GrayImage>> _levelTemplates = new();
    private readonly Dictionary<string, Dictionary<string, GrayImage>> _miscTemplates = new();

    public string Scale { get; set; } = "Scale_100";
    public string AutoMuaRoot { get; set; } = @"C:\Program Files\AutoMua";

    // =========================================================================
    // Exact AutoMua.exe Color Predicates (decoded from 0x1400a4010..0x1400a41d0)
    // =========================================================================

    /// <summary>pred_bfbe8 (0x1400a4010): B > 150 && G > 150 && R > 150 (lock icon, BP panel, white indicators)</summary>
    public static bool IsWhite(Color c) => c.B > 150 && c.G > 150 && c.R > 150;

    /// <summary>pred_bfc18 (0x1400a4070): B > 140 && G > 140 && R > 140 (upgrade animation light-gray pixel)</summary>
    public static bool IsLightGray(Color c) => c.B > 140 && c.G > 140 && c.R > 140;

    /// <summary>pred_bfc78 (0x1400a4120): B < 150 && G > 150 && R < 100 (neon green FC Online action buttons)</summary>
    public static bool IsGreen(Color c) => c.B < 150 && c.G > 150 && c.R < 100;

    /// <summary>pred_bfca8 (0x1400a4180): B > 230 && G < 170 && R < 70 (bright blue upgrade-screen tab badge)</summary>
    public static bool IsBlue(Color c) => c.B > 230 && c.G < 170 && c.R < 70;

    public static bool ColorNear(Color c, int r, int g, int b, int tol)
        => Math.Abs(c.R - r) <= tol && Math.Abs(c.G - g) <= tol && Math.Abs(c.B - b) <= tol;

    public static bool ColorsNear(Color a, Color b, int tol = 5)
        => Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;

    public static Color GetPixelBase(Bitmap frame, int baseX, int baseY)
    {
        Point pt = GameWindow.ScalePt(frame.Width, frame.Height, baseX, baseY);
        return frame.GetPixel(pt.X, pt.Y);
    }

    public static Bitmap CropBase(Bitmap frame, int baseX, int baseY, int baseW, int baseH)
    {
        Rectangle r = GameWindow.ScaleRect(frame.Width, frame.Height, baseX, baseY, baseW, baseH);
        return frame.Clone(r, PixelFormat.Format32bppArgb);
    }

    /// <summary>
    /// Exact AutoMua.exe WaitScanLine (0x25c00): scans pixels along (x1,y1)..(x2,y2) in 1280x720 base space.
    /// </summary>
    public static (bool found, int baseX, int baseY) ScanLineBase(
        Bitmap frame, int baseX1, int baseY1, int baseX2, int baseY2, Func<Color, bool> pred)
    {
        int dx = baseX2 - baseX1;
        int dy = baseY2 - baseY1;
        int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
        int step = Math.Max(1, Math.Min(3, dist / 20));
        if (dist == 0)
        {
            Color c = GetPixelBase(frame, baseX1, baseY1);
            return (pred(c), baseX1, baseY1);
        }

        for (int i = 0; i <= dist; i += step)
        {
            int bx = baseX1 + dx * i / dist;
            int by = baseY1 + dy * i / dist;
            Color c = GetPixelBase(frame, bx, by);
            if (pred(c))
                return (true, bx, by);
        }
        return (false, 0, 0);
    }

    /// <summary>
    /// AutoMua.exe DetectLvl_85000 ready check: pixel (643, 230) matches RGB(120,120,115) or RGB(7,244,104).
    /// </summary>
    public static bool IsUpgradeScreenPixelReady(Bitmap frame)
    {
        Color c = GetPixelBase(frame, 643, 230);
        return ColorNear(c, 120, 120, 115, 18) || ColorNear(c, 7, 244, 104, 20);
    }

    public static string ResolveScaleForWidth(int clientWidth, string fallback = "Scale_100")
    {
        if (clientWidth >= 1800) return "Scale_150";
        if (clientWidth >= 1450) return "Scale_125";
        if (clientWidth >= 900) return "Scale_100";
        return fallback;
    }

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

    private static GrayImage BitmapToGrayImage(Bitmap bmp)
    {
        int w = bmp.Width;
        int h = bmp.Height;
        byte[] gray = new byte[w * h];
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
                    int dst = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        // Standard OpenCV BGR2GRAY weights: 0.114*B + 0.587*G + 0.299*R
                        int b = row[x * 4 + 0];
                        int g = row[x * 4 + 1];
                        int r = row[x * 4 + 2];
                        gray[dst + x] = (byte)((29 * b + 150 * g + 77 * r) >> 8);
                    }
                }
            }
        }
        finally { bmp.UnlockBits(data); }
        return new GrayImage(w, h, gray);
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

    private static GrayImage? LoadEmbeddedTemplate(string scale, string fileName)
    {
        var asm = typeof(VisionEngine).Assembly;
        string resName = $"FcoTool.Resources.{scale}.{fileName}";
        using Stream? stream = asm.GetManifestResourceStream(resName);
        if (stream == null) return null;
        using var bmp = new Bitmap(stream);
        return BitmapToGrayImage(bmp);
    }

    private void LoadScaleTemplates(string scale)
    {
        lock (_lock)
        {
            if (_levelTemplates.ContainsKey(scale)) return;

            var levels = new Dictionary<int, GrayImage>();
            var misc = new Dictionary<string, GrayImage>();
            string? dir = FindTemplatesDir(scale);

            for (int lvl = 1; lvl <= 12; lvl++)
            {
                string fname = $"the{lvl}.bmp";
                GrayImage? img = LoadEmbeddedTemplate(scale, fname);
                if (img == null && dir != null)
                {
                    string p = Path.Combine(dir, fname);
                    if (File.Exists(p))
                    {
                        using var bmp = new Bitmap(p);
                        img = BitmapToGrayImage(bmp);
                    }
                }
                if (img != null) levels[lvl] = img;
            }

            foreach (string name in new[] { "check.bmp", "arrow_up.bmp", "icon_chat.bmp" })
            {
                GrayImage? img = LoadEmbeddedTemplate(scale, name);
                if (img == null && dir != null)
                {
                    string p = Path.Combine(dir, name);
                    if (File.Exists(p))
                    {
                        using var bmp = new Bitmap(p);
                        img = BitmapToGrayImage(bmp);
                    }
                }
                if (img != null) misc[name] = img;
            }

            _levelTemplates[scale] = levels;
            _miscTemplates[scale] = misc;
        }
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
    /// Exact OpenCV grayscale TM_CCOEFF_NORMED (zero-mean normalized cross-correlation).
    /// Uses fast coarse+refine when search area is large (>40k px), exhaustive otherwise.
    /// </summary>
    public static (double bestScore, int bestX, int bestY) MatchTemplateNcc(Bitmap patchBmp, Bitmap tmplBmp)
    {
        return MatchTemplateGrayNcc(BitmapToGrayImage(patchBmp), BitmapToGrayImage(tmplBmp));
    }

    private static (double bestScore, int bestX, int bestY) MatchTemplateGrayNcc(GrayImage img, GrayImage tmpl)
    {
        int iw = img.Width, ih = img.Height;
        int tw = tmpl.Width, th = tmpl.Height;
        if (ih < th || iw < tw || tw <= 0 || th <= 0)
            return (-1.0, 0, 0);

        int n = tw * th;
        double meanT = 0;
        byte[] tb = tmpl.Gray;
        for (int i = 0; i < n; i++) meanT += tb[i];
        meanT /= n;

        double[] tzm = new double[n];
        double tNormSq = 0.0;
        for (int i = 0; i < n; i++)
        {
            double d = tb[i] - meanT;
            tzm[i] = d;
            tNormSq += d * d;
        }
        if (tNormSq < 1e-9) return (-1.0, 0, 0);

        int maxY = ih - th;
        int maxX = iw - tw;
        byte[] ib = img.Gray;

        double EvalAt(int ox, int oy)
        {
            double sumI = 0, sumI2 = 0, dot = 0;
            int tIdx = 0;
            for (int ty = 0; ty < th; ty++)
            {
                int rowBase = (oy + ty) * iw + ox;
                for (int tx = 0; tx < tw; tx++)
                {
                    double v = ib[rowBase + tx];
                    sumI += v;
                    sumI2 += v * v;
                    dot += v * tzm[tIdx++];
                }
            }
            double iNormSq = sumI2 - sumI * sumI / n;
            if (iNormSq < 1e-9) return -1.0;
            return dot / Math.Sqrt(tNormSq * iNormSq);
        }

        double bestScore = -1.0;
        int bestX = 0, bestY = 0;

        bool useCoarse = (long)(maxX + 1) * (maxY + 1) > 25000;
        if (useCoarse)
        {
            for (int oy = 0; oy <= maxY; oy += 2)
            {
                for (int ox = 0; ox <= maxX; ox += 2)
                {
                    double score = EvalAt(ox, oy);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = ox;
                        bestY = oy;
                    }
                }
            }
            int rx1 = Math.Max(0, bestX - 2), rx2 = Math.Min(maxX, bestX + 2);
            int ry1 = Math.Max(0, bestY - 2), ry2 = Math.Min(maxY, bestY + 2);
            for (int oy = ry1; oy <= ry2; oy++)
            {
                for (int ox = rx1; ox <= rx2; ox++)
                {
                    double score = EvalAt(ox, oy);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = ox;
                        bestY = oy;
                    }
                }
            }
        }
        else
        {
            for (int oy = 0; oy <= maxY; oy++)
            {
                for (int ox = 0; ox <= maxX; ox++)
                {
                    double score = EvalAt(ox, oy);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = ox;
                        bestY = oy;
                    }
                }
            }
        }

        return (bestScore, bestX, bestY);
    }

    /// <summary>
    /// Exact AutoMua.exe DetectCardLevel (DetectLvl_85000_c3600):
    /// Crops ScaleRect(180, 160, 150, 150), matches the1..the12.bmp in grayscale (TM_CCOEFF_NORMED).
    /// </summary>
    public (int? level, double score) DetectCardLevelAutoMua(Bitmap frame, double threshold = 0.90)
    {
        string sc = ResolveScaleForWidth(frame.Width, Scale);
        LoadScaleTemplates(sc);
        if (!_levelTemplates.TryGetValue(sc, out var map) || map.Count == 0)
            return (null, 0.0);

        using Bitmap patch = CropBase(frame, 180, 160, 150, 150);
        GrayImage patchGray = BitmapToGrayImage(patch);

        int? bestLvl = null;
        double bestScore = -1.0;
        foreach (var (lvl, tmpl) in map)
        {
            var (score, _, _) = MatchTemplateGrayNcc(patchGray, tmpl);
            if (score > bestScore)
            {
                bestScore = score;
                bestLvl = lvl;
            }
        }

        if (bestScore < threshold) return (null, bestScore);
        return (bestLvl, bestScore);
    }

    public (int? level, double score) DetectCardLevel(Bitmap frame, int[]? roi = null, string? scale = null, double threshold = 0.90)
    {
        var (lvl, sc) = DetectCardLevelAutoMua(frame, threshold);
        if (lvl.HasValue || roi == null || roi.Length < 4)
            return (lvl, sc);

        // Optional fallback to user-configured custom ROI if AutoMua ROI missed
        string s = scale ?? ResolveScaleForWidth(frame.Width, Scale);
        LoadScaleTemplates(s);
        if (!_levelTemplates.TryGetValue(s, out var map) || map.Count == 0)
            return (null, sc);

        using Bitmap patch = Crop(frame, roi);
        GrayImage patchGray = BitmapToGrayImage(patch);
        int? bestLvl = null;
        double bestScore = sc;
        foreach (var (k, tmpl) in map)
        {
            var (score, _, _) = MatchTemplateGrayNcc(patchGray, tmpl);
            if (score > bestScore) { bestScore = score; bestLvl = k; }
        }
        return bestScore >= threshold ? (bestLvl, bestScore) : (null, bestScore);
    }

    /// <summary>
    /// Exact AutoMua.exe ScanOvrMoveNext_bf380 + SampleRowColor_846c0:
    /// Scans all 10 fodder rows (row = 0..9, rowY = 210 + row * 40):
    ///   - check.bmp in (990, rowY, 134, 40) threshold 0.90
    ///   - Lock check pixel at (955, rowY + 23) via IsWhite
    ///   - OVR OCR in (867, rowY, 32, 39) clamped 1..200
    ///   - Portrait sample at (716, 230 + row * 40) for bottom-of-list detection
    /// </summary>
    public List<FodderRowInfo> ScanFodderRows(Bitmap frame, double checkThreshold = 0.90)
    {
        var rows = new List<FodderRowInfo>(10);
        string sc = ResolveScaleForWidth(frame.Width, Scale);
        LoadScaleTemplates(sc);
        _miscTemplates.TryGetValue(sc, out var misc);
        GrayImage? checkTmpl = null;
        misc?.TryGetValue("check.bmp", out checkTmpl);

        double invSx = GameWindow.BaseWidth / Math.Max(1, frame.Width);
        double invSy = GameWindow.BaseHeight / Math.Max(1, frame.Height);

        for (int row = 0; row < 10; row++)
        {
            int rowY = 210 + row * 40;
            Color portrait = GetPixelBase(frame, 716, 230 + row * 40);

            bool hasCheck = false;
            double checkScore = 0.0;
            int checkBaseX = 1085;
            int checkBaseY = rowY + 20;

            if (checkTmpl != null)
            {
                Rectangle chkRect = GameWindow.ScaleRect(frame.Width, frame.Height, 990, rowY, 134, 40);
                using Bitmap chkPatch = frame.Clone(chkRect, PixelFormat.Format32bppArgb);
                var (score, bx, by) = MatchTemplateGrayNcc(BitmapToGrayImage(chkPatch), checkTmpl);
                checkScore = score;
                if (score >= checkThreshold)
                {
                    hasCheck = true;
                    checkBaseX = (int)Math.Round((chkRect.X + bx + checkTmpl.Width / 2.0) * invSx);
                    checkBaseY = (int)Math.Round((chkRect.Y + by + checkTmpl.Height / 2.0) * invSy);
                }
            }

            if (!hasCheck)
            {
                rows.Add(new FodderRowInfo(row, false, checkScore, checkBaseX, checkBaseY, false, null, portrait));
                continue;
            }

            // Exact Lock check: pixel (955, rowY + 23) is white when padlock icon is present
            bool isLocked = IsWhite(GetPixelBase(frame, 955, rowY + 23));
            int? ovr = null;
            if (!isLocked)
                ovr = OcrSmallIntBase(frame, 867, rowY, 32, 39, 1, 200);

            rows.Add(new FodderRowInfo(row, true, checkScore, checkBaseX, checkBaseY, isLocked, ovr, portrait));
        }

        return rows;
    }

    /// <summary>
    /// Exact AutoMua.exe SortFodder check: arrow_up.bmp near column header (x + 6, y - 6, 14, 14)
    /// (padded +-3px so DPI rounding never clips template bounds).
    /// </summary>
    public (bool matched, double score) HasArrowUp(Bitmap frame, int headerBaseX, int headerBaseY, double threshold = 0.85)
    {
        string sc = ResolveScaleForWidth(frame.Width, Scale);
        LoadScaleTemplates(sc);
        if (!_miscTemplates.TryGetValue(sc, out var map) || !map.TryGetValue("arrow_up.bmp", out var tmpl))
            return (false, 0.0);

        using Bitmap patch = CropBase(frame, headerBaseX + 2, headerBaseY - 9, 22, 20);
        var (score, _, _) = MatchTemplateGrayNcc(BitmapToGrayImage(patch), tmpl);
        return (score >= threshold, score);
    }

    /// <summary>
    /// Exact AutoMua.exe fn_85ce0: checks if icon_chat.bmp sits inside active workspace (153, 93, 1007, 586).
    /// Returns center in 1280x720 base space if found.
    /// </summary>
    public (bool found, int baseX, int baseY, double score) FindChatIcon(Bitmap frame, double threshold = 0.85)
    {
        string sc = ResolveScaleForWidth(frame.Width, Scale);
        LoadScaleTemplates(sc);
        if (!_miscTemplates.TryGetValue(sc, out var map) || !map.TryGetValue("icon_chat.bmp", out var tmpl))
            return (false, 0, 0, 0.0);

        Rectangle area = GameWindow.ScaleRect(frame.Width, frame.Height, 153, 93, 1007, 586);
        using Bitmap patch = frame.Clone(area, PixelFormat.Format32bppArgb);
        var (score, bx, by) = MatchTemplateGrayNcc(BitmapToGrayImage(patch), tmpl);
        if (score < threshold)
            return (false, 0, 0, score);

        double invSx = GameWindow.BaseWidth / Math.Max(1, frame.Width);
        double invSy = GameWindow.BaseHeight / Math.Max(1, frame.Height);
        int cx = (int)Math.Round((area.X + bx + tmpl.Width / 2.0) * invSx);
        int cy = (int)Math.Round((area.Y + by + tmpl.Height / 2.0) * invSy);
        return (true, cx, cy, score);
    }

    public (bool matched, double score, Point center) MatchNamedTemplate(
        Bitmap frame, string templateName, int[]? roi = null, string? scale = null, double threshold = 0.80)
    {
        string sc = scale ?? ResolveScaleForWidth(frame.Width, Scale);
        LoadScaleTemplates(sc);
        if (!_miscTemplates.TryGetValue(sc, out var map) || !map.TryGetValue(templateName, out var tmpl))
            return (false, 0.0, Point.Empty);

        int ox = roi != null && roi.Length > 0 ? roi[0] : 0;
        int oy = roi != null && roi.Length > 1 ? roi[1] : 0;

        Bitmap? cropped = roi != null ? Crop(frame, roi) : null;
        try
        {
            var (score, bx, by) = MatchTemplateGrayNcc(BitmapToGrayImage(cropped ?? frame), tmpl);
            var center = new Point(ox + bx + tmpl.Width / 2, oy + by + tmpl.Height / 2);
            return (score >= threshold, score, center);
        }
        finally
        {
            cropped?.Dispose();
        }
    }

    private static (byte[] buf, int w, int h) PreprocessForTesseract(Bitmap patch, bool invert, int scaleFactor = 3)
    {
        int uw = Math.Max(1, patch.Width * scaleFactor);
        int uh = Math.Max(1, patch.Height * scaleFactor);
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

    /// <summary>
    /// Exact AutoMua.exe small integer OCR (OVR rows, Min/Max OVR inputs, bought count).
    /// </summary>
    public int? OcrSmallIntBase(Bitmap frame, int baseX, int baseY, int baseW, int baseH, int minVal = 1, int maxVal = 200)
    {
        Tesseract55? tess = GetTesseract();
        if (tess == null) return null;

        using Bitmap patch = CropBase(frame, baseX, baseY, baseW, baseH);
        foreach (bool inv in new[] { true, false })
        {
            var (buf, w, h) = PreprocessForTesseract(patch, inv, scaleFactor: 3);
            string txt = tess.ReadText(buf, w, h, "0123456789");
            string digits = Regex.Replace(txt, "[^0-9]", "");
            if (digits.Length > 0 && int.TryParse(digits, out int val) && val >= minVal && val <= maxVal)
                return val;
        }
        return null;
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

    public void Dispose()
    {
        lock (_lock)
        {
            _tess?.Dispose();
            _tess = null;
        }
    }
}
