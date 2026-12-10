using System.Diagnostics;
using System.Drawing;

namespace FcoPin2Auto;

internal sealed class MainForm : Form
{
    private const int HotkeyToggleAuto = 9001;
    private const int HotkeyTriggerOnce = 9002;
    private const int HotkeyStop = 9003;

    private const uint VK_F8 = 0x77;
    private const uint VK_F9 = 0x78;
    private const uint VK_F10 = 0x79;

    private readonly AppConfig _cfg;
    private readonly System.Windows.Forms.Timer _statusTimer;

    private CancellationTokenSource? _autoCts;
    private CancellationTokenSource? _onceCts;
    private bool _autoEnabled;
    private bool _busyEntering;

    // UI Controls
    private readonly Label _lblGameStatus;
    private readonly Button _btnElevate;
    private readonly TextBox _txtPin;
    private readonly Button _btnShowPin;
    private readonly CheckBox _chkRemember;
    private readonly Button _btnToggleAuto;
    private readonly Button _btnEnterNow;
    private readonly Button _btnTestOcr;
    private readonly PictureBox _picPreview;
    private readonly Label _lblOcrStatus;
    private readonly ComboBox _cmbClickMode;
    private readonly ComboBox _cmbCaptureMode;
    private readonly NumericUpDown _numDigitDelay;
    private readonly NumericUpDown _numClickHold;
    private readonly NumericUpDown _numOffsetX;
    private readonly NumericUpDown _numOffsetY;
    private readonly NumericUpDown _numMaxRetry;
    private readonly CheckBox _chkBoxCenter;
    private readonly TextBox _txtLog;

    private static readonly Color BgDark = Color.FromArgb(20, 24, 33);
    private static readonly Color CardBg = Color.FromArgb(30, 36, 48);
    private static readonly Color InputBg = Color.FromArgb(16, 20, 28);
    private static readonly Color AccentGreen = Color.FromArgb(34, 197, 94);
    private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
    private static readonly Color AccentRed = Color.FromArgb(239, 68, 68);
    private static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);
    private static readonly Color TextMain = Color.FromArgb(236, 241, 248);
    private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);

    public MainForm()
    {
        _cfg = AppConfig.Load();

        Text = "FCO PIN2 Auto — Tự nhập mật khẩu cấp 2";
        Size = new Size(500, 695);
        MinimumSize = new Size(490, 670);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgDark;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 9.5f);

        // --- Top Game Status Card ---
        var pnlStatus = CreateCard(12, 12, 460, 48);
        _lblGameStatus = new Label
        {
            Location = new Point(12, 14),
            Size = new Size(330, 20),
            Text = "● Đang tìm cửa sổ FC Online (FIFAKC)...",
            ForeColor = AccentAmber,
            Font = new Font("Segoe UI Semibold", 9.5f)
        };
        _btnElevate = new Button
        {
            Location = new Point(348, 10),
            Size = new Size(102, 28),
            Text = "Chạy Admin",
            BackColor = AccentAmber,
            ForeColor = Color.Black,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", 8.5f),
            Visible = false,
            Cursor = Cursors.Hand
        };
        _btnElevate.FlatAppearance.BorderSize = 0;
        _btnElevate.Click += (_, _) => RelaunchAsAdmin();
        pnlStatus.Controls.Add(_lblGameStatus);
        pnlStatus.Controls.Add(_btnElevate);
        Controls.Add(pnlStatus);

        // --- PIN2 Input Card ---
        var pnlPin = CreateCard(12, 68, 460, 126);
        pnlPin.Controls.Add(new Label
        {
            Location = new Point(12, 10),
            Size = new Size(200, 18),
            Text = "MÃ PIN CẤP 2 (4 chữ số)",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI Semibold", 8.5f)
        });

        _txtPin = new TextBox
        {
            Location = new Point(12, 32),
            Size = new Size(210, 30),
            BackColor = InputBg,
            ForeColor = TextMain,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 13f, FontStyle.Bold),
            UseSystemPasswordChar = true,
            MaxLength = 8,
            Text = _cfg.GetSavedPin()
        };
        _txtPin.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                e.Handled = true;
        };
        _txtPin.TextChanged += (_, _) => SaveConfig();

        _btnShowPin = CreateFlatButton("Hiện", 228, 32, 64, 30, Color.FromArgb(51, 65, 85));
        _btnShowPin.Click += (_, _) =>
        {
            _txtPin.UseSystemPasswordChar = !_txtPin.UseSystemPasswordChar;
            _btnShowPin.Text = _txtPin.UseSystemPasswordChar ? "Hiện" : "Ẩn";
        };

        _chkRemember = new CheckBox
        {
            Location = new Point(304, 37),
            Size = new Size(148, 22),
            Text = "Nhớ PIN (DPAPI)",
            Checked = _cfg.RememberPin,
            ForeColor = TextMain
        };
        _chkRemember.CheckedChanged += (_, _) => SaveConfig();

        _btnToggleAuto = CreateFlatButton("BẬT TỰ ĐỘNG (F8)", 12, 74, 186, 38, AccentGreen);
        _btnToggleAuto.ForeColor = Color.Black;
        _btnToggleAuto.Font = new Font("Segoe UI Bold", 9.5f, FontStyle.Bold);
        _btnToggleAuto.Click += (_, _) => ToggleAuto();

        _btnEnterNow = CreateFlatButton("NHẬP NGAY (F9)", 206, 74, 138, 38, AccentBlue);
        _btnEnterNow.Font = new Font("Segoe UI Bold", 9.5f, FontStyle.Bold);
        _btnEnterNow.Click += (_, _) => TriggerOnce();

        _btnTestOcr = CreateFlatButton("TEST OCR", 352, 74, 96, 38, Color.FromArgb(71, 85, 105));
        _btnTestOcr.Font = new Font("Segoe UI Semibold", 9f);
        _btnTestOcr.Click += (_, _) => RunTestOcr();

        pnlPin.Controls.AddRange(new Control[]
        {
            _txtPin, _btnShowPin, _chkRemember, _btnToggleAuto, _btnEnterNow, _btnTestOcr
        });
        Controls.Add(pnlPin);

        // --- Live OCR Preview Card ---
        var pnlPreview = CreateCard(12, 202, 460, 162);
        pnlPreview.Controls.Add(new Label
        {
            Location = new Point(12, 8),
            Size = new Size(260, 18),
            Text = "XEM TRƯỚC OCR BÀN PHÍM PIN2 (2x5)",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI Semibold", 8.5f)
        });

        _picPreview = new PictureBox
        {
            Location = new Point(12, 28),
            Size = new Size(436, 106),
            BackColor = InputBg,
            BorderStyle = BorderStyle.FixedSingle,
            SizeMode = PictureBoxSizeMode.Zoom
        };

        _lblOcrStatus = new Label
        {
            Location = new Point(12, 138),
            Size = new Size(436, 18),
            Text = "OCR: Chưa chụp (nhấn TEST OCR hoặc Bật Tự Động)",
            ForeColor = TextMuted,
            Font = new Font("Consolas", 8.5f)
        };
        pnlPreview.Controls.AddRange(new Control[] { _picPreview, _lblOcrStatus });
        Controls.Add(pnlPreview);

        // --- Settings Card ---
        var pnlSet = CreateCard(12, 372, 460, 134);
        pnlSet.Controls.Add(new Label
        {
            Location = new Point(12, 8),
            Size = new Size(200, 18),
            Text = "CẤU HÌNH",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI Semibold", 8.5f)
        });

        pnlSet.Controls.Add(MakeLabel("Kiểu Click:", 12, 34, 78));
        _cmbClickMode = MakeCombo(92, 30, 146, new[] { "PostMessage (Nofocus)", "SendInput (Chuột thật)" }, (int)_cfg.ClickMode);

        pnlSet.Controls.Add(MakeLabel("Kiểu Chụp:", 250, 34, 76));
        _cmbCaptureMode = MakeCombo(326, 30, 122, new[] { "Tự động", "PrintWindow", "Window BitBlt", "Desktop BitBlt" }, (int)_cfg.CaptureMode);

        pnlSet.Controls.Add(MakeLabel("Delay số (ms):", 12, 66, 94));
        _numDigitDelay = MakeNum(108, 63, 62, 50, 2000, _cfg.DigitDelayMs);

        pnlSet.Controls.Add(MakeLabel("Giữ (ms):", 178, 66, 62));
        _numClickHold = MakeNum(242, 63, 56, 10, 500, _cfg.ClickHoldMs);

        pnlSet.Controls.Add(MakeLabel("Thử tối đa:", 310, 66, 74));
        _numMaxRetry = MakeNum(388, 63, 60, 1, 5, _cfg.MaxConsecutiveAttempts);

        pnlSet.Controls.Add(MakeLabel("Lệch ROI X:", 12, 99, 76));
        _numOffsetX = MakeNum(90, 96, 56, -200, 200, _cfg.RoiOffsetX);

        pnlSet.Controls.Add(MakeLabel("Y:", 154, 99, 18));
        _numOffsetY = MakeNum(174, 96, 56, -200, 200, _cfg.RoiOffsetY);

        _chkBoxCenter = new CheckBox
        {
            Location = new Point(248, 98),
            Size = new Size(204, 22),
            Text = "Click đúng tâm số OCR",
            Checked = _cfg.UseDetectedBoxCenter,
            ForeColor = TextMain
        };

        _cmbClickMode.SelectedIndexChanged += (_, _) => SaveConfig();
        _cmbCaptureMode.SelectedIndexChanged += (_, _) => SaveConfig();
        _numDigitDelay.ValueChanged += (_, _) => SaveConfig();
        _numClickHold.ValueChanged += (_, _) => SaveConfig();
        _numMaxRetry.ValueChanged += (_, _) => SaveConfig();
        _numOffsetX.ValueChanged += (_, _) => SaveConfig();
        _numOffsetY.ValueChanged += (_, _) => SaveConfig();
        _chkBoxCenter.CheckedChanged += (_, _) => SaveConfig();

        pnlSet.Controls.AddRange(new Control[]
        {
            _cmbClickMode, _cmbCaptureMode,
            _numDigitDelay, _numClickHold, _numMaxRetry,
            _numOffsetX, _numOffsetY, _chkBoxCenter
        });
        Controls.Add(pnlSet);

        // --- Log Card ---
        var pnlLog = CreateCard(12, 514, 460, 132);
        pnlLog.Controls.Add(new Label
        {
            Location = new Point(12, 6),
            Size = new Size(430, 16),
            Text = "NHẬT KÝ (Phím tắt: F8 Tự động · F9 Nhập ngay · F10 Dừng)",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI Semibold", 8f)
        });
        _txtLog = new TextBox
        {
            Location = new Point(12, 26),
            Size = new Size(436, 96),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = InputBg,
            ForeColor = Color.FromArgb(203, 213, 225),
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 8.5f)
        };
        pnlLog.Controls.Add(_txtLog);
        Controls.Add(pnlLog);

        // Status polling timer
        _statusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _statusTimer.Tick += (_, _) => RefreshGameStatus();
        _statusTimer.Start();

        Load += (_, _) =>
        {
            NativeMethods.RegisterHotKey(Handle, HotkeyToggleAuto, 0, VK_F8);
            NativeMethods.RegisterHotKey(Handle, HotkeyTriggerOnce, 0, VK_F9);
            NativeMethods.RegisterHotKey(Handle, HotkeyStop, 0, VK_F10);
            RefreshGameStatus();
            Log($"Sẵn sàng. Model FFZik DigitOCR (10x257) đã nạp. Quyền: {(Pin2Engine.IsCurrentProcessAdmin() ? "Admin" : "Standard")}.");
        };

        FormClosing += (_, _) =>
        {
            _statusTimer.Stop();
            StopAll();
            NativeMethods.UnregisterHotKey(Handle, HotkeyToggleAuto);
            NativeMethods.UnregisterHotKey(Handle, HotkeyTriggerOnce);
            NativeMethods.UnregisterHotKey(Handle, HotkeyStop);
            SaveConfig();
            _picPreview.Image?.Dispose();
        };
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == HotkeyToggleAuto) ToggleAuto();
            else if (id == HotkeyTriggerOnce) TriggerOnce();
            else if (id == HotkeyStop) StopAll();
        }
        base.WndProc(ref m);
    }

    private Panel CreateCard(int x, int y, int w, int h) => new()
    {
        Location = new Point(x, y),
        Size = new Size(w, h),
        BackColor = CardBg
    };

    private static Button CreateFlatButton(string text, int x, int y, int w, int h, Color bg)
    {
        var btn = new Button
        {
            Location = new Point(x, y),
            Size = new Size(w, h),
            Text = text,
            BackColor = bg,
            ForeColor = TextMain,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private static Label MakeLabel(string text, int x, int y, int w) => new()
    {
        Location = new Point(x, y),
        Size = new Size(w, 20),
        Text = text,
        ForeColor = TextMuted
    };

    private static ComboBox MakeCombo(int x, int y, int w, string[] items, int selectedIdx)
    {
        var cb = new ComboBox
        {
            Location = new Point(x, y),
            Size = new Size(w, 24),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = InputBg,
            ForeColor = TextMain,
            FlatStyle = FlatStyle.Flat
        };
        cb.Items.AddRange(items);
        cb.SelectedIndex = Math.Clamp(selectedIdx, 0, items.Length - 1);
        return cb;
    }

    private static NumericUpDown MakeNum(int x, int y, int w, int min, int max, int val) => new()
    {
        Location = new Point(x, y),
        Size = new Size(w, 24),
        Minimum = min,
        Maximum = max,
        Value = Math.Clamp(val, min, max),
        BackColor = InputBg,
        ForeColor = TextMain,
        BorderStyle = BorderStyle.FixedSingle
    };

    private void SaveConfig()
    {
        _cfg.RememberPin = _chkRemember.Checked;
        _cfg.SetSavedPin(_txtPin.Text.Trim());
        _cfg.ClickMode = (ClickMode)_cmbClickMode.SelectedIndex;
        _cfg.CaptureMode = (CaptureMode)_cmbCaptureMode.SelectedIndex;
        _cfg.DigitDelayMs = (int)_numDigitDelay.Value;
        _cfg.ClickHoldMs = (int)_numClickHold.Value;
        _cfg.MaxConsecutiveAttempts = (int)_numMaxRetry.Value;
        _cfg.RoiOffsetX = (int)_numOffsetX.Value;
        _cfg.RoiOffsetY = (int)_numOffsetY.Value;
        _cfg.UseDetectedBoxCenter = _chkBoxCenter.Checked;
        _cfg.Save();
    }

    private void RefreshGameStatus()
    {
        GameWindowInfo? game = Pin2Engine.FindGameWindow();
        if (game == null)
        {
            _lblGameStatus.Text = "● Chưa thấy FC Online (fczf.exe / FIFAKC)";
            _lblGameStatus.ForeColor = AccentAmber;
            _btnElevate.Visible = false;
            return;
        }

        if (game.Value.IsMinimized)
        {
            _lblGameStatus.Text = $"● FC Online đang thu nhỏ (PID {game.Value.ProcessId})";
            _lblGameStatus.ForeColor = AccentAmber;
        }
        else if (game.Value.RequiresAdminWarning)
        {
            _lblGameStatus.Text = $"▲ FC Online ({game.Value.ClientWidth}x{game.Value.ClientHeight}) — Cần quyền Admin!";
            _lblGameStatus.ForeColor = AccentAmber;
        }
        else
        {
            _lblGameStatus.Text = $"● Đã kết nối FC Online ({game.Value.ClientWidth}x{game.Value.ClientHeight}, PID {game.Value.ProcessId})";
            _lblGameStatus.ForeColor = AccentGreen;
        }

        _btnElevate.Visible = game.Value.RequiresAdminWarning;
    }

    private void RelaunchAsAdmin()
    {
        try
        {
            SaveConfig();
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas"
            });
            Close();
        }
        catch (Exception ex)
        {
            Log($"Không nâng quyền Admin được: {ex.Message}");
        }
    }

    private void ToggleAuto()
    {
        if (_autoEnabled)
        {
            StopAuto();
            return;
        }

        string pin = _txtPin.Text.Trim();
        if (pin.Length < 4 || !pin.All(char.IsDigit))
        {
            Log("Vui lòng nhập mã PIN2 hợp lệ (tối thiểu 4 chữ số) trước khi bật.");
            return;
        }

        SaveConfig();
        _autoEnabled = true;
        _btnToggleAuto.Text = "TẮT TỰ ĐỘNG (F8)";
        _btnToggleAuto.BackColor = AccentRed;
        _btnToggleAuto.ForeColor = TextMain;

        _autoCts?.Cancel();
        _autoCts = new CancellationTokenSource();
        CancellationToken ct = _autoCts.Token;

        Log("Đã BẬT theo dõi tự động màn hình PIN2...");
        Task.Run(() => AutoWatchLoop(ct), ct);
    }

    private void StopAuto()
    {
        _autoEnabled = false;
        _autoCts?.Cancel();
        _autoCts = null;

        if (!IsDisposed)
        {
            BeginInvoke(() =>
            {
                _btnToggleAuto.Text = "BẬT TỰ ĐỘNG (F8)";
                _btnToggleAuto.BackColor = AccentGreen;
                _btnToggleAuto.ForeColor = Color.Black;
            });
        }
        Log("Đã TẮT theo dõi tự động.");
    }

    private void StopAll()
    {
        _onceCts?.Cancel();
        _onceCts = null;
        if (_autoEnabled)
            StopAuto();
        else
            Log("Đã dừng mọi thao tác.");
    }

    private void TriggerOnce()
    {
        if (_busyEntering)
        {
            Log("Đang trong quá trình nhập PIN2...");
            return;
        }

        string pin = _txtPin.Text.Trim();
        if (pin.Length < 4 || !pin.All(char.IsDigit))
        {
            Log("Vui lòng nhập mã PIN2 hợp lệ (tối thiểu 4 chữ số).");
            return;
        }

        SaveConfig();
        _onceCts?.Cancel();
        _onceCts = new CancellationTokenSource();
        CancellationToken ct = _onceCts.Token;

        Task.Run(() =>
        {
            _busyEntering = true;
            try
            {
                Log("Kích hoạt nhập PIN2 ngay...");
                var (ok, msg) = Pin2Engine.EnterPinSequence(pin, _cfg, ct, Log, UpdatePreview);
                Log(ok ? $"[OK] {msg}" : $"[LỖI] {msg}");
            }
            catch (OperationCanceledException)
            {
                Log("Đã hủy nhập PIN2.");
            }
            finally
            {
                _busyEntering = false;
            }
        }, ct);
    }

    private void RunTestOcr()
    {
        GameWindowInfo? game = Pin2Engine.FindGameWindow();
        if (game == null)
        {
            Log("Chưa thấy FC Online đang mở để Test OCR.");
            return;
        }
        if (game.Value.IsMinimized)
        {
            Log("Cửa sổ FC Online đang thu nhỏ, hãy mở lên rồi bấm Test OCR.");
            return;
        }

        using Bitmap? roi = Pin2Engine.CaptureKeypadRoi(game.Value, _cfg.CaptureMode,
            _cfg.RoiOffsetX, _cfg.RoiOffsetY, out Rectangle rect, out string method);
        if (roi == null)
        {
            Log("Không chụp được vùng bàn phím PIN2.");
            return;
        }

        KeypadOcrResult ocr = DigitOcr.RecognizeKeypad(roi);
        UpdatePreview(Pin2Engine.RenderPreview(roi, ocr), ocr);

        string digitsStr = ocr.AssignedDigits.Length == 10
            ? $"[{string.Join(" ", ocr.AssignedDigits.Take(5))} | {string.Join(" ", ocr.AssignedDigits.Skip(5))}]"
            : $"[{string.Join(" ", ocr.AssignedDigits)}]";
        Log($"Test OCR [{method}] ROI=({rect.X},{rect.Y},{rect.Width}x{rect.Height}) T={ocr.Threshold} -> {ocr.Reason} {digitsStr}");
    }

    private void AutoWatchLoop(CancellationToken ct)
    {
        int stableFrames = 0;
        int consecutiveAttempts = 0;
        bool waitingKeypadGone = false;
        long cooldownUntilTick = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                Thread.Sleep(Math.Max(100, _cfg.PollIntervalMs));
                if (ct.IsCancellationRequested || _busyEntering) continue;

                GameWindowInfo? game = Pin2Engine.FindGameWindow();
                if (game == null || game.Value.IsMinimized)
                {
                    stableFrames = 0;
                    waitingKeypadGone = false;
                    consecutiveAttempts = 0;
                    continue;
                }

                using Bitmap? roi = Pin2Engine.CaptureKeypadRoi(game.Value, _cfg.CaptureMode,
                    _cfg.RoiOffsetX, _cfg.RoiOffsetY, out _, out _);
                if (roi == null)
                {
                    stableFrames = 0;
                    continue;
                }

                KeypadOcrResult ocr = DigitOcr.RecognizeKeypad(roi);

                if (!ocr.IsValidKeypad)
                {
                    stableFrames = 0;
                    if (waitingKeypadGone)
                    {
                        waitingKeypadGone = false;
                        consecutiveAttempts = 0;
                        Log("Bàn phím PIN2 đã đóng (xác thực thành công). Sẵn sàng cho lần sau.");
                    }
                    continue;
                }

                UpdatePreview(Pin2Engine.RenderPreview(roi, ocr), ocr);

                if (Environment.TickCount64 < cooldownUntilTick)
                    continue;

                if (waitingKeypadGone && consecutiveAttempts >= _cfg.MaxConsecutiveAttempts)
                {
                    Log($"Bàn phím PIN2 vẫn hiện sau {consecutiveAttempts} lần thử — tự TẮT để tránh khóa tài khoản! Kiểm tra lại mã PIN2.");
                    StopAuto();
                    return;
                }

                stableFrames++;
                if (stableFrames < 2)
                    continue; // Confirm keypad visible across 2 consecutive polls (~500ms)

                string pin = string.Empty;
                Invoke(() => pin = _txtPin.Text.Trim());

                _busyEntering = true;
                try
                {
                    consecutiveAttempts++;
                    Log($"Phát hiện bàn phím PIN2! Đang tự nhập (lần {consecutiveAttempts}/{_cfg.MaxConsecutiveAttempts})...");
                    var (ok, msg) = Pin2Engine.EnterPinSequence(pin, _cfg, ct, Log, UpdatePreview);
                    Log(ok ? $"[OK] {msg}" : $"[LỖI] {msg}");
                    waitingKeypadGone = true;
                    stableFrames = 0;
                    cooldownUntilTick = Environment.TickCount64 + Math.Max(1500, _cfg.CooldownMs);
                }
                finally
                {
                    _busyEntering = false;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log($"Lỗi vòng lặp: {ex.Message}");
                Thread.Sleep(500);
            }
        }
    }

    private void UpdatePreview(Bitmap annotated, KeypadOcrResult ocr)
    {
        if (IsDisposed)
        {
            annotated.Dispose();
            return;
        }

        BeginInvoke(() =>
        {
            if (IsDisposed)
            {
                annotated.Dispose();
                return;
            }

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

    private void Log(string msg)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        if (IsDisposed) return;

        void Append()
        {
            if (IsDisposed) return;
            _txtLog.AppendText(line + Environment.NewLine);
            if (_txtLog.Lines.Length > 200)
            {
                string[] tail = _txtLog.Lines.Skip(_txtLog.Lines.Length - 150).ToArray();
                _txtLog.Lines = tail;
                _txtLog.SelectionStart = _txtLog.TextLength;
                _txtLog.ScrollToCaret();
            }
        }

        if (InvokeRequired) BeginInvoke(Append);
        else Append();
    }
}
