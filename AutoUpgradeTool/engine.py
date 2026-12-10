from __future__ import annotations

import threading
import time
from datetime import datetime
from pathlib import Path
from typing import Callable, Optional

import cv2

from config import AppConfig
from vision import VisionEngine
from win32_io import VK_RETURN, VK_SPACE, GameWindow

LogFn = Callable[[str], None]
StatFn = Callable[[dict], None]


class BaseWorker:
    def __init__(self, cfg: AppConfig, win: GameWindow, vis: VisionEngine, log: LogFn, on_stat: Optional[StatFn] = None) -> None:
        self.cfg = cfg
        self.win = win
        self.vis = vis
        self.log = log
        self.on_stat = on_stat
        self._stop_evt = threading.Event()
        self._thread: Optional[threading.Thread] = None

    @property
    def running(self) -> bool:
        return self._thread is not None and self._thread.is_alive()

    def start(self) -> None:
        if self.running:
            return
        self._stop_evt.clear()
        self._thread = threading.Thread(target=self._run_safe, daemon=True)
        self._thread.start()

    def stop(self) -> None:
        self._stop_evt.set()

    def sleep_ms(self, ms: int) -> bool:
        """Sleep up to ms milliseconds; returns False if stop was requested."""
        return not self._stop_evt.wait(max(0.0, ms / 1000.0))

    def _emit_stat(self, payload: dict) -> None:
        if self.on_stat:
            self.on_stat(payload)

    def _run_safe(self) -> None:
        try:
            self.run_loop()
        except Exception as exc:
            self.log(f"[ERR] {exc}")
        finally:
            self._emit_stat({"state": "stopped"})

    def run_loop(self) -> None:
        raise NotImplementedError


class FodderBuyerEngine(BaseWorker):
    """Equivalent of AutoMua's MuaPhoiModule."""

    def __init__(
        self,
        cfg: AppConfig,
        win: GameWindow,
        vis: VisionEngine,
        log: LogFn,
        on_stat: Optional[StatFn] = None,
        override_ovr: Optional[tuple[int, int]] = None,
        override_qty: Optional[int] = None,
    ) -> None:
        super().__init__(cfg, win, vis, log, on_stat)
        self.override_ovr = override_ovr
        self.override_qty = override_qty
        self.bought_count = 0

    def _apply_search_filters(self, ovr_min: int, ovr_max: int, max_price: int) -> bool:
        c = self.cfg.coords
        d = self.cfg.fodder.click_delay_ms
        self.log(f"[MuaPhôi] Thiết lập filter OVR {ovr_min}-{ovr_max}, max {max_price:,} BP")
        self.win.click_client(*c.pt_market_search_tab, delay_ms=d)
        if not self.sleep_ms(d):
            return False

        self.win.click_client(*c.pt_market_ovr_min, delay_ms=80)
        self.win.clear_and_type(str(ovr_min), delay_ms=80)

        self.win.click_client(*c.pt_market_ovr_max, delay_ms=80)
        self.win.clear_and_type(str(ovr_max), delay_ms=80)

        if max_price > 0:
            self.win.click_client(*c.pt_market_max_price, delay_ms=80)
            self.win.clear_and_type(str(max_price), delay_ms=80)

        self.win.click_client(*c.pt_market_search_btn, delay_ms=d + 300)
        return self.sleep_ms(300)

    def run_once_sync(self, stop_evt: threading.Event, ovr_min: int, ovr_max: int, target_qty: int) -> int:
        """Reusable synchronous loop (called standalone or from UpgradeEngine when out of fodder)."""
        self._stop_evt = stop_evt
        self.bought_count = 0
        fcfg = self.cfg.fodder
        c = self.cfg.coords
        d = fcfg.click_delay_ms

        if not self.win.find(c.window_title_substr):
            self.log(f"[MuaPhôi] Không tìm thấy cửa sổ game '{c.window_title_substr}'")
            return 0

        self.win.focus()
        if not self._apply_search_filters(ovr_min, ovr_max, fcfg.max_price_bp):
            return 0

        while not self._stop_evt.is_set() and self.bought_count < target_qty:
            frame = self.win.capture(c.capture_method)
            if frame is None:
                self.log("[MuaPhôi] Capture thất bại, thử lại...")
                if not self.sleep_ms(500):
                    break
                continue

            # Check if roster / transfer list is full
            banner_txt = self.vis.ocr_text(frame, c.roi_market_full_banner).lower()
            if any(k in banner_txt for k in ("full", "limit", "max", "đầy", "day")):
                self.log("[MuaPhôi] Kho phôi đã đầy -> DỪNG mua phôi.")
                break

            # Read price on first row and enforce max_price_bp guard
            price, raw_price = self.vis.ocr_int(frame, c.roi_market_first_price)
            if price is not None and fcfg.max_price_bp > 0 and price > fcfg.max_price_bp:
                self.log(f"[MuaPhôi] Giá dòng đầu {price:,} > giới hạn {fcfg.max_price_bp:,} -> refresh lại")
                self.win.click_client(*c.pt_market_search_btn, delay_ms=d + 250)
                if not self.sleep_ms(fcfg.tick_ms):
                    break
                continue

            # Click first row -> Buy -> Confirm
            self.win.click_client(*c.pt_market_first_row, delay_ms=d)
            if self._stop_evt.is_set():
                break
            self.win.click_client(*c.pt_market_buy_btn, delay_ms=d)
            if self._stop_evt.is_set():
                break
            self.win.click_client(*c.pt_market_buy_confirm, delay_ms=d)
            self.win.press_vk(VK_RETURN, delay_ms=100)

            self.bought_count += 1
            self.log(f"[MuaPhôi] Đã đặt mua phôi #{self.bought_count}/{target_qty} (OCR giá='{raw_price}')")
            self._emit_stat({"mode": "fodder", "bought": self.bought_count, "target_qty": target_qty})

            if not self.sleep_ms(fcfg.tick_ms):
                break

        self.log(f"[MuaPhôi] Hoàn tất: {self.bought_count}/{target_qty} phôi.")
        return self.bought_count

    def run_loop(self) -> None:
        ovr_min, ovr_max = self.override_ovr or (self.cfg.fodder.ovr_min, self.cfg.fodder.ovr_max)
        qty = self.override_qty or self.cfg.fodder.quantity
        self._emit_stat({"state": "running", "mode": "fodder", "bought": 0, "target_qty": qty})
        self.run_once_sync(self._stop_evt, ovr_min, ovr_max, qty)


class UpgradeEngine(BaseWorker):
    """Equivalent of AutoMua's NangCapModule."""

    def __init__(self, cfg: AppConfig, win: GameWindow, vis: VisionEngine, log: LogFn, on_stat: Optional[StatFn] = None) -> None:
        super().__init__(cfg, win, vis, log, on_stat)
        self.attempts = 0
        self.successes = 0

    def _switch_to_market(self) -> bool:
        c = self.cfg.coords
        self.log("[NângCấp] Chuyển sang giao diện Thị trường để mua phôi...")
        self.win.click_client(*c.pt_tab_market, delay_ms=500)
        return self.sleep_ms(500)

    def _switch_to_upgrade(self) -> bool:
        c = self.cfg.coords
        self.log("[NângCấp] Quay lại giao diện Nâng cấp...")
        self.win.click_client(*c.pt_tab_upgrade, delay_ms=500)
        return self.sleep_ms(500)

    def _ensure_bp_protection(self, current_level: int) -> bool:
        ucfg = self.cfg.upgrade
        c = self.cfg.coords
        if not ucfg.protect_bp or current_level < ucfg.protect_bp_from_level:
            return True

        self.log(f"[NângCấp] Mức +{current_level} >= +{ucfg.protect_bp_from_level}: bật Bảo vệ BP...")
        self.win.click_client(*c.pt_protect_bp_checkbox, delay_ms=ucfg.click_delay_ms)
        self.win.click_client(*c.pt_protect_bp_confirm, delay_ms=ucfg.click_delay_ms)

        frame = self.win.capture(c.capture_method)
        if frame is None:
            return False

        # Verify via check.bmp template near checkbox OR configured RGB color
        x, y = c.pt_protect_bp_checkbox
        chk_roi = [max(0, x - 25), max(0, y - 25), 50, 50]
        tmpl_ok, score, _ = self.vis.match_named_template(frame, "check.bmp", roi=chk_roi, scale=c.scale, threshold=0.75)
        rgb = list(c.color_protect_checked.get("rgb", [40, 180, 99]))
        tol = int(c.color_protect_checked.get("tol", 45))
        col_ok, seen_rgb = self.vis.check_color(frame, x, y, rgb, tol)

        if not (tmpl_ok or col_ok):
            self.log(
                f"[NângCấp] Bảo vệ cầu thủ thất bại (check.bmp={score:.2f}, RGB={seen_rgb}) -> DỪNG nâng cấp để an toàn!"
            )
            return False
        self.log(f"[NângCấp] Đã xác nhận Bảo vệ BP (check.bmp={score:.2f}, RGB={seen_rgb}).")
        return True

    def _save_target_screenshot(self, frame, level: int) -> None:
        if not self.cfg.upgrade.save_screenshot_on_target:
            return
        out_dir = Path(self.cfg.upgrade.screenshot_dir)
        out_dir.mkdir(parents=True, exist_ok=True)
        ts = datetime.now().strftime("%Y%m%d_%H%M%S")
        out_path = out_dir / f"upgrade_plus{level}_{ts}.png"
        cv2.imwrite(str(out_path), frame)
        self.log(f"[NângCấp] Đã lưu ảnh đạt mục tiêu: {out_path}")

    def run_loop(self) -> None:
        ucfg = self.cfg.upgrade
        c = self.cfg.coords
        d = ucfg.click_delay_ms

        if not self.win.find(c.window_title_substr):
            self.log(f"[NângCấp] Không tìm thấy cửa sổ game '{c.window_title_substr}'")
            return

        self.win.focus()
        self.attempts = 0
        self.successes = 0
        self._emit_stat({"state": "running", "mode": "upgrade", "level": None, "attempts": 0})
        self.log(f"[NângCấp] Bắt đầu Auto Nâng Cấp → mục tiêu +{ucfg.target_level}")

        miss_streak = 0
        while not self._stop_evt.is_set():
            frame = self.win.capture(c.capture_method)
            if frame is None:
                self.log("[NângCấp] Capture thất bại, chờ 500ms...")
                if not self.sleep_ms(500):
                    break
                continue

            level, score = self.vis.detect_card_level(frame, c.roi_card_level, scale=c.scale)
            if level is None:
                miss_streak += 1
                self.log(f"[NângCấp] Không nhận diện được mức thẻ (max score={score:.2f}, lần {miss_streak})")
                if miss_streak >= 8:
                    self.log("[NângCấp] Sai giao diện nâng cấp hoặc ROI chưa calibrate -> DỪNG.")
                    break
                if not self.sleep_ms(ucfg.tick_ms):
                    break
                continue

            miss_streak = 0
            self._emit_stat({"state": "running", "mode": "upgrade", "level": level, "attempts": self.attempts})

            if level >= ucfg.target_level:
                self.log(f"[NângCấp] ĐẠT MỤC TIÊU +{level} (target +{ucfg.target_level}) -> DỪNG!")
                self._save_target_screenshot(frame, level)
                break

            rule = self.cfg.get_rule(level)
            self.log(
                f"[NângCấp] Mức hiện tại +{level} (score={score:.2f}) | Rule: OVR {rule.ovr_min}-{rule.ovr_max}, {rule.fodder_count} phôi"
            )

            # Check whether fodder list has valid rows
            if not self.vis.has_fodder_content(frame, c.roi_fodder_list):
                if ucfg.auto_buy_fodder:
                    self.log("[NângCấp] Hết phôi -> tự động chuyển sang Mua Phôi...")
                    if not self._switch_to_market():
                        break
                    buyer = FodderBuyerEngine(self.cfg, self.win, self.vis, self.log, self.on_stat)
                    bought = buyer.run_once_sync(self._stop_evt, rule.ovr_min, rule.ovr_max, self.cfg.fodder.quantity)
                    if self._stop_evt.is_set() or bought <= 0:
                        self.log("[NângCấp] Mua phôi không có kết quả hoặc bị dừng -> DỪNG nâng cấp.")
                        break
                    if not self._switch_to_upgrade():
                        break
                    continue
                else:
                    self.log("[NângCấp] Hết phôi! (Auto mua phôi đang tắt) -> DỪNG.")
                    break

            # Select fodder slots
            slots = c.pt_fodder_slots[: max(1, min(rule.fodder_count, len(c.pt_fodder_slots)))]
            for sx, sy in slots:
                if self._stop_evt.is_set():
                    break
                self.win.click_client(sx, sy, delay_ms=d)

            if self._stop_evt.is_set():
                break

            # Optional BP protection check (fail-safe stop!)
            if not self._ensure_bp_protection(level):
                break

            # Check upgrade button ready via color check
            frame2 = self.win.capture(c.capture_method)
            if frame2 is not None:
                ux, uy = c.pt_upgrade_btn
                rgb = list(c.color_upgrade_ready.get("rgb", [40, 180, 99]))
                tol = int(c.color_upgrade_ready.get("tol", 45))
                ready, seen_rgb = self.vis.check_color(frame2, ux, uy, rgb, tol)
                if not ready:
                    self.log(f"[NângCấp] Nút Nâng cấp chưa sẵn sàng (RGB={seen_rgb}, cần~{rgb}) -> thử lại...")
                    if not self.sleep_ms(ucfg.tick_ms):
                        break
                    continue

            # Trigger upgrade
            self.attempts += 1
            self.win.click_client(*c.pt_upgrade_btn, delay_ms=d)
            self.win.click_client(*c.pt_upgrade_confirm, delay_ms=d)

            if ucfg.fast_upgrade_space:
                self.sleep_ms(220)
                self.win.press_vk(VK_SPACE, delay_ms=100)
                self.win.press_vk(VK_SPACE, delay_ms=100)

            if not self.sleep_ms(ucfg.result_wait_ms):
                break

            # Dismiss result modal
            self.win.click_client(*c.pt_upgrade_confirm, delay_ms=d)
            self.win.press_vk(VK_SPACE, delay_ms=120)

            if not self.sleep_ms(ucfg.tick_ms):
                break
