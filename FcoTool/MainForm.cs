using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;

namespace FcoTool;

internal sealed class MainForm : Form
{
    private const int HkPin2Auto = 9001;
    private const int HkPin2Once = 9002;
    private const int HkUpgrade = 9003;
    private const int HkFodder = 9004;
    private const int HkStopAll = 9005;

    private readonly AppConfig _cfg;
    private readonly VisionEngine _vis = new();
    private readonly System.Windows.Forms.Timer _statusTimer;

    private CancellationTokenSource? _pinAutoCts;
    private CancellationTokenSource? _pinOnceCts;
    private CancellationTokenSource? _upgradeCts;
    private CancellationTokenSource? _fodderCts;

    private bool _pinAutoRunning;
    private bool _pinBusy;
    private bool _upgradeRunning;
    private bool _fodderRunning;

    // Theme
    private static readonly Color BgDark = Color.FromArgb(18, 22, 30);
    private static readonly Color CardBg = Color.FromArgb(28, 34, 46);
    private static readonly Color InputBg = Color.FromArgb(14, 18, 25);
    private static readonly Color AccentGreen = Color.FromArgb(34, 197, 94);
    private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
    private static readonly Color AccentRed = Color.FromArgb(239, 68, 68);
    private static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);
    private static readonly Color AccentPurple = Color.FromArgb(139, 92, 246);
    private static readonly Color TextMain = Color.FromArgb(236, 241, 248);
    private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);

    // Header
    private readonly Label _lblGameStatus;
    private readonly Label _lblEngineStatus;
    private readonly Button _btnElevate;

    // Tab 1: PIN2
    private TextBox _txtPin = null!;
    private Button _btnShowPin = null!;
    private CheckBox _chkRememberPin = null!;
    private Button _btnTogglePinAuto = null!;
    private Button _btnPinNow = null!;
    private PictureBox _picPreview = null!;
    private Label _lblOcrStatus = null!;
    private ComboBox _cmbClickMode = null!;
    private ComboBox _cmbPinCapture = null!;
    private NumericUpDown _numPinDelay = null!;
    private NumericUpDown _numPinHold = null!;
    private NumericUpDown _numPinRetry = null!;
    private NumericUpDown _numPinOffX = null!;
    private NumericUpDown _numPinOffY = null!;
    private CheckBox _chkBoxCenter = null!;

    // Tab 2: Upgrade
    private Button _btnToggleUpgrade = null!;
    private NumericUpDown _numTargetLvl = null!;
    private CheckBox _chkFastSpace = null!;
    private CheckBox _chkAutoBuy = null!;
    private CheckBox _chkProtectBp = null!;
    private NumericUpDown _numProtectFrom = null!;
    private CheckBox _chkSaveSs = null!;
    private NumericUpDown _numUpTick = null!;
    private NumericUpDown _numUpClick = null!;
    private NumericUpDown _numUpWait = null!;
    private readonly Dictionary<int, (NumericUpDown min, NumericUpDown max, NumericUpDown cnt)> _ruleInputs = new();

    // Tab 3: Fodder
    private Button _btnToggleFodder = null!;
    private NumericUpDown _numFodOvrMin = null!;
    private NumericUpDown _numFodOvrMax = null!;
    private NumericUpDown _numFodMaxPrice = null!;
    private NumericUpDown _numFodQty = null!;
    private ComboBox _cmbFodSort = null!;
    private CheckBox _chkFodGlxh = null!;
    private NumericUpDown _numFodTick = null!;
    private NumericUpDown _numFodClick = null!;

    // Tab 4: Coords & Test
    private TextBox _txtWinTitle = null!;
    private TextBox _txtAutoMuaRoot = null!;
    private ComboBox _cmbScale = null!;
    private ComboBox _cmbCapMethod = null!;
    private CheckBox _chkNofocusInput = null!;
    private CheckBox _chkHumanJitter = null!;
    private TextBox _txtCoordsJson = null!;

    // Log
    private readonly TextBox _txtLog;

    public MainForm()
    {
        _cfg = AppConfig.Load();
        _vis.Scale = _cfg.Coords.Scale;
        _vis.AutoMuaRoot = _cfg.Coords.AutoMuaRoot;

        string randTag = Random.Shared.Next(0x1000, 0xFFFF).ToString("x4");
        Text = $"Display Calibration Utility [{randTag}]";
        try
        {
            using Stream? icoStream = typeof(MainForm).Assembly.GetManifestResourceStream("FcoTool.Resources.icon.ico");
            if (icoStream != null) Icon = new Icon(icoStream);
        }
        catch { }
        Size = new Size(760, 740);
        MinimumSize = new Size(740, 700);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgDark;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 9.2f);

        // --- Header Panel ---
        var pnlHead = new Panel { Location = new Point(10, 10), Size = new Size(724, 52), BackColor = CardBg };
        _lblGameStatus = new Label
        {
            Location = new Point(12, 7),
            Size = new Size(372, 18),
            Text = "● Đang tìm FC Online (FIFAKC / fczf.exe)...",
            ForeColor = AccentAmber,
            Font = new Font("Segoe UI Semibold", 9.3f)
        };
        _lblEngineStatus = new Label
        {
            Location = new Point(12, 28),
            Size = new Size(372, 18),
            Text = "Trạng thái: Chờ lệnh",
            ForeColor = TextMuted,
            Font = new Font("Consolas", 8.8f)
        };

        _btnElevate = MakeBtn("Admin", 390, 11, 64, 30, AccentAmber, Color.Black);
        _btnElevate.Visible = false;
        _btnElevate.Click += (_, _) => RelaunchAsAdmin();

        var btnTax = MakeBtn("Tính Thuế", 460, 11, 78, 30, Color.FromArgb(51, 65, 85), TextMain);
        btnTax.Click += (_, _) => { using var frm = new FrmTax(); frm.ShowDialog(this); };

        var btnSaveTop = MakeBtn("Lưu", 544, 11, 68, 30, Color.FromArgb(51, 65, 85), TextMain);
        btnSaveTop.Click += (_, _) => { if (SaveFromUi()) Log($"Đã lưu cấu hình → {AppConfig.ConfigPath}"); };

        var btnStopAll = MakeBtn("DỪNG (F10)", 618, 11, 96, 30, AccentRed, TextMain);
        btnStopAll.Font = new Font("Segoe UI Bold", 9f, FontStyle.Bold);
        btnStopAll.Click += (_, _) => StopAll();

        pnlHead.Controls.AddRange(new Control[] { _lblGameStatus, _lblEngineStatus, _btnElevate, btnTax, btnSaveTop, btnStopAll });
        Controls.Add(pnlHead);

        // --- TabControl ---
        var tabs = new TabControl
        {
            Location = new Point(10, 70),
            Size = new Size(724, 476),
            Font = new Font("Segoe UI Semibold", 9.3f)
        };

        var tabUpgrade = new TabPage("  Auto Nâng Cấp (F8)  ") { BackColor = BgDark, ForeColor = TextMain };
        var tabFodder = new TabPage("  Auto Mua Phôi (F9)  ") { BackColor = BgDark, ForeColor = TextMain };
        var tabPin2 = new TabPage("  Tự nhập PIN2 (F6/F7)  ") { BackColor = BgDark, ForeColor = TextMain };
        var tabCoords = new TabPage("  Cài đặt & Tọa độ  ") { BackColor = BgDark, ForeColor = TextMain };

        BuildUpgradeTab(tabUpgrade);
        BuildFodderTab(tabFodder);
        BuildPin2Tab(tabPin2);
        BuildCoordsTab(tabCoords);

        tabs.TabPages.AddRange(new[] { tabUpgrade, tabFodder, tabPin2, tabCoords });
        Controls.Add(tabs);

        // --- Log Panel ---
        var pnlLog = new Panel { Location = new Point(10, 554), Size = new Size(724, 138), BackColor = CardBg };
        pnlLog.Controls.Add(new Label
        {
            Location = new Point(10, 5),
            Size = new Size(630, 16),
            Text = "NHẬT KÝ   |   F6: Auto PIN2 · F7: Nhập PIN2 ngay · F8: Auto Nâng Cấp · F9: Auto Mua Phôi · F10: Dừng tất cả",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI Semibold", 8.2f)
        });
        var btnClrLog = MakeBtn("Xóa log", 650, 2, 66, 20, Color.FromArgb(51, 65, 85), TextMuted);
        btnClrLog.Font = new Font("Segoe UI", 8f);
        btnClrLog.Click += (_, _) => _txtLog?.Clear();

        _txtLog = new TextBox
        {
            Location = new Point(10, 25),
            Size = new Size(704, 104),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = InputBg,
            ForeColor = Color.FromArgb(203, 213, 225),
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 8.6f)
        };
        pnlLog.Controls.Add(btnClrLog);
        pnlLog.Controls.Add(_txtLog);
        Controls.Add(pnlLog);

        LoadConfigToUi();

        _statusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _statusTimer.Tick += (_, _) => RefreshGameStatus();
        _statusTimer.Start();

        Load += (_, _) =>
        {
            NativeMethods.RegisterHotKey(Handle, HkPin2Auto, 0, NativeMethods.VK_F6);
            NativeMethods.RegisterHotKey(Handle, HkPin2Once, 0, NativeMethods.VK_F7);
            NativeMethods.RegisterHotKey(Handle, HkUpgrade, 0, NativeMethods.VK_F8);
            NativeMethods.RegisterHotKey(Handle, HkFodder, 0, NativeMethods.VK_F9);
            NativeMethods.RegisterHotKey(Handle, HkStopAll, 0, NativeMethods.VK_F10);
            RefreshGameStatus();
            Log($"Sẵn sàng. Quyền: {(GameWindow.IsCurrentProcessAdmin() ? "Admin" : "Standard")}. PIN2 DigitOCR (10×257) đã nạp.");
        };

        FormClosing += (_, _) =>
        {
            _statusTimer.Stop();
            StopAll();
            NativeMethods.UnregisterHotKey(Handle, HkPin2Auto);
            NativeMethods.UnregisterHotKey(Handle, HkPin2Once);
            NativeMethods.UnregisterHotKey(Handle, HkUpgrade);
            NativeMethods.UnregisterHotKey(Handle, HkFodder);
            NativeMethods.UnregisterHotKey(Handle, HkStopAll);
            SaveFromUi();
            _vis.Dispose();
            _picPreview.Image?.Dispose();
        };
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            switch (m.WParam.ToInt32())
            {
                case HkPin2Auto: TogglePin2Auto(); break;
                case HkPin2Once: TriggerPin2Once(); break;
                case HkUpgrade: ToggleUpgrade(); break;
                case HkFodder: ToggleFodder(); break;
                case HkStopAll: StopAll(); break;
            }
        }
        base.WndProc(ref m);
    }

    // ==================== TAB 1: PIN2 ====================
    private void BuildPin2Tab(TabPage page)
    {
        var cardTop = MakeCard(8, 8, 700, 108);
        cardTop.Controls.Add(MakeMuted("MÃ PIN CẤP 2 (4 chữ số)", 12, 8, 200));

        _txtPin = new TextBox
        {
            Location = new Point(12, 30),
            Size = new Size(190, 30),
            BackColor = InputBg,
            ForeColor = TextMain,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 13f, FontStyle.Bold),
            UseSystemPasswordChar = true,
            MaxLength = 8
        };
        _txtPin.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };

        _btnShowPin = MakeBtn("Hiện", 208, 30, 58, 30, Color.FromArgb(51, 65, 85), TextMain);
        _btnShowPin.Click += (_, _) =>
        {
            _txtPin.UseSystemPasswordChar = !_txtPin.UseSystemPasswordChar;
            _btnShowPin.Text = _txtPin.UseSystemPasswordChar ? "Hiện" : "Ẩn";
        };

        _chkRememberPin = new CheckBox
        {
            Location = new Point(278, 34),
            Size = new Size(165, 22),
            Text = "Nhớ PIN2 (DPAPI)",
            ForeColor = TextMain
        };

        _btnTogglePinAuto = MakeBtn("BẬT TỰ ĐỘNG PIN2 (F6)", 12, 68, 224, 32, AccentGreen, Color.Black);
        _btnTogglePinAuto.Font = new Font("Segoe UI Bold", 9.2f, FontStyle.Bold);
        _btnTogglePinAuto.Click += (_, _) => TogglePin2Auto();

        _btnPinNow = MakeBtn("NHẬP NGAY (F7)", 244, 68, 150, 32, AccentBlue, TextMain);
        _btnPinNow.Font = new Font("Segoe UI Bold", 9.2f, FontStyle.Bold);
        _btnPinNow.Click += (_, _) => TriggerPin2Once();

        var btnTestPin = MakeBtn("TEST OCR PIN2", 402, 68, 134, 32, Color.FromArgb(71, 85, 105), TextMain);
        btnTestPin.Click += (_, _) => RunTestPin2Ocr();

        cardTop.Controls.AddRange(new Control[] { _txtPin, _btnShowPin, _chkRememberPin, _btnTogglePinAuto, _btnPinNow, btnTestPin });
        page.Controls.Add(cardTop);

        // Preview
        var cardPrev = MakeCard(8, 124, 700, 174);
        cardPrev.Controls.Add(MakeMuted("XEM TRƯỚC OCR BÀN PHÍM 2×5", 12, 8, 260));
        _picPreview = new PictureBox
        {
            Location = new Point(12, 28),
            Size = new Size(676, 118),
            BackColor = InputBg,
            BorderStyle = BorderStyle.FixedSingle,
            SizeMode = PictureBoxSizeMode.Zoom
        };
        _lblOcrStatus = new Label
        {
            Location = new Point(12, 150),
            Size = new Size(676, 18),
            Text = "OCR: Chưa chụp (nhấn TEST OCR PIN2 hoặc Bật Tự Động)",
            ForeColor = TextMuted,
            Font = new Font("Consolas", 8.6f)
        };
        cardPrev.Controls.AddRange(new Control[] { _picPreview, _lblOcrStatus });
        page.Controls.Add(cardPrev);

        // PIN2 Settings
        var cardSet = MakeCard(8, 306, 700, 132);
        cardSet.Controls.Add(MakeMuted("CẤU HÌNH PIN2", 12, 8, 200));

        cardSet.Controls.Add(MakeLabel("Kiểu Click:", 12, 36, 74));
        _cmbClickMode = MakeCombo(90, 32, 176, new[] { "PostMessage (Nofocus)", "SendInput (Chuột thật)" });

        cardSet.Controls.Add(MakeLabel("Kiểu Chụp:", 286, 36, 74));
        _cmbPinCapture = MakeCombo(364, 32, 148, new[] { "Tự động", "PrintWindow", "Window BitBlt", "Desktop BitBlt" });

        _chkBoxCenter = new CheckBox
        {
            Location = new Point(526, 34),
            Size = new Size(166, 22),
            Text = "Click tâm số OCR",
            ForeColor = TextMain
        };

        cardSet.Controls.Add(MakeLabel("Delay giữa số (ms):", 12, 70, 122));
        _numPinDelay = MakeNum(138, 67, 68, 50, 2000, 160);

        cardSet.Controls.Add(MakeLabel("Giữ click (ms):", 224, 70, 94));
        _numPinHold = MakeNum(322, 67, 62, 10, 500, 40);

        cardSet.Controls.Add(MakeLabel("Thử tối đa (tránh khóa):", 402, 70, 148));
        _numPinRetry = MakeNum(554, 67, 56, 1, 5, 1);

        cardSet.Controls.Add(MakeLabel("Lệch ROI X (px @1280):", 12, 102, 148));
        _numPinOffX = MakeNum(164, 99, 64, -200, 200, 0);

        cardSet.Controls.Add(MakeLabel("Lệch ROI Y:", 248, 102, 74));
        _numPinOffY = MakeNum(326, 99, 64, -200, 200, 0);

        cardSet.Controls.AddRange(new Control[]
        {
            _cmbClickMode, _cmbPinCapture, _chkBoxCenter,
            _numPinDelay, _numPinHold, _numPinRetry, _numPinOffX, _numPinOffY
        });
        page.Controls.Add(cardSet);
    }

    // ==================== TAB 2: UPGRADE ====================
    private void BuildUpgradeTab(TabPage page)
    {
        var cardTop = MakeCard(8, 8, 700, 128);
        _btnToggleUpgrade = MakeBtn("BẬT AUTO NÂNG CẤP (F8)", 12, 10, 224, 34, AccentBlue, TextMain);
        _btnToggleUpgrade.Font = new Font("Segoe UI Bold", 9.2f, FontStyle.Bold);
        _btnToggleUpgrade.Click += (_, _) => ToggleUpgrade();

        cardTop.Controls.Add(MakeLabel("Mục tiêu thẻ (+):", 252, 18, 106));
        _numTargetLvl = MakeNum(360, 15, 56, 2, 12, 5);

        _chkFastSpace = new CheckBox { Location = new Point(432, 16), Size = new Size(250, 22), Text = "Nhấn Space bỏ qua hiệu ứng", ForeColor = TextMain };

        _chkProtectBp = new CheckBox { Location = new Point(12, 56), Size = new Size(166, 22), Text = "Bảo vệ BP từ mức +", ForeColor = TextMain };
        _numProtectFrom = MakeNum(180, 54, 52, 2, 12, 5);

        _chkAutoBuy = new CheckBox { Location = new Point(252, 56), Size = new Size(200, 22), Text = "Tự mua phôi khi hết", ForeColor = TextMain };
        _chkSaveSs = new CheckBox { Location = new Point(464, 56), Size = new Size(220, 22), Text = "Lưu ảnh khi đạt mục tiêu", ForeColor = TextMain };

        cardTop.Controls.Add(MakeLabel("Tick (ms):", 12, 92, 64));
        _numUpTick = MakeNum(78, 89, 72, 50, 5000, 250);

        cardTop.Controls.Add(MakeLabel("Delay click (ms):", 170, 92, 104));
        _numUpClick = MakeNum(278, 89, 72, 30, 3000, 180);

        cardTop.Controls.Add(MakeLabel("Chờ kết quả (ms):", 372, 92, 114));
        _numUpWait = MakeNum(490, 89, 80, 300, 10000, 1800);

        cardTop.Controls.AddRange(new Control[]
        {
            _btnToggleUpgrade, _numTargetLvl, _chkFastSpace,
            _chkProtectBp, _numProtectFrom, _chkAutoBuy, _chkSaveSs,
            _numUpTick, _numUpClick, _numUpWait
        });
        page.Controls.Add(cardTop);

        // Per-level rules (+1 .. +9)
        var cardTbl = MakeCard(8, 144, 700, 294);
        cardTbl.Controls.Add(MakeMuted("THIẾT LẬP PHÔI THEO TỪNG MỨC THẺ (+1 → +9)", 12, 8, 360));

        cardTbl.Controls.Add(MakeLabel("Mức thẻ", 20, 32, 90));
        cardTbl.Controls.Add(MakeLabel("OVR Min", 140, 32, 80));
        cardTbl.Controls.Add(MakeLabel("OVR Max", 260, 32, 80));
        cardTbl.Controls.Add(MakeLabel("Số phôi / lần", 380, 32, 100));

        for (int lvl = 1; lvl <= 9; lvl++)
        {
            int y = 56 + (lvl - 1) * 26;
            cardTbl.Controls.Add(new Label
            {
                Location = new Point(20, y + 2),
                Size = new Size(90, 20),
                Text = $"+{lvl} → +{lvl + 1}",
                ForeColor = TextMain,
                Font = new Font("Consolas", 9.5f, FontStyle.Bold)
            });

            var nMin = MakeNum(140, y, 76, 50, 140, 100 + lvl);
            var nMax = MakeNum(260, y, 76, 50, 140, 104 + lvl);
            var nCnt = MakeNum(380, y, 66, 1, 5, 5);
            _ruleInputs[lvl] = (nMin, nMax, nCnt);
            cardTbl.Controls.AddRange(new Control[] { nMin, nMax, nCnt });
        }
        page.Controls.Add(cardTbl);
    }

    // ==================== TAB 3: FODDER ====================
    private void BuildFodderTab(TabPage page)
    {
        var card = MakeCard(8, 8, 700, 260);
        _btnToggleFodder = MakeBtn("BẬT AUTO MUA PHÔI (F9)", 12, 12, 224, 36, AccentPurple, TextMain);
        _btnToggleFodder.Font = new Font("Segoe UI Bold", 9.2f, FontStyle.Bold);
        _btnToggleFodder.Click += (_, _) => ToggleFodder();
        card.Controls.Add(_btnToggleFodder);

        card.Controls.Add(MakeLabel("OVR từ:", 12, 68, 120));
        _numFodOvrMin = MakeNum(140, 65, 110, 50, 140, 105);

        card.Controls.Add(MakeLabel("OVR đến:", 320, 68, 120));
        _numFodOvrMax = MakeNum(448, 65, 110, 50, 140, 108);

        card.Controls.Add(MakeLabel("Giá tối đa (BP):", 12, 108, 120));
        _numFodMaxPrice = MakeNum(140, 105, 150, 0, 999_999_999_999m, 500_000_000);
        _numFodMaxPrice.ThousandsSeparator = true;

        card.Controls.Add(MakeLabel("Số phôi cần mua:", 320, 108, 120));
        _numFodQty = MakeNum(448, 105, 110, 1, 500, 20);

        card.Controls.Add(MakeLabel("Tick quét (ms):", 12, 148, 120));
        _numFodTick = MakeNum(140, 145, 110, 50, 5000, 300);

        card.Controls.Add(MakeLabel("Delay click (ms):", 320, 148, 120));
        _numFodClick = MakeNum(448, 145, 110, 30, 3000, 200);

        card.Controls.Add(MakeLabel("Sắp xếp phôi:", 12, 188, 120));
        _cmbFodSort = MakeCombo(140, 185, 140, new[] { "price_asc", "ovr_asc", "ovr_desc" });

        _chkFodGlxh = new CheckBox
        {
            Location = new Point(320, 187),
            Size = new Size(180, 22),
            Text = "Chế độ GLXH",
            ForeColor = TextMain
        };

        card.Controls.AddRange(new Control[]
        {
            _numFodOvrMin, _numFodOvrMax, _numFodMaxPrice, _numFodQty,
            _numFodTick, _numFodClick, _cmbFodSort, _chkFodGlxh
        });
        page.Controls.Add(card);
    }

    // ==================== TAB 4: COORDS & TEST ====================
    private void BuildCoordsTab(TabPage page)
    {
        var cardTop = MakeCard(8, 8, 700, 114);
        cardTop.Controls.Add(MakeLabel("Cửa sổ game:", 12, 14, 86));
        _txtWinTitle = new TextBox
        {
            Location = new Point(100, 11),
            Size = new Size(110, 24),
            BackColor = InputBg,
            ForeColor = TextMain,
            BorderStyle = BorderStyle.FixedSingle
        };

        cardTop.Controls.Add(MakeLabel("Scale:", 220, 14, 42));
        _cmbScale = MakeCombo(264, 11, 96, new[] { "Scale_100", "Scale_125", "Scale_150" });

        cardTop.Controls.Add(MakeLabel("Capture:", 370, 14, 56));
        _cmbCapMethod = MakeCombo(428, 11, 108, new[] { "print_window", "bitblt" });

        cardTop.Controls.Add(MakeLabel("Thư mục AutoMua:", 12, 48, 114));
        _txtAutoMuaRoot = new TextBox
        {
            Location = new Point(128, 45),
            Size = new Size(280, 24),
            BackColor = InputBg,
            ForeColor = TextMain,
            BorderStyle = BorderStyle.FixedSingle
        };

        var btnPick = MakeBtn("Pick Tọa Độ + RGB (3s)", 542, 10, 148, 28, AccentAmber, Color.Black);
        btnPick.Click += (_, _) => PickCursor3s();

        var btnTestCap = MakeBtn("Test Chụp", 418, 44, 82, 26, Color.FromArgb(51, 65, 85), TextMain);
        btnTestCap.Click += (_, _) => TestCapture();

        var btnTestLvl = MakeBtn("Test Mức Thẻ", 506, 44, 92, 26, Color.FromArgb(51, 65, 85), TextMain);
        btnTestLvl.Click += (_, _) => TestLevelDetect();

        var btnTestPrice = MakeBtn("Test OCR Giá", 604, 44, 86, 26, Color.FromArgb(51, 65, 85), TextMain);
        btnTestPrice.Click += (_, _) => TestOcrPrice();

        _chkNofocusInput = new CheckBox
        {
            Location = new Point(12, 82),
            Size = new Size(340, 22),
            Text = "Nofocus — Ấn trực tiếp trong game (không chiếm chuột)",
            ForeColor = AccentGreen
        };
        _chkHumanJitter = new CheckBox
        {
            Location = new Point(370, 82),
            Size = new Size(310, 22),
            Text = "Giả lập nhịp người (Jitter ±3px / ±25% + nghỉ ngắn)",
            ForeColor = TextMain
        };

        cardTop.Controls.AddRange(new Control[]
        {
            _txtWinTitle, _cmbScale, _cmbCapMethod, _txtAutoMuaRoot,
            btnPick, btnTestCap, btnTestLvl, btnTestPrice,
            _chkNofocusInput, _chkHumanJitter
        });
        page.Controls.Add(cardTop);

        var cardJson = MakeCard(8, 130, 700, 308);
        cardJson.Controls.Add(MakeMuted("TỌA ĐỘ & ROI (JSON — chỉnh sửa trực tiếp rồi bấm 'Lưu Config')", 12, 8, 520));
        _txtCoordsJson = new TextBox
        {
            Location = new Point(12, 28),
            Size = new Size(676, 270),
            Multiline = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BackColor = InputBg,
            ForeColor = Color.FromArgb(203, 213, 225),
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 8.8f)
        };
        cardJson.Controls.Add(_txtCoordsJson);
        page.Controls.Add(cardJson);
    }

    // ==================== CONFIG SYNC ====================
    private void LoadConfigToUi()
    {
        // PIN2
        _txtPin.Text = _cfg.GetSavedPin();
        _chkRememberPin.Checked = _cfg.Pin2.RememberPin;
        _cmbClickMode.SelectedIndex = Math.Clamp((int)_cfg.Pin2.ClickMode, 0, 1);
        _cmbPinCapture.SelectedIndex = Math.Clamp((int)_cfg.Pin2.CaptureMode, 0, 3);
        _chkBoxCenter.Checked = _cfg.Pin2.UseDetectedBoxCenter;
        _numPinDelay.Value = Math.Clamp(_cfg.Pin2.DigitDelayMs, 50, 2000);
        _numPinHold.Value = Math.Clamp(_cfg.Pin2.ClickHoldMs, 10, 500);
        _numPinRetry.Value = Math.Clamp(_cfg.Pin2.MaxConsecutiveAttempts, 1, 5);
        _numPinOffX.Value = Math.Clamp(_cfg.Pin2.RoiOffsetX, -200, 200);
        _numPinOffY.Value = Math.Clamp(_cfg.Pin2.RoiOffsetY, -200, 200);

        // Upgrade
        _numTargetLvl.Value = Math.Clamp(_cfg.Upgrade.TargetLevel, 2, 12);
        _chkFastSpace.Checked = _cfg.Upgrade.FastUpgradeSpace;
        _chkAutoBuy.Checked = _cfg.Upgrade.AutoBuyFodder;
        _chkProtectBp.Checked = _cfg.Upgrade.ProtectBp;
        _numProtectFrom.Value = Math.Clamp(_cfg.Upgrade.ProtectBpFromLevel, 2, 12);
        _chkSaveSs.Checked = _cfg.Upgrade.SaveScreenshotOnTarget;
        _numUpTick.Value = Math.Clamp(_cfg.Upgrade.TickMs, 50, 5000);
        _numUpClick.Value = Math.Clamp(_cfg.Upgrade.ClickDelayMs, 30, 3000);
        _numUpWait.Value = Math.Clamp(_cfg.Upgrade.ResultWaitMs, 300, 10000);
        foreach (var (lvl, ctrls) in _ruleInputs)
        {
            var r = _cfg.GetRule(lvl);
            ctrls.min.Value = Math.Clamp(r.OvrMin, 50, 140);
            ctrls.max.Value = Math.Clamp(r.OvrMax, 50, 140);
            ctrls.cnt.Value = Math.Clamp(r.FodderCount, 1, 5);
        }

        // Fodder
        _numFodOvrMin.Value = Math.Clamp(_cfg.Fodder.OvrMin, 50, 140);
        _numFodOvrMax.Value = Math.Clamp(_cfg.Fodder.OvrMax, 50, 140);
        _numFodMaxPrice.Value = Math.Clamp(_cfg.Fodder.MaxPriceBp, 0, 999_999_999_999L);
        _numFodQty.Value = Math.Clamp(_cfg.Fodder.Quantity, 1, 500);
        _numFodTick.Value = Math.Clamp(_cfg.Fodder.TickMs, 50, 5000);
        _numFodClick.Value = Math.Clamp(_cfg.Fodder.ClickDelayMs, 30, 3000);
        int sortIdx = _cmbFodSort.Items.IndexOf(_cfg.Fodder.SortMode);
        _cmbFodSort.SelectedIndex = sortIdx >= 0 ? sortIdx : 0;
        _chkFodGlxh.Checked = _cfg.Fodder.GlxhMode;

        // Coords
        _txtWinTitle.Text = _cfg.Coords.WindowTitleSubstr;
        _txtAutoMuaRoot.Text = _cfg.Coords.AutoMuaRoot;
        int scIdx = _cmbScale.Items.IndexOf(_cfg.Coords.Scale);
        _cmbScale.SelectedIndex = scIdx >= 0 ? scIdx : 0;
        int capIdx = _cmbCapMethod.Items.IndexOf(_cfg.Coords.CaptureMethod);
        _cmbCapMethod.SelectedIndex = capIdx >= 0 ? capIdx : 0;
        _chkNofocusInput.Checked = _cfg.Coords.NofocusInput;
        _chkHumanJitter.Checked = _cfg.Coords.HumanJitter;
        _txtCoordsJson.Text = JsonSerializer.Serialize(_cfg.Coords, new JsonSerializerOptions { WriteIndented = true });
    }

    private bool SaveFromUi()
    {
        try
        {
            _cfg.Pin2.RememberPin = _chkRememberPin.Checked;
            _cfg.SetSavedPin(_txtPin.Text.Trim());
            _cfg.Pin2.ClickMode = (ClickMode)_cmbClickMode.SelectedIndex;
            _cfg.Pin2.CaptureMode = (CaptureMode)_cmbPinCapture.SelectedIndex;
            _cfg.Pin2.UseDetectedBoxCenter = _chkBoxCenter.Checked;
            _cfg.Pin2.DigitDelayMs = (int)_numPinDelay.Value;
            _cfg.Pin2.ClickHoldMs = (int)_numPinHold.Value;
            _cfg.Pin2.MaxConsecutiveAttempts = (int)_numPinRetry.Value;
            _cfg.Pin2.RoiOffsetX = (int)_numPinOffX.Value;
            _cfg.Pin2.RoiOffsetY = (int)_numPinOffY.Value;

            _cfg.Upgrade.TargetLevel = (int)_numTargetLvl.Value;
            _cfg.Upgrade.FastUpgradeSpace = _chkFastSpace.Checked;
            _cfg.Upgrade.AutoBuyFodder = _chkAutoBuy.Checked;
            _cfg.Upgrade.ProtectBp = _chkProtectBp.Checked;
            _cfg.Upgrade.ProtectBpFromLevel = (int)_numProtectFrom.Value;
            _cfg.Upgrade.SaveScreenshotOnTarget = _chkSaveSs.Checked;
            _cfg.Upgrade.TickMs = (int)_numUpTick.Value;
            _cfg.Upgrade.ClickDelayMs = (int)_numUpClick.Value;
            _cfg.Upgrade.ResultWaitMs = (int)_numUpWait.Value;
            _cfg.Upgrade.LevelRules = _ruleInputs.OrderBy(k => k.Key)
                .Select(kv => new LevelRule
                {
                    Level = kv.Key,
                    OvrMin = (int)kv.Value.min.Value,
                    OvrMax = (int)kv.Value.max.Value,
                    FodderCount = (int)kv.Value.cnt.Value
                }).ToList();

            _cfg.Fodder.OvrMin = (int)_numFodOvrMin.Value;
            _cfg.Fodder.OvrMax = (int)_numFodOvrMax.Value;
            _cfg.Fodder.MaxPriceBp = (long)_numFodMaxPrice.Value;
            _cfg.Fodder.Quantity = (int)_numFodQty.Value;
            _cfg.Fodder.TickMs = (int)_numFodTick.Value;
            _cfg.Fodder.ClickDelayMs = (int)_numFodClick.Value;
            _cfg.Fodder.SortMode = _cmbFodSort.SelectedItem?.ToString() ?? "price_asc";
            _cfg.Fodder.GlxhMode = _chkFodGlxh.Checked;

            var parsedCoords = JsonSerializer.Deserialize<CoordsConfig>(_txtCoordsJson.Text);
            if (parsedCoords != null)
                _cfg.Coords = parsedCoords;

            _cfg.Coords.WindowTitleSubstr = _txtWinTitle.Text.Trim();
            _cfg.Coords.AutoMuaRoot = _txtAutoMuaRoot.Text.Trim();
            _cfg.Coords.Scale = _cmbScale.SelectedItem?.ToString() ?? "Scale_100";
            _cfg.Coords.CaptureMethod = _cmbCapMethod.SelectedItem?.ToString() ?? "print_window";
            _cfg.Coords.NofocusInput = _chkNofocusInput.Checked;
            _cfg.Coords.HumanJitter = _chkHumanJitter.Checked;

            if (_vis.AutoMuaRoot != _cfg.Coords.AutoMuaRoot || _vis.Scale != _cfg.Coords.Scale)
            {
                _vis.AutoMuaRoot = _cfg.Coords.AutoMuaRoot;
                _vis.Scale = _cfg.Coords.Scale;
                _vis.ResetCache();
            }

            _cfg.Save();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Lỗi JSON cấu hình: {ex.Message}", "Lỗi cấu hình", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    // ==================== PIN2 ACTIONS ====================
    private void TogglePin2Auto()
    {
        if (_pinAutoRunning)
        {
            StopPin2Auto();
            return;
        }
        string pin = _txtPin.Text.Trim();
        if (pin.Length < 4 || !pin.All(char.IsDigit))
        {
            Log("[PIN2] Nhập mã PIN2 hợp lệ (tối thiểu 4 số) trước khi bật.");
            return;
        }
        if (!SaveFromUi()) return;

        _pinAutoRunning = true;
        _btnTogglePinAuto.Text = "TẮT TỰ ĐỘNG PIN2 (F6)";
        _btnTogglePinAuto.BackColor = AccentRed;
        _btnTogglePinAuto.ForeColor = TextMain;
        SetEngineStatus("PIN2 Auto: Đang theo dõi bàn phím...", AccentGreen);

        _pinAutoCts?.Cancel();
        _pinAutoCts = new CancellationTokenSource();
        CancellationToken ct = _pinAutoCts.Token;

        Log("[PIN2] Đã BẬT tự động theo dõi màn hình mã cấp 2.");
        Task.Run(() => Pin2WatchLoop(ct), ct);
    }

    private void StopPin2Auto()
    {
        _pinAutoRunning = false;
        _pinAutoCts?.Cancel();
        _pinAutoCts = null;
        UiInvoke(() =>
        {
            _btnTogglePinAuto.Text = "BẬT TỰ ĐỘNG PIN2 (F6)";
            _btnTogglePinAuto.BackColor = AccentGreen;
            _btnTogglePinAuto.ForeColor = Color.Black;
            if (!_upgradeRunning && !_fodderRunning)
                SetEngineStatus("Trạng thái: Chờ lệnh", TextMuted);
        });
        Log("[PIN2] Đã TẮT theo dõi tự động.");
    }

    private void TriggerPin2Once()
    {
        if (_pinBusy) { Log("[PIN2] Đang nhập PIN2..."); return; }
        string pin = _txtPin.Text.Trim();
        if (pin.Length < 4 || !pin.All(char.IsDigit))
        {
            Log("[PIN2] Nhập mã PIN2 hợp lệ (tối thiểu 4 số).");
            return;
        }
        if (!SaveFromUi()) return;

        _pinOnceCts?.Cancel();
        _pinOnceCts = new CancellationTokenSource();
        CancellationToken ct = _pinOnceCts.Token;

        Task.Run(() =>
        {
            _pinBusy = true;
            try
            {
                Log("[PIN2] Kích hoạt nhập ngay...");
                var (ok, msg) = Pin2Engine.EnterPinSequence(pin, _cfg, ct, Log, UpdatePinPreview);
                Log(ok ? $"[PIN2 OK] {msg}" : $"[PIN2 LỖI] {msg}");
            }
            catch (OperationCanceledException) { Log("[PIN2] Đã hủy."); }
            finally { _pinBusy = false; }
        }, ct);
    }

    private void RunTestPin2Ocr()
    {
        if (!SaveFromUi()) return;
        GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
        if (game == null || game.Value.IsMinimized)
        {
            Log("[PIN2] Chưa thấy cửa sổ FC Online đang mở để Test OCR.");
            return;
        }
        using Bitmap? roi = Pin2Engine.CaptureKeypadRoi(game.Value, _cfg.Pin2, out Rectangle rect, out string method);
        if (roi == null) { Log("[PIN2] Không chụp được vùng bàn phím."); return; }

        KeypadOcrResult ocr = DigitOcr.RecognizeKeypad(roi);
        UpdatePinPreview(Pin2Engine.RenderPreview(roi, ocr), ocr);
        string map = ocr.AssignedDigits.Length == 10
            ? $"[{string.Join(" ", ocr.AssignedDigits.Take(5))} | {string.Join(" ", ocr.AssignedDigits.Skip(5))}]"
            : $"[{string.Join(" ", ocr.AssignedDigits)}]";
        Log($"[PIN2 Test] [{method}] ROI=({rect.X},{rect.Y},{rect.Width}x{rect.Height}) T={ocr.Threshold} -> {ocr.Reason} {map}");
    }

    private void Pin2WatchLoop(CancellationToken ct)
    {
        int stable = 0;
        int attempts = 0;
        bool waitGone = false;
        long cooldownUntil = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                Thread.Sleep(Math.Max(100, _cfg.Pin2.PollIntervalMs));
                if (ct.IsCancellationRequested || _pinBusy) continue;

                GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
                if (game == null || game.Value.IsMinimized)
                {
                    stable = 0; waitGone = false; attempts = 0;
                    continue;
                }

                using Bitmap? roi = Pin2Engine.CaptureKeypadRoi(game.Value, _cfg.Pin2, out _, out _);
                if (roi == null) { stable = 0; continue; }

                KeypadOcrResult ocr = DigitOcr.RecognizeKeypad(roi);
                if (!ocr.IsValidKeypad)
                {
                    stable = 0;
                    if (waitGone)
                    {
                        waitGone = false;
                        attempts = 0;
                        Log("[PIN2] Bàn phím đã đóng (xác thực OK). Sẵn sàng lần sau.");
                    }
                    continue;
                }

                UpdatePinPreview(Pin2Engine.RenderPreview(roi, ocr), ocr);
                if (Environment.TickCount64 < cooldownUntil) continue;

                if (waitGone && attempts >= _cfg.Pin2.MaxConsecutiveAttempts)
                {
                    Log($"[PIN2] Bàn phím vẫn hiện sau {attempts} lần thử — tự TẮT để tránh khóa acc!");
                    StopPin2Auto();
                    return;
                }

                if (++stable < 2) continue;

                string pin = string.Empty;
                Invoke(() => pin = _txtPin.Text.Trim());

                _pinBusy = true;
                try
                {
                    attempts++;
                    Log($"[PIN2] Phát hiện bàn phím! Đang tự nhập (lần {attempts}/{_cfg.Pin2.MaxConsecutiveAttempts})...");
                    var (ok, msg) = Pin2Engine.EnterPinSequence(pin, _cfg, ct, Log, UpdatePinPreview);
                    Log(ok ? $"[PIN2 OK] {msg}" : $"[PIN2 LỖI] {msg}");
                    waitGone = true;
                    stable = 0;
                    cooldownUntil = Environment.TickCount64 + Math.Max(1500, _cfg.Pin2.CooldownMs);
                }
                finally { _pinBusy = false; }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log($"[PIN2 ERR] {ex.Message}"); Thread.Sleep(500); }
        }
    }

    // ==================== UPGRADE & FODDER ACTIONS ====================
    private void ToggleUpgrade()
    {
        if (_upgradeRunning)
        {
            _upgradeCts?.Cancel();
            Log("[NângCấp] Đang gửi lệnh dừng...");
            return;
        }
        if (_fodderRunning)
        {
            Log("[NângCấp] Đang chạy Auto Mua Phôi — dừng trước khi chạy Nâng Cấp.");
            return;
        }
        if (!SaveFromUi()) return;

        _upgradeRunning = true;
        _btnToggleUpgrade.Text = "TẮT AUTO NÂNG CẤP (F8)";
        _btnToggleUpgrade.BackColor = AccentRed;

        _upgradeCts?.Cancel();
        _upgradeCts = new CancellationTokenSource();
        CancellationToken ct = _upgradeCts.Token;

        Task.Run(() =>
        {
            try
            {
                AutoEngines.RunUpgradeLoop(_cfg, _vis, ct, Log,
                    s => SetEngineStatus(s, AccentBlue));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log($"[NângCấp ERR] {ex.Message}"); }
            finally
            {
                _upgradeRunning = false;
                UiInvoke(() =>
                {
                    _btnToggleUpgrade.Text = "BẬT AUTO NÂNG CẤP (F8)";
                    _btnToggleUpgrade.BackColor = AccentBlue;
                    SetEngineStatus(_pinAutoRunning ? "PIN2 Auto: Đang theo dõi..." : "Trạng thái: Đã dừng",
                        _pinAutoRunning ? AccentGreen : TextMuted);
                });
            }
        }, ct);
    }

    private void ToggleFodder()
    {
        if (_fodderRunning)
        {
            _fodderCts?.Cancel();
            Log("[MuaPhôi] Đang gửi lệnh dừng...");
            return;
        }
        if (_upgradeRunning)
        {
            Log("[MuaPhôi] Đang chạy Auto Nâng Cấp — dừng trước khi chạy Mua Phôi.");
            return;
        }
        if (!SaveFromUi()) return;

        _fodderRunning = true;
        _btnToggleFodder.Text = "TẮT AUTO MUA PHÔI (F9)";
        _btnToggleFodder.BackColor = AccentRed;

        _fodderCts?.Cancel();
        _fodderCts = new CancellationTokenSource();
        CancellationToken ct = _fodderCts.Token;

        Task.Run(() =>
        {
            try
            {
                AutoEngines.RunFodderBuyerSync(_cfg, _vis, ct, Log,
                    s => SetEngineStatus(s, AccentAmber));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log($"[MuaPhôi ERR] {ex.Message}"); }
            finally
            {
                _fodderRunning = false;
                UiInvoke(() =>
                {
                    _btnToggleFodder.Text = "BẬT AUTO MUA PHÔI (F9)";
                    _btnToggleFodder.BackColor = AccentPurple;
                    SetEngineStatus(_pinAutoRunning ? "PIN2 Auto: Đang theo dõi..." : "Trạng thái: Đã dừng",
                        _pinAutoRunning ? AccentGreen : TextMuted);
                });
            }
        }, ct);
    }

    private void StopAll()
    {
        _pinOnceCts?.Cancel();
        _upgradeCts?.Cancel();
        _fodderCts?.Cancel();
        if (_pinAutoRunning) StopPin2Auto();
        else Log("Đã gửi lệnh DỪNG TẤT CẢ.");
    }

    // ==================== COORDS TEST TOOLS ====================
    private void TestCapture()
    {
        if (!SaveFromUi()) return;
        GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
        if (game == null || game.Value.IsMinimized) { Log("[Test] Không tìm thấy cửa sổ game."); return; }

        using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, _cfg.Coords.CaptureMethod);
        if (frame == null) { Log("[Test] Chụp ảnh thất bại."); return; }

        string outPath = Path.Combine(AppContext.BaseDirectory, "test_capture.png");
        frame.Save(outPath, ImageFormat.Png);
        Log($"[Test] Chụp OK hwnd=0x{game.Value.Hwnd.ToInt64():X} size={frame.Width}x{frame.Height} → {outPath}");
    }

    private void TestLevelDetect()
    {
        if (!SaveFromUi()) return;
        GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
        if (game == null || game.Value.IsMinimized) { Log("[Test] Không tìm thấy cửa sổ game."); return; }

        using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, _cfg.Coords.CaptureMethod);
        if (frame == null) { Log("[Test] Không chụp được game."); return; }

        var (lvl, score) = _vis.DetectCardLevel(frame, _cfg.Coords.RoiCardLevel, _cfg.Coords.Scale);
        Log($"[Test] Nhận diện mức thẻ: +{(lvl?.ToString() ?? "None")} (score={score:F3}, ROI=[{string.Join(",", _cfg.Coords.RoiCardLevel)}])");
    }

    private void TestOcrPrice()
    {
        if (!SaveFromUi()) return;
        GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
        if (game == null || game.Value.IsMinimized) { Log("[Test] Không tìm thấy cửa sổ game."); return; }

        using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, _cfg.Coords.CaptureMethod);
        if (frame == null) { Log("[Test] Không chụp được game."); return; }

        var (val, raw) = _vis.OcrInt(frame, _cfg.Coords.RoiMarketFirstPrice);
        Log($"[Test] OCR giá dòng 1: int={val?.ToString("N0") ?? "None"} raw='{raw}' (ROI=[{string.Join(",", _cfg.Coords.RoiMarketFirstPrice)}])");
    }

    private void PickCursor3s()
    {
        if (!SaveFromUi()) return;
        Log("[Picker] Đưa chuột tới điểm cần lấy trên cửa sổ game trong 3 giây...");
        Task.Run(() =>
        {
            Thread.Sleep(3000);
            GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
            if (game == null) { Log("[Picker] Không tìm thấy cửa sổ game."); return; }

            Point pt = GameWindow.GetCursorClientPos(game.Value.Hwnd);
            Color rgb = Color.Black;
            using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, _cfg.Coords.CaptureMethod);
            if (frame != null && pt.X >= 0 && pt.Y >= 0 && pt.X < frame.Width && pt.Y < frame.Height)
                rgb = frame.GetPixel(pt.X, pt.Y);

            Log($"[Picker] Client=[{pt.X}, {pt.Y}] | RGB=[{rgb.R}, {rgb.G}, {rgb.B}]");
        });
    }

    // ==================== HELPERS ====================
    private void RefreshGameStatus()
    {
        GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
        if (game == null)
        {
            _lblGameStatus.Text = "● Chưa thấy FC Online (FIFAKC / fczf.exe)";
            _lblGameStatus.ForeColor = AccentAmber;
            _btnElevate.Visible = false;
            return;
        }

        bool isAdmin = GameWindow.IsCurrentProcessAdmin();
        if (game.Value.IsMinimized)
        {
            _lblGameStatus.Text = $"● FC Online đang thu nhỏ (PID {game.Value.ProcessId})";
            _lblGameStatus.ForeColor = AccentAmber;
        }
        else if (GameWindow.LastPostBlockedByUipi && !isAdmin)
        {
            _lblGameStatus.Text = $"▲ FC Online ({game.Value.ClientWidth}×{game.Value.ClientHeight}) — Click bị chặn UIPI, cần Admin!";
            _lblGameStatus.ForeColor = AccentAmber;
        }
        else
        {
            _lblGameStatus.Text = $"● Đã kết nối FC Online ({game.Value.ClientWidth}×{game.Value.ClientHeight}, PID {game.Value.ProcessId})";
            _lblGameStatus.ForeColor = AccentGreen;
        }
        _btnElevate.Visible = !isAdmin;
    }

    private void RelaunchAsAdmin()
    {
        try
        {
            SaveFromUi();
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
            Close();
        }
        catch (Exception ex) { Log($"Không nâng quyền Admin được: {ex.Message}"); }
    }

    private void UpdatePinPreview(Bitmap annotated, KeypadOcrResult ocr)
    {
        if (IsDisposed) { annotated.Dispose(); return; }
        UiInvoke(() =>
        {
            if (IsDisposed) { annotated.Dispose(); return; }
            Image? old = _picPreview.Image;
            _picPreview.Image = annotated;
            old?.Dispose();

            string mapStr = ocr.AssignedDigits.Length == 10
                ? $"[{string.Join(" ", ocr.AssignedDigits.Take(5))} / {string.Join(" ", ocr.AssignedDigits.Skip(5))}]"
                : $"({ocr.Boxes.Count} ô)";
            _lblOcrStatus.Text = $"OCR: {ocr.Reason} | T={ocr.Threshold} {mapStr}";
            _lblOcrStatus.ForeColor = ocr.IsValidKeypad ? AccentGreen : AccentAmber;
        });
    }

    private void SetEngineStatus(string text, Color color) => UiInvoke(() =>
    {
        _lblEngineStatus.Text = text;
        _lblEngineStatus.ForeColor = color;
    });

    private void Log(string msg)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        UiInvoke(() =>
        {
            _txtLog.AppendText(line + Environment.NewLine);
            if (_txtLog.Lines.Length > 250)
            {
                _txtLog.Lines = _txtLog.Lines.Skip(_txtLog.Lines.Length - 180).ToArray();
                _txtLog.SelectionStart = _txtLog.TextLength;
                _txtLog.ScrollToCaret();
            }
        });
    }

    private void UiInvoke(Action action)
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(action);
        else action();
    }

    private static Panel MakeCard(int x, int y, int w, int h) =>
        new() { Location = new Point(x, y), Size = new Size(w, h), BackColor = CardBg };

    private static Label MakeMuted(string text, int x, int y, int w) => new()
    {
        Location = new Point(x, y), Size = new Size(w, 16), Text = text,
        ForeColor = TextMuted, Font = new Font("Segoe UI Semibold", 8.2f)
    };

    private static Label MakeLabel(string text, int x, int y, int w) => new()
    {
        Location = new Point(x, y), Size = new Size(w, 20), Text = text, ForeColor = TextMuted
    };

    private static Button MakeBtn(string text, int x, int y, int w, int h, Color bg, Color fg)
    {
        var b = new Button
        {
            Location = new Point(x, y), Size = new Size(w, h), Text = text,
            BackColor = bg, ForeColor = fg, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    private static ComboBox MakeCombo(int x, int y, int w, string[] items)
    {
        var cb = new ComboBox
        {
            Location = new Point(x, y), Size = new Size(w, 24),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = InputBg, ForeColor = TextMain, FlatStyle = FlatStyle.Flat
        };
        cb.Items.AddRange(items);
        cb.SelectedIndex = 0;
        return cb;
    }

    private static NumericUpDown MakeNum(int x, int y, int w, decimal min, decimal max, decimal val) => new()
    {
        Location = new Point(x, y), Size = new Size(w, 24),
        Minimum = min, Maximum = max, Value = Math.Clamp(val, min, max),
        BackColor = InputBg, ForeColor = TextMain, BorderStyle = BorderStyle.FixedSingle
    };
}
