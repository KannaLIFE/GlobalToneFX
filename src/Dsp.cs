using System;
using System.IO;

namespace GlobalToneFX;

public static class Db
{
    public static double ToLin(double db) => Math.Pow(10, db / 20.0);
}

/// <summary>RBJ Cookbook 双二阶滤波器（transposed direct form II）。</summary>
public sealed class Biquad
{
    double b0, b1, b2, a1, a2;
    double z1, z2;

    public Biquad() { }
    public Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
        => Set(b0, b1, b2, a0, a1, a2);

    public void Set(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        this.b0 = b0 / a0; this.b1 = b1 / a0; this.b2 = b2 / a0;
        this.a1 = a1 / a0; this.a2 = a2 / a0;
        z1 = z2 = 0;
    }

    public double Process(double x)
    {
        double y = b0 * x + z1;
        z1 = b1 * x - a1 * y + z2;
        z2 = b2 * x - a2 * y;
        return y;
    }

    /// <summary>该滤波器在频率 f 处的幅度响应 |H(e^jω)|（线性，不是 dB）。</summary>
    public double MagnitudeAt(double fs, double f)
    {
        double w = 2 * Math.PI * f / fs;
        double c1 = Math.Cos(w), s1 = Math.Sin(w);
        double c2 = Math.Cos(2 * w), s2 = Math.Sin(2 * w);

        double numRe = b0 + b1 * c1 + b2 * c2;
        double numIm = -(b1 * s1 + b2 * s2);
        double denRe = 1 + a1 * c1 + a2 * c2;
        double denIm = -(a1 * s1 + a2 * s2);

        double num = Math.Sqrt(numRe * numRe + numIm * numIm);
        double den = Math.Sqrt(denRe * denRe + denIm * denIm);
        return num / Math.Max(1e-12, den);
    }

    public static Biquad Peaking(double fs, double f0, double q, double gainDb)
    {
        double A = Math.Pow(10, gainDb / 40.0);
        double w0 = 2 * Math.PI * f0 / fs;
        double cw = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2 * q);
        return new Biquad(1 + alpha * A, -2 * cw, 1 - alpha * A,
                          1 + alpha / A, -2 * cw, 1 - alpha / A);
    }

    public static Biquad LowShelf(double fs, double f0, double gainDb, double s = 1.0)
    {
        double A = Math.Pow(10, gainDb / 40.0);
        double w0 = 2 * Math.PI * f0 / fs;
        double cw = Math.Cos(w0);
        double sw = Math.Sin(w0);
        double alpha = sw / 2 * Math.Sqrt((A + 1 / A) * (1 / s - 1) + 2);
        double sq = 2 * Math.Sqrt(A) * alpha;
        double b0 = A * ((A + 1) - (A - 1) * cw + sq);
        double b1 = 2 * A * ((A - 1) - (A + 1) * cw);
        double b2 = A * ((A + 1) - (A - 1) * cw - sq);
        double a0 = (A + 1) + (A - 1) * cw + sq;
        double a1 = -2 * ((A - 1) + (A + 1) * cw);
        double a2 = (A + 1) + (A - 1) * cw - sq;
        return new Biquad(b0, b1, b2, a0, a1, a2);
    }

    public static Biquad HighShelf(double fs, double f0, double gainDb, double s = 1.0)
    {
        double A = Math.Pow(10, gainDb / 40.0);
        double w0 = 2 * Math.PI * f0 / fs;
        double cw = Math.Cos(w0);
        double sw = Math.Sin(w0);
        double alpha = sw / 2 * Math.Sqrt((A + 1 / A) * (1 / s - 1) + 2);
        double sq = 2 * Math.Sqrt(A) * alpha;
        double b0 = A * ((A + 1) + (A - 1) * cw + sq);
        double b1 = -2 * A * ((A - 1) + (A + 1) * cw);
        double b2 = A * ((A + 1) + (A - 1) * cw - sq);
        double a0 = (A + 1) - (A - 1) * cw + sq;
        double a1 = 2 * ((A - 1) - (A + 1) * cw);
        double a2 = (A + 1) - (A - 1) * cw - sq;
        return new Biquad(b0, b1, b2, a0, a1, a2);
    }

    /// <summary>RBJ 带通（0 dB 峰值增益，constant skirt），用于分频段测量。</summary>
    public static Biquad BandPass(double fs, double f0, double q)
    {
        double w0 = 2 * Math.PI * f0 / fs;
        double cw = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2 * q);
        return new Biquad(alpha, 0, -alpha, 1 + alpha, -2 * cw, 1 - alpha);
    }
}

/// <summary>10 段图示均衡器：10 个 peaking biquad 级联（对应网易云 FiltersBank 架构）。</summary>
public sealed class GraphicEq
{
    readonly Biquad[] bands;
    public GraphicEq(double fs, double[] freqs, double[] gains, double q = 1.4)
    {
        bands = new Biquad[freqs.Length];
        for (int i = 0; i < freqs.Length; i++)
            bands[i] = Biquad.Peaking(fs, freqs[i], q, gains[i]);
    }
    public double Process(double x)
    {
        double y = x;
        foreach (var b in bands) y = b.Process(y);
        return y;
    }
}

/// <summary>
/// FDN（反馈延迟网络）算法混响，逼近网易云的环境音效参数。
/// 注意：网易云是专有 FDN 参数，这里按提取到的预延迟/衰减/高频阻尼/湿电平做近似。
/// </summary>
public sealed class Reverb
{
    const int n = 8;

    readonly double fs;
    readonly double wetGain, erGain;
    readonly int predelaySamples;
    readonly int[] lenL, lenR;
    readonly double[] fbg;
    readonly double[] lpL, lpR;
    readonly double damp;
    readonly double width;
    readonly double[] bufPre; int prePos;
    readonly Biquad[] toneL, toneR;
    readonly (int delay, double gain)[] erL, erR;
    readonly double[,] had;
    readonly double[] tmpL, tmpR;
    readonly DelayLine[] dlL, dlR;
    readonly Allpass[] difL, difR;

    sealed class DelayLine
    {
        readonly double[] buf; int pos;
        public DelayLine(int size) { buf = new double[size]; pos = 0; }
        public void Write(double x) { buf[pos] = x; pos = (pos + 1) % buf.Length; }
        public double Read(int delay)
        {
            int d = (pos - delay) % buf.Length;
            if (d < 0) d += buf.Length;
            return buf[d];
        }
    }

    public Reverb(double fs, EffectsParams p)
    {
        this.fs = fs;
        // 增强音效 · 氛围：提升混响湿声。映射 ambience 0..4 → 0..2 dB（工程取值，非逆向所得）
        double ambienceDb = p.SeOn ? Math.Clamp(p.SeAmbience, 0, 4) * 0.5 : 0;
        wetGain = Db.ToLin(p.ReverbWetDb + ambienceDb);
        erGain = Db.ToLin(p.ReverbErDb);

        predelaySamples = (int)(fs * Math.Max(0, p.ReverbPredelayMs) / 1000.0);
        double maxDelayMs = Math.Max(p.ReverbPredelayMs, 60);
        bufPre = new double[(int)(fs * maxDelayMs / 1000.0) + 4];

        double decay = Math.Max(0.1, p.ReverbDecaySec);

        // rshape（房间形状）0..100 → 延迟线长度在基准值上下 ±15% 铺开。
        // 越"方"的房间早期梳状感越强，越"散"的房间模态越密。
        // 注意：延迟长度一变，每条线的反馈增益必须按**实际**长度重算，否则 T60 会偏。
        double shape = Math.Clamp(p.ReverbRShape / 100.0, 0.0, 1.0);
        double shapeSpread = (shape - 0.5) * 0.30;      // -0.15 .. +0.15
        double[] baseMs = { 29.7, 37.1, 41.1, 43.7, 47.3, 53.9, 59.7, 67.3 };
        for (int i = 0; i < baseMs.Length; i++)
        {
            // 奇偶线反向偏移，让长度分布更不对称
            double k = (i % 2 == 0 ? 1.0 : -1.0) * (i / (double)(baseMs.Length - 1));
            baseMs[i] *= 1.0 + shapeSpread * k;
        }

        double avgDelaySec = 0;
        foreach (var m in baseMs) avgDelaySec += m;
        avgDelaySec = avgDelaySec / baseMs.Length / 1000.0;

        damp = DampingCoeff(p.ReverbHfDamping, decay, fs, avgDelaySec);
        width = Math.Clamp(p.ReverbStereoWidth / 100.0, 0.0, 2.0);

        lenL = new int[n]; lenR = new int[n];
        fbg = new double[n];
        dlL = new DelayLine[n]; dlR = new DelayLine[n];
        double[] actualMsL = new double[n];
        for (int i = 0; i < n; i++)
        {
            lenL[i] = (int)(fs * baseMs[i] / 1000.0);
            lenR[i] = (int)(fs * baseMs[i] * 1.017 / 1000.0); // 略微错开，去相关
            dlL[i] = new DelayLine(lenL[i] + 1);
            dlR[i] = new DelayLine(lenR[i] + 1);
            actualMsL[i] = lenL[i] * 1000.0 / fs;         // 用取整后的真实长度算衰减
            fbg[i] = Math.Pow(10, -3.0 * (actualMsL[i] / 1000.0) / decay);
        }
        lpL = new double[n]; lpR = new double[n];
        tmpL = new double[n]; tmpR = new double[n];

        toneL = BuildToneChain(fs, p.TcBands);
        toneR = BuildToneChain(fs, p.TcBands);

        // density（早期反射密度）0..100 → 抽头数 2..6 + 总增益归一
        double dens = Math.Clamp(p.ReverbDensity / 100.0, 0.0, 1.0);
        int taps = 2 + (int)Math.Round(dens * 4);          // 2..6
        double tapGain = 0.9 / Math.Sqrt(taps);            // 总能量大致守恒
        var tapMsL = new double[] { 11, 17, 23, 29, 37, 43 };
        var tapMsR = new double[] { 13, 19, 27, 31, 41, 47 };
        erL = new (int, double)[taps];
        erR = new (int, double)[taps];
        for (int i = 0; i < taps; i++)
        {
            // 越靠后的抽头越弱
            double tapAmp = tapGain * (1.0 - 0.12 * i);
            erL[i] = ((int)(fs * tapMsL[i] / 1000.0), tapAmp);
            erR[i] = ((int)(fs * tapMsR[i] / 1000.0), tapAmp * 0.95);
        }

        had = Hadamard(n);

        // diffusion 0..100 → 全通扩散器系数 0..0.7，左右用不同延迟长度去相关
        double diffAmt = Math.Clamp(p.ReverbDiffusion / 100.0, 0.0, 1.0);
        double g = 0.7 * diffAmt;
        difL = new[]
        {
            new Allpass((int)(fs * 0.0127), g),
            new Allpass((int)(fs * 0.0074), g),
        };
        difR = new[]
        {
            new Allpass((int)(fs * 0.0113), g),
            new Allpass((int)(fs * 0.0089), g),
        };
    }

    /// <summary>
    /// 把 equalizer_data 里 rvb.tc 的三段音调控制建成 biquad 链。
    /// curve 0/1/2 分别按「低架 / 峰 / 高架」解释（据字段形态推断，未获官方确认）。
    /// 增益为 0 的段直接跳过，避免无谓的相位与数值误差。
    /// </summary>
    static Biquad[] BuildToneChain(double fs, EffectsParams.TcBand[] bands)
    {
        if (bands == null || bands.Length == 0) return Array.Empty<Biquad>();
        var list = new System.Collections.Generic.List<Biquad>(bands.Length);
        foreach (var b in bands)
        {
            if (b == null || Math.Abs(b.GainDb) < 1e-6 || b.Freq <= 0) continue;
            double q = b.Q > 0 ? b.Q : 0.707;
            list.Add(b.Curve switch
            {
                0 => Biquad.LowShelf(fs, b.Freq, b.GainDb),
                2 => Biquad.HighShelf(fs, b.Freq, b.GainDb),
                _ => Biquad.Peaking(fs, b.Freq, q, b.GainDb),
            });
        }
        return list.ToArray();
    }

    /// <summary>
    /// 把 hfdamping 换算成反馈低通系数 a（y = a·y + (1-a)·x）。
    ///
    /// 旧实现用 a = hfdamping/10，hfdamping=2 → a=0.2，实测 8 kHz 每圈掉 1.18 dB，
    /// 一圈约 45 ms，等效额外衰减 26 dB/s，把 8 kHz 的 T60 压到中频的 0.42 倍，
    /// 宽带 T30 因此从 4.5 s 掉到 3.79 s。
    ///
    /// 新做法：先把 hfdamping 解释成「高频 T60 相对中频的倍数」
    ///     ratio = 1 / (1 + 0.10 · hfdamping)      → h=0:1.00  h=2:0.83  h=5:0.67  h=10:0.50
    /// 再反解出使 8 kHz 每圈损失恰好产生这么多额外衰减的 a：
    ///     extra = 60/hfT60 − 60/dtime        [dB/s]
    ///     loss  = extra · avgDelay           [dB/圈]
    ///     k     = 10^(−loss/20)              [8 kHz 处每圈幅度增益]
    ///     a     = B − √(B²−1),  B = (1 − k²·cosω) / (1 − k²)
    /// 其中 B−√(B²−1) 是 |H|=k 在 (0,1) 内的唯一根。
    ///
    /// 「1+0.10·h」这个比例是本项目的工程选择（网易云是专有 FDN，无公开映射），
    /// 目的是让 dtime 真正等于中频 T60、同时保留自然的「高频先散」听感。
    /// </summary>
    static double DampingCoeff(double hfDamping, double dtime, double fs, double avgDelaySec)
    {
        double h = Math.Max(0.0, hfDamping);
        if (h < 0.05) return 0.0;

        double ratio = 1.0 / (1.0 + 0.10 * h);
        double hfT60 = dtime * ratio;
        double extraDbPerSec = 60.0 / hfT60 - 60.0 / dtime;
        if (extraDbPerSec <= 0) return 0.0;

        double lossDb = extraDbPerSec * avgDelaySec;
        if (lossDb <= 1e-4) return 0.0;

        double k = Math.Pow(10, -lossDb / 20.0);
        if (k >= 1.0) return 0.0;

        double w = 2 * Math.PI * 8000.0 / fs;
        double c = Math.Cos(w);
        double k2 = k * k;
        double denom = 1.0 - k2;
        if (denom < 1e-12) return 0.0;

        double B = (1.0 - k2 * c) / denom;
        double disc = B * B - 1.0;
        if (disc < 0) return 0.0;

        double a = B - Math.Sqrt(disc);
        return Math.Clamp(a, 0.0, 0.98);
    }

    /// <summary>
    /// 反馈矩阵：归一化 Hadamard（酉矩阵，谱半径恰好 1）。
    /// 必须保持酉性质，否则循环会发散——早前试过按行归一化混合矩阵，
    /// 谱半径变成 1.215，IR 直接指数爆炸（实测包络在 5 s 处反而最大）。
    /// diffusion 不在这里做，另用全通扩散器实现，见 Allpass。
    /// </summary>
    static double[,] Hadamard(int size)
    {
        var h = new double[size, size];
        for (int i = 0; i < size; i++)
            for (int j = 0; j < size; j++)
            {
                int x = i & j, bits = 0;
                while (x > 0) { bits += x & 1; x >>= 1; }
                h[i, j] = ((bits % 2 == 0) ? 1.0 : -1.0) / Math.Sqrt(size);
            }
        return h;
    }

    /// <summary>
    /// Schroeder 全通扩散器：幅度响应恒为 1，只打散相位，
    /// 因此可以改变「扩散度」而不改变衰减时间。
    /// diffusion=0 → g=0 → 直通。
    /// </summary>
    sealed class Allpass
    {
        readonly double[] buf;
        readonly double g;
        int pos;
        public Allpass(int size, double g) { buf = new double[Math.Max(1, size)]; this.g = g; }
        public double Process(double x)
        {
            if (g <= 1e-6) return x;
            double d = buf[pos];
            double v = x + g * d;
            buf[pos] = v;
            pos = (pos + 1) % buf.Length;
            return -g * v + d;
        }
    }

    /// <summary>输出湿信号（早期反射 + 混响尾，已套用湿电平与音调控制）。</summary>
    public void ProcessWet(double inL, double inR, out double wetL, out double wetR)
    {
        double mono = (inL + inR) * 0.5;
        bufPre[prePos] = mono;
        prePos = (prePos + 1) % bufPre.Length;
        int preLen = bufPre.Length;
        double x = bufPre[(prePos - predelaySamples + preLen * 2) % preLen];

        // 扩散器放在 FDN 之前：幅度响应恒为 1，只改相位，不影响衰减时间
        double xiL = x, xiR = x;
        foreach (var a in difL) xiL = a.Process(xiL);
        foreach (var a in difR) xiR = a.Process(xiR);

        double eL = 0, eR = 0;
        foreach (var (d, g) in erL) eL += bufPre[(prePos - d + preLen * 2) % preLen] * g;
        foreach (var (d, g) in erR) eR += bufPre[(prePos - d + preLen * 2) % preLen] * g;

        for (int i = 0; i < n; i++) { tmpL[i] = dlL[i].Read(lenL[i]); tmpR[i] = dlR[i].Read(lenR[i]); }

        double fdnL = 0, fdnR = 0;
        for (int i = 0; i < n; i++) { fdnL += tmpL[i]; fdnR += tmpR[i]; }
        // 直接求和（不再除 sqrt(n)），让湿声电平与 wetDb 对齐

        for (int i = 0; i < n; i++)
        {
            double accL = 0, accR = 0;
            for (int j = 0; j < n; j++) { accL += had[i, j] * tmpL[j]; accR += had[i, j] * tmpR[j]; }
            double fL = accL * fbg[i];
            double fR = accR * fbg[i];
            lpL[i] = lpL[i] * damp + fL * (1 - damp);
            lpR[i] = lpR[i] * damp + fR * (1 - damp);
            dlL[i].Write(xiL + lpL[i]);
            dlR[i].Write(xiR + lpR[i]);
        }

        double wl = eL * erGain + fdnL * wetGain;
        double wr = eR * erGain + fdnR * wetGain;

        // rvb.swidth → M/S 立体声宽度（60/80/110/150/180 这些实测取值 → 0.6~1.8 倍侧信号）
        if (Math.Abs(width - 1.0) > 1e-6)
        {
            double mid = (wl + wr) * 0.5;
            double side = (wl - wr) * 0.5 * width;
            wl = mid + side;
            wr = mid - side;
        }

        // rvb.tc 三段音调控制（只作用于湿声，干声由 IR 的第 0 个样本原样承担）
        foreach (var b in toneL) wl = b.Process(wl);
        foreach (var b in toneR) wr = b.Process(wr);

        wetL = wl;
        wetR = wr;
    }
}

/// <summary>32-bit float 立体声 WAV 写出（Equalizer APO Convolution 可直接读取）。</summary>
public static class WavWriter
{
    public static void WriteStereoFloat(string path, float[] left, float[] right, int sampleRate)
    {
        int n = left.Length;
        int dataLen = n * 2 * 4;

        // 先在内存里拼出完整文件，再一次性原子替换：
        // 写到一半崩溃留下半个 WAV 的话，Convolution 会加载失败。
        using var ms = new MemoryStream(44 + dataLen);
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataLen);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)3);            // WAVE_FORMAT_IEEE_FLOAT
            bw.Write((short)2);            // stereo
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2 * 4);  // byte rate
            bw.Write((short)(2 * 4));      // block align
            bw.Write((short)32);           // bits per sample
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(dataLen);
            for (int i = 0; i < n; i++) { bw.Write(left[i]); bw.Write(right[i]); }
        }

        FileUtil.WriteAllBytesAtomic(path, ms.ToArray());
    }
}

/// <summary>把混响渲染成卷积 IR（干声冲激 + 湿声响应），供 Equalizer APO Convolution 使用。</summary>
public static class IrRenderer
{
    public const int DefaultSampleRate = 48000;

    public static int IrLength(double fs, EffectsParams p)
    {
        double sec = Math.Max(0, p.ReverbPredelayMs) / 1000.0 + Math.Max(0.2, p.ReverbDecaySec) * 1.25;
        sec = Math.Clamp(sec, 1.0, 8.0);
        return (int)(fs * sec);
    }

    public static void Render(float[] L, float[] R, double fs, EffectsParams p)
    {
        var rv = new Reverb(fs, p);
        double dryGain = Db.ToLin(p.ReverbDryDb);
        int len = L.Length;
        for (int i = 0; i < len; i++)
        {
            double imp = (i == 0) ? 1.0 : 0.0;
            rv.ProcessWet(imp, imp, out var wL, out var wR);
            L[i] = (float)(imp * dryGain + wL);
            R[i] = (float)(imp * dryGain + wR);
        }
    }
}
