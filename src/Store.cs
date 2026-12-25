using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeskMemo
{
    public class DeadlineChange
    {
        public long At;
        public long? From;
        public long? To;
    }

    public class Todo
    {
        public string Id;
        public string Title = "";
        public int Priority = 4;
        public long? Deadline;
        public bool Done;
        public long CreatedAt;
        public long? CompletedAt;
        public Dictionary<string, bool> Reminded = new Dictionary<string, bool>();

        // ===== 月度日志用字段（v2.1.6） =====
        public string LogId = "";                                      // 编号：YYYYMMDD-当天序号，如 20261224-01
        public List<DeadlineChange> DeadlineChanges = new List<DeadlineChange>(); // 过程改期记录
        public HashSet<string> FiredLevels = new HashSet<string>();   // 实际弹出过的提醒级别（60/30/5/over）
        public HashSet<string> AckedLevels = new HashSet<string>();   // 用户点过「我知道了」的提醒级别
        public long? DeletedAt;                                        // 已删除时间（删除后移入归档，日志行保留）
        public long? ArchivedAt;                                       // 已完成超过 1 天后自动归档到日志的时间（v2.1.7）

        // ===== 循环提醒（v2.1.9） =====
        public string RepeatMode = "";                                 // "" 不重复 / "daily" 每天 / "weekly" 每周 / "monthly" 每月
        public List<int> RepeatWeekdays = new List<int>();             // 每周提醒的星期（1=周一 … 7=周日）
        public string WeekendRule = "none";                            // 每周的周末规则："none" 不跳过 / "skip" 跳过周末 / "size" 大小周
        public bool BigWeekFirst = true;                               // 大小周：起始日所在周是否为大周（大周双休、小周单休）
        public int MonthDay;                                           // 每月提醒的日期（1–31；当月没有该日则顺延到月末）
        public long? RepeatStart;                                      // 循环起点（首次启用循环时的截止时间），作为大小周周次基准
        public int OverdueCount;                                       // 累计逾期次数（日志显示）
        public int OverdueStreak;                                      // 连续逾期次数（列表显示"已逾期 N 次"，完成后清零）
        public long? LastMissedDeadline;                               // 最近一次错过的截止时间（"本次逾期时间"起点）
        public long? LastOverdueMs;                                    // 最近一次已解决逾期用时（日志用）
        public long? LastCompletedAt;                                  // 最近一次完成时间（循环待办用）
        public int CycleDoneCount;                                     // 累计完成次数
        public long LastCycleSpentMs = -1;                             // 最近一次用时（-1 = 从未完成）
        public long CycleStartAt;                                      // 本轮开始时间（"最近用时"的起点）

        public bool Rem(string key)
        {
            return Reminded != null && Reminded.TryGetValue(key, out bool v) && v;
        }

        public void SetRem(string key, bool value = true)
        {
            if (Reminded == null) Reminded = new Dictionary<string, bool>();
            if (value) Reminded[key] = true;
            else Reminded.Remove(key);
        }

        // 用户点过「我知道了」的提醒级别：确认后不再用高亮样式显示
        public bool Acked(string level)
        {
            return Rem("ack:" + level);
        }

        public void SetAck(string level, bool value = true)
        {
            SetRem("ack:" + level, value);
        }
    }

    public class Settings
    {
        public double Alpha = 0.94;
        public bool Dark;
        public bool AlwaysOnTop = true;
        public bool Passthrough;      // 穿透模式：纯文字透明阅读（背景全透明，空白处点击穿透，纯阅读不响应操作）
        public bool Startup;
        public bool DockAuto = true;
        public int PassGuideCount;    // 穿透模式完整说明弹窗已出现次数（最多 3 次）
        public bool PassGuideNever;   // 用户勾选「不再提示」
        public bool PassInkWhite;     // 穿透模式文字颜色：false=黑色字（默认，适合浅色壁纸），true=白色字（适合深色壁纸）
        public double FontSize = 13;  // 界面字号（顶栏时间/日期与待办文字），11–18，默认 13
        public bool ShowLunar = true; // 顶栏是否显示农历（设置里可关闭）
        public int ArchiveNoticeCount; // 已完成自动归档提示气泡已出现次数（最多 3 次，v2.1.7）
    }

    public class BoundsInfo
    {
        public double? X, Y, W, H;
        public bool HasPos => X.HasValue && Y.HasValue && !double.IsNaN(X.Value) && !double.IsInfinity(X.Value) && !double.IsNaN(Y.Value) && !double.IsInfinity(Y.Value);
    }

    public class AppState
    {
        public List<Todo> Todos = new List<Todo>();
        public List<Todo> Archive = new List<Todo>(); // 归档待办（已删除 / 已完成超过 1 天）；日志仍保留在创建当月的月度文档里
        public Settings Settings = new Settings();
        public BoundsInfo Bounds = new BoundsInfo();
    }

    public static class Store
    {
        public static string DataFile
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("MEMO_DATA_FILE");
                if (!string.IsNullOrEmpty(env)) return env;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "desk-memo", "memo-data.json");
            }
        }

        public static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        public static long ToMs(DateTime local) => new DateTimeOffset(local).ToUnixTimeMilliseconds();
        public static DateTime FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;

        public static AppState Load()
        {
            var st = new AppState();
            try
            {
                string raw = File.ReadAllText(DataFile, Encoding.UTF8);
                var root = MiniJson.Parse(raw) as Dictionary<string, object>;
                if (root == null) return st;

                if (root.TryGetValue("settings", out var so) && so is Dictionary<string, object> sd)
                {
                    st.Settings.Alpha = Math.Min(1, Math.Max(0.35, Num(Get(sd, "alpha"), 0.94)));
                    st.Settings.Dark = Bool(Get(sd, "dark"), false);
                    st.Settings.AlwaysOnTop = Bool(Get(sd, "alwaysOnTop"), true);
                    // 旧版拆成「透明背景(passthrough)」和「鼠标穿透(clickThrough)」两个开关，现合并为单一穿透模式
                    st.Settings.Passthrough = Bool(Get(sd, "passthrough"), false) || Bool(Get(sd, "clickThrough"), false);
                    st.Settings.Startup = Bool(Get(sd, "startup"), false);
                    st.Settings.DockAuto = Bool(Get(sd, "dockAuto"), true);
                    double pgc = Num(Get(sd, "passGuideCount"), 0);
                    st.Settings.PassGuideCount = Math.Min(3, Math.Max(0, (int)Math.Round(pgc)));
                    st.Settings.PassGuideNever = Bool(Get(sd, "passGuideNever"), false);
                    st.Settings.PassInkWhite = Bool(Get(sd, "passInkWhite"), false);
                    double fs = Num(Get(sd, "fontSize"), 13);
                    if (double.IsNaN(fs) || double.IsInfinity(fs)) fs = 13;
                    fs = Math.Round(fs * 2) / 2;
                    st.Settings.FontSize = Math.Min(18, Math.Max(11, fs));
                    st.Settings.ShowLunar = Bool(Get(sd, "showLunar"), true);
                    double anc = Num(Get(sd, "archiveNoticeCount"), 0);
                    st.Settings.ArchiveNoticeCount = Math.Min(3, Math.Max(0, (int)Math.Round(anc)));
                }
                if (root.TryGetValue("todos", out var to) && to is List<object> list)
                {
                    foreach (var item in list)
                    {
                        if (item is Dictionary<string, object> d)
                        {
                            var t = ParseTodo(d);
                            if (!string.IsNullOrEmpty(t.Title)) st.Todos.Add(t);
                        }
                    }
                }
                if (root.TryGetValue("archive", out var ao) && ao is List<object> alist)
                {
                    foreach (var item in alist)
                    {
                        if (item is Dictionary<string, object> d)
                        {
                            var t = ParseTodo(d);
                            if (!string.IsNullOrEmpty(t.Title)) st.Archive.Add(t);
                        }
                    }
                }
                if (root.TryGetValue("bounds", out var bo) && bo is Dictionary<string, object> bd)
                {
                    var b = new BoundsInfo();
                    b.X = NumN(Get(bd, "x"));
                    b.Y = NumN(Get(bd, "y"));
                    b.W = NumN(Get(bd, "width"));
                    b.H = NumN(Get(bd, "height"));
                    st.Bounds = b;
                }
            }
            catch
            {
                // 首次运行或文件损坏时使用默认空状态
            }
            // 老数据补编号 & 日志所需字段（按创建顺序在同一天内递增 01、02…）
            try { LogBook.EnsureIds(st); } catch { }
            return st;
        }

        private static Todo ParseTodo(Dictionary<string, object> d)
        {
            var t = new Todo();
            string id = Get(d, "id") as string;
            t.Id = string.IsNullOrEmpty(id) ? NewId() : id;
            string title = Get(d, "title") as string ?? "";
            t.Title = title.Length > 100 ? title.Substring(0, 100) : title;
            double pv = Num(Get(d, "priority"), 4);
            t.Priority = (pv >= 1 && pv <= 4) ? (int)pv : 4;
            var dl = NumN(Get(d, "deadline"));
            t.Deadline = dl.HasValue ? (long)Math.Round(dl.Value) : (long?)null;
            t.Done = Bool(Get(d, "done"), false);
            double ca = Num(Get(d, "createdAt"), NowMs());
            t.CreatedAt = (long)Math.Round(ca);
            var cp = NumN(Get(d, "completedAt"));
            t.CompletedAt = cp.HasValue ? (long)Math.Round(cp.Value) : (long?)null;
            if (Get(d, "reminded") is Dictionary<string, object> rm)
            {
                foreach (var kv in rm)
                {
                    if (Truthy(kv.Value)) t.Reminded[kv.Key] = true;
                }
            }
            var lid = Get(d, "logId") as string;
            if (!string.IsNullOrEmpty(lid)) t.LogId = lid;
            var del = NumN(Get(d, "deletedAt"));
            t.DeletedAt = del.HasValue ? (long)Math.Round(del.Value) : (long?)null;
            var arc = NumN(Get(d, "archivedAt"));
            t.ArchivedAt = arc.HasValue ? (long)Math.Round(arc.Value) : (long?)null;
            if (Get(d, "deadlineChanges") is List<object> dcl)
            {
                foreach (var item in dcl)
                {
                    if (!(item is Dictionary<string, object> cd)) continue;
                    var ch = new DeadlineChange();
                    ch.At = (long)Math.Round(Num(Get(cd, "at"), 0));
                    var cf = NumN(Get(cd, "from"));
                    var ct = NumN(Get(cd, "to"));
                    ch.From = cf.HasValue ? (long)Math.Round(cf.Value) : (long?)null;
                    ch.To = ct.HasValue ? (long)Math.Round(ct.Value) : (long?)null;
                    t.DeadlineChanges.Add(ch);
                }
            }
            if (Get(d, "fired") is List<object> fl)
            {
                foreach (var item in fl)
                {
                    if (item is string s && s.Length > 0) t.FiredLevels.Add(s);
                }
            }
            if (Get(d, "acked") is List<object> akl)
            {
                foreach (var item in akl)
                {
                    if (item is string s && s.Length > 0) t.AckedLevels.Add(s);
                }
            }
            // ===== 循环提醒（v2.1.9） =====
            var rmode = Get(d, "repeatMode") as string;
            if (rmode == "daily" || rmode == "weekly" || rmode == "monthly") t.RepeatMode = rmode;
            if (Get(d, "repeatWeekdays") is List<object> rwl)
            {
                foreach (var item in rwl)
                {
                    if (item is double dd)
                    {
                        int wd = (int)Math.Round(dd);
                        if (wd >= 1 && wd <= 7 && !t.RepeatWeekdays.Contains(wd)) t.RepeatWeekdays.Add(wd);
                    }
                }
                t.RepeatWeekdays.Sort();
            }
            var wrule = Get(d, "weekendRule") as string;
            if (wrule == "skip" || wrule == "size" || wrule == "none") t.WeekendRule = wrule;
            t.BigWeekFirst = Bool(Get(d, "bigWeekFirst"), true);
            double mday = Num(Get(d, "monthDay"), 0);
            t.MonthDay = Math.Min(31, Math.Max(0, (int)Math.Round(mday)));
            var rstart = NumN(Get(d, "repeatStart"));
            t.RepeatStart = rstart.HasValue ? (long)Math.Round(rstart.Value) : (long?)null;
            t.OverdueCount = Math.Max(0, (int)Math.Round(Num(Get(d, "overdueCount"), 0)));
            t.OverdueStreak = Math.Max(0, (int)Math.Round(Num(Get(d, "overdueStreak"), 0)));
            var lmd = NumN(Get(d, "lastMissedDeadline"));
            t.LastMissedDeadline = lmd.HasValue ? (long)Math.Round(lmd.Value) : (long?)null;
            var lom = NumN(Get(d, "lastOverdueMs"));
            t.LastOverdueMs = lom.HasValue ? (long)Math.Round(lom.Value) : (long?)null;
            var lca = NumN(Get(d, "lastCompletedAt"));
            t.LastCompletedAt = lca.HasValue ? (long)Math.Round(lca.Value) : (long?)null;
            t.CycleDoneCount = Math.Max(0, (int)Math.Round(Num(Get(d, "cycleDoneCount"), 0)));
            var lcs = NumN(Get(d, "lastCycleSpentMs"));
            t.LastCycleSpentMs = lcs.HasValue ? (long)Math.Round(lcs.Value) : -1;
            double csa = Num(Get(d, "cycleStartAt"), 0);
            t.CycleStartAt = csa > 0 ? (long)Math.Round(csa) : 0;
            return t;
        }

        public static void Save(AppState st)
        {
            try
            {
                string file = DataFile;
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                sb.Append("{\n  \"todos\": [");
                for (int i = 0; i < st.Todos.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    AppendTodo(sb, st.Todos[i]);
                }
                sb.Append(st.Todos.Count > 0 ? "\n  ],\n" : "],\n");
                sb.Append("  \"archive\": [");
                var arch = st.Archive ?? new List<Todo>();
                for (int i = 0; i < arch.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    AppendTodo(sb, arch[i]);
                }
                sb.Append(arch.Count > 0 ? "\n  ],\n" : "],\n");
                sb.Append("  \"settings\": {\n");
                sb.Append("    \"alpha\": ").Append(NumStr(st.Settings.Alpha)).Append(",\n");
                sb.Append("    \"dark\": ").Append(st.Settings.Dark ? "true" : "false").Append(",\n");
                sb.Append("    \"alwaysOnTop\": ").Append(st.Settings.AlwaysOnTop ? "true" : "false").Append(",\n");
                sb.Append("    \"passthrough\": ").Append(st.Settings.Passthrough ? "true" : "false").Append(",\n");
                sb.Append("    \"startup\": ").Append(st.Settings.Startup ? "true" : "false").Append(",\n");
                sb.Append("    \"dockAuto\": ").Append(st.Settings.DockAuto ? "true" : "false").Append(",\n");
                sb.Append("    \"passGuideCount\": ").Append(st.Settings.PassGuideCount.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("    \"passGuideNever\": ").Append(st.Settings.PassGuideNever ? "true" : "false").Append(",\n");
                sb.Append("    \"passInkWhite\": ").Append(st.Settings.PassInkWhite ? "true" : "false").Append(",\n");
                sb.Append("    \"fontSize\": ").Append(NumStr(st.Settings.FontSize)).Append(",\n");
                sb.Append("    \"archiveNoticeCount\": ").Append(st.Settings.ArchiveNoticeCount.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("    \"showLunar\": ").Append(st.Settings.ShowLunar ? "true" : "false").Append("\n");
                sb.Append("  },\n");
                if (st.Bounds != null && st.Bounds.X.HasValue && st.Bounds.Y.HasValue && st.Bounds.W.HasValue && st.Bounds.H.HasValue)
                {
                    sb.Append("  \"bounds\": {\n");
                    sb.Append("    \"x\": ").Append(NumStr(st.Bounds.X.Value)).Append(",\n");
                    sb.Append("    \"y\": ").Append(NumStr(st.Bounds.Y.Value)).Append(",\n");
                    sb.Append("    \"width\": ").Append(NumStr(st.Bounds.W.Value)).Append(",\n");
                    sb.Append("    \"height\": ").Append(NumStr(st.Bounds.H.Value)).Append("\n");
                    sb.Append("  }\n");
                }
                else
                {
                    sb.Append("  \"bounds\": null\n");
                }
                sb.Append("}\n");
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("保存失败: " + ex.Message);
            }
        }

        private static void AppendTodo(StringBuilder sb, Todo t)
        {
            sb.Append("\n    {\n");
            sb.Append("      \"id\": ").Append(JsonStr(t.Id)).Append(",\n");
            sb.Append("      \"title\": ").Append(JsonStr(t.Title)).Append(",\n");
            sb.Append("      \"priority\": ").Append(t.Priority.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"deadline\": ").Append(t.Deadline.HasValue ? t.Deadline.Value.ToString(CultureInfo.InvariantCulture) : "null").Append(",\n");
            sb.Append("      \"done\": ").Append(t.Done ? "true" : "false").Append(",\n");
            sb.Append("      \"createdAt\": ").Append(t.CreatedAt.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"completedAt\": ").Append(t.CompletedAt.HasValue ? t.CompletedAt.Value.ToString(CultureInfo.InvariantCulture) : "null").Append(",\n");
            sb.Append("      \"reminded\": {");
            bool first = true;
            if (t.Reminded != null)
            {
                foreach (var kv in t.Reminded)
                {
                    if (!kv.Value) continue;
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append(JsonStr(kv.Key)).Append(": true");
                }
            }
            sb.Append("},\n");
            sb.Append("      \"logId\": ").Append(JsonStr(t.LogId ?? "")).Append(",\n");
            sb.Append("      \"deletedAt\": ").Append(t.DeletedAt.HasValue ? t.DeletedAt.Value.ToString(CultureInfo.InvariantCulture) : "null").Append(",\n");
            sb.Append("      \"deadlineChanges\": [");
            if (t.DeadlineChanges != null)
            {
                for (int i = 0; i < t.DeadlineChanges.Count; i++)
                {
                    var ch = t.DeadlineChanges[i];
                    if (i > 0) sb.Append(", ");
                    sb.Append("{\"at\": ").Append(ch.At.ToString(CultureInfo.InvariantCulture))
                      .Append(", \"from\": ").Append(ch.From.HasValue ? ch.From.Value.ToString(CultureInfo.InvariantCulture) : "null")
                      .Append(", \"to\": ").Append(ch.To.HasValue ? ch.To.Value.ToString(CultureInfo.InvariantCulture) : "null")
                      .Append("}");
                }
            }
            sb.Append("],\n");
            sb.Append("      \"fired\": ").Append(JsonStrSet(t.FiredLevels)).Append(",\n");
            sb.Append("      \"acked\": ").Append(JsonStrSet(t.AckedLevels)).Append(",\n");
            sb.Append("      \"archivedAt\": ").Append(t.ArchivedAt.HasValue ? t.ArchivedAt.Value.ToString(CultureInfo.InvariantCulture) : "null").Append(",\n");
            sb.Append("      \"repeatMode\": ").Append(JsonStr(t.RepeatMode ?? "")).Append(",\n");
            sb.Append("      \"repeatWeekdays\": [");
            if (t.RepeatWeekdays != null)
            {
                for (int i = 0; i < t.RepeatWeekdays.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(t.RepeatWeekdays[i].ToString(CultureInfo.InvariantCulture));
                }
            }
            sb.Append("],\n");
            sb.Append("      \"weekendRule\": ").Append(JsonStr(string.IsNullOrEmpty(t.WeekendRule) ? "none" : t.WeekendRule)).Append(",\n");
            sb.Append("      \"bigWeekFirst\": ").Append(t.BigWeekFirst ? "true" : "false").Append(",\n");
            sb.Append("      \"monthDay\": ").Append(t.MonthDay.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"repeatStart\": ").Append(t.RepeatStart.HasValue ? t.RepeatStart.Value.ToString(CultureInfo.InvariantCulture) : "null").Append(",\n");
            sb.Append("      \"overdueCount\": ").Append(t.OverdueCount.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"overdueStreak\": ").Append(t.OverdueStreak.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"lastMissedDeadline\": ").Append(t.LastMissedDeadline.HasValue ? t.LastMissedDeadline.Value.ToString(CultureInfo.InvariantCulture) : "null").Append(",\n");
            sb.Append("      \"lastOverdueMs\": ").Append(t.LastOverdueMs.HasValue ? t.LastOverdueMs.Value.ToString(CultureInfo.InvariantCulture) : "null").Append(",\n");
            sb.Append("      \"lastCompletedAt\": ").Append(t.LastCompletedAt.HasValue ? t.LastCompletedAt.Value.ToString(CultureInfo.InvariantCulture) : "null").Append(",\n");
            sb.Append("      \"cycleDoneCount\": ").Append(t.CycleDoneCount.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"lastCycleSpentMs\": ").Append(t.LastCycleSpentMs.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("      \"cycleStartAt\": ").Append(t.CycleStartAt.ToString(CultureInfo.InvariantCulture)).Append("\n");
            sb.Append("    }");
        }

        private static string JsonStrSet(HashSet<string> set)
        {
            if (set == null || set.Count == 0) return "[]";
            var list = new List<string>(set);
            list.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder("[");
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(JsonStr(list[i]));
            }
            sb.Append("]");
            return sb.ToString();
        }

        public static string NewId()
        {
            const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
            var rnd = new Random();
            var sb = new StringBuilder();
            long ts = NowMs();
            string t = "";
            do { t = chars[(int)(ts % 36)] + t; ts /= 36; } while (ts > 0);
            sb.Append(t);
            for (int i = 0; i < 5; i++) sb.Append(chars[rnd.Next(chars.Length)]);
            return sb.ToString();
        }

        private static object Get(Dictionary<string, object> d, string key)
        {
            return d != null && d.TryGetValue(key, out var v) ? v : null;
        }

        private static bool Truthy(object v)
        {
            if (v == null) return false;
            if (v is bool b) return b;
            if (v is double d) return Math.Abs(d) > double.Epsilon;
            if (v is string s) return s.Length > 0;
            return true;
        }

        private static bool Bool(object v, bool def)
        {
            if (v is bool b) return b;
            return def;
        }

        private static double Num(object v, double def)
        {
            if (v is double d) return d;
            if (v is bool) return def;
            return def;
        }

        private static double? NumN(object v)
        {
            if (v is double d) return d;
            return null;
        }

        private static string NumStr(double v)
        {
            if (Math.Abs(v - Math.Round(v)) < 1e-9) return ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        private static string JsonStr(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }

    /// <summary>极简 JSON 解析器（仅用于读取本程序自己的数据文件）。</summary>
    public static class MiniJson
    {
        private static string s;
        private static int i;

        public static object Parse(string text)
        {
            s = text ?? "";
            i = 0;
            SkipWs();
            return ParseValue();
        }

        private static void SkipWs()
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static object ParseValue()
        {
            SkipWs();
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseObject();
            if (c == '[') return ParseArray();
            if (c == '"') return ParseString();
            if (c == 't') { if (Match("true")) return true; }
            if (c == 'f') { if (Match("false")) return false; }
            if (c == 'n') { if (Match("null")) return null; }
            return ParseNumber();
        }

        private static bool Match(string word)
        {
            if (i + word.Length <= s.Length && string.CompareOrdinal(s, i, word, 0, word.Length) == 0)
            {
                i += word.Length;
                return true;
            }
            return false;
        }

        private static Dictionary<string, object> ParseObject()
        {
            var d = new Dictionary<string, object>();
            i++; // {
            SkipWs();
            if (i < s.Length && s[i] == '}') { i++; return d; }
            while (i < s.Length)
            {
                SkipWs();
                string key = ParseString();
                SkipWs();
                if (i < s.Length && s[i] == ':') i++;
                object val = ParseValue();
                d[key] = val;
                SkipWs();
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; break; }
                break;
            }
            return d;
        }

        private static List<object> ParseArray()
        {
            var list = new List<object>();
            i++; // [
            SkipWs();
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (i < s.Length)
            {
                object val = ParseValue();
                list.Add(val);
                SkipWs();
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; break; }
                break;
            }
            return list;
        }

        private static string ParseString()
        {
            var sb = new StringBuilder();
            if (i >= s.Length || s[i] != '"') return sb.ToString();
            i++;
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c == '\\' && i < s.Length)
                {
                    char e = s[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (i + 4 <= s.Length && int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                            {
                                sb.Append((char)code);
                                i += 4;
                            }
                            break;
                        default: sb.Append(e); break;
                    }
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static object ParseNumber()
        {
            int start = i;
            while (i < s.Length && ("+-0123456789.eE".IndexOf(s[i]) >= 0)) i++;
            string tok = s.Substring(start, i - start);
            if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
            return null;
        }
    }

    public static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "com.desk.memo";

        private static string ExePath => System.Reflection.Assembly.GetEntryAssembly()?.Location ?? System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;

        public static bool Read()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    var v = k?.GetValue(ValueName) as string;
                    return !string.IsNullOrEmpty(v);
                }
            }
            catch { return false; }
        }

        public static bool Set(bool on)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (k == null) return Read();
                    if (on) k.SetValue(ValueName, "\"" + ExePath + "\"");
                    else k.DeleteValue(ValueName, false);
                }
            }
            catch { }
            return Read();
        }
    }
}
