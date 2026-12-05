using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GlobalToneFX;

/// <summary>
/// 把本程序接入 Equalizer APO —— 在它的 config.txt 末尾加一行 Include。
///
/// 为什么需要：装完 Equalizer APO 之后，它只认自己目录下那份 config.txt。
/// 不写这一行，本程序生成的配置永远不会被读取，用户会觉得「装了没效果」。
/// 手动去 Program Files 里改文件对大多数人是个门槛，所以这里代劳。
///
/// 写入 Program Files 需要管理员权限：GUI 里点按钮时会用 runas 重跑自己（--link-apo）。
/// </summary>
public static class ApoLinker
{
    public static string ApoConfigDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EqualizerAPO", "config");

    public static string ApoConfigFile => Path.Combine(ApoConfigDir, "config.txt");

    /// <summary>机器上装没装 Equalizer APO。</summary>
    public static bool Installed => File.Exists(ApoConfigFile);

    /// <summary>要写进去的那一行。</summary>
    public static string IncludeLine => "Include: " + AppPaths.LiveConfigFile;

    /// <summary>config.txt 里是不是已经有指向我们的那一行。</summary>
    public static bool IsLinked()
    {
        try
        {
            if (!File.Exists(ApoConfigFile)) return false;
            foreach (var line in File.ReadAllLines(ApoConfigFile))
                if (IsOurInclude(line)) return true;
            return false;
        }
        catch { return false; }
    }

    static bool IsOurInclude(string line)
    {
        var t = (line ?? "").Trim();
        if (!t.StartsWith("Include", StringComparison.OrdinalIgnoreCase)) return false;

        int colon = t.IndexOf(':');
        if (colon < 0) return false;

        var p = t.Substring(colon + 1).Trim().Trim('"');
        if (p.Length == 0) return false;

        try
        {
            return string.Equals(Path.GetFullPath(p), Path.GetFullPath(AppPaths.LiveConfigFile),
                                 StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// 写入 Include 行。返回 0 = 已接入（或本来就有），1 = 无权限/写失败，2 = 没装 Equalizer APO。
    /// </summary>
    public static int Link()
    {
        try
        {
            if (!Installed)
            {
                Log.Warn("ApoLinker.Link: 未找到 " + ApoConfigFile);
                return 2;
            }
            if (IsLinked())
            {
                Log.Info("ApoLinker.Link: 已接入，无需重复写入");
                return 0;
            }

            var lines = new List<string>(File.ReadAllLines(ApoConfigFile));
            // 去掉末尾空行，视觉上干净一点
            while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);

            lines.Add("");
            lines.Add("# GlobalToneFX");
            lines.Add(IncludeLine);
            lines.Add("");

            FileUtil.WriteAllTextAtomic(ApoConfigFile,
                string.Join("\r\n", lines) + "\r\n",
                new UTF8Encoding(false));

            if (IsLinked())
            {
                Log.Info("ApoLinker.Link: 已写入 " + IncludeLine);
                return 0;
            }

            Log.Error("ApoLinker.Link", "写入后仍然读不到 Include 行");
            return 1;
        }
        catch (Exception ex)
        {
            Log.Error("ApoLinker.Link", ex);
            return 1;
        }
    }

    /// <summary>
    /// 把 Include 行删掉（卸载时用）。返回 0 = 已移除（或本来就没接），1 = 写失败，2 = 没装 APO。
    /// </summary>
    public static int Unlink()
    {
        try
        {
            if (!Installed)
            {
                Log.Warn("ApoLinker.Unlink: 未找到 " + ApoConfigFile);
                return 2;
            }
            if (!IsLinked())
            {
                Log.Info("ApoLinker.Unlink: 本来就没接入");
                return 0;
            }

            var kept = new List<string>();
            foreach (var line in File.ReadAllLines(ApoConfigFile))
            {
                if (IsOurInclude(line)) continue;
                if (line.Trim().Equals("# GlobalToneFX", StringComparison.OrdinalIgnoreCase)) continue;
                kept.Add(line);
            }
            while (kept.Count > 0 && kept[kept.Count - 1].Trim().Length == 0) kept.RemoveAt(kept.Count - 1);

            FileUtil.WriteAllTextAtomic(ApoConfigFile,
                kept.Count == 0 ? "" : string.Join("\r\n", kept) + "\r\n",
                new UTF8Encoding(false));

            if (!IsLinked())
            {
                Log.Info("ApoLinker.Unlink: 已从 config.txt 移除");
                return 0;
            }

            Log.Error("ApoLinker.Unlink", "写入后仍然能读到 Include 行");
            return 1;
        }
        catch (Exception ex)
        {
            Log.Error("ApoLinker.Unlink", ex);
            return 1;
        }
    }
}
