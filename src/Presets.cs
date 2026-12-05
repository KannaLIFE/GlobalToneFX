using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace GlobalToneFX;

/// <summary>
/// 预设库加载器。
///
/// 两条来源，优先级从高到低：
///   1. 使用者自己提取出来的 presets_extracted.json（数据目录下）
///   2. 随程序内置的 presets.json（嵌入资源）—— 保证下载即用
///
/// 内置那份是音效**参数**（10 段增益、混响时长这类数值），不含任何厂商的程序文件、
/// 界面素材或音频资源；混响由本项目自己合成，不是任何第三方的算法实现。
///
/// 文件路径：数据目录下 presets_extracted.json
/// 结构：
/// {
///   "eqFreqs": [ ... 10 个频点 ... ],
///   "eqPresets":  [ { "name": "...", "gains": [10 个数], "bass": 0, "treble": 0 }, ... ],
///   "envPresets": [ { "name": "...", "decaySec": 4.5, "predelayMs": 50, ...,
///                     "tc": [ { "curve":0, "freq":200, "gainDb":-4, "q":1 }, ... ] }, ... ]
/// }
/// </summary>
public static class Presets
{
    public sealed class EqPreset
    {
        public string Name = "";
        public double[] Gains = new double[10];
        public double Bass, Treble;
        public bool BtOn;
    }

    public sealed class EnvPreset
    {
        public string Name = "";
        public double PreDelayMs, DecaySec, HfDamping, Density, RShape, Diffusion, SWidth;
        public double ErPattern, ErRsize, ErSdelay;
        public double DryDb, ErDb, WetDb;
        public EffectsParams.TcBand[] Tc = Array.Empty<EffectsParams.TcBand>();
    }

    public static EqPreset[] Eq { get; private set; } = Array.Empty<EqPreset>();
    public static EnvPreset[] Env { get; private set; } = Array.Empty<EnvPreset>();

    /// <summary>最近一次加载的错误（空字符串表示成功）。</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>预设文件还不存在（还没提取过），区别于「文件坏了」。</summary>
    public static bool Missing { get; private set; }

    public static bool Loaded => Eq.Length > 0 || Env.Length > 0;

    /// <summary>预设文件路径（与提取工具输出位置一致）。</summary>
    public static string FilePath => Path.Combine(AppPaths.DataDir, "presets_extracted.json");

    public static string[] EqNames => Eq.Select(e => e.Name).ToArray();
    public static string[] EnvNames => Env.Select(e => e.Name).ToArray();

    public static EnvPreset EnvByName(string name) => Env.FirstOrDefault(e => e.Name == name);

    /// <summary>
    /// 优先用本地提取文件，没有（或坏了）就用内置的。
    /// </summary>
    public static bool Reload()
    {
        LastError = "";
        Missing = false;
        Source = "";
        Eq = Array.Empty<EqPreset>();
        Env = Array.Empty<EnvPreset>();

        // 1) 使用者自己提取出来的，优先
        if (File.Exists(FilePath))
        {
            try
            {
                if (LoadFrom(File.ReadAllText(FilePath, Encoding.UTF8)))
                {
                    Source = FilePath;
                    return true;
                }
                LastError = Path.GetFileName(FilePath) + " 内没有可用的预设条目";
            }
            catch (Exception ex)
            {
                LastError = Path.GetFileName(FilePath) + ": " + ex.Message;
            }
        }
        else
        {
            Missing = true;
        }

        // 2) 回退到内置资源
        try
        {
            var asm = typeof(Presets).Assembly;
            using var stream = asm.GetManifestResourceStream(EmbeddedName);
            if (stream != null)
            {
                using var sr = new StreamReader(stream, Encoding.UTF8);
                if (LoadFrom(sr.ReadToEnd()))
                {
                    Source = BuiltInLabel;
                    return true;
                }
                LastError = "内置预设内没有可用的条目";
            }
            else
            {
                LastError = "内置预设资源缺失（" + EmbeddedName + "）";
            }
        }
        catch (Exception ex)
        {
            LastError = "内置预设读取失败: " + ex.Message;
        }

        return false;
    }

    const string EmbeddedName = "GlobalToneFX.presets.json";
    const string BuiltInLabel = "内置";

    /// <summary>当前预设来源：本地文件路径，或「内置」。</summary>
    public static string Source { get; private set; } = "";

    /// <summary>是否用的是内置那一份。</summary>
    public static bool IsBuiltIn => Source == BuiltInLabel;

    static bool LoadFrom(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var eqList = new List<EqPreset>();
        if (root.TryGetProperty("eqPresets", out var eqs) && eqs.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in eqs.EnumerateArray())
            {
                var p = new EqPreset { Name = Str(e, "name") };
                if (e.TryGetProperty("gains", out var g) && g.ValueKind == JsonValueKind.Array)
                {
                    var buf = new double[10];
                    int i = 0;
                    foreach (var v in g.EnumerateArray())
                        if (i < 10 && v.ValueKind == JsonValueKind.Number) buf[i++] = v.GetDouble();
                    p.Gains = buf;
                }
                p.Bass = Num(e, "bass");
                p.Treble = Num(e, "treble");
                p.BtOn = e.TryGetProperty("btOn", out var bt) && bt.ValueKind == JsonValueKind.True;
                if (!string.IsNullOrEmpty(p.Name)) eqList.Add(p);
            }
        }

        var envList = new List<EnvPreset>();
        if (root.TryGetProperty("envPresets", out var envs) && envs.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in envs.EnumerateArray())
            {
                var p = new EnvPreset
                {
                    Name = Str(e, "name"),
                    PreDelayMs = Num(e, "predelayMs"),
                    DecaySec = Num(e, "decaySec"),
                    HfDamping = Num(e, "hfDamping"),
                    Density = Num(e, "density"),
                    RShape = Num(e, "rshape"),
                    Diffusion = Num(e, "diffusion"),
                    SWidth = Num(e, "stereoWidth"),
                    ErPattern = Num(e, "erPattern"),
                    ErRsize = Num(e, "erRsize"),
                    ErSdelay = Num(e, "erSdelay"),
                    DryDb = Num(e, "dryDb"),
                    ErDb = Num(e, "erDb"),
                    WetDb = Num(e, "wetDb"),
                };

                if (e.TryGetProperty("tc", out var tc) && tc.ValueKind == JsonValueKind.Array)
                {
                    var bands = new List<EffectsParams.TcBand>();
                    foreach (var b in tc.EnumerateArray())
                    {
                        bands.Add(new EffectsParams.TcBand
                        {
                            Curve = (int)Num(b, "curve"),
                            Freq = Num(b, "freq"),
                            GainDb = Num(b, "gainDb"),
                            Q = Num(b, "q"),
                        });
                    }
                    p.Tc = bands.ToArray();
                }

                if (!string.IsNullOrEmpty(p.Name)) envList.Add(p);
            }
        }

        if (eqList.Count == 0 && envList.Count == 0) return false;

        Eq = eqList.ToArray();
        Env = envList.ToArray();
        return true;
    }

    static string Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";

    static double Num(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
}
