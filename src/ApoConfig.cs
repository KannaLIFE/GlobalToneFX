using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GlobalToneFX;

/// <summary>生成 Equalizer APO 的实时配置文件与混响 IR。</summary>
public static class ApoConfig
{
    public static string Generate(EffectsParams p)
    {
        // 配置里的数字必须是 "." 小数点：德语/法语等区域默认用逗号，
        // 写成 -12,09 会让 Equalizer APO 直接解析失败。
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try { return GenerateCore(p); }
        finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
    }

    static string GenerateCore(EffectsParams p)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# GlobalToneFX auto-generated config (do not edit manually)");
        sb.AppendLine($"# {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

        if (!p.GlobalEnabled)
            return "# GlobalToneFX bypass (global effects disabled)\n";

        // 防削波预放：目标播放器对 EQ 和 bt 各算一次 preamp 再叠加
        //    EQ : -max(各段正增益, 0)
        //    bt : -max(bass, treble, 0)
        //    se : -max(presence 增益, 0)
        // 只算 EQ 会漏掉架式滤波器的抬升，最多能多出几 dB 的余量缺口。
        double maxEq = 0;
        foreach (var g in p.EqGains) if (g > maxEq) maxEq = g;
        double maxBt = Math.Max(0, Math.Max(p.Bass, p.Treble));
        double presenceDb = p.SeOn ? Math.Clamp(p.SePresence, 0, 10) * 0.6 : 0;   // 0..10 → 0..6 dB
        double maxSe = Math.Max(0, presenceDb);
        double preamp = -(Math.Max(0, maxEq) + maxBt + maxSe);
        sb.AppendLine($"Preamp: {preamp:0.##} dB");

        if (p.EqOn)
        {
            // 用 10 个 PK 滤波器级联，而不是 Equalizer APO 的 GraphicEQ。
            // GraphicEQ 会在给定点之间做对数频率上的线性插值，
            // 而目标引擎本身就是「10 个 Q=√2 的 peaking biquad 级联」，
            // 这样写出来的频响才和 Dsp.cs 的 GraphicEq 参考实现逐段一致。
            for (int i = 0; i < p.EqGains.Length; i++)
            {
                if (Math.Abs(p.EqGains[i]) < 0.005) continue;
                sb.AppendLine($"Filter: ON PK Fc {EffectsParams.EqFreqs[i]:0.#} Hz " +
                              $"Gain {p.EqGains[i]:0.##} dB Q 1.41");
            }
        }

        // bt 的架子频率来自实测参数语义：120 Hz 低架 / 8 kHz 高架（S=1，EAPO 默认 Q=0.707）
        if (Math.Abs(p.Bass) > 0.01)
            sb.AppendLine($"Filter: ON LS Fc 120 Hz Gain {p.Bass:0.##} dB");
        if (Math.Abs(p.Treble) > 0.01)
            sb.AppendLine($"Filter: ON HS Fc 8000 Hz Gain {p.Treble:0.##} dB");

        // 增强音效 · 临场感：3 kHz 高架。映射 0..10 → 0..6 dB（工程取值，非逆向所得）
        if (p.SeOn && presenceDb > 0.01)
            sb.AppendLine($"Filter: ON HS Fc 3000 Hz Gain {presenceDb:0.##} dB");

        if (p.ReverbOn)
            sb.AppendLine($"Convolution: {AppPaths.ReverbIrFile}");

        return sb.ToString();
    }

    /// <summary>写实时配置 + （混响开时）重建 IR。</summary>
    public static void Apply(EffectsParams p, int sampleRate)
    {
        AppPaths.Ensure();
        File.WriteAllText(AppPaths.LiveConfigFile, Generate(p));
        if (p.ReverbOn)
        {
            int len = IrRenderer.IrLength(sampleRate, p);
            var L = new float[len];
            var R = new float[len];
            IrRenderer.Render(L, R, sampleRate, p);
            WavWriter.WriteStereoFloat(AppPaths.ReverbIrFile, L, R, sampleRate);
        }
    }
}
