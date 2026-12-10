using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FcoTool;

internal enum ClickMode
{
    PostMessageNofocus = 0,
    SendInputMouse = 1
}

internal enum CaptureMode
{
    Auto = 0,
    PrintWindow = 1,
    WindowBitBlt = 2,
    DesktopBitBlt = 3
}

internal sealed class Pin2Config
{
    public bool RememberPin { get; set; } = true;
    public string ProtectedPinBase64 { get; set; } = string.Empty;
    public ClickMode ClickMode { get; set; } = ClickMode.PostMessageNofocus;
    public CaptureMode CaptureMode { get; set; } = CaptureMode.Auto;
    public bool UseDetectedBoxCenter { get; set; } = true;
    public int PollIntervalMs { get; set; } = 250;
    public int ClickHoldMs { get; set; } = 40;
    public int DigitDelayMs { get; set; } = 160;
    public int CooldownMs { get; set; } = 4000;
    public int MaxConsecutiveAttempts { get; set; } = 1;
    public int RoiOffsetX { get; set; } = 0;
    public int RoiOffsetY { get; set; } = 0;
}

internal sealed class LevelRule
{
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("ovr_min")] public int OvrMin { get; set; } = 100;
    [JsonPropertyName("ovr_max")] public int OvrMax { get; set; } = 110;
    [JsonPropertyName("fodder_count")] public int FodderCount { get; set; } = 5;
}

internal sealed class UpgradeConfig
{
    [JsonPropertyName("target_level")] public int TargetLevel { get; set; } = 5;
    [JsonPropertyName("fast_upgrade_space")] public bool FastUpgradeSpace { get; set; } = true;
    [JsonPropertyName("protect_bp")] public bool ProtectBp { get; set; } = false;
    [JsonPropertyName("protect_bp_from_level")] public int ProtectBpFromLevel { get; set; } = 5;
    [JsonPropertyName("auto_buy_fodder")] public bool AutoBuyFodder { get; set; } = true;
    [JsonPropertyName("save_screenshot_on_target")] public bool SaveScreenshotOnTarget { get; set; } = true;
    [JsonPropertyName("fodder_sort_mode")] public string FodderSortMode { get; set; } = "Giá (Thấp đến Cao)";
    [JsonPropertyName("screenshot_dir")] public string ScreenshotDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "screenshots");
    [JsonPropertyName("tick_ms")] public int TickMs { get; set; } = 250;
    [JsonPropertyName("click_delay_ms")] public int ClickDelayMs { get; set; } = 180;
    [JsonPropertyName("result_wait_ms")] public int ResultWaitMs { get; set; } = 1800;
    [JsonPropertyName("level_rules")] public List<LevelRule> LevelRules { get; set; } = DefaultRules();

    public static List<LevelRule> DefaultRules()
    {
        var list = new List<LevelRule>(9);
        for (int lvl = 1; lvl <= 9; lvl++)
            list.Add(new LevelRule { Level = lvl, OvrMin = 100 + lvl, OvrMax = 104 + lvl, FodderCount = 5 });
        return list;
    }
}

internal sealed class FodderConfig
{
    [JsonPropertyName("ovr_min")] public int OvrMin { get; set; } = 105;
    [JsonPropertyName("ovr_max")] public int OvrMax { get; set; } = 108;
    [JsonPropertyName("max_price_bp")] public long MaxPriceBp { get; set; } = 500_000_000;
    [JsonPropertyName("quantity")] public int Quantity { get; set; } = 20;
    [JsonPropertyName("batch_qty")] public int BatchQty { get; set; } = 5;
    [JsonPropertyName("sort_mode")] public string SortMode { get; set; } = "price_asc";
    [JsonPropertyName("glxh_mode")] public bool GlxhMode { get; set; } = false;
    [JsonPropertyName("tick_ms")] public int TickMs { get; set; } = 300;
    [JsonPropertyName("click_delay_ms")] public int ClickDelayMs { get; set; } = 200;
}

internal sealed class ColorCheck
{
    [JsonPropertyName("rgb")] public int[] Rgb { get; set; } = { 40, 180, 99 };
    [JsonPropertyName("tol")] public int Tol { get; set; } = 45;
}

internal sealed class CoordsConfig
{
    [JsonPropertyName("config_version")] public int ConfigVersion { get; set; } = 4;
    [JsonPropertyName("window_title_substr")] public string WindowTitleSubstr { get; set; } = "FC ONLINE";
    [JsonPropertyName("automua_root")] public string AutoMuaRoot { get; set; } = @"C:\Program Files\AutoMua";
    [JsonPropertyName("scale")] public string Scale { get; set; } = "Scale_100";
    [JsonPropertyName("capture_method")] public string CaptureMethod { get; set; } = "print_window";
    [JsonPropertyName("nofocus_input")] public bool NofocusInput { get; set; } = true;
    [JsonPropertyName("human_jitter")] public bool HumanJitter { get; set; } = true;

    // Exact AutoMua.exe 1280x720 base coordinates (auto-scaled via ScalePt/ScaleRect to any client resolution)
    [JsonPropertyName("roi_card_level")] public int[] RoiCardLevel { get; set; } = { 180, 160, 150, 150 };
    [JsonPropertyName("roi_player_ovr")] public int[] RoiPlayerOvr { get; set; } = { 867, 210, 32, 39 };
    [JsonPropertyName("roi_success_rate")] public int[] RoiSuccessRate { get; set; } = { 295, 485, 270, 32 };
    [JsonPropertyName("roi_fodder_list")] public int[] RoiFodderList { get; set; } = { 620, 210, 504, 400 };
    [JsonPropertyName("roi_market_first_price")] public int[] RoiMarketFirstPrice { get; set; } = { 930, 285, 47, 23 };
    [JsonPropertyName("roi_market_full_banner")] public int[] RoiMarketFullBanner { get; set; } = { 460, 320, 360, 80 };

    [JsonPropertyName("pt_tab_market")] public int[] PtTabMarket { get; set; } = { 910, 110 };
    [JsonPropertyName("pt_tab_upgrade")] public int[] PtTabUpgrade { get; set; } = { 680, 110 };
    [JsonPropertyName("pt_upgrade_btn")] public int[] PtUpgradeBtn { get; set; } = { 1010, 640 };
    [JsonPropertyName("pt_upgrade_confirm")] public int[] PtUpgradeConfirm { get; set; } = { 1020, 545 };
    [JsonPropertyName("pt_protect_bp_checkbox")] public int[] PtProtectBpCheckbox { get; set; } = { 688, 636 };
    [JsonPropertyName("pt_protect_bp_confirm")] public int[] PtProtectBpConfirm { get; set; } = { 700, 570 };
    [JsonPropertyName("pt_fodder_sort")] public int[] PtFodderSort { get; set; } = { 1056, 200 };
    [JsonPropertyName("pt_fodder_sort_ovr")] public int[] PtFodderSortOvr { get; set; } = { 884, 200 };
    [JsonPropertyName("pt_fodder_sort_lock")] public int[] PtFodderSortLock { get; set; } = { 961, 200 };
    [JsonPropertyName("pt_fodder_slots")] public List<int[]> PtFodderSlots { get; set; } = new()
    {
        new[] { 1085, 270 },
        new[] { 1085, 310 },
        new[] { 1085, 350 },
        new[] { 1085, 390 },
        new[] { 1085, 430 },
    };

    [JsonPropertyName("pt_market_search_tab")] public int[] PtMarketSearchTab { get; set; } = { 320, 120 };
    [JsonPropertyName("pt_market_ovr_min")] public int[] PtMarketOvrMin { get; set; } = { 420, 210 };
    [JsonPropertyName("pt_market_ovr_max")] public int[] PtMarketOvrMax { get; set; } = { 500, 210 };
    [JsonPropertyName("pt_market_max_price")] public int[] PtMarketMaxPrice { get; set; } = { 460, 260 };
    [JsonPropertyName("pt_market_search_btn")] public int[] PtMarketSearchBtn { get; set; } = { 580, 310 };
    [JsonPropertyName("pt_market_first_row")] public int[] PtMarketFirstRow { get; set; } = { 520, 305 };
    [JsonPropertyName("pt_market_buy_btn")] public int[] PtMarketBuyBtn { get; set; } = { 1020, 620 };
    [JsonPropertyName("pt_market_buy_confirm")] public int[] PtMarketBuyConfirm { get; set; } = { 640, 460 };

    [JsonPropertyName("color_upgrade_ready")] public ColorCheck ColorUpgradeReady { get; set; } = new();
    [JsonPropertyName("color_protect_checked")] public ColorCheck ColorProtectChecked { get; set; } = new();
}

internal sealed class AppConfig
{
    public Pin2Config Pin2 { get; set; } = new();
    public UpgradeConfig Upgrade { get; set; } = new();
    public FodderConfig Fodder { get; set; } = new();
    public CoordsConfig Coords { get; set; } = new();

    public static string ConfigPath => Path.Combine(AppContext.BaseDirectory, "fco_tool_config.json");

    public LevelRule GetRule(int level)
    {
        foreach (var r in Upgrade.LevelRules)
            if (r.Level == level) return r;
        return new LevelRule { Level = level, OvrMin = Fodder.OvrMin, OvrMax = Fodder.OvrMax, FodderCount = 5 };
    }

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json);
                if (cfg != null)
                {
                    cfg.Pin2 ??= new();
                    cfg.Upgrade ??= new();
                    if (cfg.Upgrade.LevelRules == null || cfg.Upgrade.LevelRules.Count == 0)
                        cfg.Upgrade.LevelRules = UpgradeConfig.DefaultRules();
                    cfg.Fodder ??= new();
                    cfg.Coords ??= new();
                    bool isOldPlaceholder = cfg.Coords.RoiCardLevel is { Length: >= 2 }
                        && cfg.Coords.RoiCardLevel[0] == 240 && cfg.Coords.RoiCardLevel[1] == 180;
                    if (cfg.Coords.ConfigVersion < 4 || isOldPlaceholder)
                    {
                        // Auto-migrate older configs to exact AutoMua.exe 1280x720 base coordinates
                        string winTitle = cfg.Coords.WindowTitleSubstr;
                        string autoMuaRoot = cfg.Coords.AutoMuaRoot;
                        string scale = cfg.Coords.Scale;
                        string cap = cfg.Coords.CaptureMethod;
                        cfg.Coords = new CoordsConfig
                        {
                            ConfigVersion = 4,
                            WindowTitleSubstr = winTitle,
                            AutoMuaRoot = autoMuaRoot,
                            Scale = scale,
                            CaptureMethod = cap,
                            NofocusInput = true,
                            HumanJitter = true
                        };
                        if (cfg.Fodder.BatchQty < 1 || cfg.Fodder.BatchQty > 10)
                            cfg.Fodder.BatchQty = 5;
                        cfg.Save();
                    }
                    return cfg;
                }
            }
        }
        catch { }
        return new AppConfig();
    }

    public void Save()
    {
        try
        {
            var opts = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, opts), Encoding.UTF8);
        }
        catch { }
    }

    public string GetSavedPin()
    {
        if (!Pin2.RememberPin || string.IsNullOrWhiteSpace(Pin2.ProtectedPinBase64))
            return string.Empty;
        try
        {
            byte[] enc = Convert.FromBase64String(Pin2.ProtectedPinBase64);
            byte[]? dec = UnprotectBytes(enc);
            return dec != null ? Encoding.UTF8.GetString(dec) : string.Empty;
        }
        catch { return string.Empty; }
    }

    public void SetSavedPin(string pin)
    {
        if (!Pin2.RememberPin || string.IsNullOrEmpty(pin))
        {
            Pin2.ProtectedPinBase64 = string.Empty;
            return;
        }
        byte[] raw = Encoding.UTF8.GetBytes(pin);
        byte[]? enc = ProtectBytes(raw);
        Array.Clear(raw, 0, raw.Length);
        Pin2.ProtectedPinBase64 = enc != null ? Convert.ToBase64String(enc) : string.Empty;
    }

    private static byte[]? ProtectBytes(byte[] plain)
    {
        IntPtr inPtr = Marshal.AllocHGlobal(plain.Length);
        try
        {
            Marshal.Copy(plain, 0, inPtr, plain.Length);
            var inBlob = new NativeMethods.DATA_BLOB { cbData = plain.Length, pbData = inPtr };
            if (!NativeMethods.CryptProtectData(ref inBlob, "FcoTool", IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, NativeMethods.CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
                return null;
            try
            {
                byte[] res = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, res, 0, outBlob.cbData);
                return res;
            }
            finally { NativeMethods.LocalFree(outBlob.pbData); }
        }
        finally { Marshal.FreeHGlobal(inPtr); }
    }

    private static byte[]? UnprotectBytes(byte[] cipher)
    {
        IntPtr inPtr = Marshal.AllocHGlobal(cipher.Length);
        try
        {
            Marshal.Copy(cipher, 0, inPtr, cipher.Length);
            var inBlob = new NativeMethods.DATA_BLOB { cbData = cipher.Length, pbData = inPtr };
            if (!NativeMethods.CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, NativeMethods.CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
                return null;
            try
            {
                byte[] res = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, res, 0, outBlob.cbData);
                return res;
            }
            finally { NativeMethods.LocalFree(outBlob.pbData); }
        }
        finally { Marshal.FreeHGlobal(inPtr); }
    }
}
