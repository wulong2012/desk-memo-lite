using System;
using System.Threading;
using System.Windows;
using System.IO;

namespace DeskMemo
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\com.desk.memo.lite", out createdNew))
            {
                if (!createdNew)
                {
                    // 已有实例：通知它显示窗口。用命名事件唤醒（广播消息对隐藏窗口不可靠）。
                    try
                    {
                        using (var ev = EventWaitHandle.OpenExisting("Local\\com.desk.memo.lite.show"))
                        {
                            ev.Set();
                        }
                    }
                    catch
                    {
                        uint msg = Native.RegisterWindowMessage("DeskMemoShowExistingWindow");
                        Native.PostMessage(Native.HWND_BROADCAST, msg, IntPtr.Zero, IntPtr.Zero);
                    }
                    return;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var state = Store.Load();
                // 开机启动以系统实际配置为准
                bool actualStartup = StartupManager.Read();
                if (state.Settings.Startup != actualStartup)
                {
                    state.Settings.Startup = actualStartup;
                    Store.Save(state);
                }
                app.DispatcherUnhandledException += (s, e) =>
                {
                    try
                    {
                        string lf = Environment.GetEnvironmentVariable("MEMO_LOG");
                        if (!string.IsNullOrEmpty(lf)) File.AppendAllText(lf, "UNHANDLED " + e.Exception + "\n");
                    }
                    catch { }
                };
                try
                {
                    var win = new MainWindow(state);
                    try
                    {
                        var showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\com.desk.memo.lite.show");
                        var waitThread = new Thread(() =>
                        {
                            while (true)
                            {
                                try { showEvt.WaitOne(); }
                                catch { break; }
                                try { win.WakeFromSecondInstance(); } catch { }
                            }
                        });
                        waitThread.IsBackground = true;
                        waitThread.Name = "desk-memo-show";
                        waitThread.Start();
                    }
                    catch { }
                    app.Run(win);
                }
                catch (Exception ex)
                {
                    try
                    {
                        string lf = Environment.GetEnvironmentVariable("MEMO_LOG");
                        if (!string.IsNullOrEmpty(lf)) File.AppendAllText(lf, "FATAL " + ex + "\n");
                        else File.WriteAllText(Path.Combine(Path.GetTempPath(), "deskmemo-crash.txt"), ex.ToString());
                    }
                    catch { }
                    throw;
                }
            }
        }
    }
}
