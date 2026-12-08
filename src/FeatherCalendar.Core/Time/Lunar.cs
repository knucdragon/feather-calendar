using System.Globalization;

namespace FeatherCalendar.Core.Time;

/// <summary>음력 날짜 (윤달 여부 포함)</summary>
public readonly record struct LunarDate(int Year, int Month, int Day, bool Leap)
{
    public override string ToString() => $"{(Leap ? "윤" : "")}{Month}.{Day}";
}

/// <summary>양력 ↔ 음력 변환 (윈도 내장 한국 음력 달력, 918~2050년)</summary>
public static class Lunar
{
    private static readonly KoreanLunisolarCalendar Cal = new();

    public static bool InRange(DateOnly d) =>
        d.ToDateTime(TimeOnly.MinValue) >= Cal.MinSupportedDateTime && d.ToDateTime(TimeOnly.MinValue) <= Cal.MaxSupportedDateTime;

    public static LunarDate ToLunar(DateOnly solar)
    {
        var dt = solar.ToDateTime(TimeOnly.MinValue);
        int y = Cal.GetYear(dt);
        int idx = Cal.GetMonth(dt);
        int day = Cal.GetDayOfMonth(dt);
        int leap = Cal.GetLeapMonth(y);
        bool isLeap = leap > 0 && idx == leap;
        int month = leap > 0 && idx >= leap ? idx - 1 : idx;
        return new LunarDate(y, month, day, isLeap);
    }

    /// <summary>음력 달의 실제 순번 (윤달이 끼면 뒤 달이 하나씩 밀림)</summary>
    private static int MonthIndex(int year, int month, bool leap)
    {
        int lm = Cal.GetLeapMonth(year);
        if (leap)
        {
            if (lm == 0 || lm != month + 1) return -1;
            return lm;
        }
        return lm > 0 && month >= lm ? month + 1 : month;
    }

    public static int DaysInMonth(int year, int month, bool leap = false)
    {
        // 없는 달(13월 등)·표 밖의 해는 0 (예외로 멈추지 않게)
        if (month < 1 || month > 12) return 0;
        try
        {
            int idx = MonthIndex(year, month, leap);
            if (idx < 1) return 0;
            return Cal.GetDaysInMonth(year, idx);
        }
        catch (ArgumentOutOfRangeException) { return 0; }
    }

    /// <summary>음력 → 양력. 없는 날(30일이 없는 달 등)이면 null</summary>
    public static DateOnly? ToSolar(int year, int month, int day, bool leap = false)
    {
        try
        {
            int idx = MonthIndex(year, month, leap);
            if (idx < 1) return null;
            if (day < 1 || day > Cal.GetDaysInMonth(year, idx)) return null;
            return DateOnly.FromDateTime(Cal.ToDateTime(year, idx, day, 0, 0, 0, 0));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>음력 → 양력. 30일이 없는 달이면 그 달 마지막 날로</summary>
    public static DateOnly? ToSolarClamped(int year, int month, int day, bool leap = false)
    {
        var d = ToSolar(year, month, day, leap);
        if (d != null) return d;
        int days = DaysInMonth(year, month, leap);
        if (days <= 0 && leap) { leap = false; days = DaysInMonth(year, month, false); }
        if (days <= 0) return null;
        return ToSolar(year, month, Math.Min(day, days), leap);
    }

    /// <summary>달력 칸에 쓰는 짧은 표기 — 1일이거나 매 5일마다 "음 3.1" 형식</summary>
    public static string ShortLabel(DateOnly d)
    {
        if (!InRange(d)) return "";
        var l = ToLunar(d);
        return $"{(l.Leap ? "윤" : "")}{l.Month}.{l.Day}";
    }
}
