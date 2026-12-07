using System.Collections.Concurrent;

namespace FeatherCalendar.Core.Time;

public enum HolidayType
{
    NewYear, Seollal, Chuseok, NationalDay, Children, Buddha, Memorial, Christmas, Labor, Constitution, Special, Substitute
}

public sealed record Holiday(DateOnly Date, string Name, HolidayType Type);

/// <summary>
/// 대한민국 관공서 공휴일 계산 (대체공휴일 포함).
/// - 설·추석: 연휴(3일)가 일요일이나 다른 공휴일과 겹치면 연휴 다음 첫 평일 (2014~)
/// - 어린이날: 토·일요일이나 다른 공휴일과 겹치면 다음 첫 평일 (2014~)
/// - 3·1절·광복절·개천절·한글날: 토·일요일이나 다른 공휴일과 겹치면 (2021.8.4~)
/// - 부처님오신날·성탄절: (2023.5.4~), 노동절·제헌절: 공휴일 지정과 함께 (2026~)
/// - 신정·현충일: 대체공휴일 없음
/// - 선거일·임시공휴일은 알려진 날만 넣어 둠 (구글 공휴일 달력이 있으면 함께 보임)
/// </summary>
public static class KoreanHolidays
{
    private static readonly ConcurrentDictionary<int, IReadOnlyList<Holiday>> Cache = new();

    /// <summary>선거일·임시공휴일 (월력요항·정부 발표 기준)</summary>
    private static readonly (DateOnly Date, string Name)[] SpecialDays =
    {
        (new DateOnly(2020, 4, 15), "국회의원 선거일"),
        (new DateOnly(2020, 8, 17), "임시공휴일"),
        (new DateOnly(2022, 3, 9), "대통령 선거일"),
        (new DateOnly(2022, 6, 1), "지방선거일"),
        (new DateOnly(2023, 10, 2), "임시공휴일"),
        (new DateOnly(2024, 4, 10), "국회의원 선거일"),
        (new DateOnly(2024, 10, 1), "국군의 날(임시공휴일)"),
        (new DateOnly(2025, 1, 27), "임시공휴일"),
        (new DateOnly(2025, 6, 3), "대통령 선거일"),
        (new DateOnly(2026, 6, 3), "지방선거일"),
        (new DateOnly(2028, 4, 12), "국회의원 선거일"),
        (new DateOnly(2030, 6, 12), "지방선거일"),
    };

    public static IReadOnlyList<Holiday> ForYear(int year) => Cache.GetOrAdd(year, Compute);

    public static IEnumerable<Holiday> On(DateOnly d) => ForYear(d.Year).Where(h => h.Date == d);

    public static bool IsHoliday(DateOnly d) => ForYear(d.Year).Any(h => h.Date == d);

    public static string? NameOf(DateOnly d)
    {
        var names = On(d).Select(h => h.Name).Distinct().ToList();
        return names.Count == 0 ? null : string.Join("·", names);
    }

    private static IReadOnlyList<Holiday> Compute(int year)
    {
        var list = new List<Holiday>();
        void Add(DateOnly d, string n, HolidayType t) => list.Add(new Holiday(d, n, t));

        Add(new DateOnly(year, 1, 1), "신정", HolidayType.NewYear);
        Add(new DateOnly(year, 3, 1), "3·1절", HolidayType.NationalDay);
        if (year >= 2026) Add(new DateOnly(year, 5, 1), "노동절", HolidayType.Labor);
        Add(new DateOnly(year, 5, 5), "어린이날", HolidayType.Children);
        Add(new DateOnly(year, 6, 6), "현충일", HolidayType.Memorial);
        if (year >= 2026 || year < 2008) Add(new DateOnly(year, 7, 17), "제헌절", HolidayType.Constitution);
        Add(new DateOnly(year, 8, 15), "광복절", HolidayType.NationalDay);
        Add(new DateOnly(year, 10, 3), "개천절", HolidayType.NationalDay);
        if (year >= 2013 || year < 1991) Add(new DateOnly(year, 10, 9), "한글날", HolidayType.NationalDay);
        Add(new DateOnly(year, 12, 25), "성탄절", HolidayType.Christmas);

        // 음력 공휴일
        var seol = Lunar.ToSolar(year, 1, 1);
        DateOnly? seolStart = null, chuseokStart = null;
        if (seol is DateOnly s)
        {
            seolStart = s.AddDays(-1);
            Add(s.AddDays(-1), "설날 연휴", HolidayType.Seollal);
            Add(s, "설날", HolidayType.Seollal);
            Add(s.AddDays(1), "설날 연휴", HolidayType.Seollal);
        }
        var buddha = Lunar.ToSolar(year, 4, 8);
        if (buddha is DateOnly b) Add(b, "부처님오신날", HolidayType.Buddha);
        var chuseok = Lunar.ToSolar(year, 8, 15);
        if (chuseok is DateOnly c)
        {
            chuseokStart = c.AddDays(-1);
            Add(c.AddDays(-1), "추석 연휴", HolidayType.Chuseok);
            Add(c, "추석", HolidayType.Chuseok);
            Add(c.AddDays(1), "추석 연휴", HolidayType.Chuseok);
        }
        foreach (var (d, n) in SpecialDays)
            if (d.Year == year) Add(d, n, HolidayType.Special);

        // 대체공휴일
        var taken = new HashSet<DateOnly>(list.Select(h => h.Date));
        var triggers = new List<(DateOnly After, int Count)>();

        bool Overlaps(DateOnly d, HolidayType self) => list.Any(h => h.Date == d && h.Type != self);

        void Block(DateOnly? start, HolidayType t, int fromYear)
        {
            if (start is not DateOnly st || year < fromYear) return;
            int n = 0;
            for (int i = 0; i < 3; i++)
            {
                var d = st.AddDays(i);
                if (d.DayOfWeek == DayOfWeek.Sunday || Overlaps(d, t)) n++;
            }
            if (n > 0) triggers.Add((st.AddDays(2), n));
        }
        Block(seolStart, HolidayType.Seollal, 2014);
        Block(chuseokStart, HolidayType.Chuseok, 2014);

        var substitutable = new List<Holiday>();
        foreach (var h in list)
        {
            bool eligible = h.Type switch
            {
                HolidayType.Children => h.Date >= new DateOnly(2014, 1, 1),
                HolidayType.NationalDay => h.Date >= new DateOnly(2021, 8, 4),
                HolidayType.Buddha or HolidayType.Christmas => h.Date >= new DateOnly(2023, 5, 4),
                HolidayType.Labor or HolidayType.Constitution => h.Date.Year >= 2026,
                _ => false,
            };
            if (eligible) substitutable.Add(h);
        }
        foreach (var group in substitutable.GroupBy(h => h.Date))
        {
            var d = group.Key;
            bool weekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            // 같은 날 겹친 다른 공휴일 (설·추석 연휴와 겹친 경우는 연휴 쪽에서 이미 셈)
            bool overlapOther = list.Any(h => h.Date == d && !group.Contains(h) && h.Type is not (HolidayType.Seollal or HolidayType.Chuseok));
            int lost = group.Count() - 1 + (weekend ? 1 : 0);
            if (!weekend && overlapOther) lost = Math.Max(lost, 1);
            if (lost > 0) triggers.Add((d, lost));
        }

        foreach (var (after, count) in triggers.OrderBy(t => t.After))
        {
            var d = after;
            for (int i = 0; i < count; i++)
            {
                do d = d.AddDays(1);
                while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || taken.Contains(d));
                taken.Add(d);
                list.Add(new Holiday(d, "대체공휴일", HolidayType.Substitute));
            }
        }

        // 같은 날 공휴일은 넣은 순서대로 (안드로이드와 같은 이름 순서)
        return list.OrderBy(h => h.Date).ToList();
    }
}

/// <summary>근무일·주차 계산</summary>
public static class WorkCalendar
{
    /// <summary>근무 요일 (기본 월~금)</summary>
    public static bool IsWorkday(DateOnly d, IReadOnlyCollection<DayOfWeek>? workDays = null)
    {
        var days = workDays ?? DefaultWorkDays;
        return days.Contains(d.DayOfWeek) && !KoreanHolidays.IsHoliday(d);
    }

    public static readonly DayOfWeek[] DefaultWorkDays =
        { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

    public static int WorkdaysInMonth(int year, int month, IReadOnlyCollection<DayOfWeek>? workDays = null)
    {
        int n = 0, days = DateTime.DaysInMonth(year, month);
        for (int i = 1; i <= days; i++) if (IsWorkday(new DateOnly(year, month, i), workDays)) n++;
        return n;
    }

    /// <summary>오늘을 포함해 이번 달에 남은 근무일</summary>
    public static int RemainingWorkdays(DateOnly today, IReadOnlyCollection<DayOfWeek>? workDays = null)
    {
        int n = 0, days = DateTime.DaysInMonth(today.Year, today.Month);
        for (int i = today.Day; i <= days; i++) if (IsWorkday(new DateOnly(today.Year, today.Month, i), workDays)) n++;
        return n;
    }

    public static int IsoWeek(DateOnly d) => System.Globalization.ISOWeek.GetWeekOfYear(d.ToDateTime(TimeOnly.MinValue));

    /// <summary>"12월 2주차" 형식 (그 주의 목요일이 속한 달 기준)</summary>
    public static (int Month, int Week) MonthWeek(DateOnly d)
    {
        int offset = ((int)d.DayOfWeek + 6) % 7; // 월요일 0
        var thursday = d.AddDays(3 - offset);
        var first = new DateOnly(thursday.Year, thursday.Month, 1);
        int firstOffset = ((int)first.DayOfWeek + 6) % 7;
        var firstThursday = first.AddDays((3 - firstOffset + 7) % 7);
        int week = (thursday.DayNumber - firstThursday.DayNumber) / 7 + 1;
        return (thursday.Month, week);
    }
}
