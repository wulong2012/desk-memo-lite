using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DeskMemo
{
    /// <summary>
    /// 循环提醒的日期计算（v2.1.9）：每天 / 每周（可跳过周末或大小周）/ 每月（遇小月顺延月末）。
    /// 全部为纯函数，列表、提醒、日志共用同一份结果。
    /// </summary>
    public static class Recurrence
    {
        public static bool IsOn(Todo t)
        {
            return t != null && !string.IsNullOrEmpty(t.RepeatMode);
        }

        public static int IsoWeekday(DateTime d)
        {
            // 周一 = 1 … 周日 = 7
            return ((int)d.DayOfWeek + 6) % 7 + 1;
        }

        public static string WeekdayName(int iso)
        {
            switch (iso)
            {
                case 1: return "一";
                case 2: return "二";
                case 3: return "三";
                case 4: return "四";
                case 5: return "五";
                case 6: return "六";
                case 7: return "日";
            }
            return "";
        }

        public static string ShortMode(string mode)
        {
            switch (mode)
            {
                case "daily": return "每天";
                case "weekly": return "每周";
                case "monthly": return "每月";
            }
            return "";
        }

        // 当前紧迫判定用的时间：有未解决的逾期时用最近一次错过的截止时间，否则用下一次截止时间
        public static long? EffectiveDue(Todo t)
        {
            if (t == null) return null;
            if (t.OverdueStreak > 0 && t.LastMissedDeadline.HasValue) return t.LastMissedDeadline.Value;
            return t.Deadline;
        }

        private static bool IsBigWeek(Todo t, DateTime d)
        {
            long anchorMs = t.RepeatStart ?? t.CreatedAt;
            DateTime anchor = Store.FromMs(anchorMs).Date;
            DateTime aMon = anchor.AddDays(-(IsoWeekday(anchor) - 1));
            DateTime dMon = d.Date.AddDays(-(IsoWeekday(d.Date) - 1));
            int weeks = (int)Math.Floor((dMon - aMon).TotalDays / 7.0);
            bool even = (((weeks % 2) + 2) % 2) == 0;
            return even ? t.BigWeekFirst : !t.BigWeekFirst;
        }

        // 是否休息日：跳过周末=周六日都休；大小周=大周双休、小周单休（周日固定休）
        private static bool IsRestDay(Todo t, DateTime d)
        {
            int iso = IsoWeekday(d);
            if (iso <= 5) return false;
            string rule = string.IsNullOrEmpty(t.WeekendRule) ? "none" : t.WeekendRule;
            if (rule == "skip") return true;
            if (rule == "size")
            {
                if (iso == 7) return true;
                return IsBigWeek(t, d);
            }
            return false;
        }

        private static long NextWeekly(Todo t, long fromMs)
        {
            var baseDt = Store.FromMs(fromMs);
            var days = new HashSet<int>();
            if (t.RepeatWeekdays != null)
            {
                foreach (var d in t.RepeatWeekdays) if (d >= 1 && d <= 7) days.Add(d);
            }
            if (days.Count == 0) days.Add(IsoWeekday(baseDt));
            var time = baseDt.TimeOfDay;
            for (int i = 1; i <= 8; i++)
            {
                var day = baseDt.Date.AddDays(i);
                if (!days.Contains(IsoWeekday(day))) continue;
                var cand = day;
                int guard = 0;
                while (IsRestDay(t, cand) && guard < 7)
                {
                    cand = cand.AddDays(1);
                    guard++;
                }
                long ms = Store.ToMs(cand.Add(time));
                if (ms > fromMs) return ms;
            }
            return Store.ToMs(baseDt.AddDays(7));
        }

        private static long NextMonthly(Todo t, long fromMs)
        {
            var baseDt = Store.FromMs(fromMs);
            int monthDay = t.MonthDay > 0 ? Math.Min(31, t.MonthDay) : baseDt.Day;
            int y = baseDt.Year, m = baseDt.Month;
            for (int i = 0; i < 48; i++)
            {
                m++;
                if (m > 12) { m = 1; y++; }
                int last = DateTime.DaysInMonth(y, m);
                int day = Math.Min(monthDay, last);
                var dt = new DateTime(y, m, day, baseDt.Hour, baseDt.Minute, 0);
                long ms = Store.ToMs(dt);
                if (ms > fromMs) return ms;
            }
            return Store.ToMs(baseDt.AddDays(31));
        }

        /// <summary>下一个周期（严格晚于 fromMs）的截止时间。</summary>
        public static long Next(Todo t, long fromMs)
        {
            if (t == null) return fromMs + 86400000L;
            switch (t.RepeatMode)
            {
                case "daily":
                    return Store.ToMs(Store.FromMs(fromMs).AddDays(1));
                case "weekly":
                    return NextWeekly(t, fromMs);
                case "monthly":
                    return NextMonthly(t, fromMs);
                default:
                    return fromMs + 86400000L;
            }
        }

        /// <summary>规则说明（不含具体时间），用于提示与界面。</summary>
        public static string RuleText(Todo t)
        {
            if (!IsOn(t)) return "";
            switch (t.RepeatMode)
            {
                case "daily":
                    return "每天";
                case "weekly":
                    var days = (t.RepeatWeekdays ?? new List<int>()).Where(x => x >= 1 && x <= 7).Distinct().OrderBy(x => x).ToList();
                    string ds = days.Count == 0
                        ? WeekdayName(IsoWeekday(Store.FromMs(t.RepeatStart ?? t.CreatedAt)))
                        : string.Join("、", days.Select(WeekdayName));
                    string tail = t.WeekendRule == "skip"
                        ? "（跳过周末，遇休息日顺延到下一个工作日）"
                        : t.WeekendRule == "size"
                            ? ("（大小周：" + (t.BigWeekFirst ? "起始周为大周，大周双休/小周单休" : "起始周为小周，小周单休/大周双休") + "；遇休息日顺延）")
                            : "";
                    return "每周 " + ds + tail;
                case "monthly":
                    int md = t.MonthDay > 0 ? t.MonthDay : (t.Deadline.HasValue ? Store.FromMs(t.Deadline.Value).Day : 1);
                    return "每月 " + md + " 号（遇小月顺延到当月最后一天）";
            }
            return "";
        }

        /// <summary>月度日志「截止时间」列用的规则文案（含时间）：每天 09:00 / 每周 一、三 09:00（跳过周末）/ 每月 25 号 09:00。</summary>
        public static string LogRule(Todo t)
        {
            if (!IsOn(t)) return "";
            long refMs = t.Deadline ?? t.RepeatStart ?? t.CreatedAt;
            string hm = Store.FromMs(refMs).ToString("HH:mm", CultureInfo.InvariantCulture);
            switch (t.RepeatMode)
            {
                case "daily":
                    return "每天 " + hm;
                case "weekly":
                    var days = (t.RepeatWeekdays ?? new List<int>()).Where(x => x >= 1 && x <= 7).Distinct().OrderBy(x => x).ToList();
                    string ds = days.Count == 0
                        ? WeekdayName(IsoWeekday(Store.FromMs(t.RepeatStart ?? t.CreatedAt)))
                        : string.Join("、", days.Select(WeekdayName));
                    string tail = t.WeekendRule == "skip" ? "（跳过周末）" : t.WeekendRule == "size" ? "（大小周）" : "";
                    return "每周 " + ds + " " + hm + tail;
                case "monthly":
                    int md = t.MonthDay > 0 ? t.MonthDay : Store.FromMs(refMs).Day;
                    return "每月 " + md + " 号 " + hm;
            }
            return "";
        }

        /// <summary>列表徽标悬停时的详细说明。</summary>
        public static string DetailTooltip(Todo t)
        {
            if (!IsOn(t)) return null;
            var sb = new StringBuilder();
            sb.Append(RuleText(t));
            sb.Append(" · 完成后自动滚到下一周期");
            if (t.CycleDoneCount > 0) sb.Append(" · 已完成 ").Append(t.CycleDoneCount).Append(" 次");
            if (t.OverdueCount > 0) sb.Append(" · 累计逾期 ").Append(t.OverdueCount).Append(" 次");
            if (t.Deadline.HasValue && !t.DeletedAt.HasValue)
                sb.Append(" · 下次 ").Append(Store.FromMs(t.Deadline.Value).ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }
}
