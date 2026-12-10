from __future__ import annotations

import ctypes
import time
from ctypes import wintypes
from typing import Optional, Tuple

import numpy as np
import win32con
import win32gui
import win32ui

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32

# DPI awareness so client coords match captured pixels 1:1
try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    try:
        user32.SetProcessDPIAware()
    except Exception:
        pass

INPUT_MOUSE = 0
INPUT_KEYBOARD = 1

MOUSEEVENTF_MOVE = 0x0001
MOUSEEVENTF_LEFTDOWN = 0x0002
MOUSEEVENTF_LEFTUP = 0x0004
MOUSEEVENTF_ABSOLUTE = 0x8000

KEYEVENTF_KEYUP = 0x0002
KEYEVENTF_UNICODE = 0x0004

PW_RENDERFULLCONTENT = 0x00000002

VK_BACK = 0x08
VK_RETURN = 0x0D
VK_CONTROL = 0x11
VK_SPACE = 0x20
VK_ESCAPE = 0x1B
VK_A = 0x41


class MOUSEINPUT(ctypes.Structure):
    _fields_ = [
        ("dx", wintypes.LONG),
        ("dy", wintypes.LONG),
        ("mouseData", wintypes.DWORD),
        ("dwFlags", wintypes.DWORD),
        ("time", wintypes.DWORD),
        ("dwExtraInfo", ctypes.POINTER(ctypes.c_ulong)),
    ]


class KEYBDINPUT(ctypes.Structure):
    _fields_ = [
        ("wVk", wintypes.WORD),
        ("wScan", wintypes.WORD),
        ("dwFlags", wintypes.DWORD),
        ("time", wintypes.DWORD),
        ("dwExtraInfo", ctypes.POINTER(ctypes.c_ulong)),
    ]


class _INPUT_UNION(ctypes.Union):
    _fields_ = [("mi", MOUSEINPUT), ("ki", KEYBDINPUT)]


class INPUT(ctypes.Structure):
    _fields_ = [("type", wintypes.DWORD), ("u", _INPUT_UNION)]


class POINT(ctypes.Structure):
    _fields_ = [("x", wintypes.LONG), ("y", wintypes.LONG)]


def _send_input(*inputs: INPUT) -> None:
    arr = (INPUT * len(inputs))(*inputs)
    user32.SendInput(len(inputs), ctypes.byref(arr), ctypes.sizeof(INPUT))


class GameWindow:
    def __init__(self, title_substr: str = "FC ONLINE") -> None:
        self.title_substr = title_substr
        self.hwnd: int = 0

    def find(self, title_substr: Optional[str] = None) -> int:
        if title_substr is not None:
            self.title_substr = title_substr
        needle = self.title_substr.lower()
        found: list[int] = []

        def _cb(hwnd: int, _extra: object) -> bool:
            if not win32gui.IsWindowVisible(hwnd):
                return True
            title = win32gui.GetWindowText(hwnd) or ""
            if needle in title.lower():
                found.append(hwnd)
            return True

        win32gui.EnumWindows(_cb, None)
        self.hwnd = found[0] if found else 0
        return self.hwnd

    def ensure_hwnd(self) -> int:
        if self.hwnd and win32gui.IsWindow(self.hwnd):
            return self.hwnd
        return self.find()

    def get_client_size(self) -> Tuple[int, int]:
        hwnd = self.ensure_hwnd()
        if not hwnd:
            return (0, 0)
        left, top, right, bottom = win32gui.GetClientRect(hwnd)
        return (right - left, bottom - top)

    def client_to_screen(self, x: int, y: int) -> Tuple[int, int]:
        hwnd = self.ensure_hwnd()
        if not hwnd:
            return (x, y)
        return win32gui.ClientToScreen(hwnd, (int(x), int(y)))

    def screen_to_client(self, sx: int, sy: int) -> Tuple[int, int]:
        hwnd = self.ensure_hwnd()
        if not hwnd:
            return (sx, sy)
        return win32gui.ScreenToClient(hwnd, (int(sx), int(sy)))

    def get_cursor_client_pos(self) -> Tuple[int, int]:
        pt = POINT()
        user32.GetCursorPos(ctypes.byref(pt))
        return self.screen_to_client(pt.x, pt.y)

    def focus(self) -> bool:
        hwnd = self.ensure_hwnd()
        if not hwnd:
            return False
        try:
            win32gui.SetForegroundWindow(hwnd)
            return True
        except Exception:
            return False

    def capture(self, method: str = "print_window") -> Optional[np.ndarray]:
        """Return BGR numpy image of the game client area."""
        hwnd = self.ensure_hwnd()
        if not hwnd:
            return None
        w, h = self.get_client_size()
        if w <= 0 or h <= 0:
            return None

        hwnd_dc = win32gui.GetDC(hwnd)
        mfc_dc = None
        save_dc = None
        bmp = None
        try:
            mfc_dc = win32ui.CreateDCFromHandle(hwnd_dc)
            save_dc = mfc_dc.CreateCompatibleDC()
            bmp = win32ui.CreateBitmap()
            bmp.CreateCompatibleBitmap(mfc_dc, w, h)
            save_dc.SelectObject(bmp)

            ok = 0
            if method == "print_window":
                ok = user32.PrintWindow(hwnd, save_dc.GetSafeHdc(), PW_RENDERFULLCONTENT | 1)
            if not ok:
                save_dc.BitBlt((0, 0), (w, h), mfc_dc, (0, 0), win32con.SRCCOPY)

            raw = bmp.GetBitmapBits(True)
            img = np.frombuffer(raw, dtype=np.uint8).reshape((h, w, 4))
            return img[:, :, :3].copy()  # BGRA -> BGR
        finally:
            if bmp is not None:
                win32gui.DeleteObject(bmp.GetHandle())
            if save_dc is not None:
                save_dc.DeleteDC()
            if mfc_dc is not None:
                mfc_dc.DeleteDC()
            win32gui.ReleaseDC(hwnd, hwnd_dc)

    def click_client(self, x: int, y: int, delay_ms: int = 120) -> None:
        sx, sy = self.client_to_screen(x, y)
        user32.SetCursorPos(sx, sy)
        time.sleep(0.02)
        down = INPUT(type=INPUT_MOUSE, u=_INPUT_UNION(mi=MOUSEINPUT(0, 0, 0, MOUSEEVENTF_LEFTDOWN, 0, None)))
        up = INPUT(type=INPUT_MOUSE, u=_INPUT_UNION(mi=MOUSEINPUT(0, 0, 0, MOUSEEVENTF_LEFTUP, 0, None)))
        _send_input(down, up)
        if delay_ms > 0:
            time.sleep(delay_ms / 1000.0)

    def press_vk(self, vk: int, delay_ms: int = 80) -> None:
        down = INPUT(type=INPUT_KEYBOARD, u=_INPUT_UNION(ki=KEYBDINPUT(vk, 0, 0, 0, None)))
        up = INPUT(type=INPUT_KEYBOARD, u=_INPUT_UNION(ki=KEYBDINPUT(vk, 0, KEYEVENTF_KEYUP, 0, None)))
        _send_input(down, up)
        if delay_ms > 0:
            time.sleep(delay_ms / 1000.0)

    def clear_and_type(self, text: str, delay_ms: int = 80) -> None:
        # Ctrl+A, Backspace
        ctrl_d = INPUT(type=INPUT_KEYBOARD, u=_INPUT_UNION(ki=KEYBDINPUT(VK_CONTROL, 0, 0, 0, None)))
        a_d = INPUT(type=INPUT_KEYBOARD, u=_INPUT_UNION(ki=KEYBDINPUT(VK_A, 0, 0, 0, None)))
        a_u = INPUT(type=INPUT_KEYBOARD, u=_INPUT_UNION(ki=KEYBDINPUT(VK_A, 0, KEYEVENTF_KEYUP, 0, None)))
        ctrl_u = INPUT(type=INPUT_KEYBOARD, u=_INPUT_UNION(ki=KEYBDINPUT(VK_CONTROL, 0, KEYEVENTF_KEYUP, 0, None)))
        _send_input(ctrl_d, a_d, a_u, ctrl_u)
        time.sleep(0.03)
        self.press_vk(VK_BACK, delay_ms=30)

        for ch in str(text):
            code = ord(ch)
            kd = INPUT(type=INPUT_KEYBOARD, u=_INPUT_UNION(ki=KEYBDINPUT(0, code, KEYEVENTF_UNICODE, 0, None)))
            ku = INPUT(type=INPUT_KEYBOARD, u=_INPUT_UNION(ki=KEYBDINPUT(0, code, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP, 0, None)))
            _send_input(kd, ku)
            time.sleep(0.015)
        if delay_ms > 0:
            time.sleep(delay_ms / 1000.0)
