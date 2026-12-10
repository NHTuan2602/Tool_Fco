using System.Drawing;
using System.Drawing.Imaging;

namespace FcoTool;

/// <summary>
/// Port of AutoUpgradeTool engine.py: FodderBuyerEngine (Mua Phôi) and UpgradeEngine (Nâng Cấp).
/// </summary>
internal static class AutoEngines
{
    private static bool SleepCancel(int ms, CancellationToken ct)
    {
        if (ms <= 0) return !ct.IsCancellationRequested;
        return !ct.WaitHandle.WaitOne(ms);
    }

    private static bool ClickPt(IntPtr hwnd, int[] pt, int delayMs)
    {
        if (pt.Length < 2) return false;
        return GameWindow.ClickClient(hwnd, pt[0], pt[1], ClickMode.SendInputMouse,
            holdMs: 25, afterMs: delayMs, restoreCursor: false);
    }

    public static int RunFodderBuyerSync(
        AppConfig cfg,
        VisionEngine vis,
        CancellationToken ct,
        Action<string> log,
        Action<string> onStatus,
        int? overrideOvrMin = null,
        int? overrideOvrMax = null,
        int? overrideQty = null)
    {
        FodderConfig fcfg = cfg.Fodder;
        CoordsConfig c = cfg.Coords;
        int ovrMin = overrideOvrMin ?? fcfg.OvrMin;
        int ovrMax = overrideOvrMax ?? fcfg.OvrMax;
        int targetQty = overrideQty ?? fcfg.Quantity;
        int d = fcfg.ClickDelayMs;
        int bought = 0;

        GameWindowInfo? game = GameWindow.Find(c.WindowTitleSubstr);
        if (game == null || game.Value.IsMinimized)
        {
            log($"[MuaPhôi] Không tìm thấy cửa sổ game '{c.WindowTitleSubstr}'.");
            return 0;
        }

        IntPtr hwnd = game.Value.Hwnd;
        GameWindow.Focus(hwnd);
        onStatus($"Mua phôi: 0/{targetQty}");

        // Apply search filters
        log($"[MuaPhôi] Thiết lập filter OVR {ovrMin}-{ovrMax}, max {fcfg.MaxPriceBp:N0} BP");
        ClickPt(hwnd, c.PtMarketSearchTab, d);
        if (!SleepCancel(d, ct)) return 0;

        ClickPt(hwnd, c.PtMarketOvrMin, 80);
        GameWindow.ClearAndType(ovrMin.ToString(), 80);

        ClickPt(hwnd, c.PtMarketOvrMax, 80);
        GameWindow.ClearAndType(ovrMax.ToString(), 80);

        if (fcfg.MaxPriceBp > 0)
        {
            ClickPt(hwnd, c.PtMarketMaxPrice, 80);
            GameWindow.ClearAndType(fcfg.MaxPriceBp.ToString(), 80);
        }

        ClickPt(hwnd, c.PtMarketSearchBtn, d + 300);
        if (!SleepCancel(300, ct)) return 0;

        while (!ct.IsCancellationRequested && bought < targetQty)
        {
            game = GameWindow.Find(c.WindowTitleSubstr);
            if (game == null) { log("[MuaPhôi] Mất cửa sổ game -> DỪNG."); break; }

            using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, c.CaptureMethod);
            if (frame == null)
            {
                log("[MuaPhôi] Capture thất bại, thử lại...");
                if (!SleepCancel(500, ct)) break;
                continue;
            }

            string banner = vis.OcrText(frame, c.RoiMarketFullBanner).ToLowerInvariant();
            if (banner.Contains("full") || banner.Contains("limit") || banner.Contains("max") ||
                banner.Contains("đầy") || banner.Contains("day"))
            {
                log("[MuaPhôi] Kho phôi đã đầy -> DỪNG mua phôi.");
                break;
            }

            var (price, rawPrice) = vis.OcrInt(frame, c.RoiMarketFirstPrice);
            if (price.HasValue && fcfg.MaxPriceBp > 0 && price.Value > fcfg.MaxPriceBp)
            {
                log($"[MuaPhôi] Giá dòng đầu {price.Value:N0} > giới hạn {fcfg.MaxPriceBp:N0} -> refresh lại");
                ClickPt(hwnd, c.PtMarketSearchBtn, d + 250);
                if (!SleepCancel(fcfg.TickMs, ct)) break;
                continue;
            }

            ClickPt(hwnd, c.PtMarketFirstRow, d);
            if (ct.IsCancellationRequested) break;
            ClickPt(hwnd, c.PtMarketBuyBtn, d);
            if (ct.IsCancellationRequested) break;
            ClickPt(hwnd, c.PtMarketBuyConfirm, d);
            GameWindow.PressVk(NativeMethods.VK_RETURN, 100);

            bought++;
            log($"[MuaPhôi] Đã đặt mua phôi #{bought}/{targetQty} (OCR giá='{rawPrice}')");
            onStatus($"Mua phôi: {bought}/{targetQty}");

            if (!SleepCancel(fcfg.TickMs, ct)) break;
        }

        log($"[MuaPhôi] Hoàn tất: {bought}/{targetQty} phôi.");
        return bought;
    }

    public static void RunUpgradeLoop(
        AppConfig cfg,
        VisionEngine vis,
        CancellationToken ct,
        Action<string> log,
        Action<string> onStatus)
    {
        UpgradeConfig ucfg = cfg.Upgrade;
        CoordsConfig c = cfg.Coords;
        int d = ucfg.ClickDelayMs;

        GameWindowInfo? game = GameWindow.Find(c.WindowTitleSubstr);
        if (game == null || game.Value.IsMinimized)
        {
            log($"[NângCấp] Không tìm thấy cửa sổ game '{c.WindowTitleSubstr}'.");
            return;
        }

        IntPtr hwnd = game.Value.Hwnd;
        GameWindow.Focus(hwnd);
        int attempts = 0;
        int missStreak = 0;
        onStatus($"Nâng cấp: +? (lần 0)");
        log($"[NângCấp] Bắt đầu Auto Nâng Cấp → mục tiêu +{ucfg.TargetLevel}");

        while (!ct.IsCancellationRequested)
        {
            game = GameWindow.Find(c.WindowTitleSubstr);
            if (game == null) { log("[NângCấp] Mất cửa sổ game -> DỪNG."); break; }
            hwnd = game.Value.Hwnd;

            using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, c.CaptureMethod);
            if (frame == null)
            {
                log("[NângCấp] Capture thất bại, chờ 500ms...");
                if (!SleepCancel(500, ct)) break;
                continue;
            }

            var (level, score) = vis.DetectCardLevel(frame, c.RoiCardLevel, c.Scale);
            if (!level.HasValue)
            {
                missStreak++;
                log($"[NângCấp] Không nhận diện được mức thẻ (max score={score:F2}, lần {missStreak})");
                if (missStreak >= 8)
                {
                    log("[NângCấp] Sai giao diện nâng cấp hoặc ROI/template chưa khớp -> DỪNG.");
                    break;
                }
                if (!SleepCancel(ucfg.TickMs, ct)) break;
                continue;
            }

            missStreak = 0;
            int curLvl = level.Value;
            onStatus($"Nâng cấp: +{curLvl} (lần {attempts})");

            if (curLvl >= ucfg.TargetLevel)
            {
                log($"[NângCấp] ĐẠT MỤC TIÊU +{curLvl} (target +{ucfg.TargetLevel}) -> DỪNG!");
                if (ucfg.SaveScreenshotOnTarget)
                {
                    try
                    {
                        string dir = string.IsNullOrWhiteSpace(ucfg.ScreenshotDir)
                            ? Path.Combine(AppContext.BaseDirectory, "screenshots")
                            : ucfg.ScreenshotDir;
                        Directory.CreateDirectory(dir);
                        string outPath = Path.Combine(dir, $"upgrade_plus{curLvl}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                        frame.Save(outPath, ImageFormat.Png);
                        log($"[NângCấp] Đã lưu ảnh đạt mục tiêu: {outPath}");
                    }
                    catch (Exception ex) { log($"[NângCấp] Lỗi lưu ảnh: {ex.Message}"); }
                }
                break;
            }

            LevelRule rule = cfg.GetRule(curLvl);
            log($"[NângCấp] Mức +{curLvl} (score={score:F2}) | Rule: OVR {rule.OvrMin}-{rule.OvrMax}, {rule.FodderCount} phôi");

            if (!VisionEngine.HasFodderContent(frame, c.RoiFodderList))
            {
                if (ucfg.AutoBuyFodder)
                {
                    log("[NângCấp] Hết phôi -> tự động chuyển sang Mua Phôi...");
                    ClickPt(hwnd, c.PtTabMarket, 500);
                    if (!SleepCancel(500, ct)) break;

                    int bought = RunFodderBuyerSync(cfg, vis, ct, log, onStatus,
                        rule.OvrMin, rule.OvrMax, cfg.Fodder.Quantity);
                    if (ct.IsCancellationRequested || bought <= 0)
                    {
                        log("[NângCấp] Mua phôi không có kết quả hoặc bị dừng -> DỪNG nâng cấp.");
                        break;
                    }

                    log("[NângCấp] Quay lại giao diện Nâng cấp...");
                    ClickPt(hwnd, c.PtTabUpgrade, 500);
                    if (!SleepCancel(500, ct)) break;
                    continue;
                }
                else
                {
                    log("[NângCấp] Hết phôi! (Auto mua phôi đang tắt) -> DỪNG.");
                    break;
                }
            }

            // Select fodder slots
            int count = Math.Clamp(rule.FodderCount, 1, Math.Max(1, c.PtFodderSlots.Count));
            for (int i = 0; i < count && i < c.PtFodderSlots.Count; i++)
            {
                if (ct.IsCancellationRequested) break;
                ClickPt(hwnd, c.PtFodderSlots[i], d);
            }
            if (ct.IsCancellationRequested) break;

            // Optional BP protection fail-safe
            if (ucfg.ProtectBp && curLvl >= ucfg.ProtectBpFromLevel)
            {
                log($"[NângCấp] Mức +{curLvl} >= +{ucfg.ProtectBpFromLevel}: bật Bảo vệ BP...");
                ClickPt(hwnd, c.PtProtectBpCheckbox, d);
                ClickPt(hwnd, c.PtProtectBpConfirm, d);

                using Bitmap? protFrame = GameWindow.CaptureFullClient(game.Value, c.CaptureMethod);
                if (protFrame == null) { log("[NângCấp] Không chụp được để xác nhận Bảo vệ BP -> DỪNG."); break; }

                int px = c.PtProtectBpCheckbox[0], py = c.PtProtectBpCheckbox[1];
                int[] chkRoi = { Math.Max(0, px - 25), Math.Max(0, py - 25), 50, 50 };
                var (tmplOk, tScore, _) = vis.MatchNamedTemplate(protFrame, "check.bmp", chkRoi, c.Scale, 0.75);
                var (colOk, seenCol) = VisionEngine.CheckColor(protFrame, px, py,
                    c.ColorProtectChecked.Rgb, c.ColorProtectChecked.Tol);

                if (!tmplOk && !colOk)
                {
                    log($"[NângCấp] Bảo vệ cầu thủ thất bại (check.bmp={tScore:F2}, RGB=({seenCol.R},{seenCol.G},{seenCol.B})) -> DỪNG an toàn!");
                    break;
                }
                log($"[NângCấp] Xác nhận Bảo vệ BP OK (check.bmp={tScore:F2}).");
            }

            // Upgrade button ready RGB check
            using (Bitmap? readyFrame = GameWindow.CaptureFullClient(game.Value, c.CaptureMethod))
            {
                if (readyFrame != null && c.PtUpgradeBtn.Length >= 2)
                {
                    var (ready, seen) = VisionEngine.CheckColor(readyFrame, c.PtUpgradeBtn[0], c.PtUpgradeBtn[1],
                        c.ColorUpgradeReady.Rgb, c.ColorUpgradeReady.Tol);
                    if (!ready)
                    {
                        log($"[NângCấp] Nút Nâng cấp chưa sẵn sàng (RGB=({seen.R},{seen.G},{seen.B})) -> thử lại...");
                        if (!SleepCancel(ucfg.TickMs, ct)) break;
                        continue;
                    }
                }
            }

            // Trigger upgrade
            attempts++;
            ClickPt(hwnd, c.PtUpgradeBtn, d);
            ClickPt(hwnd, c.PtUpgradeConfirm, d);

            if (ucfg.FastUpgradeSpace)
            {
                if (!SleepCancel(220, ct)) break;
                GameWindow.PressVk(NativeMethods.VK_SPACE, 100);
                GameWindow.PressVk(NativeMethods.VK_SPACE, 100);
            }

            if (!SleepCancel(ucfg.ResultWaitMs, ct)) break;

            // Dismiss result modal
            ClickPt(hwnd, c.PtUpgradeConfirm, d);
            GameWindow.PressVk(NativeMethods.VK_SPACE, 120);

            if (!SleepCancel(ucfg.TickMs, ct)) break;
        }
    }
}
