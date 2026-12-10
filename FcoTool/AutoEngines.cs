using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;

namespace FcoTool;

/// <summary>
/// Exact 1-to-1 coordinate table for AutoMua.exe "Mua hàng loạt" (Normal 0x12af0 / GLXH 0x12be0),
/// all in 1280x720 base space and auto-scaled via GameWindow.ScalePt/ScaleRect.
/// </summary>
internal sealed record BulkBuyCoords(
    Point OvrMinBox,
    Point OvrMinReady,
    Point OvrMaxBox,
    Point OvrMaxReady,
    Point OvrApply,
    Point BuyBulkBtn,
    Point PriceBox,
    Point PriceReady,
    Point PriceFocused,
    Point QtyBox,
    Point QtyAlt,
    Point ConfirmPopup,
    Point NoticeOk,
    Point ResultBtn,
    Point ResultBtn2,
    Rectangle ReadMinOvrRect,
    Rectangle ReadMaxOvrRect)
{
    public static readonly BulkBuyCoords Normal = new(
        OvrMinBox: new Point(955, 298),
        OvrMinReady: new Point(984, 295),
        OvrMaxBox: new Point(1045, 298),
        OvrMaxReady: new Point(1075, 295),
        OvrApply: new Point(1100, 300),
        BuyBulkBtn: new Point(980, 637),
        PriceBox: new Point(1020, 417),
        PriceReady: new Point(880, 415),
        PriceFocused: new Point(1020, 430),
        QtyBox: new Point(1053, 478),
        QtyAlt: new Point(1078, 470),
        ConfirmPopup: new Point(675, 575),
        NoticeOk: new Point(670, 430),
        ResultBtn: new Point(650, 640),
        ResultBtn2: new Point(855, 640),
        ReadMinOvrRect: new Rectangle(930, 285, 47, 23),
        ReadMaxOvrRect: new Rectangle(1020, 285, 47, 23));

    public static readonly BulkBuyCoords Glxh = new(
        OvrMinBox: new Point(955, 288),
        OvrMinReady: new Point(984, 285),
        OvrMaxBox: new Point(1045, 288),
        OvrMaxReady: new Point(1075, 285),
        OvrApply: new Point(1110, 300),
        BuyBulkBtn: new Point(980, 629),
        PriceBox: new Point(1020, 407),
        PriceReady: new Point(880, 405),
        PriceFocused: new Point(1020, 418),
        QtyBox: new Point(1052, 468),
        QtyAlt: new Point(1080, 461),
        ConfirmPopup: new Point(670, 572),
        NoticeOk: new Point(670, 420),
        ResultBtn: new Point(650, 640),
        ResultBtn2: new Point(855, 640),
        ReadMinOvrRect: new Rectangle(930, 275, 47, 23),
        ReadMaxOvrRect: new Rectangle(1020, 275, 47, 23));
}

/// <summary>
/// 1-to-1 functional port of AutoMua.exe Upgrade Engine (StartNangCap / DetectLvl / SortFodder /
/// PickFodder / ScanOvr / DoUpgrade / ProtectBp / ResultWait) and Bulk Fodder Buyer
/// (StartMuaPhoi / BuyPhoi1 / BuyPhoi2 / BuyPhoiEnd / BuyStep), operating in Nofocus background mode.
/// </summary>
internal static class AutoEngines
{
    private static bool SleepCancel(int ms, CancellationToken ct, bool jitter = false)
    {
        int actual = jitter ? GameWindow.JitterMs(ms, true, 0.15) : ms;
        if (actual <= 0) return !ct.IsCancellationRequested;
        return !ct.WaitHandle.WaitOne(actual);
    }

    private static bool WaitPixelBase(
        GameWindowInfo game,
        CoordsConfig c,
        int baseX,
        int baseY,
        Func<Color, bool> pred,
        int timeoutMs,
        CancellationToken ct,
        int pollMs = 50)
    {
        var sw = Stopwatch.StartNew();
        while (!ct.IsCancellationRequested)
        {
            using Bitmap? frame = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (frame != null && pred(VisionEngine.GetPixelBase(frame, baseX, baseY)))
                return true;
            if (timeoutMs >= 0 && sw.ElapsedMilliseconds >= timeoutMs)
                return false;
            if (!SleepCancel(pollMs, ct)) return false;
        }
        return false;
    }

    private static (bool found, int baseX, int baseY) WaitScanLineBase(
        GameWindowInfo game,
        CoordsConfig c,
        int baseX1,
        int baseY1,
        int baseX2,
        int baseY2,
        Func<Color, bool> pred,
        int timeoutMs,
        CancellationToken ct,
        int pollMs = 50)
    {
        var sw = Stopwatch.StartNew();
        while (!ct.IsCancellationRequested)
        {
            using Bitmap? frame = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (frame != null)
            {
                var hit = VisionEngine.ScanLineBase(frame, baseX1, baseY1, baseX2, baseY2, pred);
                if (hit.found) return hit;
            }
            if (timeoutMs >= 0 && sw.ElapsedMilliseconds >= timeoutMs)
                return (false, 0, 0);
            if (!SleepCancel(pollMs, ct)) return (false, 0, 0);
        }
        return (false, 0, 0);
    }

    /// <summary>
    /// Exact AutoMua.exe fn_58380: clicks (baseX, baseY) repeatedly while pixel still matches pred.
    /// </summary>
    private static bool ClickWhileBase(
        GameWindowInfo game,
        CoordsConfig c,
        int baseX,
        int baseY,
        Func<Color, bool> pred,
        int timeoutMs,
        CancellationToken ct,
        int jx = 5,
        int jy = 0)
    {
        var sw = Stopwatch.StartNew();
        while (!ct.IsCancellationRequested)
        {
            using Bitmap? frame = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (frame != null && !pred(VisionEngine.GetPixelBase(frame, baseX, baseY)))
                return true;
            if (timeoutMs >= 0 && sw.ElapsedMilliseconds >= timeoutMs)
                return false;

            GameWindow.ClickBase(game, baseX, baseY, c.NofocusInput, jx, jy, clickCount: 1, jitter: c.HumanJitter);
            if (!SleepCancel(Random.Shared.Next(150, 280), ct)) return false;
        }
        return false;
    }

    /// <summary>
    /// Exact AutoMua.exe fn_85ce0: moves floating chat bubble out of work area (153,93,1007,586) -> (20,20).
    /// </summary>
    private static void MoveChatIconIfBlocking(
        GameWindowInfo game,
        VisionEngine vis,
        CoordsConfig c,
        CancellationToken ct,
        Action<string> log)
    {
        for (int attempt = 0; attempt < 3 && !ct.IsCancellationRequested; attempt++)
        {
            using Bitmap? frame = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (frame == null) break;
            var (found, cx, cy, score) = vis.FindChatIcon(frame, threshold: 0.85);
            if (!found) break;

            log($"[Auto] Phát hiện icon chat chắn màn hình @({cx},{cy}) score={score:F2} -> kéo ra (20,20)");
            GameWindow.DragBase(game, cx, cy, 20, 20, c.NofocusInput, stepped: true);
            if (!SleepCancel(500, ct)) break;
        }
    }

    // =========================================================================
    // AUTO NÂNG CẤP (Exact StartNangCap + PickFodder + DoUpgrade + ProtectBp)
    // =========================================================================

    public static void RunUpgradeLoop(
        AppConfig cfg,
        VisionEngine vis,
        CancellationToken ct,
        Action<string> log,
        Action<string> onStatus)
    {
        UpgradeConfig ucfg = cfg.Upgrade;
        CoordsConfig c = cfg.Coords;

        GameWindowInfo? gameOpt = GameWindow.Find(c.WindowTitleSubstr);
        if (gameOpt == null || gameOpt.Value.IsMinimized)
        {
            log($"[NângCấp] Không tìm thấy cửa sổ game '{c.WindowTitleSubstr}' hoặc đang thu nhỏ.");
            return;
        }

        if (!c.NofocusInput)
            GameWindow.Focus(gameOpt.Value.Hwnd);

        onStatus($"Nâng cấp: +? ({(c.NofocusInput ? "Nofocus" : "Focus")})");
        log($"[NângCấp] Bắt đầu Auto Nâng Cấp (AutoMua 1-1) → mục tiêu +{ucfg.TargetLevel} | Sắp xếp: {ucfg.FodderSortMode} | Bảo vệ BP: {(ucfg.ProtectBp ? $"từ +{ucfg.ProtectBpFromLevel}" : "TẮT")} [{(c.NofocusInput ? "Nofocus" : "Focus")}]");

        MoveChatIconIfBlocking(gameOpt.Value, vis, c, ct, log);
        if (!SleepCancel(200, ct)) return;

        int attempts = 0;

        while (!ct.IsCancellationRequested)
        {
            gameOpt = GameWindow.Find(c.WindowTitleSubstr);
            if (gameOpt == null || gameOpt.Value.IsMinimized)
            {
                log("[NângCấp] Mất cửa sổ game hoặc đang thu nhỏ -> DỪNG.");
                break;
            }
            GameWindowInfo game = gameOpt.Value;

            // 1. DetectCardLevel (DetectLvl_85000_c3600)
            var (curLvlOpt, lvlScore, readyFrame) = DetectLevelWithStability(game, vis, c, ct);
            using (readyFrame)
            {
                if (!curLvlOpt.HasValue || readyFrame == null)
                {
                    if (!ct.IsCancellationRequested)
                        log($"[NângCấp] Không tìm thấy mức thẻ (max score={lvlScore:F2}) hoặc sai giao diện nâng cấp -> DỪNG.");
                    break;
                }

                int curLvl = curLvlOpt.Value;
                onStatus($"Nâng cấp: +{curLvl} (lần {attempts})");

                // 2. Reset fodder scrollbar to top: exact 20 clicks at (1115, 217) + 200ms wait
                if (!GameWindow.ClickBase(game, 1115, 217, c.NofocusInput, jx: 0, jy: 3, clickCount: 20, jitter: c.HumanJitter))
                {
                    if (GameWindow.LastPostBlockedByUipi)
                    {
                        log("[NângCấp] PostMessage bị chặn (UIPI) — bấm 'Chạy quyền Admin' rồi bật lại.");
                        break;
                    }
                }
                if (!SleepCancel(200, ct)) break;

                // 3. Target check
                if (curLvl >= ucfg.TargetLevel)
                {
                    log($"[NângCấp] ✅ ĐẠT MỤC TIÊU +{curLvl} (target +{ucfg.TargetLevel}) -> DỪNG!");
                    if (ucfg.SaveScreenshotOnTarget)
                        SaveTargetScreenshot(readyFrame, curLvl, ucfg.ScreenshotDir, log);
                    break;
                }

                // 4. Rule lookup for upgrading +curLvl -> +(curLvl + 1)
                LevelRule rule = cfg.GetRule(curLvl);
                int needed = Math.Clamp(rule.FodderCount, 1, 5);
                log($"[NângCấp] Mức +{curLvl} (score={lvlScore:F3}) → lên +{curLvl + 1} | Rule: OVR {rule.OvrMin}-{rule.OvrMax}, {needed} phôi");

                // Wait for blue upgrade-list indicator at (1064, 148) (up to 10s, exact AutoMua PickFodder)
                if (!WaitPixelBase(game, c, 1064, 148, VisionEngine.IsBlue, 10000, ct, pollMs: 60))
                {
                    if (ct.IsCancellationRequested) break;
                    log("[NângCấp] Cảnh báo: điểm sẵn sàng (1064,148) chưa xanh dương, vẫn tiếp tục quét danh sách phôi...");
                }

                // 5. SortFodder (OVR / Giá / Khóa ascending via arrow_up.bmp, up to 15 tries)
                EnsureFodderSort(game, vis, c, ucfg.FodderSortMode, ct, log);
                if (ct.IsCancellationRequested) break;

                // 6. PickFodder (10-row check.bmp + Lock pixel (955, rowY+23) + OVR OCR (867, rowY, 32, 39) + scroll -10@(1115,390))
                bool pickedOk = PickFodderRows(game, vis, c, rule.OvrMin, rule.OvrMax, needed, ct, log);
                if (ct.IsCancellationRequested) break;

                // 7. Out of fodder -> optional auto switch to "Mua hàng loạt" & return to Upgrade tab
                if (!pickedOk)
                {
                    if (!ucfg.AutoBuyFodder)
                    {
                        log($"[NângCấp] Hết phôi phù hợp OVR {rule.OvrMin}-{rule.OvrMax} (cần {needed}) -> DỪNG.");
                        break;
                    }

                    log($"[NângCấp] Hết phôi OVR {rule.OvrMin}-{rule.OvrMax} -> chuyển tab Mua hàng loạt (910,110)...");
                    GameWindow.ClickBase(game, 910, 110, c.NofocusInput, jx: 5, jy: 5, clickCount: 1, jitter: c.HumanJitter);
                    if (!SleepCancel(500, ct)) break;

                    int bought = RunFodderBuyerSync(cfg, vis, ct, log, onStatus,
                        overrideOvrMin: rule.OvrMin,
                        overrideOvrMax: rule.OvrMax,
                        overrideQty: cfg.Fodder.Quantity,
                        overrideGlxh: false);

                    if (ct.IsCancellationRequested) break;

                    // Exact ReturnToUpgradeTab (0x84d70 -> 0xd6490): click (720,430) + 500ms, click (680,110) + 500ms
                    log("[NângCấp] Quay lại giao diện Nâng cấp (720,430 → 680,110)...");
                    GameWindow.ClickBase(game, 720, 430, c.NofocusInput, jx: 5, jy: 5, clickCount: 1, jitter: c.HumanJitter);
                    if (!SleepCancel(500, ct)) break;
                    GameWindow.ClickBase(game, 680, 110, c.NofocusInput, jx: 5, jy: 5, clickCount: 1, jitter: c.HumanJitter);
                    if (!SleepCancel(500, ct)) break;

                    if (bought <= 0)
                    {
                        log("[NângCấp] Không mua thêm được phôi -> DỪNG nâng cấp.");
                        break;
                    }
                    continue;
                }

                // 8. DoUpgrade (Screen 1 Tiếp theo -> ProtectBp -> Warning popup -> Screen 2 Nâng cấp -> Space skip -> Result -> Tiếp tục)
                var (upgradeDone, reachedTarget, abortFatal) = DoUpgradeSequence(game, ucfg, c, curLvl, ref attempts, ct, log, onStatus);
                if (abortFatal || reachedTarget || ct.IsCancellationRequested)
                    break;

                if (!upgradeDone)
                {
                    if (!SleepCancel(Math.Max(200, ucfg.TickMs), ct)) break;
                    continue;
                }

                if (!SleepCancel(Math.Max(150, ucfg.TickMs), ct, c.HumanJitter)) break;
            }
        }
    }

    private static (int? level, double score, Bitmap? frame) DetectLevelWithStability(
        GameWindowInfo game,
        VisionEngine vis,
        CoordsConfig c,
        CancellationToken ct)
    {
        int readyStreak = 0;
        int directStreak = 0;
        int? lastDirectLvl = null;
        double bestSeenScore = 0.0;

        // Exact AutoMua DetectLvl_85000: up to 300 ticks waiting for 3 stable frames at (643, 230)
        // OR 2 consecutive high-confidence card-level template hits (>= 0.90)
        for (int tick = 0; tick < 120 && !ct.IsCancellationRequested; tick++)
        {
            Bitmap? frame = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (frame == null)
            {
                if (!SleepCancel(80, ct)) return (null, bestSeenScore, null);
                continue;
            }

            bool pxReady = VisionEngine.IsUpgradeScreenPixelReady(frame);
            if (pxReady)
            {
                readyStreak++;
                if (readyStreak >= 3)
                {
                    var (lvl, sc) = vis.DetectCardLevelAutoMua(frame, threshold: 0.90);
                    if (sc > bestSeenScore) bestSeenScore = sc;
                    if (lvl.HasValue)
                        return (lvl, sc, frame);
                    // Pixel ready but template missed: keep trying briefly (up to 12 tries)
                    frame.Dispose();
                    if (readyStreak >= 14) return (null, bestSeenScore, null);
                    if (!SleepCancel(100, ct)) return (null, bestSeenScore, null);
                    continue;
                }
                frame.Dispose();
                if (!SleepCancel(100, ct)) return (null, bestSeenScore, null);
                continue;
            }

            readyStreak = 0;
            // Fallback: check template directly every 2nd tick in case (643, 230) color differs slightly
            if (tick % 2 == 0)
            {
                var (lvl, sc) = vis.DetectCardLevelAutoMua(frame, threshold: 0.90);
                if (sc > bestSeenScore) bestSeenScore = sc;
                if (lvl.HasValue)
                {
                    if (lastDirectLvl == lvl) directStreak++;
                    else { lastDirectLvl = lvl; directStreak = 1; }
                    if (directStreak >= 2)
                        return (lvl, sc, frame);
                }
                else
                {
                    directStreak = 0;
                    lastDirectLvl = null;
                }
            }
            frame.Dispose();
            if (!SleepCancel(50, ct)) return (null, bestSeenScore, null);
        }

        return (null, bestSeenScore, null);
    }

    private static void EnsureFodderSort(
        GameWindowInfo game,
        VisionEngine vis,
        CoordsConfig c,
        string sortMode,
        CancellationToken ct,
        Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(sortMode) ||
            sortMode.Contains("Không", StringComparison.OrdinalIgnoreCase))
            return;

        int hdrX, hdrY;
        if (sortMode.Contains("OVR", StringComparison.OrdinalIgnoreCase))
        {
            hdrX = 884; hdrY = 200;
        }
        else if (sortMode.Contains("Khóa", StringComparison.OrdinalIgnoreCase))
        {
            hdrX = 961; hdrY = 200;
        }
        else
        {
            hdrX = 1056; hdrY = 200;
        }

        using (Bitmap? initFrame = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2))
        {
            if (initFrame != null)
            {
                var (alreadyUp, s0) = vis.HasArrowUp(initFrame, hdrX, hdrY, 0.82);
                if (alreadyUp)
                {
                    // Exact AutoMua SortFodder: if arrow_up is already there, click once + 300ms to refresh, then restore up
                    GameWindow.ClickBase(game, hdrX, hdrY, c.NofocusInput, jx: 0, jy: 0, clickCount: 1, jitter: false);
                    if (!SleepCancel(300, ct)) return;
                }
            }
        }

        for (int tries = 0; tries < 15 && !ct.IsCancellationRequested; tries++)
        {
            using Bitmap? f = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (f != null)
            {
                var (isUp, sc) = vis.HasArrowUp(f, hdrX, hdrY, 0.82);
                if (isUp)
                {
                    log($"[NângCấp] Đã sắp xếp: {sortMode} (arrow_up={sc:F2}).");
                    return;
                }
            }
            GameWindow.ClickBase(game, hdrX, hdrY, c.NofocusInput, jx: 0, jy: 0, clickCount: 1, jitter: false);
            if (!SleepCancel(300, ct)) return;
        }
        log($"[NângCấp] Cảnh báo: không xác nhận được arrow_up cho '{sortMode}' sau 15 lần click.");
    }

    /// <summary>
    /// Exact AutoMua.exe PickFodder (0x84750 -> 0xc2960) + ScanOvrMoveNext (0xbf380):
    /// Scans 10 rows per page: check.bmp >= 0.90, Lock pixel (955, rowY+23) != White,
    /// OVR OCR in (867, rowY, 32, 39) within [ovrMin..ovrMax].
    /// Clicks matching unlocked rows until neededCount reached; scrolls -10 notches at (1115, 390);
    /// detects bottom of list via 10 portrait pixels (716, 230+row*40) matching for 3 consecutive scrolls.
    /// </summary>
    private static bool PickFodderRows(
        GameWindowInfo game,
        VisionEngine vis,
        CoordsConfig c,
        int ovrMin,
        int ovrMax,
        int neededCount,
        CancellationToken ct,
        Action<string> log)
    {
        int picked = 0;
        Color[]? prevPortraits = null;
        int prevCheckMask = -1;
        int sameScrollStreak = 0;

        for (int scrollIter = 0; scrollIter < 20 && picked < neededCount && !ct.IsCancellationRequested; scrollIter++)
        {
            using Bitmap? frame = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 3);
            if (frame == null)
            {
                if (!SleepCancel(150, ct)) return false;
                continue;
            }

            List<FodderRowInfo> rows = vis.ScanFodderRows(frame, checkThreshold: 0.90);
            var curPortraits = new Color[10];
            int checkMask = 0;
            var matched = new List<FodderRowInfo>();
            var pageSummary = new List<string>(10);

            for (int i = 0; i < rows.Count && i < 10; i++)
            {
                FodderRowInfo r = rows[i];
                curPortraits[i] = r.PortraitColor;
                if (!r.HasCheck) continue;
                checkMask |= (1 << i);

                if (r.IsLocked)
                {
                    pageSummary.Add($"r{i}:LOCK");
                    continue;
                }

                pageSummary.Add(r.Ovr.HasValue ? $"r{i}:{r.Ovr.Value}" : $"r{i}:?");
                if (r.Ovr.HasValue && r.Ovr.Value >= ovrMin && r.Ovr.Value <= ovrMax)
                    matched.Add(r);
            }

            if (matched.Count > 0)
            {
                int take = Math.Min(matched.Count, neededCount - picked);
                for (int k = 0; k < take && !ct.IsCancellationRequested; k++)
                {
                    FodderRowInfo m = matched[k];
                    GameWindow.ClickBase(game, m.CheckBaseX, m.CheckBaseY, c.NofocusInput,
                        jx: 3, jy: 3, clickCount: 1, jitter: c.HumanJitter);
                    picked++;
                    log($"[NângCấp] Chọn phôi #{picked}/{neededCount}: hàng {m.RowIndex + 1}, OVR={m.Ovr} @({m.CheckBaseX},{m.CheckBaseY})");
                    if (!SleepCancel(50, ct)) return false;
                }

                if (picked >= neededCount)
                    return true;

                // Reset bottom-streak since we just mutated checkboxes on this page
                sameScrollStreak = 0;
                prevPortraits = null;
                prevCheckMask = -1;
            }
            else
            {
                // Exact AutoMua.exe 3-consecutive-same-scroll bottom check
                bool sameAsPrev = prevPortraits != null && checkMask == prevCheckMask;
                if (sameAsPrev)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        if (!VisionEngine.ColorsNear(curPortraits[i], prevPortraits![i], tol: 5))
                        {
                            sameAsPrev = false;
                            break;
                        }
                    }
                }

                if (sameAsPrev)
                {
                    sameScrollStreak++;
                    if (sameScrollStreak >= 3)
                    {
                        log($"[NângCấp] Đã cuộn hết danh sách phôi (3 lần không đổi). Đã chọn {picked}/{neededCount}.");
                        return false;
                    }
                }
                else
                {
                    sameScrollStreak = 0;
                }

                prevPortraits = curPortraits;
                prevCheckMask = checkMask;

                if (pageSummary.Count > 0)
                    log($"[NângCấp] Trang {scrollIter + 1}: [{string.Join(", ", pageSummary)}] chưa khớp {ovrMin}-{ovrMax} -> cuộn xuống...");
            }

            // Exact AutoMua.exe scroll: (1115, 390), -10 notches, sleep 400ms + 100ms
            GameWindow.ScrollBase(game, 1115, 390, -10, c.NofocusInput);
            if (!SleepCancel(400, ct)) return false;
            if (!SleepCancel(100, ct)) return false;
        }

        return picked >= neededCount;
    }

    /// <summary>
    /// Exact AutoMua.exe ProtectBp.asm (0x848a0):
    /// Waits BP button (682,627) White -> checks active (384/419,440) Green -> clicks (688,636) ->
    /// waits popup (584,352) White -> drags (605,406)->(815,406) / fine clicks (810,406) & (916,406)
    /// until (856,406) matches RGB(213,213,208) -> clicks (930,444) -> clicks confirm (700,570).
    /// </summary>
    private static bool RunProtectBp(
        GameWindowInfo game,
        CoordsConfig c,
        CancellationToken ct,
        Action<string> log)
    {
        if (!WaitPixelBase(game, c, 682, 627, VisionEngine.IsWhite, 5000, ct, pollMs: 50))
        {
            log("[BảoVệBP] Không thấy nút Bảo vệ BP (682,627).");
            return false;
        }

        using (Bitmap? chk = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2))
        {
            if (chk != null && (VisionEngine.IsGreen(VisionEngine.GetPixelBase(chk, 384, 440)) ||
                                VisionEngine.IsGreen(VisionEngine.GetPixelBase(chk, 419, 440))))
            {
                log("[BảoVệBP] Bảo vệ cầu thủ đã được bật sẵn.");
                return true;
            }
        }

        GameWindow.ClickBase(game, 688, 636, c.NofocusInput, jx: 5, jy: 5, clickCount: 1, jitter: c.HumanJitter);

        if (!WaitPixelBase(game, c, 584, 352, VisionEngine.IsWhite, 5000, ct, pollMs: 50))
        {
            log("[BảoVệBP] Không mở được popup Bảo vệ BP (584,352).");
            return false;
        }
        if (!SleepCancel(500, ct)) return false;

        bool IsSliderMax()
        {
            using Bitmap? f = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (f == null) return false;
            Color px = VisionEngine.GetPixelBase(f, 856, 406);
            return VisionEngine.ColorNear(px, 213, 213, 208, 12);
        }

        bool sliderOk = IsSliderMax();
        if (!sliderOk)
        {
            for (int d = 0; d < 5 && !sliderOk && !ct.IsCancellationRequested; d++)
            {
                GameWindow.DragBase(game, 605, 406, 815, 406, c.NofocusInput, stepped: false);
                if (!SleepCancel(200, ct)) return false;
                sliderOk = IsSliderMax();
            }
        }
        if (!sliderOk)
        {
            for (int i = 0; i < 20 && !sliderOk && !ct.IsCancellationRequested; i++)
            {
                GameWindow.ClickBase(game, 810, 406, c.NofocusInput, jx: 0, jy: 0, clickCount: 1, jitter: false);
                if (!SleepCancel(20, ct)) return false;
                sliderOk = IsSliderMax();
            }
        }
        if (!sliderOk)
        {
            for (int i = 0; i < 100 && !sliderOk && !ct.IsCancellationRequested; i++)
            {
                GameWindow.ClickBase(game, 916, 406, c.NofocusInput, jx: 0, jy: 0, clickCount: 1, jitter: false);
                if (!SleepCancel(10, ct)) return false;
                sliderOk = IsSliderMax();
            }
        }

        if (!sliderOk)
        {
            log("[BảoVệBP] Không kéo tối đa được thanh Bảo vệ BP.");
            return false;
        }

        GameWindow.ClickBase(game, 930, 444, c.NofocusInput, jx: 3, jy: 3, clickCount: 1, jitter: c.HumanJitter);
        if (!SleepCancel(200, ct)) return false;

        if (!WaitPixelBase(game, c, 700, 570, VisionEngine.IsGreen, 5000, ct, pollMs: 50))
        {
            log("[BảoVệBP] Không thấy nút Xác nhận Bảo vệ BP (700,570).");
            return false;
        }
        GameWindow.ClickBase(game, 700, 570, c.NofocusInput, jx: 5, jy: 5, clickCount: 1, jitter: c.HumanJitter);
        if (!SleepCancel(400, ct)) return false;

        log("[BảoVệBP] Đã kích hoạt Bảo vệ BP thành công.");
        return true;
    }

    /// <summary>
    /// Exact AutoMua.exe DoUpgrade_b9b00_dd3a0 + ResultWait_84970 + PostUpgradeBp_84660.
    /// </summary>
    private static (bool done, bool reachedTarget, bool abortFatal) DoUpgradeSequence(
        GameWindowInfo game,
        UpgradeConfig ucfg,
        CoordsConfig c,
        int curLvl,
        ref int attempts,
        CancellationToken ct,
        Action<string> log,
        Action<string> onStatus)
    {
        // Step 1: Wait for Screen 1 green "Tiếp theo" scanline (970..1050, 640)
        var nextBtn = WaitScanLineBase(game, c, 970, 640, 1050, 640, VisionEngine.IsGreen, 15000, ct, pollMs: 50);
        if (!nextBtn.found)
        {
            log("[NângCấp] Không thấy nút 'Tiếp theo' sáng xanh (970..1050,640) -> thử lại.");
            return (false, false, false);
        }

        // Step 2: Optional BP protection before clicking "Tiếp theo"
        bool usedProtectBp = ucfg.ProtectBp && curLvl >= ucfg.ProtectBpFromLevel;
        if (usedProtectBp)
        {
            log($"[NângCấp] Mức +{curLvl} >= +{ucfg.ProtectBpFromLevel}: bật Bảo vệ BP...");
            if (!RunProtectBp(game, c, ct, log))
            {
                log("[NângCấp] Bảo vệ cầu thủ thất bại, DỪNG nâng cấp!");
                return (false, false, true);
            }
        }

        // Step 3: Click "Tiếp theo"
        if (!SleepCancel(100, ct)) return (false, false, false);
        GameWindow.ClickBase(game, nextBtn.baseX, nextBtn.baseY, c.NofocusInput, jx: 3, jy: 3, clickCount: 1, jitter: c.HumanJitter);

        // Step 4: Optional warning popup (high-value / upgraded fodder warning) at (615, 490)
        if (WaitPixelBase(game, c, 615, 490, VisionEngine.IsGreen, 1000, ct, pollMs: 50))
        {
            log("[NângCấp] Đóng popup cảnh báo phôi (615,490)...");
            GameWindow.ClickBase(game, 615, 490, c.NofocusInput, jx: 5, jy: 5, clickCount: 1, jitter: c.HumanJitter);
            if (!SleepCancel(1000, ct)) return (false, false, false);
        }

        // Step 5: Wait for Screen 2 green "Nâng cấp" scanline (980..1065, 545)
        var upgBtn = WaitScanLineBase(game, c, 980, 545, 1065, 545, VisionEngine.IsGreen, 15000, ct, pollMs: 50);
        if (!upgBtn.found)
        {
            log("[NângCấp] Không thấy nút 'Nâng cấp' màn 2 (980..1065,545) -> thử lại.");
            return (false, false, false);
        }

        // Step 6: Click "Nâng cấp"
        GameWindow.ClickBase(game, upgBtn.baseX, upgBtn.baseY, c.NofocusInput, jx: 1, jy: 1, clickCount: 1, jitter: c.HumanJitter);

        // Step 7: WaitTwoPts_25950: (900,545) LightGray (animation started) vs (760,425) Green (error popup) vs (760,440) Green (extra confirm)
        var swWait = Stopwatch.StartNew();
        bool animStarted = false;
        while (!ct.IsCancellationRequested && swWait.ElapsedMilliseconds < 15000)
        {
            using Bitmap? f = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (f != null)
            {
                if (VisionEngine.IsLightGray(VisionEngine.GetPixelBase(f, 900, 545)))
                {
                    animStarted = true;
                    break;
                }
                if (VisionEngine.IsGreen(VisionEngine.GetPixelBase(f, 760, 425)))
                {
                    log("[NângCấp] Hiện thông báo lỗi/hết BP tại (760,425) -> bấm đóng.");
                    GameWindow.ClickBase(game, 760, 425, c.NofocusInput, jx: 5, jy: 0, clickCount: 1, jitter: c.HumanJitter);
                    SleepCancel(200, ct);
                    return (false, false, false);
                }
                if (VisionEngine.IsGreen(VisionEngine.GetPixelBase(f, 760, 440)))
                {
                    GameWindow.ClickBase(game, 760, 440, c.NofocusInput, jx: 5, jy: 0, clickCount: 1, jitter: c.HumanJitter);
                    SleepCancel(200, ct);
                }
            }
            if (!SleepCancel(50, ct)) return (false, false, false);
        }
        if (!animStarted && ct.IsCancellationRequested)
            return (false, false, false);

        // Step 8: ResultWait_84970: wait 200ms then poll (1090,690) IsGreen ("Tiếp tục"), sending 3x Space if FastUpgradeSpace
        if (!SleepCancel(200, ct)) return (false, false, false);
        var swRes = Stopwatch.StartNew();
        bool resultReady = false;
        while (!ct.IsCancellationRequested && swRes.ElapsedMilliseconds < 45000)
        {
            using Bitmap? f = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (f != null && VisionEngine.IsGreen(VisionEngine.GetPixelBase(f, 1090, 690)))
            {
                resultReady = true;
                break;
            }
            if (ucfg.FastUpgradeSpace)
            {
                GameWindow.SendKeyAutoMua(game.Hwnd, NativeMethods.VK_SPACE, c.NofocusInput);
                GameWindow.SendKeyAutoMua(game.Hwnd, NativeMethods.VK_SPACE, c.NofocusInput);
                GameWindow.SendKeyAutoMua(game.Hwnd, NativeMethods.VK_SPACE, c.NofocusInput);
            }
            if (!SleepCancel(100, ct)) return (false, false, false);
        }
        if (!resultReady)
        {
            log("[NângCấp] Quá thời gian chờ màn hình kết quả (1090,690).");
            return (false, false, false);
        }

        // Step 9: Check result at (204, 691) IsGreen (exact AutoMua 0x1400de609)
        attempts++;
        bool success = false;
        Bitmap? resFrame = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
        using (resFrame)
        {
            if (resFrame != null)
                success = VisionEngine.IsGreen(VisionEngine.GetPixelBase(resFrame, 204, 691));

            if (success)
            {
                int newLvl = curLvl + 1;
                onStatus($"Nâng cấp: +{newLvl} (lần {attempts})");
                log($"[NângCấp] ✅ THÀNH CÔNG +{curLvl} → +{newLvl} (lần {attempts})!");
                if (newLvl >= ucfg.TargetLevel)
                {
                    log($"[NângCấp] 🎉 ĐẠT MỤC TIÊU +{newLvl} (target +{ucfg.TargetLevel}) -> DỪNG!");
                    if (ucfg.SaveScreenshotOnTarget && resFrame != null)
                        SaveTargetScreenshot(resFrame, newLvl, ucfg.ScreenshotDir, log);
                    ClickWhileBase(game, c, 1090, 690, VisionEngine.IsGreen, 3000, ct, jx: 5, jy: 0);
                    return (true, true, false);
                }
            }
            else
            {
                log($"[NângCấp] ❌ THẤT BẠI ở mức +{curLvl} (lần {attempts}).");
            }
        }

        // Step 10: Click "Tiếp tục" (1090, 690) until green disappears
        ClickWhileBase(game, c, 1090, 690, VisionEngine.IsGreen, 5000, ct, jx: 5, jy: 0);
        if (!SleepCancel(100, ct)) return (true, false, false);

        // Step 11: Post-upgrade BP recovery popup (PostUpgradeBp_84660)
        if (usedProtectBp && !success)
        {
            if (WaitPixelBase(game, c, 653, 427, VisionEngine.IsGreen, 2000, ct, pollMs: 50))
            {
                log("[BảoVệBP] Xác nhận khôi phục thẻ sau khi xịt (715,427)...");
                GameWindow.ClickBase(game, 715, 427, c.NofocusInput, jx: 5, jy: 0, clickCount: 1, jitter: c.HumanJitter);
                SleepCancel(200, ct);
                if (WaitPixelBase(game, c, 653, 427, VisionEngine.IsGreen, 2000, ct, pollMs: 50))
                    GameWindow.ClickBase(game, 715, 427, c.NofocusInput, jx: 5, jy: 0, clickCount: 1, jitter: c.HumanJitter);
            }
        }

        return (true, false, false);
    }

    private static void SaveTargetScreenshot(Bitmap frame, int level, string? dirSetting, Action<string> log)
    {
        try
        {
            string dir = string.IsNullOrWhiteSpace(dirSetting)
                ? Path.Combine(AppContext.BaseDirectory, "screenshots")
                : dirSetting;
            Directory.CreateDirectory(dir);
            string outPath = Path.Combine(dir, $"upgrade_plus{level}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            frame.Save(outPath, ImageFormat.Png);
            log($"[NângCấp] Đã lưu ảnh đạt mục tiêu: {outPath}");
        }
        catch (Exception ex) { log($"[NângCấp] Lỗi lưu ảnh: {ex.Message}"); }
    }

    // =========================================================================
    // AUTO MUA PHÔI — MUA HÀNG LOẠT (Exact StartMuaPhoi + BuyPhoi1/2/End + BuyStep)
    // =========================================================================

    public static int RunFodderBuyerSync(
        AppConfig cfg,
        VisionEngine vis,
        CancellationToken ct,
        Action<string> log,
        Action<string> onStatus,
        int? overrideOvrMin = null,
        int? overrideOvrMax = null,
        int? overrideQty = null,
        bool? overrideGlxh = null)
    {
        FodderConfig fcfg = cfg.Fodder;
        CoordsConfig c = cfg.Coords;
        int ovrMin = Math.Clamp(overrideOvrMin ?? fcfg.OvrMin, 41, 200);
        int ovrMax = Math.Clamp(overrideOvrMax ?? fcfg.OvrMax, ovrMin, 200);
        int targetTotal = Math.Max(1, overrideQty ?? fcfg.Quantity);
        int batchQty = Math.Clamp(fcfg.BatchQty, 1, 10);
        bool useGlxh = overrideGlxh ?? fcfg.GlxhMode;
        long maxPrice = Math.Max(0, fcfg.MaxPriceBp);

        BulkBuyCoords coords = useGlxh ? BulkBuyCoords.Glxh : BulkBuyCoords.Normal;

        GameWindowInfo? gameOpt = GameWindow.Find(c.WindowTitleSubstr);
        if (gameOpt == null || gameOpt.Value.IsMinimized)
        {
            log($"[MuaPhôi] Không tìm thấy cửa sổ game '{c.WindowTitleSubstr}' hoặc đang thu nhỏ.");
            return 0;
        }
        GameWindowInfo game = gameOpt.Value;
        if (!c.NofocusInput) GameWindow.Focus(game.Hwnd);

        onStatus($"Mua phôi: 0/{targetTotal} ({(useGlxh ? "GLXH" : "Thường")})");
        log($"[MuaPhôi] Bắt đầu MUA HÀNG LOẠT (AutoMua 1-1): OVR {ovrMin}-{ovrMax}, Giá trần {(maxPrice > 0 ? maxPrice.ToString("N0") : "Không giới hạn")} BP, Lô {batchQty}, Tổng {targetTotal} [{(useGlxh ? "GLXH" : "Thường")} · {(c.NofocusInput ? "Nofocus" : "Focus")}]");

        MoveChatIconIfBlocking(game, vis, c, ct, log);

        // StartMuaPhoi check: green BuyBulkBtn OR red/orange badge at (994, 607) RGB(186,62,38)
        bool btnReady = WaitPixelBase(game, c, coords.BuyBulkBtn.X, coords.BuyBulkBtn.Y, VisionEngine.IsGreen, 1000, ct, pollMs: 50);
        if (!btnReady)
        {
            using Bitmap? f = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (f != null)
            {
                Color alt = VisionEngine.GetPixelBase(f, 994, 607);
                btnReady = VisionEngine.ColorNear(alt, 186, 62, 38, 12);
            }
        }
        if (!btnReady)
        {
            log("[MuaPhôi] Nút MUA HÀNG LOẠT bị che hoặc chưa mở đúng màn hình Mua hàng loạt -> DỪNG.");
            return 0;
        }

        // BuyPhoi1: set Min & Max OVR in safe order
        if (!SetupBulkBuyOvr(game, vis, c, coords, ovrMin, ovrMax, ct, log))
            return 0;

        // BuyPhoi2: set Max Price & Batch Quantity
        if (!SetupBulkBuyPriceAndQty(game, c, coords, maxPrice, batchQty, ct, log))
            return 0;

        // BuyPhoiEnd + BuyStep loop
        int totalBought = 0;
        int emptyStreak = 0;

        while (!ct.IsCancellationRequested && totalBought < targetTotal)
        {
            gameOpt = GameWindow.Find(c.WindowTitleSubstr);
            if (gameOpt == null || gameOpt.Value.IsMinimized)
            {
                log("[MuaPhôi] Mất cửa sổ game -> DỪNG.");
                break;
            }
            game = gameOpt.Value;

            // Wait & click MUA HÀNG LOẠT button
            if (!WaitPixelBase(game, c, coords.BuyBulkBtn.X, coords.BuyBulkBtn.Y, VisionEngine.IsGreen, 3000, ct, pollMs: 40))
            {
                // Check if notice/result popup was left open
                using Bitmap? chk = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
                if (chk != null && VisionEngine.IsGreen(VisionEngine.GetPixelBase(chk, coords.NoticeOk.X, coords.NoticeOk.Y)))
                {
                    ClickWhileBase(game, c, coords.NoticeOk.X, coords.NoticeOk.Y, VisionEngine.IsGreen, 2500, ct);
                    continue;
                }
                if (chk != null && VisionEngine.IsGreen(VisionEngine.GetPixelBase(chk, 760, 425)))
                {
                    GameWindow.ClickBase(game, 760, 425, c.NofocusInput, jx: 5, jy: 0, clickCount: 1, jitter: c.HumanJitter);
                    log("[MuaPhôi] Kho phôi đầy hoặc hết BP -> DỪNG.");
                    break;
                }
                continue;
            }

            GameWindow.ClickBase(game, coords.BuyBulkBtn.X, coords.BuyBulkBtn.Y, c.NofocusInput, jx: 5, jy: 3, clickCount: 1, jitter: c.HumanJitter);
            if (!SleepCancel(50, ct)) break;

            // Wait & click Confirm popup
            if (!WaitPixelBase(game, c, coords.ConfirmPopup.X, coords.ConfirmPopup.Y, VisionEngine.IsGreen, 5000, ct, pollMs: 40))
            {
                if (ct.IsCancellationRequested) break;
                // Sometimes an immediate error/full notice appears instead of confirm popup
                using Bitmap? f = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
                if (f != null && VisionEngine.IsGreen(VisionEngine.GetPixelBase(f, 760, 425)))
                {
                    GameWindow.ClickBase(game, 760, 425, c.NofocusInput, jx: 5, jy: 0, clickCount: 1, jitter: c.HumanJitter);
                    log("[MuaPhôi] Kho phôi đầy hoặc hết BP -> DỪNG.");
                    break;
                }
                continue;
            }

            if (!SleepCancel(100, ct)) break;
            GameWindow.ClickBase(game, coords.ConfirmPopup.X, coords.ConfirmPopup.Y, c.NofocusInput, jx: 5, jy: 3, clickCount: 1, jitter: c.HumanJitter);
            if (!SleepCancel(50, ct)) break;

            // BuyStep (0xd7a00): poll every 40ms for ResultBtn vs NoticeOk vs StopCheck(760,425)
            var (boughtNow, gotResult, hitFullStop) = WaitBuyStepOutcome(game, vis, c, coords, batchQty, ct);
            if (hitFullStop)
            {
                log("[MuaPhôi] Kho phôi đầy hoặc hết BP -> DỪNG.");
                break;
            }

            if (gotResult)
            {
                emptyStreak = 0;
                totalBought += boughtNow;
                onStatus($"Mua phôi: {totalBought}/{targetTotal}");
                log($"[MuaPhôi] ✅ Đã mua +{boughtNow} (tổng {totalBought}/{targetTotal}).");
            }
            else
            {
                emptyStreak++;
                ClickWhileBase(game, c, coords.NoticeOk.X, coords.NoticeOk.Y, VisionEngine.IsGreen, 2500, ct);
                if (!SleepCancel(50, ct)) break;
                log($"[MuaPhôi] Chưa khớp đơn mua (trống {emptyStreak}/10)...");

                if (emptyStreak >= 10)
                {
                    emptyStreak = 0;
                    log("[MuaPhôi] 10 lần trống liên tiếp -> nhập lại Giá trần & Số lượng lô (BuyPhoi2)...");
                    if (!SetupBulkBuyPriceAndQty(game, c, coords, maxPrice, batchQty, ct, log))
                        break;
                }
            }
        }

        log($"[MuaPhôi] Hoàn tất: đã mua {totalBought}/{targetTotal} phôi.");
        return totalBought;
    }

    private static bool SetupBulkBuyOvr(
        GameWindowInfo game,
        VisionEngine vis,
        CoordsConfig c,
        BulkBuyCoords coords,
        int ovrMin,
        int ovrMax,
        CancellationToken ct,
        Action<string> log)
    {
        if (!SleepCancel(200, ct)) return false;

        int? curMin = null, curMax = null;
        using (Bitmap? f = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2))
        {
            if (f != null)
            {
                curMin = vis.OcrSmallIntBase(f, coords.ReadMinOvrRect.X, coords.ReadMinOvrRect.Y,
                    coords.ReadMinOvrRect.Width, coords.ReadMinOvrRect.Height, 41, 200);
                curMax = vis.OcrSmallIntBase(f, coords.ReadMaxOvrRect.X, coords.ReadMaxOvrRect.Y,
                    coords.ReadMaxOvrRect.Width, coords.ReadMaxOvrRect.Height, 41, 200);
            }
        }
        log($"[MuaPhôi] OVR hiện tại trên game: Min={curMin?.ToString() ?? "?"}, Max={curMax?.ToString() ?? "?"} → đặt {ovrMin}-{ovrMax}");

        bool SetMin()
        {
            WaitPixelBase(game, c, coords.OvrMinReady.X, coords.OvrMinReady.Y, VisionEngine.IsWhite, 3000, ct, pollMs: 40);
            if (!GameWindow.ClickBase(game, coords.OvrMinBox.X, coords.OvrMinBox.Y, c.NofocusInput, 0, 0, clickCount: 2, jitter: false))
                return false;
            if (!SleepCancel(200, ct)) return false;
            GameWindow.TypeNumAutoMua(game.Hwnd, ovrMin.ToString(), c.NofocusInput, charDelayMs: 50);
            if (!SleepCancel(800, ct)) return false;
            GameWindow.ClickBase(game, coords.OvrApply.X, coords.OvrApply.Y, c.NofocusInput, 0, 0, clickCount: 1, jitter: false);
            return true;
        }

        bool SetMax()
        {
            WaitPixelBase(game, c, coords.OvrMaxReady.X, coords.OvrMaxReady.Y, VisionEngine.IsWhite, 3000, ct, pollMs: 40);
            if (!GameWindow.ClickBase(game, coords.OvrMaxBox.X, coords.OvrMaxBox.Y, c.NofocusInput, 0, 0, clickCount: 2, jitter: false))
                return false;
            if (!SleepCancel(200, ct)) return false;
            GameWindow.TypeNumAutoMua(game.Hwnd, ovrMax.ToString(), c.NofocusInput, charDelayMs: 50);
            if (!SleepCancel(800, ct)) return false;
            GameWindow.ClickBase(game, coords.OvrApply.X, coords.OvrApply.Y, c.NofocusInput, 0, 0, clickCount: 1, jitter: false);
            return true;
        }

        // Exact AutoMua.exe BuyPhoi1 ordering: never let Min cross Max during entry
        if (curMax.HasValue && ovrMin > curMax.Value)
        {
            if (curMax != ovrMax && !SetMax()) return false;
            if (curMin != ovrMin && !SetMin()) return false;
        }
        else
        {
            if (curMin != ovrMin && !SetMin()) return false;
            if (curMax != ovrMax && !SetMax()) return false;
        }

        WaitPixelBase(game, c, coords.OvrMaxReady.X, coords.OvrMaxReady.Y, VisionEngine.IsWhite, 2500, ct, pollMs: 40);
        return !ct.IsCancellationRequested;
    }

    private static bool SetupBulkBuyPriceAndQty(
        GameWindowInfo game,
        CoordsConfig c,
        BulkBuyCoords coords,
        long maxPrice,
        int batchQty,
        CancellationToken ct,
        Action<string> log)
    {
        if (!SleepCancel(200, ct)) return false;

        // Exact BuyPhoi2: wait PriceReady == RGB(63,64,62) (+-12)
        WaitPixelBase(game, c, coords.PriceReady.X, coords.PriceReady.Y,
            px => VisionEngine.ColorNear(px, 63, 64, 62, 12), 15000, ct, pollMs: 60);
        if (ct.IsCancellationRequested) return false;

        if (maxPrice > 0)
        {
            GameWindow.ClickBase(game, coords.PriceBox.X, coords.PriceBox.Y, c.NofocusInput, 0, 0, clickCount: 1, jitter: false);
            if (!SleepCancel(50, ct)) return false;

            bool focused = false;
            for (int tries = 0; tries < 20 && !ct.IsCancellationRequested; tries++)
            {
                using Bitmap? f = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
                if (f != null && VisionEngine.ColorNear(
                        VisionEngine.GetPixelBase(f, coords.PriceFocused.X, coords.PriceFocused.Y), 37, 107, 158, 18))
                {
                    focused = true;
                    break;
                }
                GameWindow.ClickBase(game, coords.PriceBox.X, coords.PriceBox.Y, c.NofocusInput, 0, 0, clickCount: 1, jitter: false);
                if (!SleepCancel(200, ct)) return false;
            }
            if (focused)
                GameWindow.TypeNumAutoMua(game.Hwnd, maxPrice.ToString(), c.NofocusInput, charDelayMs: 50);
            else
                log("[MuaPhôi] Cảnh báo: ô nhập Giá trần chưa đổi sang xanh focus, vẫn tiếp tục nhập số lượng.");
        }

        // Double-click batch qty box & type batchQty (1..10)
        GameWindow.ClickBase(game, coords.QtyBox.X, coords.QtyBox.Y, c.NofocusInput, 0, 0, clickCount: 2, jitter: false);
        if (!SleepCancel(50, ct)) return false;
        GameWindow.TypeNumAutoMua(game.Hwnd, batchQty.ToString(), c.NofocusInput, charDelayMs: 50);
        if (!SleepCancel(100, ct)) return false;
        return !ct.IsCancellationRequested;
    }

    private static (int boughtCount, bool gotResult, bool hitFullStop) WaitBuyStepOutcome(
        GameWindowInfo game,
        VisionEngine vis,
        CoordsConfig c,
        BulkBuyCoords coords,
        int fallbackBatchQty,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (!ct.IsCancellationRequested && sw.ElapsedMilliseconds < 15000)
        {
            using Bitmap? f = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2);
            if (f != null)
            {
                if (VisionEngine.IsGreen(VisionEngine.GetPixelBase(f, coords.ResultBtn.X, coords.ResultBtn.Y)))
                {
                    if (!SleepCancel(100, ct)) return (0, false, false);
                    int bought = fallbackBatchQty;
                    using (Bitmap? rf = GameWindow.CaptureFullClient(game, c.CaptureMethod, retries: 2))
                    {
                        if (rf != null)
                        {
                            // Try OCR bought count on result header; fallback cleanly to batchQty
                            int? ocrCount = vis.OcrSmallIntBase(rf, 600, 175, 110, 35, 1, 10);
                            if (ocrCount.HasValue) bought = ocrCount.Value;
                        }
                    }

                    ClickWhileBase(game, c, coords.ResultBtn.X, coords.ResultBtn.Y, VisionEngine.IsGreen, 4000, ct, jx: 5, jy: 0);

                    if (WaitPixelBase(game, c, coords.ResultBtn2.X, coords.ResultBtn2.Y, VisionEngine.IsGreen, 1500, ct, pollMs: 40))
                        ClickWhileBase(game, c, coords.ResultBtn2.X, coords.ResultBtn2.Y, VisionEngine.IsGreen, 4000, ct, jx: 5, jy: 0);

                    return (Math.Clamp(bought, 1, 10), true, false);
                }

                if (VisionEngine.IsGreen(VisionEngine.GetPixelBase(f, coords.NoticeOk.X, coords.NoticeOk.Y)))
                {
                    ClickWhileBase(game, c, coords.NoticeOk.X, coords.NoticeOk.Y, VisionEngine.IsGreen, 3500, ct, jx: 5, jy: 0);
                    return (0, false, false);
                }

                if (VisionEngine.IsGreen(VisionEngine.GetPixelBase(f, 760, 425)))
                {
                    GameWindow.ClickBase(game, 760, 425, c.NofocusInput, jx: 5, jy: 0, clickCount: 1, jitter: c.HumanJitter);
                    SleepCancel(150, ct);
                    return (0, false, true);
                }
            }
            if (!SleepCancel(40, ct)) return (0, false, false);
        }
        return (0, false, false);
    }
}
