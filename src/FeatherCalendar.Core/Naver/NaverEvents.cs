using System.Globalization;
using FeatherCalendar.Core.Google;
using FeatherCalendar.Core.Store;
using FeatherCalendar.Core.Time;

namespace FeatherCalendar.Core.Naver;

/// <summary>네이버 캘린더 일정(iCalendar) ↔ 깃털이 다루는 일정 모양(GoogleEvent) 바꾸기</summary>
public static class NaverEvents
{
    /// <summary>네이버 계정은 'naver:아이디'로 구분 (구글 계정 주소와 섞이지 않게)</summary>
    public const string AccountPrefix = "naver:";
    public const string DefaultColor = "#03C75A";

    public static bool IsNaver(string? account) => account != null && account.StartsWith(AccountPrefix, StringComparison.Ordinal);
    public static string AccountOf(string user) => AccountPrefix + CalDavClient.NaverUser(user).ToLowerInvariant();
    public static string UserOf(string account) => IsNaver(account) ? account[AccountPrefix.Length..] : account;
    /// <summary>화면에 보일 이름 (아이디@naver.com)</summary>
    public static string Display(string account) => IsNaver(account) ? UserOf(account) + "@naver.com" : account;

    /// <summary>일정 파일 주소 → 일정 아이디 (파일 이름에서 .ics를 뗀 것)</summary>
    public static string IdOf(string href)
    {
        var name = href.TrimEnd('/');
        name = Uri.UnescapeDataString(name[(name.LastIndexOf('/') + 1)..]);
        return name.EndsWith(".ics", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    // ───────────── 읽기 ─────────────

    /// <summary>일정 파일 하나 → [from, to]에 걸치는 일정들 (반복이면 날마다 한 건씩 펼침)</summary>
    public static List<GoogleEvent> ToEvents(CalDavResource res, string account, GoogleCalendarInfo cal, DateOnly from, DateOnly to)
    {
        var list = new List<GoogleEvent>();
        var root = Ics.Parse(res.Ics);
        if (root == null) return list;
        var evs = root.Kids("VEVENT").ToList();
        var master = evs.FirstOrDefault(e => e.Get("RECURRENCE-ID") == null);
        if (master == null) return list;
        if (Ics.ReadDate(master.Get("DTSTART")) is not (DateTime start, bool allDay)) return list;
        var end = EndOf(master, start, allDay);
        var id = IdOf(res.Href);
        var rrule = master.Get("RRULE");
        var rec = rrule != null ? Ics.ParseRrule(rrule.Value, start) : null;

        GoogleEvent Make(IcsComponent src, string eventId, string? recurringId, DateOnly? original, DateTime s, DateTime e, bool ad) => new()
        {
            Account = account, CalendarId = cal.Id, EventId = eventId, RecurringEventId = recurringId,
            Summary = src.Text("SUMMARY") is { Length: > 0 } t ? t.Trim() : "(제목 없음)",
            Description = src.Text("DESCRIPTION"), Location = src.Text("LOCATION") is { Length: > 0 } l ? l : null,
            Start = s, End = e, AllDay = ad, Color = cal.Color, Reminders = Alarms(src), CanEdit = cal.CanWrite,
            Href = res.Href, ETag = res.ETag, OriginalDate = original,
        };
        bool Within(GoogleEvent e) => e.StartDate <= to && e.LastDate >= from;

        if (rrule == null || rec == null)
        {
            // 반복이 아니거나 깃털이 나타낼 수 없는 반복 — 첫 번째 일정만
            if (!Cancelled(master))
            {
                var one = Make(master, id, null, null, start, end, allDay);
                if (Within(one)) list.Add(one);
            }
            return list;
        }

        rec.Exceptions = Ics.ReadExDates(master.All("EXDATE"));
        var overrides = new Dictionary<DateOnly, IcsComponent>();
        foreach (var ov in evs.Where(e => e != master))
            if (Ics.ReadDate(ov.Get("RECURRENCE-ID")) is (DateTime od, _))
                overrides[DateOnly.FromDateTime(od)] = ov;
        var dur = end - start;
        int spanDays = Math.Max(0, (int)Math.Ceiling(dur.TotalDays));
        var startTime = TimeOnly.FromDateTime(start);
        foreach (var d in rec.Occurrences(DateOnly.FromDateTime(start), from.AddDays(-spanDays), to))
        {
            var s = d.ToDateTime(startTime);
            var e = s + dur;
            bool ad = allDay;
            var src = master;
            if (overrides.TryGetValue(d, out var ov))
            {
                if (Cancelled(ov)) continue;
                if (Ics.ReadDate(ov.Get("DTSTART")) is (DateTime os, bool oad)) { s = os; ad = oad; e = EndOf(ov, os, oad); }
                src = ov;
            }
            var ev = Make(src, $"{id}_{d.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}", id, d, s, e, ad);
            if (Within(ev)) list.Add(ev);
        }
        return list;
    }

    private static bool Cancelled(IcsComponent ev) => string.Equals(ev.Get("STATUS")?.Value.Trim(), "CANCELLED", StringComparison.OrdinalIgnoreCase);

    private static DateTime EndOf(IcsComponent ev, DateTime start, bool allDay)
    {
        if (Ics.ReadDate(ev.Get("DTEND")) is (DateTime e, _) && e >= start) return e == start && allDay ? start.AddDays(1) : e;
        if (Ics.DurationMinutes(ev.Get("DURATION")?.Value) is int m && m >= 0) return start.AddMinutes(m);
        return allDay ? start.AddDays(1) : start;
    }

    private static List<int> Alarms(IcsComponent ev)
    {
        var list = new List<int>();
        foreach (var a in ev.Kids("VALARM"))
        {
            var trig = a.Get("TRIGGER");
            if (trig == null || string.Equals(trig.Param("RELATED"), "END", StringComparison.OrdinalIgnoreCase)) continue;
            if (Ics.DurationMinutes(trig.Value) is int m && m <= 0 && !list.Contains(-m)) list.Add(-m);
        }
        list.Sort();
        return list;
    }

    // ───────────── 쓰기 ─────────────

    private static IcsComponent NewCalendar()
    {
        var root = new IcsComponent { Name = "VCALENDAR" };
        root.Set("VERSION", "2.0");
        root.Set("PRODID", "-//Featherx//FeatherCalendar//KO");
        root.Set("CALSCALE", "GREGORIAN");
        return root;
    }

    private static string UtcNow() => DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    /// <summary>새 일정 파일 글</summary>
    public static string BuildNew(GoogleEventDraft d, string uid)
    {
        var root = NewCalendar();
        var ev = new IcsComponent { Name = "VEVENT" };
        ev.Set("UID", uid);
        var now = UtcNow();
        ev.Set("DTSTAMP", now);
        ev.Set("CREATED", now);
        ev.Set("LAST-MODIFIED", now);
        ev.Set("SEQUENCE", "0");
        root.Children.Add(ev);
        Apply(root, ev, d);
        SetRecurrence(ev, d);
        return Ics.Serialize(root);
    }

    /// <summary>
    /// 기존 일정 파일 고치기. occurrence가 있으면 반복 중 그날만(따로 떼어 낸 일정으로) 고침.
    /// 깃털이 모르는 줄(네이버 스티커·색 등)은 그대로 둠
    /// </summary>
    public static string ApplyPatch(string ics, DateOnly? occurrence, GoogleEventDraft d, bool includeRecurrence)
    {
        var root = Ics.Parse(ics) ?? throw new InvalidOperationException("네이버 일정 내용을 읽지 못했어요");
        var master = root.Kids("VEVENT").FirstOrDefault(e => e.Get("RECURRENCE-ID") == null)
                     ?? throw new InvalidOperationException("네이버 일정 내용을 읽지 못했어요");
        if (occurrence is DateOnly occ && master.Get("RRULE") != null)
        {
            var ov = FindOverride(root, master, occ) ?? AddOverride(root, master, occ);
            Apply(root, ov, d);
            Touch(ov);
            return Ics.Serialize(root);
        }
        Apply(root, master, d);
        if (includeRecurrence)
        {
            SetRecurrence(master, d);
            // 반복 규칙이 바뀌면 따로 떼어 둔 날들은 맞지 않으므로 정리
            root.Children.RemoveAll(c => c.Name == "VEVENT" && c != master);
        }
        Touch(master);
        return Ics.Serialize(root);
    }

    /// <summary>반복 중 그날만 빼기 (EXDATE 추가 + 따로 떼어 둔 그날 일정 지움)</summary>
    public static string ApplyDeleteInstance(string ics, DateOnly occurrence)
    {
        var root = Ics.Parse(ics) ?? throw new InvalidOperationException("네이버 일정 내용을 읽지 못했어요");
        var master = root.Kids("VEVENT").FirstOrDefault(e => e.Get("RECURRENCE-ID") == null)
                     ?? throw new InvalidOperationException("네이버 일정 내용을 읽지 못했어요");
        var ov = FindOverride(root, master, occurrence);
        if (ov != null) root.Children.Remove(ov);
        if (master.Get("DTSTART") is IcsProperty ds && Ics.ReadDate(ds) is (DateTime ms, _))
        {
            var ex = Ics.SameForm("EXDATE", ds, occurrence.ToDateTime(TimeOnly.FromDateTime(ms)));
            master.Props.Add(ex);
        }
        Touch(master);
        return Ics.Serialize(root);
    }

    private static IcsComponent? FindOverride(IcsComponent root, IcsComponent master, DateOnly occ) =>
        root.Kids("VEVENT").FirstOrDefault(e => e != master && Ics.ReadDate(e.Get("RECURRENCE-ID")) is (DateTime od, _) && DateOnly.FromDateTime(od) == occ);

    private static IcsComponent AddOverride(IcsComponent root, IcsComponent master, DateOnly occ)
    {
        var ov = master.Clone();
        foreach (var n in new[] { "RRULE", "RDATE", "EXDATE", "EXRULE" }) ov.Remove(n);
        var ds = master.Get("DTSTART")!;
        var ms = Ics.ReadDate(ds)!.Value.Local;
        var rid = Ics.SameForm("RECURRENCE-ID", ds, occ.ToDateTime(TimeOnly.FromDateTime(ms)));
        ov.Props.Insert(Math.Min(1, ov.Props.Count), rid);
        root.Children.Insert(root.Children.IndexOf(master) + 1, ov);
        return ov;
    }

    private static void Touch(IcsComponent ev)
    {
        var now = UtcNow();
        ev.Set("DTSTAMP", now);
        ev.Set("LAST-MODIFIED", now);
        int seq = int.TryParse(ev.Get("SEQUENCE")?.Value, out var n) ? n : 0;
        ev.Set("SEQUENCE", (seq + 1).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>제목·시각·장소·설명·알림을 일정에 적음</summary>
    private static void Apply(IcsComponent root, IcsComponent ev, GoogleEventDraft d)
    {
        ev.SetText("SUMMARY", string.IsNullOrWhiteSpace(d.Summary) ? "(제목 없음)" : d.Summary.Trim());
        var end = d.End > d.Start ? d.End : d.AllDay ? d.Start.Date.AddDays(1) : d.Start;
        var ds = Ics.DateProp("DTSTART", d.Start, d.AllDay);
        var de = Ics.DateProp("DTEND", end, d.AllDay);
        Replace(ev, ds);
        Replace(ev, de);
        ev.Remove("DURATION");
        EnsureZone(root, ds);
        ev.SetText("LOCATION", d.Location);
        if (d.Description != null) ev.SetText("DESCRIPTION", d.Description);
        if (d.Reminders != null)
        {
            ev.Children.RemoveAll(c => c.Name == "VALARM");
            foreach (var m in d.Reminders.Where(m => m >= 0).Distinct().OrderBy(m => m))
            {
                var a = new IcsComponent { Name = "VALARM" };
                a.Set("ACTION", "DISPLAY");
                a.SetText("DESCRIPTION", d.Summary);
                a.Set("TRIGGER", Ics.MinutesToTrigger(m));
                ev.Children.Add(a);
            }
        }
    }

    private static void Replace(IcsComponent ev, IcsProperty p)
    {
        int i = ev.Props.FindIndex(x => x.Name == p.Name);
        ev.Remove(p.Name);
        if (i >= 0 && i <= ev.Props.Count) ev.Props.Insert(i, p); else ev.Props.Add(p);
    }

    private static void SetRecurrence(IcsComponent ev, GoogleEventDraft d)
    {
        ev.Remove("RRULE");
        ev.Remove("EXDATE");
        var rule = GoogleRrule.From(d.Recurrence, DateOnly.FromDateTime(d.Start), d.AllDay);
        if (rule == null) return;
        ev.Set("RRULE", rule.StartsWith("RRULE:", StringComparison.Ordinal) ? rule[6..] : rule);
        if (d.Recurrence?.Exceptions is { Count: > 0 } ex && ev.Get("DTSTART") is IcsProperty ds)
        {
            var t = TimeOnly.FromDateTime(d.Start);
            foreach (var day in ex.Distinct().OrderBy(x => x))
                ev.Props.Add(Ics.SameForm("EXDATE", ds, day.ToDateTime(t)));
        }
    }

    private static void EnsureZone(IcsComponent root, IcsProperty p)
    {
        var tz = p.Param("TZID");
        if (tz == null) return;
        if (root.Kids("VTIMEZONE").Any(z => string.Equals(z.Get("TZID")?.Value, tz, StringComparison.OrdinalIgnoreCase))) return;
        var zone = Ics.FixedZone(tz, TimeZoneInfo.Local.BaseUtcOffset);
        int first = root.Children.FindIndex(c => c.Name == "VEVENT");
        root.Children.Insert(first < 0 ? 0 : first, zone);
    }

    /// <summary>이 PC에서 새로 만드는 일정 아이디 (파일 이름으로도 씀)</summary>
    public static string NewUid() => "featherx-" + Guid.NewGuid().ToString("N");
}
