using System;
using System.IO;
using System.Text;

namespace GlobalToneFX;

/// <summary>命令行输出：同时写内存与（若已挂载）控制台，Flush 时落盘。</summary>
public static class Cli
{
    static readonly StringBuilder sb = new StringBuilder();

    public static void Write(string s) { sb.Append(s); try { Console.Write(s); } catch { } }
    public static void WriteLine(string s) { sb.AppendLine(s); try { Console.WriteLine(s); } catch { } }
    public static void WriteLine() { sb.AppendLine(); try { Console.WriteLine(); } catch { } }

    public static void Flush()
    {
        try { AppPaths.Ensure(); File.WriteAllText(AppPaths.CliResultFile, sb.ToString()); } catch { }
    }
}
