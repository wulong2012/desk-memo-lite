using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DeskMemo
{
    /// <summary>
    /// 月度日志：每月一份 Markdown 文档（与 exe 同级的 logs\YYYY-MM.md），一条待办一行。
    /// 列：编号 | 创建时间 | 日志内容 | 优先级 | 截止时间 | 提醒是否确认 | 过程改期 | 完成时间 | 逾期时间 | 总耗时
    /// 待办跨月完成时，仍写回它创建当月的文档。文件内容由当前数据重新生成，内容不变时不写盘。
    /// 旧版日志在 %APPDATA%\desk-memo\logs：升级后首次运行会把新版目录里还没有的旧文件拷过来（不覆盖、不删除）。
    /// 若 exe 所在目录不可写（例如放在 Program Files），自动退回旧位置写入。
    /// </summary>
    public static class LogBook
    {
        private static bool migrated;
        private static bool useFallback;
        private static readonly HashSet<string> dirtyMonths = new HashSet<string>();
        private static readonly Dictionary<int, string> PRI_NAME = new Dictionary<int, string>
        {
            { 1, "紧急重要" }, { 2, "重要不紧急" }, { 3, "紧急不重要" }, { 4, "不重要不紧急" }
        };
        private static readonly string[] LEVELS = { "60", "30", "5", "over" };

        // 日志目录：与主程序 exe 同级（<exe 目录>\logs）；可用 MEMO_LOGS_DIR 覆盖（诊断/测试用）
        public static string LogDir
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("MEMO_LOGS_DIR");
                if (!string.IsNullOrEmpty(env)) return env;
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                if (string.IsNullOrEmpty(exeDir)) exeDir = ".";
                return Path.Combine(exeDir.TrimEnd('\\', '/'), "logs");
            }
        }

        // 旧版位置（数据文件同目录\logs，通常为 %APPDATA%\desk-memo\logs）：只用于拷贝旧日志或作为不可写时的退路
        public static string LegacyDir
        {
            get
            {
                string dir = Path.GetDirectoryName(Store.DataFile);
                if (string.IsNullOrEmpty(dir)) dir = ".";
                return Path.Combine(dir, "logs");
            }
        }

        // 实际生效的目录：默认 exe\logs；exe 目录不可写时退回旧位置
        public static string EffectiveDir
        {
            get { return useFallback ? LegacyDir : LogDir; }
        }

        // 确保日志目录存在；首次成功创建时把旧位置里新版还没有的 .md 拷过来（不覆盖、不删除）
        public static bool EnsureDir()
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MEMO_LOGS_DIR")))
            {
                try { Directory.CreateDirectory(LogDir); return true; } catch { return false; }
            }
            if (!useFallback)
            {
                try
                {
                    Directory.CreateDirectory(LogDir);
                    if (!migrated)
                    {
                        migrated = true;
                        MigrateLegacy();
                    }
                    return true;
                }
                catch
                {
                    useFallback = true; // exe 所在目录不可写（如 Program Files），退回 %APPDATA%\desk-memo\logs
                }
            }
            try { Directory.CreateDirectory(LegacyDir); } catch { }
            return false;
        }

        private static void MigrateLegacy()
        {
            try
            {
                string legacy = LegacyDir, target = LogDir;
                if (string.Equals(Path.GetFullPath(legacy).TrimEnd('\\', '/'), Path.GetFullPath(target).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return;
                if (!Directory.Exists(legacy)) return;
                foreach (var f in Directory.GetFiles(legacy, "*.md"))
                {
                    string dst = Path.Combine(target, Path.GetFileName(f));
                    if (File.Exists(dst)) continue;
                    try { File.Copy(f, dst, false); } catch { }
                }
            }
            catch { }
        }

        private static string MonthKey(long ms)
        {
            return Store.FromMs(ms).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        }

        private static IEnumerable<Todo> All(AppState st)
        {
            if (st == null) yield break;
            if (st.Todos != null) foreach (var t in st.Todos) yield return t;
            if (st.Archive != null) foreach (var t in st.Archive) yield return t;
        }

        /* ================= 编号：YYYYMMDD-01 ================= */

        private static string DayKey(long ms)
        {
            return Store.FromMs(ms).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        // 下一个可用编号：创建日期 + 当天序号（扫描在用与归档记录，保证唯一）
        public static string NextId(AppState st, long createdAt)
        {
            string key = DayKey(createdAt);
            int max = 0;
            foreach (var t in All(st))
            {
                if (string.IsNullOrEmpty(t.LogId)) continue;
                if (!t.LogId.StartsWith(key + "-", StringComparison.Ordinal)) continue;
                if (int.TryParse(t.LogId.Substring(key.Length + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > max)
                    max = n;
            }
            return key + "-" + (max + 1).ToString("00", CultureInfo.InvariantCulture);
        }

        // 给老数据（没有 LogId / 日志集合的待办）补齐字段，按创建顺序分配编号
        public static void EnsureIds(AppState st)
        {
            foreach (var t in All(st).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id, StringComparer.Ordinal).ToList())
            {
                if (t.FiredLevels == null) t.FiredLevels = new HashSet<string>();
                if (t.AckedLevels == null) t.AckedLevels = new HashSet<string>();
                if (t.DeadlineChanges == null) t.DeadlineChanges = new List<DeadlineChange>();
                // 老数据没有独立的提醒记录：从 Reminded 里尽力还原
                if (t.FiredLevels.Count == 0 && t.AckedLevels.Count == 0 && t.Reminded != null)
                {
                    foreach (var lv in LEVELS)
                    {
                        if (t.Reminded.ContainsKey(lv)) t.FiredLevels.Add(lv);
                        if (t.Reminded.ContainsKey("ack:" + lv)) { t.FiredLevels.Add(lv); t.AckedLevels.Add(lv); }
                    }
                }
                if (string.IsNullOrEmpty(t.LogId)) t.LogId = NextId(st, t.CreatedAt);
            }
        }

        /* ================= 事件挂钩 ================= */

        public static void Touch(Todo t)
        {
            if (t == null) return;
            dirtyMonths.Add(MonthKey(t.CreatedAt));
        }

        // 写入所有标记为有变化的月份（由 Persist 的保存定时器调用）
        public static void FlushDirty(AppState st)
        {
            if (dirtyMonths.Count == 0) return;
            var months = dirtyMonths.ToList();
            dirtyMonths.Clear();
            long now = Store.NowMs();
            foreach (var m in months)
            {
                try { WriteMonth(st, m, now); } catch { }
            }
        }

        // 启动 / 退出时刷新全部月份（让「已逾期 X 分钟」随时间更新，也为老数据补齐文档）
        public static void FlushAll(AppState st)
        {
            long now = Store.NowMs();
            var months = new HashSet<string>();
            foreach (var t in All(st)) months.Add(MonthKey(t.CreatedAt));
            foreach (var m in months)
            {
                try { WriteMonth(st, m, now); } catch { }
            }
            dirtyMonths.Clear();
        }

        /* ================= 生成月度文档 ================= */

        private static string Cell(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Replace("|", "\\|").Trim();
        }

        private static string FmtTs(long ms)
        {
            return Store.FromMs(ms).ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        private static string FmtDue(long? ms)
        {
            return ms.HasValue ? FmtTs(ms.Value) : "未设置";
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
            long d = h / 24, rh = h % 24;
            return rh != 0 ? d + " 天 " + rh + " 小时" : d + " 天";
        }

        private static string AckCell(Todo t)
        {
            if (!t.Deadline.HasValue) return "—";
            int fired = CountLevels(t.FiredLevels);
            int acked = CountAcked(t.FiredLevels, t.AckedLevels);
            if (fired == 0) return "—";
            if (acked <= 0) return "否";
            if (acked >= fired) return "是（" + acked + "/" + fired + " 级）";
            return "部分（" + acked + "/" + fired + " 级）";
        }

        private static int CountLevels(HashSet<string> set)
        {
            if (set == null) return 0;
            int n = 0;
            foreach (var lv in LEVELS) if (set.Contains(lv)) n++;
            return n;
        }

        private static int CountAcked(HashSet<string> fired, HashSet<string> acked)
        {
            if (acked == null) return 0;
            int n = 0;
            foreach (var lv in LEVELS)
            {
                if (!acked.Contains(lv)) continue;
                // 只统计实际弹出过的提醒级别
                if (fired != null && fired.Contains(lv)) n++;
            }
            return n;
        }

        private static string ChangeCell(Todo t)
        {
            if (t.DeadlineChanges == null || t.DeadlineChanges.Count == 0) return "否";
            var parts = new List<string>();
            foreach (var c in t.DeadlineChanges)
            {
                parts.Add(FmtTs(c.At) + "：" + FmtDue(c.From) + " → " + FmtDue(c.To));
            }
            return "是（" + string.Join("；", parts) + "）";
        }

        private static string DoneCell(Todo t)
        {
            if (t.DeletedAt.HasValue) return "已删除（" + FmtTs(t.DeletedAt.Value) + "）";
            // 循环待办：完成当前周期后立即滚到下一周期（列表里始终是未完成），这里显示最近一次完成时间
            if (Recurrence.IsOn(t)) return t.LastCompletedAt.HasValue ? "最近 " + FmtTs(t.LastCompletedAt.Value) : "—";
            if (t.Done && t.CompletedAt.HasValue) return FmtTs(t.CompletedAt.Value);
            return "—";
        }

        // 截止时间列：循环项写规则 + 下次截止时间，如「每天 09:00（下次 12-26 09:00）」
        private static string DueCell(Todo t)
        {
            if (!Recurrence.IsOn(t)) return FmtDue(t.Deadline);
            string rule = Recurrence.LogRule(t);
            if (t.DeletedAt.HasValue || !t.Deadline.HasValue) return rule;
            return rule + "（下次 " + FmtTs(t.Deadline.Value) + "）";
        }

        private static string OverdueCell(Todo t, long now)
        {
            // 循环待办：累计逾期次数 + 最近一次逾期时长
            if (Recurrence.IsOn(t))
            {
                if (t.OverdueCount <= 0) return "—";
                long last = 0;
                if (t.OverdueStreak > 0 && t.LastMissedDeadline.HasValue && !t.DeletedAt.HasValue)
                    last = Math.Max(0, now - t.LastMissedDeadline.Value);
                else if (t.LastOverdueMs.HasValue)
                    last = Math.Max(0, t.LastOverdueMs.Value);
                return "累计 " + t.OverdueCount + " 次（最近 " + HumanSpan(last) + "）";
            }
            if (!t.Deadline.HasValue || t.DeletedAt.HasValue) return "—";
            long dl = t.Deadline.Value;
            if (t.Done && t.CompletedAt.HasValue)
            {
                long over = t.CompletedAt.Value - dl;
                return over > 0 ? HumanSpan(over) : "—";
            }
            if (!t.Done && now > dl) return "已逾期 " + HumanSpan(now - dl);
            return "—";
        }

        private static string SpentCell(Todo t)
        {
            // 循环待办：累计完成次数 + 最近一次用时
            if (Recurrence.IsOn(t))
            {
                if (t.CycleDoneCount <= 0) return "—";
                long spent = t.LastCycleSpentMs >= 0 ? t.LastCycleSpentMs : 0;
                return "已完成 " + t.CycleDoneCount + " 次（最近用时 " + HumanSpan(spent) + "）";
            }
            if (t.DeletedAt.HasValue || !t.Done || !t.CompletedAt.HasValue) return "—";
            return HumanSpan(t.CompletedAt.Value - t.CreatedAt);
        }

        private static void WriteMonth(AppState st, string month, long now)
        {
            var recs = All(st).Where(t => MonthKey(t.CreatedAt) == month)
                .OrderBy(t => t.CreatedAt).ThenBy(t => t.LogId, StringComparer.Ordinal).ToList();
            if (recs.Count == 0) return;

            var sb = new StringBuilder();
            sb.Append("# 桌面备忘录 · ").Append(month).Append("\n\n");
            sb.Append("> 每月一份，一条待办一行。编号 = 创建日期 + 当天序号（`20261224-01`），同一天按创建先后从 01 递增，唯一且不会重复。\n");
            sb.Append("> 待办跨月完成时，完成时间仍写回它**创建当月**这份文档里。\n\n");
            sb.Append("| 编号 | 创建时间 | 日志内容 | 优先级 | 截止时间 | 提醒是否确认 | 过程改期 | 完成时间 | 逾期时间 | 总耗时 |\n");
            sb.Append("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |\n");
            foreach (var t in recs)
            {
                int pri = Math.Min(4, Math.Max(1, t.Priority));
                string priName = PRI_NAME.TryGetValue(pri, out var pn) ? pn : PRI_NAME[4];
                sb.Append("| ").Append(Cell(t.LogId))
                  .Append(" | ").Append(FmtTs(t.CreatedAt))
                  .Append(" | ").Append(Cell(t.Title))
                  .Append(" | ").Append(priName)
                  .Append(" | ").Append(Cell(DueCell(t)))
                  .Append(" | ").Append(AckCell(t))
                  .Append(" | ").Append(Cell(ChangeCell(t)))
                  .Append(" | ").Append(DoneCell(t))
                  .Append(" | ").Append(OverdueCell(t, now))
                  .Append(" | ").Append(SpentCell(t))
                  .Append(" |\n");
            }

            string text = sb.ToString();
            EnsureDir();
            string dir = EffectiveDir;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, month + ".md");
            try
            {
                if (File.Exists(path))
                {
                    string old = File.ReadAllText(path, Encoding.UTF8);
                    if (old == text) return;
                }
            }
            catch { }
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
    }
}
