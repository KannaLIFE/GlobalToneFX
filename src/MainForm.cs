using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace GlobalToneFX;

/// <summary>控制面板（自适应布局，含完整预设下拉）。</summary>
public class MainForm : Form
{
    EffectsParams p;

    CheckBox chkGlobal;
    CheckBox chkEq;
    ComboBox comboEq;
    TrackBar[] eqBars = new TrackBar[10];
    Label[] eqVals = new Label[10];

    CheckBox chkSe;
    TrackBar barBass, barTreble, barDepth;
    Label lblBass, lblTreble, lblDepth;

    CheckBox chkReverb;
    ComboBox comboEnv;
    TrackBar barWet, barDecay;
    Label lblWet, lblDecay;

    Label status;
    Label lblPresetState;
    Label lblPresetPath;
    Label tcTitle, tcNote;
    readonly ComboBox[] tcFreq = new ComboBox[3];
    readonly TrackBar[] tcGain = new TrackBar[3];
    readonly Label[] tcVal = new Label[3];
    Button btnExtract;
    Label lblApoState;
    Button btnLinkApo;
    bool loading;

    static readonly Font UIFont = new Font("Microsoft YaHei UI", 11F);
    static readonly Font BoldFont = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
    static readonly Font TitleFont = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);

    public MainForm()
    {
        p = EffectsParams.Load();
        AutoScaleMode = AutoScaleMode.None;
        BuildUi();
        LoadToUi();
    }

    void BuildUi()
    {
        Text = Loc.T("app.title");
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1040, 900);
        MinimumSize = new Size(760, 620);
        AutoScroll = true;
        Font = UIFont;
        BackColor = Color.FromArgb(248, 249, 251);

        var root = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(14),
            Margin = new Padding(0)
        };
        Controls.Add(root);

        chkGlobal = new CheckBox { Text = Loc.T("main.global"), AutoSize = true, Checked = p.GlobalEnabled, Font = BoldFont, Margin = new Padding(0, 0, 0, 10) };
        chkGlobal.CheckedChanged += (s, e) => { if (!loading) { p.GlobalEnabled = chkGlobal.Checked; ApplyNow(); } };
        root.Controls.Add(chkGlobal);

        // ---------- 预设横幅（首次使用要提取一次） ----------
        root.Controls.Add(BuildPresetBanner());

        // ---------- Equalizer APO 接入状态 ----------
        root.Controls.Add(BuildApoBanner());

        // ---------- 均衡器 ----------
        root.Controls.Add(SectionTitle(Loc.T("section.eq")));
        chkEq = new CheckBox { Text = Loc.T("eq.enable"), AutoSize = true, Checked = p.EqOn, Margin = new Padding(4, 0, 4, 4) };
        root.Controls.Add(chkEq);

        var eqComboRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        eqComboRow.Controls.Add(new Label { Text = Loc.T("preset.label"), AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        comboEq = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Font = UIFont };
        comboEq.Items.AddRange(Presets.Eq.Length > 0 ? Presets.EqNames : new[] { Loc.T("preset.none") });
        comboEq.Enabled = Presets.Eq.Length > 0;
        comboEq.SelectedIndexChanged += OnEqPresetChanged;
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
        chkSe = new CheckBox { Text = Loc.T("se.enable"), AutoSize = true, Checked = p.SeOn, Margin = new Padding(4, 0, 4, 6) };
        root.Controls.Add(chkSe);
        root.Controls.Add(BuildSliderRow(Loc.T("se.bass"), -12, 12, out barBass, out lblBass, OnBassChanged, ""));
        root.Controls.Add(BuildSliderRow(Loc.T("se.treble"), -12, 12, out barTreble, out lblTreble, OnTrebleChanged, ""));
        root.Controls.Add(BuildSliderRow(Loc.T("se.presence"), 0, 100, out barDepth, out lblDepth, OnDepthChanged, "%"));
        // 环绕强度（stereoizer）需要 M/S 矩阵处理，Equalizer APO 配置语言做不到，故不提供该项。

        // ---------- 环境音效 ----------
        root.Controls.Add(SectionTitle(Loc.T("section.rvb")));
        chkReverb = new CheckBox { Text = Loc.T("rvb.enable"), AutoSize = true, Checked = p.ReverbOn, Margin = new Padding(4, 0, 4, 4) };
        root.Controls.Add(chkReverb);

        var envComboRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        envComboRow.Controls.Add(new Label { Text = Loc.T("preset.label"), AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        comboEnv = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Font = UIFont };
        comboEnv.Items.AddRange(Presets.Env.Length > 0 ? Presets.EnvNames : new[] { Loc.T("preset.none") });
        comboEnv.Enabled = Presets.Env.Length > 0;
        comboEnv.SelectedIndexChanged += OnEnvPresetChanged;
        envComboRow.Controls.Add(comboEnv);
        root.Controls.Add(envComboRow);

        root.Controls.Add(BuildSliderRow(Loc.T("rvb.wet"), -400, 0, out barWet, out lblWet, OnWetChanged, "dB"));
        root.Controls.Add(BuildSliderRow(Loc.T("rvb.decay"), 5, 100, out barDecay, out lblDecay, OnDecayChanged, "s"));

        // ---------- 混响音调控制（rvb.tc 三段） ----------
        tcTitle = SectionTitle(Loc.T("section.rvb.tc"));
        tcNote = new Label
        {
            Text = Loc.T("rvb.tc.note"), AutoSize = true, MaximumSize = new Size(900, 0),
            ForeColor = Color.FromArgb(120, 124, 132), Margin = new Padding(4, 0, 4, 4)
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
        var btnApply = new Button { Text = Loc.T("btn.apply"), AutoSize = true, Font = BoldFont, BackColor = Color.FromArgb(45, 120, 210), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 10, 0) };
        btnApply.Click += (s, e) => ApplyNow();
        var btnRestart = new Button { Text = Loc.T("btn.restart"), AutoSize = true, Margin = new Padding(0, 0, 10, 0) };
        btnRestart.Click += (s, e) => RestartAudioService();
        var btnReset = new Button { Text = Loc.T("btn.reset"), AutoSize = true, Margin = new Padding(0, 0, 10, 0) };
        btnReset.Click += (s, e) => { p = EffectsParams.Default(); LoadToUi(); ApplyNow(); };
        var btnSavePreset = new Button { Text = Loc.T("preset.save.button"), AutoSize = true };
        btnSavePreset.Click += (s, e) => OnSavePresetClicked();
        btnRow.Controls.Add(btnApply);
        btnRow.Controls.Add(btnRestart);
        btnRow.Controls.Add(btnReset);
        btnRow.Controls.Add(btnSavePreset);
        root.Controls.Add(btnRow);

        status = new Label
        {
            Text = Loc.T("hint.text"),
            AutoSize = true, MaximumSize = new Size(880, 0), Margin = new Padding(0, 6, 0, 0)
        };
        root.Controls.Add(status);

        root.PerformLayout();
    }

    Label SectionTitle(string t)
        => new Label { Text = t, AutoSize = true, Font = TitleFont, ForeColor = Color.FromArgb(28, 56, 110), Margin = new Padding(0, 6, 0, 2) };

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
        btnExtract = new Button { Text = Loc.T("preset.extract"), AutoSize = true, Margin = new Padding(0, 0, 12, 0) };
        btnExtract.Click += OnExtractClicked;
        lblPresetPath = new Label
        {
            Text = Presets.FilePath, AutoSize = true,
            ForeColor = Color.FromArgb(120, 124, 132),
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
            lblPresetState.ForeColor = Color.FromArgb(30, 110, 60);
            lblPresetState.Text = Loc.F("preset.ok", Presets.Eq.Length, Presets.Env.Length);
            if (lblPresetPath != null)
                lblPresetPath.Text = Presets.IsBuiltIn ? Loc.T("preset.builtin") : Presets.Source;
        }
        else
        {
            lblPresetState.ForeColor = Color.FromArgb(165, 55, 45);
            lblPresetState.Text = Loc.T("preset.failed") +
                (string.IsNullOrEmpty(Presets.LastError) ? Loc.T("preset.none") : Presets.LastError);
            if (lblPresetPath != null) lblPresetPath.Text = "";
        }
    }

    void RefreshPresetCombos()
    {
        loading = true;
        comboEq.Items.Clear();
        comboEq.Items.AddRange(Presets.Eq.Length > 0 ? Presets.EqNames : new[] { Loc.T("preset.none") });
        comboEq.Enabled = Presets.Eq.Length > 0;
        comboEnv.Items.Clear();
        comboEnv.Items.AddRange(Presets.Env.Length > 0 ? Presets.EnvNames : new[] { Loc.T("preset.none") });
        comboEnv.Enabled = Presets.Env.Length > 0;
        loading = false;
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
        lblPresetState.ForeColor = Color.FromArgb(28, 56, 110);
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
            lblPresetState.ForeColor = Color.FromArgb(165, 55, 45);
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
        btnLinkApo = new Button { Text = Loc.T("apo.link.button"), AutoSize = true, Margin = new Padding(0, 0, 0, 0) };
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
            lblApoState.ForeColor = Color.FromArgb(165, 55, 45);
            lblApoState.Text = Loc.T("apo.missing");
            btnLinkApo.Visible = false;
        }
        else if (ApoLinker.IsLinked())
        {
            lblApoState.ForeColor = Color.FromArgb(30, 110, 60);
            lblApoState.Text = Loc.T("apo.linked");
            btnLinkApo.Visible = false;
        }
        else
        {
            lblApoState.ForeColor = Color.FromArgb(170, 100, 15);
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
        lblApoState.ForeColor = Color.FromArgb(28, 56, 110);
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
            Text = "", AutoSize = true, MinimumSize = new Size(80, 0),
            TextAlign = ContentAlignment.MiddleCenter, Font = BoldFont, ForeColor = Color.FromArgb(28, 56, 110)
        };
        var bar = new TrackBar
        {
            Orientation = Orientation.Vertical, Minimum = -1200, Maximum = 1200,
            TickStyle = TickStyle.None, Size = new Size(38, 250), Tag = i,
            Margin = new Padding(0, 4, 0, 4)
        };
        var freq = new Label
        {
            Text = EffectsParams.EqFreqLabels[i], AutoSize = true, MinimumSize = new Size(80, 0),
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
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330));
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var cap = new Label
        {
            Text = Loc.T(i == 0 ? "rvb.tc.low" : i == 1 ? "rvb.tc.mid" : "rvb.tc.high"),
            AutoSize = true, Width = 72, MinimumSize = new Size(72, 0),
            TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 8, 10, 0)
        };

        tcFreq[i] = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 96, Font = UIFont,
            Margin = new Padding(0, 6, 12, 0)
        };
        foreach (var f in TcFreqChoices[i])
            tcFreq[i].Items.Add(f >= 1000 ? (f / 1000.0).ToString("0.#") + "k" : f + " Hz");
        tcFreq[i].Tag = i;
        tcFreq[i].SelectedIndexChanged += OnTcFreqChanged;

        tcGain[i] = new TrackBar
        {
            Minimum = -120, Maximum = 120, TickStyle = TickStyle.None,
            Width = 330, Height = 34, Anchor = AnchorStyles.Left | AnchorStyles.Right
        };
        tcGain[i].Tag = i;
        tcGain[i].ValueChanged += OnTcGainChanged;

        tcVal[i] = new Label
        {
            Text = "0.0 dB", AutoSize = true, MinimumSize = new Size(90, 0),
            TextAlign = ContentAlignment.MiddleLeft, Font = BoldFont,
            ForeColor = Color.FromArgb(28, 56, 110), Margin = new Padding(12, 0, 0, 0)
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
        var c = (ComboBox)sender;
        int i = (int)c.Tag;
        if (c.SelectedIndex < 0) return;
        EnsureTcBands();
        p.TcBands[i].Freq = TcFreqChoices[i].Length > c.SelectedIndex
            ? TcFreqChoices[i][c.SelectedIndex]
            : p.TcBands[i].Freq;   // 临时插入的项：保持原值
    }

    void OnTcGainChanged(object sender, EventArgs e)
    {
        if (loading) return;
        var bar = (TrackBar)sender;
        int i = (int)bar.Tag;
        EnsureTcBands();
        p.TcBands[i].GainDb = bar.Value / 10.0;
        tcVal[i].Text = p.TcBands[i].GainDb.ToString("0.0") + " dB";
    }

    Control BuildSliderRow(string title, int min, int max,
                           out TrackBar bar, out Label lbl, EventHandler onChange, string unit)
    {        var tlp = new TableLayoutPanel
        {
            ColumnCount = 3, RowCount = 1,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(4, 4, 4, 4)
        };
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 420));
        tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var cap = new Label { Text = title, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 12, 0) };
        bar = new TrackBar { Minimum = min, Maximum = max, TickStyle = TickStyle.None, Width = 420, Height = 40, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        bar.ValueChanged += onChange;
        lbl = new Label { Text = "", AutoSize = true, MinimumSize = new Size(100, 0), TextAlign = ContentAlignment.MiddleLeft, Font = BoldFont, ForeColor = Color.FromArgb(28, 56, 110), Margin = new Padding(12, 0, 0, 0) };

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
        var c = (ComboBox)sender;
        if (c.SelectedIndex < 0) return;
        if (c.SelectedIndex >= Presets.Eq.Length) return;
        var g = Presets.Eq[c.SelectedIndex].Gains;
        p.EqGains = (double[])g.Clone();
        for (int i = 0; i < 10; i++)
        {
            eqBars[i].Value = (int)Math.Round(g[i] * 100);
            eqVals[i].Text = g[i].ToString("0.00");
        }
    }

    void OnEnvPresetChanged(object sender, EventArgs e)
    {
        if (loading) return;
        var c = (ComboBox)sender;
        if (c.SelectedIndex < 0) return;
        if (c.SelectedIndex >= Presets.Env.Length) return;
        var ep = Presets.Env[c.SelectedIndex];
        p.ApplyEnvPreset(ep);          // 含三段音调控制 tc（以前漏了这一段）
        barWet.Value = (int)Math.Round(ep.WetDb * 10);
        barDecay.Value = (int)Math.Round(ep.DecaySec * 10);
        lblWet.Text = ep.WetDb.ToString("0.0") + " dB";
        lblDecay.Text = ep.DecaySec.ToString("0.0") + " s";
        SyncTcToUi();
    }

    void OnEqChanged(object sender, EventArgs e)
    {
        var bar = (TrackBar)sender;
        int i = (int)bar.Tag;
        p.EqGains[i] = bar.Value / 100.0;
        eqVals[i].Text = p.EqGains[i].ToString("0.00");
    }
    void OnBassChanged(object sender, EventArgs e) { p.Bass = barBass.Value; lblBass.Text = barBass.Value.ToString("0"); }
    void OnTrebleChanged(object sender, EventArgs e) { p.Treble = barTreble.Value; lblTreble.Text = barTreble.Value.ToString("0"); }
    void OnDepthChanged(object sender, EventArgs e) { p.SePresence = barDepth.Value; lblDepth.Text = barDepth.Value + " %"; }

    void OnWetChanged(object sender, EventArgs e) { p.ReverbWetDb = barWet.Value / 10.0; lblWet.Text = p.ReverbWetDb.ToString("0.0") + " dB"; }
    void OnDecayChanged(object sender, EventArgs e) { p.ReverbDecaySec = barDecay.Value / 10.0; lblDecay.Text = p.ReverbDecaySec.ToString("0.0") + " s"; }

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
