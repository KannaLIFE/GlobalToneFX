using System;

namespace GlobalToneFX;

/// <summary>DSP 自检：验证均衡器增益与混响 IR 渲染。</summary>
public static class SelfTest
{
    public static int Run()
    {
        ConsoleHelper.Attach();
        double fs = 48000;
        int fails = 0;

        double[] freqs = EffectsParams.EqFreqs;
        double[] gains = EffectsParams.Default().EqGains;

        Cli.WriteLine("=== 单段 biquad 中心频点增益校验 ===");
        for (int k = 0; k < freqs.Length; k++)
        {
            var b = Biquad.Peaking(fs, freqs[k], 1.4, gains[k]);
            double m = Measure(x => b.Process(x), fs, freqs[k]);
            double err = Math.Abs(m - gains[k]);
            bool ok = err < 0.1;
            if (!ok) fails++;
            Cli.WriteLine($"  {freqs[k],5} Hz  目标 {gains[k],6:0.00} dB  实测 {m,6:0.00} dB  误差 {err,5:0.000} dB  {(ok ? "OK" : "FAIL")}");
        }

        Cli.WriteLine("=== 10 段级联（整体）中心频点增益校验 ===");
        var ge = new GraphicEq(fs, freqs, gains, 1.4);
        for (int k = 0; k < freqs.Length; k++)
        {
            double m = Measure(x => ge.Process(x), fs, freqs[k]);
            double err = Math.Abs(m - gains[k]);
            bool ok = err < 1.8; // 相邻频段串扰
            if (!ok) fails++;
            Cli.WriteLine($"  {freqs[k],5} Hz  目标 {gains[k],6:0.00} dB  实测 {m,6:0.00} dB  误差 {err,5:0.000} dB  {(ok ? "OK" : "FAIL")}");
        }

        Cli.WriteLine("=== 混响 IR 渲染冒烟测试 ===");
        var p = EffectsParams.Default();
        int irLen = IrRenderer.IrLength(fs, p);
        var L = new float[irLen];
        var R = new float[irLen];
        IrRenderer.Render(L, R, fs, p);

        bool finite = true;
        float peak = 0;
        int peakIdx = 0;
        for (int i = 0; i < irLen; i++)
        {
            if (!float.IsFinite(L[i]) || !float.IsFinite(R[i])) { finite = false; break; }
            float a = Math.Abs(L[i]);
            if (a > peak) { peak = a; peakIdx = i; }
        }
        double tailRms = 0;
        int tailStart = irLen - (int)(fs * 1.0);
        for (int i = tailStart; i < irLen; i++) tailRms += L[i] * L[i];
        tailRms = Math.Sqrt(tailRms / Math.Max(1, irLen - tailStart));

        Cli.WriteLine($"  IR 长度 {irLen} 采样 ({irLen / (double)fs:0.00}s), 采样率 {fs}");
        Cli.WriteLine($"  干声冲激 L[0]={L[0]:0.0000}（应为 ~1.0）");
        Cli.WriteLine($"  峰值 {peak:0.0000} @ 样本 {peakIdx}, 末段 RMS {tailRms:0.000000}");
        bool irOk = finite && Math.Abs(L[0] - 1.0) < 0.05 && tailRms < 0.01;
        if (!irOk) fails++;
        Cli.WriteLine($"  {(irOk ? "OK" : "FAIL")}");

        fails += CheckPreampNeverClips();
        fails += CheckInvariantCulture();
        fails += CheckAtomicWrite();
        fails += CheckUserPresetRoundTrip();

        Cli.WriteLine(fails == 0 ? "SELFTEST PASS" : "SELFTEST FAIL");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>
    /// 防削波的核心保证：把生成的配置**当成文本重新解析**，用里面的 Preamp 和滤波器
    /// 复算整条链，10 Hz~22 kHz 上不能有任何一个点超过 0 dBFS。
    ///
    /// 这是故意不复用 ApoConfig 内部那套算法的——复用了就等于自己证明自己。
    /// 这里从字符串重新搭 biquad，等于模拟 Equalizer APO 自己解析一遍。
    /// </summary>
    static int CheckPreampNeverClips()
    {
        Cli.WriteLine("=== 防削波：配置文本复算（10 Hz ~ 22 kHz 不得越 0 dBFS）===");

        var p = new EffectsParams
        {
            EqOn = true,
            SeOn = true,
            SePresence = 10,
            Bass = 9,
            Treble = 6,
            EqGains = new double[] { 6, 5.09, 4, 0.5, -2, 1.2, 3.79, 2.5, 5.5, 7.9 },
        };

        string cfg = ApoConfig.Generate(p);
        double preampDb = 0;
        var chain = new System.Collections.Generic.List<Biquad>();

        foreach (var raw in cfg.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;

            if (line.StartsWith("Preamp:", StringComparison.OrdinalIgnoreCase))
            {
                var num = FirstNumber(line);
                if (num.HasValue) preampDb = num.Value;
                continue;
            }

            if (!line.StartsWith("Filter:", StringComparison.OrdinalIgnoreCase)) continue;

            double? f = null, g = null, q = null;
            var parts = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i].ToUpperInvariant())
                {
                    case "FC": f = ParseDouble(parts[i + 1]); break;
                    case "GAIN": g = ParseDouble(parts[i + 1]); break;
                    case "Q": q = ParseDouble(parts[i + 1]); break;
                }
            }
            if (!f.HasValue || !g.HasValue) continue;

            if (line.Contains(" PK ")) chain.Add(Biquad.Peaking(48000, f.Value, q ?? 1.41, g.Value));
            else if (line.Contains(" LS ")) chain.Add(Biquad.LowShelf(48000, f.Value, g.Value));
            else if (line.Contains(" HS ")) chain.Add(Biquad.HighShelf(48000, f.Value, g.Value));
        }

        if (chain.Count == 0)
        {
            Cli.WriteLine("  FAIL：一个滤波器都没解析出来");
            return 1;
        }

        double worst = double.NegativeInfinity, worstF = 0;
        for (double f = 10; f <= 22000; f *= 1.01)
        {
            double db = preampDb;
            foreach (var b in chain) db += 20 * Math.Log10(Math.Max(1e-9, b.MagnitudeAt(48000, f)));
            if (db > worst) { worst = db; worstF = f; }
        }

        bool ok = worst <= 0.05;
        Cli.WriteLine($"  解析到 {chain.Count} 个滤波器，Preamp {preampDb:0.##} dB");
        Cli.WriteLine($"  最差点 {worst:+0.000;-0.000} dB @ {worstF:0} Hz  {(ok ? "OK" : "FAIL（会削波）")}");
        return ok ? 0 : 1;
    }

    /// <summary>
    /// 逗号小数会让 Equalizer APO 直接解析失败（德语/法语区域默认写 -12,09）。
    /// 这里把当前区域切成 de-DE 再生成一次，确认输出里没有 "数字,数字"。
    /// </summary>
    static int CheckInvariantCulture()
    {
        Cli.WriteLine("=== 区域设置：de-DE 下生成的配置不得出现逗号小数 ===");

        var saved = System.Globalization.CultureInfo.CurrentCulture;
        string cfg;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var p = new EffectsParams
            {
                EqOn = true,
                Bass = -12.5,
                Treble = 3.25,
                EqGains = new double[] { -1.5, 2.25, -3.75, 0.5, 1.25, -2.5, 0.75, 4.5, -6.25, 1.75 },
            };
            cfg = ApoConfig.Generate(p);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = saved;
        }

        bool bad = System.Text.RegularExpressions.Regex.IsMatch(cfg, @"\d,\d");
        Cli.WriteLine($"  {(bad ? "FAIL：出现了逗号小数" : "OK：全部是句点小数")}");
        if (bad)
        {
            foreach (var line in cfg.Split('\n'))
                if (System.Text.RegularExpressions.Regex.IsMatch(line, @"\d,\d")) Cli.WriteLine("    " + line.Trim());
        }
        return bad ? 1 : 0;
    }

    /// <summary>原子写的回环：写完能读回新内容，且不留 .tmp 残骸。</summary>
    static int CheckAtomicWrite()
    {
        Cli.WriteLine("=== 原子写入回环 ===");
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gtfx_selftest");
        string file = System.IO.Path.Combine(dir, "atomic.txt");
        try
        {
            System.IO.Directory.CreateDirectory(dir);
            FileUtil.WriteAllTextAtomic(file, "first");
            FileUtil.WriteAllTextAtomic(file, "second-second-second");

            string got = System.IO.File.ReadAllText(file);
            var leftovers = System.IO.Directory.GetFiles(dir, "*.tmp");

            bool ok = got == "second-second-second" && leftovers.Length == 0;
            Cli.WriteLine($"  内容 {(got == "second-second-second" ? "OK" : "FAIL: " + got)}，残留 .tmp {leftovers.Length} 个");
            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            Cli.WriteLine("  FAIL：" + ex.Message);
            return 1;
        }
        finally
        {
            try { System.IO.File.Delete(file); } catch { }
            try { System.IO.Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>
    /// 自定义预设回环：存一条 → 重新载入 → 能被找到且数值对得上 → 把原文件还原。
    /// 动的是用户真正在用的 user_presets.json，所以无论成败都在 finally 里还原。
    /// </summary>
    static int CheckUserPresetRoundTrip()
    {
        Cli.WriteLine("=== 自定义预设回环（保存 → 重载 → 还原）===");

        const string probe = "__selftest__";
        string file = Presets.UserFilePath;
        bool existed = System.IO.File.Exists(file);
        string backup = existed ? System.IO.File.ReadAllText(file) : null;

        try
        {
            var p = new EffectsParams
            {
                EqOn = true,
                Bass = 2.5,
                Treble = -1.5,
                EqGains = new double[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 },
                ReverbDecaySec = 3.25,
                ReverbPredelayMs = 40,
            };

            if (!Presets.SaveUserPreset(probe, p, out var err))
            {
                Cli.WriteLine("  FAIL：保存失败 —— " + err);
                return 1;
            }

            Presets.Reload();

            int i = System.Array.IndexOf(Presets.EqNames, probe);
            var env = Presets.EnvByName(probe);

            bool eqOk = i >= 0 && System.Math.Abs(Presets.Eq[i].Gains[9] - 10) < 0.01
                               && System.Math.Abs(Presets.Eq[i].Bass - 2.5) < 0.01;
            bool envOk = env != null && System.Math.Abs(env.DecaySec - 3.25) < 0.01
                                     && System.Math.Abs(env.PreDelayMs - 40) < 0.01;

            Cli.WriteLine($"  均衡器条目 {(eqOk ? "OK" : "FAIL")}，环境音效条目 {(envOk ? "OK" : "FAIL")}，" +
                          $"总条目 {Presets.Eq.Length} + {Presets.Env.Length}");
            return eqOk && envOk ? 0 : 1;
        }
        catch (Exception ex)
        {
            Cli.WriteLine("  FAIL：" + ex.Message);
            return 1;
        }
        finally
        {
            try
            {
                if (existed) System.IO.File.WriteAllText(file, backup);
                else if (System.IO.File.Exists(file)) System.IO.File.Delete(file);
                Presets.Reload();
            }
            catch (Exception ex)
            {
                Cli.WriteLine("  WARN：还原 user_presets.json 失败 —— " + ex.Message);
            }
        }
    }

    static double? FirstNumber(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s, @"-?\d+(\.\d+)?");
        return m.Success ? ParseDouble(m.Value) : (double?)null;
    }

    static double ParseDouble(string s)
        => double.TryParse(s, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;

    static double Measure(Func<double, double> proc, double fs, double f0)
    {
        int skip = (int)(fs * 0.3);   // 跳过初始瞬态
        int n = (int)(fs * 2.0);
        double sIn = 0, sOut = 0;
        for (int i = 0; i < n; i++)
        {
            double x = Math.Sin(2 * Math.PI * f0 * i / fs);
            double y = proc(x);
            if (i >= skip) { sIn += x * x; sOut += y * y; }
        }
        return 10 * Math.Log10(sOut / sIn);
    }
}
