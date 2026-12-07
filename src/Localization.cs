using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GlobalToneFX;

/// <summary>
/// 界面多语言。只覆盖 UI 文案；命令行输出保持中文。
///
/// 语言优先级：命令行 --lang &gt; 本地设置文件 lang.txt &gt; 系统 UI 语言。
/// </summary>
public static class Loc
{
    /// <summary>当前语言："zh" 或 "en"。</summary>
    public static string Lang { get; private set; } = "zh";

    public static bool IsEnglish => Lang == "en";

    static string LangFile => Path.Combine(AppPaths.DataDir, "lang.txt");

    // key -> (中文, English)
    static readonly Dictionary<string, (string Zh, string En)> Map = new()
    {
        // 窗口 / 托盘
        ["app.title"] = ("GlobalToneFX 全局音效处理器", "GlobalToneFX — System-wide Audio Effects"),
        ["tray.open"] = ("打开控制面板", "Open Control Panel"),
        ["tray.autostart"] = ("开机自启", "Start with Windows"),
        ["tray.exit"] = ("退出", "Exit"),
        ["tray.language"] = ("语言 / Language", "Language / 语言"),
        ["tray.log"] = ("打开日志", "Open log"),
        ["tray.log.empty"] = ("还没有日志。程序目前没记下任何异常：", "No log yet — nothing has gone wrong so far:"),
        ["tray.uninstall"] = ("卸载 / 移除接入…", "Uninstall / Unhook…"),
        ["tray.uninstall.confirm"] = (
            "这会：关闭开机自启、把 Include 行从 Equalizer APO 的 config.txt 里移除、\n" +
            "并删除本程序在公共文档里生成的所有文件（配置、混响 IR、自定义预设、日志）。\n\n" +
            "之后把 exe 删掉即可。Equalizer APO 本身不受影响，需要的话请单独卸载。\n\n继续？",
            "This will: turn off start-with-Windows, remove the Include line from Equalizer APO's\n" +
            "config.txt, and delete every file this app generated under Public Documents\n" +
            "(config, reverb IR, custom presets, log).\n\n" +
            "After that just delete the exe. Equalizer APO itself is untouched — uninstall it separately if you like.\n\nContinue?"),
        ["tray.uninstall.done"] = (
            "已移除接入并清理数据。\n\n剩下的手工步骤：删掉 GlobalToneFX.exe。",
            "Unhooked and cleaned up.\n\nRemaining manual step: delete GlobalToneFX.exe."),

        // 总开关
        ["main.global"] = ("全局音效（取消勾选 = 旁路，用于 A/B 对比）",
                           "Global effects (unchecked = bypass, for A/B comparison)"),

        // 均衡器
        ["section.eq"] = ("均衡器（10 段，31Hz ~ 16kHz）", "Equalizer (10 bands, 31 Hz – 16 kHz)"),
        ["eq.enable"] = ("启用均衡器", "Enable equalizer"),
        ["preset.label"] = ("预设：", "Preset:"),
        ["preset.none"] = ("（未载入预设）", "(no presets loaded)"),
        ["preset.extract"] = ("从客户端更新…", "Update from client…"),
        ["preset.extract.confirm"] = (
            "将从本机已安装的播放器客户端里读取音效预设，读取结果会覆盖当前这份（原来的随时可以再取回来）。\n\n" +
            "提取时会弹出一个控制台窗口显示进度；如果自动点击不成功，请手动打开客户端的「音效」面板再试一次。\n\n继续？",
            "This reads the effect presets from the player client installed on this PC and replaces the current set.\n\n" +
            "A console window shows progress. If automatic clicking fails, open the client's sound-effect panel manually and retry.\n\nContinue?"),
        ["preset.builtin"] = ("内置（点右侧按钮可换成你自己客户端上的版本）",
                              "Built-in (use the button to switch to your own client's version)"),
        ["preset.extracting"] = ("正在提取，请在弹出的控制台窗口里看进度…",
                                 "Extracting — see the console window for progress…"),
        ["preset.ok"] = ("预设已载入：均衡器 {0} 个 / 环境音效 {1} 个。",
                         "Presets loaded: {0} equalizer / {1} environment."),
        ["preset.failed"] = ("预设载入失败：", "Failed to load presets: "),
        ["preset.save.button"] = ("保存当前为预设…", "Save current as preset…"),
        ["preset.save.title"] = ("保存预设", "Save preset"),
        ["preset.save.prompt"] = ("给当前这套参数起个名字（重名会覆盖）：",
                                  "Name this set of settings (an existing name is overwritten):"),
        ["preset.saved"] = ("已保存预设「{0}」，在均衡器和环境音效两个下拉里都能选到。",
                            "Saved preset \"{0}\"; it shows up in both presets lists."),
        ["preset.save.failed"] = ("保存失败：", "Could not save: "),

        // Equalizer APO 接入状态
        ["apo.missing"] = ("未检测到 Equalizer APO —— 它是全局音效的引擎，需要先安装（见 README 第 1 步）。",
                           "Equalizer APO was not found. It is the engine that applies these effects system-wide — install it first (see Step 1 in the README)."),
        ["apo.notlinked"] = ("Equalizer APO 还没接入 —— 不接入的话，这里调什么都没用。",
                             "Equalizer APO is not wired up yet — without this step, nothing you change here takes effect."),
        ["apo.link.button"] = ("一键接入（需管理员）", "Connect now (needs admin)"),
        ["apo.linking"] = ("正在请求管理员权限并写入配置…", "Requesting administrator rights and writing the config…"),
        ["apo.linked"] = ("已接入 Equalizer APO。", "Connected to Equalizer APO."),

        // 混响音调控制（rvb.tc 三段）
        ["section.rvb.tc"] = ("混响音调（三段）", "Reverb tone (3 bands)"),
        ["rvb.tc.note"] = ("低架 / 中峰 / 高架，只作用于混响湿声。选环境预设时会跟着变，手动拖过之后以你拖的为准；增益为 0 的那段不生效。",
                           "Low shelf / peaking / high shelf, applied to the reverb wet signal only. It follows the environment preset; once you move a slider your value wins. A band at 0 dB is skipped."),
        ["rvb.tc.low"] = ("低架", "Low shelf"),
        ["rvb.tc.mid"] = ("中峰", "Peak"),
        ["rvb.tc.high"] = ("高架", "High shelf"),

        // 增强音效
        ["section.se"] = ("增强音效", "Enhancement"),
        ["se.enable"] = ("启用增强音效", "Enable enhancement"),
        ["se.bass"] = ("低音", "Bass"),
        ["se.treble"] = ("高音", "Treble"),
        ["se.presence"] = ("环绕深度", "Presence"),

        // 环境音效
        ["section.rvb"] = ("环境音效（混响）", "Environment (reverb)"),
        ["rvb.enable"] = ("启用混响", "Enable reverb"),
        ["rvb.wet"] = ("混响音量", "Reverb level"),
        ["rvb.decay"] = ("混响时长", "Reverb decay"),

        // 按钮
        ["btn.apply"] = ("应用到全局", "Apply globally"),
        ["btn.restart"] = ("重启音频服务（需管理员）", "Restart audio service (admin)"),
        ["btn.reset"] = ("恢复默认参数", "Reset to defaults"),

        // 提示与状态
        ["hint.text"] = ("提示：选预设或调滑块后点「应用到全局」即时生效；万一没反应，再点「重启音频服务」。",
                         "Tip: pick a preset or move a slider, then click \"Apply globally\" — it applies immediately. If nothing changes, use \"Restart audio service\"."),
        ["status.applied"] = ("已写入配置", "Config written"),
        ["status.applied.reverb"] = ("并重建混响 IR。", ", reverb IR rebuilt."),
        ["status.applied.live"] = ("已即时生效。", "Applied immediately."),
        ["status.need.restart"] = ("没能通知 Equalizer APO 重载，请点「重启音频服务」生效。",
                                   "Could not notify Equalizer APO; click \"Restart audio service\" to apply."),
        ["status.failed"] = ("应用失败: ", "Apply failed: "),
        ["status.restarting"] = ("已请求重启音频服务，声音会断 1~2 秒后恢复。",
                                 "Audio service restart requested; sound drops for 1–2 s."),
        ["msg.elevation"] = ("已取消提权。请手动重启音频服务：任务管理器 → 服务 → Windows Audio → 重启。",
                             "Elevation cancelled. Restart manually: Task Manager → Services → Windows Audio → Restart."),
        ["msg.title"] = ("提示", "Notice"),
        ["status.se.note"] = ("  注：环绕深度/强度目前仅记录参数，全局端暂未映射（需立体声处理）。",
                              "  Note: presence is mapped to a 3 kHz shelf; stereo spread is not implemented."),
        ["status.presets"] = ("预设来源：", "Preset source: "),
    };

    public static string T(string key) =>
        Map.TryGetValue(key, out var v) ? (IsEnglish ? v.En : v.Zh) : key;

    /// <summary>带参数的格式化（强制 InvariantCulture，避免小数逗号）。</summary>
    public static string F(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(key), args);

    /// <summary>按优先级决定初始语言。</summary>
    public static void Init(string forced = null)
    {
        if (!string.IsNullOrWhiteSpace(forced))
        {
            Set(forced, persist: false);
            return;
        }

        try
        {
            if (File.Exists(LangFile))
            {
                var saved = File.ReadAllText(LangFile, Encoding.UTF8).Trim();
                if (saved == "zh" || saved == "en") { Lang = saved; return; }
            }
        }
        catch { }

        Lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh" : "en";
    }

    public static void Set(string lang, bool persist = true)
    {
        Lang = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";
        if (!persist) return;
        try
        {
            AppPaths.Ensure();
            File.WriteAllText(LangFile, Lang, new UTF8Encoding(false));
        }
        catch { }
    }

    public static void Toggle() => Set(IsEnglish ? "zh" : "en");
}
