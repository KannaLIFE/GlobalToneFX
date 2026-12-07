using System;
using System.Drawing;
using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GlobalToneFX;

/// <summary>
/// 自绘滑杆。原生 TrackBar 的外观由系统主题决定，颜色根本改不动，
/// 想要「黑胶 + 金」那种观感只能自己画一个。
///
/// 支持横向 / 竖向；Bipolar = 从 0 点向两侧填充（均衡器每段都是 ±12 dB，
/// 从中间长出去比从最左边一路填过来直观得多）。
/// 对外接口刻意和 TrackBar 保持一致（Minimum / Maximum / Value / ValueChanged），
/// 这样调用方几乎不用改。
/// </summary>
public sealed class GoldSlider : Control
{
    int _min, _max, _val;
    bool _drag;

    public GoldSlider()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                 ControlStyles.SupportsTransparentBackColor, true);
        TabStop = true;
        Height = 30;
        BackColor = Color.Transparent;
        ForeColor = Theme.Text;
    }

    [DefaultValue(Orientation.Horizontal)]
    public Orientation Orientation { get; set; } = Orientation.Horizontal;

    /// <summary>true 时填充从 0 点出发，而不是从最左/最下出发。</summary>
    [DefaultValue(false)]
    public bool Bipolar { get; set; }

    [DefaultValue(0)]
    public int Minimum { get => _min; set { _min = value; if (_val < _min) _val = _min; Invalidate(); } }
    [DefaultValue(0)]
    public int Maximum { get => _max; set { _max = value; if (_val > _max) _val = _max; Invalidate(); } }

    [DefaultValue(0)]
    public int Value
    {
        get => _val;
        set
        {
            int v = _max > _min ? Math.Clamp(value, _min, _max) : value;
            if (v == _val) return;
            _val = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler ValueChanged;

    float Sc => DeviceDpi / 96f;         // 按屏幕缩放画，200% 屏上不会细得像头发丝
    int Pad => (int)Math.Round(10 * Sc); // 两端留白，滑块不会贴到边

    bool Vertical => Orientation == Orientation.Vertical;
    int TrackLength => Math.Max(1, (Vertical ? Height : Width) - Pad * 2);
    double Norm => _max > _min ? (_val - _min) / (double)(_max - _min) : 0;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (BackColor.A == 255)
            using (var bg = new SolidBrush(BackColor)) g.FillRectangle(bg, ClientRectangle);

        int span = TrackLength;
        int pos = Pad + (int)Math.Round(Norm * span);

        double zeroNorm = Bipolar && _max > _min ? (0 - _min) / (double)(_max - _min) : 0;
        int zeroPos = Pad + (int)Math.Round(zeroNorm * span);

        float th = 5f * Sc;          // 槽的粗细
        float rad = 2.5f * Sc;       // 圆角

        var track = Vertical
            ? new RectangleF(Width / 2f - th / 2, Pad, th, span)
            : new RectangleF(Pad, Height / 2f - th / 2, span, th);
        using (var b = new SolidBrush(Theme.Track)) FillRounded(g, b, track, rad);

        // 已选段
        int a = Math.Min(zeroPos, pos), c = Math.Max(zeroPos, pos);
        if (c - a > 0)
        {
            var fill = Vertical
                ? new RectangleF(Width / 2f - th / 2, a, th, c - a)
                : new RectangleF(a, Height / 2f - th / 2, c - a, th);
            using (var b = new SolidBrush(Theme.Gold)) FillRounded(g, b, fill, rad);
        }

        // 0 刻度线（双极滑杆才有意义）
        if (Bipolar)
        {
            using var pen = new Pen(Color.FromArgb(90, Theme.Text), 1f * Sc);
            if (Vertical) g.DrawLine(pen, 0, zeroPos, Width, zeroPos);
            else g.DrawLine(pen, zeroPos, 0, zeroPos, Height);
        }

        // 滑块
        float r = 8f * Sc;
        float cx = Vertical ? Width / 2f : pos;
        float cy = Vertical ? pos : Height / 2f;
        if (Focused)
            using (var halo = new SolidBrush(Color.FromArgb(60, Theme.Gold)))
                g.FillEllipse(halo, cx - r - 3 * Sc, cy - r - 3 * Sc, (r + 3 * Sc) * 2, (r + 3 * Sc) * 2);

        using (var b = new SolidBrush(Theme.Gold)) g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
        using (var pen = new Pen(Theme.GoldDeep, 1.6f * Sc)) g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
        using (var b = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
            g.FillEllipse(b, cx - r * 0.35f, cy - r * 0.35f, r * 0.7f, r * 0.7f);
    }

    static void FillRounded(Graphics g, Brush b, RectangleF r, float radius)
    {
        using var path = new GraphicsPath();
        float d = radius * 2;
        if (r.Width <= 0 || r.Height <= 0) return;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        g.FillPath(b, path);
    }

    // ---------- 输入 ----------

    void SetFromPoint(Point pt)
    {
        double t = Vertical
            ? ((Vertical ? Height : 0) - Pad - pt.Y) / (double)TrackLength
            : (pt.X - Pad) / (double)TrackLength;
        t = Math.Clamp(t, 0, 1);
        Value = _min + (int)Math.Round(t * (_max - _min));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        _drag = true;
        SetFromPoint(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag) SetFromPoint(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _drag = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        _drag = false;
    }

    // 方向键要落在自己身上，不能被外面的滚动容器抢去翻页
    protected override bool IsInputKey(Keys keyData) => true;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int step = e.Shift ? 10 : 1;
        int page = Math.Max(1, (_max - _min) / 10);
        switch (e.KeyCode)
        {
            case Keys.Right:
            case Keys.Up: Value = _val + step; break;
            case Keys.Left:
            case Keys.Down: Value = _val - step; break;
            case Keys.PageUp: Value = _val + page; break;
            case Keys.PageDown: Value = _val - page; break;
            case Keys.Home: Value = _min; break;
            case Keys.End: Value = _max; break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    protected override void OnEnter(EventArgs e) { base.OnEnter(e); Invalidate(); }
    protected override void OnLeave(EventArgs e) { base.OnLeave(e); Invalidate(); }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }
}
