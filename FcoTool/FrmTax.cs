using System.Drawing;
using System.Globalization;

namespace FcoTool;

/// <summary>
/// Built-in FC Online player sale tax calculator (matching AutoMua FrmTax / FFZik Dialog Tax).
/// Base commission = 40%; SVIP refunds 30% of commission (+12%), GCafe/PC refunds 10% (+4%), plus optional Coupon %.
/// </summary>
internal sealed class FrmTax : Form
{
    private readonly TextBox _txtPrice;
    private readonly CheckBox _chkSvip;
    private readonly CheckBox _chkPc;
    private readonly NumericUpDown _numCoupon;
    private readonly Label _lblTax;
    private readonly Label _lblDiscount;
    private readonly Label _lblNet;

    public FrmTax()
    {
        Text = "Tính Thuế Cầu Thủ";
        Size = new Size(370, 265);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(20, 24, 33);
        ForeColor = Color.FromArgb(236, 241, 248);
        Font = new Font("Segoe UI", 9.5f);

        Controls.Add(new Label { Location = new Point(14, 14), Size = new Size(160, 20), Text = "Giá bán cầu thủ (BP):", ForeColor = Color.FromArgb(148, 163, 184) });
        _txtPrice = new TextBox
        {
            Location = new Point(14, 36),
            Size = new Size(326, 28),
            BackColor = Color.FromArgb(14, 18, 25),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 11.5f, FontStyle.Bold),
            PlaceholderText = "VD: 1000000000 hoặc 1.5B"
        };
        _txtPrice.TextChanged += (_, _) => Recalc();

        _chkSvip = new CheckBox { Location = new Point(14, 74), Size = new Size(140, 22), Text = "SVIP (-30% thuế)", Checked = true };
        _chkPc = new CheckBox { Location = new Point(160, 74), Size = new Size(160, 22), Text = "GCafe/PC (-10% thuế)" };
        _chkSvip.CheckedChanged += (_, _) => Recalc();
        _chkPc.CheckedChanged += (_, _) => Recalc();

        Controls.Add(new Label { Location = new Point(14, 106), Size = new Size(140, 20), Text = "Thẻ giảm thuế (%):", ForeColor = Color.FromArgb(148, 163, 184) });
        _numCoupon = new NumericUpDown
        {
            Location = new Point(160, 103),
            Size = new Size(76, 24),
            Minimum = 0,
            Maximum = 50,
            Value = 0,
            BackColor = Color.FromArgb(14, 18, 25),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        _numCoupon.ValueChanged += (_, _) => Recalc();

        _lblTax = new Label { Location = new Point(14, 140), Size = new Size(326, 20), Text = "Hoa hồng (-40%): 0 BP", ForeColor = Color.FromArgb(248, 113, 113), Font = new Font("Consolas", 9.5f) };
        _lblDiscount = new Label { Location = new Point(14, 164), Size = new Size(326, 20), Text = "Giảm thuế: +0 BP (0%)", ForeColor = Color.FromArgb(96, 165, 250), Font = new Font("Consolas", 9.5f) };
        _lblNet = new Label { Location = new Point(14, 190), Size = new Size(326, 26), Text = "Thực nhận: 0 BP", ForeColor = Color.FromArgb(74, 222, 128), Font = new Font("Consolas", 11.5f, FontStyle.Bold) };

        Controls.AddRange(new Control[] { _txtPrice, _chkSvip, _chkPc, _numCoupon, _lblTax, _lblDiscount, _lblNet });
        Load += (_, _) => DwmHelper.EnableDarkTitleBar(Handle);
    }

    private void Recalc()
    {
        string s = _txtPrice.Text.Trim().Replace(",", "").Replace(" ", "").ToUpperInvariant();
        if (string.IsNullOrEmpty(s))
        {
            _lblTax.Text = "Hoa hồng (-40%): 0 BP";
            _lblDiscount.Text = "Giảm thuế: +0 BP (0%)";
            _lblNet.Text = "Thực nhận: 0 BP";
            return;
        }

        double mult = 1.0;
        if (s.EndsWith("B")) { mult = 1_000_000_000.0; s = s[..^1]; }
        else if (s.EndsWith("M")) { mult = 1_000_000.0; s = s[..^1]; }
        else if (s.EndsWith("K")) { mult = 1_000.0; s = s[..^1]; }

        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double raw) || raw < 0)
            return;

        double price = raw * mult;
        double baseTax = price * 0.40;
        double discPct = (_chkSvip.Checked ? 0.30 : 0.0)
                       + (_chkPc.Checked ? 0.10 : 0.0)
                       + ((double)_numCoupon.Value / 100.0);
        discPct = Math.Min(1.0, discPct);

        double refund = baseTax * discPct;
        double net = price - baseTax + refund;

        _lblTax.Text = $"Hoa hồng (-40%): {baseTax:N0} BP";
        _lblDiscount.Text = $"Giảm thuế: +{refund:N0} BP ({discPct * 100:0}%)";
        _lblNet.Text = $"Thực nhận: {net:N0} BP";
    }
}
