using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GlobalToneFX;

/// <summary>控制面板（自适应布局，含完整预设下拉）。</summary>
public class MainForm : Form
{
    EffectsParams p;

    CheckBox chkGlobal;
    CheckBox chkEq;
    GoldDropdown comboEq;
    GoldSlider[] eqBars = new GoldSlider[10];
    Label[] eqVals = new Label[10];

    CheckBox chkSe;
    GoldSlider barBass, barTreble, barDepth;
    Label lblBass, lblTreble, lblDepth;

    CheckBox chkReverb;
    GoldDropdown comboEnv;
    GoldSlider barWet, barDecay;
    Label lblWet, lblDecay;

    Label status;
    Label lblPresetState;
    Label lblPresetPath;
    Label tcTitle, tcNote;
    readonly GoldDropdown[] tcFreq = new GoldDropdown[3];
    readonly GoldSlider[] tcGain = new GoldSlider[3];
    readonly Label[] tcVal = new Label[3];
    Button btnExtract;
    Label lblApoState;
    Button btnLinkApo;
    bool loading;

    /// <summary>
    /// 改动后等用户手停下来再真正写配置。
    /// 拖滑块时 ValueChanged 一秒能发几十次，每次都重渲染 27 万采样的 IR 会卡顿，
    /// 所以攒一下、停下来再落盘（350 ms 人感觉不到，但足够把抖动合成一次）。
    /// </summary>
    readonly System.Windows.Forms.Timer applyTimer = new() { Interval = 350 };

    static readonly Font UIFont = new Font("Microsoft YaHei UI", 11F);
    static readonly Font BoldFont = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
    static readonly Font TitleFont = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);

    /// <summary>96 DPI 下的设计尺寸，运行时按 DeviceDpi 放大。</summary>
    double UiScale = 1.0;

    int S(int px) => (int)Math.Round(px * UiScale);

    public MainForm()
    {
        // 先逼出窗口句柄：句柄没建之前 DeviceDpi 恒为 96，
        // 那样在 200% 缩放的屏幕上整块面板会按 100% 排，字大框小、挤成一团。
        _ = Handle;
        UiScale = DeviceDpi / 96.0;

        p = EffectsParams.Load();
        AutoScaleMode = AutoScaleMode.None;
        BuildUi();
        LoadToUi();
        applyTimer.Tick += (s, e) => { applyTimer.Stop(); ApplyNow(); };
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // 深色标题栏：不然一条白色标题栏架在黑金面板上，特别跳。
        // 20 是 Win10 2004+ 的属性号，老版本是 19，两个都试一下。
        int on = 1;
        if (DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)) != 0)
            DwmSetWindowAttribute(Handle, 19, ref on, sizeof(int));
    }

    void BuildUi()
    {
        Text = Loc.T("app.title");
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(1040), S(880));
        MinimumSize = new Size(S(780), S(600));
        Font = UIFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;

        // 只留竖向滚动条：内容放进一个 Dock=Top 的流式面板，
        // 它的宽度永远跟着可视区走，宽了就换行不会横向撑开，
        // 所以横向滚动条根本没有出现的理由。
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg };
        var root = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(S(26), S(22), S(26), S(28)),
            Margin = new Padding(0),
            BackColor = Theme.Bg
        };
        scroll.Controls.Add(root);
        Controls.Add(scroll);

        chkGlobal = MakeToggle(Loc.T("main.global"), p.GlobalEnabled);
        chkGlobal.Margin = new Padding(0, 0, 0, 12);
        chkGlobal.CheckedChanged += (s, e) => { if (!loading) { p.GlobalEnabled = chkGlobal.Checked; ScheduleApply(); } };
        root.Controls.Add(chkGlobal);

        // ---------- 预设横幅（首次使用要提取一次） ----------
        root.Controls.Add(BuildPresetBanner());

        // ---------- Equalizer APO 接入状态 ----------
        root.Controls.Add(BuildApoBanner());

        // ---------- 均衡器 ----------
        root.Controls.Add(SectionTitle(Loc.T("section.eq")));
        chkEq = MakeToggle(Loc.T("eq.enable"), p.EqOn);
        chkEq.CheckedChanged += (s, e) => { if (!loading) { p.EqOn = chkEq.Checked; ScheduleApply(); } };
        root.Controls.Add(chkEq);

        var eqComboRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        eqComboRow.Controls.Add(new Label { Text = Loc.T("preset.label"), AutoSize = true, Margin = new Padding(0, 11, 8, 0) });
        comboEq = new GoldDropdown { Width = S(230), Height = S(38), Font = UIFont, Margin = new Padding(0, 2, 0, 0) };
        comboEq.SetItems(Presets.Eq.Length > 0 ? Presets.EqNames : new[] { Loc.T("preset.none") });
        comboEq.Enabled = Presets.Eq.Length > 0;
        comboEq.SelectedIndexChanged += OnEqPresetChanged;   // 少了这一行，选预设就是个纯装饰的下拉框
        eqComboRow.Controls.Add(comboEq);
        root.Controls.Add(eqComboRow);

        var eqFlow = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight, WrapContents = true,
            Margin = new Padding(0, 0, 0, 10)
        };
        for (int i = 0; i < 10; i++) eqFlow.Controls.Add(BuildEqBand(i));
        root.Controls.Add(eqFlow);

        // ---------- 增强音效 ----------
        root.Controls.Add(SectionTitle(Loc.T("section.se")));
        chkSe = MakeToggle(Loc.T("se.enable"), p.SeOn);
        chkSe.CheckedChanged += (s, e) => { if (!loading) { p.SeOn = chkSe.Checked; ScheduleApply(); } };
        root.Controls.Add(chkSe);
        root.Controls.Add(BuildSliderRow(Loc.T("se.bass"), -12, 12, out barBass, out lblBass, OnBassChanged, ""));
        root.Controls.Add(BuildSliderRow(Loc.T("se.treble"), -12, 12, out barTreble, out lblTreble, OnTrebleChanged, ""));
        root.Controls.Add(BuildSliderRow(Loc.T("se.presence"), 0, 100, out barDepth, out lblDepth, OnDepthChanged, "%"));
        // 环绕强度（stereoizer）需要 M/S 矩阵处理，Equalizer APO 配置语言做不到，故不提供该项。

        // ---------- 环境音效 ----------
        root.Controls.Add(SectionTitle(Loc.T("section.rvb")));
        chkReverb = MakeToggle(Loc.T("rvb.enable"), p.ReverbOn);
        chkReverb.CheckedChanged += (s, e) => { if (!loading) { p.ReverbOn = chkReverb.Checked; ScheduleApply(); } };
        root.Controls.Add(chkReverb);

        var envComboRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        envComboRow.Controls.Add(new Label { Text = Loc.T("preset.label"), AutoSize = true, Margin = new Padding(0, 11, 8, 0) });
        comboEnv = new GoldDropdown { Width = S(230), Height = S(38), Font = UIFont, Margin = new Padding(0, 2, 0, 0) };
        comboEnv.SetItems(Presets.Env.Length > 0 ? Presets.EnvNames : new[] { Loc.T("preset.none") });
        comboEnv.Enabled = Presets.Env.Length > 0;
        comboEnv.SelectedIndexChanged += OnEnvPresetChanged;  // 同上
        envComboRow.Controls.Add(comboEnv);
        root.Controls.Add(envComboRow);

        root.Controls.Add(BuildSliderRow(Loc.T("rvb.wet"), -400, 0, out barWet, out lblWet, OnWetChanged, "dB"));
        root.Controls.Add(BuildSliderRow(Loc.T("rvb.decay"), 5, 100, out barDecay, out lblDecay, OnDecayChanged, "s"));

        // ---------- 混响音调控制（rvb.tc 三段） ----------
        tcTitle = SectionTitle(Loc.T("section.rvb.tc"));
        tcNote = new Label
        {
            Text = Loc.T("rvb.tc.note"), AutoSize = true, MaximumSize = new Size(S(900), 0),
            ForeColor = Theme.Dim, Margin = new Padding(4, 0, 4, 4)
        };
        root.Controls.Add(tcTitle);
        root.Controls.Add(tcNote);
        for (int i = 0; i < 3; i++) root.Controls.Add(BuildTcRow(i));

        // ---------- 按钮 ----------
        var btnRow = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight, WrapContents = true,
            Margin = new Padding(0, 12, 0, 6)
        };
        var btnReset = MakeButton(Loc.T("btn.reset"), false);
        btnReset.Click += (s, e) => { p = EffectsParams.Default(); LoadToUi(); ScheduleApply(); };
        var btnSavePreset = MakeButton(Loc.T("preset.save.button"), true);
        btnSavePreset.Click += (s, e) => OnSavePresetClicked();
        // 改任何一项都自动生效，所以不再需要「应用」按钮；重启音频服务只作为兜底保留。
        var btnRestart = MakeButton(Loc.T("btn.restart"), false);
        btnRestart.Click += (s, e) => RestartAudioService();
        btnRow.Controls.Add(btnReset);
        btnRow.Controls.Add(btnSavePreset);
        btnRow.Controls.Add(btnRestart);
        root.Controls.Add(btnRow);

        status = new Label
        {
            Text = Loc.T("hint.text"), ForeColor = Theme.Dim,
            AutoSize = true, MaximumSize = new Size(S(900), 0), Margin = new Padding(0, 8, 0, 0)
        };
        root.Controls.Add(status);

        root.PerformLayout();
    }

    /// <summary>把方形控件裁成圆角，网易云那种胶囊感全靠这个。</summary>
    static void RoundCorners(Control c, int radius)
    {
        void Apply()
        {
            if (c.Width <= radius * 2 || c.Height <= radius * 2) return;
            int d = radius * 2;
            using var path = new GraphicsPath();
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(c.Width - d, 0, d, d, 270, 90);
            path.AddArc(c.Width - d, c.Height - d, d, d, 0, 90);
            path.AddArc(0, c.Height - d, d, d, 90, 90);
            path.CloseFigure();
            var old = c.Region;
            c.Region = new Region(path);
            old?.Dispose();
        }
        c.SizeChanged += (s, e) => Apply();
        Apply();
    }

    /// <summary>深色扁平按钮；primary = 金色实心（用于主要动作）。</summary>
    Button MakeButton(string text, bool primary)
    {
        var b = new Button
        {
            Text = text, AutoSize = true,
            Font = BoldFont,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Theme.Gold : Theme.Card,
            ForeColor = primary ? Theme.Bg : Theme.Text,
            Padding = new Padding(S(16), S(7), S(16), S(7)),
            Margin = new Padding(0, 0, S(12), 0),
            UseVisualStyleBackColor = false
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = primary ? Theme.GoldDeep : Theme.CardHover;
        RoundCorners(b, S(9));
        return b;
    }

    /// <summary>开关做成胶囊按钮：勾上就是金色实心，比系统灰白方框好看得多。</summary>
    CheckBox MakeToggle(string text, bool isChecked)
    {
        var c = new CheckBox
        {
            Text = text,
            // 不用 AutoSize：Appearance.Button 下它按旧字体算宽度，长文本会被截掉半个字。
            AutoSize = false,
            Font = BoldFont,
            Appearance = Appearance.Button,
            FlatStyle = FlatStyle.Flat,
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(0, 2, 0, 8),
            UseVisualStyleBackColor = false
        };
        var sz = TextRenderer.MeasureText(text, BoldFont);
        c.Size = new Size(sz.Width + S(40), S(40));
        c.FlatAppearance.BorderSize = 0;
        c.Checked = isChecked;
        c.FlatAppearance.CheckedBackColor = Theme.Gold;
        c.FlatAppearance.MouseOverBackColor = Theme.CardHover;
        c.BackColor = c.Checked ? Theme.Gold : Theme.Card;
        c.ForeColor = c.Checked ? Theme.Bg : Theme.Text;
        c.CheckedChanged += (s, e) => RestyleToggle(c);
        RoundCorners(c, S(9));
        return c;
    }

    static void RestyleToggle(CheckBox c)
    {
        c.BackColor = c.Checked ? Theme.Gold : Theme.Card;
        c.ForeColor = c.Checked ? Theme.Bg : Theme.Text;
    }

    /// <summary>下拉框也走自绘，否则展开的列表是系统白色，跟黑金底完全撞。</summary>
    void DarkCombo(ComboBox c)
    {
        c.FlatStyle = FlatStyle.Flat;
        c.BackColor = Theme.Card;
        c.ForeColor = Theme.Text;
        c.DrawMode = DrawMode.OwnerDrawFixed;
        c.ItemHeight = 22;
        c.DrawItem += (s, e) =>
        {
            var cb = (ComboBox)s;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(sel ? Theme.GoldDeep : Theme.Card))
                e.Graphics.FillRectangle(bg, e.Bounds);
            if (e.Index < 0) return;
            using var fg = new SolidBrush(sel ? Theme.Bg : Theme.Text);
            e.Graphics.DrawString(cb.Items[e.Index]?.ToString() ?? "", cb.Font, fg, e.Bounds.X + 6, e.Bounds.Y + 3);
        };
    }

    Label SectionTitle(string t)
        => new Label { Text = t, AutoSize = true, Font = TitleFont, ForeColor = Theme.Gold, Margin = new Padding(0, 6, 0, 2) };

    /// <summary>
    /// 预设横幅：本程序不附带任何预设数据，首次使用必须从本机客户端提取一次。
    /// 用一个显眼的按钮承载这件事，而不是让用户对着空的预设下拉发呆。
    /// </summary>
    Control BuildPresetBanner()
    {
        var box = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Margin = new Padding(0, 0, 0, 10)
        };

        lblPresetState = new Label
        {
            AutoSize = true, MaximumSize = new Size(980, 0),
            Margin = new Padding(0, 0, 0, 4)
        };

        var row = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
            Margin = new Padding(0, 0, 0, 0)
        };
        btnExtract = MakeButton(Loc.T("preset.extract"), true);
        btnExtract.Click += OnExtractClicked;
        lblPresetPath = new Label
        {
            Text = Presets.FilePath, AutoSize = true,
            ForeColor = Theme.Dim,
            Margin = new Padding(0, 7, 0, 0)
        };
        row.Controls.Add(btnExtract);
        row.Controls.Add(lblPresetPath);

        box.Controls.Add(lblPresetState);
        box.Controls.Add(row);
        UpdatePresetBanner();
        return box;
    }

    void UpdatePresetBanner()
    {
        if (lblPresetState == null) return;
        if (Presets.Loaded)
        {
            lblPresetState.ForeColor = Theme.Ok;
            lblPresetState.Text = Loc.F("preset.ok", Presets.Eq.Length, Presets.Env.Length);
            if (lblPresetPath != null)
                lblPresetPath.Text = Presets.IsBuiltIn ? Loc.T("preset.builtin") : Presets.Source;
        }
        else
        {
            lblPresetState.ForeColor = Theme.Bad;
            lblPresetState.Text = Loc.T("preset.failed") +
                (string.IsNullOrEmpty(Presets.LastError) ? Loc.T("preset.none") : Presets.LastError);
            if (lblPresetPath != null) lblPresetPath.Text = "";
        }
    }

    void RefreshPresetCombos()
    {
        bool wasLoading = loading;
        loading = true;
        comboEq.SetItems(Presets.Eq.Length > 0 ? Presets.EqNames : new[] { Loc.T("preset.none") });
        comboEq.Enabled = Presets.Eq.Length > 0;
        comboEnv.SetItems(Presets.Env.Length > 0 ? Presets.EnvNames : new[] { Loc.T("preset.none") });
        comboEnv.Enabled = Presets.Env.Length > 0;
        loading = wasLoading;
    }

    /// <summary>
    /// 「提取预设」：调用自己的 --extract-presets 子进程，它会自己开一个控制台显示进度，
    /// 结束后回到这里重载预设并刷新下拉框。
    /// </summary>
    async void OnExtractClicked(object sender, EventArgs e)
    {
        if (MessageBox.Show(Loc.T("preset.extract.confirm"), Loc.T("msg.title"),
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            return;

        btnExtract.Enabled = false;
        lblPresetState.ForeColor = Theme.Gold;
        lblPresetState.Text = Loc.T("preset.extracting");
        try
        {
            var psi = new ProcessStartInfo(Application.ExecutablePath, "--extract-presets")
            {
                UseShellExecute = true
            };
            using (var proc = Process.Start(psi))
            {
                if (proc != null) await Task.Run(() => proc.WaitForExit());
            }

            Presets.Reload();
            RefreshPresetCombos();
        }
        catch (Exception ex)
        {
            Presets.Reload();
            lblPresetState.ForeColor = Theme.Bad;
            lblPresetState.Text = Loc.T("preset.failed") + ex.Message;
            return;
        }
        finally
        {
            btnExtract.Enabled = true;
        }

        UpdatePresetBanner();
    }

    /// <summary>
    /// Equalizer APO 接入条。没接上时音效永远不会生效，而手工去 Program Files 里
    /// 改 config.txt 对普通用户来说等于劝退，所以给一个按钮直接代劳。
    /// </summary>
    Control BuildApoBanner()
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight, WrapContents = true,
            Margin = new Padding(0, 0, 0, 10)
        };
        lblApoState = new Label
        {
            AutoSize = true, MaximumSize = new Size(780, 0),
            Margin = new Padding(0, 7, 12, 0)
        };
        btnLinkApo = MakeButton(Loc.T("apo.link.button"), true);
        btnLinkApo.Click += OnLinkApoClicked;

        row.Controls.Add(lblApoState);
        row.Controls.Add(btnLinkApo);
        UpdateApoBanner();
        return row;
    }

    /// <summary>从托盘重新打开面板时刷新一下 APO 状态（用户可能刚装完或刚接入）。</summary>
    public void UpdateApoState() => UpdateApoBanner();

    void UpdateApoBanner()
    {
        if (lblApoState == null || btnLinkApo == null) return;

        if (!ApoLinker.Installed)
        {
            lblApoState.ForeColor = Theme.Bad;
            lblApoState.Text = Loc.T("apo.missing");
            btnLinkApo.Visible = false;
        }
        else if (ApoLinker.IsLinked())
        {
            lblApoState.ForeColor = Theme.Ok;
            lblApoState.Text = Loc.T("apo.linked");
            btnLinkApo.Visible = false;
        }
        else
        {
            lblApoState.ForeColor = Theme.Warn;
            lblApoState.Text = Loc.T("apo.notlinked");
            btnLinkApo.Visible = true;
        }
    }

    /// <summary>
    /// 「一键接入」：用管理员身份重跑自己（--link-apo），由它把 Include 行写进
    /// Equalizer APO 的 config.txt，回来后重新检测状态。
    /// </summary>
    async void OnLinkApoClicked(object sender, EventArgs e)
    {
        btnLinkApo.Enabled = false;
        lblApoState.ForeColor = Theme.Gold;
        lblApoState.Text = Loc.T("apo.linking");
        try
        {
            var psi = new ProcessStartInfo(Application.ExecutablePath, "--link-apo")
            {
                UseShellExecute = true,
                Verb = "runas"          // 写 Program Files 需要管理员
            };
            using (var proc = Process.Start(psi))
            {
                if (proc != null) await Task.Run(() => proc.WaitForExit());
            }
        }
        catch
        {
            // 用户取消了 UAC，或提权失败——下面重新检测状态即可
        }
        finally
        {
            btnLinkApo.Enabled = true;
        }

        UpdateApoBanner();
    }

    Panel BuildEqBand(int i)
    {
        var tlp = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 3,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(4, 0, 4, 0)
        };
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var val = new Label
        {
            Text = "", AutoSize = true, MinimumSize = new Size(S(80), 0),
            TextAlign = ContentAlignment.MiddleCenter, Font = BoldFont, ForeColor = Theme.Gold
        };
        var bar = new GoldSlider
        {
            Orientation = Orientation.Vertical, Bipolar = true,
            Minimum = -1200, Maximum = 1200,
            Size = new Size(S(34), S(210)), Tag = i,
            Margin = new Padding(0, 4, 0, 4)
        };
        var freq = new Label
        {
            Text = EffectsParams.EqFreqLabels[i], AutoSize = true, MinimumSize = new Size(S(80), 0),
            TextAlign = ContentAlignment.MiddleCenter
        };
        bar.ValueChanged += OnEqChanged;
        eqBars[i] = bar;
        eqVals[i] = val;

        tlp.Controls.Add(val, 0, 0);
        tlp.Controls.Add(bar, 0, 1);
        tlp.Controls.Add(freq, 0, 2);

        var band = new Panel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        band.Controls.Add(tlp);
        return band;
    }

    /// <summary>三段音调控制里各段的曲线类型（0=低架 1=峰 2=高架），与客户端数据一致。</summary>
    static readonly int[] TcCurves = { 0, 1, 2 };

    /// <summary>各段可选的频点；预设里用到的值都在这里面。</summary>
    static readonly int[][] TcFreqChoices =
    {
        new[] { 80, 100, 125, 160, 200, 250, 315, 400 },
        new[] { 500, 750, 1000, 1500, 2000, 3000, 4000 },
        new[] { 4000, 6000, 8000, 10000, 12000, 16000 },
    };

    static readonly int[] TcDefaultFreq = { 200, 2000, 8000 };

    /// <summary>第 i 段（0/1/2）的一行：段名 + 频率 + 增益。</summary>
    Control BuildTcRow(int i)
    {
        var tlp = new TableLayoutPanel
        {
            ColumnCount = 4, RowCount = 1,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(4, 2, 4, 2)
        };
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(330)));
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var cap = new Label
        {
            Text = Loc.T(i == 0 ? "rvb.tc.low" : i == 1 ? "rvb.tc.mid" : "rvb.tc.high"),
            AutoSize = true, Width = S(72), MinimumSize = new Size(S(72), 0),
            TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 8, 10, 0)
        };

        tcFreq[i] = new GoldDropdown
        {
            Width = S(118), Height = S(38), Font = UIFont,
            Margin = new Padding(0, 4, 12, 0)
        };
        foreach (var f in TcFreqChoices[i])
            tcFreq[i].Items.Add(f >= 1000 ? (f / 1000.0).ToString("0.#") + "k" : f + " Hz");
        tcFreq[i].Tag = i;
        tcFreq[i].SelectedIndexChanged += OnTcFreqChanged;

        tcGain[i] = new GoldSlider
        {
            Minimum = -120, Maximum = 120, Bipolar = true,
            Width = S(330), Height = S(30), Anchor = AnchorStyles.Left | AnchorStyles.Right
        };
        tcGain[i].Tag = i;
        tcGain[i].ValueChanged += OnTcGainChanged;

        tcVal[i] = new Label
        {
            Text = "0.0 dB", AutoSize = true, MinimumSize = new Size(S(90), 0),
            TextAlign = ContentAlignment.MiddleLeft, Font = BoldFont,
            ForeColor = Theme.Gold, Margin = new Padding(12, 0, 0, 0)
        };

        tlp.Controls.Add(cap, 0, 0);
        tlp.Controls.Add(tcFreq[i], 1, 0);
        tlp.Controls.Add(tcGain[i], 2, 0);
        tlp.Controls.Add(tcVal[i], 3, 0);
        return tlp;
    }

    /// <summary>
    /// 保证 p.TcBands 恰好有三段、曲线类型是「低架 / 峰 / 高架」。
    /// 预设里有时段数是空的（老数据），这里补成 0 dB 的三段。
    /// </summary>
    void EnsureTcBands()
    {
        var src = p.TcBands;
        var arr = new EffectsParams.TcBand[3];
        for (int i = 0; i < 3; i++)
        {
            var b = src != null && i < src.Length ? src[i] : null;
            arr[i] = new EffectsParams.TcBand
            {
                Curve = TcCurves[i],
                Freq = b != null && b.Freq > 0 ? b.Freq : TcDefaultFreq[i],
                GainDb = b?.GainDb ?? 0,
                Q = b != null && b.Q > 0 ? b.Q : (i == 0 ? 1.0 : 0.5),
            };
        }
        p.TcBands = arr;
    }

    /// <summary>把 p.TcBands 刷到三段控件上（不触发回写）。</summary>
    void SyncTcToUi()
    {
        EnsureTcBands();
        bool wasLoading = loading;
        loading = true;
        for (int i = 0; i < 3; i++)
        {
            var b = p.TcBands[i];

            int idx = -1;
            for (int k = 0; k < TcFreqChoices[i].Length; k++)
                if (Math.Abs(TcFreqChoices[i][k] - b.Freq) < 0.5) { idx = k; break; }

            if (idx < 0)
            {
                // 预设里出现了列表中没收录的频点：临时插进去，别把它悄悄改掉
                tcFreq[i].Items.Add(b.Freq >= 1000 ? (b.Freq / 1000.0).ToString("0.#") + "k" : b.Freq + " Hz");
                idx = tcFreq[i].Items.Count - 1;
            }
            tcFreq[i].SelectedIndex = idx;

            tcGain[i].Value = (int)Math.Round(Math.Clamp(b.GainDb, -12, 12) * 10);
            tcVal[i].Text = b.GainDb.ToString("0.0") + " dB";
        }
        loading = wasLoading;
    }

    void OnTcFreqChanged(object sender, EventArgs e)
    {
        if (loading) return;
        var c = (GoldDropdown)sender;
        int i = (int)c.Tag;
        if (c.SelectedIndex < 0) return;
        EnsureTcBands();
        p.TcBands[i].Freq = TcFreqChoices[i].Length > c.SelectedIndex
            ? TcFreqChoices[i][c.SelectedIndex]
            : p.TcBands[i].Freq;   // 临时插入的项：保持原值
        ScheduleApply();
    }

    void OnTcGainChanged(object sender, EventArgs e)
    {
        if (loading) return;
        var bar = (GoldSlider)sender;
        int i = (int)bar.Tag;
        EnsureTcBands();
        p.TcBands[i].GainDb = bar.Value / 10.0;
        tcVal[i].Text = p.TcBands[i].GainDb.ToString("0.0") + " dB";
        ScheduleApply();
    }

    Control BuildSliderRow(string title, int min, int max,
                           out GoldSlider bar, out Label lbl, EventHandler onChange, string unit)
    {        var tlp = new TableLayoutPanel
        {
            ColumnCount = 3, RowCount = 1,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(4, 4, 4, 4)
        };
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(420)));
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var cap = new Label { Text = title, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 12, 0) };
        bar = new GoldSlider { Minimum = min, Maximum = max, Bipolar = min < 0 && max > 0, Width = S(420), Height = S(30), Anchor = AnchorStyles.Left | AnchorStyles.Right };
        bar.ValueChanged += onChange;
        lbl = new Label { Text = "", AutoSize = true, MinimumSize = new Size(S(100), 0), TextAlign = ContentAlignment.MiddleLeft, Font = BoldFont, ForeColor = Theme.Gold, Margin = new Padding(12, 0, 0, 0) };

        tlp.Controls.Add(cap, 0, 0);
        tlp.Controls.Add(bar, 1, 0);
        tlp.Controls.Add(lbl, 2, 0);
        return tlp;
    }

    public void ReloadFromDisk()
    {
        p = EffectsParams.Load();
        LoadToUi();
    }

    void LoadToUi()
    {
        loading = true;
        chkGlobal.Checked = p.GlobalEnabled;
        chkEq.Checked = p.EqOn;
        comboEq.SelectedIndex = -1;
        for (int i = 0; i < 10; i++)
        {
            eqBars[i].Value = (int)Math.Round(p.EqGains[i] * 100);
            eqVals[i].Text = p.EqGains[i].ToString("0.00");
        }
        chkSe.Checked = p.SeOn;
        barBass.Value = (int)Math.Round(p.Bass);
        barTreble.Value = (int)Math.Round(p.Treble);
        barDepth.Value = (int)Math.Round(p.SePresence);

        lblBass.Text = p.Bass.ToString("0");
        lblTreble.Text = p.Treble.ToString("0");
        lblDepth.Text = p.SePresence.ToString("0") + " %";

        chkReverb.Checked = p.ReverbOn;
        comboEnv.SelectedIndex = -1;
        barWet.Value = (int)Math.Round(p.ReverbWetDb * 10);
        barDecay.Value = (int)Math.Round(p.ReverbDecaySec * 10);
        lblWet.Text = p.ReverbWetDb.ToString("0.0") + " dB";
        lblDecay.Text = p.ReverbDecaySec.ToString("0.0") + " s";
        SyncTcToUi();
        loading = false;
    }

    void OnEqPresetChanged(object sender, EventArgs e)
    {
        if (loading) return;
        var c = (GoldDropdown)sender;
        if (c.SelectedIndex < 0) return;
        if (c.SelectedIndex >= Presets.Eq.Length) return;
        var g = Presets.Eq[c.SelectedIndex].Gains;
        p.EqGains = (double[])g.Clone();
        for (int i = 0; i < 10; i++)
        {
            eqBars[i].Value = (int)Math.Round(g[i] * 100);
            eqVals[i].Text = g[i].ToString("0.00");
        }
        ScheduleApply();
    }

    void OnEnvPresetChanged(object sender, EventArgs e)
    {
        if (loading) return;
        var c = (GoldDropdown)sender;
        if (c.SelectedIndex < 0) return;
        if (c.SelectedIndex >= Presets.Env.Length) return;
        var ep = Presets.Env[c.SelectedIndex];
        p.ApplyEnvPreset(ep);          // 含三段音调控制 tc（以前漏了这一段）
        barWet.Value = (int)Math.Round(ep.WetDb * 10);
        barDecay.Value = (int)Math.Round(ep.DecaySec * 10);
        lblWet.Text = ep.WetDb.ToString("0.0") + " dB";
        lblDecay.Text = ep.DecaySec.ToString("0.0") + " s";
        SyncTcToUi();
        ScheduleApply();
    }

    void OnEqChanged(object sender, EventArgs e)
    {
        var bar = (GoldSlider)sender;
        int i = (int)bar.Tag;
        p.EqGains[i] = bar.Value / 100.0;
        eqVals[i].Text = p.EqGains[i].ToString("0.00");
        ScheduleApply();
    }
    void OnBassChanged(object sender, EventArgs e) { p.Bass = barBass.Value; lblBass.Text = barBass.Value.ToString("0"); ScheduleApply(); }
    void OnTrebleChanged(object sender, EventArgs e) { p.Treble = barTreble.Value; lblTreble.Text = barTreble.Value.ToString("0"); ScheduleApply(); }
    void OnDepthChanged(object sender, EventArgs e) { p.SePresence = barDepth.Value; lblDepth.Text = barDepth.Value + " %"; ScheduleApply(); }

    void OnWetChanged(object sender, EventArgs e) { p.ReverbWetDb = barWet.Value / 10.0; lblWet.Text = p.ReverbWetDb.ToString("0.0") + " dB"; ScheduleApply(); }
    void OnDecayChanged(object sender, EventArgs e) { p.ReverbDecaySec = barDecay.Value / 10.0; lblDecay.Text = p.ReverbDecaySec.ToString("0.0") + " s"; ScheduleApply(); }

    void CollectFromUi()
    {
        p.EqOn = chkEq.Checked;
        p.SeOn = chkSe.Checked;
        p.ReverbOn = chkReverb.Checked;
    }

    /// <summary>
    /// 「保存当前为预设…」：把面板上这套参数存成自定义预设（写进数据目录的 user_presets.json），
    /// 存完立刻重载，下拉框里就能直接选回来。
    /// </summary>
    void OnSavePresetClicked()
    {
        CollectFromUi();

        string name = Prompt.Show(Loc.T("preset.save.prompt"), Loc.T("preset.save.title"), "");
        if (string.IsNullOrWhiteSpace(name)) return;

        name = name.Trim();
        if (!Presets.SaveUserPreset(name, p, out var err))
        {
            MessageBox.Show(Loc.T("preset.save.failed") + err,
                Loc.T("msg.title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Presets.Reload();
        RefreshPresetCombos();
        UpdatePresetBanner();

        int i = Array.IndexOf(Presets.EqNames, name);
        if (i >= 0) comboEq.SelectedIndex = i;
        int j = Array.IndexOf(Presets.EnvNames, name);
        if (j >= 0) comboEnv.SelectedIndex = j;

        status.Text = Loc.F("preset.saved", name);
    }

    /// <summary>
    /// 任何一处改动都走到这里：抖一下再落盘。
    /// 拖滑块会连发几十次 ValueChanged，攒成一次就够，用户松手 0.35 秒后才真正重载。
    /// </summary>
    void ScheduleApply()
    {
        if (loading) return;
        applyTimer.Stop();
        applyTimer.Start();
    }

    void ApplyNow()
    {
        try
        {
            CollectFromUi();
            p.Save();
            bool live = ApoConfig.Apply(p, IrRenderer.DefaultSampleRate);
            string extra = p.SeOn && p.SePresence != 0
                ? Loc.T("status.se.note")
                : "";
            status.Text = Loc.T("status.applied") + (p.ReverbOn ? Loc.T("status.applied.reverb") : ".") + "  "
                        + Loc.T(live ? "status.applied.live" : "status.need.restart") + extra;
        }
        catch (Exception ex)
        {
            Log.Error("MainForm.ApplyNow", ex);
            status.Text = Loc.T("status.failed") + ex.Message;
        }
    }

    void RestartAudioService()
    {
        try
        {
            var psi = new ProcessStartInfo("powershell",
                "-NoProfile -Command \"Restart-Service Audiosrv -Force; Start-Sleep 1; Get-Service Audiosrv | Select-Object Name,Status\"")
            { UseShellExecute = true, Verb = "runas" };
            Process.Start(psi);
            status.Text = Loc.T("status.restarting");
        }
        catch
        {
            MessageBox.Show(Loc.T("msg.elevation"),
                Loc.T("msg.title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
