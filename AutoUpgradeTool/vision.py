from __future__ import annotations

import ctypes
import os
import re
from pathlib import Path
from typing import Dict, List, Optional, Tuple

import cv2
import numpy as np

from config import AUTOMUA_ROOT, TEMPLATES_ROOT, TESS_DLL_PATH, TESSDATA_DIR


class Tesseract55:
    """Direct ctypes binding to AutoMua's bundled tesseract55.dll + tessdata."""

    def __init__(self, lang: str = "eng") -> None:
        self._dll = None
        self._handle = None
        libs_dir = str(AUTOMUA_ROOT / "libs")
        if hasattr(os, "add_dll_directory") and os.path.isdir(libs_dir):
            os.add_dll_directory(libs_dir)
        dll = ctypes.CDLL(str(TESS_DLL_PATH))

        dll.TessBaseAPICreate.restype = ctypes.c_void_p
        dll.TessBaseAPIDelete.argtypes = [ctypes.c_void_p]
        dll.TessBaseAPIInit3.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_char_p]
        dll.TessBaseAPIInit3.restype = ctypes.c_int
        dll.TessBaseAPISetVariable.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_char_p]
        dll.TessBaseAPISetVariable.restype = ctypes.c_int
        dll.TessBaseAPISetPageSegMode.argtypes = [ctypes.c_void_p, ctypes.c_int]
        dll.TessBaseAPISetImage.argtypes = [
            ctypes.c_void_p,
            ctypes.c_void_p,
            ctypes.c_int,
            ctypes.c_int,
            ctypes.c_int,
            ctypes.c_int,
        ]
        dll.TessBaseAPIGetUTF8Text.argtypes = [ctypes.c_void_p]
        dll.TessBaseAPIGetUTF8Text.restype = ctypes.c_void_p
        dll.TessDeleteText.argtypes = [ctypes.c_void_p]

        handle = dll.TessBaseAPICreate()
        rc = dll.TessBaseAPIInit3(handle, str(TESSDATA_DIR).encode("utf-8"), lang.encode("utf-8"))
        if rc != 0:
            dll.TessBaseAPIDelete(handle)
            raise RuntimeError(f"TessBaseAPIInit3 failed (rc={rc}) for tessdata={TESSDATA_DIR}")
        # PSM_SINGLE_LINE = 7
        dll.TessBaseAPISetPageSegMode(handle, 7)
        self._dll = dll
        self._handle = handle

    def close(self) -> None:
        if self._dll is not None and self._handle:
            self._dll.TessBaseAPIDelete(self._handle)
            self._handle = None

    def __del__(self) -> None:
        self.close()

    def read_text(self, gray_img: np.ndarray, whitelist: Optional[str] = None) -> str:
        if self._handle is None:
            raise RuntimeError("Tesseract55 handle is closed")
        if whitelist is not None:
            self._dll.TessBaseAPISetVariable(
                self._handle, b"tessedit_char_whitelist", whitelist.encode("utf-8")
            )
        img = np.ascontiguousarray(gray_img, dtype=np.uint8)
        h, w = img.shape[:2]
        bpp = 1 if img.ndim == 2 else img.shape[2]
        bpl = w * bpp
        self._dll.TessBaseAPISetImage(self._handle, img.ctypes.data, w, h, bpp, bpl)
        ptr = self._dll.TessBaseAPIGetUTF8Text(self._handle)
        if not ptr:
            return ""
        try:
            return ctypes.string_at(ptr).decode("utf-8", errors="ignore").strip()
        finally:
            self._dll.TessDeleteText(ptr)


class VisionEngine:
    def __init__(self, scale: str = "Scale_100") -> None:
        self.scale = scale
        self._ocr: Optional[Tesseract55] = None
        self._level_templates: Dict[str, Dict[int, np.ndarray]] = {}
        self._misc_templates: Dict[str, Dict[str, np.ndarray]] = {}

    @property
    def ocr(self) -> Tesseract55:
        if self._ocr is None:
            self._ocr = Tesseract55("eng")
        return self._ocr

    def close(self) -> None:
        if self._ocr is not None:
            self._ocr.close()
            self._ocr = None

    def _load_scale_templates(self, scale: str) -> None:
        if scale in self._level_templates:
            return
        tdir = TEMPLATES_ROOT / scale / "templates"
        levels: Dict[int, np.ndarray] = {}
        misc: Dict[str, np.ndarray] = {}
        if tdir.is_dir():
            for lvl in range(1, 13):
                p = tdir / f"the{lvl}.bmp"
                if p.exists():
                    img = cv2.imread(str(p), cv2.IMREAD_COLOR)
                    if img is not None:
                        levels[lvl] = img
            for name in ("check.bmp", "arrow_up.bmp", "icon_chat.bmp"):
                p = tdir / name
                if p.exists():
                    img = cv2.imread(str(p), cv2.IMREAD_COLOR)
                    if img is not None:
                        misc[name] = img
        self._level_templates[scale] = levels
        self._misc_templates[scale] = misc

    @staticmethod
    def crop(frame: np.ndarray, roi: List[int]) -> np.ndarray:
        x, y, w, h = [int(v) for v in roi]
        fh, fw = frame.shape[:2]
        x1 = max(0, min(fw - 1, x))
        y1 = max(0, min(fh - 1, y))
        x2 = max(x1 + 1, min(fw, x + w))
        y2 = max(y1 + 1, min(fh, y + h))
        return frame[y1:y2, x1:x2]

    def detect_card_level(
        self, frame: np.ndarray, roi: List[int], scale: Optional[str] = None, threshold: float = 0.78
    ) -> Tuple[Optional[int], float]:
        sc = scale or self.scale
        self._load_scale_templates(sc)
        patch = self.crop(frame, roi)
        best_lvl: Optional[int] = None
        best_score = -1.0
        for lvl, tmpl in self._level_templates.get(sc, {}).items():
            th, tw = tmpl.shape[:2]
            if patch.shape[0] < th or patch.shape[1] < tw:
                continue
            res = cv2.matchTemplate(patch, tmpl, cv2.TM_CCOEFF_NORMED)
            _, max_val, _, _ = cv2.minMaxLoc(res)
            if max_val > best_score:
                best_score = float(max_val)
                best_lvl = lvl
        if best_score < threshold:
            return (None, best_score)
        return (best_lvl, best_score)

    def match_named_template(
        self,
        frame: np.ndarray,
        template_name: str,
        roi: Optional[List[int]] = None,
        scale: Optional[str] = None,
        threshold: float = 0.80,
    ) -> Tuple[bool, float, Tuple[int, int]]:
        sc = scale or self.scale
        self._load_scale_templates(sc)
        tmpl = self._misc_templates.get(sc, {}).get(template_name)
        if tmpl is None:
            return (False, 0.0, (0, 0))
        ox, oy = (int(roi[0]), int(roi[1])) if roi else (0, 0)
        patch = self.crop(frame, roi) if roi else frame
        th, tw = tmpl.shape[:2]
        if patch.shape[0] < th or patch.shape[1] < tw:
            return (False, 0.0, (0, 0))
        res = cv2.matchTemplate(patch, tmpl, cv2.TM_CCOEFF_NORMED)
        _, max_val, _, max_loc = cv2.minMaxLoc(res)
        cx = ox + max_loc[0] + tw // 2
        cy = oy + max_loc[1] + th // 2
        return (float(max_val) >= threshold, float(max_val), (cx, cy))

    def check_color(self, frame: np.ndarray, x: int, y: int, rgb: List[int], tol: int = 35) -> Tuple[bool, Tuple[int, int, int]]:
        fh, fw = frame.shape[:2]
        if not (0 <= x < fw and 0 <= y < fh):
            return (False, (0, 0, 0))
        b, g, r = [int(v) for v in frame[y, x]]
        ok = abs(r - rgb[0]) <= tol and abs(g - rgb[1]) <= tol and abs(b - rgb[2]) <= tol
        return (ok, (r, g, b))

    def _preprocess_for_ocr(self, patch: np.ndarray, invert: bool = False) -> np.ndarray:
        gray = cv2.cvtColor(patch, cv2.COLOR_BGR2GRAY)
        up = cv2.resize(gray, None, fx=3.0, fy=3.0, interpolation=cv2.INTER_CUBIC)
        _, bw = cv2.threshold(up, 0, 255, cv2.THRESH_BINARY + cv2.THRESH_OTSU)
        if invert:
            bw = 255 - bw
        # Add white border for Tesseract stability
        return cv2.copyMakeBorder(bw, 10, 10, 10, 10, cv2.BORDER_CONSTANT, value=255)

    def ocr_int(self, frame: np.ndarray, roi: List[int]) -> Tuple[Optional[int], str]:
        patch = self.crop(frame, roi)
        # Try normal + inverted (game UI often uses white text on dark bg -> invert gives black on white)
        for inv in (True, False):
            prep = self._preprocess_for_ocr(patch, invert=inv)
            txt = self.ocr.read_text(prep, whitelist="0123456789,.")
            digits = re.sub(r"[^0-9]", "", txt)
            if digits:
                return (int(digits), txt)
        return (None, "")

    def ocr_text(self, frame: np.ndarray, roi: List[int]) -> str:
        patch = self.crop(frame, roi)
        prep = self._preprocess_for_ocr(patch, invert=True)
        return self.ocr.read_text(prep, whitelist="")

    @staticmethod
    def has_fodder_content(frame: np.ndarray, roi: List[int], variance_thresh: float = 120.0) -> bool:
        """Fast check whether fodder list area has player rows or is blank/empty."""
        patch = VisionEngine.crop(frame, roi)
        gray = cv2.cvtColor(patch, cv2.COLOR_BGR2GRAY)
        return float(np.var(gray)) >= variance_thresh
