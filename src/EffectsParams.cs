using System;
using System.IO;
using System.Text.Json;

namespace GlobalToneFX;

/// <summary>
/// 音效参数模型。
///
/// 默认值全部是中性值（均衡器 0 dB、混响关闭），仓库里不含任何厂商预设数据。
/// 载入本地预设文件后由界面选择具体预设覆盖这些值。
/// </summary>
public class EffectsParams
{
    /// <summary>全局音效总开关（A/B 对比用，false 时输出旁路配置）。</summary>
    public bool GlobalEnabled { get; set; } = true;

    // ---------- 均衡器 (Graph EQ + 低音/高音) ----------
    public bool EqOn { get; set; } = false;
    public double[] EqGains { get; set; } = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
    public double Bass { get; set; } = 0;
    public double Treble { get; set; } = 0;

    // ---------- 环境音效 (混响) ----------
    public bool ReverbOn { get; set; } = false;
    public double ReverbPredelayMs { get; set; } = 20;
    public double ReverbDecaySec { get; set; } = 1.5;
    public double ReverbHfDamping { get; set; } = 2;
    public double ReverbDensity { get; set; } = 50;
    public double ReverbDiffusion { get; set; } = 50;
    public double ReverbStereoWidth { get; set; } = 100;
    public double ReverbRShape { get; set; } = 50;
    public double ReverbQ { get; set; } = 6;
    public double ReverbWetDb { get; set; } = -12;
    public double ReverbErDb { get; set; } = -6;
    public double ReverbDryDb { get; set; } = 0;

    /// <summary>
    /// rvb.tc 的单段音调控制。
    /// equalizer_data 里原样长这样：
    ///   {"band":1,"insert":3,"curve":0,"gain":-4,"freq":200,"q":1}
    /// curve 的 0/1/2 按「低架 / 峰 / 高架」解释（据三段的频点和取值形态推断，未获官方确认）。
    /// </summary>
    public sealed class TcBand
    {
        public int Curve { get; set; }
        public double Freq { get; set; }
        public double GainDb { get; set; }
        public double Q { get; set; } = 0.707;
    }

    /// <summary>三段音调控制。默认空，载入环境预设时按该预设的 tc 覆盖。</summary>
    public TcBand[] TcBands { get; set; } = Array.Empty<TcBand>();

    // ---------- 增强音效 (Stereo Enhancer) ----------
    public bool SeOn { get; set; } = false;
    public double SePresence { get; set; } = 0;
    public double SeAmbience { get; set; } = 1;
    // stereoizer / sshape 两项需要 M/S 矩阵与动态处理，Equalizer APO 的配置语言表达不了，
    // 所以这里刻意不保留字段——留着只会让人以为调了有用。

    /// <summary>10 段均衡器频点（网易云 UI 实测：31 / 63 / 125 / 250 / 500 / 1k / 2k / 4k / 8k / 16k，ISO 倍频程）。</summary>
    public static readonly double[] EqFreqs = { 31.5, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    public static readonly string[] EqFreqLabels = { "31", "63", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };

    public static EffectsParams Default() => new EffectsParams();

    /// <summary>
    /// 把一条环境预设的参数套到当前设置上（含三段音调控制 tc）。
    ///
    /// 之前这段逻辑散在界面里，漏掉了 Tc —— 于是预设里的三段音调从来没生效过。
    /// 挪到这里以后自检可以直接验证。
    /// </summary>
    public void ApplyEnvPreset(Presets.EnvPreset ep)
    {
        if (ep == null) return;
        ReverbPredelayMs = ep.PreDelayMs;
        ReverbDecaySec = ep.DecaySec;
        ReverbHfDamping = ep.HfDamping;
        ReverbDensity = ep.Density;
        ReverbDiffusion = ep.Diffusion;
        ReverbStereoWidth = ep.SWidth;
        ReverbWetDb = ep.WetDb;
        ReverbErDb = ep.ErDb;
        ReverbDryDb = ep.DryDb;

        var src = ep.Tc ?? Array.Empty<TcBand>();
        var copy = new TcBand[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            var b = src[i];
            if (b == null) continue;
            copy[i] = new TcBand { Curve = b.Curve, Freq = b.Freq, GainDb = b.GainDb, Q = b.Q };
        }
        TcBands = copy;
    }

    public EffectsParams Clone()
    {
        var p = (EffectsParams)MemberwiseClone();
        p.EqGains = (double[])EqGains.Clone();
        if (TcBands != null)
        {
            p.TcBands = new TcBand[TcBands.Length];
            for (int i = 0; i < TcBands.Length; i++)
            {
                p.TcBands[i] = TcBands[i] == null ? null : new TcBand
                {
                    Curve = TcBands[i].Curve,
                    Freq = TcBands[i].Freq,
                    GainDb = TcBands[i].GainDb,
                    Q = TcBands[i].Q,
                };
            }
        }
        return p;
    }

    public static EffectsParams Load()
    {
        try
        {
            if (File.Exists(AppPaths.ParamsFile))
            {
                var txt = File.ReadAllText(AppPaths.ParamsFile);
                var p = JsonSerializer.Deserialize<EffectsParams>(txt);
                if (p != null && p.EqGains != null && p.EqGains.Length == EqFreqs.Length)
                    return p;
            }
        }
        catch { /* 损坏则回退默认 */ }
        return Default();
    }

    public void Save()
    {
        AppPaths.Ensure();
        var opt = new JsonSerializerOptions { WriteIndented = true };
        FileUtil.WriteAllTextAtomic(AppPaths.ParamsFile, JsonSerializer.Serialize(this, opt));
    }
}
