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
    TrackBar barBass, barTreble, barDepth, barIntensity;
    Label lblBass, lblTreble, lblDepth, lblIntensity;

    CheckBox chkReverb;
    ComboBox comboEnv;
    TrackBar barWet, barDecay;
    Label lblWet, lblDecay;

    Label status;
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
        Text = "GlobalToneFX 全局音效处理器";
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

        chkGlobal = new CheckBox { Text = "全局音效（取消勾选 = 旁路，用于 A/B 对比）", AutoSize = true, Checked = p.GlobalEnabled, Font = BoldFont, Margin = new Padding(0, 0, 0, 10) };
        chkGlobal.CheckedChanged += (s, e) => { if (!loading) { p.GlobalEnabled = chkGlobal.Checked; ApplyNow(); } };
        root.Controls.Add(chkGlobal);

        // ---------- 均衡器 ----------
        root.Controls.Add(SectionTitle("均衡器（10 段，31Hz ~ 16kHz）"));
        chkEq = new CheckBox { Text = "启用均衡器", AutoSize = true, Checked = p.EqOn, Margin = new Padding(4, 0, 4, 4) };
        root.Controls.Add(chkEq);

        var eqComboRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        eqComboRow.Controls.Add(new Label { Text = "预设：", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        comboEq = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Font = UIFont };
        comboEq.Items.AddRange(Presets.Eq.Length > 0 ? Presets.EqNames : new[] { "（未载入预设）" });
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
        root.Controls.Add(SectionTitle("增强音效"));
        chkSe = new CheckBox { Text = "启用增强音效", AutoSize = true, Checked = p.SeOn, Margin = new Padding(4, 0, 4, 6) };
        root.Controls.Add(chkSe);
        root.Controls.Add(BuildSliderRow("低音", -12, 12, out barBass, out lblBass, OnBassChanged, ""));
        root.Controls.Add(BuildSliderRow("高音", -12, 12, out barTreble, out lblTreble, OnTrebleChanged, ""));
        root.Controls.Add(BuildSliderRow("环绕深度", 0, 100, out barDepth, out lblDepth, OnDepthChanged, "%"));
        root.Controls.Add(BuildSliderRow("环绕强度", 0, 100, out barIntensity, out lblIntensity, OnIntensityChanged, "%"));

        // ---------- 环境音效 ----------
        root.Controls.Add(SectionTitle("环境音效（混响）"));
        chkReverb = new CheckBox { Text = "启用混响", AutoSize = true, Checked = p.ReverbOn, Margin = new Padding(4, 0, 4, 4) };
        root.Controls.Add(chkReverb);

        var envComboRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        envComboRow.Controls.Add(new Label { Text = "预设：", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        comboEnv = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Font = UIFont };
        comboEnv.Items.AddRange(Presets.Env.Length > 0 ? Presets.EnvNames : new[] { "（未载入预设）" });
        comboEnv.Enabled = Presets.Env.Length > 0;
        comboEnv.SelectedIndexChanged += OnEnvPresetChanged;
        envComboRow.Controls.Add(comboEnv);
        root.Controls.Add(envComboRow);

        root.Controls.Add(BuildSliderRow("混响音量", -400, 0, out barWet, out lblWet, OnWetChanged, "dB"));
        root.Controls.Add(BuildSliderRow("混响时长", 5, 100, out barDecay, out lblDecay, OnDecayChanged, "s"));

        // ---------- 按钮 ----------
        var btnRow = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight, WrapContents = true,
            Margin = new Padding(0, 12, 0, 6)
        };
        var btnApply = new Button { Text = "应用到全局", AutoSize = true, Font = BoldFont, BackColor = Color.FromArgb(45, 120, 210), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 10, 0) };
        btnApply.Click += (s, e) => ApplyNow();
        var btnRestart = new Button { Text = "重启音频服务（需管理员）", AutoSize = true, Margin = new Padding(0, 0, 10, 0) };
        btnRestart.Click += (s, e) => RestartAudioService();
        var btnReset = new Button { Text = "恢复默认参数", AutoSize = true };
        btnReset.Click += (s, e) => { p = EffectsParams.Default(); LoadToUi(); ApplyNow(); };
        btnRow.Controls.Add(btnApply);
        btnRow.Controls.Add(btnRestart);
        btnRow.Controls.Add(btnReset);
        root.Controls.Add(btnRow);

        status = new Label
        {
            Text = "提示：选预设或调滑块后点「应用到全局」，再点「重启音频服务」生效。",
            AutoSize = true, MaximumSize = new Size(880, 0), Margin = new Padding(0, 6, 0, 0)
        };
        root.Controls.Add(status);

        root.PerformLayout();
    }

    Label SectionTitle(string t)
        => new Label { Text = t, AutoSize = true, Font = TitleFont, ForeColor = Color.FromArgb(28, 56, 110), Margin = new Padding(0, 6, 0, 2) };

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

    Control BuildSliderRow(string title, int min, int max,
                           out TrackBar bar, out Label lbl, EventHandler onChange, string unit)
    {
        var tlp = new TableLayoutPanel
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
        barIntensity.Value = (int)Math.Round(p.SeStereoizer);
        lblBass.Text = p.Bass.ToString("0");
        lblTreble.Text = p.Treble.ToString("0");
        lblDepth.Text = p.SePresence.ToString("0") + " %";
        lblIntensity.Text = p.SeStereoizer.ToString("0") + " %";
        chkReverb.Checked = p.ReverbOn;
        comboEnv.SelectedIndex = -1;
        barWet.Value = (int)Math.Round(p.ReverbWetDb * 10);
        barDecay.Value = (int)Math.Round(p.ReverbDecaySec * 10);
        lblWet.Text = p.ReverbWetDb.ToString("0.0") + " dB";
        lblDecay.Text = p.ReverbDecaySec.ToString("0.0") + " s";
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
        p.ReverbPredelayMs = ep.PreDelayMs;
        p.ReverbDecaySec = ep.DecaySec;
        p.ReverbHfDamping = ep.HfDamping;
        p.ReverbDensity = ep.Density;
        p.ReverbDiffusion = ep.Diffusion;
        p.ReverbStereoWidth = ep.SWidth;
        p.ReverbWetDb = ep.WetDb;
        p.ReverbErDb = ep.ErDb;
        p.ReverbDryDb = ep.DryDb;
        barWet.Value = (int)Math.Round(ep.WetDb * 10);
        barDecay.Value = (int)Math.Round(ep.DecaySec * 10);
        lblWet.Text = ep.WetDb.ToString("0.0") + " dB";
        lblDecay.Text = ep.DecaySec.ToString("0.0") + " s";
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
    void OnIntensityChanged(object sender, EventArgs e) { p.SeStereoizer = barIntensity.Value; lblIntensity.Text = barIntensity.Value + " %"; }
    void OnWetChanged(object sender, EventArgs e) { p.ReverbWetDb = barWet.Value / 10.0; lblWet.Text = p.ReverbWetDb.ToString("0.0") + " dB"; }
    void OnDecayChanged(object sender, EventArgs e) { p.ReverbDecaySec = barDecay.Value / 10.0; lblDecay.Text = p.ReverbDecaySec.ToString("0.0") + " s"; }

    void CollectFromUi()
    {
        p.EqOn = chkEq.Checked;
        p.SeOn = chkSe.Checked;
        p.ReverbOn = chkReverb.Checked;
    }

    void ApplyNow()
    {
        try
        {
            CollectFromUi();
            p.Save();
            ApoConfig.Apply(p, IrRenderer.DefaultSampleRate);
            string extra = p.SeOn && (p.SePresence != 0 || p.SeStereoizer != 0)
                ? "  注：环绕深度/强度目前仅记录参数，全局端暂未映射（需立体声处理）。"
                : "";
            status.Text = "已写入配置" + (p.ReverbOn ? " 并重建混响 IR。" : "。") + "  再点「重启音频服务」生效。" + extra;
        }
        catch (Exception ex)
        {
            status.Text = "应用失败: " + ex.Message;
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
            status.Text = "已请求重启音频服务，声音会断 1~2 秒后恢复。";
        }
        catch
        {
            MessageBox.Show("已取消提权。请手动重启音频服务：任务管理器 → 服务 → Windows Audio → 重启。",
                "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
