using System.Globalization;
using System.Text;
using FeatherCalendar.Core.Time;

namespace FeatherCalendar.Core.Naver;

/// <summary>iCalendar 한 줄 (이름;매개변수=값:내용)</summary>
public sealed class IcsProperty
{
    public string Name { get; set; } = "";
    public List<KeyValuePair<string, string>> Params { get; } = new();
    public string Value { get; set; } = "";

    public string? Param(string key) =>
        Params.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    public IcsProperty Clone()
    {
        var c = new IcsProperty { Name = Name, Value = Value };
        c.Params.AddRange(Params);
        return c;
    }
}

/// <summary>iCalendar 묶음 (VCALENDAR·VEVENT·VALARM 등). 모르는 줄도 그대로 들고 있다가 다시 씀 — 네이버가 붙인 정보를 잃지 않게</summary>
public sealed class IcsComponent
{
    public string Name { get; set; } = "";
    public List<IcsProperty> Props { get; } = new();
    public List<IcsComponent> Children { get; } = new();

    public IcsProperty? Get(string name) => Props.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    public IEnumerable<IcsProperty> All(string name) => Props.Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    public string? Text(string name) => Get(name) is IcsProperty p ? Ics.Unescape(p.Value) : null;
    public void Remove(string name) => Props.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public IcsProperty Set(string name, string value, params (string Key, string Value)[] pars)
    {
        var p = new IcsProperty { Name = name, Value = value };
        foreach (var (k, v) in pars) p.Params.Add(new(k, v));
        int i = Props.FindIndex(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        Remove(name);
        if (i >= 0 && i <= Props.Count) Props.Insert(i, p); else Props.Add(p);
        return p;
    }

    public void SetText(string name, string? text)
    {
        if (string.IsNullOrEmpty(text)) Remove(name);
        else Set(name, Ics.Escape(text));
    }

    public IEnumerable<IcsComponent> Kids(string name) =>
        Children.Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    public IcsComponent Clone()
    {
        var c = new IcsComponent { Name = Name };
        c.Props.AddRange(Props.Select(p => p.Clone()));
        c.Children.AddRange(Children.Select(k => k.Clone()));
        return c;
    }
}

/// <summary>iCalendar(.ics) 읽기·쓰기 — 네이버 캘린더(CalDAV)와 주고받는 일정 글</summary>
public static class Ics
{
    // ───────────── 읽기 ─────────────

    /// <summary>글 → 묶음 나무 (맨 위 VCALENDAR). 망가진 글이면 null</summary>
    public static IcsComponent? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var lines = Unfold(text);
        var stack = new Stack<IcsComponent>();
        IcsComponent? root = null;
        foreach (var raw in lines)
        {
            if (raw.Length == 0) continue;
            var p = ParseLine(raw);
            if (p == null) continue;
            if (p.Name.Equals("BEGIN", StringComparison.OrdinalIgnoreCase))
            {
                var c = new IcsComponent { Name = p.Value.Trim().ToUpperInvariant() };
                if (stack.Count > 0) stack.Peek().Children.Add(c); else root ??= c;
                stack.Push(c);
            }
            else if (p.Name.Equals("END", StringComparison.OrdinalIgnoreCase))
            {
                if (stack.Count > 0) stack.Pop();
            }
            else if (stack.Count > 0) stack.Peek().Props.Add(p);
        }
        return root;
    }

    private static List<string> Unfold(string text)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t')) { sb.Append(line, 1, line.Length - 1); continue; }
            if (sb.Length > 0) list.Add(sb.ToString());
            sb.Clear().Append(line);
        }
        if (sb.Length > 0) list.Add(sb.ToString());
        return list;
    }

    /// <summary>한 줄 나누기 — 따옴표 안의 ; : 는 구분자로 보지 않음</summary>
    private static IcsProperty? ParseLine(string line)
    {
        int i = 0;
        bool quoted = false;
        int nameEnd = -1, valueStart = -1;
        for (; i < line.Length; i++)
        {
            char ch = line[i];
            if (ch == '"') quoted = !quoted;
            else if (!quoted && ch == ';' && nameEnd < 0) nameEnd = i;
            else if (!quoted && ch == ':') { valueStart = i + 1; break; }
        }
        if (valueStart < 0) return null;
        var head = line[..(valueStart - 1)];
        var p = new IcsProperty { Value = line[valueStart..] };
        var parts = SplitParams(head);
        p.Name = parts[0].Trim().ToUpperInvariant();
        foreach (var part in parts.Skip(1))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var v = part[(eq + 1)..];
            if (v.Length >= 2 && v[0] == '"' && v[^1] == '"') v = v[1..^1];
            p.Params.Add(new(part[..eq].Trim().ToUpperInvariant(), v));
        }
        return p;
    }

    private static List<string> SplitParams(string head)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        bool q = false;
        foreach (var ch in head)
        {
            if (ch == '"') q = !q;
            if (ch == ';' && !q) { list.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(ch);
        }
        list.Add(sb.ToString());
        return list;
    }

    public static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[++i];
                sb.Append(n switch { 'n' or 'N' => '\n', _ => n });
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    public static string Escape(string s) =>
        s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "");

    // ───────────── 쓰기 ─────────────

    public static string Serialize(IcsComponent root)
    {
        var sb = new StringBuilder();
        Write(sb, root);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, IcsComponent c)
    {
        Fold(sb, "BEGIN:" + c.Name);
        foreach (var p in c.Props)
        {
            var line = new StringBuilder(p.Name);
            foreach (var kv in p.Params)
            {
                var v = kv.Value;
                if (v.IndexOfAny(new[] { ':', ';', ',' }) >= 0 && !(v.StartsWith('"') && v.EndsWith('"'))) v = "\"" + v + "\"";
                line.Append(';').Append(kv.Key).Append('=').Append(v);
            }
            line.Append(':').Append(p.Value);
            Fold(sb, line.ToString());
        }
        foreach (var k in c.Children) Write(sb, k);
        Fold(sb, "END:" + c.Name);
    }

    /// <summary>75바이트마다 접기 (한글이 중간에 잘리지 않게 글자 단위로)</summary>
    private static void Fold(StringBuilder sb, string line)
    {
        int bytes = 0;
        bool first = true;
        var e = StringInfo.GetTextElementEnumerator(line);
        while (e.MoveNext())
        {
            var el = (string)e.Current;
            int n = Encoding.UTF8.GetByteCount(el);
            int limit = first ? 75 : 74;
            if (bytes + n > limit)
            {
                sb.Append("\r\n ");
                bytes = 0;
                first = false;
            }
            sb.Append(el);
            bytes += n;
        }
        sb.Append("\r\n");
    }

    // ───────────── 날짜·시각 ─────────────

    /// <summary>DTSTART 같은 날짜 줄 → 이 PC 시각 (종일이면 그날 0시)</summary>
    public static (DateTime Local, bool AllDay)? ReadDate(IcsProperty? p) => p == null ? null : ReadDate(p.Value, p.Param("VALUE"), p.Param("TZID"));

    public static (DateTime Local, bool AllDay)? ReadDate(string value, string? valueType, string? tzid)
    {
        value = value.Trim();
        if (string.Equals(valueType, "DATE", StringComparison.OrdinalIgnoreCase) || value.Length == 8)
        {
            return DateTime.TryParseExact(value[..Math.Min(8, value.Length)], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? (DateTime.SpecifyKind(d, DateTimeKind.Unspecified), true) : null;
        }
        bool utc = value.EndsWith('Z') || value.EndsWith('z');
        var v = utc ? value[..^1] : value;
        if (!DateTime.TryParseExact(v, new[] { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            return null;
        if (utc) return (DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(t, DateTimeKind.Utc), TimeZoneInfo.Local), DateTimeKind.Unspecified), false);
        if (tzid != null && FindZone(tzid) is TimeZoneInfo z && z.Id != TimeZoneInfo.Local.Id)
        {
            try
            {
                var u = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(t, DateTimeKind.Unspecified), z);
                return (DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(u, TimeZoneInfo.Local), DateTimeKind.Unspecified), false);
            }
            catch { /* 없는 시각(서머타임 경계) 등 — 그대로 씀 */ }
        }
        return (DateTime.SpecifyKind(t, DateTimeKind.Unspecified), false);
    }

    private static readonly Dictionary<string, TimeZoneInfo?> _zones = new();

    public static TimeZoneInfo? FindZone(string id)
    {
        lock (_zones)
        {
            if (_zones.TryGetValue(id, out var z)) return z;
            TimeZoneInfo? found = null;
            try { found = TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch
            {
                // 윈도에서 IANA 이름을 못 찾을 때 — 한국은 서머타임이 없으니 +9로
                if (id.Equals("Asia/Seoul", StringComparison.OrdinalIgnoreCase))
                    found = TimeZoneInfo.CreateCustomTimeZone("Asia/Seoul", TimeSpan.FromHours(9), "Asia/Seoul", "KST");
            }
            _zones[id] = found;
            return found;
        }
    }

    /// <summary>이 PC 시간대의 IANA 이름 (Asia/Seoul 등)</summary>
    public static string LocalZoneId()
    {
        var id = TimeZoneInfo.Local.Id;
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana)) return iana;
        return id.Contains('/') ? id : "Asia/Seoul";
    }

    /// <summary>이 PC 시간대에 서머타임이 없으면(한국 등) TZID로 쓰고, 있으면 UTC로 씀</summary>
    public static bool LocalZoneIsFixed => !TimeZoneInfo.Local.SupportsDaylightSavingTime;

    /// <summary>날짜 줄 쓰기 (종일이면 VALUE=DATE, 아니면 이 PC 시간대로)</summary>
    public static IcsProperty DateProp(string name, DateTime local, bool allDay)
    {
        var p = new IcsProperty { Name = name };
        if (allDay)
        {
            p.Params.Add(new("VALUE", "DATE"));
            p.Value = local.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }
        else if (LocalZoneIsFixed)
        {
            p.Params.Add(new("TZID", LocalZoneId()));
            p.Value = local.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        }
        else
        {
            var u = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local);
            p.Value = u.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        }
        return p;
    }

    /// <summary>원래 날짜 줄과 같은 모양(종일/UTC/TZID)으로 다른 시각을 적음 — RECURRENCE-ID·EXDATE가 원본과 맞아야 해서</summary>
    public static IcsProperty SameForm(string name, IcsProperty like, DateTime local)
    {
        var p = new IcsProperty { Name = name };
        var tzid = like.Param("TZID");
        bool allDay = string.Equals(like.Param("VALUE"), "DATE", StringComparison.OrdinalIgnoreCase) || like.Value.Trim().Length == 8;
        if (allDay)
        {
            p.Params.Add(new("VALUE", "DATE"));
            p.Value = local.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }
        else if (like.Value.TrimEnd().EndsWith('Z'))
        {
            var u = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local);
            p.Value = u.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        }
        else if (tzid != null)
        {
            p.Params.Add(new("TZID", tzid));
            var t = local;
            if (FindZone(tzid) is TimeZoneInfo z && z.Id != TimeZoneInfo.Local.Id)
            {
                try
                {
                    var u = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local);
                    t = TimeZoneInfo.ConvertTimeFromUtc(u, z);
                }
                catch { }
            }
            p.Value = t.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        }
        else p.Value = local.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        return p;
    }

    /// <summary>서머타임 없는 시간대 정의 (TZID를 쓸 때 함께 넣음)</summary>
    public static IcsComponent FixedZone(string tzid, TimeSpan offset)
    {
        var z = new IcsComponent { Name = "VTIMEZONE" };
        z.Set("TZID", tzid);
        var st = new IcsComponent { Name = "STANDARD" };
        var off = (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString("hhmm", CultureInfo.InvariantCulture);
        st.Set("DTSTART", "19700101T000000");
        st.Set("TZOFFSETFROM", off);
        st.Set("TZOFFSETTO", off);
        st.Set("TZNAME", tzid == "Asia/Seoul" ? "KST" : "STD");
        z.Children.Add(st);
        return z;
    }

    /// <summary>기간(P1D, PT1H30M, -PT10M) → 분</summary>
    public static int? DurationMinutes(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().ToUpperInvariant();
        int sign = 1;
        if (s.StartsWith('-')) { sign = -1; s = s[1..]; }
        else if (s.StartsWith('+')) s = s[1..];
        if (!s.StartsWith('P')) return null;
        s = s[1..];
        double total = 0;
        bool time = false;
        var num = new StringBuilder();
        foreach (var ch in s)
        {
            if (ch == 'T') { time = true; continue; }
            if (char.IsDigit(ch)) { num.Append(ch); continue; }
            if (num.Length == 0) return null;
            var n = double.Parse(num.ToString(), CultureInfo.InvariantCulture);
            num.Clear();
            total += ch switch
            {
                'W' => n * 7 * 1440,
                'D' => n * 1440,
                'H' when time => n * 60,
                'M' when time => n,
                'S' when time => n / 60,
                _ => double.NaN,
            };
            if (double.IsNaN(total)) return null;
        }
        return (int)Math.Round(total) * sign;
    }

    public static string MinutesToTrigger(int minutesBefore)
    {
        if (minutesBefore <= 0) return "PT0S";
        if (minutesBefore % 1440 == 0) return $"-P{minutesBefore / 1440}D";
        int h = minutesBefore / 60, m = minutesBefore % 60;
        return "-PT" + (h > 0 ? h + "H" : "") + (m > 0 ? m + "M" : "");
    }

    // ───────────── 반복 ─────────────

    private static readonly string[] Dow = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    /// <summary>
    /// RRULE → 깃털 반복 규칙. 깃털이 나타낼 수 없는 규칙(시간별 반복, 여러 달 지정 등)이면 null — 그때는 첫 번째 일정만 보여 줌
    /// </summary>
    public static Recurrence? ParseRrule(string value, DateTime startLocal)
    {
        var start = DateOnly.FromDateTime(startLocal);
        var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in value.Trim().Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) return null;
            kv[part[..eq].Trim()] = part[(eq + 1)..].Trim();
        }
        if (!kv.TryGetValue("FREQ", out var freq)) return null;
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "FREQ", "INTERVAL", "COUNT", "UNTIL", "BYDAY", "BYMONTHDAY", "BYMONTH", "BYSETPOS", "WKST" };
        if (kv.Keys.Any(k => !known.Contains(k))) return null;
        var r = new Recurrence();
        if (kv.TryGetValue("INTERVAL", out var iv))
        {
            if (!int.TryParse(iv, out var n) || n < 1) return null;
            r.Interval = n;
        }
        if (kv.TryGetValue("COUNT", out var cnt))
        {
            if (!int.TryParse(cnt, out var c) || c < 1) return null;
            r.Count = c;
        }
        if (kv.TryGetValue("UNTIL", out var until))
        {
            if (ReadDate(until, null, null) is not (DateTime u, _)) return null;
            r.Until = DateOnly.FromDateTime(u);
        }
        var byDay = kv.TryGetValue("BYDAY", out var bd) ? bd.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().ToUpperInvariant()).ToList() : null;
        bool weekdaySet = byDay != null && byDay.Count == 5 && new[] { "MO", "TU", "WE", "TH", "FR" }.All(byDay.Contains);
        switch (freq.ToUpperInvariant())
        {
            case "DAILY":
                if (kv.ContainsKey("BYMONTHDAY") || kv.ContainsKey("BYMONTH") || kv.ContainsKey("BYSETPOS")) return null;
                if (byDay != null)
                {
                    if (!weekdaySet || r.Interval != 1) return null;
                    r.Kind = RepeatKind.Weekdays;
                }
                else r.Kind = RepeatKind.Daily;
                break;
            case "WEEKLY":
                if (kv.ContainsKey("BYMONTHDAY") || kv.ContainsKey("BYMONTH") || kv.ContainsKey("BYSETPOS")) return null;
                if (byDay == null) { r.Kind = RepeatKind.Weekly; r.Days = new() { start.DayOfWeek }; break; }
                var days = new List<DayOfWeek>();
                foreach (var d in byDay)
                {
                    int idx = Array.IndexOf(Dow, d);
                    if (idx < 0) return null; // 숫자가 붙은 요일(2MO 등)은 매주 반복에 없음
                    days.Add((DayOfWeek)idx);
                }
                if (weekdaySet && r.Interval == 1) r.Kind = RepeatKind.Weekdays;
                else { r.Kind = RepeatKind.Weekly; r.Days = days; }
                break;
            case "MONTHLY":
                r.Kind = RepeatKind.Monthly;
                if (kv.ContainsKey("BYMONTH")) return null;
                if (kv.TryGetValue("BYMONTHDAY", out var bmd))
                {
                    if (byDay != null || bmd.Contains(',') || !int.TryParse(bmd, out var md) || md == 0 || md < -1 || md > 31) return null;
                    r.MonthDay = md == start.Day ? null : md;
                    if (md == -1) r.MonthDay = -1;
                }
                else if (byDay != null)
                {
                    if (byDay.Count != 1) return null;
                    var t = byDay[0];
                    int nth;
                    string dayName;
                    if (kv.TryGetValue("BYSETPOS", out var sp))
                    {
                        if (!int.TryParse(sp, out nth)) return null;
                        dayName = t;
                    }
                    else
                    {
                        int k = 0;
                        while (k < t.Length && (char.IsDigit(t[k]) || t[k] is '-' or '+')) k++;
                        if (k == 0 || !int.TryParse(t[..k], out nth)) return null;
                        dayName = t[k..];
                    }
                    int di = Array.IndexOf(Dow, dayName);
                    // 깃털은 '시작일 요일'의 N번째만 나타냄
                    if (di < 0 || (DayOfWeek)di != start.DayOfWeek || nth is 0 or < -1 or > 4) return null;
                    r.WeekOfMonth = nth;
                }
                else if (kv.ContainsKey("BYSETPOS")) return null;
                break;
            case "YEARLY":
                r.Kind = RepeatKind.Yearly;
                if (byDay != null || kv.ContainsKey("BYSETPOS")) return null;
                if (kv.TryGetValue("BYMONTH", out var bm) && (!int.TryParse(bm, out var mo) || mo != start.Month)) return null;
                if (kv.TryGetValue("BYMONTHDAY", out var bymd) && (!int.TryParse(bymd, out var dd) || dd != start.Day)) return null;
                break;
            default:
                return null;
        }
        return r;
    }

    /// <summary>EXDATE 줄들 → 이 PC 날짜 목록</summary>
    public static List<DateOnly> ReadExDates(IEnumerable<IcsProperty> props)
    {
        var list = new List<DateOnly>();
        foreach (var p in props)
            foreach (var v in p.Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (ReadDate(v, p.Param("VALUE"), p.Param("TZID")) is (DateTime d, _))
                    list.Add(DateOnly.FromDateTime(d));
        return list;
    }
}
