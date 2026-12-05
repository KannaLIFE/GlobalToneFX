using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GlobalToneFX;

/// <summary>系统托盘宿主：开机自启驻留、右键菜单退出、左键展开控制面板。</summary>
public static class TrayApp
{
    static NotifyIcon tray;
    static MainForm form;
    static bool exiting = false;

    public static void Run()
    {
        form = new MainForm();
        // 面板默认是隐藏的，句柄不会被自动创建；提前建好，
        // 这样第二个实例发来「显示面板」的信号时才能跨线程 BeginInvoke。
        _ = form.Handle;
        form.FormClosing += (s, e) =>
        {
            if (!exiting) { e.Cancel = true; form.Hide(); }
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add(Loc.T("tray.open"), null, (s, e) => ShowForm());
        menu.Items.Add(new ToolStripSeparator());

        var auto = new ToolStripMenuItem(Loc.T("tray.autostart")) { Checked = Autostart.Enabled, CheckOnClick = true };
        auto.Click += (s, e) => { Autostart.Set(auto.Checked); auto.Checked = Autostart.Enabled; };
        menu.Items.Add(auto);

        // 语言切换（重启后生效更彻底，这里就地刷新托盘文字）
        var langMenu = new ToolStripMenuItem(Loc.T("tray.language"));
        var zhItem = new ToolStripMenuItem("中文") { Checked = !Loc.IsEnglish };
        var enItem = new ToolStripMenuItem("English") { Checked = Loc.IsEnglish };
        zhItem.Click += (s, e) => { Loc.Set("zh"); SetTrayText(); zhItem.Checked = true; enItem.Checked = false; };
        enItem.Click += (s, e) => { Loc.Set("en"); SetTrayText(); zhItem.Checked = false; enItem.Checked = true; };
        langMenu.DropDownItems.Add(zhItem);
        langMenu.DropDownItems.Add(enItem);
        menu.Items.Add(langMenu);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("tray.exit"), null, (s, e) => Exit());

        tray = new NotifyIcon
        {
            Icon = CreateIcon(),
            Text = Loc.T("app.title"),
            Visible = true,
            ContextMenuStrip = menu
        };
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowForm(); };

        Application.ApplicationExit += (s, e) => { tray.Visible = false; tray.Dispose(); };

        // 单实例：第二个实例启动时由它发信号，这里负责把面板亮出来
        SingleInstance.StartListening(ShowFormThreadSafe);

        // 启动时应用一次已保存参数（生成配置与 IR）
        bool firstRun = !System.IO.File.Exists(AppPaths.ParamsFile);
        try { ApoConfig.Apply(EffectsParams.Load(), IrRenderer.DefaultSampleRate); } catch { }

        // 第一次启动（还没有任何保存过的参数）直接把面板亮出来——否则用户只看到托盘图标，
        // 不知道程序到底跑没跑起来。
        if (firstRun || !Presets.Loaded) ShowForm();

        Application.Run();
    }

    /// <summary>切换语言后刷新托盘与窗口标题。</summary>
    static void SetTrayText()
    {
        try { if (tray != null) tray.Text = Loc.T("app.title"); } catch { }
        try { if (form != null) form.Text = Loc.T("app.title"); } catch { }
    }

    public static void ShowForm()
    {
        form.ReloadFromDisk();
        form.Show();
        form.WindowState = FormWindowState.Normal;
        form.Activate();
    }

    /// <summary>供单实例信号调用：可能来自后台线程，这里切回 UI 线程。</summary>
    public static void ShowFormThreadSafe()
    {
        try
        {
            if (form == null) return;
            if (form.InvokeRequired) form.BeginInvoke(new Action(ShowForm));
            else ShowForm();
        }
        catch { }
    }

    public static void Exit()
    {
        exiting = true;
        tray.Visible = false;
        Application.Exit();
    }

    static Icon CreateIcon()
    {
        var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var bg = new SolidBrush(Color.FromArgb(240, 42, 68, 118)))
                g.FillEllipse(bg, 1, 1, 30, 30);
            int[] h = { 8, 16, 11, 20, 14, 22, 12, 17, 9, 6 };
            using (var bar = new SolidBrush(Color.White))
                for (int i = 0; i < h.Length; i++)
                    g.FillRectangle(bar, 6 + i * 2, 30 - h[i], 2, h[i]);
        }
        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }
}
