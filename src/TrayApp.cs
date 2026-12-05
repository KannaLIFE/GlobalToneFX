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
        form.FormClosing += (s, e) =>
        {
            if (!exiting) { e.Cancel = true; form.Hide(); }
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("打开控制面板", null, (s, e) => ShowForm());
        menu.Items.Add(new ToolStripSeparator());

        var auto = new ToolStripMenuItem("开机自启") { Checked = Autostart.Enabled, CheckOnClick = true };
        auto.Click += (s, e) => { Autostart.Set(auto.Checked); auto.Checked = Autostart.Enabled; };
        menu.Items.Add(auto);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (s, e) => Exit());

        tray = new NotifyIcon
        {
            Icon = CreateIcon(),
            Text = "GlobalToneFX 全局音效处理器",
            Visible = true,
            ContextMenuStrip = menu
        };
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowForm(); };

        Application.ApplicationExit += (s, e) => { tray.Visible = false; tray.Dispose(); };

        // 启动时应用一次已保存参数（生成配置与 IR）
        try { ApoConfig.Apply(EffectsParams.Load(), IrRenderer.DefaultSampleRate); } catch { }

        Application.Run();
    }

    public static void ShowForm()
    {
        form.ReloadFromDisk();
        form.Show();
        form.WindowState = FormWindowState.Normal;
        form.Activate();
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
