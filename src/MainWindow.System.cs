using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Drawing = System.Drawing;

namespace DeskMemo
{
    public partial class MainWindow
    {
        private const int HOTKEY_ID = 0x4D4D;
        private const uint WM_HOTKEY = 0x0312;
        private const double MINUTE = 60000;
        // 贴边隐藏
        private const double DOCK_STRIP_W = 32;    // 收起后边缘窄条宽度/高度（DIP）
        private const double DOCK_SNAP = 26;       // 拖动松手时距屏幕左/右/上边缘多少 DIP 内触发自动贴边
        private const double DOCK_POP_PAD = 6;     // 鼠标距边缘窄条多少 DIP 内触发滑出
        private const long DOCK_ARM_MS = 250;      // 收起后的短暂冷却，避免鼠标恰在原处时立刻弹出
        private const long DOCK_LEAVE_MS = 800;    // 弹出后鼠标离开多久自动收回
        private const long ARCHIVE_AFTER_MS = 24 * 60 * 60 * 1000L; // 已完成超过 1 天（24 小时）自动归档到日志

        private IntPtr hwnd = IntPtr.Zero;
        private HwndSource hwndSource;
        private double dpiScale = 1.0;
        private uint showMsg;
        private bool hotkeyRegistered;

        private DispatcherTimer tickTimer, saveTimer, boundsTimer, dockTimer, dockCycleTimer;
        private string lastMinuteKey = "";
        private bool isShuttingDown;
        // 贴边隐藏运行状态
        private bool docked, dockPopped, dockWaitLeave, dockAnimating;
        private int dockIndex;                     // 贴边窄条当前轮播到第几条未完成待办
        private int dockSide;                      // -1 = 贴左边缘, +1 = 贴右边缘, 0 = 贴顶部边缘
        private long dockArmedAt, dockLeaveAt;
        private double dockSavedLeft, dockSavedTop, dockSavedWidth, dockSavedHeight;

        private System.Windows.Forms.NotifyIcon trayIcon;
        private System.Windows.Forms.ContextMenuStrip trayMenu;
        private System.Windows.Forms.ToolStripMenuItem miVersion, miToggle, miPin, miPass, miLogs, miExit;

        private class ToastItem
        {
            public Border El;
            public DispatcherTimer Timer;
            public string Tag = "";
            public bool Gone;
        }

        private class ToastSpec
        {
            public string Level = "plain";
            public string Msg = "";
            public string Sub = "";
            public string Icon = "bell";
            public int Duration = 5000;   // <= 0 表示不自动消失，需用户确认
            public string Tag = "";       // 相同 Tag 的旧提示会被新提示替换
            public string ActionText = "";
            public Action OnAction;
        }

        private const int LEVEL_DUR_60 = 5200, LEVEL_DUR_30 = 6500, LEVEL_DUR_5 = 10000, LEVEL_DUR_OVER = 8000;
        private readonly List<ToastItem> toasts = new List<ToastItem>();

        /* ================= 持久化与定时器 ================= */

        private void EnsureTimers()
        {
            if (tickTimer == null)
            {
                tickTimer = new DispatcherTimer();
                tickTimer.Tick += (s, e) => { tickTimer.Stop(); RunTick(); };
            }
            if (saveTimer == null)
            {
                saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                saveTimer.Tick += (s, e) =>
                {
                    saveTimer.Stop();
                    Store.Save(state);
                    try { LogBook.FlushDirty(state); } catch { }
                    ScheduleTick();
                };
            }
            if (boundsTimer == null)
            {
                boundsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                boundsTimer.Tick += (s, e) =>
                {
                    boundsTimer.Stop();
                    state.Bounds = new BoundsInfo { X = Left, Y = Top, W = Width, H = Height };
                    Store.Save(state);
                    Log("bounds saved " + Left + "," + Top + "," + Width + "," + Height);
                };
            }
            if (dockTimer == null)
            {
                dockTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
                dockTimer.Tick += (s, e) => DockTick();
            }
            if (dockCycleTimer == null)
            {
                // 贴边窄条轮播：每 4 秒切换一条未完成待办（标题 + 截止时间）
                dockCycleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                dockCycleTimer.Tick += (s, e) =>
                {
                    if (!docked) return;
                    dockIndex++;
                    UpdateDockStrip();
                };
            }
        }

        private void Persist()
        {
            EnsureTimers();
            saveTimer.Stop();
            saveTimer.Start();
        }

        private void ScheduleBoundsSave()
        {
            if (!ready) return;
            if (docked) return; // 收起期间不把窄条的位置/尺寸写进配置
            EnsureTimers();
            boundsTimer.Stop();
            boundsTimer.Start();
        }

        /* ================= 初始窗口位置 ================= */

        private void LoadWindowBounds()
        {
            var b = state.Bounds;
            double w = ClampSizeW(b != null && b.W.HasValue ? b.W.Value : 380);
            double h = ClampSizeH(b != null && b.H.HasValue ? b.H.Value : 588);
            double left, top;
            if (b != null && b.HasPos)
            {
                left = Math.Round(b.X.Value);
                top = Math.Round(b.Y.Value);
                if (!BoundsVisible(left, top, w, h))
                {
                    var def = DefaultPosition(w, h);
                    left = def.X; top = def.Y;
                }
            }
            else
            {
                var def = DefaultPosition(w, h);
                left = def.X; top = def.Y;
            }
            Width = w;
            Height = h;
            Left = left;
            Top = top;
        }

        private static bool BoundsVisible(double x, double y, double w, double h)
        {
            double vx = SystemParameters.VirtualScreenLeft;
            double vy = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth;
            double vh = SystemParameters.VirtualScreenHeight;
            return x + w > vx + 80 && x < vx + vw - 80 && y + h > vy + 60 && y < vy + vh - 60;
        }

        private static (double X, double Y) DefaultPosition(double w, double h)
        {
            var wa = SystemParameters.WorkArea;
            return (Math.Round(wa.Right - w - 28), Math.Round(wa.Top + 44));
        }

        /* ================= 窗口初始化 / 收尾 ================= */

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(this).Handle;
            dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (dpiScale <= 0) dpiScale = 1;
            hwndSource = HwndSource.FromHwnd(hwnd);
            hwndSource?.AddHook(WndProc);
            showMsg = Native.RegisterWindowMessage("DeskMemoShowExistingWindow");
            try
            {
                hotkeyRegistered = Native.RegisterHotKey(hwnd, HOTKEY_ID,
                    Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT,
                    (uint)KeyInterop.VirtualKeyFromKey(Key.M));
            }
            catch { hotkeyRegistered = false; }
            if (!hotkeyRegistered) Log("hotkey register failed");
            CreateTray();
            Log("source init hwnd=" + hwnd + " dpi=" + dpiScale);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (showMsg != 0 && (uint)msg == showMsg)
            {
                Dispatcher.BeginInvoke((Action)ShowWindow);
                handled = true;
            }
            else if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                Dispatcher.BeginInvoke((Action)TogglePassthrough);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            EnsureTimers();
            ready = true;
            InitTimeSelects();
            SyncPanelLayout();
            ApplyChrome(false);
            ApplyPinUI();
            ApplyStartupUI();
            ApplyPassthroughUI();
            ApplyThemeUI();
            ApplyFontSize(false);
            UpdateClock();
            UpdateTopbarFit();
            long bootNow = Store.NowMs();
            try { ArchiveCompleted(bootNow, true, false); } catch { } // 启动时归档已完成超过 1 天的待办（前 3 次弹提示气泡）
            RenderList();
            UpdateDueBadges(Store.NowMs());
            lastMinuteKey = MinuteKey(Store.NowMs());
            RunTick();
            RefreshTrayMenu();
            try { LogBook.FlushAll(state); } catch { } // 启动时刷新所有月度日志（补录老数据、更新已逾期时长）
            Log("loaded bounds=" + Left + "," + Top + "," + Width + "," + Height + " dpi=" + dpiScale);
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!isShuttingDown)
            {
                e.Cancel = true;
                HideWindow();
            }
        }

        private void OnWindowClosed(object sender, EventArgs e)
        {
            Cleanup();
        }

        private void Cleanup()
        {
            try { if (tickTimer != null) tickTimer.Stop(); } catch { }
            try { if (saveTimer != null) saveTimer.Stop(); } catch { }
            try { if (boundsTimer != null) boundsTimer.Stop(); } catch { }
            try { if (dockTimer != null) dockTimer.Stop(); } catch { }
            try { if (dockCycleTimer != null) dockCycleTimer.Stop(); } catch { }
            foreach (var t in toasts) { try { t.Timer?.Stop(); } catch { } }
            try
            {
                if (hotkeyRegistered && hwnd != IntPtr.Zero)
                {
                    Native.UnregisterHotKey(hwnd, HOTKEY_ID);
                    hotkeyRegistered = false;
                }
            }
            catch { }
            try { hwndSource?.RemoveHook(WndProc); } catch { }
            try
            {
                if (trayIcon != null)
                {
                    trayIcon.Visible = false;
                    trayIcon.Dispose();
                    trayIcon = null;
                }
                trayMenu?.Dispose();
                trayMenu = null;
            }
            catch { }
        }

        private void ExitApp()
        {
            isShuttingDown = true;
            try { Store.Save(state); } catch { }
            try { LogBook.FlushDirty(state); } catch { }
            try { LogBook.FlushAll(state); } catch { } // 退出前刷新一次，更新未完成待办的「已逾期 X」
            Cleanup();
            Application.Current.Shutdown();
        }

        /* ================= 窗口显示 / 托盘 ================= */

        private void ShowWindow()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (docked)
            {
                // 从托盘/快捷方式唤醒时恢复完整窗口，不随后自动收回
                LeaveDocked();
                dockPopped = false;
                dockLeaveAt = 0;
                UpdateDockWatch();
            }
            Topmost = state.Settings.AlwaysOnTop;
            Activate();
            RefreshTrayMenu();
            Log("shown");
        }

        // 二次启动时由命名事件唤醒（可从任意线程调用）
        public void WakeFromSecondInstance()
        {
            if (Dispatcher.CheckAccess()) ShowWindow();
            else Dispatcher.BeginInvoke((Action)ShowWindow);
        }

        private void HideWindow()
        {
            if (docked) { LeaveDocked(); dockPopped = false; dockLeaveAt = 0; } // 收起到托盘前恢复普通窗口，下次显示时不会只剩窄条
            Hide();
            UpdateDockWatch();
            RefreshTrayMenu();
            Log("hidden");
        }

        private void ToggleWindow()
        {
            if (IsVisible) HideWindow();
            else ShowWindow();
        }

        private Drawing.Icon LoadAppIcon()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                foreach (var n in asm.GetManifestResourceNames())
                {
                    if (n.EndsWith("icon.ico", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var s = asm.GetManifestResourceStream(n))
                        {
                            if (s != null)
                                return new Drawing.Icon(s, System.Windows.Forms.SystemInformation.SmallIconSize);
                        }
                    }
                }
            }
            catch { }
            try
            {
                var exe = Assembly.GetEntryAssembly()?.Location ?? System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                if (!string.IsNullOrEmpty(exe)) return Drawing.Icon.ExtractAssociatedIcon(exe);
            }
            catch { }
            return Drawing.SystemIcons.Application;
        }

        private void CreateTray()
        {
            try
            {
                trayIcon = new System.Windows.Forms.NotifyIcon
                {
                    Icon = LoadAppIcon(),
                    Text = "桌面备忘录 轻量版 v" + AppVersion(),
                    Visible = true
                };
                trayMenu = new System.Windows.Forms.ContextMenuStrip();
                miVersion = new System.Windows.Forms.ToolStripMenuItem("桌面备忘录 轻量版 v" + AppVersion()) { Enabled = false };
                miVersion.Font = new Drawing.Font(miVersion.Font, Drawing.FontStyle.Bold);
                miToggle = new System.Windows.Forms.ToolStripMenuItem("隐藏备忘录");
                miToggle.Click += (s, e) => ToggleWindow();
                miPin = new System.Windows.Forms.ToolStripMenuItem("置顶显示");
                miPin.Click += (s, e) => SetPin(!state.Settings.AlwaysOnTop);
                miPass = new System.Windows.Forms.ToolStripMenuItem("穿透模式（纯文字透明阅读）");
                miPass.Click += (s, e) => TogglePassthrough();
                miLogs = new System.Windows.Forms.ToolStripMenuItem("查看日志");
                miLogs.Click += (s, e) => OpenLogsFolder();
                miExit = new System.Windows.Forms.ToolStripMenuItem("退出");
                miExit.Click += (s, e) => ExitApp();
                trayMenu.Items.Add(miVersion);
                trayMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                trayMenu.Items.Add(miToggle);
                trayMenu.Items.Add(miPin);
                trayMenu.Items.Add(miPass);
                trayMenu.Items.Add(miLogs);
                trayMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                trayMenu.Items.Add(miExit);
                trayMenu.Opening += (s, e) => RefreshTrayMenu();
                trayIcon.ContextMenuStrip = trayMenu;
                trayIcon.MouseClick += (s, e) =>
                {
                    if (e.Button == System.Windows.Forms.MouseButtons.Left)
                        Dispatcher.BeginInvoke((Action)ToggleWindow);
                };
                trayIcon.DoubleClick += (s, e) => Dispatcher.BeginInvoke((Action)ShowWindow);
            }
            catch (Exception ex)
            {
                Log("tray fail " + ex.Message);
            }
        }

        private void RefreshTrayMenu()
        {
            if (miToggle == null) return;
            try
            {
                miToggle.Text = IsVisible ? "隐藏备忘录" : "显示备忘录";
                miPin.Checked = state.Settings.AlwaysOnTop;
                miPass.Checked = state.Settings.Passthrough;
                miPass.Text = state.Settings.Passthrough ? "退出穿透模式" : "穿透模式（纯文字透明阅读）";
            }
            catch { }
        }

        private void SetPin(bool on)
        {
            state.Settings.AlwaysOnTop = on;
            Topmost = on;
            ApplyPinUI();
            Persist();
            RefreshTrayMenu();
        }

        private bool ShowNotification(string title, string body)
        {
            if (trayIcon == null) return false;
            try
            {
                trayIcon.ShowBalloonTip(5000, string.IsNullOrEmpty(title) ? "桌面备忘录" : title,
                    body ?? "", System.Windows.Forms.ToolTipIcon.None);
                return true;
            }
            catch { return false; }
        }

        /* ================= 查看日志（存档文件夹） ================= */

        // 打开日志文件夹；当月文件存在时在资源管理器中直接选中它
        private void OpenLogsFolder()
        {
            try
            {
                LogBook.EnsureDir();
                string dir = LogBook.EffectiveDir;
                Directory.CreateDirectory(dir);
                string cur = Path.Combine(dir, DateTime.Now.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) + ".md");
                if (File.Exists(cur))
                    System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + cur + "\"");
                else
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
                Log("open logs dir=" + dir + " cur=" + cur);
            }
            catch (Exception ex)
            {
                Log("open logs fail " + ex.Message);
                if (IsVisible) ShowToast("无法打开日志文件夹", ex.Message, 5000);
                else ShowNotification("桌面备忘录", "无法打开日志文件夹：" + ex.Message);
            }
        }

        /* ================= 已完成自动归档（超过 1 天 → 日志） ================= */

        // 下一次归档时刻（用于提醒定时器精确到点触发）
        private double NextArchiveAt(long now)
        {
            double next = double.PositiveInfinity;
            foreach (var t in state.Todos)
            {
                if (!t.Done || !t.CompletedAt.HasValue) continue;
                long at = t.CompletedAt.Value + ARCHIVE_AFTER_MS + 1000;
                if (at <= now) return now;
                if (at < next) next = at;
            }
            return next;
        }

        // 把已完成超过 24 小时的待办移入归档（日志行保留，列表不再显示）；前 3 次归档弹提示气泡
        private int ArchiveCompleted(long now, bool notify, bool render)
        {
            if (state.Todos == null || state.Todos.Count == 0) return 0;
            List<Todo> due = null;
            foreach (var t in state.Todos)
            {
                if (!t.Done || !t.CompletedAt.HasValue) continue;
                if (now - t.CompletedAt.Value <= ARCHIVE_AFTER_MS) continue;
                if (due == null) due = new List<Todo>();
                due.Add(t);
            }
            if (due == null) return 0;
            if (state.Archive == null) state.Archive = new List<Todo>();
            foreach (var t in due)
            {
                state.Todos.Remove(t);
                t.ArchivedAt = now;
                if (!state.Archive.Any(x => x.Id == t.Id)) state.Archive.Add(t);
                DropToastsByTag("rem:" + t.Id);
                StopPulse(t.Id);
                LogBook.Touch(t);
            }
            if (notify && state.Settings.ArchiveNoticeCount < 3)
            {
                state.Settings.ArchiveNoticeCount++;
                string msg = "已完成内容已超过 24 小时，已记录到日志";
                string sub = "可在 设置 → 查看日志 查询历史记录";
                if (state.Settings.Passthrough) ShowNotification("桌面备忘录", msg + "；" + sub);
                else PushToast(new ToastSpec { Level = "plain", Msg = msg, Sub = sub, Duration = 6500, Icon = "bell", Tag = "archiveHint" });
            }
            Persist();
            if (render)
            {
                RenderList();
                UpdateDueBadges(now);
            }
            Log("archive completed count=" + due.Count + " notice=" + state.Settings.ArchiveNoticeCount);
            return due.Count;
        }

        /* ================= 穿透模式（纯文字透明阅读） ================= */

        private bool NeedPassGuide()
        {
            return !state.Settings.PassGuideNever && state.Settings.PassGuideCount < 3;
        }

        private void TogglePassthrough()
        {
            if (state.Settings.Passthrough) SetPassthrough(false, false);
            else RequestEnablePassthrough();
        }

        // 顶栏按钮 / 托盘 / 快捷键 / 设置开关的统一入口：前 3 次先弹完整说明，之后直接进入并弹简短提示
        private void RequestEnablePassthrough()
        {
            if (state.Settings.Passthrough) return;
            if (NeedPassGuide())
            {
                if (!IsVisible) ShowWindow();
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                ClosePopover();
                ClosePicker();
                if (composerOpen) CloseComposer();
                HideTip();
                if (passGuide.Visibility == Visibility.Visible) return;
                state.Settings.PassGuideCount = Math.Min(3, state.Settings.PassGuideCount + 1);
                settingGuide = true;
                passGuideNever.IsChecked = state.Settings.PassGuideNever;
                settingGuide = false;
                passGuideDim.Visibility = Visibility.Visible;
                passGuide.Visibility = Visibility.Visible;
                Persist();
                RefreshTrayMenu();
                Activate();
                Log("passGuide show count=" + state.Settings.PassGuideCount + " never=" + state.Settings.PassGuideNever);
                return;
            }
            EnterPassthroughBrief();
        }

        private bool settingGuide;

        private void ClosePassGuide(bool enter)
        {
            if (passGuide == null || passGuide.Visibility != Visibility.Visible) return;
            if (!settingGuide && passGuideNever != null)
            {
                bool never = passGuideNever.IsChecked == true;
                if (never != state.Settings.PassGuideNever) state.Settings.PassGuideNever = never;
            }
            passGuide.Visibility = Visibility.Collapsed;
            passGuideDim.Visibility = Visibility.Collapsed;
            Persist();
            Log("passGuide close enter=" + enter + " never=" + state.Settings.PassGuideNever);
            if (enter) SetPassthrough(true, false); // 前三次完整弹窗已说明清楚，确认后直接进入，不再叠简短提示
            RefreshTrayMenu();
        }

        private void EnterPassthroughBrief()
        {
            SetPassthrough(true, false);
            PushToast(new ToastSpec
            {
                Level = "plain",
                Msg = "已开启穿透模式",
                Sub = "退出：右上角穿透按钮 / 托盘右键 / Ctrl+Alt+M",
                Duration = 4500,
                Icon = "bell",
                Tag = "passHint"
            });
            if (!IsVisible)
                ShowNotification("桌面备忘录", "已开启穿透模式 · 退出：托盘右键「退出穿透模式」或 Ctrl+Alt+M");
        }

        private void ShowToast(string msg, string sub = "", int duration = 4500)
        {
            PushToast(new ToastSpec
            {
                Level = "plain",
                Msg = msg ?? "",
                Sub = sub ?? "",
                Duration = duration,
                Icon = "bell"
            });
        }

        private void DismissAllToasts()
        {
            foreach (var item in toasts.ToList())
            {
                item.Gone = true;
                try { item.Timer?.Stop(); } catch { }
                if (item.El != null) toastStack.Children.Remove(item.El);
            }
            toasts.Clear();
            UpdateToastStackChrome();
        }

        // 穿透模式：纯文字透明阅读。背景全透明、无光晕；空白处点击由分层窗口按像素透明度自动穿透；
        // 文字/图标等有像素处只挡住点击、不触发操作；唯一可操作的是右上角功能区胶囊（退出入口）。
        private void SetPassthrough(bool on, bool notify)
        {
            if (state.Settings.Passthrough == on)
            {
                ApplyPassthroughUI();
                return;
            }
            state.Settings.Passthrough = on;
            if (on)
            {
                ClosePopover();
                ClosePicker();
                if (composerOpen) CloseComposer();
                HideTip();
                DismissAllToasts();
                SetHover(false);
                if (passGuide != null && passGuide.Visibility == Visibility.Visible)
                {
                    passGuide.Visibility = Visibility.Collapsed;
                    passGuideDim.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                DismissAllToasts(); // 退出时清掉「已开启穿透模式」等提示条，避免残留
                SetHover(panel.IsMouseOver);
            }
            ApplyChrome(true);
            Persist();
            RefreshTrayMenu();
            Log("passthrough=" + on);
            if (!on)
            {
                ShowToast("已退出穿透模式", "", 2600);
            }
            else if (notify)
            {
                ShowToast("已开启穿透模式", "退出：右上角穿透按钮 / 托盘右键 / Ctrl+Alt+M", 4500);
            }
        }

        private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!ready) return;
            if (IsVisible)
            {
                lastMinuteKey = "";
                ScheduleTick(true);
            }
            else
            {
                HideTip();
                ScheduleTick();
            }
            UpdateDockWatch();
            RefreshTrayMenu();
        }

        /* ================= 调度：整分钟 / 提醒阈值 ================= */

        private static string MinuteKey(long now)
        {
            var d = Store.FromMs(now);
            return d.Year + "-" + d.Month + "-" + d.Day + "-" + d.Hour + "-" + d.Minute;
        }

        private double NextReminderAt(long now)
        {
            double next = double.PositiveInfinity;
            foreach (var t in state.Todos)
            {
                if (t.Done || !t.Deadline.HasValue) continue;
                long dl = t.Deadline.Value;
                long remain = dl - now;
                if (remain <= 0)
                {
                    if (!t.Rem("over")) return now;
                    continue;
                }
                string cur = remain <= 5 * MINUTE ? "5" : remain <= 30 * MINUTE ? "30" : remain <= 60 * MINUTE ? "60" : null;
                if (cur != null && !t.Rem(cur)) return now;

                double cand = t.Rem("over") ? double.PositiveInfinity : dl;
                long[,] ths = { { 60, 60 * 60000L }, { 30, 30 * 60000L }, { 5, 5 * 60000L } };
                for (int i = 0; i < 3; i++)
                {
                    string k = ths[i, 0].ToString();
                    if (t.Rem(k)) continue;
                    long at = dl - ths[i, 1];
                    if (at > now && at < cand) cand = at;
                }
                if (cand < next) next = cand;
            }
            return next;
        }

        private void ScheduleTick(bool immediate = false)
        {
            if (!ready) return;
            EnsureTimers();
            tickTimer.Stop();
            long now = Store.NowMs();
            if (immediate)
            {
                tickTimer.Interval = TimeSpan.FromMilliseconds(10);
                tickTimer.Start();
                return;
            }
            double next = NextReminderAt(now);
            double nextArc = NextArchiveAt(now);
            if (nextArc < next) next = nextArc;
            if (IsVisible)
            {
                long nextMinute = (now / 60000L) * 60000L + 60000L + 40L;
                if (nextMinute < next) next = nextMinute;
            }
            double delay;
            if (double.IsPositiveInfinity(next)) delay = IsVisible ? MINUTE : 30 * MINUTE;
            else delay = Math.Max(40, next - now);
            if (delay > 24 * 60 * MINUTE) delay = 24 * 60 * MINUTE;
            tickTimer.Interval = TimeSpan.FromMilliseconds(delay);
            tickTimer.Start();
        }

        private void RunTick()
        {
            long now = Store.NowMs();
            string key = MinuteKey(now);
            if (IsVisible && key != lastMinuteKey)
            {
                lastMinuteKey = key;
                UpdateClock();
                UpdateDueBadges(now);
            }
            bool changed = CheckReminders(now);
            if (changed) UpdateDueBadges(now);
            try { ArchiveCompleted(now, true, true); } catch { }
            ScheduleTick();
        }

        private bool CheckReminders(long now)
        {
            bool changed = false;
            foreach (var t in state.Todos.ToList())
            {
                if (t.Done || !t.Deadline.HasValue) continue;
                if (t.Rem("over")) continue;
                long remain = t.Deadline.Value - now;
                if (remain <= 0)
                {
                    bool repeat = Recurrence.IsOn(t);
                    // 先按当前截止时间发一次逾期提醒，再滚动（滚动会为新周期清空提醒记录）
                    t.SetRem("over");
                    t.SetRem("60");
                    t.SetRem("30");
                    t.SetRem("5");
                    changed = true;
                    FireReminder(t, "over", remain, now);
                    if (repeat) RollRecurringOverdue(t, now);
                    continue;
                }
                double mins = remain / 60000.0;
                string level = null;
                if (mins <= 5) level = "5";
                else if (mins <= 30) level = "30";
                else if (mins <= 60) level = "60";
                if (level != null && !t.Rem(level))
                {
                    if (level == "5") { t.SetRem("60"); t.SetRem("30"); }
                    else if (level == "30") { t.SetRem("60"); }
                    t.SetRem(level);
                    changed = true;
                    FireReminder(t, level, remain, now);
                }
            }
            if (changed) Persist();
            return changed;
        }

        // 循环待办过点未完成：记一次逾期并自动滚到下一个周期（关机跨过多个周期时逐个补记，避免次数漏算）
        private void RollRecurringOverdue(Todo t, long now)
        {
            int guard = 0;
            while (t.Deadline.HasValue && t.Deadline.Value <= now && guard < 400)
            {
                long missed = t.Deadline.Value;
                t.OverdueCount++;
                t.OverdueStreak++;
                t.LastMissedDeadline = missed;
                long next = Recurrence.Next(t, missed);
                if (next <= missed) next = missed + 60000L;
                t.Deadline = next;
                t.CycleStartAt = missed;
                guard++;
            }
            if (t.Deadline.HasValue && t.Deadline.Value <= now)
            {
                t.Deadline = Recurrence.Next(t, now);
                t.CycleStartAt = t.Deadline.Value;
            }
            t.LastOverdueMs = Math.Max(0, now - (t.LastMissedDeadline ?? now));
            // 新周期重新开始计提醒与确认
            t.Reminded = new Dictionary<string, bool>();
            if (t.FiredLevels == null) t.FiredLevels = new HashSet<string>(); else t.FiredLevels.Clear();
            if (t.AckedLevels == null) t.AckedLevels = new HashSet<string>(); else t.AckedLevels.Clear();
            LogBook.Touch(t);
            Log("repeat overdue " + t.Id + " '" + t.Title + "' streak=" + t.OverdueStreak + " total=" + t.OverdueCount + " next=" + FmtDeadline(t.Deadline ?? now, now));
        }

        private void FireReminder(Todo t, string level, long remain, long now)
        {
            long dl = t.Deadline.Value;
            long mins = Math.Max(1, (long)Math.Round(remain / 60000.0));
            string dayTxt = DayLabel(dl, now);
            string hm = FmtHM(dl);
            string msg, sub, notifyTitle, notifyBody;
            if (level == "over")
            {
                msg = "「" + t.Title + "」已逾期";
                sub = "原定 " + dayTxt + " " + hm + " 截止";
                notifyTitle = "待办已逾期";
                notifyBody = "「" + t.Title + "」已超过截止时间（" + dayTxt + " " + hm + "）";
            }
            else if (level == "5")
            {
                msg = "「" + t.Title + "」还有 " + mins + " 分钟截止";
                sub = "即将截止 · " + dayTxt + " " + hm;
                notifyTitle = "待办即将截止";
                notifyBody = "「" + t.Title + "」还有 " + mins + " 分钟截止（" + dayTxt + " " + hm + "）";
            }
            else
            {
                msg = "「" + t.Title + "」还有 " + mins + " 分钟截止";
                sub = "截止 " + dayTxt + " " + hm;
                notifyTitle = "待办提醒";
                notifyBody = "「" + t.Title + "」还有 " + mins + " 分钟截止（" + dayTxt + " " + hm + "）";
            }
            if (t.FiredLevels == null) t.FiredLevels = new HashSet<string>();
            t.FiredLevels.Add(level);
            LogBook.Touch(t);
            Log("reminder " + level + " " + t.Id + " '" + t.Title + "'");
            if (!state.Settings.Passthrough)
            {
                PushToast(new ToastSpec
                {
                    Level = level,
                    Msg = msg,
                    Sub = sub,
                    Icon = level == "over" ? "clock" : "bell",
                    Duration = 0,                     // 提醒保持到用户点「我知道了」确认为止
                    Tag = "rem:" + t.Id,
                    ActionText = "我知道了",
                    OnAction = () => AckReminder(t, level)
                });
                PulseCard(t.Id, level);
            }
            // 穿透模式（纯阅读）：不弹应用内提醒条、不闪烁高亮，只发系统通知
            try { ShowNotification(notifyTitle, notifyBody); } catch { }
            // 贴边收起状态：窗口主体不可见，改为窄条高亮 + 按级别闪烁
            if (docked) { try { OnDockReminder(t, level); } catch { } }
        }

        private void AckReminder(Todo t, string level)
        {
            if (t == null) return;
            t.SetAck(level);
            if (t.AckedLevels == null) t.AckedLevels = new HashSet<string>();
            t.AckedLevels.Add(level);
            LogBook.Touch(t);
            Persist();
            if (rows.TryGetValue(t.Id, out RowView rv) && rv.Pulse != null)
            {
                rv.Pulse.BeginAnimation(OpacityProperty, null);
                rv.Pulse.Opacity = 0;
                rv.Pulse.Background = Brushes.Transparent;
            }
            UpdateDueBadges(Store.NowMs());
            Log("reminder ack " + level + " " + t.Id);
        }

        private void DropToastsByTag(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return;
            foreach (var item in toasts.Where(x => x.Tag == tag).ToList())
            {
                item.Gone = true;
                try { item.Timer?.Stop(); } catch { }
                if (item.El != null) toastStack.Children.Remove(item.El);
                toasts.Remove(item);
            }
            UpdateToastStackChrome();
        }

        private void PulseCard(string id, string level)
        {
            if (!rows.TryGetValue(id, out RowView rv)) return;
            Color bg, border;
            double dur;
            int count;
            switch (level)
            {
                case "60":
                    bg = Color.FromArgb(26, 245, 158, 11); border = Color.FromArgb(140, 245, 158, 11); dur = 1.3; count = 3; break;
                case "30":
                    bg = Color.FromArgb(31, 249, 115, 22); border = Color.FromArgb(173, 249, 115, 22); dur = 1.05; count = 4; break;
                case "over":
                    bg = Color.FromArgb(28, 179, 82, 90); border = Color.FromArgb(158, 179, 82, 90); dur = 1.0; count = 3; break;
                default:
                    bg = Color.FromArgb(28, 179, 82, 90); border = Color.FromArgb(158, 179, 82, 90); dur = 0.68; count = 6; break;
            }
            rv.Pulse.Background = new SolidColorBrush(bg);
            rv.Pulse.BorderBrush = new SolidColorBrush(border);
            var anim = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(dur),
                RepeatBehavior = new RepeatBehavior(count)
            };
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(dur / 2))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(dur))));
            rv.Pulse.BeginAnimation(OpacityProperty, anim);
        }

        /* ================= Toast ================= */

        private void PushToast(ToastSpec spec)
        {
            EnsureTimers();
            if (!string.IsNullOrEmpty(spec.Tag))
            {
                foreach (var old in toasts.Where(x => x.Tag == spec.Tag).ToList())
                {
                    old.Gone = true;
                    try { old.Timer?.Stop(); } catch { }
                    if (old.El != null) toastStack.Children.Remove(old.El);
                    toasts.Remove(old);
                }
            }
            while (toastStack.Children.Count >= 3)
            {
                var first = toastStack.Children[0];
                toastStack.Children.RemoveAt(0);
                var old = toasts.FirstOrDefault(x => ReferenceEquals(x.El, first));
                if (old != null)
                {
                    old.Timer?.Stop();
                    old.Gone = true;
                    toasts.Remove(old);
                }
            }

            string level = spec.Level ?? "plain";
            bool hot = level == "5";
            Color tc;
            switch (level)
            {
                case "60": tc = C(245, 158, 11); break;
                case "30": tc = C(249, 115, 22); break;
                case "5": tc = C(184, 74, 81); break;
                case "over": tc = C(185, 28, 28); break;
                default: tc = colAccent; break;
            }
            Brush tcBrush = new SolidColorBrush(tc);
            Brush msgBrush = hot ? Brushes.White : R("InkBrush");
            Brush subBrush = hot ? (Brush)new SolidColorBrush(A(Colors.White, 0.86)) : R("Ink2Brush");
            Brush iconBrush = hot ? Brushes.White : tcBrush;

            var outer = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = hot ? new SolidColorBrush(C(184, 74, 81)) : R("SheetBgBrush"),
                BorderBrush = hot ? new SolidColorBrush(C(168, 63, 70)) : R("LineStrongBrush"),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var accent = new Border
            {
                Background = tcBrush,
                CornerRadius = new CornerRadius(11, 0, 0, 11)
            };
            Grid.SetColumn(accent, 0);
            grid.Children.Add(accent);

            var content = new Grid { Margin = new Thickness(11, 9, 11, 9) };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string iconData = spec.Icon == "clock" ? ICON_CLOCK : spec.Icon == "trash" ? ICON_TRASH : ICON_BELL;
            var icon = MakeStaticIcon(iconData, 15, iconBrush);
            icon.VerticalAlignment = VerticalAlignment.Top;
            icon.Margin = new Thickness(0, 1, 8, 0);
            Grid.SetColumn(icon, 0);
            content.Children.Add(icon);

            var body = new StackPanel();
            var msg = new TextBlock
            {
                Text = spec.Msg, FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = msgBrush, TextWrapping = TextWrapping.Wrap, LineHeight = 17.5
            };
            body.Children.Add(msg);
            if (!string.IsNullOrEmpty(spec.Sub))
            {
                var sub = new TextBlock
                {
                    Text = spec.Sub, FontSize = 10.5, Foreground = subBrush,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0)
                };
                body.Children.Add(sub);
            }
            Grid.SetColumn(body, 1);
            content.Children.Add(body);

            var item = new ToastItem { El = outer, Tag = spec.Tag ?? "" };
            if (!string.IsNullOrEmpty(spec.ActionText) && spec.OnAction != null)
            {
                Button action;
                if (hot)
                {
                    action = new Button
                    {
                        Style = (Style)root.FindResource("ToastActionStyle"),
                        Content = spec.ActionText,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(8, 0, 0, 0)
                    };
                }
                else
                {
                    action = new Button
                    {
                        Style = (Style)root.FindResource("LinkBtnStyle"),
                        Content = spec.ActionText,
                        Foreground = R("AccentBrush"),
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 11.5,
                        VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(4, -2, -4, 0),
                        Focusable = false
                    };
                }
                action.Click += (s, e) =>
                {
                    try { spec.OnAction(); } finally { DismissToast(item); }
                };
                Grid.SetColumn(action, 2);
                content.Children.Add(action);
            }
            Grid.SetColumn(content, 1);
            grid.Children.Add(content);
            outer.Child = grid;

            outer.Effect = hot
                ? new System.Windows.Media.Effects.DropShadowEffect { Color = C(179, 74, 81), BlurRadius = 18, ShadowDepth = 3, Direction = 270, Opacity = 0.36 }
                : new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, BlurRadius = 9, ShadowDepth = 2, Direction = 270, Opacity = 0.10 };

            var move = new TranslateTransform(0, -8);
            outer.RenderTransform = move;
            outer.Opacity = 0;
            // 注意：不要在这里用 MouseEnter 停掉自动消失计时器。提示条常出现在鼠标附近（例如从右上角胶囊
            // 退出后弹出的「已退出穿透模式」），一旦停表又没有 MouseLeave 恢复，定时提示就会永远留在界面上。

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1000, spec.Duration)) };
            if (spec.Duration > 0)
            {
                timer.Tick += (s, e) => { timer.Stop(); DismissToast(item); };
                item.Timer = timer;
            }

            toasts.Add(item);
            toastStack.Children.Add(outer);
            UpdateToastStackChrome();

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            outer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            if (hot)
            {
                var shake = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(260) };
                shake.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.0))));
                shake.KeyFrames.Add(new LinearDoubleKeyFrame(-4, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.10))));
                shake.KeyFrames.Add(new LinearDoubleKeyFrame(4, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.20))));
                shake.KeyFrames.Add(new LinearDoubleKeyFrame(-3, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.30))));
                shake.KeyFrames.Add(new LinearDoubleKeyFrame(2, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.40))));
                shake.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.50))));
                move.BeginAnimation(TranslateTransform.XProperty, shake);
            }
            item.Timer?.Start();
        }

        private void DismissToast(ToastItem item)
        {
            if (item == null || item.Gone) return;
            item.Gone = true;
            try { item.Timer?.Stop(); } catch { }
            var el = item.El;
            if (el == null) return;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(280));
            fade.Completed += (s, e) =>
            {
                toastStack.Children.Remove(el);
                toasts.Remove(item);
                UpdateToastStackChrome();
            };
            el.BeginAnimation(OpacityProperty, fade);
            if (el.RenderTransform is TranslateTransform tt)
            {
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(tt.Y, -6, TimeSpan.FromMilliseconds(280)));
            }
        }

        private void UpdateToastStackChrome()
        {
            bool any = toastStack.Children.Count > 0;
            toastStack.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            toastStack.Margin = any ? new Thickness(10, 8, 10, 2) : new Thickness(10, 0, 10, 0);
        }

        /* ================= 贴边隐藏 ================= */

        private Rect GetWorkAreaDip()
        {
            try
            {
                if (hwnd != IntPtr.Zero)
                {
                    var s = System.Windows.Forms.Screen.FromHandle(hwnd);
                    if (s != null)
                    {
                        var r = s.WorkingArea;
                        double sc = dpiScale <= 0 ? 1 : dpiScale;
                        return new Rect(r.Left / sc, r.Top / sc, r.Width / sc, r.Height / sc);
                    }
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        private void SetResizeHandlesVisible(bool on)
        {
            var vis = on ? Visibility.Visible : Visibility.Collapsed;
            foreach (var b in new[] { rzN, rzS, rzW, rzE, rzNW, rzNE, rzSW, rzSE })
            {
                if (b != null) b.Visibility = vis;
            }
        }

        private bool CursorOnWindow()
        {
            if (hwnd == IntPtr.Zero) return false;
            Native.GetCursorPos(out Native.POINT pt);
            Native.GetWindowRect(hwnd, out Native.RECT rc);
            return pt.X >= rc.Left && pt.X < rc.Right && pt.Y >= rc.Top && pt.Y < rc.Bottom;
        }

        // 顶栏“贴边隐藏”按钮：收到离窗口最近的屏幕边缘（左 / 右 / 上）
        private void DockToNearestEdge()
        {
            if (!IsVisible || docked || dockAnimating) return;
            var wa = GetWorkAreaDip();
            double dl = Math.Max(0, Left - wa.Left);
            double dr = Math.Max(0, wa.Right - (Left + Width));
            double dt = Math.Max(0, Top - wa.Top);
            double min = Math.Min(dl, Math.Min(dr, dt));
            int side = min == dt ? 0 : (min == dl ? -1 : 1);
            EnterDocked(side, false);
        }

        private void EnterDocked(int side, bool auto)
        {
            if (!IsVisible || docked || hwnd == IntPtr.Zero) return;
            ClosePopover();
            if (dtp != null && dtp.Visibility == Visibility.Visible) ClosePicker();
            if (composerOpen) CloseComposer();
            HideTip();
            // 清理可能残留的滑入动画
            try
            {
                panel.BeginAnimation(UIElement.OpacityProperty, null);
                panel.Opacity = 1;
                if (panel.RenderTransform is TranslateTransform tr0) { tr0.X = 0; tr0.Y = 0; }
            }
            catch { }
            dockAnimating = false;

            dockSavedLeft = Left;
            dockSavedTop = Top;
            dockSavedWidth = Width;
            dockSavedHeight = Height;
            dockSide = side;
            docked = true;
            dockPopped = false;
            dockLeaveAt = 0;
            try { if (boundsTimer != null) boundsTimer.Stop(); } catch { }
            // 配置里始终保留展开时的位置和尺寸，退出/重启后不会把窄条位置当成窗口位置
            state.Bounds = new BoundsInfo { X = dockSavedLeft, Y = dockSavedTop, W = dockSavedWidth, H = dockSavedHeight };
            try { Store.Save(state); } catch { }

            var wa = GetWorkAreaDip();
            double strip = DOCK_STRIP_W;
            double left, top, h, w;
            if (side == 0)
            {
                // 贴顶部：横向窄条，宽度沿用展开宽度（超出工作区则收到工作区宽度），高度为窄条高度
                w = Math.Min(dockSavedWidth, wa.Width);
                left = dockSavedLeft;
                if (left < wa.Left) left = wa.Left;
                if (left + w > wa.Right) left = Math.Max(wa.Left, wa.Right - w);
                top = wa.Top;
                h = strip;
                if (top + h > wa.Bottom) top = Math.Max(wa.Top, wa.Bottom - h);

                Width = w;
                Height = h;
                Left = left;
                Top = top;

                dockStrip.Width = double.NaN;
                dockStrip.Height = strip;
                dockStrip.HorizontalAlignment = HorizontalAlignment.Stretch;
                dockStrip.VerticalAlignment = VerticalAlignment.Top;
                dockStrip.CornerRadius = new CornerRadius(0, 0, 8, 8);
                if (dockTint != null) dockTint.CornerRadius = new CornerRadius(0, 0, 7, 7);
                dockCol.Visibility = Visibility.Collapsed;
                dockRow.Visibility = Visibility.Visible;
            }
            else
            {
                // 贴左/右：竖向窄条，高度沿用展开高度（超出工作区则收到工作区高度）
                h = Math.Min(dockSavedHeight, wa.Height);
                top = dockSavedTop;
                if (top < wa.Top) top = wa.Top;
                if (top + h > wa.Bottom) top = Math.Max(wa.Top, wa.Bottom - h);
                left = side > 0 ? wa.Right - strip : wa.Left;
                w = dockSavedWidth;

                Width = strip;
                Height = h;
                Left = left;
                Top = top;

                dockStrip.Width = strip;
                dockStrip.Height = double.NaN;
                dockStrip.HorizontalAlignment = HorizontalAlignment.Center;
                dockStrip.VerticalAlignment = VerticalAlignment.Stretch;
                dockStrip.CornerRadius = side > 0 ? new CornerRadius(8, 0, 0, 8) : new CornerRadius(0, 8, 8, 0);
                if (dockTint != null) dockTint.CornerRadius = side > 0 ? new CornerRadius(7, 0, 0, 7) : new CornerRadius(0, 7, 7, 0);
                dockCol.Visibility = Visibility.Visible;
                dockRow.Visibility = Visibility.Collapsed;
            }

            panel.Visibility = Visibility.Collapsed;
            SetResizeHandlesVisible(false);
            dockStrip.Visibility = Visibility.Visible;
            dockIndex = 0;
            EnsureTimers();
            if (dockCycleTimer != null) { dockCycleTimer.Stop(); dockCycleTimer.Start(); }
            UpdateDockStrip();

            dockArmedAt = Store.NowMs() + DOCK_ARM_MS;
            dockWaitLeave = CursorOnWindow(); // 鼠标可能还停在原处（比如刚点了贴边按钮）：需先移开再滑入
            UpdateDockWatch();
            RefreshTrayMenu();
            Log("docked side=" + side + " auto=" + auto + " rect=" + left + "," + top + " " + Width + "x" + Height + " waitLeave=" + dockWaitLeave);
        }

        private void LeaveDocked()
        {
            if (!docked) return;
            docked = false;
            dockIndex = 0;
            if (dockCycleTimer != null) dockCycleTimer.Stop();
            dockLeaveAt = 0;
            dockWaitLeave = false;
            double w = Math.Max(MIN_W, Math.Min(MAX_W, dockSavedWidth));
            double h = Math.Max(MIN_H, Math.Min(MAX_H, dockSavedHeight));
            var wa = GetWorkAreaDip();
            // 从屏幕边缘滑出：展开后紧贴原边缘，避免鼠标还停在窄条区域导致反复收放
            double left, top;
            if (dockSide == 0)
            {
                left = Math.Max(wa.Left, Math.Min(wa.Right - w, Left));
                top = wa.Top;
                if (top + h > wa.Bottom) top = Math.Max(wa.Top, wa.Bottom - h);
            }
            else
            {
                left = dockSide > 0 ? wa.Right - w : wa.Left;
                top = Top;
                if (top < wa.Top) top = wa.Top;
                if (top + h > wa.Bottom) top = Math.Max(wa.Top, wa.Bottom - h);
            }

            Width = w;
            Height = h;
            Left = left;
            Top = top;
            dockStrip.Visibility = Visibility.Collapsed;
            panel.Visibility = Visibility.Visible;
            SetResizeHandlesVisible(true);
            SyncPanelLayout();
            dockPopped = true; // 从边缘滑出：鼠标离开后按设置自动收回
            PlayRevealAnim();
            if (ready)
            {
                state.Bounds = new BoundsInfo { X = Left, Y = Top, W = Width, H = Height };
                try { Store.Save(state); } catch { }
            }
            UpdateDockWatch();
            RefreshTrayMenu();
            Log("undocked side=" + dockSide + " rect=" + left + "," + top + " " + w + "x" + h);
        }

        private void PlayRevealAnim()
        {
            try
            {
                bool topEdge = dockSide == 0;
                var tt = topEdge ? new TranslateTransform(0, -18) : new TranslateTransform(dockSide > 0 ? 18 : -18, 0);
                panel.RenderTransform = tt;
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var dur = TimeSpan.FromMilliseconds(170);
                if (topEdge)
                    tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
                else
                    tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
                panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
                dockAnimating = true;
                var tm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(190) };
                tm.Tick += (s, e) =>
                {
                    tm.Stop();
                    panel.BeginAnimation(UIElement.OpacityProperty, null);
                    panel.Opacity = 1;
                    if (panel.RenderTransform is TranslateTransform tr) { tr.X = 0; tr.Y = 0; }
                    dockAnimating = false;
                };
                tm.Start();
            }
            catch { dockAnimating = false; }
        }

        // 拖动结束：靠近屏幕左/右/上边缘时自动贴边收起
        private void HandleDragEnded()
        {
            if (!IsVisible || docked) return;
            var wa = GetWorkAreaDip();
            if (state.Settings.DockAuto)
            {
                double dl = Left - wa.Left;
                double dr = wa.Right - (Left + Width);
                double dt = Top - wa.Top;
                double min = Math.Min(dl, Math.Min(dr, dt));
                if (min <= DOCK_SNAP)
                {
                    int side = min == dt ? 0 : (min == dl ? -1 : 1);
                    EnterDocked(side, true);
                    return;
                }
            }
            if (dockPopped)
            {
                bool atEdge = Left <= wa.Left + DOCK_SNAP || Left + Width >= wa.Right - DOCK_SNAP || Top <= wa.Top + DOCK_SNAP;
                if (!atEdge)
                {
                    // 用户把窗口拖离了边缘：恢复正常窗口，不再自动收回
                    dockPopped = false;
                    UpdateDockWatch();
                }
            }
        }

        private void UpdateDockWatch()
        {
            EnsureTimers();
            bool run = IsVisible && hwnd != IntPtr.Zero && (docked || (dockPopped && state.Settings.DockAuto));
            if (run)
            {
                if (!dockTimer.IsEnabled) dockTimer.Start();
            }
            else
            {
                if (dockTimer.IsEnabled) dockTimer.Stop();
                dockLeaveAt = 0;
            }
        }

        private void DockTick()
        {
            if (hwnd == IntPtr.Zero || !IsVisible) return;
            Native.GetCursorPos(out Native.POINT pt);
            Native.GetWindowRect(hwnd, out Native.RECT rc);
            double sc = dpiScale <= 0 ? 1 : dpiScale;
            if (docked)
            {
                int pad = (int)Math.Round(DOCK_POP_PAD * sc);
                bool on = pt.X >= rc.Left - pad && pt.X <= rc.Right + pad && pt.Y >= rc.Top - pad && pt.Y <= rc.Bottom + pad;
                if (dockWaitLeave)
                {
                    if (!on) dockWaitLeave = false;
                    return;
                }
                if (Store.NowMs() < dockArmedAt) return;
                if (on && !dockAnimating) LeaveDocked();
                return;
            }
            if (!dockPopped || !state.Settings.DockAuto || dockAnimating) return;
            bool inside = pt.X >= rc.Left && pt.X <= rc.Right && pt.Y >= rc.Top && pt.Y <= rc.Bottom;
            bool uiOpen = composerOpen
                || (dtp != null && dtp.Visibility == Visibility.Visible)
                || (presetMenu != null && presetMenu.Visibility == Visibility.Visible)
                || (appearance != null && appearance.Visibility == Visibility.Visible);
            if (inside || uiOpen)
            {
                dockLeaveAt = 0;
                return;
            }
            long now = Store.NowMs();
            if (dockLeaveAt == 0) dockLeaveAt = now + DOCK_LEAVE_MS;
            if (now >= dockLeaveAt)
            {
                dockLeaveAt = 0;
                EnterDocked(dockSide, false);
            }
        }

        // 边缘窄条的截止时间文案（尽量短，适配 32px 宽的竖向窄条）
        private static string DockDueText(Todo t, long now)
        {
            if (t == null) return "";
            if (Recurrence.IsOn(t) && t.OverdueStreak > 0 && t.LastMissedDeadline.HasValue)
            {
                if (t.OverdueStreak <= 1) return "已逾期 " + HumanSpan(now - t.LastMissedDeadline.Value);
                return "已逾期 " + t.OverdueStreak + " 次";
            }
            if (!t.Deadline.HasValue) return "";
            long dl = t.Deadline.Value;
            if (dl <= now) return "已逾期 " + HumanSpan(now - dl);
            var d = Store.FromMs(dl);
            var n = Store.FromMs(now);
            string hm = FmtHM(dl);
            if (d.Date == n.Date) return "今天 " + hm + " 截止";
            if (d.Date == n.Date.AddDays(1)) return "明天 " + hm + " 截止";
            string y = d.Year != n.Year ? d.Year + "-" : "";
            return y + d.ToString("MM-dd", System.Globalization.CultureInfo.InvariantCulture) + " " + hm + " 截止";
        }

        // ===== 贴边窄条：临近提醒高亮（v2.1.8） =====

        // 窄条当前条目的紧迫级别：null=不紧急；否则 "60"/"30"/"5"/"over"（与提醒四档一致）
        private static string DockLevel(Todo t, long now)
        {
            if (t == null || t.Done) return null;
            long? eff = Recurrence.EffectiveDue(t);
            if (!eff.HasValue) return null;
            long remain = eff.Value - now;
            if (remain <= 0) return "over";
            if (remain <= 5 * MINUTE) return "5";
            if (remain <= 30 * MINUTE) return "30";
            if (remain <= 60 * MINUTE) return "60";
            return null;
        }

        // 紧迫级别配色：accent 用于文字/描边/底色叠加；badge 用于「提醒/逾期」徽标（白字，需深底）
        private static void DockPalette(string level, bool dark, out Color accent, out Color badge)
        {
            switch (level)
            {
                case "over":
                    accent = dark ? Color.FromRgb(248, 113, 113) : Color.FromRgb(185, 28, 28);
                    badge = Color.FromRgb(185, 28, 28);
                    break;
                case "5":
                    accent = dark ? Color.FromRgb(248, 113, 113) : Color.FromRgb(184, 74, 81);
                    badge = Color.FromRgb(184, 74, 81);
                    break;
                case "30":
                    accent = dark ? Color.FromRgb(251, 146, 60) : Color.FromRgb(194, 65, 12);
                    badge = Color.FromRgb(194, 65, 12);
                    break;
                default:
                    accent = dark ? Color.FromRgb(245, 180, 83) : Color.FromRgb(180, 83, 9);
                    badge = Color.FromRgb(180, 83, 9);
                    break;
            }
        }

        private const double DOCK_TINT_BASE = 0.22;

        // 普通（不紧急）样式：全部恢复主题资源
        private void ApplyDockNormalLook()
        {
            try
            {
                if (dockTint != null)
                {
                    dockTint.BeginAnimation(UIElement.OpacityProperty, null);
                    dockTint.Opacity = 0;
                    dockTint.Visibility = Visibility.Collapsed;
                }
                if (dockAlert != null) dockAlert.Visibility = Visibility.Collapsed;
                if (dockAlertH != null) dockAlertH.Visibility = Visibility.Collapsed;
                if (dockStrip != null)
                {
                    dockStrip.BorderThickness = new Thickness(1);
                    dockStrip.SetResourceReference(Border.BorderBrushProperty, "LineStrongBrush");
                }
                if (dockDue != null)
                {
                    dockDue.SetResourceReference(TextBlock.ForegroundProperty, "LunarBrush");
                    dockDue.FontWeight = FontWeights.Normal;
                }
                if (dockDueH != null)
                {
                    dockDueH.SetResourceReference(TextBlock.ForegroundProperty, "LunarBrush");
                    dockDueH.FontWeight = FontWeights.Normal;
                }
                if (dockSummary != null)
                {
                    dockSummary.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
                    dockSummary.FontWeight = FontWeights.Normal;
                }
                if (dockSummaryH != null)
                {
                    dockSummaryH.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
                    dockSummaryH.FontWeight = FontWeights.Normal;
                }
            }
            catch { }
        }

        // 提醒触发时：窄条按级别闪烁（收起时窗口主体不可见，靠这里提示；节奏与行卡片脉冲一致）
        private void FlashDockStrip(string level)
        {
            if (dockTint == null || dockStrip == null || dockStrip.Visibility != Visibility.Visible) return;
            double dur;
            int count;
            switch (level)
            {
                case "60": dur = 1.3; count = 3; break;
                case "30": dur = 1.05; count = 4; break;
                case "over": dur = 1.0; count = 3; break;
                default: dur = 0.68; count = 6; break;
            }
            try
            {
                dockTint.BeginAnimation(UIElement.OpacityProperty, null);
                var kfa = new DoubleAnimationUsingKeyFrames
                {
                    Duration = TimeSpan.FromSeconds(dur),
                    RepeatBehavior = new RepeatBehavior(count),
                    FillBehavior = FillBehavior.Stop
                };
                kfa.KeyFrames.Add(new LinearDoubleKeyFrame(DOCK_TINT_BASE, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                kfa.KeyFrames.Add(new LinearDoubleKeyFrame(0.82, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(dur / 2))));
                kfa.KeyFrames.Add(new LinearDoubleKeyFrame(DOCK_TINT_BASE, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(dur))));
                dockTint.BeginAnimation(UIElement.OpacityProperty, kfa);
            }
            catch { }
        }

        // 贴边收起状态下触发提醒：立刻切到触发提醒的那条待办并闪烁高亮
        private void OnDockReminder(Todo t, string level)
        {
            if (!docked || t == null) return;
            try
            {
                long nowMs = Store.NowMs();
                var active = state.Todos.Where(x => !x.Done).ToList();
                var urgent = active.Where(x => DockLevel(x, nowMs) != null)
                                   .OrderBy(x => Recurrence.EffectiveDue(x) ?? long.MaxValue).ToList();
                int idx = urgent.FindIndex(x => ReferenceEquals(x, t));
                if (idx >= 0) dockIndex = idx;
                UpdateDockStrip();
                FlashDockStrip(level);
                Log("dock reminder flash level=" + level + " index=" + dockIndex);
            }
            catch { }
        }

        // 边缘窄条上显示：时间 + 当前轮播到的未完成待办（标题 + 截止时间）+ 进度/未完成数量
        // 左右贴边竖排，顶部贴边横排；轮播每 4 秒切换一条（由 dockCycleTimer 驱动）
        // 2.1.8：临近截止（≤60 分钟）或已逾期的待办优先轮播，并高亮窄条（底色/描边/截止文字/徽标）
        private void UpdateDockStrip()
        {
            if (dockClock == null || dockStrip == null) return;
            var now = DateTime.Now;
            long nowMs = Store.NowMs();
            dockClock.Text = now.ToString("HH") + "\n" + now.ToString("mm");
            dockClockH.Text = now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            string summary, due = "", count;
            string level = null;
            var active = state.Todos.Where(t => !t.Done).ToList();
            active.Sort(CmpActive);
            // 临近提醒（≤60 分钟）与已逾期的待办单独成列，按截止时间升序优先轮播
            var urgent = active.Where(t => DockLevel(t, nowMs) != null)
                               .OrderBy(t => Recurrence.EffectiveDue(t) ?? long.MaxValue).ToList();
            var display = urgent.Count > 0 ? urgent : active;
            if (display.Count == 0)
            {
                dockIndex = 0;
                summary = state.Todos.Count == 0 ? "暂无待办" : "全部完成";
                count = "";
            }
            else
            {
                if (dockIndex < 0) dockIndex = 0;
                dockIndex %= display.Count;
                var cur = display[dockIndex];
                string title = cur.Title ?? "";
                if (title.Length > 30) title = title.Substring(0, 30) + "…";
                summary = title;
                due = DockDueText(cur, nowMs);
                count = display.Count > 1 ? (dockIndex + 1) + "/" + display.Count : "1项";
                level = DockLevel(cur, nowMs);
            }
            dockSummary.Text = summary;
            dockSummaryH.Text = summary;
            dockCount.Text = count;
            dockCountH.Text = count;
            if (dockDue != null)
            {
                dockDue.Text = due;
                dockDue.Visibility = string.IsNullOrEmpty(due) ? Visibility.Collapsed : Visibility.Visible;
            }
            if (dockDueH != null)
            {
                dockDueH.Text = due;
                dockDueH.Visibility = string.IsNullOrEmpty(due) ? Visibility.Collapsed : Visibility.Visible;
            }

            // 临近/逾期：高亮窄条；否则恢复普通样式
            if (level == null)
            {
                ApplyDockNormalLook();
                return;
            }
            try
            {
                DockPalette(level, state.Settings.Dark, out Color accent, out Color badge);
                var accentBrush = new SolidColorBrush(accent);
                string label = level == "over" ? "逾期" : "提醒";
                if (dockTint != null)
                {
                    dockTint.Background = accentBrush;
                    dockTint.Opacity = DOCK_TINT_BASE;
                    dockTint.Visibility = Visibility.Visible;
                }
                dockStrip.BorderBrush = accentBrush;
                dockStrip.BorderThickness = new Thickness(1.5);
                if (dockAlert != null)
                {
                    dockAlert.Background = new SolidColorBrush(badge);
                    dockAlert.Visibility = Visibility.Visible;
                }
                if (dockAlertH != null)
                {
                    dockAlertH.Background = new SolidColorBrush(badge);
                    dockAlertH.Visibility = Visibility.Visible;
                }
                if (dockAlertText != null) dockAlertText.Text = label;
                if (dockAlertTextH != null) dockAlertTextH.Text = label;
                if (dockDue != null)
                {
                    dockDue.Foreground = accentBrush;
                    dockDue.FontWeight = FontWeights.SemiBold;
                }
                if (dockDueH != null)
                {
                    dockDueH.Foreground = accentBrush;
                    dockDueH.FontWeight = FontWeights.SemiBold;
                }
                var strong = R("InkBrush");
                if (strong != null)
                {
                    dockSummary.Foreground = strong;
                    dockSummaryH.Foreground = strong;
                }
                dockSummary.FontWeight = FontWeights.SemiBold;
                dockSummaryH.FontWeight = FontWeights.SemiBold;
            }
            catch { }
        }

        /* ================= 拖动调整窗口大小 ================= */

        private void WireResize(Border handle, string dir)
        {
            bool active = false;
            double sx = 0, sy = 0, sl = 0, st = 0, sw = 0, sh = 0;
            handle.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ChangedButton != MouseButton.Left) return;
                Native.GetCursorPos(out Native.POINT pt);
                sx = pt.X; sy = pt.Y;
                sl = Left; st = Top; sw = Width; sh = Height;
                active = true;
                handle.CaptureMouse();
                HideTip();
                e.Handled = true;
            };
            handle.MouseMove += (s, e) =>
            {
                if (!active) return;
                Native.GetCursorPos(out Native.POINT pt);
                double sc = dpiScale <= 0 ? 1 : dpiScale;
                double dx = (pt.X - sx) / sc;
                double dy = (pt.Y - sy) / sc;
                double x = sl, y = st, w = sw, h = sh;
                if (dir.Contains("e")) w = sw + dx;
                if (dir.Contains("s")) h = sh + dy;
                if (dir.Contains("w")) { w = sw - dx; x = sl + dx; }
                if (dir.Contains("n")) { h = sh - dy; y = st + dy; }
                if (w < MIN_W) { w = MIN_W; if (dir.Contains("w")) x = sl + sw - MIN_W; }
                else if (w > MAX_W) { w = MAX_W; if (dir.Contains("w")) x = sl + sw - MAX_W; }
                if (h < MIN_H) { h = MIN_H; if (dir.Contains("n")) y = st + sh - MIN_H; }
                else if (h > MAX_H) { h = MAX_H; if (dir.Contains("n")) y = st + sh - MAX_H; }
                Left = x; Top = y; Width = w; Height = h;
            };
            handle.MouseLeftButtonUp += (s, e) =>
            {
                if (!active) return;
                active = false;
                handle.ReleaseMouseCapture();
            };
            handle.LostMouseCapture += (s, e) => { active = false; };
        }
    }
}
