using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace GlobalToneFX;

/// <summary>
/// 从用户自己安装的网易云音乐客户端里提取音效预设。
///
/// 为什么要有这个：预设参数是网易公司的数据，不能随本仓库分发。
/// 所以仓库只带「提取能力」，预设由用户在自己机器上跑一次生成本地文件。
///
/// 两条路径：
///   A. 全自动（CDP）：把客户端用 --remote-debugging-port 拉起，
///      通过 DevTools 协议在页面里派发真实鼠标事件，逐个点预设，
///      每点一次就读 webdata/file/equalizer_data（明文 JSON）并落盘。
///   B. 半自动（文件监听）：用户自己点，程序只监听 equalizer_data 的变化并记录。
///      属于兜底——客户端一改版，A 的 DOM 选择器就可能失效，B 不会。
/// </summary>
public static class PresetExtractor
{
    public static string OutputFile => Path.Combine(AppPaths.DataDir, "presets_extracted.json");
    public static string WatchedFile => Path.Combine(AppPaths.DataDir, "presets_watched.json");
    public static bool Verbose;

    /// <summary>网易云 PC 把当前音效状态写成明文 JSON 在这里。</summary>
    public static string EqualizerDataFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetEase", "CloudMusic", "webdata", "file", "equalizer_data");

    // ---------------- 入口 ----------------

    public static int Run(string[] args)
    {
        bool restore = !args.Any(a => a.Equals("--no-restore", StringComparison.OrdinalIgnoreCase));
        bool relaunch = !args.Any(a => a.Equals("--no-launch", StringComparison.OrdinalIgnoreCase));
        Verbose = args.Any(a => a.Equals("--verbose", StringComparison.OrdinalIgnoreCase));

        Cli.WriteLine("=== 网易云音效预设提取 ===");
        Cli.WriteLine("数据源: " + EqualizerDataFile);
        Cli.WriteLine("输出  : " + OutputFile);
        Cli.WriteLine();

        if (!File.Exists(EqualizerDataFile))
        {
            Cli.WriteLine("找不到 equalizer_data。");
            Cli.WriteLine("请先安装并至少运行一次网易云音乐，然后在「音效」里切换过一个预设。");
            return 1;
        }

        // 1. 确保调试端口
        if (!CdpClient.IsPortOpen())
        {
            if (!relaunch)
            {
                Cli.WriteLine("调试端口 9222 未开启，且指定了 --no-launch。");
                return 1;
            }
            Cli.WriteLine("[1/4] 调试端口未开，正在带 --remote-debugging-port=9222 重启网易云…");
            if (!RelaunchWithDebugPort())
            {
                Cli.WriteLine("重启网易云失败。可以手动执行：");
                Cli.WriteLine("  \"C:\\Program Files\\网易云音乐PC版\\cloudmusic.exe\" --remote-debugging-port=9222");
                return 1;
            }
        }
        else
        {
            Cli.WriteLine("[1/4] 调试端口 9222 已就绪");
        }

        // 2. 连上「音效面板」所在的页面
        //    注意：面板在新开的 subApp.html?route=audioEffect 里，不在 app.html。
        //    而且这个页面只有在面板打开时才存在，所以必须边等边重扫目标列表。
        Cli.WriteLine("[2/4] 等待「音效」面板（subApp.html?route=audioEffect）…");
        CdpClient cdp = null;
        bool told = false;
        var connectDeadline = DateTime.UtcNow.AddSeconds(120);
        while (DateTime.UtcNow < connectDeadline)
        {
            cdp = CdpClient.ConnectForPanel();
            if (cdp != null) break;
            if (!told)
            {
                Cli.WriteLine("      没找到面板页面。请在网易云音乐里打开「音效」面板（点到能看见均衡器滑杆那页），最多等 120 秒…");
                CdpNotice("请打开网易云的「音效」面板，提取脚本正在等待。");
                told = true;
            }
            Thread.Sleep(800);
        }
        if (cdp == null)
        {
            Cli.WriteLine("仍未检测到音效面板页面。请确认面板已经打开后重新运行。");
            return 2;
        }
        Cli.WriteLine("      已连接: " + cdp.TargetUrl);

        try
        {
            int selectCount = ParseInt(cdp.EvalString("document.querySelectorAll('.cmd-select').length"));
            if (selectCount < 2)
            {
                Cli.WriteLine($"页面上只有 {selectCount} 个下拉，预期 2 个（均衡器 / 环境音效）。");
                Cli.WriteLine("请确认当前在「均衡器」标签页。");
                return 2;
            }

            string eqBefore = SelectText(cdp, 0);
            string envBefore = SelectText(cdp, 1);
            Cli.WriteLine($"      当前选择：均衡器={eqBefore}  环境音效={envBefore}");

            var eqItems = ListItems(cdp, 0);
            var envItems = ListItems(cdp, 1);
            Cli.WriteLine($"      均衡器可选 {eqItems.Count} 项，环境音效可选 {envItems.Count} 项");

            var eqResult = new JsonArray();
            var envResult = new JsonArray();

            // 4a. 均衡器（跑两轮：第一轮漏掉的在第二轮补）
            Cli.WriteLine();
            Cli.WriteLine("[4/4] 逐个提取…");
            Cli.WriteLine("-- 均衡器 --");
            string lastSig = StateSignature();
            var eqPending = eqItems.Where(n => n != "无" && n != "自定义").ToList();
            for (int pass = 1; pass <= 2 && eqPending.Count > 0; pass++)
            {
                if (pass == 2) Cli.WriteLine($"   （补漏第 2 轮：{string.Join("、", eqPending)}）");
                var stillMissing = new List<string>();
                foreach (var name in eqPending)
                {
                    if (!SelectByName(cdp, 0, name, lastSig))
                    {
                        stillMissing.Add(name);
                        if (pass == 2) Cli.WriteLine($"   {name,-8} 仍未生效，放弃");
                        continue;
                    }
                    var snap = ReadState();
                    if (snap == null) { stillMissing.Add(name); continue; }
                    lastSig = StateSignature();
                    eqResult.Add(new JsonObject
                    {
                        ["name"] = name,
                        ["eqOn"] = snap.EqOn,
                        ["gains"] = ToArray(snap.Gains),
                        ["bass"] = snap.Bass,
                        ["treble"] = snap.Treble,
                        ["btOn"] = snap.BtOn,
                    });
                    Cli.WriteLine($"   {name,-8} eqs=[{string.Join(", ", snap.Gains.Select(g => g.ToString("0.##")))}] " +
                                  $"bass={snap.Bass:0.##} treble={snap.Treble:0.##}");
                }
                eqPending = stillMissing;
            }

            // 4b. 环境音效（同样两轮）
            Cli.WriteLine("-- 环境音效 --");
            lastSig = StateSignature();
            var envPending = envItems.Where(n => n != "无").ToList();
            for (int pass = 1; pass <= 2 && envPending.Count > 0; pass++)
            {
                if (pass == 2) Cli.WriteLine($"   （补漏第 2 轮：{string.Join("、", envPending)}）");
                var stillMissing = new List<string>();
                foreach (var name in envPending)
                {
                    if (!SelectByName(cdp, 1, name, lastSig))
                    {
                        stillMissing.Add(name);
                        if (pass == 2) Cli.WriteLine($"   {name,-8} 仍未生效，放弃");
                        continue;
                    }
                    var snap = ReadState();
                    if (snap == null) { stillMissing.Add(name); continue; }
                    lastSig = StateSignature();
                    envResult.Add(envToJson(name, snap));
                    Cli.WriteLine($"   {name,-8} dtime={snap.DecaySec:0.##}s pdelay={snap.PredelayMs:0.##}ms " +
                                  $"damp={snap.HfDamping:0.##} diff={snap.Diffusion:0.##} sw={snap.StereoWidth:0.##} " +
                                  $"tc={snap.Tc.Count}段");
                }
                envPending = stillMissing;
            }

            // 5. 还原
            if (restore)
            {
                Cli.WriteLine();
                Cli.WriteLine("还原原始选择…");
                if (!string.IsNullOrEmpty(eqBefore) && eqBefore != "自定义")
                    SelectByName(cdp, 0, eqBefore, StateSignature());
                if (!string.IsNullOrEmpty(envBefore))
                    SelectByName(cdp, 1, envBefore, StateSignature());
                Cli.WriteLine($"   均衡器={SelectText(cdp, 0)}  环境音效={SelectText(cdp, 1)}");
            }

            // 6. 写文件
            var root = new JsonObject
            {
                ["extractedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ["source"] = "网易云音乐 PC 客户端 equalizer_data（用户本机提取）",
                ["sampleRate"] = 48000,
                ["eqFreqs"] = ToArray(EffectsParams.EqFreqs),
                ["eqFreqLabels"] = new JsonArray(EffectsParams.EqFreqLabels.Select(s => (JsonNode)s).ToArray()),
                ["eqPresets"] = eqResult,
                ["envPresets"] = envResult,
            };

            AppPaths.Ensure();
            File.WriteAllText(OutputFile,
                root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));

            Cli.WriteLine();
            Cli.WriteLine($"完成：均衡器 {eqResult.Count} 个，环境音效 {envResult.Count} 个");
            Cli.WriteLine("已写入 " + OutputFile);
            return (eqResult.Count > 0 && envResult.Count > 0) ? 0 : 3;
        }
        finally
        {
            cdp.Dispose();
        }
    }

    // ---------------- 状态快照 ----------------

    sealed class State
    {
        public bool EqOn;
        public double[] Gains = new double[10];
        public bool BtOn;
        public double Bass, Treble;

        public bool RvbOn;
        public double PredelayMs, DecaySec, HfDamping, Density, RShape, Diffusion, StereoWidth, RvbQ;
        public double ErPattern, ErRsize, ErSdelay;
        public double DryDb, ErDb, WetDb;
        public List<EffectsParams.TcBand> Tc = new();

        public bool SeOn;
        public double Presence, Stereoizer, Ambience;
        public bool Sshaper;
    }

    static JsonObject envToJson(string name, State s) => new JsonObject
    {
        ["name"] = name,
        ["rvbOn"] = s.RvbOn,
        ["predelayMs"] = s.PredelayMs,
        ["decaySec"] = s.DecaySec,
        ["hfDamping"] = s.HfDamping,
        ["density"] = s.Density,
        ["rshape"] = s.RShape,
        ["diffusion"] = s.Diffusion,
        ["stereoWidth"] = s.StereoWidth,
        ["q"] = s.RvbQ,
        ["erOn"] = s.ErPattern > 0 || s.ErRsize > 0,
        ["erPattern"] = s.ErPattern,
        ["erRsize"] = s.ErRsize,
        ["erSdelay"] = s.ErSdelay,
        ["dryDb"] = s.DryDb,
        ["erDb"] = s.ErDb,
        ["wetDb"] = s.WetDb,
        ["tc"] = new JsonArray(s.Tc.Select(t => (JsonNode)new JsonObject
        {
            ["curve"] = t.Curve,
            ["freq"] = t.Freq,
            ["gainDb"] = t.GainDb,
            ["q"] = t.Q,
        }).ToArray()),
        ["seOn"] = s.SeOn,
        ["presence"] = s.Presence,
        ["stereoizer"] = s.Stereoizer,
        ["ambience"] = s.Ambience,
    };

    static JsonArray ToArray(IEnumerable<double> v)
        => new JsonArray(v.Select(x => (JsonNode)JsonValue.Create(Math.Round(x, 4))).ToArray());

    static State ReadState()
    {
        string text = null;
        for (int i = 0; i < 20 && text == null; i++)
        {
            try
            {
                using var fs = new FileStream(EqualizerDataFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                text = sr.ReadToEnd();
            }
            catch { Thread.Sleep(50); }
        }
        if (string.IsNullOrWhiteSpace(text)) return null;

        try
        {
            var doc = JsonDocument.Parse(text).RootElement;
            var s = new State();

            if (doc.TryGetProperty("eq", out var eq))
            {
                s.EqOn = GetBool(eq, "on");
                if (eq.TryGetProperty("eqs", out var eqs) && eqs.ValueKind == JsonValueKind.Array)
                {
                    int i = 0;
                    foreach (var v in eqs.EnumerateArray())
                        if (i < s.Gains.Length) s.Gains[i++] = v.GetDouble();
                }
            }
            if (doc.TryGetProperty("bt", out var bt))
            {
                s.BtOn = GetBool(bt, "on");
                s.Bass = GetDouble(bt, "bass");
                s.Treble = GetDouble(bt, "treble");
            }
            if (doc.TryGetProperty("rvb", out var rvb))
            {
                s.RvbOn = GetBool(rvb, "on");
                if (rvb.TryGetProperty("rvb", out var r2))
                {
                    s.PredelayMs = GetDouble(r2, "pdelay");
                    s.DecaySec = GetDouble(r2, "dtime");
                    s.HfDamping = GetDouble(r2, "hfdamping");
                    s.Density = GetDouble(r2, "density");
                    s.RShape = GetDouble(r2, "rshape");
                    s.Diffusion = GetDouble(r2, "diffusion");
                    s.StereoWidth = GetDouble(r2, "swidth");
                    s.RvbQ = GetDouble(r2, "q");
                }
                if (rvb.TryGetProperty("er", out var er))
                {
                    s.ErPattern = GetDouble(er, "pattern");
                    s.ErRsize = GetDouble(er, "rsize");
                    s.ErSdelay = GetDouble(er, "sdelay");
                }
                if (rvb.TryGetProperty("ol", out var ol))
                {
                    s.DryDb = GetDouble(ol, "dry");
                    s.ErDb = GetDouble(ol, "er");
                    s.WetDb = GetDouble(ol, "rvb");
                }
                if (rvb.TryGetProperty("tc", out var tc) && tc.TryGetProperty("f", out var tf) &&
                    tf.ValueKind == JsonValueKind.Array)
                {
                    foreach (var band in tf.EnumerateArray())
                    {
                        s.Tc.Add(new EffectsParams.TcBand
                        {
                            Curve = (int)GetDouble(band, "curve"),
                            Freq = GetDouble(band, "freq"),
                            GainDb = GetDouble(band, "gain"),
                            Q = GetDouble(band, "q"),
                        });
                    }
                }
            }
            if (doc.TryGetProperty("se", out var se))
            {
                s.SeOn = GetBool(se, "on");
                s.Presence = GetDouble(se, "presence");
                s.Stereoizer = GetDouble(se, "stereoizer");
                s.Ambience = GetDouble(se, "ambience");
                s.Sshaper = se.TryGetProperty("sshaper", out var sh) && sh.ValueKind == JsonValueKind.True;
            }
            return s;
        }
        catch { return null; }
    }

    static bool GetBool(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    static double GetDouble(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    // ---------------- CDP 交互 ----------------

    static bool WaitForPanel(CdpClient cdp, int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        bool told = false;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (cdp.EvalString("(!!document.querySelector('.equalizer-select'))") == "true") return true;
            }
            catch { }
            if (!told)
            {
                Cli.WriteLine("      没有检测到音效面板。请现在在网易云里打开「音效」面板（点到能看见均衡器滑杆那页），最多等 " + seconds + " 秒…");
                CdpNotice("请打开网易云的「音效」面板，提取脚本正在等待。");
                told = true;
            }
            Thread.Sleep(1000);
        }
        return false;
    }

    static string SelectText(CdpClient cdp, int index)
    {
        try
        {
            return cdp.EvalString(
                $"(function(){{const s=document.querySelectorAll('.cmd-select')[{index}];" +
                $"return s? (s.innerText||'').trim() : '';}})()") ?? "";
        }
        catch { return ""; }
    }

    /// <summary>把所有已展开的下拉关掉，并等到 portal 清空。</summary>
    static void CloseAllDropdowns(CdpClient cdp)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            string r;
            try
            {
                r = cdp.EvalString(
                    "(function(){const ss=[...document.querySelectorAll('.cmd-select')];" +
                    "let n=0;for(const s of ss){if(s.getAttribute('aria-expanded')==='true'){" +
                    "const t=s.querySelector('.cmd-select-selection')||s;" +
                    "['mousedown','mouseup','click'].forEach(k=>t.dispatchEvent(new MouseEvent(k," +
                    "{bubbles:true,cancelable:true,view:window,button:0})));n++;}}return 'closed:'+n;})()");
            }
            catch { return; }

            if (r == "closed:0") break;

            for (int i = 0; i < 10; i++)
            {
                Thread.Sleep(60);
                try
                {
                    if (ParseInt(cdp.EvalString("((document.querySelector('.cmd-portal')||{children:[]}).children.length).toString()")) == 0)
                        return;
                }
                catch { return; }
            }
        }
    }

    /// <summary>点开第 index 个下拉。纯 JS 派发真实事件，不依赖坐标（面板会被播放栏遮挡）。</summary>
    static bool OpenSelect(CdpClient cdp, int index)
    {
        CloseAllDropdowns(cdp);
        try
        {
            string r = cdp.EvalString(
                $"(function(){{const s=document.querySelectorAll('.cmd-select')[{index}];" +
                $"if(!s) return 'nosel';" +
                $"if(s.getAttribute('aria-expanded')==='true') return 'already';" +
                $"const t=s.querySelector('.cmd-select-selection')||s;" +
                $"['mousedown','mouseup','click'].forEach(k=>t.dispatchEvent(new MouseEvent(k," +
                $"{{bubbles:true,cancelable:true,view:window,button:0}})));" +
                $"return 'ok';}})()");
            if (r == "nosel") return false;

            for (int i = 0; i < 80; i++)
            {
                string expanded = cdp.EvalString(
                    $"(document.querySelectorAll('.cmd-select')[{index}]||{{getAttribute:()=>null}}).getAttribute('aria-expanded')");
                string n = cdp.EvalString("((document.querySelector('.cmd-portal')||{children:[]}).children.length).toString()");
                if (expanded == "true" && ParseInt(n) > 0) return true;
                Thread.Sleep(60);
            }
            if (Verbose) Cli.WriteLine($"      [dbg] OpenSelect({index}) 超时");
            return false;
        }
        catch (Exception ex)
        {
            if (Verbose) Cli.WriteLine("      [dbg] OpenSelect 异常: " + ex.Message);
            return false;
        }
    }

    static List<string> ListItems(CdpClient cdp, int index)
    {
        var list = new List<string>();
        if (!OpenSelect(cdp, index)) return list;
        try
        {
            string json = cdp.EvalString(
                "(function(){const p=document.querySelector('.cmd-portal');if(!p) return '[]';" +
                "return JSON.stringify([...p.querySelectorAll('*')]" +
                ".filter(e=>e.children.length===0&&(e.textContent||'').trim())" +
                ".map(e=>e.textContent.trim()));})()");
            if (!string.IsNullOrEmpty(json))
            {
                var arr = JsonNode.Parse(json) as JsonArray;
                if (arr != null) foreach (var n in arr) list.Add(n.GetValue<string>());
            }
        }
        catch { }
        CloseDropdown(cdp);
        return list;
    }

    static void CloseDropdown(CdpClient cdp)
    {
        try
        {
            cdp.EvalString("(function(){document.body.dispatchEvent(new KeyboardEvent('keydown'," +
                           "{key:'Escape',keyCode:27,bubbles:true}));return 'ok';})()");
        }
        catch { }
        Thread.Sleep(80);
    }

    /// <summary>
    /// 点开第 index 个下拉并选中名为 name 的项。
    ///
    /// 实测两个坑：
    ///  1. 合成事件点选项会「慢一拍」——第一次点 X 不生效，再点一次 X 才会应用 X。
    ///  2. 点完要等几秒参数才落到 equalizer_data（客户端要拉服务端）。
    /// 所以：每项点两次、每次之后等 5 秒，以「下拉显示的文字 == 目标名」判定成功。
    /// </summary>
    static bool SelectByName(CdpClient cdp, int index, string name, string prevSig)
    {
        string safe = name.Replace("\\", "\\\\").Replace("'", "\\'");

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            if (!OpenSelect(cdp, index))
            {
                if (Verbose) Cli.WriteLine($"      [dbg] OpenSelect({index}) 失败（第 {attempt} 次）");
                Thread.Sleep(600);
                continue;
            }

            string r;
            try
            {
                r = cdp.EvalString(
                    "(function(){const p=document.querySelector('.cmd-portal');if(!p) return 'noportal';" +
                    $"const el=[...p.querySelectorAll('*')].filter(e=>e.children.length===0&&e.textContent.trim()==='{safe}')[0];" +
                    "if(!el) return 'noitem';" +
                    "['mousedown','mouseup','click'].forEach(k=>el.dispatchEvent(new MouseEvent(k," +
                    "{bubbles:true,cancelable:true,view:window,button:0})));" +
                    "return 'ok';})()");
            }
            catch (Exception ex)
            {
                if (Verbose) Cli.WriteLine("      [dbg] 点击异常: " + ex.Message);
                Thread.Sleep(600);
                continue;
            }

            if (Verbose) Cli.WriteLine($"      [dbg] index={index} name={name} 第{attempt}次 click={r}");
            if (r == "noitem") return false;
            if (r != "ok") { Thread.Sleep(600); continue; }

            Thread.Sleep(5000);

            string got = SelectText(cdp, index);
            if (Verbose) Cli.WriteLine($"      [dbg] 等 5s 后 标签='{got}'");
            if (got == name) return true;
        }

        if (Verbose) Cli.WriteLine($"      [dbg] name={name} 两次仍未生效");
        return false;
    }

    /// <summary>
    /// equalizer_data 的内容指纹。用来判断「点了预设之后参数到底有没有变」。
    /// 只取会随预设改变的字段，避免文件里无关字段的时间戳造成误判。
    /// </summary>
    static string StateSignature()
    {
        var s = ReadState();
        if (s == null) return "";
        return string.Join(",", s.Gains.Select(g => g.ToString("0.###")))
             + $"|{s.Bass:0.###}|{s.Treble:0.###}|{s.EqOn}"
             + $"|{s.RvbOn}|{s.PredelayMs:0.###}|{s.DecaySec:0.###}|{s.HfDamping:0.###}"
             + $"|{s.Density:0.###}|{s.RShape:0.###}|{s.Diffusion:0.###}|{s.StereoWidth:0.###}"
             + $"|{s.DryDb:0.###}|{s.ErDb:0.###}|{s.WetDb:0.###}"
             + "|" + string.Join(";", s.Tc.Select(t => $"{t.Curve}@{t.Freq}:{t.GainDb}"));
    }

    static int ParseInt(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        if (s.StartsWith("[") || s.StartsWith("{"))
        {
            try
            {
                var n = JsonNode.Parse(s);
                if (n is JsonArray a) return a.Count;
            }
            catch { }
        }
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    // ---------------- 客户端进程控制 ----------------

    static bool RelaunchWithDebugPort()
    {
        string exe = FindClientExe();
        if (exe == null)
        {
            Cli.WriteLine("找不到 cloudmusic.exe。");
            return false;
        }
        Cli.WriteLine("      客户端: " + exe);

        foreach (var p in Process.GetProcessesByName("cloudmusic"))
        {
            try { p.Kill(); p.WaitForExit(3000); } catch { }
        }
        Thread.Sleep(1200);

        try
        {
            Process.Start(new ProcessStartInfo(exe, "--remote-debugging-port=" + CdpClient.DefaultPort)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception e)
        {
            Cli.WriteLine("启动失败: " + e.Message);
            return false;
        }

        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(500);
            if (CdpClient.IsPortOpen()) return true;
        }
        return false;
    }

    static string FindClientExe()
    {
        var candidates = new[]
        {
            @"C:\Program Files\网易云音乐PC版\cloudmusic.exe",
            @"C:\Program Files (x86)\Netease\CloudMusic\cloudmusic.exe",
            @"C:\Program Files\Netease\CloudMusic\cloudmusic.exe",
        };
        foreach (var c in candidates) if (File.Exists(c)) return c;

        // 从正在运行的进程里反查路径
        try
        {
            foreach (var p in Process.GetProcessesByName("cloudmusic"))
            {
                try
                {
                    if (!string.IsNullOrEmpty(p.MainModule?.FileName)) return p.MainModule.FileName;
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    static void CdpNotice(string msg)
    {
        try { Cli.WriteLine("  ! " + msg); } catch { }
    }

    // ---------------- 半自动：文件监听 ----------------

    /// <summary>
    /// 兜底模式：用户自己点预设，程序只监听 equalizer_data 的变化并记录。
    /// 不依赖任何 DOM 结构，客户端改版也不会坏。
    /// </summary>
    public static int Watch(int seconds)
    {
        Cli.WriteLine("=== 半自动预设记录 ===");
        Cli.WriteLine("请在网易云里打开「音效」面板，然后依次点你要记录的预设。");
        Cli.WriteLine($"程序会记录每次变化，{seconds} 秒后停止（Ctrl+C 可提前结束）。");
        Cli.WriteLine("输出: " + WatchedFile);
        Cli.WriteLine();

        if (!File.Exists(EqualizerDataFile)) { Cli.WriteLine("找不到 equalizer_data。"); return 1; }

        var seen = new HashSet<string>();
        var records = new List<JsonObject>();
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        long lastLen = -1;

        while (DateTime.UtcNow < deadline)
        {
            var fi = new FileInfo(EqualizerDataFile);
            if (fi.Exists && fi.Length != lastLen)
            {
                lastLen = fi.Length;
                var snap = ReadState();
                if (snap != null)
                {
                    string key = string.Join(",", snap.Gains.Select(g => g.ToString("0.##"))) +
                                 $"|{snap.DecaySec}|{snap.PredelayMs}|{snap.WetDb}|{snap.EqOn}|{snap.RvbOn}";
                    if (seen.Add(key))
                    {
                        var o = envToJson("(待命名)", snap);
                        o["eqOn"] = snap.EqOn;
                        o["gains"] = ToArray(snap.Gains);
                        o["bass"] = snap.Bass;
                        o["treble"] = snap.Treble;
                        records.Add(o);
                        Cli.WriteLine($"#{records.Count,-3} eq=[{string.Join(",", snap.Gains.Select(g => g.ToString("0.#")))}] " +
                                      $"rvb={snap.RvbOn} dtime={snap.DecaySec:0.##} wet={snap.WetDb:0.##}");
                    }
                }
            }
            Thread.Sleep(200);
        }

        var root = new JsonObject
        {
            ["recordedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ["note"] = "半自动记录：预设名需人工补，按点击顺序排列",
            ["items"] = new JsonArray(records.ToArray()),
        };
        AppPaths.Ensure();
        File.WriteAllText(WatchedFile, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                          new UTF8Encoding(false));
        Cli.WriteLine();
        Cli.WriteLine($"记录 {records.Count} 条，已写入 {WatchedFile}");
        return 0;
    }
}
