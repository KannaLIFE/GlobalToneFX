using System;
using System.IO;
using System.Text;
using System.Threading;

namespace GlobalToneFX;

/// <summary>
/// 原子写文件：先写同目录下的临时文件，落盘后再整体替换。
///
/// 为什么必须这样：配置文件会被音频引擎持续读取。如果直接用 File.WriteAllText 覆盖，
/// 一旦在写入中途崩溃或断电，磁盘上留下的是**半截文件**，Equalizer APO 解析失败会让
/// 整台机器没有声音——而且用户根本不会想到是这个原因。
///
/// 原子替换保证任何时刻磁盘上都是一个完整版本：要么旧的，要么新的。
/// </summary>
public static class FileUtil
{
    public static void WriteAllTextAtomic(string path, string content, Encoding encoding = null)
    {
        encoding ??= new UTF8Encoding(false);
        WriteAllBytesAtomic(path, encoding.GetBytes(content));
    }

    public static void WriteAllBytesAtomic(string path, byte[] data)
    {
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string tmp = full + ".tmp";

        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(data, 0, data.Length);
            fs.Flush(true);   // 先把数据真正写到磁盘，再换名
        }

        // 同一卷上 File.Move(overwrite) 是原子替换。
        // 音频服务偶尔正开着这个文件，替换会短暂失败，所以重试几次。
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(tmp, full, true);
                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(40);
            }
            catch
            {
                try { File.Delete(tmp); } catch { }
                throw;
            }
        }
    }
}
