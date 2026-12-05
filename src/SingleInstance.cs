using System;
using System.Threading;

namespace GlobalToneFX;

/// <summary>
/// 单实例保护：一个用户会话里只允许跑一个托盘实例。
///
/// 为什么需要：两个实例会同时往同一个 apo_live.txt 和 reverb_ir.wav 里写，
/// 也会出现两个托盘图标。开机自启 + 手动双击很容易撞上。
///
/// 做法：第二个实例不去抢资源，而是给已经运行的那个发一个信号，
/// 让它把面板亮出来，然后自己立刻退出——用户看到的就是「双击 = 打开面板」。
///
/// 只保护 GUI 模式。命令行（--selftest 之类）不碰这个锁，
/// 所以托盘程序运行期间照样能跑命令行。
/// </summary>
public static class SingleInstance
{
    const string MutexName = @"Local\GlobalToneFX.SingleInstance";
    const string ShowEventName = @"Local\GlobalToneFX.ShowPanel";

    static Mutex mutex;
    static EventWaitHandle showEvent;

    /// <summary>
    /// 抢占单实例锁。
    /// 返回 true = 本进程是唯一实例；返回 false = 已有实例在跑（并且已经通知它显示面板）。
    /// </summary>
    public static bool TryAcquire()
    {
        bool createdNew;
        mutex = new Mutex(true, MutexName, out createdNew);

        if (createdNew)
        {
            // AutoReset：没有等待者时 Set 的信号会保留下来，不会丢
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            return true;
        }

        SignalExistingInstance();
        mutex.Dispose();
        mutex = null;
        return false;
    }

    static void SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var h))
            {
                using (h) h.Set();
            }
        }
        catch { /* 对方刚好退出之类，直接忽略 */ }
    }

    /// <summary>
    /// UI 准备好后调用：起一个后台线程等待「第二个实例请求显示面板」，收到后回调。
    /// 回调在后台线程上执行，调用方负责切回 UI 线程。
    /// </summary>
    public static void StartListening(Action onShowRequested)
    {
        if (showEvent == null || onShowRequested == null) return;

        var t = new Thread(() =>
        {
            while (true)
            {
                bool signaled;
                try { signaled = showEvent.WaitOne(); }
                catch { return; }

                if (!signaled) continue;
                try { onShowRequested(); } catch { }
            }
        })
        {
            IsBackground = true,
            Name = "gtfx-show-panel"
        };
        t.Start();
    }
}
