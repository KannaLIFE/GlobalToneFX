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
/// 本仓库**不包含任何预设数据**：预设参数属于其原始软件厂商，随仓库分发不合适。
/// 使用者需要在自己机器上运行一次 <c>--extract-presets</c>（或 <c>--watch-presets</c>，
/// 或界面上的「提取预设」按钮）生成本地文件，这里再把它读进来。
///
/// 也就是说：程序本体只有「处理」能力，预设永远是使用者本机运行时产生的数据。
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
    /// 只从本地提取文件载入。没有内置回退——仓库里没有预设数据。
    /// </summary>
    public static bool Reload()
    {
        LastError = "";
        Missing = false;
        Eq = Array.Empty<EqPreset>();
        Env = Array.Empty<EnvPreset>();

        if (!File.Exists(FilePath))
        {
            Missing = true;
            LastError = "找不到预设文件";
            return false;
        }

        try
        {
            if (!LoadFrom(File.ReadAllText(FilePath, Encoding.UTF8)))
            {
                LastError = Path.GetFileName(FilePath) + " 内没有可用的预设条目";
                return false;
            }
        }
        catch (Exception ex)
        {
            LastError = Path.GetFileName(FilePath) + ": " + ex.Message;
            return false;
        }

        return true;
    }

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
