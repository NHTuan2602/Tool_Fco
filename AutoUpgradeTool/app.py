from __future__ import annotations

import ctypes
import json
import queue
import threading
import time
import tkinter as tk
from datetime import datetime
from tkinter import messagebox, scrolledtext, ttk
from typing import Dict, List, Optional

import cv2

from config import BASE_DIR, CONFIG_PATH, AppConfig, LevelRule
from engine import FodderBuyerEngine, UpgradeEngine
from vision import VisionEngine
from win32_io import GameWindow

user32 = ctypes.windll.user32
VK_F8 = 0x77
VK_F9 = 0x78
VK_F10 = 0x79


class AutoUpgradeApp(tk.Tk):
    def __init__(self) -> None:
        super().__init__()
        self.title("Auto Nâng Cấp & Mua Phôi (FCO External)")
        self.geometry("820x660")
        self.resizable(True, True)

        self.cfg = AppConfig.load()
        self.win = GameWindow(self.cfg.coords.window_title_substr)
        self.vis = VisionEngine(self.cfg.coords.scale)

        self.upgrade_worker: Optional[UpgradeEngine] = None
        self.fodder_worker: Optional[FodderBuyerEngine] = None

        self._log_q: queue.Queue[str] = queue.Queue()
        self._stat_q: queue.Queue[dict] = queue.Queue()
        self._hk_prev = {VK_F8: False, VK_F9: False, VK_F10: False}

        self._build_ui()
        self._load_config_into_ui()

        self.after(80, self._poll_queues)
        self.after(60, self._poll_hotkeys)
        self.protocol("WM_DELETE_WINDOW", self._on_close)

    def _build_ui(self) -> None:
        # Top control bar
        top = ttk.Frame(self, padding=(8, 6))
        top.pack(fill=tk.X)

        self.btn_upgrade = ttk.Button(top, text="Bật Auto Nâng Cấp (F8)", command=self.toggle_upgrade)
        self.btn_upgrade.pack(side=tk.LEFT, padx=4)

        self.btn_fodder = ttk.Button(top, text="Bật Auto Mua Phôi (F9)", command=self.toggle_fodder)
        self.btn_fodder.pack(side=tk.LEFT, padx=4)

        self.btn_stop_all = ttk.Button(top, text="DỪNG KHẨN CẤP (F10)", command=self.stop_all)
        self.btn_stop_all.pack(side=tk.LEFT, padx=4)

        ttk.Button(top, text="Lưu Config JSON", command=self.save_from_ui).pack(side=tk.RIGHT, padx=4)
        self.lbl_status = ttk.Label(top, text="Trạng thái: Chờ", foreground="#0a7")
        self.lbl_status.pack(side=tk.RIGHT, padx=10)

        # Notebook tabs
        nb = ttk.Notebook(self)
        nb.pack(fill=tk.BOTH, expand=True, padx=8, pady=4)

        self.tab_upgrade = ttk.Frame(nb, padding=8)
        self.tab_fodder = ttk.Frame(nb, padding=8)
        self.tab_coords = ttk.Frame(nb, padding=8)

        nb.add(self.tab_upgrade, text="Auto Nâng Cấp")
        nb.add(self.tab_fodder, text="Auto Mua Phôi")
        nb.add(self.tab_coords, text="Tọa Độ & Test")

        self._build_upgrade_tab()
        self._build_fodder_tab()
        self._build_coords_tab()

        # Log panel
        log_frame = ttk.LabelFrame(self, text="Log thực thi", padding=4)
        log_frame.pack(fill=tk.BOTH, expand=False, padx=8, pady=(0, 8))
        self.txt_log = scrolledtext.ScrolledText(log_frame, height=10, font=("Consolas", 9), state=tk.DISABLED)
        self.txt_log.pack(fill=tk.BOTH, expand=True)

    def _build_upgrade_tab(self) -> None:
        opts = ttk.LabelFrame(self.tab_upgrade, text="Cấu hình chung", padding=8)
        opts.pack(fill=tk.X, pady=(0, 8))

        self.var_target_lvl = tk.IntVar(value=5)
        self.var_fast_space = tk.BooleanVar(value=True)
        self.var_protect_bp = tk.BooleanVar(value=False)
        self.var_protect_from = tk.IntVar(value=5)
        self.var_auto_buy = tk.BooleanVar(value=True)
        self.var_save_ss = tk.BooleanVar(value=True)
        self.var_up_tick = tk.IntVar(value=250)
        self.var_up_click = tk.IntVar(value=180)
        self.var_up_wait = tk.IntVar(value=1800)

        r0 = ttk.Frame(opts)
        r0.pack(fill=tk.X, pady=2)
        ttk.Label(r0, text="Mục tiêu mức thẻ (+):").pack(side=tk.LEFT)
        ttk.Spinbox(r0, from_=2, to=12, width=5, textvariable=self.var_target_lvl).pack(side=tk.LEFT, padx=(4, 16))
        ttk.Checkbutton(r0, text="Nhấn Space bỏ qua hiệu ứng", variable=self.var_fast_space).pack(side=tk.LEFT, padx=(0, 16))
        ttk.Checkbutton(r0, text="Tự động mua phôi khi hết", variable=self.var_auto_buy).pack(side=tk.LEFT)

        r1 = ttk.Frame(opts)
        r1.pack(fill=tk.X, pady=4)
        ttk.Checkbutton(r1, text="Bảo vệ BP từ mức thẻ +", variable=self.var_protect_bp).pack(side=tk.LEFT)
        ttk.Spinbox(r1, from_=2, to=12, width=5, textvariable=self.var_protect_from).pack(side=tk.LEFT, padx=(4, 16))
        ttk.Checkbutton(r1, text="Tự lưu ảnh khi đạt mục tiêu", variable=self.var_save_ss).pack(side=tk.LEFT)

        r2 = ttk.Frame(opts)
        r2.pack(fill=tk.X, pady=2)
        ttk.Label(r2, text="Tick (ms):").pack(side=tk.LEFT)
        ttk.Entry(r2, width=6, textvariable=self.var_up_tick).pack(side=tk.LEFT, padx=(4, 12))
        ttk.Label(r2, text="Delay click (ms):").pack(side=tk.LEFT)
        ttk.Entry(r2, width=6, textvariable=self.var_up_click).pack(side=tk.LEFT, padx=(4, 12))
        ttk.Label(r2, text="Chờ kết quả (ms):").pack(side=tk.LEFT)
        ttk.Entry(r2, width=7, textvariable=self.var_up_wait).pack(side=tk.LEFT, padx=(4, 12))

        # Per-level rule table
        tbl = ttk.LabelFrame(self.tab_upgrade, text="Thiết lập phôi theo từng mức thẻ (+1 → +9)", padding=8)
        tbl.pack(fill=tk.BOTH, expand=True)

        hdr = ttk.Frame(tbl)
        hdr.pack(fill=tk.X)
        for text, w in [("Mức thẻ", 10), ("OVR Min", 10), ("OVR Max", 10), ("Số phôi / lần", 14)]:
            ttk.Label(hdr, text=text, width=w, font=("Segoe UI", 9, "bold")).pack(side=tk.LEFT, padx=4)

        self.rule_vars: Dict[int, tuple[tk.IntVar, tk.IntVar, tk.IntVar]] = {}
        for lvl in range(1, 10):
            row = ttk.Frame(tbl)
            row.pack(fill=tk.X, pady=1)
            ttk.Label(row, text=f"+{lvl} → +{lvl + 1}", width=10).pack(side=tk.LEFT, padx=4)
            v_min = tk.IntVar(value=100 + lvl)
            v_max = tk.IntVar(value=104 + lvl)
            v_cnt = tk.IntVar(value=5)
            ttk.Spinbox(row, from_=50, to=140, width=8, textvariable=v_min).pack(side=tk.LEFT, padx=4)
            ttk.Spinbox(row, from_=50, to=140, width=8, textvariable=v_max).pack(side=tk.LEFT, padx=4)
            ttk.Spinbox(row, from_=1, to=5, width=8, textvariable=v_cnt).pack(side=tk.LEFT, padx=4)
            self.rule_vars[lvl] = (v_min, v_max, v_cnt)

    def _build_fodder_tab(self) -> None:
        box = ttk.LabelFrame(self.tab_fodder, text="Thông số mua phôi tự động", padding=10)
        box.pack(fill=tk.X)

        self.var_f_ovr_min = tk.IntVar(value=105)
        self.var_f_ovr_max = tk.IntVar(value=108)
        self.var_f_max_price = tk.IntVar(value=500_000_000)
        self.var_f_qty = tk.IntVar(value=20)
        self.var_f_sort = tk.StringVar(value="price_asc")
        self.var_f_glxh = tk.BooleanVar(value=False)
        self.var_f_tick = tk.IntVar(value=300)
        self.var_f_click = tk.IntVar(value=200)

        fields = [
            ("OVR từ:", self.var_f_ovr_min),
            ("OVR đến:", self.var_f_ovr_max),
            ("Giá tối đa (BP):", self.var_f_max_price),
            ("Số phôi cần mua:", self.var_f_qty),
            ("Tick quét (ms):", self.var_f_tick),
            ("Delay click (ms):", self.var_f_click),
        ]
        for idx, (label, var) in enumerate(fields):
            ttk.Label(box, text=label).grid(row=idx // 2, column=(idx % 2) * 2, sticky=tk.W, padx=6, pady=5)
            ttk.Entry(box, width=18, textvariable=var).grid(row=idx // 2, column=(idx % 2) * 2 + 1, sticky=tk.W, padx=6, pady=5)

        ttk.Label(box, text="Sắp xếp phôi:").grid(row=3, column=0, sticky=tk.W, padx=6, pady=5)
        ttk.Combobox(box, width=16, state="readonly", textvariable=self.var_f_sort, values=["price_asc", "ovr_asc", "ovr_desc"]).grid(
            row=3, column=1, sticky=tk.W, padx=6, pady=5
        )
        ttk.Checkbutton(box, text="Chế độ GLXH", variable=self.var_f_glxh).grid(row=3, column=2, columnspan=2, sticky=tk.W, padx=6)

    def _build_coords_tab(self) -> None:
        top = ttk.Frame(self.tab_coords)
        top.pack(fill=tk.X, pady=(0, 6))

        self.var_win_title = tk.StringVar(value="FC ONLINE")
        self.var_scale = tk.StringVar(value="Scale_100")
        self.var_cap_method = tk.StringVar(value="print_window")

        ttk.Label(top, text="Cửa sổ game:").pack(side=tk.LEFT)
        ttk.Entry(top, width=16, textvariable=self.var_win_title).pack(side=tk.LEFT, padx=(4, 10))
        ttk.Label(top, text="Scale:").pack(side=tk.LEFT)
        ttk.Combobox(top, width=10, state="readonly", textvariable=self.var_scale, values=["Scale_100", "Scale_125", "Scale_150"]).pack(
            side=tk.LEFT, padx=(4, 10)
        )
        ttk.Label(top, text="Capture:").pack(side=tk.LEFT)
        ttk.Combobox(top, width=12, state="readonly", textvariable=self.var_cap_method, values=["print_window", "bitblt"]).pack(
            side=tk.LEFT, padx=(4, 10)
        )

        # Quick test & picker bar
        bar = ttk.Frame(self.tab_coords)
        bar.pack(fill=tk.X, pady=(0, 6))
        ttk.Button(bar, text="Test Tìm Cửa Sổ & Chụp", command=self._test_capture).pack(side=tk.LEFT, padx=3)
        ttk.Button(bar, text="Test Nhận Diện Mức Thẻ", command=self._test_level_detect).pack(side=tk.LEFT, padx=3)
        ttk.Button(bar, text="Test OCR Giá Dòng 1", command=self._test_ocr_price).pack(side=tk.LEFT, padx=3)
        ttk.Button(bar, text="Pick Tọa Độ + RGB (3s)", command=self._pick_cursor_3s).pack(side=tk.LEFT, padx=3)

        # Raw JSON editor for coords so user can inspect/edit every point & ROI cleanly
        lbl = ttk.Label(self.tab_coords, text="Tọa độ & ROI (JSON — sửa trực tiếp rồi bấm 'Lưu Config JSON'):")
        lbl.pack(anchor=tk.W)
        self.txt_coords = scrolledtext.ScrolledText(self.tab_coords, height=16, font=("Consolas", 9))
        self.txt_coords.pack(fill=tk.BOTH, expand=True)

    def _load_config_into_ui(self) -> None:
        u = self.cfg.upgrade
        self.var_target_lvl.set(u.target_level)
        self.var_fast_space.set(u.fast_upgrade_space)
        self.var_protect_bp.set(u.protect_bp)
        self.var_protect_from.set(u.protect_bp_from_level)
        self.var_auto_buy.set(u.auto_buy_fodder)
        self.var_save_ss.set(u.save_screenshot_on_target)
        self.var_up_tick.set(u.tick_ms)
        self.var_up_click.set(u.click_delay_ms)
        self.var_up_wait.set(u.result_wait_ms)

        for lvl, (v_min, v_max, v_cnt) in self.rule_vars.items():
            rule = self.cfg.get_rule(lvl)
            v_min.set(rule.ovr_min)
            v_max.set(rule.ovr_max)
            v_cnt.set(rule.fodder_count)

        f = self.cfg.fodder
        self.var_f_ovr_min.set(f.ovr_min)
        self.var_f_ovr_max.set(f.ovr_max)
        self.var_f_max_price.set(f.max_price_bp)
        self.var_f_qty.set(f.quantity)
        self.var_f_sort.set(f.sort_mode)
        self.var_f_glxh.set(f.glxh_mode)
        self.var_f_tick.set(f.tick_ms)
        self.var_f_click.set(f.click_delay_ms)

        c = self.cfg.coords
        self.var_win_title.set(c.window_title_substr)
        self.var_scale.set(c.scale)
        self.var_cap_method.set(c.capture_method)

        from dataclasses import asdict

        self.txt_coords.delete("1.0", tk.END)
        self.txt_coords.insert("1.0", json.dumps(asdict(c), indent=2, ensure_ascii=False))

    def save_from_ui(self) -> bool:
        try:
            u = self.cfg.upgrade
            u.target_level = int(self.var_target_lvl.get())
            u.fast_upgrade_space = bool(self.var_fast_space.get())
            u.protect_bp = bool(self.var_protect_bp.get())
            u.protect_bp_from_level = int(self.var_protect_from.get())
            u.auto_buy_fodder = bool(self.var_auto_buy.get())
            u.save_screenshot_on_target = bool(self.var_save_ss.get())
            u.tick_ms = int(self.var_up_tick.get())
            u.click_delay_ms = int(self.var_up_click.get())
            u.result_wait_ms = int(self.var_up_wait.get())
            u.level_rules = [
                LevelRule(lvl, int(v_min.get()), int(v_max.get()), int(v_cnt.get()))
                for lvl, (v_min, v_max, v_cnt) in self.rule_vars.items()
            ]

            f = self.cfg.fodder
            f.ovr_min = int(self.var_f_ovr_min.get())
            f.ovr_max = int(self.var_f_ovr_max.get())
            f.max_price_bp = int(self.var_f_max_price.get())
            f.quantity = int(self.var_f_qty.get())
            f.sort_mode = self.var_f_sort.get()
            f.glxh_mode = bool(self.var_f_glxh.get())
            f.tick_ms = int(self.var_f_tick.get())
            f.click_delay_ms = int(self.var_f_click.get())

            raw_coords = json.loads(self.txt_coords.get("1.0", tk.END))
            raw_coords["window_title_substr"] = self.var_win_title.get().strip()
            raw_coords["scale"] = self.var_scale.get()
            raw_coords["capture_method"] = self.var_cap_method.get()
            from config import CoordsConfig

            self.cfg.coords = CoordsConfig(**raw_coords)
            self.cfg.save(CONFIG_PATH)

            self.win.title_substr = self.cfg.coords.window_title_substr
            self.vis.scale = self.cfg.coords.scale
            self.log(f"Đã lưu cấu hình -> {CONFIG_PATH}")
            return True
        except Exception as exc:
            messagebox.showerror("Lỗi cấu hình", str(exc))
            return False

    def log(self, msg: str) -> None:
        ts = datetime.now().strftime("%H:%M:%S")
        self._log_q.put(f"[{ts}] {msg}")

    def _on_stat(self, payload: dict) -> None:
        self._stat_q.put(payload)

    def _poll_queues(self) -> None:
        while not self._log_q.empty():
            line = self._log_q.get_nowait()
            self.txt_log.configure(state=tk.NORMAL)
            self.txt_log.insert(tk.END, line + "\n")
            self.txt_log.see(tk.END)
            self.txt_log.configure(state=tk.DISABLED)

        while not self._stat_q.empty():
            st = self._stat_q.get_nowait()
            if st.get("state") == "stopped":
                self.lbl_status.configure(text="Trạng thái: Đã dừng", foreground="#555")
                self.btn_upgrade.configure(text="Bật Auto Nâng Cấp (F8)")
                self.btn_fodder.configure(text="Bật Auto Mua Phôi (F9)")
            elif st.get("mode") == "upgrade":
                lvl = st.get("level")
                att = st.get("attempts", 0)
                self.lbl_status.configure(text=f"Nâng cấp: +{lvl if lvl else '?'} (lần {att})", foreground="#07c")
            elif st.get("mode") == "fodder":
                self.lbl_status.configure(
                    text=f"Mua phôi: {st.get('bought', 0)}/{st.get('target_qty', 0)}", foreground="#b60"
                )

        self.after(80, self._poll_queues)

    def _poll_hotkeys(self) -> None:
        for vk, fn in ((VK_F8, self.toggle_upgrade), (VK_F9, self.toggle_fodder), (VK_F10, self.stop_all)):
            pressed = bool(user32.GetAsyncKeyState(vk) & 0x8000)
            if pressed and not self._hk_prev[vk]:
                fn()
            self._hk_prev[vk] = pressed
        self.after(60, self._poll_hotkeys)

    def toggle_upgrade(self) -> None:
        if self.upgrade_worker and self.upgrade_worker.running:
            self.upgrade_worker.stop()
            self.log("Đang dừng Auto Nâng Cấp...")
            return
        if self.fodder_worker and self.fodder_worker.running:
            self.log("Đang chạy Auto Mua Phôi. Dừng trước khi chạy Nâng Cấp.")
            return
        if not self.save_from_ui():
            return
        self.upgrade_worker = UpgradeEngine(self.cfg, self.win, self.vis, self.log, self._on_stat)
        self.upgrade_worker.start()
        self.btn_upgrade.configure(text="Tắt Auto Nâng Cấp (F8)")

    def toggle_fodder(self) -> None:
        if self.fodder_worker and self.fodder_worker.running:
            self.fodder_worker.stop()
            self.log("Đang dừng Auto Mua Phôi...")
            return
        if self.upgrade_worker and self.upgrade_worker.running:
            self.log("Đang chạy Auto Nâng Cấp. Dừng trước khi chạy Mua Phôi.")
            return
        if not self.save_from_ui():
            return
        self.fodder_worker = FodderBuyerEngine(self.cfg, self.win, self.vis, self.log, self._on_stat)
        self.fodder_worker.start()
        self.btn_fodder.configure(text="Tắt Auto Mua Phôi (F9)")

    def stop_all(self) -> None:
        if self.upgrade_worker:
            self.upgrade_worker.stop()
        if self.fodder_worker:
            self.fodder_worker.stop()
        self.log("Đã gửi lệnh DỪNG tất cả auto.")

    def _test_capture(self) -> None:
        if not self.save_from_ui():
            return
        hwnd = self.win.find(self.cfg.coords.window_title_substr)
        if not hwnd:
            self.log(f"[Test] Không thấy cửa sổ '{self.cfg.coords.window_title_substr}'.")
            return
        frame = self.win.capture(self.cfg.coords.capture_method)
        if frame is None:
            self.log("[Test] Capture trả về None.")
            return
        out = BASE_DIR / "test_capture.png"
        cv2.imwrite(str(out), frame)
        self.log(f"[Test] Chụp OK hwnd={hex(hwnd)} size={frame.shape[1]}x{frame.shape[0]} -> {out}")

    def _test_level_detect(self) -> None:
        if not self.save_from_ui():
            return
        frame = self.win.capture(self.cfg.coords.capture_method)
        if frame is None:
            self.log("[Test] Không chụp được cửa sổ game.")
            return
        lvl, score = self.vis.detect_card_level(frame, self.cfg.coords.roi_card_level, scale=self.cfg.coords.scale)
        self.log(f"[Test] Level detect: +{lvl} (score={score:.3f}, ROI={self.cfg.coords.roi_card_level})")

    def _test_ocr_price(self) -> None:
        if not self.save_from_ui():
            return
        frame = self.win.capture(self.cfg.coords.capture_method)
        if frame is None:
            self.log("[Test] Không chụp được cửa sổ game.")
            return
        val, raw = self.vis.ocr_int(frame, self.cfg.coords.roi_market_first_price)
        self.log(f"[Test] OCR giá dòng 1: int={val} raw='{raw}' (ROI={self.cfg.coords.roi_market_first_price})")

    def _pick_cursor_3s(self) -> None:
        if not self.save_from_ui():
            return
        self.log("[Picker] Đưa chuột tới điểm cần lấy trên cửa sổ game trong 3 giây...")

        def _worker() -> None:
            time.sleep(3.0)
            hwnd = self.win.find(self.cfg.coords.window_title_substr)
            if not hwnd:
                self.log("[Picker] Không tìm thấy cửa sổ game.")
                return
            cx, cy = self.win.get_cursor_client_pos()
            frame = self.win.capture(self.cfg.coords.capture_method)
            rgb = (0, 0, 0)
            if frame is not None and 0 <= cy < frame.shape[0] and 0 <= cx < frame.shape[1]:
                b, g, r = [int(v) for v in frame[cy, cx]]
                rgb = (r, g, b)
            self.log(f"[Picker] Client=[{cx}, {cy}] | RGB={list(rgb)}")

        threading.Thread(target=_worker, daemon=True).start()

    def _on_close(self) -> None:
        self.stop_all()
        self.vis.close()
        self.destroy()


if __name__ == "__main__":
    AutoUpgradeApp().mainloop()
