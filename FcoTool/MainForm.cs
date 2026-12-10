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

    // Sidebar & Pages
    private readonly List<SidebarNavButton> _navButtons = new();
    private readonly Panel[] _pages = new Panel[4];
    private readonly Label _lblGameBadge;
    private readonly Label _lblEngineBadge;
    private readonly RoundedButton _btnElevate;

    // Page 0: Upgrade
    private RoundedButton _btnToggleUpgrade = null!;
    private NumericUpDown _numTargetLvl = null!;
    private CheckBox _chkFastSpace = null!;
    private CheckBox _chkAutoBuy = null!;
    private CheckBox _chkProtectBp = null!;
    private NumericUpDown _numProtectFrom = null!;
    private CheckBox _chkSaveSs = null!;
    private ComboBox _cmbUpgradeSort = null!;
    private NumericUpDown _numUpTick = null!;
    private NumericUpDown _numUpClick = null!;
    private NumericUpDown _numUpWait = null!;
    private DataGridView _dgvRules = null!;

    // Page 1: Fodder
    private RoundedButton _btnToggleFodder = null!;
    private NumericUpDown _numFodOvrMin = null!;
    private NumericUpDown _numFodOvrMax = null!;
    private NumericUpDown _numFodMaxPrice = null!;
    private NumericUpDown _numFodQty = null!;
    private ComboBox _cmbFodSort = null!;
    private CheckBox _chkFodGlxh = null!;
    private NumericUpDown _numFodTick = null!;
    private NumericUpDown _numFodClick = null!;

    // Page 2: PIN2
    private TextBox _txtPin = null!;
    private RoundedButton _btnShowPin = null!;
    private CheckBox _chkRememberPin = null!;
    private RoundedButton _btnTogglePinAuto = null!;
    private RoundedButton _btnPinNow = null!;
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

    // Page 3: Settings & Coords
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
        Size = new Size(880, 700);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = UiTheme.BgWindow;
        ForeColor = UiTheme.TextPrimary;
        Font = new Font("Segoe UI", 9.3f);
        DoubleBuffered = true;

        Icon? appIco = LoadEmbeddedIcon("icon.ico");
        if (appIco != null) Icon = appIco;

        // ==================== LEFT SIDEBAR ====================
        var sidebar = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(206, ClientSize.Height),
            BackColor = UiTheme.BgSidebar
        };
        sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
        };

        // Brand / Connection Header
        var picLogo = new PictureBox
        {
            Location = new Point(14, 14),
            Size = new Size(28, 28),
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = appIco?.ToBitmap()
        };
        sidebar.Controls.Add(picLogo);
        sidebar.Controls.Add(new Label
        {
            Location = new Point(48, 13),
            Size = new Size(148, 20),
            Text = "DisplayHelper",
            ForeColor = UiTheme.TextPrimary,
            Font = new Font("Segoe UI Bold", 11f, FontStyle.Bold)
        });
        sidebar.Controls.Add(new Label
        {
            Location = new Point(49, 32),
            Size = new Size(146, 15),
            Text = "Nofocus · External v1.1",
            ForeColor = UiTheme.TextDim,
            Font = new Font("Segoe UI", 7.8f)
        });

        var statusCard = new RoundedCard
        {
            Location = new Point(12, 56),
            Size = new Size(182, 54),
            FillColor = Color.FromArgb(14, 19, 30),
            BorderColor = UiTheme.BorderSubtle,
            Radius = 8
        };
        _lblGameBadge = new Label
        {
            Location = new Point(10, 8),
            Size = new Size(162, 18),
            Text = "● Chờ FC Online...",
            ForeColor = UiTheme.AccentAmber,
            Font = new Font("Segoe UI Semibold", 8.5f)
        };
        _lblEngineBadge = new Label
        {
            Location = new Point(10, 28),
            Size = new Size(162, 16),
            Text = "Trạng thái: Sẵn sàng",
            ForeColor = UiTheme.TextSecondary,
            Font = new Font("Consolas", 8f)
        };
        statusCard.Controls.AddRange(new Control[] { _lblGameBadge, _lblEngineBadge });
        sidebar.Controls.Add(statusCard);

        sidebar.Controls.Add(new Label
        {
            Location = new Point(16, 124),
            Size = new Size(160, 16),
            Text = "CHỨC NĂNG",
            ForeColor = UiTheme.TextDim,
            Font = new Font("Segoe UI Semibold", 7.8f)
        });

        AddNavItem(sidebar, 0, "Auto Nâng Cấp", "F8", UiTheme.AccentBlue, 144);
        AddNavItem(sidebar, 1, "Auto Mua Phôi", "F9", UiTheme.AccentPurple, 188);
        AddNavItem(sidebar, 2, "Tự nhập PIN2", "F6", UiTheme.AccentGreen, 232);
        AddNavItem(sidebar, 3, "Cài đặt & Tọa độ", "", UiTheme.AccentAmber, 276);

        // Sidebar Utility Buttons
        sidebar.Controls.Add(new Label
        {
            Location = new Point(16, 336),
            Size = new Size(160, 16),
            Text = "TIỆN ÍCH",
            ForeColor = UiTheme.TextDim,
            Font = new Font("Segoe UI Semibold", 7.8f)
        });

        var btnTax = new RoundedButton
        {
            Location = new Point(12, 358),
            Size = new Size(182, 34),
            Text = "Tính Thuế Cầu Thủ",
            NormalColor = UiTheme.BtnNeutral,
            HoverColor = Color.FromArgb(56, 68, 92)
        };
        btnTax.Click += (_, _) => { using var f = new FrmTax(); f.ShowDialog(this); };

        var btnSave = new RoundedButton
        {
            Location = new Point(12, 400),
            Size = new Size(88, 34),
            Text = "Lưu",
            Image = LoadEmbeddedPng("save.png", 16, 16),
            NormalColor = UiTheme.BtnNeutral,
            HoverColor = Color.FromArgb(56, 68, 92)
        };
        btnSave.Click += (_, _) => { if (SaveFromUi()) Log($"Đã lưu cấu hình → {AppConfig.ConfigPath}"); };

        var btnReset = new RoundedButton
        {
            Location = new Point(106, 400),
            Size = new Size(88, 34),
            Text = "Reset",
            Image = LoadEmbeddedPng("reset.png", 16, 16),
            NormalColor = UiTheme.BtnNeutral,
            HoverColor = Color.FromArgb(56, 68, 92)
        };
        btnReset.Click += (_, _) => ResetDefaults();

        _btnElevate = new RoundedButton
        {
            Location = new Point(12, 442),
            Size = new Size(182, 34),
            Text = "Chạy quyền Admin",
            NormalColor = UiTheme.AccentAmber,
            HoverColor = Color.FromArgb(251, 180, 36),
            ForeColor = Color.Black,
            Visible = !GameWindow.IsCurrentProcessAdmin()
        };
        _btnElevate.Click += (_, _) => RelaunchAsAdmin();

        var btnStopAll = new RoundedButton
        {
            Location = new Point(12, ClientSize.Height - 54),
            Size = new Size(182, 40),
            Text = "DỪNG TẤT CẢ (F10)",
            NormalColor = UiTheme.AccentRed,
            HoverColor = Color.FromArgb(248, 92, 92),
            Font = new Font("Segoe UI Bold", 9.4f, FontStyle.Bold)
        };
        btnStopAll.Click += (_, _) => StopAll();

        sidebar.Controls.AddRange(new Control[] { btnTax, btnSave, btnReset, _btnElevate, btnStopAll });
        Controls.Add(sidebar);

        // ==================== RIGHT CONTENT CONTAINER ====================
        var contentHost = new Panel
        {
            Location = new Point(216, 10),
            Size = new Size(ClientSize.Width - 226, 496),
            BackColor = UiTheme.BgWindow
        };
        Controls.Add(contentHost);

        for (int i = 0; i < 4; i++)
        {
            _pages[i] = new Panel
            {
                Location = new Point(0, 0),
                Size = contentHost.Size,
                Dock = DockStyle.Fill,
                BackColor = UiTheme.BgWindow,
                Visible = true
            };
            contentHost.Controls.Add(_pages[i]);
        }

        BuildUpgradePage(_pages[0], contentHost.Width);
        BuildFodderPage(_pages[1], contentHost.Width);
        BuildPin2Page(_pages[2], contentHost.Width);
        BuildSettingsPage(_pages[3], contentHost.Width);
        SelectPage(0);

        // ==================== BOTTOM LOG CARD ====================
        var logCard = new RoundedCard
        {
            Location = new Point(216, 514),
            Size = new Size(ClientSize.Width - 226, ClientSize.Height - 524),
            Radius = 10
        };
        logCard.Controls.Add(new Label
        {
            Location = new Point(12, 7),
            Size = new Size(510, 16),
            Text = "NHẬT KÝ HOẠT ĐỘNG   ·   F6 Auto PIN2  |  F7 Nhập PIN2  |  F8 Nâng Cấp  |  F9 Mua Phôi  |  F10 Dừng",
            ForeColor = UiTheme.TextDim,
            Font = new Font("Segoe UI Semibold", 7.9f)
        });
        var btnClrLog = new RoundedButton
        {
            Location = new Point(logCard.Width - 74, 4),
            Size = new Size(64, 20),
            Text = "Xóa",
            Radius = 5,
            NormalColor = UiTheme.BtnNeutral,
            HoverColor = Color.FromArgb(58, 70, 96),
            Font = new Font("Segoe UI", 7.8f)
        };
        btnClrLog.Click += (_, _) => _txtLog?.Clear();

        _txtLog = new TextBox
        {
            Location = new Point(12, 27),
            Size = new Size(logCard.Width - 24, logCard.Height - 36),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = UiTheme.BgInput,
            ForeColor = Color.FromArgb(203, 213, 225),
            BorderStyle = BorderStyle.None,
            Font = new Font("Consolas", 8.5f)
        };
        logCard.Controls.AddRange(new Control[] { btnClrLog, _txtLog });
        Controls.Add(logCard);

        LoadConfigToUi();

        _statusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _statusTimer.Tick += (_, _) => RefreshGameStatus();
        _statusTimer.Start();

        Load += (_, _) =>
        {
            DwmHelper.EnableDarkTitleBar(Handle);
            NativeMethods.RegisterHotKey(Handle, HkPin2Auto, 0, NativeMethods.VK_F6);
            NativeMethods.RegisterHotKey(Handle, HkPin2Once, 0, NativeMethods.VK_F7);
            NativeMethods.RegisterHotKey(Handle, HkUpgrade, 0, NativeMethods.VK_F8);
            NativeMethods.RegisterHotKey(Handle, HkFodder, 0, NativeMethods.VK_F9);
            NativeMethods.RegisterHotKey(Handle, HkStopAll, 0, NativeMethods.VK_F10);
            RefreshGameStatus();
            Log($"Sẵn sàng. Quyền: {(GameWindow.IsCurrentProcessAdmin() ? "Admin" : "Standard")} · Nofocus={(_cfg.Coords.NofocusInput ? "ON" : "OFF")} · 45 BMP + DigitOCR đã nạp.");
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

    private void AddNavItem(Panel sidebar, int index, string text, string hotkey, Color accent, int y)
    {
        var btn = new SidebarNavButton
        {
            Location = new Point(0, y),
            Width = sidebar.Width - 1,
            Text = text,
            HotkeyTag = hotkey,
            AccentColor = accent
        };
        btn.Click += (_, _) => SelectPage(index);
        _navButtons.Add(btn);
        sidebar.Controls.Add(btn);
    }

    private void SelectPage(int index)
    {
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = (i == index);
            _navButtons[i].IsActive = (i == index);
            _navButtons[i].Invalidate();
        }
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

    // ==================== PAGE 0: AUTO NÂNG CẤP ====================
    private void BuildUpgradePage(Panel p, int w)
    {
        p.Controls.Add(MakePageHeader("Auto Nâng Cấp Cầu Thủ", "Tự nhận diện mức thẻ (+1..+12), chọn phôi, bảo vệ BP và mua phôi tự động", w - 216));

        _btnToggleUpgrade = new RoundedButton
        {
            Location = new Point(w - 208, 6),
            Size = new Size(204, 38),
            Text = "BẬT NÂNG CẤP (F8)",
            NormalColor = UiTheme.AccentBlue,
            HoverColor = Color.FromArgb(77, 146, 255),
            Font = new Font("Segoe UI Bold", 9.5f, FontStyle.Bold)
        };
        _btnToggleUpgrade.Click += (_, _) => ToggleUpgrade();
        p.Controls.Add(_btnToggleUpgrade);

        var cardOpt = new RoundedCard { Location = new Point(0, 56), Size = new Size(w, 122) };
        cardOpt.Controls.Add(MakeSectionTitle("THIẾT LẬP CHUNG", 14, 10));

        cardOpt.Controls.Add(MakeLbl("Mục tiêu thẻ (+):", 14, 38, 108));
        _numTargetLvl = MakeNum(124, 35, 56, 2, 12, 5);

        _chkFastSpace = MakeChk("Nhấn Space bỏ qua hiệu ứng", 198, 37, 210);
        _chkAutoBuy = MakeChk("Tự mua phôi khi hết", 422, 37, 180);

        _chkProtectBp = MakeChk("Bảo vệ BP từ mức +", 14, 66, 150);
        _numProtectFrom = MakeNum(166, 64, 48, 2, 12, 5);
        _chkSaveSs = MakeChk("Lưu ảnh đạt mục tiêu", 224, 66, 158);
        cardOpt.Controls.Add(MakeLbl("Sắp xếp phôi:", 390, 66, 86));
        _cmbUpgradeSort = MakeCombo(478, 63, 148, new[] { "Giá (Thấp đến Cao)", "OVR (Thấp đến Cao)", "Không sắp xếp" });

        cardOpt.Controls.Add(MakeLbl("Tick (ms):", 14, 94, 62));
        _numUpTick = MakeNum(78, 92, 68, 50, 5000, 250);
        cardOpt.Controls.Add(MakeLbl("Delay click (ms):", 164, 94, 102));
        _numUpClick = MakeNum(268, 92, 68, 30, 3000, 180);
        cardOpt.Controls.Add(MakeLbl("Chờ kết quả (ms):", 354, 94, 114));
        _numUpWait = MakeNum(470, 92, 76, 300, 10000, 1800);

        cardOpt.Controls.AddRange(new Control[]
        {
            _numTargetLvl, _chkFastSpace, _chkAutoBuy,
            _chkProtectBp, _numProtectFrom, _chkSaveSs, _cmbUpgradeSort,
            _numUpTick, _numUpClick, _numUpWait
        });
        p.Controls.Add(cardOpt);

        // DataGridView for +1..+9 Rules
        var cardTbl = new RoundedCard { Location = new Point(0, 188), Size = new Size(w, 304) };
        cardTbl.Controls.Add(MakeSectionTitle("BẢNG PHÔI THEO MỨC THẺ (+1 → +9)", 14, 10));

        _dgvRules = new DataGridView
        {
            Location = new Point(14, 34),
            Size = new Size(w - 28, 256),
            BackgroundColor = UiTheme.BgInput,
            BorderStyle = BorderStyle.None,
            GridColor = UiTheme.BorderSubtle,
            RowHeadersVisible = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            SelectionMode = DataGridViewSelectionMode.CellSelect,
            EnableHeadersVisualStyles = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowTemplate = { Height = 25 }
        };
        _dgvRules.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(30, 38, 56),
            ForeColor = UiTheme.TextSecondary,
            Font = new Font("Segoe UI Semibold", 8.8f),
            Alignment = DataGridViewContentAlignment.MiddleCenter
        };
        _dgvRules.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = UiTheme.BgInput,
            ForeColor = UiTheme.TextPrimary,
            SelectionBackColor = Color.FromArgb(37, 56, 92),
            SelectionForeColor = Color.White,
            Font = new Font("Consolas", 9.3f),
            Alignment = DataGridViewContentAlignment.MiddleCenter
        };
        _dgvRules.ColumnHeadersHeight = 28;
        _dgvRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "Level", HeaderText = "Mức thẻ", ReadOnly = true });
        _dgvRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "OvrMin", HeaderText = "OVR Min" });
        _dgvRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "OvrMax", HeaderText = "OVR Max" });
        _dgvRules.Columns.Add(new DataGridViewTextBoxColumn { Name = "Count", HeaderText = "Số phôi (1-5)" });

        cardTbl.Controls.Add(_dgvRules);
        p.Controls.Add(cardTbl);
    }

    // ==================== PAGE 1: AUTO MUA PHÔI ====================
    private void BuildFodderPage(Panel p, int w)
    {
        p.Controls.Add(MakePageHeader("Auto Mua Phôi Thị Trường", "Lọc OVR, kiểm tra giá trần qua Tesseract55, tự dừng khi kho đầy", w - 216));

        _btnToggleFodder = new RoundedButton
        {
            Location = new Point(w - 208, 6),
            Size = new Size(204, 38),
            Text = "BẬT MUA PHÔI (F9)",
            NormalColor = UiTheme.AccentPurple,
            HoverColor = Color.FromArgb(156, 114, 255),
            Font = new Font("Segoe UI Bold", 9.5f, FontStyle.Bold)
        };
        _btnToggleFodder.Click += (_, _) => ToggleFodder();
        p.Controls.Add(_btnToggleFodder);

        var card = new RoundedCard { Location = new Point(0, 56), Size = new Size(w, 236) };
        card.Controls.Add(MakeSectionTitle("THÔNG SỐ LỌC & ĐẶT MUA", 14, 12));

        card.Controls.Add(MakeLbl("OVR tối thiểu:", 16, 48, 120));
        _numFodOvrMin = MakeNum(142, 45, 130, 50, 140, 105);

        card.Controls.Add(MakeLbl("OVR tối đa:", 320, 48, 110));
        _numFodOvrMax = MakeNum(438, 45, 130, 50, 140, 108);

        card.Controls.Add(MakeLbl("Giá trần (BP):", 16, 90, 120));
        _numFodMaxPrice = MakeNum(142, 87, 156, 0, 999_999_999_999m, 500_000_000);
        _numFodMaxPrice.ThousandsSeparator = true;

        card.Controls.Add(MakeLbl("Số lượng mua:", 320, 90, 110));
        _numFodQty = MakeNum(438, 87, 130, 1, 500, 20);

        card.Controls.Add(MakeLbl("Tick quét (ms):", 16, 132, 120));
        _numFodTick = MakeNum(142, 129, 130, 50, 5000, 300);

        card.Controls.Add(MakeLbl("Delay click (ms):", 320, 132, 110));
        _numFodClick = MakeNum(438, 129, 130, 30, 3000, 200);

        card.Controls.Add(MakeLbl("Sắp xếp phôi:", 16, 174, 120));
        _cmbFodSort = MakeCombo(142, 171, 166, new[] { "Giá (Thấp đến Cao)", "OVR (Thấp đến Cao)", "OVR (Cao đến Thấp)" });

        _chkFodGlxh = MakeChk("Chế độ Mua Phôi trong GLXH", 320, 173, 240);

        card.Controls.AddRange(new Control[]
        {
            _numFodOvrMin, _numFodOvrMax, _numFodMaxPrice, _numFodQty,
            _numFodTick, _numFodClick, _cmbFodSort, _chkFodGlxh
        });
        p.Controls.Add(card);
    }

    // ==================== PAGE 2: TỰ NHẬP PIN2 ====================
    private void BuildPin2Page(Panel p, int w)
    {
        p.Controls.Add(MakePageHeader("Tự Nhập Mật Khẩu Cấp 2 (PIN2)", "DigitOCR 10×257 (FFZik) + ghép 1-1 Hungarian · tự scale mọi độ phân giải", w - 216));

        _btnTogglePinAuto = new RoundedButton
        {
            Location = new Point(w - 208, 6),
            Size = new Size(204, 38),
            Text = "BẬT AUTO PIN2 (F6)",
            NormalColor = UiTheme.AccentGreen,
            HoverColor = Color.FromArgb(52, 218, 114),
            ForeColor = Color.Black,
            Font = new Font("Segoe UI Bold", 9.5f, FontStyle.Bold)
        };
        _btnTogglePinAuto.Click += (_, _) => TogglePin2Auto();
        p.Controls.Add(_btnTogglePinAuto);

        // PIN Input card
        var cardPin = new RoundedCard { Location = new Point(0, 56), Size = new Size(w, 86) };
        cardPin.Controls.Add(MakeSectionTitle("MÃ PIN CẤP 2 (LƯU MÃ HÓA WINDOWS DPAPI)", 14, 10));

        _txtPin = new TextBox
        {
            Location = new Point(14, 38),
            Size = new Size(160, 30),
            BackColor = UiTheme.BgInput,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 13.5f, FontStyle.Bold),
            UseSystemPasswordChar = true,
            MaxLength = 8
        };
        _txtPin.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };

        _btnShowPin = new RoundedButton
        {
            Location = new Point(182, 38),
            Size = new Size(56, 30),
            Text = "Hiện",
            NormalColor = UiTheme.BtnNeutral,
            HoverColor = Color.FromArgb(58, 70, 96)
        };
        _btnShowPin.Click += (_, _) =>
        {
            _txtPin.UseSystemPasswordChar = !_txtPin.UseSystemPasswordChar;
            _btnShowPin.Text = _txtPin.UseSystemPasswordChar ? "Hiện" : "Ẩn";
        };

        _chkRememberPin = MakeChk("Nhớ PIN2", 248, 42, 92);

        _btnPinNow = new RoundedButton
        {
            Location = new Point(352, 37),
            Size = new Size(134, 32),
            Text = "NHẬP NGAY (F7)",
            NormalColor = UiTheme.AccentBlue,
            HoverColor = Color.FromArgb(77, 146, 255)
        };
        _btnPinNow.Click += (_, _) => TriggerPin2Once();

        var btnTestPin = new RoundedButton
        {
            Location = new Point(494, 37),
            Size = new Size(116, 32),
            Text = "TEST OCR",
            NormalColor = UiTheme.BtnNeutral,
            HoverColor = Color.FromArgb(58, 70, 96)
        };
        btnTestPin.Click += (_, _) => RunTestPin2Ocr();

        cardPin.Controls.AddRange(new Control[] { _txtPin, _btnShowPin, _chkRememberPin, _btnPinNow, btnTestPin });
        p.Controls.Add(cardPin);

        // Live Preview card
        var cardPrev = new RoundedCard { Location = new Point(0, 152), Size = new Size(w, 186) };
        cardPrev.Controls.Add(MakeSectionTitle("XEM TRƯỚC OCR BÀN PHÍM 2×5", 14, 10));
        _picPreview = new PictureBox
        {
            Location = new Point(14, 32),
            Size = new Size(w - 28, 122),
            BackColor = UiTheme.BgInput,
            SizeMode = PictureBoxSizeMode.Zoom
        };
        _lblOcrStatus = new Label
        {
            Location = new Point(14, 160),
            Size = new Size(w - 28, 18),
            Text = "OCR: Chưa chụp — nhấn TEST OCR hoặc Bật Auto PIN2 (F6)",
            ForeColor = UiTheme.TextSecondary,
            Font = new Font("Consolas", 8.5f)
        };
        cardPrev.Controls.AddRange(new Control[] { _picPreview, _lblOcrStatus });
        p.Controls.Add(cardPrev);

        // PIN2 Tuning card
        var cardSet = new RoundedCard { Location = new Point(0, 348), Size = new Size(w, 144) };
        cardSet.Controls.Add(MakeSectionTitle("TÙY CHỈNH PIN2", 14, 10));

        cardSet.Controls.Add(MakeLbl("Kiểu Click:", 14, 38, 72));
        _cmbClickMode = MakeCombo(90, 35, 174, new[] { "PostMessage (Nofocus)", "SendInput (Chuột thật)" });

        cardSet.Controls.Add(MakeLbl("Kiểu Chụp:", 280, 38, 72));
        _cmbPinCapture = MakeCombo(356, 35, 134, new[] { "Tự động", "PrintWindow", "Window BitBlt", "Desktop BitBlt" });

        _chkBoxCenter = MakeChk("Tâm số OCR", 502, 37, 112);

        cardSet.Controls.Add(MakeLbl("Delay số (ms):", 14, 74, 96));
        _numPinDelay = MakeNum(114, 71, 64, 50, 2000, 160);

        cardSet.Controls.Add(MakeLbl("Giữ (ms):", 196, 74, 62));
        _numPinHold = MakeNum(262, 71, 58, 10, 500, 40);

        cardSet.Controls.Add(MakeLbl("Thử tối đa:", 338, 74, 74));
        _numPinRetry = MakeNum(416, 71, 54, 1, 5, 1);

        cardSet.Controls.Add(MakeLbl("Lệch ROI X:", 14, 108, 80));
        _numPinOffX = MakeNum(98, 105, 62, -200, 200, 0);

        cardSet.Controls.Add(MakeLbl("Lệch ROI Y:", 178, 108, 80));
        _numPinOffY = MakeNum(262, 105, 62, -200, 200, 0);

        cardSet.Controls.AddRange(new Control[]
        {
            _cmbClickMode, _cmbPinCapture, _chkBoxCenter,
            _numPinDelay, _numPinHold, _numPinRetry, _numPinOffX, _numPinOffY
        });
        p.Controls.Add(cardSet);
    }

    // ==================== PAGE 3: CÀI ĐẶT & TỌA ĐỘ ====================
    private void BuildSettingsPage(Panel p, int w)
    {
        p.Controls.Add(MakePageHeader("Cài Đặt Chung & Tọa Độ", "Chế độ Nofocus không chiếm chuột, nhịp người (Jitter) và căn tọa độ game", w));

        var cardTop = new RoundedCard { Location = new Point(0, 56), Size = new Size(w, 136) };
        cardTop.Controls.Add(MakeSectionTitle("CẤU HÌNH KẾT NỐI & CHỐNG CHIẾM CHUỘT", 14, 10));

        cardTop.Controls.Add(MakeLbl("Cửa sổ game:", 14, 38, 88));
        _txtWinTitle = new TextBox
        {
            Location = new Point(106, 35),
            Size = new Size(116, 24),
            BackColor = UiTheme.BgInput,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        cardTop.Controls.Add(MakeLbl("Scale:", 234, 38, 42));
        _cmbScale = MakeCombo(278, 35, 96, new[] { "Scale_100", "Scale_125", "Scale_150" });

        cardTop.Controls.Add(MakeLbl("Chụp:", 386, 38, 42));
        _cmbCapMethod = MakeCombo(430, 35, 114, new[] { "print_window", "bitblt" });

        cardTop.Controls.Add(MakeLbl("Thư mục AutoMua:", 14, 70, 114));
        _txtAutoMuaRoot = new TextBox
        {
            Location = new Point(132, 67),
            Size = new Size(210, 24),
            BackColor = UiTheme.BgInput,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        var btnPick = new RoundedButton
        {
            Location = new Point(352, 65),
            Size = new Size(134, 28),
            Text = "Pick Tọa Độ (3s)",
            NormalColor = UiTheme.AccentAmber,
            HoverColor = Color.FromArgb(251, 180, 36),
            ForeColor = Color.Black,
            Font = new Font("Segoe UI Semibold", 8.5f)
        };
        btnPick.Click += (_, _) => PickCursor3s();

        var btnTestCap = new RoundedButton
        {
            Location = new Point(494, 65),
            Size = new Size(116, 28),
            Text = "Test Chụp/OCR",
            NormalColor = UiTheme.BtnNeutral,
            HoverColor = Color.FromArgb(58, 70, 96),
            Font = new Font("Segoe UI Semibold", 8.5f)
        };
        btnTestCap.Click += (_, _) => { TestCapture(); TestLevelDetect(); TestOcrPrice(); };

        _chkNofocusInput = MakeChk("Nofocus — Ấn trực tiếp trong game (không chiếm chuột)", 14, 104, 338);
        _chkNofocusInput.ForeColor = UiTheme.AccentGreen;
        _chkHumanJitter = MakeChk("Jitter nhịp người (±3px / ±25% + nghỉ)", 360, 104, 256);

        cardTop.Controls.AddRange(new Control[]
        {
            _txtWinTitle, _cmbScale, _cmbCapMethod, _txtAutoMuaRoot,
            btnPick, btnTestCap, _chkNofocusInput, _chkHumanJitter
        });
        p.Controls.Add(cardTop);

        var cardJson = new RoundedCard { Location = new Point(0, 202), Size = new Size(w, 290) };
        cardJson.Controls.Add(MakeSectionTitle("JSON TỌA ĐỘ & ROI (SỬA XONG BẤM 'LƯU' BÊN TRÁI)", 14, 10));
        _txtCoordsJson = new TextBox
        {
            Location = new Point(14, 34),
            Size = new Size(w - 28, 244),
            Multiline = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BackColor = UiTheme.BgInput,
            ForeColor = Color.FromArgb(203, 213, 225),
            BorderStyle = BorderStyle.None,
            Font = new Font("Consolas", 8.7f)
        };
        cardJson.Controls.Add(_txtCoordsJson);
        p.Controls.Add(cardJson);
    }

    // ==================== CONFIG SYNC ====================
    private void LoadConfigToUi()
    {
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

        _numTargetLvl.Value = Math.Clamp(_cfg.Upgrade.TargetLevel, 2, 12);
        _chkFastSpace.Checked = _cfg.Upgrade.FastUpgradeSpace;
        _chkAutoBuy.Checked = _cfg.Upgrade.AutoBuyFodder;
        _chkProtectBp.Checked = _cfg.Upgrade.ProtectBp;
        _numProtectFrom.Value = Math.Clamp(_cfg.Upgrade.ProtectBpFromLevel, 2, 12);
        _chkSaveSs.Checked = _cfg.Upgrade.SaveScreenshotOnTarget;
        int upSortIdx = _cmbUpgradeSort.Items.IndexOf(_cfg.Upgrade.FodderSortMode);
        _cmbUpgradeSort.SelectedIndex = upSortIdx >= 0 ? upSortIdx : 0;
        _numUpTick.Value = Math.Clamp(_cfg.Upgrade.TickMs, 50, 5000);
        _numUpClick.Value = Math.Clamp(_cfg.Upgrade.ClickDelayMs, 30, 3000);
        _numUpWait.Value = Math.Clamp(_cfg.Upgrade.ResultWaitMs, 300, 10000);

        _dgvRules.Rows.Clear();
        for (int lvl = 1; lvl <= 9; lvl++)
        {
            var r = _cfg.GetRule(lvl);
            _dgvRules.Rows.Add($"+{lvl} → +{lvl + 1}", r.OvrMin, r.OvrMax, r.FodderCount);
        }

        _numFodOvrMin.Value = Math.Clamp(_cfg.Fodder.OvrMin, 50, 140);
        _numFodOvrMax.Value = Math.Clamp(_cfg.Fodder.OvrMax, 50, 140);
        _numFodMaxPrice.Value = Math.Clamp(_cfg.Fodder.MaxPriceBp, 0, 999_999_999_999L);
        _numFodQty.Value = Math.Clamp(_cfg.Fodder.Quantity, 1, 500);
        _numFodTick.Value = Math.Clamp(_cfg.Fodder.TickMs, 50, 5000);
        _numFodClick.Value = Math.Clamp(_cfg.Fodder.ClickDelayMs, 30, 3000);
        string fodSort = _cfg.Fodder.SortMode switch
        {
            "price_asc" => "Giá (Thấp đến Cao)",
            "ovr_asc" => "OVR (Thấp đến Cao)",
            "ovr_desc" => "OVR (Cao đến Thấp)",
            _ => _cfg.Fodder.SortMode
        };
        int sortIdx = _cmbFodSort.Items.IndexOf(fodSort);
        _cmbFodSort.SelectedIndex = sortIdx >= 0 ? sortIdx : 0;
        _chkFodGlxh.Checked = _cfg.Fodder.GlxhMode;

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

    private void ResetDefaults()
    {
        var def = new AppConfig();
        _cfg.Upgrade = def.Upgrade;
        _cfg.Fodder = def.Fodder;
        _cfg.Coords = def.Coords;
        LoadConfigToUi();
        _cfg.Save();
        Log("Đã khôi phục cấu hình mặc định.");
    }

    private bool SaveFromUi()
    {
        try
        {
            _dgvRules.EndEdit();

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
            _cfg.Upgrade.FodderSortMode = _cmbUpgradeSort.SelectedItem?.ToString() ?? "Giá (Thấp đến Cao)";
            _cfg.Upgrade.TickMs = (int)_numUpTick.Value;
            _cfg.Upgrade.ClickDelayMs = (int)_numUpClick.Value;
            _cfg.Upgrade.ResultWaitMs = (int)_numUpWait.Value;

            var rules = new List<LevelRule>(9);
            for (int i = 0; i < _dgvRules.Rows.Count && i < 9; i++)
            {
                var row = _dgvRules.Rows[i];
                int ovrMin = int.TryParse(row.Cells[1].Value?.ToString(), out int v1) ? Math.Clamp(v1, 50, 140) : 101 + i;
                int ovrMax = int.TryParse(row.Cells[2].Value?.ToString(), out int v2) ? Math.Clamp(v2, 50, 140) : 105 + i;
                int cnt = int.TryParse(row.Cells[3].Value?.ToString(), out int v3) ? Math.Clamp(v3, 1, 5) : 5;
                rules.Add(new LevelRule { Level = i + 1, OvrMin = ovrMin, OvrMax = ovrMax, FodderCount = cnt });
            }
            if (rules.Count == 9) _cfg.Upgrade.LevelRules = rules;

            _cfg.Fodder.OvrMin = (int)_numFodOvrMin.Value;
            _cfg.Fodder.OvrMax = (int)_numFodOvrMax.Value;
            _cfg.Fodder.MaxPriceBp = (long)_numFodMaxPrice.Value;
            _cfg.Fodder.Quantity = (int)_numFodQty.Value;
            _cfg.Fodder.TickMs = (int)_numFodTick.Value;
            _cfg.Fodder.ClickDelayMs = (int)_numFodClick.Value;
            _cfg.Fodder.SortMode = _cmbFodSort.SelectedItem?.ToString() ?? "price_asc";
            _cfg.Fodder.GlxhMode = _chkFodGlxh.Checked;

            var parsedCoords = JsonSerializer.Deserialize<CoordsConfig>(_txtCoordsJson.Text);
            if (parsedCoords != null) _cfg.Coords = parsedCoords;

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

    // ==================== ENGINE TRIGGERS ====================
    private void TogglePin2Auto()
    {
        if (_pinAutoRunning) { StopPin2Auto(); return; }
        string pin = _txtPin.Text.Trim();
        if (pin.Length < 4 || !pin.All(char.IsDigit)) { Log("[PIN2] Nhập mã PIN2 hợp lệ (>= 4 số) trước khi bật."); return; }
        if (!SaveFromUi()) return;

        _pinAutoRunning = true;
        _btnTogglePinAuto.Text = "TẮT AUTO PIN2 (F6)";
        _btnTogglePinAuto.NormalColor = UiTheme.AccentRed;
        _btnTogglePinAuto.HoverColor = Color.FromArgb(248, 92, 92);
        _btnTogglePinAuto.ForeColor = Color.White;
        _btnTogglePinAuto.Invalidate();
        SetEngineStatus("PIN2: Đang theo dõi", UiTheme.AccentGreen);

        _pinAutoCts?.Cancel();
        _pinAutoCts = new CancellationTokenSource();
        CancellationToken ct = _pinAutoCts.Token;

        Log("[PIN2] Đã BẬT tự động theo dõi bàn phím mã cấp 2.");
        Task.Run(() => Pin2WatchLoop(ct), ct);
    }

    private void StopPin2Auto()
    {
        _pinAutoRunning = false;
        _pinAutoCts?.Cancel();
        _pinAutoCts = null;
        UiInvoke(() =>
        {
            _btnTogglePinAuto.Text = "BẬT AUTO PIN2 (F6)";
            _btnTogglePinAuto.NormalColor = UiTheme.AccentGreen;
            _btnTogglePinAuto.HoverColor = Color.FromArgb(52, 218, 114);
            _btnTogglePinAuto.ForeColor = Color.Black;
            _btnTogglePinAuto.Invalidate();
            if (!_upgradeRunning && !_fodderRunning)
                SetEngineStatus("Trạng thái: Sẵn sàng", UiTheme.TextSecondary);
        });
        Log("[PIN2] Đã TẮT theo dõi tự động.");
    }

    private void TriggerPin2Once()
    {
        if (_pinBusy) { Log("[PIN2] Đang nhập PIN2..."); return; }
        string pin = _txtPin.Text.Trim();
        if (pin.Length < 4 || !pin.All(char.IsDigit)) { Log("[PIN2] Nhập mã PIN2 hợp lệ (>= 4 số)."); return; }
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
        if (game == null || game.Value.IsMinimized) { Log("[PIN2] Chưa thấy FC Online đang mở để Test OCR."); return; }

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
        int stable = 0, attempts = 0;
        bool waitGone = false;
        long cooldownUntil = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                Thread.Sleep(Math.Max(100, _cfg.Pin2.PollIntervalMs));
                if (ct.IsCancellationRequested || _pinBusy) continue;

                GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
                if (game == null || game.Value.IsMinimized) { stable = 0; waitGone = false; attempts = 0; continue; }

                using Bitmap? roi = Pin2Engine.CaptureKeypadRoi(game.Value, _cfg.Pin2, out _, out _);
                if (roi == null) { stable = 0; continue; }

                KeypadOcrResult ocr = DigitOcr.RecognizeKeypad(roi);
                if (!ocr.IsValidKeypad)
                {
                    stable = 0;
                    if (waitGone) { waitGone = false; attempts = 0; Log("[PIN2] Bàn phím đã đóng (xác thực OK)."); }
                    continue;
                }

                UpdatePinPreview(Pin2Engine.RenderPreview(roi, ocr), ocr);
                if (Environment.TickCount64 < cooldownUntil) continue;

                if (waitGone && attempts >= _cfg.Pin2.MaxConsecutiveAttempts)
                {
                    Log($"[PIN2] Bàn phím vẫn hiện sau {attempts} lần — tự TẮT để tránh khóa acc!");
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
                    Log($"[PIN2] Phát hiện bàn phím! Tự nhập lần {attempts}/{_cfg.Pin2.MaxConsecutiveAttempts}...");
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

    private void ToggleUpgrade()
    {
        if (_upgradeRunning) { _upgradeCts?.Cancel(); Log("[NângCấp] Đang dừng..."); return; }
        if (_fodderRunning) { Log("[NângCấp] Đang chạy Mua Phôi — dừng trước."); return; }
        if (!SaveFromUi()) return;

        _upgradeRunning = true;
        _btnToggleUpgrade.Text = "TẮT NÂNG CẤP (F8)";
        _btnToggleUpgrade.NormalColor = UiTheme.AccentRed;
        _btnToggleUpgrade.HoverColor = Color.FromArgb(248, 92, 92);
        _btnToggleUpgrade.Invalidate();

        _upgradeCts?.Cancel();
        _upgradeCts = new CancellationTokenSource();
        CancellationToken ct = _upgradeCts.Token;

        Task.Run(() =>
        {
            try { AutoEngines.RunUpgradeLoop(_cfg, _vis, ct, Log, s => SetEngineStatus(s, UiTheme.AccentBlue)); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log($"[NângCấp ERR] {ex.Message}"); }
            finally
            {
                _upgradeRunning = false;
                UiInvoke(() =>
                {
                    _btnToggleUpgrade.Text = "BẬT NÂNG CẤP (F8)";
                    _btnToggleUpgrade.NormalColor = UiTheme.AccentBlue;
                    _btnToggleUpgrade.HoverColor = Color.FromArgb(77, 146, 255);
                    _btnToggleUpgrade.Invalidate();
                    SetEngineStatus(_pinAutoRunning ? "PIN2: Đang theo dõi" : "Trạng thái: Đã dừng",
                        _pinAutoRunning ? UiTheme.AccentGreen : UiTheme.TextSecondary);
                });
            }
        }, ct);
    }

    private void ToggleFodder()
    {
        if (_fodderRunning) { _fodderCts?.Cancel(); Log("[MuaPhôi] Đang dừng..."); return; }
        if (_upgradeRunning) { Log("[MuaPhôi] Đang chạy Nâng Cấp — dừng trước."); return; }
        if (!SaveFromUi()) return;

        _fodderRunning = true;
        _btnToggleFodder.Text = "TẮT MUA PHÔI (F9)";
        _btnToggleFodder.NormalColor = UiTheme.AccentRed;
        _btnToggleFodder.HoverColor = Color.FromArgb(248, 92, 92);
        _btnToggleFodder.Invalidate();

        _fodderCts?.Cancel();
        _fodderCts = new CancellationTokenSource();
        CancellationToken ct = _fodderCts.Token;

        Task.Run(() =>
        {
            try { AutoEngines.RunFodderBuyerSync(_cfg, _vis, ct, Log, s => SetEngineStatus(s, UiTheme.AccentPurple)); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log($"[MuaPhôi ERR] {ex.Message}"); }
            finally
            {
                _fodderRunning = false;
                UiInvoke(() =>
                {
                    _btnToggleFodder.Text = "BẬT MUA PHÔI (F9)";
                    _btnToggleFodder.NormalColor = UiTheme.AccentPurple;
                    _btnToggleFodder.HoverColor = Color.FromArgb(156, 114, 255);
                    _btnToggleFodder.Invalidate();
                    SetEngineStatus(_pinAutoRunning ? "PIN2: Đang theo dõi" : "Trạng thái: Đã dừng",
                        _pinAutoRunning ? UiTheme.AccentGreen : UiTheme.TextSecondary);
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

    // ==================== TESTS & PICKER ====================
    private void TestCapture()
    {
        if (!SaveFromUi()) return;
        GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
        if (game == null || game.Value.IsMinimized) { Log("[Test] Không thấy cửa sổ game."); return; }
        using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, _cfg.Coords.CaptureMethod);
        if (frame == null) { Log("[Test] Chụp ảnh thất bại."); return; }
        string outPath = Path.Combine(AppContext.BaseDirectory, "test_capture.png");
        frame.Save(outPath, ImageFormat.Png);
        Log($"[Test] Chụp OK size={frame.Width}×{frame.Height} → {outPath}");
    }

    private void TestLevelDetect()
    {
        GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
        if (game == null || game.Value.IsMinimized) return;
        using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, _cfg.Coords.CaptureMethod);
        if (frame == null) return;
        var (lvl, score) = _vis.DetectCardLevel(frame, _cfg.Coords.RoiCardLevel, _cfg.Coords.Scale);
        Log($"[Test] Mức thẻ: +{(lvl?.ToString() ?? "None")} (score={score:F3})");
    }

    private void TestOcrPrice()
    {
        GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
        if (game == null || game.Value.IsMinimized) return;
        using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, _cfg.Coords.CaptureMethod);
        if (frame == null) return;
        var (val, raw) = _vis.OcrInt(frame, _cfg.Coords.RoiMarketFirstPrice);
        Log($"[Test] OCR giá dòng 1: {val?.ToString("N0") ?? "None"} (raw='{raw}')");
    }

    private void PickCursor3s()
    {
        if (!SaveFromUi()) return;
        Log("[Picker] Đưa chuột tới điểm cần lấy trên cửa sổ game trong 3 giây...");
        Task.Run(() =>
        {
            Thread.Sleep(3000);
            GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
            if (game == null) { Log("[Picker] Không thấy cửa sổ game."); return; }
            Point pt = GameWindow.GetCursorClientPos(game.Value.Hwnd);
            Color rgb = Color.Black;
            using Bitmap? frame = GameWindow.CaptureFullClient(game.Value, _cfg.Coords.CaptureMethod);
            if (frame != null && pt.X >= 0 && pt.Y >= 0 && pt.X < frame.Width && pt.Y < frame.Height)
                rgb = frame.GetPixel(pt.X, pt.Y);
            Log($"[Picker] Client=[{pt.X}, {pt.Y}] | RGB=[{rgb.R}, {rgb.G}, {rgb.B}]");
        });
    }

    // ==================== STATUS & HELPERS ====================
    private void RefreshGameStatus()
    {
        GameWindowInfo? game = GameWindow.Find(_cfg.Coords.WindowTitleSubstr);
        bool isAdmin = GameWindow.IsCurrentProcessAdmin();
        if (game == null)
        {
            _lblGameBadge.Text = "● Chờ FC Online...";
            _lblGameBadge.ForeColor = UiTheme.AccentAmber;
        }
        else if (game.Value.IsMinimized)
        {
            _lblGameBadge.Text = "● Game đang thu nhỏ";
            _lblGameBadge.ForeColor = UiTheme.AccentAmber;
        }
        else if (GameWindow.LastPostBlockedByUipi && !isAdmin)
        {
            _lblGameBadge.Text = "▲ Bị chặn UIPI (Admin!)";
            _lblGameBadge.ForeColor = UiTheme.AccentRed;
        }
        else
        {
            _lblGameBadge.Text = $"● FCO {game.Value.ClientWidth}×{game.Value.ClientHeight}";
            _lblGameBadge.ForeColor = UiTheme.AccentGreen;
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
            _lblOcrStatus.ForeColor = ocr.IsValidKeypad ? UiTheme.AccentGreen : UiTheme.AccentAmber;
        });
    }

    private void SetEngineStatus(string text, Color color) => UiInvoke(() =>
    {
        _lblEngineBadge.Text = text;
        _lblEngineBadge.ForeColor = color;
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

    private static Icon? LoadEmbeddedIcon(string name)
    {
        try
        {
            using Stream? s = typeof(MainForm).Assembly.GetManifestResourceStream($"FcoTool.Resources.{name}");
            return s != null ? new Icon(s) : null;
        }
        catch { return null; }
    }

    private static Image? LoadEmbeddedPng(string name, int w, int h)
    {
        try
        {
            using Stream? s = typeof(MainForm).Assembly.GetManifestResourceStream($"FcoTool.Resources.{name}");
            if (s == null) return null;
            using var raw = new Bitmap(s);
            return new Bitmap(raw, new Size(w, h));
        }
        catch { return null; }
    }

    private static Panel MakePageHeader(string title, string sub, int w)
    {
        var pnl = new Panel { Location = new Point(0, 0), Size = new Size(w, 48), BackColor = UiTheme.BgWindow };
        pnl.Controls.Add(new Label
        {
            Location = new Point(0, 2),
            Size = new Size(w, 24),
            Text = title,
            UseMnemonic = false,
            ForeColor = UiTheme.TextPrimary,
            Font = new Font("Segoe UI Bold", 13.5f, FontStyle.Bold)
        });
        pnl.Controls.Add(new Label
        {
            Location = new Point(1, 28),
            Size = new Size(w, 16),
            Text = sub,
            UseMnemonic = false,
            ForeColor = UiTheme.TextSecondary,
            Font = new Font("Segoe UI", 8.4f)
        });
        return pnl;
    }

    private static Label MakeSectionTitle(string text, int x, int y) => new()
    {
        Location = new Point(x, y),
        Size = new Size(580, 16),
        Text = text,
        UseMnemonic = false,
        ForeColor = UiTheme.TextDim,
        Font = new Font("Segoe UI Semibold", 8f)
    };

    private static Label MakeLbl(string text, int x, int y, int w) => new()
    {
        Location = new Point(x, y),
        Size = new Size(w, 20),
        Text = text,
        UseMnemonic = false,
        ForeColor = UiTheme.TextSecondary
    };

    private static CheckBox MakeChk(string text, int x, int y, int w) => new()
    {
        Location = new Point(x, y),
        Size = new Size(w, 22),
        Text = text,
        UseMnemonic = false,
        ForeColor = UiTheme.TextPrimary,
        BackColor = Color.Transparent
    };

    private static ComboBox MakeCombo(int x, int y, int w, string[] items)
    {
        var cb = new ComboBox
        {
            Location = new Point(x, y),
            Size = new Size(w, 24),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = UiTheme.BgInput,
            ForeColor = UiTheme.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        cb.Items.AddRange(items);
        cb.SelectedIndex = 0;
        return cb;
    }

    private static NumericUpDown MakeNum(int x, int y, int w, decimal min, decimal max, decimal val) => new()
    {
        Location = new Point(x, y),
        Size = new Size(w, 24),
        Minimum = min,
        Maximum = max,
        Value = Math.Clamp(val, min, max),
        BackColor = UiTheme.BgInput,
        ForeColor = UiTheme.TextPrimary,
        BorderStyle = BorderStyle.FixedSingle
    };
}
