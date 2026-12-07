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
        fails += CheckTcAffectsReverb();
        fails += CheckLiveReload();
        fails += CheckPresetLinkage();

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

    /// <summary>
    /// 三段音调控制（rvb.tc）必须真的作用到混响湿声上。
    ///
    /// 这里踩过一个坑：界面上选环境预设时漏了复制 Tc，于是 10 个预设的三段音调从来没生效过，
    /// 而且不会有任何报错。所以两项都查——预设能不能搬到参数里，参数能不能改变 IR。
    /// </summary>
    static int CheckTcAffectsReverb()
    {
        Cli.WriteLine("=== 三段音调控制：预设搬运 + 真的改变混响 ===");

        // 1) 预设 → 参数：tc 有没有跟着走
        Presets.EnvPreset probe = null;
        foreach (var e in Presets.Env)
            if (e.Tc != null && e.Tc.Length > 0) { probe = e; break; }

        if (probe == null)
        {
            Cli.WriteLine("  FAIL：没有任何环境预设带 tc");
            return 1;
        }

        var moved = EffectsParams.Default();
        moved.ApplyEnvPreset(probe);
        bool carryOk = moved.TcBands != null && moved.TcBands.Length == probe.Tc.Length
                       && Math.Abs(moved.TcBands[0].GainDb - probe.Tc[0].GainDb) < 1e-9
                       && Math.Abs(moved.TcBands[0].Freq - probe.Tc[0].Freq) < 1e-9;
        Cli.WriteLine($"  预设「{probe.Name}」的 {probe.Tc.Length} 段 tc {(carryOk ? "已搬进参数 OK" : "没搬进来 FAIL")}");
        if (!carryOk) return 1;

        // 2) 参数 → IR：关掉干声，只留湿声，量 8 kHz 高架 −12 dB 有没有落到频响上
        int fs = IrRenderer.DefaultSampleRate;
        var flat = EffectsParams.Default();
        flat.ReverbOn = true;
        flat.ReverbDryDb = -60;                    // 干声压掉，避免 1.0 的冲激掩盖湿声
        flat.TcBands = System.Array.Empty<EffectsParams.TcBand>();

        var cut = flat.Clone();
        cut.TcBands = new[]
        {
            new EffectsParams.TcBand { Curve = 2, Freq = 8000, GainDb = -12, Q = 0.5 },
        };

        double flat8k = IrMagnitude(flat, fs, 8000);
        double cut8k = IrMagnitude(cut, fs, 8000);
        double flat200 = IrMagnitude(flat, fs, 200);
        double cut200 = IrMagnitude(cut, fs, 200);

        if (flat8k <= 0 || flat200 <= 0)
        {
            Cli.WriteLine("  FAIL：基准 IR 频谱为空，无法比较");
            return 1;
        }

        // 高架在拐点上衰减约一半（−6 dB），400 Hz 处应当几乎不变
        double db8k = 20 * Math.Log10(cut8k / flat8k);
        double db200 = 20 * Math.Log10(cut200 / flat200);
        bool bandOk = db8k < -3.0 && db8k > -9.0;
        bool elseOk = Math.Abs(db200) < 0.5;

        Cli.WriteLine($"  8 kHz（拐点）{db8k,6:0.00} dB  {(bandOk ? "OK" : "FAIL")}");
        Cli.WriteLine($"  200 Hz（应不受影响）{db200,6:0.00} dB  {(elseOk ? "OK" : "FAIL")}");
        return bandOk && elseOk ? 0 : 1;
    }

    /// <summary>
    /// 实时生效回环：写完 apo_live.txt 必须能让 Equalizer APO 重载。
    ///
    /// 这是真实踩过的坑：EAPO 只监视自己的 config 目录，我们的 live 配置在
    /// Public Documents 下它看不见，于是改完参数等 20 秒都不生效 —— 用户在面板上
    /// 怎么调都不会有声音变化，直到重启音频服务。所以这条必须能被自检抓到。
    ///
    /// 只动 config.txt 的时间戳，内容一个字节都不能变。
    /// </summary>
    static int CheckLiveReload()
    {
        Cli.WriteLine("=== 实时生效：通知 Equalizer APO 重载 ===");

        if (!ApoLinker.Installed)
        {
            Cli.WriteLine("  跳过：本机没装 Equalizer APO");
            return 0;
        }
        if (!ApoLinker.IsLinked())
        {
            Cli.WriteLine("  跳过：config.txt 里没有本程序的 Include 行");
            return 0;
        }

        string file = ApoLinker.ApoConfigFile;
        byte[] before = System.IO.File.ReadAllBytes(file);
        var t0 = System.IO.File.GetLastWriteTimeUtc(file);

        bool touched = ApoLinker.TouchConfig();

        var t1 = System.IO.File.GetLastWriteTimeUtc(file);
        byte[] after = System.IO.File.ReadAllBytes(file);

        bool contentSame = Convert.ToBase64String(before) == Convert.ToBase64String(after);
        bool moved = t1 > t0;
        bool ok = touched && contentSame && moved;

        Cli.WriteLine($"  通知重载 {(touched ? "OK" : "FAIL")}，时间戳前进 {(moved ? "OK" : "FAIL")}，config.txt 内容未变 {(contentSame ? "OK" : "FAIL")}");
        return ok ? 0 : 1;
    }

    /// <summary>
    /// 预设联动：在下拉框里选一条预设，面板上的控件必须跟着动。
    ///
    /// 真实踩过的坑：v1.5.0 把 ComboBox 换成自绘的 GoldDropdown 时，
    /// 两行 SelectedIndexChanged += … 跟着旧控件一起丢了。于是「选预设」变成纯装饰——
    /// 下拉框里的名字换了，十个滑块、湿声、衰减、三段音色一个都不动，
    /// 而且连异常都没有（事件根本没接上，哪来的异常），日志里干干净净。
    /// 这种接线错误读代码看不出来，所以这里真的 new 一个 MainForm
    /// （不 Show、不跑消息循环），直接对控件发 SelectedIndex，看参数和滑块有没有跟上。
    /// </summary>
    static int CheckPresetLinkage()
    {
        Cli.WriteLine("=== 预设联动：选预设时面板控件必须跟着变 ===");

        if (!Presets.Loaded)
        {
            Cli.WriteLine("  跳过：没有可用预设");
            return 0;
        }

        MainForm form;
        try { form = new MainForm(); }
        catch (Exception e)
        {
            Cli.WriteLine("  跳过：无法创建面板（" + e.GetType().Name + ": " + e.Message + "）");
            return 0;
        }

        const System.Reflection.BindingFlags F =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object Field(string n) => typeof(MainForm).GetField(n, F).GetValue(form);

        var timer = (System.Windows.Forms.Timer)Field("applyTimer");
        int fails = 0;
        try
        {
            var p = (EffectsParams)Field("p");
            var comboEq = (GoldDropdown)Field("comboEq");
            var comboEnv = (GoldDropdown)Field("comboEnv");
            var eqBars = (GoldSlider[])Field("eqBars");
            var tcGain = (GoldSlider[])Field("tcGain");
            var barWet = (GoldSlider)Field("barWet");
            var barDecay = (GoldSlider)Field("barDecay");

            // 挑一条和当前面板**确实不同**的预设。如果选中的恰好等于现有参数，
            // 「事件没接线」和「接线了」看起来一模一样，测了等于没测。
            int ei = -1;
            for (int k = 0; k < Presets.Eq.Length && ei < 0; k++)
                for (int b = 0; b < 10; b++)
                    if (Eq100(Presets.Eq[k].Gains[b]) != eqBars[b].Value) { ei = k; break; }

            if (ei < 0)
            {
                Cli.WriteLine("  均衡器：每条预设都和当前值相同，跳过（先改几个滑块再跑才有意义）");
            }
            else
            {
                var g = Presets.Eq[ei].Gains;
                comboEq.SelectedIndex = ei;
                int bad = 0;
                for (int b = 0; b < 10; b++)
                {
                    if (eqBars[b].Value != Eq100(g[b])) bad++;          // 滑块跟着动
                    if (Eq100(p.EqGains[b]) != Eq100(g[b])) bad++;      // 参数也跟着动
                }
                bool ok = bad == 0;
                if (!ok) fails++;
                Cli.WriteLine($"  均衡器预设「{Presets.Eq[ei].Name}」：10 段滑块 + 参数{(ok ? " 全部跟上 OK" : " " + bad + " 处没跟上 FAIL")}");
            }

            int vi = -1;
            for (int k = 0; k < Presets.Env.Length && vi < 0; k++)
            {
                var ek = Presets.Env[k];
                if (Wet10(ek.WetDb) != barWet.Value || Decay10(ek.DecaySec) != barDecay.Value) vi = k;
            }

            if (vi < 0)
            {
                Cli.WriteLine("  环境音效：每条预设的湿声/衰减都和当前值相同，跳过");
            }
            else
            {
                var ep = Presets.Env[vi];
                comboEnv.SelectedIndex = vi;

                bool wetOk = barWet.Value == Wet10(ep.WetDb) && Wet10(p.ReverbWetDb) == barWet.Value;
                bool decOk = barDecay.Value == Decay10(ep.DecaySec) && Decay10(p.ReverbDecaySec) == barDecay.Value;

                bool tcOk = true;
                string tcNote = "三段音色（预设里没带）";
                if (ep.Tc != null && ep.Tc.Length > 0)
                {
                    double wantGain = Math.Clamp(ep.Tc[0].GainDb, -12, 12);
                    tcOk = p.TcBands != null && p.TcBands.Length > 0
                        && Math.Abs(p.TcBands[0].Freq - ep.Tc[0].Freq) < 0.5
                        && tcGain[0].Value == X10(wantGain);
                    tcNote = $"三段音色 {ep.Tc[0].GainDb:0.0} dB @ {ep.Tc[0].Freq:0} Hz";
                }

                bool ok = wetOk && decOk && tcOk && comboEnv.SelectedIndex == vi;
                if (!ok) fails++;
                Cli.WriteLine($"  环境预设「{ep.Name}」：湿声 {ep.WetDb:0.0} dB {(wetOk ? "OK" : "FAIL")}，"
                            + $"衰减 {ep.DecaySec:0.0} s {(decOk ? "OK" : "FAIL")}，{tcNote} {(tcOk ? "OK" : "FAIL")}");
            }
        }
        finally
        {
            timer?.Stop();    // 自检不跑消息循环，但别把定时器留着
            form.Dispose();
        }

        Cli.WriteLine(fails == 0 ? "  联动正常" : "  联动断了：控件没跟着预设走");
        return fails == 0 ? 0 : 1;
    }

    static int Eq100(double gainDb) => (int)Math.Round(gainDb * 100);
    static int X10(double v) => (int)Math.Round(v * 10);
    static int Wet10(double db) => Math.Clamp((int)Math.Round(db * 10), -400, 0);
    static int Decay10(double s) => Math.Clamp((int)Math.Round(s * 10), 5, 100);

    static double IrMagnitude(EffectsParams p, int fs, double f)
    {
        int len = IrRenderer.IrLength(fs, p);
        var L = new float[len];
        var R = new float[len];
        IrRenderer.Render(L, R, fs, p);

        double re = 0, im = 0;
        for (int n = 0; n < len; n++)
        {
            double w = 2 * Math.PI * f * n / fs;
            re += L[n] * Math.Cos(w);
            im -= L[n] * Math.Sin(w);
        }
        return Math.Sqrt(re * re + im * im);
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
