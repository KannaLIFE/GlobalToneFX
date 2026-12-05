using System;
using System.IO;
using System.Windows.Forms;

namespace GlobalToneFX;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // 语言：--lang 优先，其次本地设置文件，最后跟随系统
        string forcedLang = null;
        var rest = new System.Collections.Generic.List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--lang", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                forcedLang = args[++i];
                continue;
            }
            rest.Add(args[i]);
        }
        Loc.Init(forcedLang);
        args = rest.ToArray();

        // 预设：优先用本地提取文件，没有就用内置的
        Presets.Reload();

        // 提权写入 Equalizer APO 的 config.txt。这条路径不挂控制台，也不走通用分发，
        // 失败信息通过退出码回传给调用方（GUI 会重新读文件确认结果）。
        if (args.Length > 0 && args[0].Equals("--link-apo", StringComparison.OrdinalIgnoreCase))
            return ApoLinker.Link();

        if (args.Length > 0)
        {
            int rc = Dispatch(args);
            Cli.Flush();
            return rc;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // 单实例：已经有托盘实例在跑就不再起第二个（两个进程会同时写同一份配置和 IR），
        // 改成通知那个实例把面板亮出来，自己退出。
        if (!SingleInstance.TryAcquire()) return 0;

        TrayApp.Run();
        return 0;
    }

    /// <summary>--list-presets：显示当前预设的来源与内容。</summary>
    static int ListPresets()
    {
        bool localExists = System.IO.File.Exists(Presets.FilePath);
        Cli.WriteLine("本地预设文件: " + Presets.FilePath + (localExists ? "（存在）" : "（不存在）"));
        if (!Presets.Loaded)
        {
            Cli.WriteLine("状态: 未载入");
            Cli.WriteLine("原因: " + (string.IsNullOrEmpty(Presets.LastError) ? "没有可用条目" : Presets.LastError));
            Cli.WriteLine("请重新安装程序，或运行 --extract-presets 生成预设。");
            return 1;
        }
        Cli.WriteLine($"状态: 已载入  均衡器 {Presets.Eq.Length} 个 / 环境音效 {Presets.Env.Length} 个");
        Cli.WriteLine("来源: " + Presets.Source);
        Cli.WriteLine("-- 均衡器 --");
        foreach (var e in Presets.Eq)
            Cli.WriteLine($"   {e.Name,-10} [{string.Join(", ", e.Gains.Select(g => g.ToString("0.##")))}]");
        Cli.WriteLine("-- 环境音效 --");
        foreach (var e in Presets.Env)
            Cli.WriteLine($"   {e.Name,-10} dtime={e.DecaySec:0.##}s  pdelay={e.PreDelayMs:0.##}ms  tc={e.Tc.Length}段");
        return 0;
    }

    static int CdpProbe(string js)
    {
        try
        {
            Cli.WriteLine("端口: " + (CdpClient.IsPortOpen() ? "开" : "关"));
            Cli.WriteLine("--- 目标列表 ---");
            try
            {
                foreach (var t in CdpClient.ListTargets())
                {
                    if (t is System.Text.Json.Nodes.JsonObject o)
                        Cli.WriteLine("  " + (o["url"]?.GetValue<string>() ?? "?"));
                }
            }
            catch (Exception e) { Cli.WriteLine("  列举失败: " + e.Message); }

            var cdp = CdpClient.ConnectForPanel();
            if (cdp == null)
            {
                Cli.WriteLine("面板页面未找到，退回主页面…");
                cdp = CdpClient.Connect();
            }
            if (cdp == null) { Cli.WriteLine("连接失败：找不到 orpheus 目标"); return 1; }
            using (cdp)
            {
                Cli.WriteLine("目标: " + cdp.TargetUrl);
                var n = cdp.Eval(js);
                Cli.WriteLine("结果类型: " + (n == null ? "null" : n.GetType().Name));
                Cli.WriteLine("结果: " + (n == null ? "(null)" : n.ToJsonString()));
                Cli.WriteLine("字符串形式: " + cdp.EvalString(js));
            }
            return 0;
        }
        catch (Exception e)
        {
            Cli.WriteLine("异常: " + e.GetType().Name + ": " + e.Message);
            if (e.InnerException != null) Cli.WriteLine("内部: " + e.InnerException.Message);
            return 1;
        }
    }

    static int Dispatch(string[] args)
    {
        ConsoleHelper.Attach();
        switch (args[0].ToLowerInvariant())
        {
            case "--selftest":
                return SelfTest.Run();
            case "--render-ir":
                return RenderIrCli.Run(args.Length > 1 ? args[1] : null);
            case "--write-config":
                return WriteConfigCli.Run();
            case "--enable-autostart":
                Autostart.Set(true);
                Cli.WriteLine("enabled=" + Autostart.Enabled);
                return 0;
            case "--disable-autostart":
                Autostart.Set(false);
                Cli.WriteLine("enabled=" + Autostart.Enabled);
                return 0;
            case "--path":
                Cli.WriteLine(AppPaths.DataDir);
                return 0;
            case "--dump-ncae":
                return DumpNcaeCli.Run(args.Length > 1 ? args[1] : null);
            case "--measure-reverb":
                return ReverbMeasure.Run(args);
            case "--extract-presets":
                return PresetExtractor.Run(args);
            case "--watch-presets":
                return PresetExtractor.Watch(args.Length > 1 && int.TryParse(args[1], out var secs) ? secs : 300);
            case "--cdp-probe":
                return CdpProbe(args.Length > 1 ? args[1] : "document.title");
            case "--list-presets":
                return ListPresets();
            case "--apo-status":
                Cli.WriteLine("equalizerapo 已安装: " + ApoLinker.Installed);
                Cli.WriteLine("配置文件: " + ApoLinker.ApoConfigFile);
                Cli.WriteLine("已接入: " + ApoLinker.IsLinked());
                return 0;
            default:
                Cli.WriteLine("用法: --selftest | --render-ir [out.wav] | --write-config | --list-presets | --apo-status | " +
                              "--enable-autostart | --disable-autostart | --path | " +
                              "--dump-ncae [file-or-dir] | --measure-reverb [dtime] [hfdamping] | " +
                              "--extract-presets [--no-restore] [--no-launch] | --watch-presets [秒]");
                Cli.WriteLine("      --link-apo（需要管理员，由界面自动调用）");
                return 1;
        }
    }
}

static class RenderIrCli
{
    public static int Run(string outPath)
    {
        try
        {
            var p = EffectsParams.Load();
            int fs = IrRenderer.DefaultSampleRate;
            int len = IrRenderer.IrLength(fs, p);
            var L = new float[len];
            var R = new float[len];
            IrRenderer.Render(L, R, fs, p);
            outPath = outPath ?? AppPaths.ReverbIrFile;
            WavWriter.WriteStereoFloat(outPath, L, R, fs);
            Cli.WriteLine("IR 已写出: " + outPath);
            Cli.WriteLine($"长度 {len} 采样 ({len / (double)fs:0.00}s), 采样率 {fs}, 立体声 32bit float");
            Cli.WriteLine($"干声 L[0]={L[0]:0.0000}");
            return 0;
        }
        catch (Exception e)
        {
            Cli.WriteLine("渲染失败: " + e.Message);
            return 1;
        }
    }
}

/// <summary>
/// --dump-ncae [文件或目录]
/// 不传参则扫描网易云客户端的 audioeffect 缓存目录。
/// JSON 型输出 .json，WAV 型输出 .wav，全部落到数据目录的 ncae_dump 子目录。
/// </summary>
static class DumpNcaeCli
{
    public static string DefaultCacheDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     "NetEase", "CloudMusic", "audioeffect");

    public static int Run(string target)
    {
        try
        {
            string dir;
            var files = new System.Collections.Generic.List<string>();

            if (string.IsNullOrWhiteSpace(target))
            {
                dir = DefaultCacheDir;
                if (!Directory.Exists(dir))
                {
                    Cli.WriteLine("找不到网易云音效缓存目录: " + dir);
                    Cli.WriteLine("请先运行网易云音乐并启用过「智能音效」，或用 --dump-ncae <文件> 指定文件。");
                    return 1;
                }
                files.AddRange(Directory.GetFiles(dir, "*" + Ncae.Extension, SearchOption.AllDirectories));
            }
            else if (Directory.Exists(target))
            {
                dir = target;
                files.AddRange(Directory.GetFiles(dir, "*" + Ncae.Extension, SearchOption.AllDirectories));
            }
            else if (File.Exists(target))
            {
                dir = Path.GetDirectoryName(Path.GetFullPath(target));
                files.Add(target);
            }
            else
            {
                Cli.WriteLine("路径不存在: " + target);
                return 1;
            }

            if (files.Count == 0)
            {
                Cli.WriteLine("没找到 .ncae 文件: " + dir);
                return 1;
            }

            string outDir = Path.Combine(AppPaths.DataDir, "ncae_dump");
            Directory.CreateDirectory(outDir);

            int ok = 0, fail = 0;
            foreach (var f in files)
            {
                string stem = Path.GetFileNameWithoutExtension(f);
                try
                {
                    var r = Ncae.DecodeFile(f);
                    Cli.WriteLine($"[OK] {Path.GetFileName(f)}  ({new FileInfo(f).Length} B)");
                    Cli.WriteLine("     " + Ncae.Describe(r));

                    string outPath = Path.Combine(outDir, stem + (r.Kind == "wav" ? ".wav" : ".json"));
                    File.WriteAllBytes(outPath, r.Payload);
                    Cli.WriteLine("     -> " + outPath);
                    ok++;
                }
                catch (Exception ex)
                {
                    Cli.WriteLine($"[FAIL] {Path.GetFileName(f)}  {ex.Message}");
                    fail++;
                }
            }

            Cli.WriteLine();
            Cli.WriteLine($"完成：成功 {ok} 个，失败 {fail} 个。输出目录 {outDir}");
            return fail == 0 ? 0 : 2;
        }
        catch (Exception e)
        {
            Cli.WriteLine("解码失败: " + e.Message);
            return 1;
        }
    }
}

static class WriteConfigCli
{
    public static int Run()
    {
        try
        {
            var p = EffectsParams.Load();
            ApoConfig.Apply(p, IrRenderer.DefaultSampleRate);
            Cli.WriteLine("配置已写出:");
            Cli.WriteLine("  " + AppPaths.LiveConfigFile);
            Cli.WriteLine("  " + AppPaths.ReverbIrFile);
            Cli.WriteLine("---- live config ----");
            Cli.WriteLine(File.ReadAllText(AppPaths.LiveConfigFile));
            return 0;
        }
        catch (Exception e)
        {
            Cli.WriteLine("写出失败: " + e.Message);
            return 1;
        }
    }
}
