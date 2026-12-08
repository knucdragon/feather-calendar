using System.Globalization;
using System.Text.RegularExpressions;
using FeatherCalendar.Core.Time;

namespace FeatherCalendar.Core.Parse;

public enum QuickKind { Event, Todo, Memo }

public sealed class QuickResult
{
    public QuickKind Kind { get; set; } = QuickKind.Event;
    public string Title { get; set; } = "";
    public DateOnly Date { get; set; }
    public bool DateGiven { get; set; }
    public TimeOnly? Start { get; set; }
    public TimeOnly? End { get; set; }
    public Recurrence? Recurrence { get; set; }
    public string? Category { get; set; }
    public bool IsDeadline { get; set; }
    public bool Lunar { get; set; }

    public bool AllDay => Start == null;

    public string Describe() =>
        (Kind switch { QuickKind.Todo => "할 일", QuickKind.Memo => "메모", _ => IsDeadline ? "마감" : "일정" }) + " · " + DescribeWhen()
        + (Category != null ? " · #" + Category : "");

    /// <summary>"12월 15일(화) 오후 3시~5시 · 매주 화요일"처럼 언제인지만</summary>
    public string DescribeWhen(bool withDate = true)
    {
        var when = withDate ? Date.ToString("M월 d일(ddd)", CultureInfo.GetCultureInfo("ko-KR")) : "";
        if (Start is TimeOnly s)
            when += (when.Length > 0 ? " " : "") + TimeRange(s, End);
        if (Recurrence != null) when += (when.Length > 0 ? " · " : "") + Recurrence.Describe(Date);
        return when;
    }

    /// <summary>오전·오후가 같으면 한 번만: "오후 3시~5시", "오전 11시~오후 1시"</summary>
    public static string TimeRange(TimeOnly s, TimeOnly? e)
    {
        if (e is not TimeOnly end) return Fmt(s);
        bool samePeriod = (s.Hour < 12) == (end.Hour < 12);
        return $"{Fmt(s)}~{(samePeriod ? Fmt(end)[3..] : Fmt(end))}";
    }

    private static string Fmt(TimeOnly t) =>
        (t.Hour < 12 ? "오전 " : "오후 ") + (t.Hour % 12 == 0 ? 12 : t.Hour % 12) + "시" + (t.Minute > 0 ? $" {t.Minute}분" : "");
}

/// <summary>
/// 한국어 한 줄 입력을 일정·할 일로 바꿈 (인터넷 없이 동작).
/// 예) "내일 오후 3시 주간회의", "다음주 화요일 10시~12시 투자심의", "할일 보고서 마감 12/15", "매주 월요일 9시 팀회의 #업무", "음력 3월 5일 어머니 생신 매년"
/// </summary>
public static class QuickParser
{
    private static readonly string[] DowKo = { "일", "월", "화", "수", "목", "금", "토" };
    private const RegexOptions O = RegexOptions.CultureInvariant;

    public static QuickResult Parse(string input, DateOnly today)
    {
        var r = new QuickResult { Date = today };
        var s = " " + (input ?? "").Trim() + " ";

        // 종류
        var kindM = Regex.Match(s, @"^\s*(할\s?일|투두|todo|to-do)\s*[:：]?\s*", O | RegexOptions.IgnoreCase);
        if (kindM.Success) { r.Kind = QuickKind.Todo; s = " " + s[kindM.Length..]; }
        else
        {
            var memoM = Regex.Match(s, @"^\s*메모\s*[:：]\s*", O);
            if (memoM.Success) { r.Kind = QuickKind.Memo; s = " " + s[memoM.Length..]; }
        }

        // 분류 #업무
        var tag = Regex.Match(s, @"\s#(\S+)", O);
        if (tag.Success) { r.Category = tag.Groups[1].Value; s = s.Remove(tag.Index, tag.Length) + " "; }

        // 마감
        if (Regex.IsMatch(s, @"마감|데드라인|기한|제출일", O)) r.IsDeadline = true;

        // 반복
        s = ParseRecurrence(s, r);

        // 날짜
        s = ParseDate(s, r, today);

        // 시간
        s = ParseTime(s, r);

        // 반복 규칙의 시작일 보정 (매주 X요일인데 날짜가 없으면 다가오는 X요일)
        if (r.Recurrence is { Kind: RepeatKind.Weekly, Days.Count: > 0 } wk && !r.DateGiven)
        {
            var target = wk.Days!.OrderBy(d => ((int)d - (int)today.DayOfWeek + 7) % 7).First();
            r.Date = today.AddDays(((int)target - (int)today.DayOfWeek + 7) % 7);
        }
        if (r.Recurrence is { Kind: RepeatKind.Monthly, MonthDay: int md } && md > 0 && !r.DateGiven)
        {
            // 다가오는 그 날짜 (31일처럼 없는 달은 건너뜀)
            var first = new DateOnly(today.Year, today.Month, 1);
            for (int i = 0; i < 13; i++)
            {
                var m = first.AddMonths(i);
                if (md > DateTime.DaysInMonth(m.Year, m.Month)) continue;
                var cand = new DateOnly(m.Year, m.Month, md);
                if (cand < today) continue;
                r.Date = cand;
                break;
            }
            if (md <= 28) r.Recurrence.MonthDay = null;
        }

        // 제목 정리
        var title = Regex.Replace(s, @"\s+", " ").Trim();
        title = Regex.Replace(title, @"^(에|에는|부터|까지|에서)\s+", "", O);
        title = Regex.Replace(title, @"\s+(에|에는|까지|부터)$", "", O);
        title = title.Trim(' ', ',', '.', '-', '~', ':');
        if (r.Kind == QuickKind.Event && r.Start == null && !r.DateGiven && r.Recurrence == null && r.IsDeadline == false)
        {
            // 날짜·시간이 전혀 없으면 오늘 할 일로 보는 편이 자연스러움
            r.Kind = QuickKind.Todo;
        }
        r.Title = title.Length == 0 ? (r.Kind == QuickKind.Todo ? "할 일" : "새 일정") : title;
        return r;
    }

    /// <summary>그 달에 없는 날은 가까운 날로 (0일 → 1일, 31일 → 말일)</summary>
    private static DateOnly SafeDate(int y, int m, int d) => new(y, m, Math.Clamp(d, 1, DateTime.DaysInMonth(y, m)));

    private static DayOfWeek? Dow(string ko)
    {
        int i = Array.IndexOf(DowKo, ko);
        return i < 0 ? null : (DayOfWeek)i;
    }

    private static string Cut(string s, Match m) => s.Remove(m.Index, m.Length).Insert(m.Index, " ");

    private static string ParseRecurrence(string s, QuickResult r)
    {
        Match m;
        if ((m = Regex.Match(s, @"(매일|날마다)", O)).Success)
        { r.Recurrence = new Recurrence { Kind = RepeatKind.Daily }; return Cut(s, m); }
        if ((m = Regex.Match(s, @"(평일마다|매주\s?평일|평일\s?매일|주중\s?매일)", O)).Success)
        { r.Recurrence = new Recurrence { Kind = RepeatKind.Weekdays }; return Cut(s, m); }
        if ((m = Regex.Match(s, @"(매주|격주|(\d)주마다)\s?(([일월화수목금토])(?:요일|(?=\s?[,·/、]))(?:\s?[,·/、]\s?|\s?(?:와|과|하고)\s?)?)+", O)).Success)
        {
            var days = new List<DayOfWeek>();
            foreach (Capture c in m.Groups[4].Captures) if (Dow(c.Value) is DayOfWeek d && !days.Contains(d)) days.Add(d);
            int interval = m.Groups[1].Value == "격주" ? 2 : m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
            r.Recurrence = new Recurrence { Kind = RepeatKind.Weekly, Days = days, Interval = interval };
            return Cut(s, m);
        }
        if ((m = Regex.Match(s, @"(매주|격주)", O)).Success)
        { r.Recurrence = new Recurrence { Kind = RepeatKind.Weekly, Interval = m.Value == "격주" ? 2 : 1 }; return Cut(s, m); }
        if ((m = Regex.Match(s, @"(매월|매달)\s?(말일|마지막\s?날)", O)).Success)
        { r.Recurrence = new Recurrence { Kind = RepeatKind.Monthly, MonthDay = -1 }; return Cut(s, m); }
        if ((m = Regex.Match(s, @"(매월|매달)\s?(\d{1,2})\s?일", O)).Success)
        {
            int md = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            // 0일·45일처럼 없는 날은 '매월'(시작한 날과 같은 날)로 — 없는 날로 두면 일정이 한 번도 안 보이거나 멈춤
            r.Recurrence = new Recurrence { Kind = RepeatKind.Monthly, MonthDay = md is >= 1 and <= 31 ? md : null };
            return Cut(s, m);
        }
        if ((m = Regex.Match(s, @"(매월|매달)", O)).Success)
        { r.Recurrence = new Recurrence { Kind = RepeatKind.Monthly }; return Cut(s, m); }
        if ((m = Regex.Match(s, @"(매년|해마다)", O)).Success)
        { r.Recurrence = new Recurrence { Kind = RepeatKind.Yearly }; return Cut(s, m); }
        return s;
    }

    private static string ParseDate(string s, QuickResult r, DateOnly today)
    {
        Match m;
        // 음력 3월 5일
        if ((m = Regex.Match(s, @"음력\s?(윤\s?)?(\d{1,2})\s?월\s?(\d{1,2})\s?일", O)).Success)
        {
            int mo = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), d = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            bool leap = m.Groups[1].Success;
            var ly = Lunar.ToLunar(today).Year;
            var sol = Lunar.ToSolarClamped(ly, mo, d, leap);
            if (sol == null || sol < today) sol = Lunar.ToSolarClamped(ly + 1, mo, d, leap);
            if (sol is DateOnly x)
            {
                r.Date = x; r.DateGiven = true; r.Lunar = true;
                if (r.Recurrence is { Kind: RepeatKind.Yearly }) r.Recurrence.Kind = RepeatKind.LunarYearly;
            }
            return Cut(s, m);
        }
        // 2027년 1월 3일 / 2027.1.3 / 2027-01-03
        if ((m = Regex.Match(s, @"(\d{4})\s?[년.\-/]\s?(\d{1,2})\s?[월.\-/]\s?(\d{1,2})\s?일?", O)).Success)
        {
            if (TryDate(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), out var d))
            { r.Date = d; r.DateGiven = true; return Cut(s, m); }
        }
        // 12월 15일 / 12/15 / 12.15
        if ((m = Regex.Match(s, @"(?<![\d.:])(\d{1,2})\s?월\s?(\d{1,2})\s?일", O)).Success
            || (m = Regex.Match(s, @"(?<![\d.:])(\d{1,2})\s?[/.]\s?(\d{1,2})(?![\d:]|\s?[시분%])", O)).Success)
        {
            int mo = int.Parse(m.Groups[1].Value), d = int.Parse(m.Groups[2].Value);
            if (TryDate(today.Year, mo, d, out var x))
            {
                if (x < today.AddDays(-30)) TryDate(today.Year + 1, mo, d, out x);
                r.Date = x; r.DateGiven = true; return Cut(s, m);
            }
        }
        // 다음 달 N일 / 이번 달 N일
        if ((m = Regex.Match(s, @"(다음\s?달|담달|이번\s?달)\s?(\d{1,2})\s?일", O)).Success)
        {
            var baseMonth = m.Groups[1].Value.StartsWith("이번") ? today : today.AddMonths(1);
            r.Date = SafeDate(baseMonth.Year, baseMonth.Month, int.Parse(m.Groups[2].Value));
            r.DateGiven = true;
            return Cut(s, m);
        }
        // 이번주/다음주/다다음주 X요일
        if ((m = Regex.Match(s, @"(이번\s?주|금주|다음\s?주|담주|다다음\s?주|저번\s?주|지난\s?주)\s?([일월화수목금토])요일", O)).Success)
        {
            var w = m.Groups[1].Value.Replace(" ", "");
            int weeks = w switch { "다음주" or "담주" => 1, "다다음주" => 2, "저번주" or "지난주" => -1, _ => 0 };
            var target = Dow(m.Groups[2].Value)!.Value;
            int mondayOffset = ((int)today.DayOfWeek + 6) % 7;
            var monday = today.AddDays(-mondayOffset + 7 * weeks);
            r.Date = monday.AddDays(((int)target + 6) % 7);
            r.DateGiven = true;
            return Cut(s, m);
        }
        // 상대 날짜
        var rel = new (string Pattern, int Days)[]
        {
            (@"(오늘|금일)", 0), (@"(내일|낼|명일)", 1), (@"(모레|모래)", 2), (@"글피", 3), (@"(어제|어저께)", -1), (@"그저께|그제", -2),
        };
        foreach (var (p, days) in rel)
            if ((m = Regex.Match(s, $"(?<![가-힣]){p}", O)).Success)
            { r.Date = today.AddDays(days); r.DateGiven = true; return Cut(s, m); }
        if ((m = Regex.Match(s, @"(\d{1,3})\s?(일|주|달|개월)\s?(후|뒤)", O)).Success)
        {
            int n = int.Parse(m.Groups[1].Value);
            r.Date = m.Groups[2].Value switch { "일" => today.AddDays(n), "주" => today.AddDays(7 * n), _ => today.AddMonths(n) };
            r.DateGiven = true;
            return Cut(s, m);
        }
        if ((m = Regex.Match(s, @"(이번\s?)?주말", O)).Success)
        {
            int add = ((int)DayOfWeek.Saturday - (int)today.DayOfWeek + 7) % 7;
            r.Date = today.AddDays(add); r.DateGiven = true; return Cut(s, m);
        }
        // X요일 (매주 X요일은 반복에서 이미 뺌) — 다가오는 그 요일 (오늘 포함)
        if (r.Recurrence == null && (m = Regex.Match(s, @"(?<![가-힣])([일월화수목금토])요일", O)).Success)
        {
            var target = Dow(m.Groups[1].Value)!.Value;
            r.Date = today.AddDays(((int)target - (int)today.DayOfWeek + 7) % 7);
            r.DateGiven = true;
            return Cut(s, m);
        }
        // N일 (이번 달, 지났으면 다음 달)
        if ((m = Regex.Match(s, @"(?<![\d월])\s(\d{1,2})\s?일(?![간])", O)).Success)
        {
            int d = int.Parse(m.Groups[1].Value);
            if (d >= 1 && d <= 31)
            {
                var x = SafeDate(today.Year, today.Month, d);
                if (x < today) { var nm = today.AddMonths(1); x = SafeDate(nm.Year, nm.Month, d); }
                r.Date = x; r.DateGiven = true; return Cut(s, m);
            }
        }
        return s;
    }

    private static bool TryDate(int y, int m, int d, out DateOnly date)
    {
        date = default;
        if (y < 1900 || y > 2200 || m < 1 || m > 12 || d < 1 || d > DateTime.DaysInMonth(y, m)) return false;
        date = new DateOnly(y, m, d);
        return true;
    }

    private const string Period = @"(오전|오후|아침|점심|저녁|밤|새벽|낮)";

    private static int ToHour(string? period, int h)
    {
        switch (period)
        {
            case "오전": case "아침": case "새벽": return h == 12 ? 0 : h;
            case "오후": case "저녁": case "밤": case "낮": return h < 12 ? h + 12 : h;
            case "점심": return h <= 5 ? h + 12 : h;
            default:
                // 시간대 말이 없으면: 1~6시는 오후로 봄 (업무 시간 기준)
                if (h >= 1 && h <= 6) return h + 12;
                return h;
        }
    }

    private static string ParseTime(string s, QuickResult r)
    {
        Match m;
        string one = Period + @"?\s?(\d{1,2})(?:\s?:\s?(\d{2})|\s?시(?!간)(?:\s?(반|(\d{1,2})\s?분))?)";
        // 범위: 3시~5시, 10:00-12:00, 오후 2시부터 4시까지
        m = Regex.Match(s, one + @"\s?(?:~|-|–|부터)\s?" + one + @"(?:\s?까지)?", O);
        if (m.Success)
        {
            var (h1, m1) = TimeOf(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value);
            var p2 = m.Groups[6].Success && m.Groups[6].Value.Length > 0 ? m.Groups[6].Value : (m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : null);
            var (h2, mi2) = TimeOf(p2 ?? "", m.Groups[7].Value, m.Groups[8].Value, m.Groups[9].Value, m.Groups[10].Value);
            if (m.Groups[1].Value.Length == 0 && h2 < h1 && h2 + 12 < 24 && ToHourRaw(m.Groups[7].Value) <= 12) h2 += 12;
            if (h1 < 24 && h2 < 24 && m1 < 60 && mi2 < 60)
            {
                r.Start = new TimeOnly(h1, m1);
                r.End = new TimeOnly(h2, mi2);
                if (r.End <= r.Start) r.End = r.Start.Value.AddHours(1);
                return Cut(s, m);
            }
        }
        if ((m = Regex.Match(s, "정오", O)).Success) { r.Start = new TimeOnly(12, 0); s = Cut(s, m); }
        else if ((m = Regex.Match(s, "자정", O)).Success) { r.Start = new TimeOnly(0, 0); s = Cut(s, m); }
        else if ((m = Regex.Match(s, one, O)).Success)
        {
            var (h, mi) = TimeOf(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value);
            if (h < 24 && mi < 60) { r.Start = new TimeOnly(h, mi); s = Cut(s, m); }
        }
        else if ((m = Regex.Match(s, @"(점심|저녁)(?:\s?(?:시간|때))?(?=\s)", O)).Success && r.Kind != QuickKind.Todo)
        {
            r.Start = m.Groups[1].Value == "점심" ? new TimeOnly(12, 0) : new TimeOnly(18, 30);
            s = Cut(s, m);
        }
        // 지속 시간: 2시간, 30분간
        if (r.Start is TimeOnly st && r.End == null)
        {
            if ((m = Regex.Match(s, @"(\d{1,2})\s?시간(\s?(\d{1,2})\s?분)?\s?(동안)?", O)).Success)
            {
                var dur = TimeSpan.FromHours(int.Parse(m.Groups[1].Value)) + (m.Groups[3].Success ? TimeSpan.FromMinutes(int.Parse(m.Groups[3].Value)) : TimeSpan.Zero);
                r.End = st.Add(dur);
                s = Cut(s, m);
            }
            else if ((m = Regex.Match(s, @"(\d{1,3})\s?분\s?(간|동안)", O)).Success)
            {
                r.End = st.AddMinutes(int.Parse(m.Groups[1].Value));
                s = Cut(s, m);
            }
        }
        return s;
    }

    private static int ToHourRaw(string h) => int.TryParse(h, out var x) ? x : 99;

    private static (int H, int M) TimeOf(string period, string hour, string colonMin, string half, string min)
    {
        int h = int.Parse(hour, CultureInfo.InvariantCulture);
        int mi = 0;
        if (!string.IsNullOrEmpty(colonMin)) mi = int.Parse(colonMin, CultureInfo.InvariantCulture);
        else if (half == "반") mi = 30;
        else if (!string.IsNullOrEmpty(min)) mi = int.Parse(min, CultureInfo.InvariantCulture);
        // 24시간 표기(13:00)는 그대로
        if (h > 12 || !string.IsNullOrEmpty(colonMin) && string.IsNullOrEmpty(period) && h >= 7) return (h, mi);
        return (ToHour(string.IsNullOrEmpty(period) ? null : period, h), mi);
    }
}
