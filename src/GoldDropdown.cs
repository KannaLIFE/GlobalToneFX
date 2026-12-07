using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GlobalToneFX;

/// <summary>
/// 自绘下拉框。原生 ComboBox 一旦开着视觉样式就不认 BackColor，
/// 在黑棕底上会留一个刺眼的白框，所以干脆自己画一个。
///
/// 对外保持 ComboBox 最常用的那套接口（Items / SelectedIndex / SelectedIndexChanged），
/// 这样调用方几乎不用改。
/// </summary>
public sealed class GoldDropdown : Control
{
    readonly List<string> _items = new();
    int _sel = -1;
    bool _hover;

    public GoldDropdown()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        Height = 34;
        Cursor = Cursors.Hand;
    }

    public List<string> Items => _items;

    /// <summary>
    /// 整批替换选项（保存自定义预设后会重新载入预设库）。
    ///
    /// 和原生 ComboBox 一样，换完之后选择回到 -1，并且**会**发一次
    /// SelectedIndexChanged —— 否则「先选了 A、存成新预设、再点回 A」
    /// 因为索引没变而什么都不发生，看起来就像又坏了。
    /// </summary>
    public void SetItems(IEnumerable<string> items)
    {
        _items.Clear();
        if (items != null) _items.AddRange(items);
        bool hadSelection = _sel != -1;
        _sel = -1;
        Invalidate();
        if (hadSelection) SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    [System.ComponentModel.DefaultValue(-1)]
    public int SelectedIndex
    {
        get => (_sel >= 0 && _sel < _items.Count) ? _sel : -1;
        set
        {
            int v = (value < 0 || value >= _items.Count) ? -1 : value;
            if (v == SelectedIndex) return;
            _sel = v;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string SelectedItem
    {
        get { int i = SelectedIndex; return i >= 0 ? _items[i] : null; }
    }

    public event EventHandler SelectedIndexChanged;

    float Sc => DeviceDpi / 96f;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var path = Rounded(r, 9f * Sc))
        using (var b = new SolidBrush(_hover && Enabled ? Theme.CardHover : Theme.Card))
            g.FillPath(b, path);

        string txt = SelectedItem ?? "";
        var tr = new Rectangle((int)r.X + (int)(12 * Sc), (int)r.Y, (int)r.Width - (int)(44 * Sc), (int)r.Height);
        TextRenderer.DrawText(g, txt, Font, tr,
            Enabled ? Theme.Text : Theme.Dim,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // 右侧小三角
        float cx = r.Right - 18 * Sc, cy = r.Height / 2f, w = 5f * Sc;
        PointF[] tri = { new(cx - w, cy - w / 2), new(cx + w, cy - w / 2), new(cx, cy + w / 2 + Sc) };
        using var ab = new SolidBrush(Enabled ? Theme.Gold : Theme.Dim);
        g.FillPolygon(ab, tri);
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled) ShowMenu();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            ShowMenu();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    void ShowMenu()
    {
        if (_items.Count == 0) return;

        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            Font = Font,
            BackColor = Theme.Bg,
            ForeColor = Theme.Text
        };

        for (int i = 0; i < _items.Count; i++)
        {
            int idx = i;
            var item = new ToolStripMenuItem(_items[i])
            {
                BackColor = Theme.Bg,
                ForeColor = Theme.Text,
                Font = i == SelectedIndex ? new Font(Font, FontStyle.Bold) : Font
            };
            item.Click += (s, ev) => SelectedIndex = idx;
            menu.Items.Add(item);
        }

        menu.Show(this, new Point(0, Height));
    }

    sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColors()) { RoundedEdges = false; }
    }

    sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Bg;
        public override Color ImageMarginGradientBegin => Theme.Bg;
        public override Color ImageMarginGradientMiddle => Theme.Bg;
        public override Color ImageMarginGradientEnd => Theme.Bg;
        public override Color MenuBorder => Theme.CardHover;
        public override Color MenuItemBorder => Theme.CardHover;
        public override Color MenuItemSelected => Theme.CardHover;
        public override Color MenuItemSelectedGradientBegin => Theme.CardHover;
        public override Color MenuItemSelectedGradientEnd => Theme.CardHover;
        public override Color MenuItemPressedGradientBegin => Theme.CardHover;
        public override Color MenuItemPressedGradientEnd => Theme.CardHover;
        public override Color SeparatorDark => Theme.Track;
        public override Color SeparatorLight => Theme.Track;
    }
}
