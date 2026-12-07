namespace FeatherCalendar.Core.Time;

public enum RepeatKind
{
    None = 0,
    Daily = 1,
    Weekdays = 2,
    Weekly = 3,
    Monthly = 4,
    Yearly = 5,
    LunarYearly = 6,
}

/// <summary>반복 규칙. 시작일을 기준으로 날짜를 펼침</summary>
public sealed class Recurrence
{
    public RepeatKind Kind { get; set; }
    public int Interval { get; set; } = 1;
    /// <summary>매주 반복 요일 (비어 있으면 시작일 요일)</summary>
    public List<DayOfWeek>? Days { get; set; }
    /// <summary>매월 N일 (-1 = 말일). 비어 있고 WeekOfMonth도 없으면 시작일 날짜</summary>
    public int? MonthDay { get; set; }
    /// <summary>매월 N번째 X요일 (1~4, -1 = 마지막). 요일은 시작일 요일</summary>
    public int? WeekOfMonth { get; set; }
    public DateOnly? Until { get; set; }
    public int? Count { get; set; }
    /// <summary>빠진 날 (이 날만 건너뜀)</summary>
    public List<DateOnly>? Exceptions { get; set; }

    public Recurrence Clone() => new()
    {
        Kind = Kind, Interval = Interval, Days = Days?.ToList(), MonthDay = MonthDay, WeekOfMonth = WeekOfMonth,
        Until = Until, Count = Count, Exceptions = Exceptions?.ToList(),
    };

    public bool IsNone => Kind == RepeatKind.None;

    /// <summary>시작일부터 펼쳐서 [from, to] 사이 날짜만 돌려줌</summary>
    public IEnumerable<DateOnly> Occurrences(DateOnly start, DateOnly from, DateOnly to)
    {
        if (Kind == RepeatKind.None)
        {
            if (start >= from && start <= to) yield return start;
            yield break;
        }
        int interval = Math.Max(1, Interval);
        var last = Until is DateOnly u && u < to ? u : to;
        int produced = 0;
        int max = Count ?? int.MaxValue;
        var exceptions = Exceptions is { Count: > 0 } ? new HashSet<DateOnly>(Exceptions) : null;

        foreach (var d in Raw(start, last, interval))
        {
            if (d < start) continue;
            if (d > last) yield break;
            produced++;
            if (produced > max) yield break;
            if (exceptions != null && exceptions.Contains(d)) continue;
            if (d >= from) yield return d;
        }
    }

    private IEnumerable<DateOnly> Raw(DateOnly start, DateOnly last, int interval)
    {
        switch (Kind)
        {
            case RepeatKind.Daily:
                for (var d = start; d <= last; d = d.AddDays(interval)) yield return d;
                break;

            case RepeatKind.Weekdays:
                for (var d = start; d <= last; d = d.AddDays(1))
                    if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) yield return d;
                break;

            case RepeatKind.Weekly:
            {
                var days = Days is { Count: > 0 } ? Days.OrderBy(x => ((int)x + 6) % 7).ToList() : new List<DayOfWeek> { start.DayOfWeek };
                var weekStart = start.AddDays(-(((int)start.DayOfWeek + 6) % 7)); // 월요일
                for (var ws = weekStart; ws <= last; ws = ws.AddDays(7 * interval))
                    foreach (var dow in days)
                    {
                        var d = ws.AddDays(((int)dow + 6) % 7);
                        if (d >= start && d <= last) yield return d;
                    }
                break;
            }

            case RepeatKind.Monthly:
            {
                for (int i = 0; ; i += interval)
                {
                    var firstOfMonth = new DateOnly(start.Year, start.Month, 1).AddMonths(i);
                    if (firstOfMonth > last) yield break;
                    var d = MonthlyDate(start, firstOfMonth.Year, firstOfMonth.Month);
                    if (d is DateOnly x) yield return x;
                }
            }

            case RepeatKind.Yearly:
            {
                for (int y = start.Year; y <= last.Year; y += interval)
                {
                    if (start.Month == 2 && start.Day == 29 && !DateTime.IsLeapYear(y)) continue;
                    yield return new DateOnly(y, start.Month, start.Day);
                }
                break;
            }

            case RepeatKind.LunarYearly:
            {
                if (!Lunar.InRange(start)) yield break;
                var l = Lunar.ToLunar(start);
                for (int y = l.Year; y <= last.Year + 1; y += interval)
                {
                    var d = Lunar.ToSolarClamped(y, l.Month, l.Day, false);
                    if (d is DateOnly x)
                    {
                        if (x > last) yield break;
                        yield return x;
                    }
                }
                break;
            }
        }
    }

    private DateOnly? MonthlyDate(DateOnly start, int year, int month)
    {
        int dim = DateTime.DaysInMonth(year, month);
        if (WeekOfMonth is int wom && wom != 0)
        {
            var dow = start.DayOfWeek;
            if (wom > 0)
            {
                var first = new DateOnly(year, month, 1);
                int add = ((int)dow - (int)first.DayOfWeek + 7) % 7;
                var d = first.AddDays(add + 7 * (wom - 1));
                return d.Month == month ? d : null;
            }
            var lastDay = new DateOnly(year, month, dim);
            int back = ((int)lastDay.DayOfWeek - (int)dow + 7) % 7;
            return lastDay.AddDays(-back);
        }
        int md = MonthDay ?? start.Day;
        if (md == -1) return new DateOnly(year, month, dim);
        if (md > dim) return null;
        return new DateOnly(year, month, md);
    }

    private static readonly string[] DowNames = { "일", "월", "화", "수", "목", "금", "토" };

    /// <summary>"매주 월·수", "매월 15일", "매년 음력 3월 5일" 같은 설명</summary>
    public string Describe(DateOnly start)
    {
        string every(string unit) => Interval > 1 ? $"{Interval}{unit}마다" : $"매{unit}";
        string text = Kind switch
        {
            RepeatKind.None => "반복 안 함",
            RepeatKind.Daily => Interval > 1 ? $"{Interval}일마다" : "매일",
            RepeatKind.Weekdays => "평일마다",
            RepeatKind.Weekly => (Interval == 2 ? "격주 " : Interval > 2 ? $"{Interval}주마다 " : "매주 ")
                + string.Join("·", (Days is { Count: > 0 } ? Days : new List<DayOfWeek> { start.DayOfWeek })
                    .OrderBy(x => ((int)x + 6) % 7).Select(x => DowNames[(int)x])) + "요일",
            RepeatKind.Monthly => every("월") + " " + (WeekOfMonth is int w && w != 0
                ? (w > 0 ? $"{w}번째" : "마지막") + $" {DowNames[(int)start.DayOfWeek]}요일"
                : (MonthDay ?? start.Day) == -1 ? "말일" : $"{MonthDay ?? start.Day}일"),
            RepeatKind.Yearly => every("년") + $" {start.Month}월 {start.Day}일",
            RepeatKind.LunarYearly => Lunar.InRange(start)
                ? $"매년 음력 {Lunar.ToLunar(start).Month}월 {Lunar.ToLunar(start).Day}일"
                : "매년 음력",
            _ => "",
        };
        if (Until is DateOnly u) text += $" ({u:yyyy.M.d}까지)";
        else if (Count is int c) text += $" ({c}회)";
        return text;
    }
}
