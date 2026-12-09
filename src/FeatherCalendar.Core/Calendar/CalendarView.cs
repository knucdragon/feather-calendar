using FeatherCalendar.Core.Google;
using FeatherCalendar.Core.Model;
using FeatherCalendar.Core.Store;
using FeatherCalendar.Core.Time;
using FeatherCalendar.Core.Util;

namespace FeatherCalendar.Core.Calendar;

public enum EntrySource { Local, Google }

/// <summary>칸에 보이는 일정 한 건 (내 일정 한 번 펼친 것이거나 구글 일정)</summary>
public sealed class EventEntry
{
    public EntrySource Source { get; init; }
    public string Title { get; init; } = "";
    public DateTime Start { get; init; }
    public DateTime End { get; init; }
    public bool AllDay { get; init; }
    public string Color { get; init; } = "#3B82F6";
    public string? Location { get; init; }
    public bool IsDeadline { get; init; }
    public bool Recurring { get; init; }
    public string? Highlight { get; init; }
    public bool HasNote { get; init; }
    public bool Pending { get; init; }
    /// <summary>내 일정 아이디 또는 구글 키</summary>
    public string Ref { get; init; } = "";
    public DateOnly OccurrenceDate { get; init; }
    public List<int> Reminders { get; init; } = new();
    public bool Overlaps { get; set; }
    public string? CalendarName { get; init; }
    public bool Editable { get; init; } = true;
    /// <summary>네이버 캘린더 일정</summary>
    public bool Naver { get; init; }
    /// <summary>'구글+네이버'로 함께 넣어 묶인 일정 (달력에는 구글 쪽 하나만 보임)</summary>
    public bool Twin { get; init; }

    public bool IsTimed => !AllDay;
    public string TimeLabel => AllDay ? "종일" : Start.ToString("HH:mm");

    /// <summary>그날 칸에 보일 시각 — 며칠에 걸친 일정은 둘째 날부터 "~끝 시각" 또는 "종일"</summary>
    public string TimeOn(DateOnly day)
    {
        if (AllDay) return "종일";
        if (DateOnly.FromDateTime(Start) >= day) return Start.ToString("HH:mm");
        return DateOnly.FromDateTime(End) == day && End.TimeOfDay > TimeSpan.Zero ? "~" + End.ToString("HH:mm") : "종일";
    }
}

public sealed class TodoEntry
{
    public TodoItem Item { get; init; } = null!;
    public DateOnly ShownOn { get; init; }
    public bool Done { get; init; }
    /// <summary>못 끝내서 넘어온 날 수 (0이면 원래 날)</summary>
    public int CarriedDays { get; init; }
    public string Color { get; init; } = "#10B981";
}

public sealed class DayData
{
    public DateOnly Date { get; init; }
    public string? HolidayName { get; init; }
    public bool IsHoliday { get; init; }
    public bool IsWorkday { get; init; }
    public string LunarLabel { get; init; } = "";
    public string? Highlight { get; init; }
    public DayMemoItem? Memo { get; init; }
    public List<EventEntry> Events { get; } = new();
    public List<TodoEntry> Todos { get; } = new();
    public bool HasDeadline => Events.Any(e => e.IsDeadline) || Todos.Any(t => t.Item.IsDeadline && !t.Done);
}

public sealed class DeadlineEntry
{
    public string Title { get; init; } = "";
    public DateOnly Date { get; init; }
    public int DaysLeft { get; init; }
    public string Ref { get; init; } = "";
    public EntrySource Source { get; init; }
    public bool IsTodo { get; init; }
    public string Label => DaysLeft == 0 ? "D-day" : DaysLeft > 0 ? $"D-{DaysLeft}" : $"D+{-DaysLeft}";
}

public sealed class ReminderDue
{
    public string Key { get; init; } = "";
    public DateTime At { get; init; }
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public DateOnly Date { get; init; }
    public string Ref { get; init; } = "";
    public string Kind { get; init; } = "event";
}

/// <summary>저장소·구글 캐시·이 기기 보기 범위를 합쳐 날짜별 화면 자료를 만듦</summary>
public sealed class CalendarView
{
    private readonly DataStore _store;
    private readonly GoogleService? _google;
    private readonly DeviceSettings _settings;

    public CalendarView(DataStore store, GoogleService? google, DeviceSettings settings)
    {
        _store = store;
        _google = google;
        _settings = settings;
    }

    private Dictionary<string, CategoryItem> Categories() =>
        _store.Live<CategoryItem>().ToDictionary(c => c.Id, c => c);

    private bool Visible(SyncItem i) => _settings.IsCategoryVisible(i.CategoryId);

    private static string ColorFor(SyncItem i, Dictionary<string, CategoryItem> cats, string? own = null, string fallback = "#64748B") =>
        own ?? (i.CategoryId != null && cats.TryGetValue(i.CategoryId, out var c) ? c.Color : fallback);

    /// <summary>[from, to] 날짜별 자료</summary>
    public Dictionary<DateOnly, DayData> Build(DateOnly from, DateOnly to, DateOnly today)
    {
        var cats = Categories();
        var days = new Dictionary<DateOnly, DayData>();
        var memos = _store.Live<DayMemoItem>().Where(m => m.Date >= from && m.Date <= to).ToDictionary(m => m.Date, m => m);
        var highlights = _store.Live<HighlightItem>().Where(h => h.Date >= from && h.Date <= to).ToDictionary(h => h.Date, h => h.Color);
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var hn = KoreanHolidays.NameOf(d);
            days[d] = new DayData
            {
                Date = d,
                HolidayName = hn,
                IsHoliday = hn != null,
                IsWorkday = WorkCalendar.IsWorkday(d, _settings.WorkDays),
                LunarLabel = _settings.ShowLunar && Lunar.InRange(d) ? Lunar.ShortLabel(d) : "",
                Highlight = highlights.TryGetValue(d, out var h) ? h : null,
                Memo = memos.TryGetValue(d, out var m) && Visible(m) ? m : null,
            };
        }

        // 내 일정
        foreach (var ev in _store.Live<EventItem>().Where(Visible))
            foreach (var occ in Occurrences(ev, from, to))
                foreach (var d in Span(occ.Start, occ.End, occ.AllDay))
                    if (days.TryGetValue(d, out var day))
                        day.Events.Add(new EventEntry
                        {
                            Source = EntrySource.Local, Title = ev.Title, Start = occ.Start, End = occ.End, AllDay = ev.AllDay,
                            Color = ColorFor(ev, cats, ev.Color, "#3B82F6"), Location = ev.Location, IsDeadline = ev.IsDeadline,
                            Recurring = ev.Recurrence is { IsNone: false }, Ref = ev.Id, OccurrenceDate = DateOnly.FromDateTime(occ.Start),
                            Reminders = ev.Reminders, HasNote = !string.IsNullOrWhiteSpace(ev.Note), Highlight = ev.Highlight,
                            CalendarName = ev.CategoryId != null && cats.TryGetValue(ev.CategoryId, out var cc) ? cc.Name : "내 일정",
                        });

        // 구글 일정 (+ 형광펜·메모 덧붙임)
        if (_google != null)
        {
            var notes = new Dictionary<string, AnnotationItem>();
            foreach (var a in _store.Live<AnnotationItem>()) notes[a.GoogleKey] = a;
            var all = _google.EventsBetween(from, to);
            // '구글+네이버' 묶음: 구글 쪽이 있으면 네이버 쪽은 숨기고 구글 쪽에 표시 (반복이면 원본끼리 묶여 있어 같은 날 것으로 짝지음)
            static DateOnly Day(GoogleEvent e) =>
                e.OriginalDate ?? (e.RecurringEventId != null && e.EventId.Length >= e.RecurringEventId.Length + 9
                    && DateOnly.TryParseExact(e.EventId.Substring(e.RecurringEventId.Length + 1, 8), "yyyyMMdd", out var d) ? d : e.StartDate);
            string? TwinOf(GoogleEvent e) =>
                notes.TryGetValue(e.Key, out var a) && a.TwinKey != null ? a.TwinKey
                : e.RecurringEventId != null && notes.TryGetValue($"{e.CalendarKey}|{e.RecurringEventId}", out var m) && m.TwinKey != null ? m.TwinKey : null;
            var present = new HashSet<string>(all.Select(e => e.Key));
            var presentSeries = new HashSet<string>(all.Where(e => e.RecurringEventId != null).Select(e => $"{e.CalendarKey}|{e.RecurringEventId}|{Day(e)}"));
            bool TwinShown(GoogleEvent e, string twin) =>
                present.Contains(twin) || e.RecurringEventId != null && presentSeries.Contains($"{twin}|{Day(e)}");
            foreach (var g in all)
            {
                bool naver = FeatherCalendar.Core.Naver.NaverEvents.IsNaver(g.Account);
                var twin = TwinOf(g);
                if (naver && twin != null && !FeatherCalendar.Core.Naver.NaverEvents.IsNaver(twin) && TwinShown(g, twin)) continue;
                bool isTwin = twin != null && TwinShown(g, twin);
                notes.TryGetValue(g.Key, out var an);
                var calName = _google.CalendarOf(g.Account, g.CalendarId)?.Name;
                for (var d = g.StartDate < from ? from : g.StartDate; d <= g.LastDate && d <= to; d = d.AddDays(1))
                    if (days.TryGetValue(d, out var day))
                        day.Events.Add(new EventEntry
                        {
                            Source = EntrySource.Google, Title = g.Summary, Start = g.Start, End = g.End, AllDay = g.AllDay,
                            Color = g.Color, Location = g.Location, Ref = g.Key, OccurrenceDate = g.StartDate,
                            Recurring = g.RecurringEventId != null, Highlight = an?.Highlight, HasNote = !string.IsNullOrWhiteSpace(an?.Note),
                            IsDeadline = an?.IsDeadline ?? false, Pending = g.Pending, Reminders = g.Reminders, CalendarName = calName,
                            Editable = g.CanEdit, Naver = naver, Twin = isTwin,
                        });
            }
        }

        // 할 일 (이월·반복)
        foreach (var t in _store.Live<TodoItem>().Where(Visible))
        {
            var color = ColorFor(t, cats, null, "#10B981");
            if (t.Date == null)
            {
                // 날짜 없는 할 일은 오늘 칸에만
                if (!t.Done && days.TryGetValue(today, out var td))
                    td.Todos.Add(new TodoEntry { Item = t, ShownOn = today, Done = false, Color = color });
                continue;
            }
            if (t.IsRecurring)
            {
                foreach (var d in t.Recurrence!.Occurrences(t.Date.Value, from, to))
                    if (days.TryGetValue(d, out var day))
                        day.Todos.Add(new TodoEntry { Item = t, ShownOn = d, Done = t.DoneDates.Contains(d), Color = color });
                continue;
            }
            var date = t.Date.Value;
            if (!t.Done && t.CarryOver && date < today)
            {
                // 못 끝낸 할 일 → 오늘로 넘어와 보임 (원래 날에도 흐리게 남김)
                if (days.TryGetValue(today, out var td))
                    td.Todos.Add(new TodoEntry { Item = t, ShownOn = today, Done = false, CarriedDays = today.DayNumber - date.DayNumber, Color = color });
                if (days.TryGetValue(date, out var od))
                    od.Todos.Add(new TodoEntry { Item = t, ShownOn = date, Done = false, Color = color, CarriedDays = -1 });
                continue;
            }
            if (days.TryGetValue(date, out var dd))
                dd.Todos.Add(new TodoEntry { Item = t, ShownOn = date, Done = t.Done, Color = color });
        }

        foreach (var day in days.Values)
        {
            day.Events.Sort((a, b) =>
            {
                if (a.AllDay != b.AllDay) return a.AllDay ? -1 : 1;
                int c = a.Start.CompareTo(b.Start);
                return c != 0 ? c : string.Compare(a.Title, b.Title, StringComparison.CurrentCulture);
            });
            MarkOverlaps(day.Events);
            day.Todos.Sort((a, b) =>
            {
                if (a.Done != b.Done) return a.Done ? 1 : -1;
                if (a.Item.IsDeadline != b.Item.IsDeadline) return a.Item.IsDeadline ? -1 : 1;
                return a.Item.Order.CompareTo(b.Item.Order);
            });
        }
        return days;
    }

    /// <summary>시간이 겹치는 일정 표시 (종일 일정은 제외)</summary>
    public static void MarkOverlaps(List<EventEntry> events)
    {
        var timed = events.Where(e => e.IsTimed).OrderBy(e => e.Start).ToList();
        for (int i = 0; i < timed.Count; i++)
            for (int j = i + 1; j < timed.Count; j++)
            {
                if (timed[j].Start >= timed[i].End) break;
                if (timed[i].Ref == timed[j].Ref && timed[i].Start == timed[j].Start) continue;
                timed[i].Overlaps = timed[j].Overlaps = true;
            }
    }

    /// <summary>새 일정·고친 일정이 다른 일정과 겹치는지 (겹치는 일정 제목들)</summary>
    public List<string> FindOverlaps(DateTime start, DateTime end, string? exceptRef)
    {
        var from = DateOnly.FromDateTime(start);
        var to = DateOnly.FromDateTime(end > start ? end.AddTicks(-1) : start);
        var days = Build(from, to, DateOnly.FromDateTime(DateTime.Today));
        var hits = new List<string>();
        foreach (var e in days.Values.SelectMany(d => d.Events).Where(e => e.IsTimed && e.Ref != exceptRef))
            if (e.Start < end && start < e.End)
            {
                var label = $"{e.Start:HH:mm} {e.Title}";
                if (!hits.Contains(label)) hits.Add(label);
            }
        return hits;
    }

    public readonly record struct Occ(DateTime Start, DateTime End, bool AllDay);

    public static IEnumerable<Occ> Occurrences(EventItem ev, DateOnly from, DateOnly to)
    {
        var dur = ev.End > ev.Start ? ev.End - ev.Start : (ev.AllDay ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1));
        var startDate = DateOnly.FromDateTime(ev.Start);
        int spanDays = (int)Math.Ceiling(dur.TotalDays);
        var rec = ev.Recurrence ?? new Recurrence { Kind = RepeatKind.None };
        foreach (var d in rec.Occurrences(startDate, from.AddDays(-spanDays), to))
        {
            var s = d.ToDateTime(TimeOnly.FromDateTime(ev.Start));
            yield return new Occ(s, s + dur, ev.AllDay);
        }
    }

    private static IEnumerable<DateOnly> Span(DateTime start, DateTime end, bool allDay)
    {
        var first = DateOnly.FromDateTime(start);
        var last = allDay || (end.TimeOfDay == TimeSpan.Zero && end > start)
            ? DateOnly.FromDateTime(end > start ? end.AddTicks(-1) : start)
            : DateOnly.FromDateTime(end < start ? start : end);
        if (last < first) last = first;
        for (var d = first; d <= last; d = d.AddDays(1)) yield return d;
    }

    /// <summary>다가오는 마감 (지난 지 3일까지 포함)</summary>
    public List<DeadlineEntry> UpcomingDeadlines(DateOnly today, int days = 60)
    {
        var list = new List<DeadlineEntry>();
        var data = Build(today.AddDays(-3), today.AddDays(days), today);
        foreach (var day in data.Values)
        {
            foreach (var e in day.Events.Where(e => e.IsDeadline && e.OccurrenceDate == day.Date))
                list.Add(new DeadlineEntry { Title = e.Title, Date = day.Date, DaysLeft = day.Date.DayNumber - today.DayNumber, Ref = e.Ref, Source = e.Source });
        }
        var from = today.AddDays(-3);
        var to = today.AddDays(days);
        foreach (var t in _store.Live<TodoItem>().Where(Visible).Where(t => t.IsDeadline && t.Date != null))
        {
            IEnumerable<DateOnly> dates = t.IsRecurring
                ? t.Recurrence!.Occurrences(t.Date!.Value, from, to).Where(d => !t.DoneDates.Contains(d))
                : (!t.Done && t.Date!.Value >= from && t.Date.Value <= to ? new[] { t.Date.Value } : Array.Empty<DateOnly>());
            foreach (var d in dates)
                list.Add(new DeadlineEntry { Title = t.Title, Date = d, DaysLeft = d.DayNumber - today.DayNumber, Ref = t.Id, IsTodo = true });
        }
        return list
            .Where(x => x.DaysLeft >= -3)
            .GroupBy(x => (x.Ref, x.Date)).Select(g => g.First())
            .OrderBy(x => x.DaysLeft < 0 ? 1000 - x.DaysLeft : x.DaysLeft).ThenBy(x => x.Title)
            .ToList();
    }

    /// <summary>[fromExclusive, toInclusive] 사이에 울릴 알림</summary>
    public List<ReminderDue> DueReminders(DateTime fromExclusive, DateTime toInclusive)
    {
        var list = new List<ReminderDue>();
        var today = DateOnly.FromDateTime(toInclusive);
        var data = Build(today.AddDays(-1), today.AddDays(Math.Max(8, _settings.DeadlineSteps.DefaultIfEmpty(0).Max() + 1)), today);
        foreach (var day in data.Values)
        {
            foreach (var e in day.Events.Where(e => e.OccurrenceDate == day.Date))
            {
                if (e.Source == EntrySource.Google && !_settings.GoogleReminders) continue;
                foreach (var min in e.Reminders.Distinct())
                {
                    // 종일 일정: 구글은 '0시 기준 몇 분 전'(예: 900 = 전날 오전 9시), 내 일정은 '며칠 전 오전 9시'
                    var at = !e.AllDay ? e.Start.AddMinutes(-min)
                        : e.Source == EntrySource.Google && min > 0 ? e.Start.Date.AddMinutes(-min)
                        : e.Start.Date.AddDays(-(min / 1440)).AddHours(9);
                    if (at > fromExclusive && at <= toInclusive)
                    {
                        int before = day.Date.DayNumber - DateOnly.FromDateTime(at).DayNumber;
                        list.Add(new ReminderDue
                        {
                            Key = e.AllDay ? $"ev|{e.Ref}|{e.Start:yyyyMMdd}|d{at:yyyyMMddHHmm}" : $"ev|{e.Ref}|{e.Start:yyyyMMddHHmm}|{min}", At = at, Title = e.Title,
                            Body = e.AllDay
                                ? (before <= 0 ? "오늘 종일" : before == 1 ? "내일 종일" : $"{day.Date:M/d} 종일 ({before}일 뒤)")
                                : $"{e.Start:HH:mm} 시작" + (min > 0 ? $" ({MinLabel(min)} 전)" : "") + (e.Location != null ? $" · {e.Location}" : ""),
                            Date = day.Date, Ref = e.Ref, Kind = e.Source == EntrySource.Google ? "google" : "event",
                        });
                    }
                }
            }
            foreach (var t in day.Todos.Where(t => !t.Done && t.Item.Time != null && t.ShownOn == day.Date && t.CarriedDays == 0))
            {
                var at = day.Date.ToDateTime(t.Item.Time!.Value);
                if (at > fromExclusive && at <= toInclusive)
                    list.Add(new ReminderDue { Key = $"todo|{t.Item.Id}|{day.Date:yyyyMMdd}", At = at, Title = t.Item.Title, Body = "할 일 시간이에요", Date = day.Date, Ref = t.Item.Id, Kind = "todo" });
            }
        }
        // 마감 단계 알림 (D-7, D-3, D-1, D-day 오전 9시)
        foreach (var dl in UpcomingDeadlines(today.AddDays(-1), 40))
            foreach (var step in _settings.DeadlineSteps.Distinct())
            {
                var at = dl.Date.AddDays(-step).ToDateTime(new TimeOnly(Math.Clamp(_settings.DeadlineHour, 0, 23), 0));
                if (at > fromExclusive && at <= toInclusive)
                    list.Add(new ReminderDue
                    {
                        Key = $"dl|{dl.Ref}|{dl.Date:yyyyMMdd}|{step}", At = at, Title = $"{(step == 0 ? "D-day" : $"D-{step}")} {dl.Title}",
                        Body = step == 0 ? "오늘이 마감이에요" : $"마감까지 {step}일 남았어요 ({dl.Date:M/d})", Date = dl.Date, Ref = dl.Ref, Kind = "deadline",
                    });
            }
        return list.GroupBy(x => x.Key).Select(g => g.First()).OrderBy(x => x.At).ToList();
    }

    private static string MinLabel(int min) => min >= 1440 && min % 1440 == 0 ? $"{min / 1440}일" : min >= 60 && min % 60 == 0 ? $"{min / 60}시간" : $"{min}분";
}
