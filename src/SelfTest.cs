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

        Cli.WriteLine(fails == 0 ? "SELFTEST PASS" : "SELFTEST FAIL");
        return fails == 0 ? 0 : 1;
    }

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
