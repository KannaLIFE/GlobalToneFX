using System;
using System.IO;
using System.Text;

namespace GlobalToneFX;

/// <summary>
/// 极简日志。
///
/// 为什么需要：这是个托盘程序——没有控制台，出错也不弹窗，`catch { }` 之外的痕迹一点不剩。
/// 用户看到的现象只有「调了没反应」，而真正的原因（写配置失败、IR 渲染抛异常、APO 没装）
/// 全部躺在内存里丢了。这里把所有异常落到数据目录的 app.log，托盘菜单和面板都能直接打开。
///
/// 只记事件（启动、载入来源、接入状态、失败原因），不记每次滑杆拖动，
/// 免得日志把磁盘刷满。
/// </summary>
public static class Log
{
    /// <summary>超过这个大小就滚一份 app.old.log（只保留一份历史）。</summary>
    const long MaxBytes = 256 * 1024;

    static readonly object gate = new object();

    public static string FilePath => AppPaths.LogFile;

    public static bool Exists { get { try { return File.Exists(FilePath); } catch { return false; } } }

    public static void Info(string message) => Append("INFO ", message);
    public static void Warn(string message) => Append("WARN ", message);

    public static void Error(string where, Exception ex)
    {
        var detail = ex == null ? "(null)" : ex.GetType().Name + ": " + ex.Message;
        if (ex != null && ex.InnerException != null) detail += " <- " + ex.InnerException.Message;
        Append("ERROR", where + ": " + detail);
    }

    public static void Error(string where, string message) => Append("ERROR", where + ": " + message);

    static void Append(string level, string message)
    {
        try
        {
            lock (gate)
            {
                AppPaths.Ensure();
                Rotate();
                File.AppendAllText(FilePath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + message + "\r\n",
                    new UTF8Encoding(false));
            }
        }
        catch
        {
            // 记日志本身失败绝不能再抛出去
        }
    }

    static void Rotate()
    {
        try
        {
            var fi = new FileInfo(FilePath);
            if (!fi.Exists || fi.Length <= MaxBytes) return;

            var old = Path.Combine(AppPaths.DataDir, "app.old.log");
            try { if (File.Exists(old)) File.Delete(old); } catch { }
            try { File.Move(FilePath, old); } catch { }
        }
        catch { }
    }

    /// <summary>读最后若干行（界面里内嵌显示用）。</summary>
    public static string Tail(int lines)
    {
        try
        {
            if (!File.Exists(FilePath)) return "";
            var all = File.ReadAllLines(FilePath);
            int from = Math.Max(0, all.Length - Math.Max(1, lines));
            var sb = new StringBuilder();
            for (int i = from; i < all.Length; i++) sb.AppendLine(all[i]);
            return sb.ToString();
        }
        catch (Exception ex)
        {
            return "(读取日志失败: " + ex.Message + ")";
        }
    }
}
