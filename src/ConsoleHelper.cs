using System;
using System.Runtime.InteropServices;

namespace GlobalToneFX;

/// <summary>让 WinExe 在命令行模式下把输出接到调用方控制台。</summary>
public static class ConsoleHelper
{
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")]
    static extern bool AllocConsole();

    public static void Attach()
    {
        if (!AttachConsole(-1)) AllocConsole();
    }
}
