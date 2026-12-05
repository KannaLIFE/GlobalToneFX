using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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

    /// <summary>使用者自己「保存当前为预设…」存下来的那一份，与上面两份合并显示。</summary>
    public static string UserFilePath => AppPaths.UserPresetsFile;

    /// <summary>合并进来的自定义预设条数（0 表示没有）。</summary>
    public static int UserEqCount { get; private set; }
    public static int UserEnvCount { get; private set; }

    public static string[] EqNames => Eq.Select(e => e.Name).ToArray();
    public static string[] EnvNames => Env.Select(e => e.Name).ToArray();

    public static EnvPreset EnvByName(string name) => Env.FirstOrDefault(e => e.Name == name);

    /// <summary>
    /// 先按「本地提取文件 > 内置资源」载入基础预设，再把自定义预设合并进来。
    /// </summary>
    public static bool Reload()
    {
        bool ok = LoadBase();
        MergeUser();
        return ok || Eq.Length > 0 || Env.Length > 0;
    }

    /// <summary>
    /// 优先用本地提取文件，没有（或坏了）就用内置的。
    /// </summary>
    static bool LoadBase()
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
                    Log.Info("Presets: 载入本地提取文件，均衡器 " + Eq.Length + " / 环境音效 " + Env.Length);
                    return true;
                }
                LastError = Path.GetFileName(FilePath) + " 内没有可用的预设条目";
                Log.Warn("Presets: " + LastError);
            }
            catch (Exception ex)
            {
                LastError = Path.GetFileName(FilePath) + ": " + ex.Message;
                Log.Error("Presets: 读取本地提取文件失败", ex);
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
                    Log.Info("Presets: 载入内置预设，均衡器 " + Eq.Length + " / 环境音效 " + Env.Length);
                    return true;
                }
                LastError = "内置预设内没有可用的条目";
                Log.Warn("Presets: " + LastError);
            }
            else
            {
                LastError = "内置预设资源缺失（" + EmbeddedName + "）";
                Log.Error("Presets", LastError);
            }
        }
        catch (Exception ex)
        {
            LastError = "内置预设读取失败: " + ex.Message;
            Log.Error("Presets: 内置预设读取失败", ex);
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
                var p = ReadEq(e);
                if (p != null) eqList.Add(p);
            }
        }

        var envList = new List<EnvPreset>();
        if (root.TryGetProperty("envPresets", out var envs) && envs.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in envs.EnumerateArray())
            {
                var p = ReadEnv(e);
                if (p != null) envList.Add(p);
            }
        }

        if (eqList.Count == 0 && envList.Count == 0) return false;

        Eq = eqList.ToArray();
        Env = envList.ToArray();
        return true;
    }

    static EqPreset ReadEq(JsonElement e)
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
        return string.IsNullOrEmpty(p.Name) ? null : p;
    }

    static EnvPreset ReadEnv(JsonElement e)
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

        return string.IsNullOrEmpty(p.Name) ? null : p;
    }

    /// <summary>
    /// 把 user_presets.json 里的条目并进列表：同名覆盖，其余追加到末尾。
    /// 读坏了不影响基础预设，只记一条日志。
    /// </summary>
    static void MergeUser()
    {
        UserEqCount = 0;
        UserEnvCount = 0;
        try
        {
            if (!File.Exists(UserFilePath)) return;

            using var doc = JsonDocument.Parse(File.ReadAllText(UserFilePath, Encoding.UTF8));
            var root = doc.RootElement;

            var eq = new List<EqPreset>(Eq);
            if (root.TryGetProperty("eqPresets", out var eqs) && eqs.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in eqs.EnumerateArray())
                {
                    var p = ReadEq(e);
                    if (p == null) continue;
                    eq.RemoveAll(x => x.Name == p.Name);
                    eq.Add(p);
                    UserEqCount++;
                }
            }

            var env = new List<EnvPreset>(Env);
            if (root.TryGetProperty("envPresets", out var envs) && envs.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in envs.EnumerateArray())
                {
                    var p = ReadEnv(e);
                    if (p == null) continue;
                    env.RemoveAll(x => x.Name == p.Name);
                    env.Add(p);
                    UserEnvCount++;
                }
            }

            Eq = eq.ToArray();
            Env = env.ToArray();
        }
        catch (Exception ex)
        {
            Log.Error("Presets.MergeUser", ex);
        }
    }

    /// <summary>
    /// 把当前参数存成一个自定义预设（均衡器 + 环境音效各一条，同名）。
    /// 存进数据目录的 user_presets.json，与提取/内置两份并列显示。
    /// </summary>
    public static bool SaveUserPreset(string name, EffectsParams p, out string error)
    {
        error = "";
        name = (name ?? "").Trim();
        if (name.Length == 0) { error = "名字不能为空"; return false; }
        if (name.Length > 24) name = name.Substring(0, 24);

        try
        {
            var doc = JsonNode.Parse("{}").AsObject();

            // 先读现有文件，把同名的旧条目去掉（其余保持原样，包括未知字段）
            if (File.Exists(UserFilePath))
            {
                try { doc = JsonNode.Parse(File.ReadAllText(UserFilePath, Encoding.UTF8)).AsObject(); }
                catch (Exception ex) { Log.Warn("Presets.SaveUserPreset: 旧文件读不了，重写一份 (" + ex.Message + ")"); }

                foreach (var key in new[] { "eqPresets", "envPresets" })
                {
                    if (doc[key] is JsonArray arr)
                    {
                        for (int i = arr.Count - 1; i >= 0; i--)
                        {
                            var n = arr[i]?["name"];
                            if (n != null && n.GetValue<string>() == name) arr.RemoveAt(i);
                        }
                    }
                }
            }

            doc["eqFreqs"] = new JsonArray(EffectsParams.EqFreqs.Select(f => (JsonNode)JsonValue.Create(f)).ToArray());

            var eqArr = doc["eqPresets"] as JsonArray ?? new JsonArray();
            var eqObj = new JsonObject
            {
                ["name"] = name,
                ["gains"] = new JsonArray(p.EqGains.Select(g => (JsonNode)JsonValue.Create(Math.Round(g, 2))).ToArray()),
                ["bass"] = JsonValue.Create(Math.Round(p.Bass, 2)),
                ["treble"] = JsonValue.Create(Math.Round(p.Treble, 2)),
                ["btOn"] = JsonValue.Create(Math.Abs(p.Bass) > 0.01 || Math.Abs(p.Treble) > 0.01),
            };
            eqArr.Add(eqObj);
            doc["eqPresets"] = eqArr;

            var envArr = doc["envPresets"] as JsonArray ?? new JsonArray();
            var tcArr = new JsonArray();
            foreach (var b in p.TcBands ?? Array.Empty<EffectsParams.TcBand>())
            {
                if (b == null) continue;
                tcArr.Add(new JsonObject
                {
                    ["curve"] = JsonValue.Create(b.Curve),
                    ["freq"] = JsonValue.Create(Math.Round(b.Freq, 1)),
                    ["gainDb"] = JsonValue.Create(Math.Round(b.GainDb, 2)),
                    ["q"] = JsonValue.Create(Math.Round(b.Q, 3)),
                });
            }
            envArr.Add(new JsonObject
            {
                ["name"] = name,
                ["predelayMs"] = JsonValue.Create(Math.Round(p.ReverbPredelayMs, 1)),
                ["decaySec"] = JsonValue.Create(Math.Round(p.ReverbDecaySec, 2)),
                ["hfDamping"] = JsonValue.Create(Math.Round(p.ReverbHfDamping, 2)),
                ["density"] = JsonValue.Create(Math.Round(p.ReverbDensity, 1)),
                ["rshape"] = JsonValue.Create(Math.Round(p.ReverbRShape, 1)),
                ["diffusion"] = JsonValue.Create(Math.Round(p.ReverbDiffusion, 1)),
                ["stereoWidth"] = JsonValue.Create(Math.Round(p.ReverbStereoWidth, 1)),
                ["dryDb"] = JsonValue.Create(Math.Round(p.ReverbDryDb, 2)),
                ["erDb"] = JsonValue.Create(Math.Round(p.ReverbErDb, 2)),
                ["wetDb"] = JsonValue.Create(Math.Round(p.ReverbWetDb, 2)),
                ["tc"] = tcArr,
            });
            doc["envPresets"] = envArr;

            var json = doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            FileUtil.WriteAllTextAtomic(UserFilePath, json, new UTF8Encoding(false));

            Log.Info("Presets.SaveUserPreset: " + name + " -> " + UserFilePath);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Presets.SaveUserPreset", ex);
            error = ex.Message;
            return false;
        }
    }


    static string Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";

    static double Num(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
}
