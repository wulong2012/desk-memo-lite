using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace DeskMemo
{
    public partial class MainWindow : Window
    {
        private const double MIN_W = 280, MIN_H = 220, MAX_W = 920, MAX_H = 1400;
        private static readonly string[] WEEK = { "日", "一", "二", "三", "四", "五", "六" };
        private static readonly Dictionary<int, string> PRI_NAME = new Dictionary<int, string>
        {
            {1, "紧急重要"}, {2, "重要不紧急"}, {3, "紧急不重要"}, {4, "不重要不紧急"}
        };
        private const string ICON_CHECK = "M4.5,12.8 L9.1,17.4 L19.5,6.8";
        private const string ICON_EDIT = "M4,20 L8.6,19 L19,8.6 L15.4,5 L5,15.4 Z M13.8,6.6 L17.4,10.2";
        private const string ICON_TRASH = "M3,6 L21,6 M8,6 L8,4 L16,4 L16,6 M19,6 L18,20 L6,20 L5,6 M10,11 L10,16 M14,11 L14,16";
        private const string ICON_BELL = "M6,8 C6,4.7 8.7,2 12,2 C15.3,2 18,4.7 18,8 C18,15 21,17 21,17 L3,17 C3,17 6,15 6,8 Z M10.3,21 C10.9,22.2 13.1,22.2 13.7,21";
        private const string ICON_CLOCK = "M12,3 C7,3 3,7 3,12 C3,17 7,21 12,21 C17,21 21,17 21,12 C21,7 17,3 12,3 Z M12,7 L12,12 L15,14";

        private readonly AppState state;
        private Grid root;

        // 静态控件引用
        private Border panel, titleWrap, tip, dtpCard, topbar, appearance, composer, dockStrip, dockTint, dockAlert, dockAlertH, addBar, toolCapsule, passGuide, passGuideDim, clockSep1, clockSep2;
        private Grid panelRoot, dtp, presetMenu, clockArea;
        private Border presetCard;
        private StackPanel presetList;
        private StackPanel clockDateBlock;
        private StackPanel toastStack, listPanel, list, emptyState;
        private ScrollViewer listScroll;
        private UniformGrid dtpGrid, segTheme, segLunar, segPass, segPassInk, segStartup, segDock;
        private UniformGrid segRepeat, segRepeatDays, segRepeatWeekend, segBigWeek;
        private StackPanel repWeeklyPanel;
        private Grid repBigPanel;
        private TextBlock repDailyHint, repMonthlyHint;
        private TextBlock clockTime, clockDate, clockWeek, clockLunar, alphaVal, fontVal, dueText, dtpTitle, tipText, composerTitle, emptyHint, emptyTitle;
        private TextBlock quickLabel;
        private Border quickBox;
        private ColumnDefinition dueCol, dueGapCol;
        private TextBlock dockClock, dockSummary, dockCount, dockClockH, dockSummaryH, dockCountH, dockDue, dockDueH, dockAlertText, dockAlertTextH;
        private Grid dockCol, dockRow;
        private TextBlock verText;
        private Button btnPin, btnPass, btnAppearance, btnHide, btnDock, btnAdd, btnDelete, btnCancel, btnSave, btnOpenLogs;
        private Button btnPri1, btnPri2, btnPri3, btnPri4;
        private Button btnDue, btnQuickPreset, btnQuickMore, dueCal, dueClear, composerClose, dtpPrevYear, dtpPrev, dtpNext, dtpNextYear, dtpClear, dtpCancel, dtpOk, passGuideCancel, passGuideOk;
        private CheckBox passGuideNever;
        private Slider rngAlpha, rngFont;
        private TextBox fTitle;
        private ComboBox dtpHour, dtpMin;
        private TranslateTransform composerMove;
        private Border rzN, rzS, rzW, rzE, rzNW, rzNE, rzSW, rzSE;
        private Path rzMark;

        private readonly Dictionary<string, RowView> rows = new Dictionary<string, RowView>();
        private readonly List<Button> priButtons = new List<Button>();

        // 主题与不透明度
        private Color colPanelRgb, colSheetRgb, colInk, colInk2, colInk3, colLine, colLineStrong, colHover, colField,
            colTrack, colAccent, colAccentSoft, colLunar, colBorder, colP1, colP1Soft, colP1Solid, colP2, colP2Soft,
            colP3, colP3Soft, colP4, colP4Soft, colWarn, colSoon, colFlagRed;
        private bool hoverInside;
        private bool settingSlider;
        private bool settingFont;
        private bool lastNarrowLayout;
        private bool ready;
        private System.Windows.Media.Effects.Effect panelShadow;
        private bool capsuleDragArmed;
        private bool capsuleDragSuppressClick;
        private Point capsuleDragStart;

        // 添加 / 编辑
        private bool composerOpen;
        private bool editing;
        private string editingId;
        private int composerPri = 2;
        private long? dueDraft;
        private bool presetMenuBuilt;

        // 循环提醒（已确认的草稿，SaveComposer 落盘）
        private string repDraftMode = "";       // "" / daily / weekly / monthly
        private List<int> repDraftDays = new List<int>();
        private string repDraftWeekend = "none";
        private bool repDraftBigFirst = true;
        private int repDraftMonthDay = 0;

        // 日历弹窗内循环设置的工作副本（取消时丢弃）
        private string wRepMode = "";
        private List<int> wRepDays = new List<int>();
        private string wRepWeekend = "none";
        private bool wRepBigFirst = true;
        private int wRepMonthDay = 0;
        private bool wRepDaysAuto = true;
        private bool wRepMonthAuto = true;

        // 日期时间选择
        private int dpY, dpM, dpD, dpH, dpMi, dpViewY, dpViewM;
        private bool settingPicker;
        private bool pickerBuilt;

        // 悬停完整标题气泡
        private DispatcherTimer tipTimer;
        private RowView tipRow;

        private sealed class RowView
        {
            public Todo Todo;
            public Border Row;
            public Border PriBar;
            public Button Check;
            public TextBlock Title;
            public Button Tag;
            public Border DueBadge;
            public TextBlock DueText;
            public TextBlock RepeatMark;
            public Grid Tools;
            public Border Pulse;
            public Border Frame;
            public FrameworkElement Flag;
            public Path FlagPole;
            public Path FlagCloth;
            public bool TitleFaded; // 堆叠布局下标题超过 2 行被渐隐裁切
        }

        public MainWindow(AppState st)
        {
            state = st;
            InitializeWindow();
            LoadWindowBounds();
            WireEvents();
        }

        private void InitializeWindow()
        {
            var asm = Assembly.GetExecutingAssembly();
            string resName = null;
            foreach (var n in asm.GetManifestResourceNames())
            {
                if (n.EndsWith("UI.xaml", StringComparison.OrdinalIgnoreCase)) { resName = n; break; }
            }
            using (var s = asm.GetManifestResourceStream(resName))
            {
                if (s == null) throw new InvalidOperationException("找不到界面资源");
                root = (Grid)XamlReader.Load(s);
            }
            Content = root;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Title = "桌面备忘录";
            Topmost = state.Settings.AlwaysOnTop;
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei");

            panel = F<Border>("panel");
            panelRoot = F<Grid>("panelRoot");
            topbar = F<Border>("topbar");
            clockTime = F<TextBlock>("clockTime");
            clockDate = F<TextBlock>("clockDate");
            clockWeek = F<TextBlock>("clockWeek");
            clockLunar = F<TextBlock>("clockLunar");
            clockArea = F<Grid>("clockArea");
            clockDateBlock = F<StackPanel>("clockDateBlock");
            clockSep1 = F<Border>("clockSep1");
            clockSep2 = F<Border>("clockSep2");
            btnPin = F<Button>("btnPin");
            btnPass = F<Button>("btnPass");
            btnDock = F<Button>("btnDock");
            btnAppearance = F<Button>("btnAppearance");
            btnOpenLogs = F<Button>("btnOpenLogs");
            btnHide = F<Button>("btnHide");
            toastStack = F<StackPanel>("toastStack");
            listScroll = F<ScrollViewer>("listScroll");
            listPanel = F<StackPanel>("listPanel");
            list = F<StackPanel>("list");
            emptyState = F<StackPanel>("emptyState");
            emptyHint = F<TextBlock>("emptyHint");
            addBar = F<Border>("addBar");
            toolCapsule = F<Border>("toolCapsule");
            passGuide = F<Border>("passGuide");
            passGuideDim = F<Border>("passGuideDim");
            passGuideNever = F<CheckBox>("passGuideNever");
            passGuideCancel = F<Button>("passGuideCancel");
            passGuideOk = F<Button>("passGuideOk");
            btnAdd = F<Button>("btnAdd");
            appearance = F<Border>("appearance");
            rngAlpha = F<Slider>("rngAlpha");
            alphaVal = F<TextBlock>("alphaVal");
            rngFont = F<Slider>("rngFont");
            fontVal = F<TextBlock>("fontVal");
            emptyTitle = F<TextBlock>("emptyTitle");
            segTheme = F<UniformGrid>("segTheme");
            segLunar = F<UniformGrid>("segLunar");
            segPass = F<UniformGrid>("segPass");
            segPassInk = F<UniformGrid>("segPassInk");
            segStartup = F<UniformGrid>("segStartup");
            segDock = F<UniformGrid>("segDock");
            dockStrip = F<Border>("dockStrip");
            dockClock = F<TextBlock>("dockClock");
            dockSummary = F<TextBlock>("dockSummary");
            dockCount = F<TextBlock>("dockCount");
            dockClockH = F<TextBlock>("dockClockH");
            dockSummaryH = F<TextBlock>("dockSummaryH");
            dockCountH = F<TextBlock>("dockCountH");
            dockDue = F<TextBlock>("dockDue");
            dockDueH = F<TextBlock>("dockDueH");
            dockTint = F<Border>("dockTint");
            dockAlert = F<Border>("dockAlert");
            dockAlertH = F<Border>("dockAlertH");
            dockAlertText = F<TextBlock>("dockAlertText");
            dockAlertTextH = F<TextBlock>("dockAlertTextH");
            dockCol = F<Grid>("dockCol");
            dockRow = F<Grid>("dockRow");
            composer = F<Border>("composer");
            composerTitle = F<TextBlock>("composerTitle");
            composerClose = F<Button>("composerClose");
            titleWrap = F<Border>("titleWrap");
            fTitle = F<TextBox>("fTitle");
            btnPri1 = F<Button>("btnPri1");
            btnPri2 = F<Button>("btnPri2");
            btnPri3 = F<Button>("btnPri3");
            btnPri4 = F<Button>("btnPri4");
            btnDue = F<Button>("dueBtn");
            dueText = F<TextBlock>("dueText");
            quickLabel = F<TextBlock>("quickLabel");
            dueClear = F<Button>("dueClear");
            btnQuickPreset = F<Button>("btnQuickPreset");
            btnQuickMore = F<Button>("btnQuickMore");
            quickBox = F<Border>("quickBox");
            dueCol = F<ColumnDefinition>("dueCol");
            dueGapCol = F<ColumnDefinition>("dueGapCol");
            dueCal = F<Button>("dueCal");
            presetMenu = F<Grid>("presetMenu");
            presetCard = F<Border>("presetCard");
            presetList = F<StackPanel>("presetList");
            segRepeat = F<UniformGrid>("segRepeat");
            segRepeatDays = F<UniformGrid>("segRepeatDays");
            segRepeatWeekend = F<UniformGrid>("segRepeatWeekend");
            segBigWeek = F<UniformGrid>("segBigWeek");
            repWeeklyPanel = F<StackPanel>("repWeeklyPanel");
            repBigPanel = F<Grid>("repBigPanel");
            repDailyHint = F<TextBlock>("repDailyHint");
            repMonthlyHint = F<TextBlock>("repMonthlyHint");
            btnDelete = F<Button>("btnDelete");
            btnCancel = F<Button>("btnCancel");
            btnSave = F<Button>("btnSave");
            dtp = F<Grid>("dtp");
            dtpCard = F<Border>("dtpCard");
            dtpTitle = F<TextBlock>("dtpTitle");
            dtpPrevYear = F<Button>("dtpPrevYear");
            dtpPrev = F<Button>("dtpPrev");
            dtpNext = F<Button>("dtpNext");
            dtpNextYear = F<Button>("dtpNextYear");
            dtpGrid = F<UniformGrid>("dtpGrid");
            dtpHour = F<ComboBox>("dtpHour");
            dtpMin = F<ComboBox>("dtpMin");
            dtpClear = F<Button>("dtpClear");
            dtpCancel = F<Button>("dtpCancel");
            dtpOk = F<Button>("dtpOk");
            tip = F<Border>("tip");
            tipText = F<TextBlock>("tipText");
            rzN = F<Border>("rzN"); rzS = F<Border>("rzS"); rzW = F<Border>("rzW"); rzE = F<Border>("rzE");
            rzNW = F<Border>("rzNW"); rzNE = F<Border>("rzNE"); rzSW = F<Border>("rzSW"); rzSE = F<Border>("rzSE");
            rzMark = F<Path>("rzMark");
            composerMove = F<TranslateTransform>("composerMove");
            if (composerMove != null) composerMove.Changed += (s2, e2) => { if (presetMenu != null && presetMenu.Visibility == Visibility.Visible) PositionPresetMenu(); };
            if (panelRoot != null) panelRoot.SizeChanged += (s2, e2) => { if (presetMenu != null && presetMenu.Visibility == Visibility.Visible) PositionPresetMenu(); };
            verText = F<TextBlock>("verText");
            verText.Text = "桌面备忘录 轻量版  ·  v" + AppVersion();
            BuildPresetMenu();
        }

        /// <summary>当前程序版本号（取程序集版本，与 csproj 的 Version 一致）。</summary>
        public static string AppVersion()
        {
            try
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v == null) return "";
                if (v.Revision > 0) return v.Major + "." + v.Minor + "." + v.Build + "." + v.Revision;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
            catch { return ""; }
        }

        private T F<T>(string name) where T : class
        {
            return root.FindName(name) as T;
        }

        /* ================= 工具函数 ================= */

        public static void Log(string msg)
        {
            try
            {
                var f = Environment.GetEnvironmentVariable("MEMO_LOG");
                if (string.IsNullOrEmpty(f)) return;
                File.AppendAllText(f, DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + "\n");
            }
            catch { }
        }

        private static Color C(int r, int g, int b, int a = 255) => Color.FromArgb((byte)a, (byte)r, (byte)g, (byte)b);
        private static Color A(Color c, double alpha) =>
            Color.FromArgb((byte)Math.Round(Math.Max(0, Math.Min(1, alpha)) * 255), c.R, c.G, c.B);

        private Brush R(string key) => root.Resources[key] as Brush ?? Brushes.Transparent;

        private void SetRes(string key, Color c)
        {
            root.Resources[key] = new SolidColorBrush(c);
        }

        private static string FmtHM(long ms)
        {
            var d = Store.FromMs(ms);
            return d.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        private static int DayDiff(long ts, long now)
        {
            return (Store.FromMs(ts).Date - Store.FromMs(now).Date).Days;
        }

        private static string DayLabel(long ts, long now)
        {
            int diff = DayDiff(ts, now);
            if (diff == 0) return "今天";
            if (diff == 1) return "明天";
            var d = Store.FromMs(ts);
            return d.Month + "月" + d.Day + "日";
        }

        private static string FmtDeadline(long ts, long now)
        {
            int diff = DayDiff(ts, now);
            var d = Store.FromMs(ts);
            if (diff == 0) return "今天 " + FmtHM(ts);
            if (diff == 1) return "明天 " + FmtHM(ts);
            if (diff == -1) return "昨天 " + FmtHM(ts);
            string y = d.Year != Store.FromMs(now).Year ? d.Year + "年" : "";
            return y + d.Month + "月" + d.Day + "日 " + FmtHM(ts);
        }

        private static string HumanSpan(long ms)
        {
            long m = Math.Max(1, (long)Math.Round(ms / 60000.0));
            if (m < 60) return m + " 分钟";
            long h = m / 60;
            if (h < 24)
            {
                long rem = m % 60;
                return rem != 0 ? h + " 小时 " + rem + " 分" : h + " 小时";
            }
            return (h / 24) + " 天";
        }

        private static string FmtDueText(long? ts)
        {
            if (!ts.HasValue) return "未设置（不会提醒）";
            var d = Store.FromMs(ts.Value);
            var now = DateTime.Now;
            string y = d.Year != now.Year ? d.Year + "-" : "";
            return y + d.Month.ToString("00") + "-" + d.Day.ToString("00") + " 周" + WEEK[(int)d.DayOfWeek] + " " + FmtHM(ts.Value);
        }

        private static long RoundUp5(long ms)
        {
            const long step = 5 * 60000L;
            return (long)Math.Ceiling(ms / (double)step) * step;
        }

        private static double ClampSizeW(double w) => Math.Round(Math.Min(MAX_W, Math.Max(MIN_W, (!double.IsNaN(w) && !double.IsInfinity(w) && w > 0) ? w : 380)));
        private static double ClampSizeH(double h) => Math.Round(Math.Min(MAX_H, Math.Max(MIN_H, (!double.IsNaN(h) && !double.IsInfinity(h) && h > 0) ? h : 588)));

        /* ================= 外观 / 主题 ================= */

        private void ApplyChrome(bool rebuildList)
        {
            bool ghost = state.Settings.Passthrough; // 透明背景（只藏底色，文字保持清晰）
            bool dark = state.Settings.Dark;
            // 穿透模式文字颜色独立于主题：默认黑字（浅色壁纸），可切白字（深色壁纸）
            bool lightInk = state.Settings.PassInkWhite;

            Color Prgb, Srgb, panelSolid, segOn, ink, ink2, ink3, border, line, lineStrong, hover, field, track, accent, accentSoft, lunar;
            Color p1, p1s, p1solid, p2, p2s, p3, p3s, p4, p4s, warn, soon, flagRed;

            if (ghost && lightInk)
            {
                // 透明背景 + 深色主题：白字 + 黑色描边阴影，浮在任意桌面上都能看清
                Prgb = C(16, 18, 25); Srgb = C(27, 30, 38); panelSolid = C(26, 29, 36);
                segOn = C(255, 255, 255, 41); ink = Colors.White; ink2 = C(226, 232, 242); ink3 = C(180, 189, 204);
                border = C(255, 255, 255, 31); line = C(255, 255, 255, 42); lineStrong = C(255, 255, 255, 84);
                hover = C(255, 255, 255, 34); field = C(255, 255, 255, 30); track = C(255, 255, 255, 60);
                accent = C(143, 164, 255); accentSoft = C(143, 164, 255, 66); lunar = C(242, 197, 140);
                p1 = C(246, 164, 168); p1s = C(240, 166, 169, 60); p1solid = C(204, 90, 98);
                p2 = C(146, 184, 242); p2s = C(143, 180, 238, 56);      // 重要不紧急：蓝
                p3 = C(248, 176, 108); p3s = C(242, 173, 110, 56);      // 紧急不重要：橙
                p4 = C(140, 202, 164); p4s = C(134, 196, 158, 56);      // 不重要不紧急：绿
                warn = C(248, 200, 120); soon = C(255, 184, 124);
                flagRed = C(255, 126, 126);
            }
            else if (ghost)
            {
                // 透明背景 + 浅色主题：深色字 + 白色光晕
                Prgb = C(250, 249, 246); Srgb = C(252, 251, 249); panelSolid = C(252, 251, 249);
                segOn = Colors.White; ink = C(22, 24, 30); ink2 = C(52, 58, 72); ink3 = C(88, 96, 112);
                border = C(24, 27, 36, 20); line = C(24, 27, 36, 36); lineStrong = C(24, 27, 36, 78);
                hover = C(24, 27, 36, 30); field = C(24, 27, 36, 26); track = C(24, 27, 36, 52);
                accent = C(52, 90, 228); accentSoft = C(79, 110, 247, 54); lunar = C(150, 80, 24);
                p1 = C(174, 56, 64); p1s = C(179, 82, 90, 46); p1solid = C(179, 60, 68);
                p2 = C(40, 96, 196); p2s = C(58, 112, 201, 44);         // 重要不紧急：蓝
                p3 = C(198, 98, 18); p3s = C(203, 110, 28, 46);         // 紧急不重要：橙
                p4 = C(38, 130, 82); p4s = C(56, 139, 92, 46);          // 不重要不紧急：绿
                warn = C(150, 98, 10); soon = C(172, 78, 12);
                flagRed = C(206, 44, 50);
            }
            else if (dark)
            {
                Prgb = C(25, 27, 34); Srgb = C(27, 30, 38); panelSolid = C(26, 29, 36);
                segOn = C(255, 255, 255, 41); ink = C(238, 241, 246); ink2 = C(150, 160, 176); ink3 = C(107, 116, 132);
                border = C(255, 255, 255, 18); line = C(255, 255, 255, 22); lineStrong = C(255, 255, 255, 41);
                hover = C(255, 255, 255, 17); field = C(255, 255, 255, 19); track = C(255, 255, 255, 33);
                accent = C(124, 147, 255); accentSoft = C(124, 147, 255, 41); lunar = C(224, 168, 106);
                p1 = C(217, 132, 136); p1s = C(217, 132, 136, 41); p1solid = C(173, 70, 77);
                p2 = C(112, 160, 226); p2s = C(112, 160, 226, 41);      // 重要不紧急：蓝
                p3 = C(230, 146, 66); p3s = C(230, 146, 66, 41);        // 紧急不重要：橙
                p4 = C(104, 178, 134); p4s = C(104, 178, 134, 41);      // 不重要不紧急：绿
                warn = C(245, 180, 83); soon = C(251, 146, 60);
                flagRed = C(235, 88, 92);
            }
            else
            {
                Prgb = C(250, 249, 246); Srgb = C(252, 251, 249); panelSolid = C(250, 249, 246);
                segOn = Colors.White; ink = C(28, 30, 36); ink2 = C(107, 114, 128); ink3 = C(154, 161, 173);
                border = C(24, 27, 36, 15); line = C(24, 27, 36, 19); lineStrong = C(24, 27, 36, 36);
                hover = C(24, 27, 36, 13); field = C(24, 27, 36, 15); track = C(24, 27, 36, 26);
                accent = C(79, 110, 247); accentSoft = C(79, 110, 247, 31); lunar = C(168, 98, 44);
                p1 = C(179, 82, 90); p1s = C(179, 82, 90, 28); p1solid = C(179, 82, 90);
                p2 = C(58, 112, 201); p2s = C(58, 112, 201, 28);        // 重要不紧急：蓝
                p3 = C(203, 110, 28); p3s = C(203, 110, 28, 30);        // 紧急不重要：橙
                p4 = C(56, 139, 92); p4s = C(56, 139, 92, 30);          // 不重要不紧急：绿
                warn = C(168, 115, 15); soon = C(189, 90, 18);
                flagRed = C(214, 58, 63);
            }

            colPanelRgb = Prgb; colSheetRgb = Srgb;
            colInk = ink; colInk2 = ink2; colInk3 = ink3; colBorder = border; colLine = line; colLineStrong = lineStrong;
            colHover = hover; colField = field; colTrack = track; colAccent = accent; colAccentSoft = accentSoft; colLunar = lunar;
            colP1 = p1; colP1Soft = p1s; colP1Solid = p1solid; colP2 = p2; colP2Soft = p2s; colP3 = p3; colP3Soft = p3s;
            colP4 = p4; colP4Soft = p4s; colWarn = warn; colSoon = soon; colFlagRed = flagRed;

            double alpha = Math.Min(1, Math.Max(0.35, state.Settings.Alpha));
            // 透明背景：底色恒为全透明（不受不透明度滑杆影响），也不再随悬停变深
            double eff = ghost ? 0.0 : (hoverInside ? Math.Min(1, alpha + 0.07) : alpha);

            SetRes("PanelBgBrush", A(Prgb, eff));
            // 贴边窄条在透明背景下仍保留一层薄底，避免只剩字浮在桌面上看不清
            SetRes("DockBgBrush", A(Prgb, ghost ? 0.86 : eff));
            // 穿透模式下右上角功能区保留一块淡胶囊底板：既保证能稳定点中退出，也不影响整体纯文字观感
            SetRes("ToolbarBgBrush", ghost ? A(Prgb, lightInk ? 0.70 : 0.72) : C(0, 0, 0, 0));
            SetRes("ToolbarLineBrush", ghost ? A(ink3, 0.42) : C(0, 0, 0, 0));
            SetRes("SheetBgBrush", A(Srgb, ghost ? 0.985 : 0.975));
            SetRes("PanelSolidBrush", panelSolid);
            SetRes("SheetSolidBrush", ghost ? panelSolid : (dark ? C(26, 29, 36) : C(252, 251, 249)));
            SetRes("SegOnBrush", segOn);
            SetRes("InkBrush", ink);
            SetRes("Ink2Brush", ink2);
            SetRes("Ink3Brush", ink3);
            // 透明背景不画面板外框和投影，避免出现一圈灰罩
            SetRes("BorderBrush", ghost ? C(0, 0, 0, 0) : border);
            SetRes("LineBrush", line);
            SetRes("LineStrongBrush", lineStrong);
            SetRes("HoverBrush", hover);
            SetRes("FieldBrush", field);
            SetRes("TrackBrush", track);
            SetRes("AccentBrush", accent);
            SetRes("AccentSoftBrush", accentSoft);
            SetRes("LunarBrush", lunar);
            SetRes("P1Brush", p1); SetRes("P1SoftBrush", p1s); SetRes("P1SolidBrush", p1solid);
            SetRes("P2Brush", p2); SetRes("P2SoftBrush", p2s);
            SetRes("P3Brush", p3); SetRes("P3SoftBrush", p3s);
            SetRes("P4Brush", p4); SetRes("P4SoftBrush", p4s);
            SetRes("WarnInkBrush", warn);
            SetRes("SoonInkBrush", soon);
            SetRes("DangerHoverBrush", dark ? C(229, 72, 77, 51) : C(229, 72, 77, 51));

            UpdateSliderVisual();
            ApplyThemeUI();
            ApplyPassthroughUI();
            ApplyStartupUI();
            ApplyDockUI();

            // 穿透模式：纯文字无底，去掉面板投影，也彻底去掉整窗光晕/描边（光晕会糊掉字缘，导致难读）
            if (panelShadow == null) panelShadow = panel.Effect;
            panel.Effect = ghost ? null : panelShadow;
            panelRoot.Effect = null;

            if (ready)
            {
                SyncPriButtons();
                UpdateDueField();
                if (rebuildList)
                {
                    RenderList();
                    UpdateDueBadges(Store.NowMs());
                }
            }
        }

        private void UpdatePanelBgOnly()
        {
            bool ghost = state.Settings.Passthrough;
            double alpha = Math.Min(1, Math.Max(0.35, state.Settings.Alpha));
            double eff = ghost ? 0.0 : (hoverInside ? Math.Min(1, alpha + 0.07) : alpha);
            SetRes("PanelBgBrush", A(colPanelRgb, eff));
            SetRes("DockBgBrush", A(colPanelRgb, ghost ? 0.86 : eff));
        }

        private void SetHover(bool inside)
        {
            if (hoverInside == inside) return;
            hoverInside = inside;
            UpdatePanelBgOnly();
        }

        private void UpdateSliderVisual()
        {
            double alpha = Math.Min(1, Math.Max(0.35, state.Settings.Alpha));
            int pct = (int)Math.Round(alpha * 100);
            double frac = Math.Min(1, Math.Max(0, (pct - 35) / 65.0));
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            grad.GradientStops.Add(new GradientStop(colAccent, 0));
            grad.GradientStops.Add(new GradientStop(colAccent, frac));
            grad.GradientStops.Add(new GradientStop(colTrack, frac));
            grad.GradientStops.Add(new GradientStop(colTrack, 1));
            root.Resources["SliderBgBrush"] = grad;
            alphaVal.Text = pct + "%";
            if (rngAlpha != null)
            {
                settingSlider = true;
                rngAlpha.Value = pct;
                settingSlider = false;
            }
        }

        private void ApplyThemeUI()
        {
            ApplySeg(segTheme, state.Settings.Dark);
            ApplySeg(segLunar, state.Settings.ShowLunar);
        }

        private void ApplyPassthroughUI()
        {
            bool on = state.Settings.Passthrough;
            btnPass.Tag = on ? "on" : null;
            btnPass.ToolTip = on
                ? "穿透模式已开启：点击退出（右上角功能区不穿透；托盘右键「退出穿透模式」或 Ctrl+Alt+M 也可退出）"
                : "穿透模式：纯文字透明阅读，背景全透明，空白处点击穿透，文字/图标处点击不触发操作；从右上角按钮或托盘右键可退出（Ctrl+Alt+M 切换）";
            ApplySeg(segPass, on);
            ApplySeg(segPassInk, state.Settings.PassInkWhite);
            // 穿透模式：隐藏底部「添加待办」与空列表里的添加入口提示，避免影响阅读
            if (addBar != null) addBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            if (emptyHint != null) emptyHint.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            // 穿透模式走“纯文字无底”：连顶栏分隔线也去掉
            if (topbar != null) topbar.BorderThickness = on ? new Thickness(0) : new Thickness(0, 0, 0, 1);
            // 透明背景时底色恒为全透明，不透明度滑杆不再起作用，置灰提示
            if (rngAlpha != null)
            {
                rngAlpha.IsEnabled = !on;
                rngAlpha.Opacity = on ? 0.4 : 1;
            }
            if (alphaVal != null) alphaVal.Opacity = on ? 0.4 : 1;
            // 穿透模式：右上角胶囊热区增大（更大的内边距），留出更多空白可直接按住拖动，减少误点图标
            if (toolCapsule != null)
            {
                toolCapsule.Padding = on ? new Thickness(16, 7, 16, 7) : new Thickness(2, 0, 2, 0);
            }
        }

        private void ApplyStartupUI()
        {
            ApplySeg(segStartup, state.Settings.Startup);
        }

        private void ApplyDockUI()
        {
            ApplySeg(segDock, state.Settings.DockAuto);
        }

        // 分段按钮：第 1 个为“关闭/浅色”(false)，第 2 个为“开启/深色”(true)。
        // Tag 被样式用作选中标记(on)，所以选项值不能存 Tag，改由子项序号决定。
        private static void ApplySeg(UniformGrid grid, bool on)
        {
            if (grid == null) return;
            int i = 0;
            foreach (var obj in grid.Children)
            {
                if (obj is Button b) b.Tag = (i == 1) == on ? "on" : null;
                i++;
            }
        }

        private static void WireSeg(UniformGrid grid, Action<bool> onClick)
        {
            if (grid == null) return;
            int i = 0;
            foreach (var obj in grid.Children)
            {
                if (obj is Button b)
                {
                    bool val = i == 1;
                    b.Click += (s, e) => onClick(val);
                }
                i++;
            }
        }

        private void ApplyPinUI()
        {
            btnPin.Tag = state.Settings.AlwaysOnTop ? "on" : null;
        }

        /* ================= 时钟与农历 ================= */

        private string lastDayKey = "";

        private void UpdateClock()
        {
            var now = DateTime.Now;
            clockTime.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (docked) UpdateDockStrip();
            string key = now.Year + "-" + now.Month + "-" + now.Day;
            if (key != lastDayKey)
            {
                lastDayKey = key;
                // 日期与星期分两行，压缩顶栏横向占用
                // 上行为星期，下行为日期
                clockDate.Text = "周" + WEEK[(int)now.DayOfWeek];
                clockWeek.Text = now.Month + "月" + now.Day + "日";
                string text = Lunar.Text(now);
                clockLunar.Text = string.IsNullOrEmpty(text) ? "" : text;
                string gz = Lunar.Ganzhi(now);
                clockLunar.ToolTip = string.IsNullOrEmpty(gz) ? null : gz;
                System.Windows.Controls.ToolTipService.SetInitialShowDelay(clockLunar, 300);
                UpdateTopbarFit();
            }
            UpdateTopbarFit();
        }

        /* ================= 字号 / 顶栏自适应 ================= */

        private static double ClampFont(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return 13;
            v = Math.Round(v * 2) / 2;
            return Math.Min(18, Math.Max(11, v));
        }

        private double ContentFont => ClampFont(state.Settings.FontSize);
        private double SmallFont => Math.Max(9, Math.Round((ContentFont - 2.5) * 2) / 2);

        // 窄窗口或大字号（>14）时，行内元信息（优先级/截止）另起一行放在标题下方，标题换行完整显示
        private bool IsStackedLayout()
        {
            double w = panelRoot != null ? panelRoot.ActualWidth : ActualWidth;
            return (w > 0 && w < 320) || ContentFont > 14;
        }

        private static double MeasureTb(TextBlock tb, double dpi)
        {
            if (tb == null || string.IsNullOrEmpty(tb.Text)) return 0;
            var ft = new FormattedText(tb.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch), tb.FontSize,
                Brushes.Black, dpi <= 0 ? 1 : dpi);
            return Math.Ceiling(ft.WidthIncludingTrailingWhitespace);
        }

        // 顶栏自适应：右侧胶囊独占一列、始终完整显示；左侧时间区只按可用宽度取舍：
        // 放不下时依次隐藏农历 → 日期/星期（仍放不下由列边界裁切，胶囊在其上层）
        private void UpdateTopbarFit()
        {
            if (clockArea == null || clockArea.ActualWidth <= 0) return;
            double dpi = dpiScale <= 0 ? 1 : dpiScale;
            double avail = clockArea.ActualWidth;
            double wTime = MeasureTb(clockTime, dpi);
            double wDate = Math.Max(MeasureTb(clockDate, dpi), MeasureTb(clockWeek, dpi));
            double wLunar = MeasureTb(clockLunar, dpi);
            double sep = clockSep1.Width + clockSep1.Margin.Left + clockSep1.Margin.Right;
            bool showDate = wTime + sep + wDate <= avail + 0.5;
            // 设置里关闭「农历」时始终隐藏；开启时再按宽度决定是否放得下
            bool showLunar = state.Settings.ShowLunar && !string.IsNullOrEmpty(clockLunar.Text)
                && showDate && wTime + sep + wDate + sep + wLunar <= avail + 0.5;
            clockDateBlock.Visibility = showDate ? Visibility.Visible : Visibility.Collapsed;
            clockSep1.Visibility = showDate ? Visibility.Visible : Visibility.Collapsed;
            clockLunar.Visibility = showLunar ? Visibility.Visible : Visibility.Collapsed;
            clockSep2.Visibility = showLunar ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ApplyFontSize(bool rebuildList)
        {
            double fs = ClampFont(state.Settings.FontSize);
            state.Settings.FontSize = fs;
            double k = fs / 13.0;
            if (clockTime != null) clockTime.FontSize = Math.Round(22 * k);
            if (clockDate != null) clockDate.FontSize = Math.Round(12 * k * 2) / 2;
            if (clockWeek != null) clockWeek.FontSize = Math.Round(12 * k * 2) / 2;
            if (clockLunar != null) clockLunar.FontSize = Math.Round(12 * k * 2) / 2;
            if (clockSep1 != null)
            {
                double sh = Math.Max(14, Math.Round(20 * k));
                clockSep1.Height = sh;
                clockSep2.Height = sh;
            }
            if (emptyTitle != null) emptyTitle.FontSize = fs;
            if (emptyHint != null) emptyHint.FontSize = Math.Max(9, Math.Round((fs - 1.5) * 2) / 2);
            if (fTitle != null) fTitle.FontSize = fs;
            if (rngFont != null)
            {
                settingFont = true;
                rngFont.Value = fs;
                settingFont = false;
            }
            if (fontVal != null) fontVal.Text = fs.ToString("0.#", CultureInfo.InvariantCulture);
            UpdateTopbarFit();
            if (ready && rebuildList) RenderList();
        }

        /* ================= 列表渲染 ================= */

        private static int CmpActive(Todo a, Todo b)
        {
            if (a.Priority != b.Priority) return a.Priority - b.Priority;
            long? ad = Recurrence.EffectiveDue(a), bd = Recurrence.EffectiveDue(b);
            if (ad.HasValue && bd.HasValue && ad.Value != bd.Value) return ad.Value.CompareTo(bd.Value);
            if (ad.HasValue && !bd.HasValue) return -1;
            if (!ad.HasValue && bd.HasValue) return 1;
            return a.CreatedAt.CompareTo(b.CreatedAt);
        }

        private void RenderList()
        {
            HideTip();
            double scroll = listScroll.VerticalOffset;
            rows.Clear();
            list.Children.Clear();
            var active = state.Todos.Where(t => !t.Done).ToList();
            active.Sort(CmpActive);
            var done = state.Todos.Where(t => t.Done).ToList();
            done.Sort((a, b) => (b.CompletedAt ?? 0).CompareTo(a.CompletedAt ?? 0));

            foreach (var t in active) AddRow(t);
            if (done.Count > 0)
            {
                list.Children.Add(BuildGroupLabel("已完成 · " + done.Count));
                foreach (var t in done) AddRow(t);
            }
            emptyState.Visibility = state.Todos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            listScroll.UpdateLayout();
            if (scroll > 0) listScroll.ScrollToVerticalOffset(scroll);
            UpdateDockStrip();
        }

        private void AddRow(Todo t)
        {
            var rv = BuildRow(t);
            rows[t.Id] = rv;
            list.Children.Add(rv.Row);
        }

        private FrameworkElement BuildGroupLabel(string text)
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var tb = new TextBlock
            {
                Text = text, FontSize = SmallFont, FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(12, 6, 8, 4), VerticalAlignment = VerticalAlignment.Center
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            var line = new Border { Height = 1, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            line.SetResourceReference(Border.BackgroundProperty, "LineBrush");
            Grid.SetColumn(line, 1);
            grid.Children.Add(tb);
            grid.Children.Add(line);
            return grid;
        }

        private static string PriBrushKey(int pri) => "P" + pri + "Brush";
        private static string PriSoftBrushKey(int pri) => "P" + pri + "SoftBrush";

        private FrameworkElement MakeIcon(string data, double size, bool bindButton)
        {
            var grid = new Grid { Width = 24, Height = 24 };
            var p = new Path
            {
                Data = Geometry.Parse(data),
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = Brushes.Transparent
            };
            if (bindButton)
            {
                p.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,
                        typeof(ButtonBase), 1)
                });
            }
            grid.Children.Add(p);
            return new Viewbox { Width = size, Height = size, Child = grid };
        }

        private FrameworkElement MakeStaticIcon(string data, double size, Brush stroke)
        {
            var grid = new Grid { Width = 24, Height = 24 };
            var p = new Path
            {
                Data = Geometry.Parse(data),
                StrokeThickness = 1.9,
                Stroke = stroke,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = Brushes.Transparent
            };
            grid.Children.Add(p);
            return new Viewbox { Width = size, Height = size, Child = grid };
        }

        private RowView BuildRow(Todo t)
        {
            int pri = Math.Min(4, Math.Max(1, t.Priority));
            Brush priBrush = R(PriBrushKey(pri));
            Brush priSoft = R(PriSoftBrushKey(pri));

            var rv = new RowView { Todo = t };
            bool pass = state.Settings.Passthrough; // 穿透模式=纯阅读：所有交互控件不响应，悬停不变色也不弹工具
            double fs = ContentFont, smallFs = SmallFont;
            bool stacked = IsStackedLayout();
            var row = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = Brushes.Transparent,
                Margin = new Thickness(0, 0, 0, 2),
                Padding = new Thickness(0)
            };
            rv.Row = row;
            row.Resources["PriBrush"] = priBrush;
            row.Resources["PriSoftBrush"] = priSoft;

            var outer = new Grid();
            var priBar = new Border
            {
                Width = 5, CornerRadius = new CornerRadius(2.5),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch,
                Margin = new Thickness(4, 9, 0, 9),
                Background = priBrush,
                Opacity = t.Done ? 0.22 : 0.92,
                IsHitTestVisible = false
            };
            rv.PriBar = priBar;
            outer.Children.Add(priBar);

            var pulse = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1.5),
                Opacity = 0,
                IsHitTestVisible = false
            };
            rv.Pulse = pulse;
            outer.Children.Add(pulse);

            // 点「我知道了」后的细框：未逾期红色，已逾期灰色（仅 1px，不额外加高行）
            var frame = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            rv.Frame = frame;
            outer.Children.Add(frame);

            var content = new Grid { Margin = new Thickness(12, 8, 6, 8) };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (stacked)
            {
                content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            var check = new Button
            {
                Style = (Style)root.FindResource("CheckBtnStyle"),
                Margin = new Thickness(0, 1, 9, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Tag = t.Done ? "done" : null
            };
            rv.Check = check;
            check.IsHitTestVisible = !pass;
            check.Focusable = !pass;
            Grid.SetColumn(check, 0);
            if (stacked) Grid.SetRowSpan(check, 2);
            content.Children.Add(check);

            var title = new TextBlock
            {
                Text = t.Title,
                FontSize = fs,
                FontWeight = FontWeights.Medium,
                // 穿透模式纯阅读 / 窄窗口 / 大字号：标题换行完整显示（不截断、不靠悬停气泡）
                TextWrapping = (pass || stacked) ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextTrimming = TextTrimming.None,
                ClipToBounds = true,
                VerticalAlignment = stacked ? VerticalAlignment.Top : VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, t.Done ? "Ink3Brush" : "InkBrush");
            if (t.Done) title.TextDecorations = TextDecorations.Strikethrough;
            double stackLineH = 0;
            if (stacked)
            {
                // 固定行高，便于精确限制为 2 行
                stackLineH = Math.Round(fs * 1.42);
                title.LineHeight = stackLineH;
                title.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
            if (!pass && !stacked)
            {
                title.SizeChanged += (s, e) => UpdateFadeMask(title);
                title.LayoutUpdated += (s, e) => UpdateFadeMask(title);
            }
            rv.Title = title;
            Grid.SetColumn(title, 1);

            // 已确认提醒的旗标：未逾期红色，逾期灰色；不占用额外行高
            var flagGrid = new Grid { Width = 24, Height = 24 };
            var flagPole = new Path
            {
                Data = Geometry.Parse("M6,3 L6,21"),
                StrokeThickness = 2.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Fill = Brushes.Transparent
            };
            var flagCloth = new Path
            {
                Data = Geometry.Parse("M7,4 C10,2.4 12,5.2 15,3.5 C17,2.4 19,2.8 21,3.8 L21,13.4 C19,12.4 17,12 15,13 C12,14.6 10,12 7,13.6 Z"),
                StrokeThickness = 1.3,
                StrokeLineJoin = PenLineJoin.Round
            };
            flagGrid.Children.Add(flagPole);
            flagGrid.Children.Add(flagCloth);
            var flag = new Viewbox
            {
                Width = 13, Height = 13, Child = flagGrid,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0),
                Visibility = Visibility.Collapsed
            };
            rv.Flag = flag;
            rv.FlagPole = flagPole;
            rv.FlagCloth = flagCloth;
            if (stacked)
            {
                flag.VerticalAlignment = VerticalAlignment.Top;
                flag.Margin = new Thickness(0, 3, 5, 0);
            }

            var titleBox = new Grid();
            titleBox.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleBox.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(flag, 0);
            titleBox.Children.Add(flag);
            if (stacked)
            {
                // 堆叠布局：标题限高 2 行，超过部分裁掉并做底部渐隐
                double lh = stackLineH;
                var titleHost = new Border
                {
                    ClipToBounds = true,
                    MaxHeight = lh * 2 + 0.5,
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = title
                };
                title.SizeChanged += (s, e) => UpdateStackedTitleFade(rv, title, titleHost, lh);
                Grid.SetColumn(titleHost, 1);
                titleBox.Children.Add(titleHost);
            }
            else
            {
                Grid.SetColumn(title, 1);
                titleBox.Children.Add(title);
            }
            Grid.SetColumn(titleBox, 1);
            if (stacked) Grid.SetRow(titleBox, 0);
            content.Children.Add(titleBox);
            if (!pass && !stacked) UpdateFadeMask(title);

            var meta = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var tag = new Button { Style = (Style)root.FindResource("TagBtnStyle"), VerticalAlignment = VerticalAlignment.Center };
            var tagContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            tagContent.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = priBrush, VerticalAlignment = VerticalAlignment.Center });
            var tagText = new TextBlock
            {
                Text = PRI_NAME[pri], FontSize = smallFs, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
            };
            tagText.SetResourceReference(TextBlock.ForegroundProperty, "Ink2Brush");
            tagContent.Children.Add(tagText);
            tag.Content = tagContent;
            tag.IsHitTestVisible = !pass;
            tag.Focusable = !pass;
            tag.Click += (s, e) =>
            {
                if (state.Settings.Passthrough) return;
                t.Priority = (t.Priority % 4) + 1;
                LogBook.Touch(t);
                Persist();
                RenderList();
                UpdateDueBadges(Store.NowMs());
            };
            if (t.Done) tag.Opacity = 0.5;
            rv.Tag = tag;
            meta.Children.Add(tag);

            // 循环标记（仅循环待办显示，悬停看规则与累计次数）
            var repMark = new TextBlock
            {
                Text = "↻", FontSize = smallFs, Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
            };
            repMark.SetResourceReference(TextBlock.ForegroundProperty, "Ink3Brush");
            rv.RepeatMark = repMark;
            if (t.Done) repMark.Opacity = 0.5;
            meta.Children.Add(repMark);

            var dueBadge = new Border
            {
                CornerRadius = new CornerRadius(5), Padding = new Thickness(4, 2, 4, 2),
                Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            var dueText = new TextBlock { Text = "", FontSize = smallFs, VerticalAlignment = VerticalAlignment.Center };
            dueBadge.Child = dueText;
            rv.DueBadge = dueBadge;
            rv.DueText = dueText;
            if (t.Done) dueBadge.Opacity = 0.5;
            meta.Children.Add(dueBadge);
            if (stacked)
            {
                Grid.SetRow(meta, 1); Grid.SetColumn(meta, 1);
                meta.Margin = new Thickness(0, 4, 0, 0);
                meta.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else
            {
                Grid.SetRow(meta, 0); Grid.SetColumn(meta, 2);
            }
            content.Children.Add(meta);

            var tools = new Grid
            {
                Width = 0, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0
            };
            var toolPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var editBtn = new Button
            {
                Style = (Style)root.FindResource("ToolBtnStyle"), ToolTip = "编辑",
                Content = MakeIcon(ICON_EDIT, 13, true), Margin = new Thickness(0, 0, 1, 0)
            };
            editBtn.Click += (s, e) => OpenComposer(t);
            var delBtn = new Button
            {
                Style = (Style)root.FindResource("ToolBtnStyle"), Tag = "del", ToolTip = "删除",
                Content = MakeIcon(ICON_TRASH, 13, true)
            };
            delBtn.Click += (s, e) => DeleteTodo(t);
            toolPanel.Children.Add(editBtn);
            toolPanel.Children.Add(delBtn);
            tools.Children.Add(toolPanel);
            rv.Tools = tools;
            tools.IsHitTestVisible = !pass;
            Grid.SetColumn(tools, 3);
            if (stacked) Grid.SetRowSpan(tools, 2);
            content.Children.Add(tools);

            row.Child = outer;
            outer.Children.Add(content);

            check.Click += (s, e) =>
            {
                if (state.Settings.Passthrough) return;
                ToggleDone(t);
            };

            row.MouseEnter += (s, e) =>
            {
                if (state.Settings.Passthrough) return; // 穿透模式纯阅读：悬停不铺底色、不弹编辑/删除、不出气泡
                row.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
                AnimateTools(rv, true);
                if (!stacked || rv.TitleFaded) ScheduleTip(rv);
            };
            row.MouseLeave += (s, e) =>
            {
                row.Background = Brushes.Transparent;
                if (state.Settings.Passthrough) { HideTip(); return; }
                AnimateTools(rv, false);
                HideTip();
            };

            ApplyDue(rv, Store.NowMs());
            return rv;
        }

        private void AnimateTools(RowView rv, bool open)
        {
            var anim = new DoubleAnimation(open ? 45 : 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            rv.Tools.BeginAnimation(WidthProperty, anim);
            var oa = new DoubleAnimation(open ? 1 : 0, TimeSpan.FromMilliseconds(open ? 130 : 120));
            rv.Tools.BeginAnimation(OpacityProperty, oa);
        }

        // 标题 TextBlock 的实际渲染宽度在溢出时会等于完整文字宽度（大于所在列宽），
        // ActualWidth 不能当作"可用宽度"；这里统一取布局槽宽度（扣除左右外边距）。
        private static double TitleAvailWidth(TextBlock tb)
        {
            var slot = LayoutInformation.GetLayoutSlot(tb);
            double w = slot.Width;
            if (w > 0 && !double.IsInfinity(w)) return Math.Max(0, w - tb.Margin.Left - tb.Margin.Right);
            return tb.ActualWidth;
        }

        private static void UpdateFadeMask(TextBlock tb)
        {
            double w = TitleAvailWidth(tb);
            if (w <= 0 || double.IsInfinity(w))
            {
                tb.OpacityMask = null;
                return;
            }
            double startPx = w > 30 ? w - 30 : 0;
            var old = tb.OpacityMask as LinearGradientBrush;
            if (old != null && old.GradientStops.Count == 3 && Math.Abs(old.GradientStops[1].Offset * w - startPx) < 0.5) return;
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            double start = w > 30 ? startPx / w : 0;
            g.GradientStops.Add(new GradientStop(Colors.Black, 0));
            g.GradientStops.Add(new GradientStop(Colors.Black, start));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
            tb.OpacityMask = g;
        }

        // 堆叠布局（窄窗口/大字号）：标题超过 2 行时，对第 2 行下半段做渐隐提示「下面还有内容」
        private static void UpdateStackedTitleFade(RowView rv, TextBlock title, Border host, double lineH)
        {
            if (rv == null || title == null || host == null) return;
            double full = title.ActualHeight;
            double limit = lineH * 2;
            bool over = full > limit + 0.6;
            rv.TitleFaded = over;
            if (!over)
            {
                if (host.OpacityMask != null) host.OpacityMask = null;
                return;
            }
            // 以宿主（2 行高）为坐标：从 1.2 行位置开始渐隐，到第 2 行底部完全透明
            double h = host.ActualHeight > 0.5 ? host.ActualHeight : limit;
            double start = Math.Max(0, Math.Min(0.95, (lineH * 1.2) / h));
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(Colors.Black, 0));
            g.GradientStops.Add(new GradientStop(Colors.Black, start));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
            host.OpacityMask = g;
        }

        private bool TitleOverflows(TextBlock tb)
        {
            double avail = TitleAvailWidth(tb);
            if (avail <= 0 || string.IsNullOrEmpty(tb.Text)) return false;
            try
            {
                var tf = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
                var ft = new FormattedText(tb.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, tb.FontSize,
                    Brushes.Black, VisualTreeHelper.GetDpi(tb).PixelsPerDip);
                return ft.WidthIncludingTrailingWhitespace > avail + 1;
            }
            catch { return false; }
        }

        private void ScheduleTip(RowView rv)
        {
            if (tipTimer == null)
            {
                tipTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                tipTimer.Tick += (s, e) =>
                {
                    tipTimer.Stop();
                    var target = tipRow;
                    if (target == null || target.Row == null || !target.Row.IsMouseOver) return;
                    if (!TitleOverflows(target.Title) && !target.TitleFaded) return;
                    ShowTip(target.Todo.Title, target.Title);
                };
            }
            tipTimer.Stop();
            tipRow = rv;
            // 悬停时编辑/删除按钮会把标题列挤窄约 45px，溢出判断要等按钮展开后再做，
            // 因此这里不预判，统一交给 300ms 后的 Tick 用最终列宽检查。
            tipTimer.Start();
        }

        private void ShowTip(string text, TextBlock anchor)
        {
            tipText.Text = text;
            tip.Visibility = Visibility.Visible;
            tip.Measure(new Size(tip.MaxWidth, double.PositiveInfinity));
            Size ds = tip.DesiredSize;
            Point p = anchor.TranslatePoint(new Point(0, 0), panelRoot);
            double maxLeft = Math.Max(10, panelRoot.ActualWidth - ds.Width - 10);
            double left = Math.Min(Math.Max(10, p.X), maxLeft);
            double top = p.Y + anchor.ActualHeight + 7;
            if (top + ds.Height > panelRoot.ActualHeight - 10) top = p.Y - ds.Height - 7;
            top = Math.Max(8, top);
            tip.Margin = new Thickness(Math.Round(left), Math.Round(top), 0, 0);
        }

        private void HideTip()
        {
            if (tipTimer != null) tipTimer.Stop();
            tipRow = null;
            if (tip != null) tip.Visibility = Visibility.Collapsed;
        }

        /* ================= 截止徽标 ================= */

        private void UpdateDueBadges(long now)
        {
            foreach (var kv in rows)
            {
                var rv = kv.Value;
                if (!rows.ContainsKey(rv.Todo.Id)) continue;
                ApplyDue(rv, now);
            }
        }

        private void ApplyDue(RowView rv, long now)
        {
            var t = rv.Todo;
            bool repeating = Recurrence.IsOn(t);
            if (rv.RepeatMark != null)
            {
                rv.RepeatMark.Visibility = repeating ? Visibility.Visible : Visibility.Collapsed;
                rv.RepeatMark.ToolTip = repeating ? Recurrence.DetailTooltip(t) : null;
            }
            if (!t.Deadline.HasValue)
            {
                rv.DueBadge.Visibility = Visibility.Collapsed;
                ApplyAckMark(rv, now);
                return;
            }
            rv.DueBadge.Visibility = Visibility.Visible;
            long dl = t.Deadline.Value;
            long remain = dl - now;
            string text;
            string cls = "";
            bool repeatOver = repeating && !t.Done && t.OverdueStreak > 0 && t.LastMissedDeadline.HasValue;
            if (t.Done)
            {
                text = FmtDeadline(dl, now);
            }
            else if (repeatOver)
            {
                long miss = t.LastMissedDeadline.Value;
                text = t.OverdueStreak <= 1
                    ? "已逾期 " + HumanSpan(now - miss)
                    : "已逾期 " + t.OverdueStreak + " 次，本次逾期 " + HumanSpan(now - miss);
                cls = "over";
            }
            else if (remain <= 0)
            {
                text = "已逾期 " + HumanSpan(now - dl);
                cls = "over";
            }
            else
            {
                double mins = remain / 60000.0;
                if (mins <= 5) { text = "剩 " + Math.Max(1, (int)Math.Ceiling(mins)) + " 分钟"; cls = "urgent"; }
                else if (mins <= 30) { text = "剩 " + (int)Math.Ceiling(mins) + " 分钟"; cls = "soon"; }
                else if (mins <= 60) { text = "剩 " + (int)Math.Ceiling(mins) + " 分钟"; cls = "warn"; }
                else text = FmtDeadline(dl, now);
            }
            rv.DueText.Text = text;
            rv.DueBadge.ToolTip = repeating ? Recurrence.DetailTooltip(t) : null;
            ApplyAckMark(rv, now);
            // 该级别提醒已被用户点「我知道了」确认：不再用高亮/醒目样式显示
            bool acked = !t.Done && (
                (cls == "urgent" && t.Acked("5")) ||
                (cls == "soon" && t.Acked("30")) ||
                (cls == "warn" && t.Acked("60")) ||
                (cls == "over" && t.Acked("over")));
            if (acked)
            {
                rv.DueBadge.Background = Brushes.Transparent;
                rv.DueText.Foreground = R("Ink2Brush");
                rv.DueText.FontWeight = FontWeights.Medium;
                return;
            }
            switch (cls)
            {
                case "urgent":
                    rv.DueBadge.Background = R("P1SolidBrush");
                    rv.DueText.Foreground = Brushes.White;
                    rv.DueText.FontWeight = FontWeights.SemiBold;
                    break;
                case "over":
                    rv.DueBadge.Background = R("P1SoftBrush");
                    rv.DueText.Foreground = R("P1Brush");
                    rv.DueText.FontWeight = FontWeights.SemiBold;
                    break;
                case "soon":
                    rv.DueBadge.Background = Brushes.Transparent;
                    rv.DueText.Foreground = R("SoonInkBrush");
                    rv.DueText.FontWeight = FontWeights.SemiBold;
                    break;
                case "warn":
                    rv.DueBadge.Background = Brushes.Transparent;
                    rv.DueText.Foreground = R("WarnInkBrush");
                    rv.DueText.FontWeight = FontWeights.Medium;
                    break;
                default:
                    rv.DueBadge.Background = Brushes.Transparent;
                    rv.DueText.Foreground = R("Ink2Brush");
                    rv.DueText.FontWeight = FontWeights.Medium;
                    break;
            }
        }

        // 已点过「我知道了」的待办：加一圈很细的框 + 小旗标。
        // 未逾期：红框 + 红旗（已确认提醒）；已逾期：灰框 + 灰旗（提醒过但逾期）。
        private void ApplyAckMark(RowView rv, long now)
        {
            var t = rv.Todo;
            bool ackedAny = t.Acked("60") || t.Acked("30") || t.Acked("5") || t.Acked("over");
            if (t.Done || !ackedAny || !t.Deadline.HasValue)
            {
                rv.Frame.Visibility = Visibility.Collapsed;
                rv.Flag.Visibility = Visibility.Collapsed;
                return;
            }
            bool overdue = t.Deadline.Value <= now;
            Color c = overdue ? colInk3 : colFlagRed;
            rv.Frame.BorderBrush = new SolidColorBrush(A(c, overdue ? 0.78 : 0.72));
            rv.Frame.Background = new SolidColorBrush(A(c, overdue ? 0.06 : 0.07));
            var markBrush = new SolidColorBrush(A(c, 0.96));
            rv.FlagPole.Stroke = markBrush;
            rv.FlagCloth.Fill = markBrush;
            rv.FlagCloth.Stroke = markBrush;
            rv.Frame.Visibility = Visibility.Visible;
            rv.Flag.Visibility = Visibility.Visible;
        }

        /* ================= 数据操作 ================= */

        private void ToggleDone(Todo t)
        {
            if (state.Settings.Passthrough) return; // 穿透模式纯阅读，禁止勾选完成
            long nowMs = Store.NowMs();
            if (Recurrence.IsOn(t) && !t.Done)
            {
                // 循环待办：完成当前周期 → 记录本次完成并自动滚到下一周期（列表里仍保持未完成）
                CompleteRecurringCycle(t, nowMs);
                DropToastsByTag("rem:" + t.Id);
                StopPulse(t.Id);
                LogBook.Touch(t);
                Persist();
                RenderList();
                UpdateDueBadges(nowMs);
                long? nextDl = t.Deadline;
                PushToast(new ToastSpec
                {
                    Level = "plain",
                    Msg = "已完成本轮「" + t.Title + "」",
                    Sub = nextDl.HasValue ? ("下次 " + FmtDeadline(nextDl.Value, nowMs)) : "",
                    Icon = "bell",
                    Duration = 3800
                });
                return;
            }
            t.Done = !t.Done;
            t.CompletedAt = t.Done ? (long?)nowMs : null;
            if (t.Done) { DropToastsByTag("rem:" + t.Id); StopPulse(t.Id); }
            LogBook.Touch(t);
            Persist();
            RenderList();
            UpdateDueBadges(nowMs);
        }

        // 循环待办完成一轮：记录完成次数/用时/逾期用时，并推进到下一周期
        private void CompleteRecurringCycle(Todo t, long now)
        {
            long cycleStart = t.CycleStartAt > 0 ? t.CycleStartAt : t.CreatedAt;
            long spent = Math.Max(0, now - cycleStart);
            if (t.CycleDoneCount < 0) t.CycleDoneCount = 0;
            t.CycleDoneCount++;
            t.LastCompletedAt = now;
            t.LastCycleSpentMs = spent;
            bool hadMiss = t.OverdueStreak > 0 && t.LastMissedDeadline.HasValue;
            if (hadMiss)
            {
                // 本轮已经逾期并自动滚到下一周期：只结清逾期状态，不再多推一个周期
                t.LastOverdueMs = Math.Max(0, now - t.LastMissedDeadline.Value);
                t.OverdueStreak = 0;
                t.LastMissedDeadline = null;
            }
            else
            {
                long old = t.Deadline ?? now;
                long next = Recurrence.Next(t, old);
                if (next <= old) next = old + 60000L;
                t.Deadline = next;
                t.CycleStartAt = old;
            }
            if (t.CycleStartAt <= 0) t.CycleStartAt = now;
            t.Done = false;
            t.CompletedAt = null;
            t.Reminded = new Dictionary<string, bool>();
            if (t.FiredLevels == null) t.FiredLevels = new HashSet<string>(); else t.FiredLevels.Clear();
            if (t.AckedLevels == null) t.AckedLevels = new HashSet<string>(); else t.AckedLevels.Clear();
            Log("repeat done " + t.Id + " '" + t.Title + "' doneCount=" + t.CycleDoneCount + " spentMs=" + spent + " next=" + FmtDeadline(t.Deadline ?? now, now));
        }

        private void StopPulse(string id)
        {
            if (rows.TryGetValue(id, out RowView rv) && rv.Pulse != null)
            {
                rv.Pulse.BeginAnimation(OpacityProperty, null);
                rv.Pulse.Opacity = 0;
                rv.Pulse.Background = Brushes.Transparent;
            }
        }

        private Todo lastDeletedTodo;
        private int lastDeletedIndex;

        private void DeleteTodo(Todo t)
        {
            int idx = state.Todos.FindIndex(x => x.Id == t.Id);
            if (idx < 0) return;
            lastDeletedTodo = t;
            lastDeletedIndex = idx;
            state.Todos.RemoveAt(idx);
            // 删除后移入归档：月度日志里该行保留，并标注「已删除（时间）」
            t.DeletedAt = Store.NowMs();
            if (state.Archive == null) state.Archive = new List<Todo>();
            if (!state.Archive.Any(x => x.Id == t.Id)) state.Archive.Add(t);
            LogBook.Touch(t);
            DropToastsByTag("rem:" + t.Id);
            Persist();
            RenderList();
            PushToast(new ToastSpec
            {
                Level = "plain",
                Msg = "已删除「" + t.Title + "」",
                Duration = 5000,
                Icon = "trash",
                ActionText = "撤销",
                OnAction = () =>
                {
                    if (lastDeletedTodo == null) return;
                    var todo = lastDeletedTodo;
                    int index = lastDeletedIndex;
                    lastDeletedTodo = null;
                    if (state.Todos.Any(x => x.Id == todo.Id)) return;
                    state.Archive?.RemoveAll(x => x.Id == todo.Id);
                    todo.DeletedAt = null;
                    state.Todos.Insert(Math.Min(index, state.Todos.Count), todo);
                    LogBook.Touch(todo);
                    Persist();
                    RenderList();
                    UpdateDueBadges(Store.NowMs());
                }
            });
        }

        /* ================= 添加 / 编辑面板 ================= */

        private void SyncPriButtons()
        {
            for (int i = 0; i < priButtons.Count; i++)
            {
                int pri = i + 1;
                var btn = priButtons[i];
                bool on = composerPri == pri;
                if (on)
                {
                    btn.Background = R(PriSoftBrushKey(pri));
                    btn.BorderBrush = R(PriBrushKey(pri));
                    btn.Foreground = R("InkBrush");
                    btn.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    btn.Background = Brushes.Transparent;
                    btn.BorderBrush = R("LineBrush");
                    btn.Foreground = R("Ink2Brush");
                    btn.FontWeight = FontWeights.Normal;
                }
            }
        }

        private void OpenComposer(Todo todo)
        {
            editing = todo != null;
            editingId = todo?.Id;
            composerPri = todo != null ? todo.Priority : 2;
            composerTitle.Text = editing ? "编辑待办" : "添加待办";
            fTitle.Text = todo != null ? todo.Title : "";
            SetTitleInvalid(false);
            dueDraft = todo?.Deadline;
            // 循环草稿：来自待办的已有设置，新待办默认不重复
            repDraftMode = todo != null && Recurrence.IsOn(todo) ? todo.RepeatMode : "";
            repDraftDays = todo != null && todo.RepeatWeekdays != null ? new List<int>(todo.RepeatWeekdays) : new List<int>();
            repDraftWeekend = todo != null && !string.IsNullOrEmpty(todo.WeekendRule) ? todo.WeekendRule : "none";
            repDraftBigFirst = todo == null || todo.BigWeekFirst;
            repDraftMonthDay = todo != null ? todo.MonthDay : 0;
            UpdateDueField();
            btnDelete.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            btnSave.Content = editing ? "保存" : "添加";
            SyncPriButtons();
            ClosePopover();
            ClosePicker();
            ClosePresetMenu();
            composerOpen = true;
            composer.Visibility = Visibility.Visible;
            composer.Opacity = 0;
            composerMove.Y = 26;
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180));
            composer.BeginAnimation(OpacityProperty, fadeIn);
            composerMove.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(26, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            t.Tick += (s, e) => { t.Stop(); if (composerOpen) { fTitle.Focus(); fTitle.SelectAll(); } };
            t.Start();
        }

        private void CloseComposer()
        {
            composerOpen = false;
            composer.Visibility = Visibility.Collapsed;
            editing = false;
            editingId = null;
            ClosePicker();
            ClosePresetMenu();
        }

        private void SetTitleInvalid(bool invalid)
        {
            titleWrap.BorderBrush = invalid ? R("P1Brush") : R("LineBrush");
            titleWrap.BorderThickness = new Thickness(1);
            titleWrap.Background = invalid ? R("FieldBrush") : R("FieldBrush");
            if (invalid)
            {
                titleWrap.BorderThickness = new Thickness(1.5);
            }
        }

        // 把当前循环草稿写入待办；若新建或首次启用循环，记录循环起点
        private void ApplyRepeatDraft(Todo t, bool isNew)
        {
            string newMode = dueDraft.HasValue && !string.IsNullOrEmpty(repDraftMode) ? repDraftMode : "";
            bool wasOn = !isNew && !string.IsNullOrEmpty(t.RepeatMode);
            if (newMode == "")
            {
                t.RepeatMode = "";
                t.RepeatWeekdays = new List<int>();
                t.WeekendRule = "none";
                t.BigWeekFirst = true;
                t.MonthDay = 0;
                return;
            }
            t.RepeatMode = newMode;
            t.RepeatWeekdays = newMode == "weekly" ? new List<int>(repDraftDays) : new List<int>();
            if (newMode == "weekly" && t.RepeatWeekdays.Count == 0 && dueDraft.HasValue)
                t.RepeatWeekdays.Add(Recurrence.IsoWeekday(Store.FromMs(dueDraft.Value)));
            t.WeekendRule = newMode == "weekly" ? repDraftWeekend : "none";
            t.BigWeekFirst = repDraftBigFirst;
            t.MonthDay = newMode == "monthly" ? (repDraftMonthDay > 0 ? repDraftMonthDay : (dueDraft.HasValue ? Store.FromMs(dueDraft.Value).Day : 1)) : 0;
            if (!wasOn || !t.RepeatStart.HasValue) t.RepeatStart = dueDraft ?? Store.NowMs();
            if (t.CycleStartAt <= 0) t.CycleStartAt = isNew ? t.CreatedAt : (t.RepeatStart ?? t.CreatedAt);
        }

        private static string RepeatSig(Todo t)
        {
            if (t == null || string.IsNullOrEmpty(t.RepeatMode)) return "";
            string days = t.RepeatWeekdays == null ? "" : string.Join(",", t.RepeatWeekdays);
            return t.RepeatMode + "|" + days + "|" + (t.WeekendRule ?? "none") + "|" + (t.BigWeekFirst ? "1" : "0") + "|" + t.MonthDay;
        }

        private void ResetCycleReminders(Todo t)
        {
            t.Reminded = new Dictionary<string, bool>();
            if (t.FiredLevels == null) t.FiredLevels = new HashSet<string>(); else t.FiredLevels.Clear();
            if (t.AckedLevels == null) t.AckedLevels = new HashSet<string>(); else t.AckedLevels.Clear();
        }

        private void SaveComposer()
        {
            string title = (fTitle.Text ?? "").Trim();
            if (title.Length == 0)
            {
                SetTitleInvalid(true);
                fTitle.Focus();
                return;
            }
            if (title.Length > 100) title = title.Substring(0, 100);
            if (!editing)
            {
                long nowMs = Store.NowMs();
                var nt = new Todo
                {
                    Id = Store.NewId(),
                    LogId = LogBook.NextId(state, nowMs),
                    Title = title,
                    Priority = composerPri,
                    Deadline = dueDraft,
                    Done = false,
                    CreatedAt = nowMs,
                    CompletedAt = null,
                    Reminded = new Dictionary<string, bool>()
                };
                ApplyRepeatDraft(nt, true);
                state.Todos.Add(nt);
                LogBook.Touch(nt);
            }
            else
            {
                var t = state.Todos.FirstOrDefault(x => x.Id == editingId);
                if (t != null)
                {
                    long nowMs = Store.NowMs();
                    string oldSig = RepeatSig(t);
                    bool wasRepeating = Recurrence.IsOn(t);
                    t.Title = title;
                    t.Priority = composerPri;
                    bool deadlineChanged = t.Deadline != dueDraft;
                    if (deadlineChanged)
                    {
                        // 记录过程改期（日志「过程改期」列）
                        if (t.DeadlineChanges == null) t.DeadlineChanges = new List<DeadlineChange>();
                        t.DeadlineChanges.Add(new DeadlineChange { At = nowMs, From = t.Deadline, To = dueDraft });
                        t.Deadline = dueDraft;
                        t.Reminded = new Dictionary<string, bool>();
                        // 循环待办改期：结清未解决的逾期状态（累计次数保留），本轮重新开始
                        if (wasRepeating && t.OverdueStreak > 0 && t.LastMissedDeadline.HasValue)
                        {
                            t.LastOverdueMs = Math.Max(0, nowMs - t.LastMissedDeadline.Value);
                            t.OverdueStreak = 0;
                            t.LastMissedDeadline = null;
                        }
                    }
                    ApplyRepeatDraft(t, false);
                    bool repChanged = RepeatSig(t) != oldSig;
                    if (deadlineChanged || repChanged)
                    {
                        ResetCycleReminders(t);
                        if (Recurrence.IsOn(t) && t.CycleStartAt <= 0) t.CycleStartAt = t.RepeatStart ?? t.CreatedAt;
                    }
                    LogBook.Touch(t);
                }
            }
            Persist();
            RenderList();
            UpdateDueBadges(Store.NowMs());
            CloseComposer();
        }

        private static long? QuickTarget(string kind)
        {
            var now = DateTime.Now;
            DateTime d;
            if (kind == "5" || kind == "10" || kind == "30" || kind == "60")
            {
                int mins = int.Parse(kind, CultureInfo.InvariantCulture);
                long ms = mins * 60000L;
                long t = (long)Math.Ceiling((Store.ToMs(now) + ms) / 60000.0) * 60000L;
                d = Store.FromMs(t);
            }
            else if (kind == "18")
            {
                d = now.Date.AddHours(18);
                if (d <= now) d = d.AddDays(1);
            }
            else
            {
                d = now.Date.AddDays(1).AddHours(9);
            }
            return Store.ToMs(d);
        }

        // 截止时间快捷预设：5/10/30 分钟后、1 小时后、今天 18:00、明早 9:00
        private static readonly string[][] PRESETS = new[]
        {
            new[] { "5", "5 分钟后" }, new[] { "10", "10 分钟后" }, new[] { "30", "30 分钟后" },
            new[] { "60", "1 小时后" }, new[] { "18", "今天 18:00" }, new[] { "tomorrow", "明早 9:00" }
        };

        private static string PresetLabel(string kind)
        {
            foreach (var p in PRESETS) if (p[0] == kind) return p[1];
            return "";
        }

        private void BuildPresetMenu()
        {
            if (presetList == null || presetMenuBuilt) return;
            presetMenuBuilt = true;
            foreach (var p in PRESETS)
            {
                string kind = p[0];
                var btn = new Button
                {
                    Style = (Style)root.FindResource("MenuBtnStyle"),
                    Content = p[1],
                    HorizontalContentAlignment = HorizontalAlignment.Left
                };
                btn.Click += (s, e) => ApplyPreset(kind);
                presetList.Children.Add(btn);
            }
        }

        private void OpenPresetMenu()
        {
            if (presetMenu == null || quickBox == null) return;
            presetMenu.Visibility = Visibility.Visible;
            PositionPresetMenu();
            // 等这一帧布局完成后再按真实尺寸校准一次（首次打开时还没有 ActualWidth/Height，
            // 同时也能覆盖在编辑卡片打开动画、窄窗重排中途打开菜单的情况）
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (presetMenu != null && presetMenu.Visibility == Visibility.Visible) PositionPresetMenu();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // 把预设菜单贴着快捷填入按钮弹出：右缘对齐按钮右缘，优先在按钮上方（编辑卡片贴底），
        // 始终夹在面板内。只读当前实际尺寸与变换（不主动 Measure，避免触发布局循环），
        // 布局还没完成时先跳过，由 OpenPresetMenu 的延迟校准补上。
        private void PositionPresetMenu()
        {
            if (presetMenu == null || presetCard == null || quickBox == null || panelRoot == null) return;
            try
            {
                double W = panelRoot.ActualWidth, H = panelRoot.ActualHeight;
                if (W <= 0 || H <= 0) return;
                double bw = quickBox.ActualWidth, bh = quickBox.ActualHeight;
                if (bw <= 0 || bh <= 0) return;
                double cw = presetCard.ActualWidth, ch = presetCard.ActualHeight;
                if (cw <= 0 || ch <= 0) return;                                       // 还没完成首次布局：等延迟校准
                var p = quickBox.TransformToVisual(panelRoot).Transform(new Point(0, 0));
                double left = p.X + bw - cw;                                          // 右缘对齐按钮右缘
                left = Math.Max(4, Math.Min(left, Math.Max(4, W - cw - 6)));          // 夹在面板内
                double top = p.Y - 6 - ch;                                            // 优先在按钮上方
                if (top < 4) top = p.Y + bh + 6;                                      // 上方放不下则放下方
                if (top + ch > H - 4) top = Math.Max(4, H - ch - 4);
                left = Math.Round(left); top = Math.Round(top);
                var cur = presetCard.Margin;
                if (Math.Abs(cur.Left - left) > 0.4 || Math.Abs(cur.Top - top) > 0.4)
                    presetCard.Margin = new Thickness(left, top, 0, 0);
            }
            catch { }
        }

        private void ClosePresetMenu()
        {
            if (presetMenu != null) presetMenu.Visibility = Visibility.Collapsed;
        }

        private void ApplyPreset(string kind)
        {
            var t = QuickTarget(kind);
            if (!t.HasValue) return;
            dueDraft = t;
            UpdateDueField();
            ClosePresetMenu();
        }

        private static string RepeatShortLabel(string mode)
        {
            switch (mode)
            {
                case "daily": return "每天";
                case "weekly": return "每周";
                case "monthly": return "每月";
            }
            return "";
        }

        private void UpdateDueField()
        {
            if (dueText == null) return;
            bool has = dueDraft.HasValue;
            string text = has ? FmtDueText(dueDraft) : "未设置（不会提醒）";
            bool rep = has && !string.IsNullOrEmpty(repDraftMode);
            if (rep) text = text + " · " + RepeatShortLabel(repDraftMode);
            dueText.Text = text;
            dueText.Foreground = has ? R("InkBrush") : R("Ink3Brush");
            dueText.FontWeight = has ? FontWeights.SemiBold : FontWeights.Normal;
            if (dueClear != null) dueClear.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            string tip = has
                ? "当前截止时间：" + FmtDueText(dueDraft) + (rep ? " · 循环：" + RepeatShortLabel(repDraftMode) : "") + "（点击修改）"
                : "点击选择截止日期和时间（不设置则不会提醒）";
            btnDue.ToolTip = tip;
        }

        /* ================= 日期时间选择弹层 ================= */

        private void InitTimeSelects()
        {
            if (pickerBuilt) return;
            pickerBuilt = true;
            var hours = new List<string>();
            for (int i = 0; i < 24; i++) hours.Add(i.ToString("00") + " 时");
            var mins = new List<string>();
            for (int i = 0; i < 60; i++) mins.Add(i.ToString("00") + " 分");
            settingPicker = true;
            dtpHour.ItemsSource = hours;
            dtpMin.ItemsSource = mins;
            dtpHour.SelectedIndex = 0;
            dtpMin.SelectedIndex = 0;
            settingPicker = false;
        }

        private void OpenPicker()
        {
            long baseMs = dueDraft ?? RoundUp5(Store.NowMs());
            var baseDt = Store.FromMs(baseMs);
            dpY = baseDt.Year; dpM = baseDt.Month; dpD = baseDt.Day;
            dpH = baseDt.Hour; dpMi = baseDt.Minute;
            dpViewY = dpY; dpViewM = dpM;
            settingPicker = true;
            dtpHour.SelectedIndex = dpH;
            dtpMin.SelectedIndex = dpMi;
            settingPicker = false;
            // 循环设置工作副本：取消时丢弃，确定时才写入草稿
            wRepMode = repDraftMode;
            wRepDays = new List<int>(repDraftDays);
            wRepWeekend = string.IsNullOrEmpty(repDraftWeekend) ? "none" : repDraftWeekend;
            wRepBigFirst = repDraftBigFirst;
            wRepMonthDay = repDraftMonthDay > 0 ? repDraftMonthDay : dpD;
            wRepDaysAuto = wRepDays.Count == 0;
            wRepMonthAuto = true;
            // 弹窗尺寸适配窗口（小窗可滚动）
            try
            {
                dtpCard.Width = Math.Min(300, Math.Max(200, panelRoot.ActualWidth - 20));
                dtpCard.MaxHeight = Math.Max(180, panelRoot.ActualHeight - 20);
            }
            catch { }
            RenderPicker();
            SyncRepeatUI();
            dtp.Visibility = Visibility.Visible;
        }

        private void ClosePicker()
        {
            if (dtp == null) return;
            dtp.Visibility = Visibility.Collapsed;
        }

        private void RenderPicker()
        {
            dtpTitle.Text = dpViewY + "年" + dpViewM + "月";
            dtpGrid.Children.Clear();
            var first = new DateTime(dpViewY, dpViewM, 1);
            var start = first.AddDays(-(int)first.DayOfWeek);
            var today = DateTime.Today;
            var sel = new DateTime(dpY, dpM, dpD);
            for (int i = 0; i < 42; i++)
            {
                var d = start.AddDays(i);
                var btn = new Button
                {
                    Style = (Style)root.FindResource("DayBtnStyle"),
                    Content = d.Day.ToString(CultureInfo.InvariantCulture),
                    Tag = d
                };
                bool other = d.Month != dpViewM;
                bool isToday = d.Date == today;
                bool selected = d.Date == sel;
                if (selected)
                {
                    btn.Background = R("AccentBrush");
                    btn.Foreground = Brushes.White;
                    btn.FontWeight = FontWeights.Bold;
                    btn.BorderThickness = new Thickness(0);
                    btn.Opacity = 1;
                }
                else
                {
                    btn.Background = Brushes.Transparent;
                    btn.Foreground = R(other ? "Ink3Brush" : (isToday ? "AccentBrush" : "InkBrush"));
                    btn.FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal;
                    btn.BorderBrush = R("AccentBrush");
                    btn.BorderThickness = isToday ? new Thickness(1) : new Thickness(0);
                    btn.Opacity = other ? 0.55 : 1;
                }
                var local = d;
                btn.Click += (s, e) => OnPickDay(local);
                dtpGrid.Children.Add(btn);
            }
        }

        private void OnPickDay(DateTime d)
        {
            dpY = d.Year; dpM = d.Month; dpD = d.Day;
            if (dpViewY != dpY || dpViewM != dpM)
            {
                dpViewY = dpY; dpViewM = dpM;
            }
            // 尚未手动改过星期/日期时，跟随所选日期联动
            if (wRepMode == "weekly" && wRepDaysAuto)
            {
                wRepDays = new List<int> { Recurrence.IsoWeekday(d) };
            }
            if (wRepMode == "monthly" && wRepMonthAuto)
            {
                wRepMonthDay = d.Day;
            }
            RenderPicker();
            SyncRepeatUI();
        }

        private void ShiftMonth(int delta)
        {
            var d = new DateTime(dpViewY, dpViewM, 1).AddMonths(delta);
            dpViewY = d.Year; dpViewM = d.Month;
            RenderPicker();
        }

        private static void SetSegIndex(UniformGrid grid, int idx)
        {
            if (grid == null) return;
            int i = 0;
            foreach (var obj in grid.Children)
            {
                if (obj is Button b) b.Tag = (i == idx) ? "on" : null;
                i++;
            }
        }

        // 同步日历弹窗内的循环设置 UI
        private void SyncRepeatUI()
        {
            if (segRepeat == null) return;
            int modeIdx = wRepMode == "daily" ? 1 : wRepMode == "weekly" ? 2 : wRepMode == "monthly" ? 3 : 0;
            SetSegIndex(segRepeat, modeIdx);
            if (repDailyHint != null) repDailyHint.Visibility = wRepMode == "daily" ? Visibility.Visible : Visibility.Collapsed;
            if (repWeeklyPanel != null) repWeeklyPanel.Visibility = wRepMode == "weekly" ? Visibility.Visible : Visibility.Collapsed;
            if (repMonthlyHint != null)
            {
                repMonthlyHint.Visibility = wRepMode == "monthly" ? Visibility.Visible : Visibility.Collapsed;
                if (wRepMode == "monthly") repMonthlyHint.Text = "每月 " + wRepMonthDay + " 号重复；当月没有这一天时顺延到当月最后一天。";
            }
            if (segRepeatDays != null)
            {
                int i = 0;
                foreach (var obj in segRepeatDays.Children)
                {
                    if (obj is Button b) b.Tag = wRepDays.Contains(i + 1) ? "on" : null;
                    i++;
                }
            }
            int wkIdx = wRepWeekend == "skip" ? 1 : wRepWeekend == "size" ? 2 : 0;
            SetSegIndex(segRepeatWeekend, wkIdx);
            SetSegIndex(segBigWeek, wRepBigFirst ? 0 : 1);
            if (repBigPanel != null) repBigPanel.Visibility = (wRepMode == "weekly" && wRepWeekend == "size") ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnRepeatModeClick(int idx)
        {
            string mode = idx == 1 ? "daily" : idx == 2 ? "weekly" : idx == 3 ? "monthly" : "";
            wRepMode = mode;
            var picked = new DateTime(dpY, dpM, dpD);
            if (mode == "weekly" && (wRepDays.Count == 0 || wRepDaysAuto))
            {
                wRepDays = new List<int> { Recurrence.IsoWeekday(picked) };
                wRepDaysAuto = true;
            }
            if (mode == "monthly" && (wRepMonthDay <= 0 || wRepMonthAuto))
            {
                wRepMonthDay = picked.Day;
                wRepMonthAuto = true;
            }
            SyncRepeatUI();
        }

        private void OnRepeatDayClick(int dow)
        {
            if (wRepDays.Contains(dow))
            {
                if (wRepDays.Count <= 1) return; // 每周至少保留一天
                wRepDays.Remove(dow);
            }
            else wRepDays.Add(dow);
            wRepDays.Sort();
            wRepDaysAuto = false;
            SyncRepeatUI();
        }

        private void ConfirmPicker()
        {
            var d = new DateTime(dpY, dpM, dpD, dpH, dpMi, 0);
            dueDraft = Store.ToMs(d);
            if (!string.IsNullOrEmpty(wRepMode))
            {
                repDraftMode = wRepMode;
                repDraftDays = new List<int>(wRepDays);
                if (repDraftMode == "weekly" && repDraftDays.Count == 0) repDraftDays.Add(Recurrence.IsoWeekday(d));
                repDraftWeekend = wRepWeekend;
                repDraftBigFirst = wRepBigFirst;
                repDraftMonthDay = wRepMonthDay > 0 ? wRepMonthDay : d.Day;
            }
            else
            {
                repDraftMode = "";
                repDraftDays = new List<int>();
                repDraftWeekend = "none";
                repDraftBigFirst = true;
                repDraftMonthDay = 0;
            }
            UpdateDueField();
            ClosePicker();
        }

        private void ClearDueDraft()
        {
            dueDraft = null;
            repDraftMode = "";
            repDraftDays = new List<int>();
            repDraftWeekend = "none";
            repDraftBigFirst = true;
            repDraftMonthDay = 0;
            UpdateDueField();
        }

        /* ================= 设置浮层 ================= */

        private void OpenPopover()
        {
            appearance.MaxHeight = Math.Max(80, panelRoot.ActualHeight - 58);
            appearance.Visibility = Visibility.Visible;
        }

        private void ClosePopover()
        {
            if (appearance.Visibility != Visibility.Collapsed)
            {
                appearance.Visibility = Visibility.Collapsed;
            }
        }

        /* ================= 事件绑定 ================= */

        private void WireEvents()
        {
            priButtons.AddRange(new[] { btnPri1, btnPri2, btnPri3, btnPri4 });
            priButtons[0].Click += (s, e) => OnPriClick(1);
            priButtons[1].Click += (s, e) => OnPriClick(2);
            priButtons[2].Click += (s, e) => OnPriClick(3);
            priButtons[3].Click += (s, e) => OnPriClick(4);

            btnAdd.Click += (s, e) => OpenComposer(null);
            composerClose.Click += (s, e) => CloseComposer();
            btnCancel.Click += (s, e) => CloseComposer();
            btnSave.Click += (s, e) => SaveComposer();
            btnDelete.Click += (s, e) =>
            {
                var t = state.Todos.FirstOrDefault(x => x.Id == editingId);
                if (t != null)
                {
                    CloseComposer();
                    DeleteTodo(t);
                }
            };

            fTitle.TextChanged += (s, e) =>
            {
                if (titleWrap.BorderBrush == R("P1Brush")) SetTitleInvalid(false);
            };
            fTitle.GotFocus += (s, e) =>
            {
                if (titleWrap.BorderBrush != R("P1Brush"))
                {
                    titleWrap.BorderBrush = R("AccentBrush");
                    titleWrap.BorderThickness = new Thickness(1);
                }
                titleWrap.Background = R("SheetBgBrush");
            };
            fTitle.LostFocus += (s, e) =>
            {
                if (titleWrap.BorderBrush != R("P1Brush"))
                {
                    titleWrap.BorderBrush = R("LineBrush");
                }
                titleWrap.Background = R("FieldBrush");
            };
            fTitle.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; SaveComposer(); }
                else if (e.Key == Key.Escape) { e.Handled = true; CloseComposer(); }
            };

            btnDue.Click += (s, e) => { ClosePresetMenu(); OpenPicker(); };
            dueCal.Click += (s, e) => { ClosePresetMenu(); OpenPicker(); };
            dueClear.Click += (s, e) => ClearDueDraft();
            btnQuickPreset.Click += (s, e) => { ApplyPreset("5"); };
            btnQuickMore.Click += (s, e) =>
            {
                if (presetMenu.Visibility == Visibility.Visible) ClosePresetMenu();
                else OpenPresetMenu();
            };
            presetMenu.MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource == presetMenu) ClosePresetMenu();
            };

            dtpPrev.Click += (s, e) => ShiftMonth(-1);
            dtpNext.Click += (s, e) => ShiftMonth(1);
            dtpPrevYear.Click += (s, e) => ShiftMonth(-12);
            dtpNextYear.Click += (s, e) => ShiftMonth(12);
            dtpOk.Click += (s, e) => ConfirmPicker();
            dtpCancel.Click += (s, e) => ClosePicker();
            dtpClear.Click += (s, e) => { ClearDueDraft(); ClosePicker(); };
            dtpHour.SelectionChanged += (s, e) => OnDtpTimeChanged();
            dtpMin.SelectionChanged += (s, e) => OnDtpTimeChanged();
            dtp.MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource == dtp) ClosePicker();
            };

            // 循环设置（日历弹窗内）
            int ri = 0;
            foreach (var obj in segRepeat.Children)
            {
                int idx = ri++;
                if (obj is Button rb) rb.Click += (s, e) => OnRepeatModeClick(idx);
            }
            int di = 0;
            foreach (var obj in segRepeatDays.Children)
            {
                int dow = di + 1;
                di++;
                if (obj is Button db) db.Click += (s, e) => OnRepeatDayClick(dow);
            }
            int wki = 0;
            foreach (var obj in segRepeatWeekend.Children)
            {
                int idx = wki++;
                if (obj is Button wb) wb.Click += (s, e) =>
                {
                    wRepWeekend = idx == 1 ? "skip" : idx == 2 ? "size" : "none";
                    SyncRepeatUI();
                };
            }
            int bi = 0;
            foreach (var obj in segBigWeek.Children)
            {
                int idx = bi++;
                if (obj is Button bb) bb.Click += (s, e) =>
                {
                    wRepBigFirst = idx == 0;
                    SyncRepeatUI();
                };
            }

            btnPin.Click += (s, e) =>
            {
                state.Settings.AlwaysOnTop = !state.Settings.AlwaysOnTop;
                Topmost = state.Settings.AlwaysOnTop;
                ApplyPinUI();
                Persist();
                RefreshTrayMenu();
                Log("pin=" + state.Settings.AlwaysOnTop);
            };
            btnPass.Click += (s, e) => TogglePassthrough();
            btnDock.Click += (s, e) => DockToNearestEdge();
            btnAppearance.Click += (s, e) =>
            {
                if (appearance.Visibility == Visibility.Visible) ClosePopover();
                else OpenPopover();
            };
            btnOpenLogs.Click += (s, e) =>
            {
                ClosePopover();
                OpenLogsFolder();
            };
            btnHide.Click += (s, e) => HideWindow();

            WireSeg(segLunar, val =>
            {
                if (state.Settings.ShowLunar == val) return;
                state.Settings.ShowLunar = val;
                ApplySeg(segLunar, val); // 刷新按钮选中态（之前漏了这一步，导致点击开关看起来没反应）
                UpdateTopbarFit();
                Persist();
                Log("showLunar=" + val);
            });
            WireSeg(segTheme, val =>
            {
                state.Settings.Dark = val;
                ApplyChrome(true);
                Persist();
                Log("theme dark=" + state.Settings.Dark);
            });
            WireSeg(segPass, val => { if (val) RequestEnablePassthrough(); else SetPassthrough(false, false); });
            WireSeg(segPassInk, val =>
            {
                state.Settings.PassInkWhite = val;
                ApplyChrome(true);
                Persist();
                Log("passInkWhite=" + val);
            });
            passGuideCancel.Click += (s, e) => ClosePassGuide(false);
            passGuideOk.Click += (s, e) => ClosePassGuide(true);
            passGuideNever.Checked += (s, e) =>
            {
                state.Settings.PassGuideNever = true;
                Persist();
            };
            passGuideNever.Unchecked += (s, e) =>
            {
                state.Settings.PassGuideNever = false;
                Persist();
            };
            WireSeg(segStartup, val =>
            {
                state.Settings.Startup = StartupManager.Set(val);
                ApplyStartupUI();
                Persist();
                Log("startup=" + state.Settings.Startup);
            });
            WireSeg(segDock, val =>
            {
                state.Settings.DockAuto = val;
                ApplyDockUI();
                Persist();
                UpdateDockWatch();
                Log("dockAuto=" + val);
            });

            rngAlpha.ValueChanged += (s, e) =>
            {
                if (settingSlider) return;
                state.Settings.Alpha = Math.Min(1, Math.Max(0.35, rngAlpha.Value / 100.0));
                ApplyChrome(false);
                Persist();
            };

            rngFont.ValueChanged += (s, e) =>
            {
                if (settingFont) return;
                double fs = ClampFont(rngFont.Value);
                if (Math.Abs(fs - state.Settings.FontSize) < 1e-9) return;
                state.Settings.FontSize = fs;
                ApplyFontSize(true);
                Persist();
                Log("fontSize=" + fs.ToString("0.#", CultureInfo.InvariantCulture));
            };
            clockArea.SizeChanged += (s, e) => UpdateTopbarFit();

            panel.MouseEnter += (s, e) => SetHover(true);
            panel.MouseLeave += (s, e) => SetHover(false);

            // 拖动窗口：普通模式顶栏空白处 / 外围 10px 透明边缘；穿透模式只允许抓右上角功能区胶囊拖动，文字处点击不触发任何操作
            // 穿透模式：右上角功能区整块（含图标按钮）按住拖动超过一小段距离即可移动窗口；原地松开仍是点击按钮
            toolCapsule.PreviewMouseLeftButtonDown += (s, e) =>
            {
                capsuleDragSuppressClick = false;
                if (e.ChangedButton != MouseButton.Left || !state.Settings.Passthrough) { capsuleDragArmed = false; return; }
                // 只有从图标按钮上按下才由这里接管（移动超过 5px 开始拖动、松开时吞掉点击）；
                // 胶囊空白/内边距处按下交给 topbar 的 DragMove 处理，避免两处同时触发拖动
                var src = e.OriginalSource as DependencyObject;
                if (!IsInsideButton(src)) { capsuleDragArmed = false; return; }
                capsuleDragArmed = true;
                capsuleDragStart = e.GetPosition(this);
            };
            toolCapsule.PreviewMouseMove += (s, e) =>
            {
                if (!capsuleDragArmed) return;
                if (!state.Settings.Passthrough || e.LeftButton != MouseButtonState.Pressed) { capsuleDragArmed = false; return; }
                var p = e.GetPosition(this);
                if (Math.Abs(p.X - capsuleDragStart.X) < 5 && Math.Abs(p.Y - capsuleDragStart.Y) < 5) return;
                capsuleDragArmed = false;
                try { DragMove(); } catch { }
                HandleDragEnded();
                capsuleDragSuppressClick = true; // 拖动结束后吞掉残留的松开事件，避免误触发图标按钮（例如误关穿透）
                e.Handled = true;
            };
            toolCapsule.PreviewMouseLeftButtonUp += (s, e) =>
            {
                capsuleDragArmed = false;
                if (capsuleDragSuppressClick) { capsuleDragSuppressClick = false; e.Handled = true; }
            };
            topbar.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ChangedButton != MouseButton.Left) return;
                var src = e.OriginalSource as DependencyObject;
                if (IsInsideButton(src)) return;
                if (state.Settings.Passthrough && !IsDescendantOf(src, toolCapsule)) return;
                try { DragMove(); } catch { }
                HandleDragEnded();
            };
            root.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ChangedButton != MouseButton.Left) return;
                if (state.Settings.Passthrough) return;
                if (e.OriginalSource == root)
                {
                    try { DragMove(); } catch { }
                    HandleDragEnded();
                }
            };

            // 缩放
            WireResize(rzN, "n"); WireResize(rzS, "s"); WireResize(rzW, "w"); WireResize(rzE, "e");
            WireResize(rzNW, "nw"); WireResize(rzNE, "ne"); WireResize(rzSW, "sw"); WireResize(rzSE, "se");

            listScroll.ScrollChanged += (s, e) => HideTip();

            PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Escape) return;
                if (passGuide.Visibility == Visibility.Visible) { ClosePassGuide(false); e.Handled = true; }
                else if (dtp.Visibility == Visibility.Visible) { ClosePicker(); e.Handled = true; }
                else if (appearance.Visibility == Visibility.Visible) { ClosePopover(); e.Handled = true; }
                else if (composerOpen) { CloseComposer(); e.Handled = true; }
            };

            PreviewMouseDown += (s, e) =>
            {
                if (appearance.Visibility != Visibility.Visible) return;
                var src = e.OriginalSource as DependencyObject;
                if (IsDescendantOf(src, appearance) || IsDescendantOf(src, btnAppearance)) return;
                ClosePopover();
            };

            panelRoot.SizeChanged += (s, e) => SyncPanelLayout();
            this.SourceInitialized += OnSourceInitialized;
            this.Loaded += OnWindowLoaded;
            this.LocationChanged += (s, e) => { if (ready) ScheduleBoundsSave(); };
            this.SizeChanged += (s, e) => { if (ready) ScheduleBoundsSave(); };
            this.IsVisibleChanged += (s, e) => OnVisibilityChanged(s, e);
            this.Closing += OnWindowClosing;
            this.Closed += OnWindowClosed;
        }

        private void OnPriClick(int pri)
        {
            composerPri = pri;
            SyncPriButtons();
        }

        private void OnDtpTimeChanged()
        {
            if (settingPicker) return;
            if (dtpHour.SelectedIndex >= 0) dpH = dtpHour.SelectedIndex;
            if (dtpMin.SelectedIndex >= 0) dpMi = dtpMin.SelectedIndex;
        }

        private static bool IsInsideButton(DependencyObject d)
        {
            while (d != null)
            {
                if (d is ButtonBase) return true;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(d)
                    : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        private static bool IsDescendantOf(DependencyObject d, DependencyObject ancestor)
        {
            while (d != null)
            {
                if (ReferenceEquals(d, ancestor)) return true;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(d)
                    : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        private void SyncPanelLayout()
        {
            if (panelRoot == null) return;
            double w = panelRoot.ActualWidth, h = panelRoot.ActualHeight;
            if (w > 0 && h > 0)
            {
                panelRoot.Clip = new RectangleGeometry(new Rect(0, 0, w, h), 20, 20);
            }
            if (appearance != null)
            {
                appearance.MaxHeight = Math.Max(80, h - 58);
                appearance.Width = Math.Max(206, Math.Min(238, w - 12));
            }
            if (dtpCard != null) dtpCard.Width = Math.Max(214, Math.Min(300, w - 12));
            if (passGuide != null) passGuide.MaxWidth = Math.Max(214, w - 12);
            // 窄窗时隐藏「快捷填入」文字标签，并把中间占位收掉，把宽度让给截止时间显示；
            // 宽窗时标签可见，快捷填入按钮位于「截止时间值」之后、面板居中靠后（dueCol 保底宽度 + 中间留白列）
            bool showQuick = !(w > 0 && w < 378);
            if (quickLabel != null) quickLabel.Visibility = showQuick ? Visibility.Visible : Visibility.Collapsed;
            if (dueCol != null) dueCol.MinWidth = showQuick ? 118 : 0;
            if (dueGapCol != null) dueGapCol.Width = showQuick ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            bool narrow = w > 0 && w < 320;
            if (narrow != lastNarrowLayout)
            {
                lastNarrowLayout = narrow;
                if (ready) Dispatcher.BeginInvoke(new Action(() => { if (ready) RenderList(); }));
            }
        }
    }
}
