from __future__ import annotations

import json
from dataclasses import asdict, dataclass, field
from pathlib import Path
from typing import Dict, List, Tuple

BASE_DIR = Path(__file__).resolve().parent
CONFIG_PATH = BASE_DIR / "config.json"
AUTOMUA_ROOT = Path(r"C:\Program Files\AutoMua")
TEMPLATES_ROOT = AUTOMUA_ROOT / "_dump" / "images"
TESS_DLL_PATH = AUTOMUA_ROOT / "libs" / "tesseract55.dll"
TESSDATA_DIR = AUTOMUA_ROOT / "tessdata"


@dataclass
class LevelRule:
    level: int
    ovr_min: int = 100
    ovr_max: int = 110
    fodder_count: int = 5


@dataclass
class UpgradeConfig:
    target_level: int = 5
    fast_upgrade_space: bool = True
    protect_bp: bool = False
    protect_bp_from_level: int = 5
    auto_buy_fodder: bool = True
    save_screenshot_on_target: bool = True
    screenshot_dir: str = str(BASE_DIR / "screenshots")
    tick_ms: int = 250
    click_delay_ms: int = 180
    result_wait_ms: int = 1800
    level_rules: List[LevelRule] = field(
        default_factory=lambda: [
            LevelRule(level=lvl, ovr_min=100 + lvl, ovr_max=104 + lvl, fodder_count=5)
            for lvl in range(1, 10)
        ]
    )


@dataclass
class FodderConfig:
    ovr_min: int = 105
    ovr_max: int = 108
    max_price_bp: int = 500_000_000
    quantity: int = 20
    sort_mode: str = "price_asc"  # price_asc | ovr_asc | ovr_desc
    glxh_mode: bool = False
    tick_ms: int = 300
    click_delay_ms: int = 200


@dataclass
class CoordsConfig:
    # Target game window & capture settings
    window_title_substr: str = "FC ONLINE"
    scale: str = "Scale_100"  # Scale_100 | Scale_125 | Scale_150
    capture_method: str = "print_window"  # print_window | bitblt

    # ROIs: [x, y, w, h] in game client coordinates — calibrate via tab "Tọa Độ & Test"
    # // FILL: pick exact rects from your FCO resolution & Windows DPI scale
    roi_card_level: List[int] = field(default_factory=lambda: [240, 180, 60, 40])
    roi_player_ovr: List[int] = field(default_factory=lambda: [200, 140, 70, 35])
    roi_success_rate: List[int] = field(default_factory=lambda: [620, 480, 100, 35])
    roi_fodder_list: List[int] = field(default_factory=lambda: [780, 220, 420, 420])
    roi_market_first_price: List[int] = field(default_factory=lambda: [760, 290, 180, 32])
    roi_market_full_banner: List[int] = field(default_factory=lambda: [460, 320, 360, 80])

    # Click points: [x, y] in game client coordinates
    # // FILL: pick exact points via "Pick (3s)" button in GUI
    pt_tab_market: List[int] = field(default_factory=lambda: [520, 55])
    pt_tab_upgrade: List[int] = field(default_factory=lambda: [640, 55])
    pt_upgrade_btn: List[int] = field(default_factory=lambda: [640, 620])
    pt_upgrade_confirm: List[int] = field(default_factory=lambda: [640, 460])
    pt_protect_bp_checkbox: List[int] = field(default_factory=lambda: [510, 560])
    pt_protect_bp_confirm: List[int] = field(default_factory=lambda: [640, 460])
    pt_fodder_sort: List[int] = field(default_factory=lambda: [1080, 185])
    pt_fodder_slots: List[List[int]] = field(
        default_factory=lambda: [
            [860, 260],
            [860, 315],
            [860, 370],
            [860, 425],
            [860, 480],
        ]
    )

    # Market fodder buying points
    pt_market_search_tab: List[int] = field(default_factory=lambda: [320, 120])
    pt_market_ovr_min: List[int] = field(default_factory=lambda: [420, 210])
    pt_market_ovr_max: List[int] = field(default_factory=lambda: [500, 210])
    pt_market_max_price: List[int] = field(default_factory=lambda: [460, 260])
    pt_market_search_btn: List[int] = field(default_factory=lambda: [580, 310])
    pt_market_first_row: List[int] = field(default_factory=lambda: [520, 305])
    pt_market_buy_btn: List[int] = field(default_factory=lambda: [1020, 620])
    pt_market_buy_confirm: List[int] = field(default_factory=lambda: [640, 460])

    # Color checks: {"rgb": [R, G, B], "tol": 25}
    color_upgrade_ready: Dict[str, object] = field(
        default_factory=lambda: {"rgb": [40, 180, 99], "tol": 45}
    )
    color_protect_checked: Dict[str, object] = field(
        default_factory=lambda: {"rgb": [40, 180, 99], "tol": 45}
    )


@dataclass
class AppConfig:
    upgrade: UpgradeConfig = field(default_factory=UpgradeConfig)
    fodder: FodderConfig = field(default_factory=FodderConfig)
    coords: CoordsConfig = field(default_factory=CoordsConfig)

    def get_rule(self, level: int) -> LevelRule:
        for r in self.upgrade.level_rules:
            if r.level == level:
                return r
        return LevelRule(level=level, ovr_min=self.fodder.ovr_min, ovr_max=self.fodder.ovr_max, fodder_count=5)

    def save(self, path: Path = CONFIG_PATH) -> None:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(asdict(self), indent=2, ensure_ascii=False), encoding="utf-8")

    @classmethod
    def load(cls, path: Path = CONFIG_PATH) -> "AppConfig":
        if not path.exists():
            cfg = cls()
            cfg.save(path)
            return cfg
        raw = json.loads(path.read_text(encoding="utf-8"))
        up_raw = raw.get("upgrade", {})
        rules = [LevelRule(**r) for r in up_raw.get("level_rules", [])]
        up_kwargs = {k: v for k, v in up_raw.items() if k != "level_rules"}
        upgrade = UpgradeConfig(**up_kwargs)
        if rules:
            upgrade.level_rules = rules
        fodder = FodderConfig(**raw.get("fodder", {}))
        coords = CoordsConfig(**raw.get("coords", {}))
        return cls(upgrade=upgrade, fodder=fodder, coords=coords)
