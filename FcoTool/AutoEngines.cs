using System.Drawing;
using System.Drawing.Imaging;

namespace FcoTool;

/// <summary>
/// Port of AutoUpgradeTool engine.py: FodderBuyerEngine (Mua Phôi) and UpgradeEngine (Nâng Cấp),
/// hardened with Nofocus PostMessage input (does not hijack cursor or window focus),
/// pixel/timing jitter, and natural micro-breaks.
/// </summary>
internal static class AutoEngines
{
    private static bool SleepCancel(int ms, CancellationToken ct, bool jitter = true)
    {
        int actual = GameWindow.JitterMs(ms, jitter, 0.25);
        if (actual <= 0) return !ct.IsCancellationRequested;
        return !ct.WaitHandle.WaitOne(actual);
    }

    private static bool ClickPt(IntPtr hwnd, int[] pt, CoordsConfig c, int delayMs)
    {
        if (pt.Length < 2) return false;
        ClickMode mode = c.NofocusInput ? ClickMode.PostMessageNofocus : ClickMode.SendInputMouse;
        return GameWindow.ClickClient(hwnd, pt[0], pt[1], mode,
            holdMs: 36, afterMs: delayMs, jitter: c.HumanJitter, pxJitter: 3, restoreCursor: false);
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
        if (!c.NofocusInput)
            GameWindow.Focus(hwnd);
        onStatus($"Mua phôi: 0/{targetQty} ({(c.NofocusInput ? "Nofocus" : "Focus")})");

        log($"[MuaPhôi] Thiết lập filter OVR {ovrMin}-{ovrMax}, max {fcfg.MaxPriceBp:N0} BP [{(c.NofocusInput ? "Nofocus" : "SendInput")}]");
        if (!ClickPt(hwnd, c.PtMarketSearchTab, c, d))
        {
            log("[MuaPhôi] Click bị chặn (UIPI) — bấm nút Chạy Admin nếu game chạy Admin.");
            return 0;
        }
        if (!SleepCancel(d, ct, c.HumanJitter)) return 0;

        ClickPt(hwnd, c.PtMarketOvrMin, c, 90);
        GameWindow.ClearAndType(hwnd, ovrMin.ToString(), c.NofocusInput, c.HumanJitter, 90);

        ClickPt(hwnd, c.PtMarketOvrMax, c, 90);
        GameWindow.ClearAndType(hwnd, ovrMax.ToString(), c.NofocusInput, c.HumanJitter, 90);

        if (fcfg.MaxPriceBp > 0)
        {
            ClickPt(hwnd, c.PtMarketMaxPrice, c, 90);
            GameWindow.ClearAndType(hwnd, fcfg.MaxPriceBp.ToString(), c.NofocusInput, c.HumanJitter, 90);
        }

        ClickPt(hwnd, c.PtMarketSearchBtn, c, d + 300);
        if (!SleepCancel(320, ct, c.HumanJitter)) return 0;

        int nextBreakAt = Random.Shared.Next(8, 15);
        int loopCount = 0;

        while (!ct.IsCancellationRequested && bought < targetQty)
        {
            game = GameWindow.Find(c.WindowTitleSubstr);
            if (game == null) { log("[MuaPhôi] Mất cửa sổ game -> DỪNG."); break; }
            hwnd = game.Value.Hwnd;

            using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, c.CaptureMethod);
            if (frame == null)
            {
                log("[MuaPhôi] Capture thất bại, thử lại...");
                if (!SleepCancel(500, ct, c.HumanJitter)) break;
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
                ClickPt(hwnd, c.PtMarketSearchBtn, c, d + 250);
                if (!SleepCancel(fcfg.TickMs, ct, c.HumanJitter)) break;
                continue;
            }

            ClickPt(hwnd, c.PtMarketFirstRow, c, d);
            if (ct.IsCancellationRequested) break;
            ClickPt(hwnd, c.PtMarketBuyBtn, c, d);
            if (ct.IsCancellationRequested) break;
            ClickPt(hwnd, c.PtMarketBuyConfirm, c, d);
            GameWindow.PressVk(hwnd, NativeMethods.VK_RETURN, c.NofocusInput, c.HumanJitter, 110);

            bought++;
            loopCount++;
            log($"[MuaPhôi] Đã đặt mua phôi #{bought}/{targetQty} (OCR giá='{rawPrice}')");
            onStatus($"Mua phôi: {bought}/{targetQty}");

            if (c.HumanJitter && loopCount >= nextBreakAt && bought < targetQty)
            {
                int pauseMs = Random.Shared.Next(1200, 3200);
                log($"[MuaPhôi] Nghỉ nhịp người {pauseMs}ms...");
                if (!SleepCancel(pauseMs, ct, jitter: false)) break;
                loopCount = 0;
                nextBreakAt = Random.Shared.Next(8, 15);
            }
            else if (!SleepCancel(fcfg.TickMs, ct, c.HumanJitter))
            {
                break;
            }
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
        if (!c.NofocusInput)
            GameWindow.Focus(hwnd);

        int attempts = 0;
        int missStreak = 0;
        int nextBreakAt = Random.Shared.Next(7, 13);
        int actionsSinceBreak = 0;
        bool sortApplied = false;

        onStatus($"Nâng cấp: +? (lần 0, {(c.NofocusInput ? "Nofocus" : "Focus")})");
        log($"[NângCấp] Bắt đầu Auto Nâng Cấp → mục tiêu +{ucfg.TargetLevel} | Sắp xếp: {ucfg.FodderSortMode} [{(c.NofocusInput ? "Nofocus không chiếm chuột" : "SendInput")}]");

        while (!ct.IsCancellationRequested)
        {
            game = GameWindow.Find(c.WindowTitleSubstr);
            if (game == null) { log("[NângCấp] Mất cửa sổ game -> DỪNG."); break; }
            hwnd = game.Value.Hwnd;

            using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, c.CaptureMethod);
            if (frame == null)
            {
                log("[NângCấp] Capture thất bại, chờ 500ms...");
                if (!SleepCancel(500, ct, c.HumanJitter)) break;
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
                if (!SleepCancel(ucfg.TickMs, ct, c.HumanJitter)) break;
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
                    ClickPt(hwnd, c.PtTabMarket, c, 500);
                    if (!SleepCancel(500, ct, c.HumanJitter)) break;

                    int bought = RunFodderBuyerSync(cfg, vis, ct, log, onStatus,
                        rule.OvrMin, rule.OvrMax, cfg.Fodder.Quantity);
                    if (ct.IsCancellationRequested || bought <= 0)
                    {
                        log("[NângCấp] Mua phôi không có kết quả hoặc bị dừng -> DỪNG nâng cấp.");
                        break;
                    }

                    log("[NângCấp] Quay lại giao diện Nâng cấp...");
                    ClickPt(hwnd, c.PtTabUpgrade, c, 500);
                    sortApplied = false;
                    if (!SleepCancel(500, ct, c.HumanJitter)) break;
                    continue;
                }
                else
                {
                    log("[NângCấp] Hết phôi! (Auto mua phôi đang tắt) -> DỪNG.");
                    break;
                }
            }

            // Ensure fodder list sort order (Giá / OVR Thấp đến Cao) via arrow_up.bmp check
            if (!sortApplied && !string.Equals(ucfg.FodderSortMode, "Không sắp xếp", StringComparison.OrdinalIgnoreCase))
            {
                bool byOvr = ucfg.FodderSortMode.Contains("OVR", StringComparison.OrdinalIgnoreCase);
                int[] sortPt = byOvr ? c.PtFodderSortOvr : c.PtFodderSort;
                if (sortPt.Length >= 2)
                {
                    int[] arrowRoi = { Math.Max(0, sortPt[0] - 40), Math.Max(0, sortPt[1] - 20), 80, 40 };
                    var (isAsc, aScore, _) = vis.MatchNamedTemplate(frame, "arrow_up.bmp", arrowRoi, c.Scale, 0.72);
                    if (!isAsc)
                    {
                        log($"[NângCấp] Sắp xếp phôi: {ucfg.FodderSortMode} (arrow_up={aScore:F2}) -> click cột sắp xếp");
                        ClickPt(hwnd, sortPt, c, d);
                        if (!SleepCancel(220, ct, c.HumanJitter)) break;
                    }
                    else
                    {
                        log($"[NângCấp] Đã đúng thứ tự {ucfg.FodderSortMode} (arrow_up={aScore:F2}).");
                    }
                }
                sortApplied = true;
            }

            // Select fodder slots filtered strictly by rule.OvrMin..rule.OvrMax (scrolls down if needed)
            int targetCount = Math.Clamp(rule.FodderCount, 1, 5);
            int picked = 0;
            ulong prevSig = 0;
            int stuckScrolls = 0;

            for (int page = 0; page < 20 && picked < targetCount && !ct.IsCancellationRequested; page++)
            {
                using Bitmap? scanFrame = page == 0 ? (Bitmap)frame.Clone() : GameWindow.CaptureFullClient(game.Value, c.CaptureMethod);
                if (scanFrame == null) break;

                ulong sig = VisionEngine.ComputeRoiSignature(scanFrame, c.RoiFodderList);
                if (page > 0 && sig == prevSig)
                {
                    stuckScrolls++;
                    if (stuckScrolls >= 2)
                    {
                        log("[NângCấp] Đã cuộn tới cuối danh sách phôi.");
                        break;
                    }
                }
                else
                {
                    stuckScrolls = 0;
                }
                prevSig = sig;

                List<Point> rows = vis.FindUncheckedFodderRows(scanFrame, c.Scale, 0.85);
                var seenOvrs = new List<string>(rows.Count);
                bool pickedAnyOnPage = false;

                foreach (Point pt in rows)
                {
                    if (ct.IsCancellationRequested || picked >= targetCount) break;
                    int? ovr = vis.OcrRowOvr(scanFrame, pt.Y);
                    seenOvrs.Add(ovr?.ToString() ?? "?");

                    if (ovr.HasValue && ovr.Value >= rule.OvrMin && ovr.Value <= rule.OvrMax)
                    {
                        if (!ClickPt(hwnd, new[] { pt.X, pt.Y }, c, d))
                        {
                            log("[NângCấp] Click bị chặn (UIPI) — bấm nút Chạy Admin nếu game chạy Admin.");
                            return;
                        }
                        picked++;
                        pickedAnyOnPage = true;
                        log($"[NângCấp] Chọn phôi #{picked}/{targetCount}: OVR {ovr.Value} @({pt.X},{pt.Y})");
                    }
                }

                if (!pickedAnyOnPage && rows.Count > 0)
                    log($"[NângCấp] Trang {page + 1}: OVR=[{string.Join(",", seenOvrs)}] không khớp {rule.OvrMin}-{rule.OvrMax} -> cuộn xuống...");

                if (picked < targetCount)
                {
                    double sx = scanFrame.Width / 1280.0;
                    double sy = scanFrame.Height / 720.0;
                    GameWindow.ScrollClient(hwnd, (int)Math.Round(880 * sx), (int)Math.Round(400 * sy), -360, c.NofocusInput, c.HumanJitter);
                    if (!SleepCancel(280, ct, c.HumanJitter)) break;
                }
            }
            if (ct.IsCancellationRequested) break;

            if (picked < targetCount)
            {
                if (ucfg.AutoBuyFodder)
                {
                    log($"[NângCấp] Không đủ phôi OVR {rule.OvrMin}-{rule.OvrMax} ({picked}/{targetCount}) -> chuyển sang Mua Phôi...");
                    ClickPt(hwnd, c.PtTabMarket, c, 500);
                    if (!SleepCancel(500, ct, c.HumanJitter)) break;

                    int bought = RunFodderBuyerSync(cfg, vis, ct, log, onStatus,
                        rule.OvrMin, rule.OvrMax, cfg.Fodder.Quantity);
                    if (ct.IsCancellationRequested || bought <= 0)
                    {
                        log("[NângCấp] Mua phôi không có kết quả hoặc bị dừng -> DỪNG nâng cấp.");
                        break;
                    }

                    log("[NângCấp] Quay lại giao diện Nâng cấp...");
                    ClickPt(hwnd, c.PtTabUpgrade, c, 500);
                    sortApplied = false;
                    if (!SleepCancel(500, ct, c.HumanJitter)) break;
                    continue;
                }
                else
                {
                    log($"[NângCấp] Không đủ phôi OVR {rule.OvrMin}-{rule.OvrMax} ({picked}/{targetCount}) -> DỪNG an toàn!");
                    break;
                }
            }

            // Optional BP protection fail-safe
            if (ucfg.ProtectBp && curLvl >= ucfg.ProtectBpFromLevel)
            {
                log($"[NângCấp] Mức +{curLvl} >= +{ucfg.ProtectBpFromLevel}: bật Bảo vệ BP...");
                ClickPt(hwnd, c.PtProtectBpCheckbox, c, d);
                ClickPt(hwnd, c.PtProtectBpConfirm, c, d);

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

            // Upgrade button ready RGB check (disabled 'Tiếp theo' button is flat gray ~RGB(67,71,71))
            using (Bitmap? readyFrame = GameWindow.CaptureFullClient(game.Value, c.CaptureMethod))
            {
                if (readyFrame != null && c.PtUpgradeBtn.Length >= 2)
                {
                    var (readyByTarget, seen) = VisionEngine.CheckColor(readyFrame, c.PtUpgradeBtn[0], c.PtUpgradeBtn[1],
                        c.ColorUpgradeReady.Rgb, c.ColorUpgradeReady.Tol);
                    bool isDisabledGray = Math.Abs(seen.R - 67) <= 18 && Math.Abs(seen.G - 71) <= 18 && Math.Abs(seen.B - 71) <= 18;
                    if (!readyByTarget && isDisabledGray)
                    {
                        log($"[NângCấp] Nút 'Tiếp theo' chưa sáng (RGB=({seen.R},{seen.G},{seen.B})) -> thử lại...");
                        if (!SleepCancel(ucfg.TickMs, ct, c.HumanJitter)) break;
                        continue;
                    }
                }
            }

            // Trigger upgrade directly inside game (Nofocus PostMessage)
            attempts++;
            actionsSinceBreak++;
            ClickPt(hwnd, c.PtUpgradeBtn, c, d);
            ClickPt(hwnd, c.PtUpgradeConfirm, c, d);

            if (ucfg.FastUpgradeSpace)
            {
                if (!SleepCancel(220, ct, c.HumanJitter)) break;
                GameWindow.PressVk(hwnd, NativeMethods.VK_SPACE, c.NofocusInput, c.HumanJitter, 110);
                GameWindow.PressVk(hwnd, NativeMethods.VK_SPACE, c.NofocusInput, c.HumanJitter, 110);
            }

            if (!SleepCancel(ucfg.ResultWaitMs, ct, c.HumanJitter)) break;

            // Dismiss result modal
            ClickPt(hwnd, c.PtUpgradeConfirm, c, d);
            GameWindow.PressVk(hwnd, NativeMethods.VK_SPACE, c.NofocusInput, c.HumanJitter, 120);

            if (c.HumanJitter && actionsSinceBreak >= nextBreakAt)
            {
                int pauseMs = Random.Shared.Next(1400, 3400);
                log($"[NângCấp] Nghỉ nhịp người {pauseMs}ms...");
                if (!SleepCancel(pauseMs, ct, jitter: false)) break;
                actionsSinceBreak = 0;
                nextBreakAt = Random.Shared.Next(7, 13);
            }
            else if (!SleepCancel(ucfg.TickMs, ct, c.HumanJitter))
            {
                break;
            }
        }
    }
}
