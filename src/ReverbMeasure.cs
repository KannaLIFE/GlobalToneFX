using System;
using System.Text;

namespace GlobalToneFX;

/// <summary>
/// 混响 IR 的客观测量：用 Schroeder 反向积分（EDC）求 T10/T20/T30，
/// 并做倍频程分频段测量，用来核对渲染出的 T60 是否等于参数里的 dtime。
///
/// 用法：GlobalToneFX.exe --measure-reverb [可选：dtime 秒数]
/// </summary>
public static class ReverbMeasure
{
    static readonly double[] OctaveBands = { 125, 250, 500, 1000, 2000, 4000, 8000 };

    public static int Run(string[] args)
    {
        double fs = IrRenderer.DefaultSampleRate;
        var p = EffectsParams.Load();

        // 用法：--measure-reverb [dtime秒] [hfdamping]
        if (args != null && args.Length > 1)
        {
            if (!double.TryParse(args[1], System.Globalization.NumberStyles.Float,
                                 System.Globalization.CultureInfo.InvariantCulture, out var d) || d <= 0)
            {
                Cli.WriteLine("dtime 参数无效: " + args[1]);
                return 1;
            }
            p.ReverbDecaySec = d;
        }
        if (args != null && args.Length > 2)
        {
            if (!double.TryParse(args[2], System.Globalization.NumberStyles.Float,
                                 System.Globalization.CultureInfo.InvariantCulture, out var h) || h < 0)
            {
                Cli.WriteLine("hfdamping 参数无效: " + args[2]);
                return 1;
            }
            p.ReverbHfDamping = h;
        }

        int irLen = IrRenderer.IrLength(fs, p);
        var L = new float[irLen];
        var R = new float[irLen];
        IrRenderer.Render(L, R, fs, p);

        Cli.WriteLine("=== 混响 IR 衰减实测（Schroeder 反向积分 EDC）===");
        Cli.WriteLine($"采样率   {fs} Hz");
        Cli.WriteLine($"IR 长度  {irLen} 采样 ({irLen / fs:0.000} s)");
        Cli.WriteLine($"参数     dtime={p.ReverbDecaySec:0.##} s  pdelay={p.ReverbPredelayMs:0.##} ms  " +
                     $"hfdamping={p.ReverbHfDamping:0.##}  density={p.ReverbDensity:0.##}  " +
                     $"diffusion={p.ReverbDiffusion:0.##}  swidth={p.ReverbStereoWidth:0.##}");
        Cli.WriteLine($"输出     ol.dry={p.ReverbDryDb:0.##} dB  ol.er={p.ReverbErDb:0.##} dB  ol.rvb={p.ReverbWetDb:0.##} dB");
        Cli.WriteLine();

        // 干声冲激单独占第 0 个样本，测衰减时必须剔除，否则 EDC 的起点被它污染
        var mono = new double[irLen];
        for (int i = 1; i < irLen; i++) mono[i] = (L[i] + R[i]) * 0.5;

        // ---------- 宽带 ----------
        Cli.WriteLine("--- 宽带（全频段）---");
        PrintFits(mono, fs, p.ReverbDecaySec);
        Cli.WriteLine();
        PrintEnvelope(mono, fs);
        Cli.WriteLine();

        // ---------- 分频段 ----------
        Cli.WriteLine("--- 倍频程分频段（T30）---");
        Cli.WriteLine("  频段       T30      与 dtime 之比");
        var bandT30 = new double[OctaveBands.Length];
        for (int b = 0; b < OctaveBands.Length; b++)
        {
            double f = OctaveBands[b];
            var bp = Biquad.BandPass(fs, f, 1.41);
            var bp2 = Biquad.BandPass(fs, f, 1.41);
            var band = new double[irLen];
            for (int i = 0; i < irLen; i++) band[i] = bp2.Process(bp.Process(mono[i]));
            double t30 = FitT30(band, fs, out _, out _, out _);
            bandT30[b] = t30;
            string ratio = double.IsNaN(t30) ? "   —" : $"{t30 / p.ReverbDecaySec,6:0.00}x";
            Cli.WriteLine($"  {f,5} Hz   {(double.IsNaN(t30) ? "  n/a" : t30.ToString("0.00") + " s"),8}   {ratio}");
        }
        Cli.WriteLine();

        // 中频（500 Hz / 1 kHz / 2 kHz）才是「混响时长」的知觉主体，
        // 宽带 EDC 会被高频成分按 hfdamping 拖低，不能单独当判据。
        double midSum = 0; int midCnt = 0;
        for (int b = 0; b < OctaveBands.Length; b++)
            if (OctaveBands[b] >= 500 && OctaveBands[b] <= 2000 && !double.IsNaN(bandT30[b]))
            { midSum += bandT30[b]; midCnt++; }
        double midAvg = midCnt > 0 ? midSum / midCnt : double.NaN;

        Cli.WriteLine("--- 结论 ---");
        if (!double.IsNaN(midAvg))
        {
            double r = midAvg / p.ReverbDecaySec;
            Cli.WriteLine($"  中频 T30 均值(500/1k/2k) = {midAvg:0.00} s  →  {r:0.00}x dtime  " +
                         $"{(Math.Abs(r - 1) < 0.08 ? "通过" : "不通过")}");
        }
        Cli.WriteLine("  宽带 T30 会低于 dtime，这是 hfdamping 让高频先散的自然结果，不是错误。");
        Cli.WriteLine("  hfdamping=0 时宽带应回到 1.00x（纯结构衰减是否正确的对照实验）。");
        return 0;
    }

    /// <summary>求 EDC 上 -5→-35 dB 的斜率，外推整 60 dB 得 T30。</summary>
    static double FitT30(double[] x, double fs, out double t5, out double t35, out double slopeDbPerSec)
    {
        t5 = t35 = double.NaN; slopeDbPerSec = double.NaN;

        // Schroeder 反向积分
        int n = x.Length;
        var edc = new double[n];
        double acc = 0;
        for (int i = n - 1; i >= 0; i--) { acc += x[i] * x[i]; edc[i] = acc; }
        if (acc <= 0) return double.NaN;

        double refE = edc[0];
        int i5 = -1, i35 = -1;
        for (int i = 0; i < n; i++)
        {
            double db = 10 * Math.Log10(Math.Max(edc[i] / refE, 1e-300));
            if (i5 < 0 && db <= -5) i5 = i;
            if (i35 < 0 && db <= -35) { i35 = i; break; }
        }
        if (i5 < 0 || i35 < 0 || i35 <= i5) return double.NaN;

        t5 = i5 / fs;
        t35 = i35 / fs;
        double db5 = 10 * Math.Log10(Math.Max(edc[i5] / refE, 1e-300));
        double db35 = 10 * Math.Log10(Math.Max(edc[i35] / refE, 1e-300));
        slopeDbPerSec = (db35 - db5) / (t35 - t5);
        return -60.0 / slopeDbPerSec;
    }

    static void PrintFits(double[] x, double fs, double dtime)
    {
        double t5, t35, slope;
        double t30 = FitT30(x, fs, out t5, out t35, out slope);
        if (double.IsNaN(t30))
        {
            Cli.WriteLine("  EDC 未能在 -5..-35 dB 区间内完成拟合（尾太短或全是零）");
            return;
        }
        double t20v = FitRange(x, fs, -5, -25);
        double t10v = FitRange(x, fs, -5, -15);

        Cli.WriteLine($"  T10  (-5..-15 dB)  {(double.IsNaN(t10v) ? "n/a" : t10v.ToString("0.00") + " s")}");
        Cli.WriteLine($"  T20  (-5..-25 dB)  {(double.IsNaN(t20v) ? "n/a" : t20v.ToString("0.00") + " s")}");
        Cli.WriteLine($"  T30  (-5..-35 dB)  {t30:0.00} s");
        Cli.WriteLine($"  斜率 {slope:0.0} dB/s   -5dB@{t5 * 1000:0} ms  -35dB@{t35 * 1000:0} ms");
        Cli.WriteLine($"  目标 dtime {dtime:0.##} s  →  T30/dtime = {t30 / dtime:0.00}x  " +
                     $"{(Math.Abs(t30 / dtime - 1) < 0.15 ? "OK" : "偏差过大")}");
    }

    static double FitRange(double[] x, double fs, double fromDb, double toDb)
    {
        int n = x.Length;
        double acc = 0; for (int i = 0; i < n; i++) acc += x[i] * x[i];
        if (acc <= 0) return double.NaN;
        double run = acc;
        double t0 = double.NaN, t1 = double.NaN, d0 = 0, d1 = 0;
        for (int i = 0; i < n; i++)
        {
            double db = 10 * Math.Log10(Math.Max(run / acc, 1e-300));
            if (double.IsNaN(t0) && db <= fromDb) { t0 = i / fs; d0 = db; }
            if (double.IsNaN(t1) && db <= toDb) { t1 = i / fs; d1 = db; break; }
            run -= x[i] * x[i];
        }
        if (double.IsNaN(t0) || double.IsNaN(t1) || t1 <= t0) return double.NaN;
        return -60.0 / ((d1 - d0) / (t1 - t0));
    }

    static void PrintEnvelope(double[] x, double fs)
    {
        Cli.WriteLine("--- 包络（每 10 ms 窗口峰值，相对全 IR 峰值）---");
        int win = (int)(fs / 100);
        double peak = 0;
        for (int i = 0; i < x.Length; i++) peak = Math.Max(peak, Math.Abs(x[i]));
        if (peak <= 0) { Cli.WriteLine("  全零"); return; }

        var sb = new StringBuilder();
        double[] marks = { 0.02, 0.05, 0.1, 0.2, 0.5, 1.0, 2.0, 3.0, 4.0, 5.0 };
        foreach (var m in marks)
        {
            int c = (int)(m * fs);
            if (c >= x.Length) break;
            int a = Math.Max(1, c - win / 2), b = Math.Min(x.Length - 1, c + win / 2);
            double w = 0;
            for (int i = a; i <= b; i++) w = Math.Max(w, Math.Abs(x[i]));
            double db = 20 * Math.Log10(Math.Max(w / peak, 1e-9));
            sb.Append($"  {m,5:0.00}s {db,7:0.0} dB\n");
        }
        Cli.Write(sb.ToString());
    }
}
