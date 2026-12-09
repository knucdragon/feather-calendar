using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using FeatherCalendar.Core.Store;
using FeatherCalendar.Core.Time;

namespace FeatherCalendar.Core.Google;

/// <summary>구글 일정 (캐시에 보관하는 모양)</summary>
public sealed class GoogleEvent
{
    public string Account { get; set; } = "";
    public string CalendarId { get; set; } = "";
    public string EventId { get; set; } = "";
    public string? RecurringEventId { get; set; }
    public string Summary { get; set; } = "";
    public string? Description { get; set; }
    public string? Location { get; set; }
    public DateTime Start { get; set; }
    /// <summary>끝 (종일 일정은 다음 날 0시 — 끝 날짜 미포함)</summary>
    public DateTime End { get; set; }
    public bool AllDay { get; set; }
    public string Color { get; set; } = "#4285F4";
    public string? ColorId { get; set; }
    public string? HtmlLink { get; set; }
    public List<int> Reminders { get; set; } = new();
    public bool CanEdit { get; set; }
    /// <summary>아직 구글에 올리지 못한 일정</summary>
    public bool Pending { get; set; }
    /// <summary>네이버(CalDAV) 일정 파일 주소·표시 — 고치거나 지울 때 씀</summary>
    public string? Href { get; set; }
    public string? ETag { get; set; }
    /// <summary>네이버 반복 일정에서 펼친 한 건의 원래 날짜</summary>
    public DateOnly? OriginalDate { get; set; }

    public string Key => $"{Account}|{CalendarId}|{EventId}";
    public string CalendarKey => $"{Account}|{CalendarId}";
    public DateOnly StartDate => DateOnly.FromDateTime(Start);
    /// <summary>마지막 날 (포함)</summary>
    public DateOnly LastDate => AllDay || End.TimeOfDay == TimeSpan.Zero && End > Start
        ? DateOnly.FromDateTime(End.AddTicks(-1))
        : DateOnly.FromDateTime(End < Start ? Start : End);
}

/// <summary>구글 일정 쓰기 내용</summary>
public sealed class GoogleEventDraft
{
    public string Summary { get; set; } = "";
    public string? Description { get; set; }
    public string? Location { get; set; }
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public bool AllDay { get; set; }
    public Recurrence? Recurrence { get; set; }
    /// <summary>null이면 달력 기본 알림</summary>
    public List<int>? Reminders { get; set; }
    public string? ColorId { get; set; }

    public JsonObject ToJson(bool includeRecurrence)
    {
        var o = new JsonObject
        {
            ["summary"] = Summary,
            ["description"] = Description ?? "",
            ["location"] = Location ?? "",
        };
        if (AllDay)
        {
            var endDate = End.Date > Start.Date ? End.Date : Start.Date.AddDays(1);
            o["start"] = new JsonObject { ["date"] = Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            o["end"] = new JsonObject { ["date"] = endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        }
        else
        {
            var tz = IanaZone();
            var end = End > Start ? End : Start.AddHours(1);
            o["start"] = new JsonObject { ["dateTime"] = Offset(Start), ["timeZone"] = tz };
            o["end"] = new JsonObject { ["dateTime"] = Offset(end), ["timeZone"] = tz };
        }
        if (includeRecurrence)
        {
            var rule = GoogleRrule.From(Recurrence, DateOnly.FromDateTime(Start), AllDay);
            var lines = new JsonArray();
            if (rule != null)
            {
                lines.Add(rule);
                // 반복에서 뺀 날 (깃털에만 있던 반복 일정을 구글로 옮길 때 빠진 날이 되살아나지 않게)
                if (GoogleRrule.ExDate(Recurrence, Start, AllDay) is string ex) lines.Add(ex);
            }
            o["recurrence"] = lines;
        }
        o["reminders"] = Reminders == null
            ? new JsonObject { ["useDefault"] = true }
            : new JsonObject
            {
                ["useDefault"] = false,
                ["overrides"] = new JsonArray(Reminders.Take(5).Select(m => (JsonNode)new JsonObject { ["method"] = "popup", ["minutes"] = m }).ToArray()),
            };
        if (ColorId != null) o["colorId"] = ColorId;
        return o;
    }

    private static string Offset(DateTime local)
    {
        var dto = new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local.GetUtcOffset(local));
        return dto.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    }

    public static string IanaZone()
    {
        var id = TimeZoneInfo.Local.Id;
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana)) return iana;
        return id.Contains('/') ? id : "Asia/Seoul";
    }
}

/// <summary>알림 시각을 구글 방식으로</summary>
public static class GoogleReminders
{
    /// <summary>
    /// 깃털 일정의 알림 → 구글 알림 (몇 분 전).
    /// 종일 일정: 깃털은 '며칠 전 오전 9시', 구글은 '그날 0시 기준 몇 분 전' → 하루 전 오전 9시 = 900분 전.
    /// 그날 오전 9시(0일 전)는 구글로 나타낼 수 없어 그날 0시(0분 전)로 둠. 구글은 알림을 5개까지만 받음
    /// </summary>
    public static List<int> FromLocal(IEnumerable<int>? minutes, bool allDay)
    {
        var list = new List<int>();
        foreach (var m in minutes ?? Enumerable.Empty<int>())
        {
            if (m < 0) continue;
            int g = allDay ? (m / 1440 == 0 ? 0 : m / 1440 * 1440 - 540) : m;
            g = Math.Clamp(g, 0, 40320); // 구글은 4주 전까지
            if (!list.Contains(g)) list.Add(g);
        }
        return list.OrderBy(x => x).Take(5).ToList();
    }
}

/// <summary>깃털 반복 규칙 → 구글 RRULE (음력 반복은 구글이 지원하지 않음)</summary>
public static class GoogleRrule
{
    private static readonly string[] Dow = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    public static bool Supported(Recurrence? r) => r == null || r.Kind != RepeatKind.LunarYearly;

    /// <summary>반복에서 뺀 날들 → EXDATE 줄 (없으면 null). 시간 일정은 이 PC 시간대 이름(TZID)과 시작 시각으로 적음</summary>
    public static string? ExDate(Recurrence? r, DateTime start, bool allDay)
    {
        if (r?.Exceptions is not { Count: > 0 } ex) return null;
        var days = ex.Distinct().OrderBy(d => d).ToList();
        if (allDay) return "EXDATE;VALUE=DATE:" + string.Join(",", days.Select(d => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture)));
        var t = TimeOnly.FromDateTime(start);
        return $"EXDATE;TZID={GoogleEventDraft.IanaZone()}:" + string.Join(",", days.Select(d => d.ToDateTime(t).ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)));
    }

    /// <param name="allDay">종일 일정이면 끝나는 날을 날짜로, 시간 일정이면 그날 밤 23:59:59(이 PC 시간)를 UTC로 바꿔 적음</param>
    public static string? From(Recurrence? r, DateOnly start, bool allDay = false)
    {
        if (r == null || r.Kind == RepeatKind.None || r.Kind == RepeatKind.LunarYearly) return null;
        var sb = new StringBuilder("RRULE:");
        switch (r.Kind)
        {
            case RepeatKind.Daily: sb.Append("FREQ=DAILY"); break;
            case RepeatKind.Weekdays: sb.Append("FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR"); break;
            case RepeatKind.Weekly:
                sb.Append("FREQ=WEEKLY;BYDAY=").Append(string.Join(",",
                    (r.Days is { Count: > 0 } ? r.Days : new List<DayOfWeek> { start.DayOfWeek }).Select(d => Dow[(int)d])));
                break;
            case RepeatKind.Monthly:
                sb.Append("FREQ=MONTHLY");
                if (r.WeekOfMonth is int w && w != 0) sb.Append(";BYDAY=").Append(w).Append(Dow[(int)start.DayOfWeek]);
                else if (r.MonthDay is int md && md != 0) sb.Append(";BYMONTHDAY=").Append(md);
                break;
            case RepeatKind.Yearly: sb.Append("FREQ=YEARLY"); break;
        }
        if (r.Interval > 1 && r.Kind != RepeatKind.Weekdays) sb.Append(";INTERVAL=").Append(r.Interval);
        if (r.Until is DateOnly u)
        {
            // 'T235959Z'로 쓰면 한국 시간으로 다음 날 오전 9시 전 일정까지 들어가 버림 → 이 PC 시간의 그날 끝을 UTC로
            sb.Append(";UNTIL=");
            if (allDay) sb.Append(u.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
            else
            {
                var localEnd = DateTime.SpecifyKind(u.ToDateTime(new TimeOnly(23, 59, 59)), DateTimeKind.Unspecified);
                var utc = TimeZoneInfo.ConvertTimeToUtc(localEnd, TimeZoneInfo.Local);
                sb.Append(utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture));
            }
        }
        else if (r.Count is int c) sb.Append(";COUNT=").Append(c);
        return sb.ToString();
    }
}

/// <summary>구글 캘린더 API (REST)</summary>
public sealed class GoogleCalendarApi
{
    private readonly HttpClient _http;
    private const string Base = "https://www.googleapis.com/calendar/v3";

    public GoogleCalendarApi(HttpClient http) { _http = http; }

    private async Task<JsonNode?> Send(HttpMethod m, string url, string token, JsonNode? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(m, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var res = await _http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized) throw new GoogleAuthException("구글 로그인이 풀렸어요", false);
        if (res.StatusCode == HttpStatusCode.Gone || res.StatusCode == HttpStatusCode.NotFound)
        {
            if (m == HttpMethod.Delete) return null;
            throw new GoogleApiException("구글에 없는 일정이에요", res.StatusCode);
        }
        if (!res.IsSuccessStatusCode)
        {
            string? msg = null, reason = null;
            try
            {
                var err = JsonNode.Parse(text)?["error"];
                msg = (string?)err?["message"];
                reason = (string?)err?["errors"]?[0]?["reason"];
            }
            catch { }
            throw new GoogleApiException($"구글 캘린더 오류 ({(int)res.StatusCode}) {msg}", res.StatusCode, reason);
        }
        return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
    }

    public async Task<List<GoogleCalendarInfo>> ListCalendarsAsync(string token, CancellationToken ct)
    {
        var list = new List<GoogleCalendarInfo>();
        string? page = null;
        do
        {
            var url = $"{Base}/users/me/calendarList?maxResults=250" + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            var j = await Send(HttpMethod.Get, url, token, null, ct);
            foreach (var it in j?["items"] as JsonArray ?? new JsonArray())
            {
                if (it == null) continue;
                var info = new GoogleCalendarInfo
                {
                    Id = (string?)it["id"] ?? "",
                    Name = (string?)it["summaryOverride"] ?? (string?)it["summary"] ?? "",
                    Color = (string?)it["backgroundColor"] ?? "#4285F4",
                    Primary = (bool?)it["primary"] ?? false,
                    AccessRole = (string?)it["accessRole"] ?? "reader",
                    DefaultReminders = (it["defaultReminders"] as JsonArray ?? new JsonArray())
                        .Select(r => (int?)r?["minutes"]).Where(x => x != null).Select(x => x!.Value).ToList(),
                };
                info.Visible = !info.IsHolidayCalendar;
                list.Add(info);
            }
            page = (string?)j?["nextPageToken"];
        } while (page != null);
        return list.OrderByDescending(c => c.Primary).ThenBy(c => c.Name, StringComparer.CurrentCulture).ToList();
    }

    public async Task<Dictionary<string, string>> EventColorsAsync(string token, CancellationToken ct)
    {
        var d = new Dictionary<string, string>();
        var j = await Send(HttpMethod.Get, $"{Base}/colors", token, null, ct);
        if (j?["event"] is JsonObject ev)
            foreach (var kv in ev)
                if ((string?)kv.Value?["background"] is string bg) d[kv.Key] = bg;
        return d;
    }

    public async Task<List<GoogleEvent>> ListEventsAsync(string token, string account, GoogleCalendarInfo cal,
        IReadOnlyDictionary<string, string> colors, DateTime fromLocal, DateTime toLocal, CancellationToken ct)
    {
        var list = new List<GoogleEvent>();
        string? page = null;
        fromLocal = DateTime.SpecifyKind(fromLocal, DateTimeKind.Unspecified);
        toLocal = DateTime.SpecifyKind(toLocal, DateTimeKind.Unspecified);
        var tmin = Uri.EscapeDataString(new DateTimeOffset(fromLocal, TimeZoneInfo.Local.GetUtcOffset(fromLocal)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
        var tmax = Uri.EscapeDataString(new DateTimeOffset(toLocal, TimeZoneInfo.Local.GetUtcOffset(toLocal)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
        do
        {
            var url = $"{Base}/calendars/{Uri.EscapeDataString(cal.Id)}/events?singleEvents=true&orderBy=startTime&maxResults=2500"
                      + $"&timeMin={tmin}&timeMax={tmax}" + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            var j = await Send(HttpMethod.Get, url, token, null, ct);
            foreach (var it in j?["items"] as JsonArray ?? new JsonArray())
            {
                var ev = Parse(it, account, cal, colors);
                if (ev != null) list.Add(ev);
            }
            page = (string?)j?["nextPageToken"];
        } while (page != null);
        return list;
    }

    /// <summary>
    /// 그 뒤로 바뀐 일정만 (구글 쪽에서 새로 넣고·고치고·지운 것). 지운 것은 Event가 null.
    /// 몇십 초마다 불러 구글 캘린더와 거의 실시간으로 맞춤 — 바뀐 게 없으면 빈 목록이라 가벼움
    /// </summary>
    public async Task<List<(string EventId, GoogleEvent? Event)>> ListChangesAsync(string token, string account, GoogleCalendarInfo cal,
        IReadOnlyDictionary<string, string> colors, DateTime fromLocal, DateTime toLocal, DateTime updatedSinceUtc, CancellationToken ct)
    {
        var list = new List<(string, GoogleEvent?)>();
        string? page = null;
        fromLocal = DateTime.SpecifyKind(fromLocal, DateTimeKind.Unspecified);
        toLocal = DateTime.SpecifyKind(toLocal, DateTimeKind.Unspecified);
        var tmin = Uri.EscapeDataString(new DateTimeOffset(fromLocal, TimeZoneInfo.Local.GetUtcOffset(fromLocal)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
        var tmax = Uri.EscapeDataString(new DateTimeOffset(toLocal, TimeZoneInfo.Local.GetUtcOffset(toLocal)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
        var since = Uri.EscapeDataString(DateTime.SpecifyKind(updatedSinceUtc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        do
        {
            var url = $"{Base}/calendars/{Uri.EscapeDataString(cal.Id)}/events?singleEvents=true&showDeleted=true&maxResults=2500"
                      + $"&timeMin={tmin}&timeMax={tmax}&updatedMin={since}" + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            var j = await Send(HttpMethod.Get, url, token, null, ct);
            foreach (var it in j?["items"] as JsonArray ?? new JsonArray())
            {
                var id = (string?)it?["id"];
                if (string.IsNullOrEmpty(id)) continue;
                list.Add((id, Parse(it, account, cal, colors))); // 지운 일정(cancelled)은 Parse가 null
            }
            page = (string?)j?["nextPageToken"];
        } while (page != null);
        return list;
    }

    public static GoogleEvent? Parse(JsonNode? it, string account, GoogleCalendarInfo cal, IReadOnlyDictionary<string, string> colors)
    {
        if (it == null || (string?)it["status"] == "cancelled") return null;
        var ev = new GoogleEvent
        {
            Account = account,
            CalendarId = cal.Id,
            EventId = (string?)it["id"] ?? "",
            RecurringEventId = (string?)it["recurringEventId"],
            Summary = (string?)it["summary"] ?? "(제목 없음)",
            Description = (string?)it["description"],
            Location = (string?)it["location"],
            HtmlLink = (string?)it["htmlLink"],
            ColorId = (string?)it["colorId"],
            CanEdit = cal.CanWrite && ((bool?)it["locked"] ?? false) == false,
        };
        ev.Color = ev.ColorId != null && colors.TryGetValue(ev.ColorId, out var c) ? c : cal.Color;
        var s = it["start"]; var e = it["end"];
        if ((string?)s?["date"] is string sd)
        {
            ev.AllDay = true;
            ev.Start = DateTime.ParseExact(sd, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            ev.End = (string?)e?["date"] is string ed ? DateTime.ParseExact(ed, "yyyy-MM-dd", CultureInfo.InvariantCulture) : ev.Start.AddDays(1);
        }
        else
        {
            ev.Start = ToLocal((string?)s?["dateTime"]);
            ev.End = ToLocal((string?)e?["dateTime"]);
            if (ev.End < ev.Start) ev.End = ev.Start;
        }
        var rem = it["reminders"];
        if ((bool?)rem?["useDefault"] ?? true) ev.Reminders = cal.DefaultReminders.ToList();
        else ev.Reminders = (rem?["overrides"] as JsonArray ?? new JsonArray())
            .Select(r => (int?)r?["minutes"]).Where(x => x != null).Select(x => x!.Value).ToList();
        return ev;
    }

    private static DateTime ToLocal(string? s)
    {
        if (string.IsNullOrEmpty(s)) return DateTime.MinValue;
        var dto = DateTimeOffset.Parse(s, CultureInfo.InvariantCulture);
        return DateTime.SpecifyKind(dto.ToLocalTime().DateTime, DateTimeKind.Unspecified);
    }

    public async Task<GoogleEvent?> InsertAsync(string token, string account, GoogleCalendarInfo cal, GoogleEventDraft d,
        IReadOnlyDictionary<string, string> colors, CancellationToken ct)
    {
        var j = await Send(HttpMethod.Post, $"{Base}/calendars/{Uri.EscapeDataString(cal.Id)}/events", token, d.ToJson(true), ct);
        return Parse(j, account, cal, colors);
    }

    public async Task<GoogleEvent?> PatchAsync(string token, string account, GoogleCalendarInfo cal, string eventId, GoogleEventDraft d,
        bool includeRecurrence, IReadOnlyDictionary<string, string> colors, CancellationToken ct)
    {
        var j = await Send(HttpMethod.Patch, $"{Base}/calendars/{Uri.EscapeDataString(cal.Id)}/events/{Uri.EscapeDataString(eventId)}",
            token, d.ToJson(includeRecurrence), ct);
        return Parse(j, account, cal, colors);
    }

    public async Task DeleteAsync(string token, string calendarId, string eventId, CancellationToken ct)
    {
        await Send(HttpMethod.Delete, $"{Base}/calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(eventId)}", token, null, ct);
    }
}

public sealed class GoogleApiException : Exception
{
    public GoogleApiException(string message, HttpStatusCode status, string? reason = null) : base(message) { Status = status; Reason = reason; }
    public HttpStatusCode Status { get; }
    /// <summary>구글이 알려 준 까닭 (rateLimitExceeded 등)</summary>
    public string? Reason { get; }

    /// <summary>잠시 뒤 다시 하면 되는 오류 (사용량 제한 등)</summary>
    public bool Retryable => (int)Status == 429 || (int)Status >= 500
        || (int)Status == 403 && Reason is "rateLimitExceeded" or "userRateLimitExceeded" or "quotaExceeded" or "dailyLimitExceeded";
}
