using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;
using FeatherCalendar.Core.Google;

namespace FeatherCalendar.Core.Naver;

public sealed record CalDavCalendar(string Href, string Name, string? Color, string? Ctag, bool CanWrite);
public sealed record CalDavResource(string Href, string? ETag, string? Ics);

/// <summary>
/// CalDAV(캘린더 표준 동기화) — 네이버 캘린더와 주고받음.
/// 네이버 ID와 '애플리케이션 비밀번호'로 로그인 (아이폰 기본 캘린더가 네이버 캘린더에 붙는 것과 같은 방식)
/// </summary>
public sealed class CalDavClient
{
    public const string NaverBase = "https://caldav.calendar.naver.com";
    private static readonly XNamespace D = "DAV:";
    private static readonly XNamespace C = "urn:ietf:params:xml:ns:caldav";
    private static readonly XNamespace CS = "http://calendarserver.org/ns/";
    private static readonly XNamespace AP = "http://apple.com/ns/ical/";

    private readonly HttpClient _http;
    private readonly Uri _base;
    private readonly string _auth;

    public CalDavClient(HttpClient http, string baseUrl, string user, string password)
    {
        _http = http;
        _base = new Uri(baseUrl.TrimEnd('/') + "/");
        _auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));
    }

    /// <summary>네이버 ID에서 '@naver.com'을 뗌 (로그인은 ID로)</summary>
    public static string NaverUser(string id)
    {
        id = id.Trim();
        int at = id.IndexOf('@');
        return at > 0 ? id[..at] : id;
    }

    private Uri Abs(string href) => Uri.TryCreate(href, UriKind.Absolute, out var a) ? a : new Uri(_base, href);

    private async Task<(HttpStatusCode Status, string Body, HttpResponseMessage Res)> SendAsync(HttpMethod method, string href, string? body,
        string? contentType, int? depth, IDictionary<string, string>? headers, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, Abs(href));
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", _auth);
        req.Headers.UserAgent.ParseAdd("FeatherCalendar/1.0");
        if (depth is int d) req.Headers.TryAddWithoutValidation("Depth", d.ToString(CultureInfo.InvariantCulture));
        if (headers != null) foreach (var kv in headers) req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
        if (body != null) req.Content = new StringContent(body, Encoding.UTF8, contentType ?? "application/xml");
        if (body != null && contentType != null && req.Content.Headers.ContentType != null)
            req.Content.Headers.ContentType.CharSet = "utf-8";
        var res = await _http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
            throw new GoogleAuthException("네이버 ID나 애플리케이션 비밀번호가 맞지 않아요. 설정에서 다시 연결해 주세요", true);
        return (res.StatusCode, text, res);
    }

    private static void Ensure(HttpStatusCode s, string body, string what)
    {
        int code = (int)s;
        if (code >= 200 && code < 300) return;
        var msg = code switch
        {
            403 => $"네이버가 {what}을(를) 허락하지 않았어요",
            404 or 410 => "네이버 캘린더에 없는 일정이에요",
            412 => "그사이 네이버에서 일정이 바뀌었어요",
            429 => "네이버 요청이 너무 많아요. 잠시 뒤 다시 해요",
            >= 500 => "네이버 캘린더가 잠시 응답하지 않아요",
            _ => $"네이버 캘린더 오류 ({code})",
        };
        throw new GoogleApiException(msg, s, code == 412 ? "conflict" : null);
    }

    private static XDocument? Xml(string body)
    {
        try { return XDocument.Parse(body); } catch { return null; }
    }

    // ───────────── 달력 찾기 ─────────────

    /// <summary>로그인 확인 + 달력 목록 (일정을 담는 달력만 — '내 할 일' 같은 할 일 목록은 뺌)</summary>
    public async Task<List<CalDavCalendar>> DiscoverAsync(CancellationToken ct)
    {
        var principal = await FindHrefAsync("principals/", "<d:current-user-principal/>", D + "current-user-principal", ct)
                        ?? await FindHrefAsync(".well-known/caldav", "<d:current-user-principal/>", D + "current-user-principal", ct)
                        ?? throw new GoogleApiException("네이버 캘린더 주소를 찾지 못했어요", HttpStatusCode.NotFound);
        var home = await FindHrefAsync(principal, "<c:calendar-home-set/>", C + "calendar-home-set", ct)
                   ?? throw new GoogleApiException("네이버 캘린더 목록 위치를 찾지 못했어요", HttpStatusCode.NotFound);
        const string body = """
            <?xml version="1.0" encoding="utf-8"?>
            <d:propfind xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav" xmlns:cs="http://calendarserver.org/ns/" xmlns:ap="http://apple.com/ns/ical/">
              <d:prop>
                <d:resourcetype/><d:displayname/><cs:getctag/><ap:calendar-color/>
                <c:supported-calendar-component-set/><d:current-user-privilege-set/>
              </d:prop>
            </d:propfind>
            """;
        var (st, text, _) = await SendAsync(new HttpMethod("PROPFIND"), home, body, "application/xml", 1, null, ct);
        Ensure(st, text, "달력 목록 보기");
        var list = new List<CalDavCalendar>();
        var doc = Xml(text);
        if (doc == null) return list;
        foreach (var r in doc.Descendants(D + "response"))
        {
            var href = r.Element(D + "href")?.Value;
            if (string.IsNullOrEmpty(href)) continue;
            var props = r.Descendants(D + "prop").Where(p => p.Parent?.Element(D + "status")?.Value.Contains(" 200") ?? true).ToList();
            XElement? Prop(XName n) => props.Select(p => p.Element(n)).FirstOrDefault(x => x != null);
            var rt = Prop(D + "resourcetype");
            if (rt?.Element(C + "calendar") == null) continue;
            var comps = Prop(C + "supported-calendar-component-set")?.Elements(C + "comp").Select(c => (string?)c.Attribute("name")).ToList();
            if (comps is { Count: > 0 } && !comps.Any(c => string.Equals(c, "VEVENT", StringComparison.OrdinalIgnoreCase))) continue;
            var name = Prop(D + "displayname")?.Value;
            var color = Prop(AP + "calendar-color")?.Value?.Trim();
            if (color is { Length: 9 } && color.StartsWith('#')) color = color[..7]; // #RRGGBBAA → #RRGGBB
            var privs = Prop(D + "current-user-privilege-set");
            bool canWrite = privs == null || privs.Descendants().Any(e => e.Name == D + "write" || e.Name == D + "write-content" || e.Name == D + "all");
            list.Add(new CalDavCalendar(href, string.IsNullOrWhiteSpace(name) ? "네이버 캘린더" : name.Trim(), color, Prop(CS + "getctag")?.Value, canWrite));
        }
        return list;
    }

    private async Task<string?> FindHrefAsync(string href, string prop, XName name, CancellationToken ct)
    {
        var body = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <d:propfind xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav"><d:prop>{prop}</d:prop></d:propfind>
            """;
        var (st, text, _) = await SendAsync(new HttpMethod("PROPFIND"), href, body, "application/xml", 0, null, ct);
        if ((int)st is 404 or 405) return null;
        Ensure(st, text, "로그인");
        return Xml(text)?.Descendants(name).Elements(D + "href").Select(e => e.Value.Trim()).FirstOrDefault(v => v.Length > 0);
    }

    /// <summary>달력 바뀜 표시 (일정이 하나라도 바뀌면 달라짐). 서버가 주지 않으면 null</summary>
    public async Task<string?> GetCtagAsync(string calHref, CancellationToken ct)
    {
        const string body = """
            <?xml version="1.0" encoding="utf-8"?>
            <d:propfind xmlns:d="DAV:" xmlns:cs="http://calendarserver.org/ns/"><d:prop><cs:getctag/></d:prop></d:propfind>
            """;
        var (st, text, _) = await SendAsync(new HttpMethod("PROPFIND"), calHref, body, "application/xml", 0, null, ct);
        Ensure(st, text, "달력 확인");
        return Xml(text)?.Descendants(CS + "getctag").Select(e => e.Value).FirstOrDefault();
    }

    // ───────────── 일정 ─────────────

    /// <summary>기간에 걸치는 일정 파일들 (반복 일정은 원본 파일 하나로 옴)</summary>
    public async Task<List<CalDavResource>> QueryAsync(string calHref, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var f = fromUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var t = toUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var body = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <c:calendar-query xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav">
              <d:prop><d:getetag/><c:calendar-data/></d:prop>
              <c:filter>
                <c:comp-filter name="VCALENDAR">
                  <c:comp-filter name="VEVENT">
                    <c:time-range start="{f}" end="{t}"/>
                  </c:comp-filter>
                </c:comp-filter>
              </c:filter>
            </c:calendar-query>
            """;
        var (st, text, _) = await SendAsync(new HttpMethod("REPORT"), calHref, body, "application/xml", 1, null, ct);
        Ensure(st, text, "일정 보기");
        var list = ReadResources(text, calHref);
        // 일정 내용을 함께 주지 않는 서버면 한 번 더 모아서 받음
        var missing = list.Where(r => string.IsNullOrEmpty(r.Ics)).Select(r => r.Href).ToList();
        if (missing.Count > 0)
        {
            var got = new Dictionary<string, CalDavResource>();
            foreach (var chunk in missing.Chunk(50))
                foreach (var r in await MultiGetAsync(calHref, chunk, ct)) got[r.Href] = r;
            list = list.Select(r => string.IsNullOrEmpty(r.Ics) && got.TryGetValue(r.Href, out var g) ? g : r).ToList();
        }
        return list.Where(r => !string.IsNullOrEmpty(r.Ics)).ToList();
    }

    private async Task<List<CalDavResource>> MultiGetAsync(string calHref, IEnumerable<string> hrefs, CancellationToken ct)
    {
        var sb = new StringBuilder("""
            <?xml version="1.0" encoding="utf-8"?>
            <c:calendar-multiget xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav"><d:prop><d:getetag/><c:calendar-data/></d:prop>
            """);
        foreach (var h in hrefs) sb.Append("<d:href>").Append(System.Security.SecurityElement.Escape(h)).Append("</d:href>");
        sb.Append("</c:calendar-multiget>");
        var (st, text, _) = await SendAsync(new HttpMethod("REPORT"), calHref, sb.ToString(), "application/xml", 1, null, ct);
        Ensure(st, text, "일정 보기");
        return ReadResources(text, calHref);
    }

    private static List<CalDavResource> ReadResources(string text, string calHref)
    {
        var list = new List<CalDavResource>();
        var doc = Xml(text);
        if (doc == null) return list;
        foreach (var r in doc.Descendants(D + "response"))
        {
            var href = r.Element(D + "href")?.Value.Trim();
            if (string.IsNullOrEmpty(href) || href.TrimEnd('/') == calHref.TrimEnd('/')) continue;
            var etag = r.Descendants(D + "getetag").FirstOrDefault()?.Value;
            var ics = r.Descendants(C + "calendar-data").FirstOrDefault()?.Value;
            list.Add(new CalDavResource(href, etag, ics));
        }
        return list;
    }

    public async Task<CalDavResource?> GetAsync(string href, CancellationToken ct)
    {
        var (st, text, res) = await SendAsync(HttpMethod.Get, href, null, null, null, null, ct);
        if ((int)st is 404 or 410) return null;
        Ensure(st, text, "일정 보기");
        return new CalDavResource(href, res.Headers.ETag?.ToString(), text);
    }

    /// <param name="createOnly">새로 만들 때 — 같은 이름 파일이 이미 있으면 덮어쓰지 않음</param>
    /// <returns>새 표시(ETag) — 서버가 주지 않으면 null</returns>
    public async Task<string?> PutAsync(string href, string ics, string? ifMatch, bool createOnly, CancellationToken ct)
    {
        var headers = new Dictionary<string, string>();
        if (createOnly) headers["If-None-Match"] = "*";
        else if (!string.IsNullOrEmpty(ifMatch)) headers["If-Match"] = ifMatch;
        var (st, text, res) = await SendAsync(HttpMethod.Put, href, ics, "text/calendar", null, headers, ct);
        Ensure(st, text, "일정 저장");
        return res.Headers.ETag?.ToString();
    }

    public async Task DeleteAsync(string href, string? ifMatch, CancellationToken ct)
    {
        var headers = new Dictionary<string, string>();
        if (!string.IsNullOrEmpty(ifMatch)) headers["If-Match"] = ifMatch;
        var (st, text, _) = await SendAsync(HttpMethod.Delete, href, null, null, null, headers, ct);
        if ((int)st is 404 or 410) return; // 이미 없음
        Ensure(st, text, "일정 지우기");
    }
}
