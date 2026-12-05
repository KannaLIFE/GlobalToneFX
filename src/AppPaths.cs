using System;
using System.IO;

namespace GlobalToneFX;

/// <summary>应用数据目录与关键文件路径（全部用户级，无需管理员）。</summary>
public static class AppPaths
{
    // 用 CommonDocuments(C:\Users\Public\Documents) —— 纯 ASCII 路径、免管理员、音频服务可读，
    // 避免中文用户目录名导致 Equalizer APO 解析 Include/Convolution 路径失败。
    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "GlobalToneFX");

    public static string ParamsFile => Path.Combine(DataDir, "params.json");
    public static string LiveConfigFile => Path.Combine(DataDir, "apo_live.txt");
    public static string ReverbIrFile => Path.Combine(DataDir, "reverb_ir.wav");
    public static string CliResultFile => Path.Combine(DataDir, "cli_result.txt");
    public static string LogFile => Path.Combine(DataDir, "app.log");
    public static string UserPresetsFile => Path.Combine(DataDir, "user_presets.json");

    public static void Ensure() => Directory.CreateDirectory(DataDir);
}
