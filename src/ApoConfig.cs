using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GlobalToneFX;

/// <summary>生成 Equalizer APO 的实时配置文件与混响 IR。</summary>
public static class ApoConfig
{
    /// <summary>分析频响用的采样率。真实播放设备可能是别的值，但滤波器的形状在这里足够准确。</summary>
    const double AnalysisFs = 48000;

    static readonly string Version =
        typeof(ApoConfig).Assembly.GetName().Version is { } v ? v.ToString(3) : "?";

    public static string Generate(EffectsParams p)
    {
        // 配置里的数字必须是 "." 小数点：德语/法语等区域默认用逗号，
        // 写成 -12,09 会让 Equalizer APO 直接解析失败。
        var saved = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { return GenerateCore(p); }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    static string GenerateCore(EffectsParams p)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# GlobalToneFX auto-generated config (do not edit manually)");
        // 这里**不能**写当前时间：Generate 的输出要和上一次逐字比较，
        // 只要有一个每次都变的字段，「没变化就不重写配置」就永远失效了。
        sb.AppendLine("# by GlobalToneFX " + Version);

        if (!p.GlobalEnabled)
            return "# GlobalToneFX bypass (global effects disabled)\n";

        // 先把滤波器链建出来，预放才能按**真实合成频响**算，而不是"各段最大值相加"那种近似。
        var chain = new List<Biquad>();
        var filters = new StringBuilder();

        if (p.EqOn)
        {
            // 10 个 PK 级联，而不是 GraphicEQ：后者在频点之间线性插值，
            // 频响和「10 个 Q=√2 的 peaking biquad 级联」并不一致。
            for (int i = 0; i < p.EqGains.Length; i++)
            {
                if (Math.Abs(p.EqGains[i]) < 0.005) continue;
                double f = EffectsParams.EqFreqs[i];
                filters.AppendLine($"Filter: ON PK Fc {f:0.#} Hz Gain {p.EqGains[i]:0.##} dB Q 1.41");
                chain.Add(Biquad.Peaking(AnalysisFs, f, 1.41, p.EqGains[i]));
            }
        }

        // bt 的架子频率来自实测参数语义：120 Hz 低架 / 8 kHz 高架
        if (Math.Abs(p.Bass) > 0.01)
        {
            filters.AppendLine($"Filter: ON LS Fc 120 Hz Gain {p.Bass:0.##} dB");
            chain.Add(Biquad.LowShelf(AnalysisFs, 120, p.Bass));
        }
        if (Math.Abs(p.Treble) > 0.01)
        {
            filters.AppendLine($"Filter: ON HS Fc 8000 Hz Gain {p.Treble:0.##} dB");
            chain.Add(Biquad.HighShelf(AnalysisFs, 8000, p.Treble));
        }

        // 增强音效 · 临场感：3 kHz 高架，0..10 → 0..6 dB（工程取值，非逆向所得）
        if (p.SeOn)
        {
            double presenceDb = Math.Clamp(p.SePresence, 0, 10) * 0.6;
            if (presenceDb > 0.01)
            {
                filters.AppendLine($"Filter: ON HS Fc 3000 Hz Gain {presenceDb:0.##} dB");
                chain.Add(Biquad.HighShelf(AnalysisFs, 3000, presenceDb));
            }
        }

        // 防削波：取整条链的最大合成增益，取反当作 Preamp。
        double peakDb = MaxCombinedGainDb(chain);
        sb.AppendLine($"Preamp: {-peakDb:0.##} dB");
        sb.AppendLine($"# 链路峰值 +{peakDb:0.00} dB");
        sb.Append(filters);

        if (p.ReverbOn)
            sb.AppendLine($"Convolution: {AppPaths.ReverbIrFile}");

        return sb.ToString();
    }

    /// <summary>
    /// 整条链在 10 Hz ~ 22 kHz 上的最大合成增益（dB）。
    ///
    /// 必须真的把各段的幅度响应加起来：相邻频段会互相叠加，只取单段最大值会低估峰值，
    /// 预放补不够就会削波。
    /// </summary>
    static double MaxCombinedGainDb(List<Biquad> chain)
    {
        if (chain.Count == 0) return 0;

        double max = 0;
        for (double f = 10; f <= 22000; f *= 1.014)      // 约 1/50 倍频程步进
        {
            double db = 0;
            foreach (var b in chain)
                db += 20 * Math.Log10(Math.Max(1e-9, b.MagnitudeAt(AnalysisFs, f)));
            if (db > max) max = db;
        }
        return max;
    }

    /// <summary>
    /// 写实时配置 + （混响开时）重建 IR。两者都是原子写入。
    /// 返回 true = 改动已生效（已通知 Equalizer APO 重载，或本来就没变化）。
    ///
    /// 界面改成「改一下就自动生效」之后，这个方法一次拖动会被调用很多次，
    /// 所以要有两道免做无用功的闸：配置文本没变就不重写，混响参数没变就不重渲染 IR
    /// （渲染一段 5.7 秒的 IR 要跑 27 万个采样，不能随手来一遍）。
    /// </summary>
    public static bool Apply(EffectsParams p, int sampleRate)
    {
        AppPaths.Ensure();

        string cfg = Generate(p);
        bool cfgChanged = cfg != _lastConfig;
        if (cfgChanged)
        {
            FileUtil.WriteAllTextAtomic(AppPaths.LiveConfigFile, cfg);
            _lastConfig = cfg;
        }

        bool irChanged = false;
        if (p.ReverbOn)
        {
            string key = IrKey(p, sampleRate);
            if (key != _lastIrKey)
            {
                int len = IrRenderer.IrLength(sampleRate, p);
                var L = new float[len];
                var R = new float[len];
                IrRenderer.Render(L, R, sampleRate, p);
                WavWriter.WriteStereoFloat(AppPaths.ReverbIrFile, L, R, sampleRate);
                _lastIrKey = key;
                irChanged = true;
            }
        }

        if (!cfgChanged && !irChanged) return true;   // 什么都没变，别惊动音频引擎

        // 必须放在最后：EAPO 重载时会把 Include 链和 IR 一起读，
        // 提前通知就会读到旧的 IR / 旧的 live 配置。
        return ApoLinker.TouchConfig();
    }

    static string _lastConfig;
    static string _lastIrKey;

    /// <summary>
    /// IR 只取决于这些字段。均衡器、增强音效的改动不该引起混响重渲染。
    /// 漏掉一个字段 = 改了不生效，所以这里和 Reverb 构造函数读取的字段一一对应。
    /// </summary>
    static string IrKey(EffectsParams p, int sampleRate)
    {
        var sb = new StringBuilder();
        sb.Append(sampleRate.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.SeOn).Append('|')
          .Append(p.SeAmbience.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbPredelayMs.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbDecaySec.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbHfDamping.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbDensity.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbDiffusion.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbStereoWidth.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbRShape.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbQ.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbWetDb.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbErDb.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(p.ReverbDryDb.ToString(CultureInfo.InvariantCulture));

        if (p.TcBands != null)
            foreach (var b in p.TcBands)
                sb.Append('|').Append(b.Curve).Append(',')
                  .Append(b.Freq.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(b.GainDb.ToString(CultureInfo.InvariantCulture));

        return sb.ToString();
    }
}
