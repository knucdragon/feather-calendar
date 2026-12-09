using System.Text.Json;
using System.Text.Json.Nodes;
using FeatherCalendar.Core.Store;
using FeatherCalendar.Core.Util;

namespace FeatherCalendar.Core.Google;

/// <summary>구글 일정 저장 상자 (이 기기 캐시 — 인터넷이 끊겨도 마지막에 받은 일정은 보임)</summary>
public sealed class GoogleCache
{
    public Dictionary<string, GoogleEvent> Events { get; set; } = new();
    /// <summary>달력별로 받아 둔 기간</summary>
    public List<FetchedRange> Ranges { get; set; } = new();
    public Dictionary<string, Dictionary<string, string>> Colors { get; set; } = new();
    public List<OutboxOp> Outbox { get; set; } = new();
}

public sealed class FetchedRange
{
    public string CalendarKey { get; set; } = "";
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public DateTime FetchedUtc { get; set; }
}

/// <summary>인터넷이 끊겼을 때 미뤄 둔 구글 작업</summary>
public sealed class OutboxOp
{
    public string Id { get; set; } = Ids.New();
    /// <summary>insert · patch · delete</summary>
    public string Op { get; set; } = "";
    public string Account { get; set; } = "";
    public string CalendarId { get; set; } = "";
    public string? EventId { get; set; }
    public string? DraftJson { get; set; }
    public bool IncludeRecurrence { get; set; }
    /// <summary>insert일 때 임시로 보여 준 일정 키</summary>
    public string? TempKey { get; set; }
    public int Attempts { get; set; }
}

/// <summary>구글 계정 여러 개·달력 여러 개를 묶어서 다룸</summary>
public sealed class GoogleService
{
    private readonly HttpClient _http;
    private readonly DeviceSettings _settings;
    private readonly Action _saveSettings;
    private readonly ISecretProtector _protector;
    private readonly string _cachePath;
    private readonly GoogleCalendarApi _api;
    private readonly object _gate = new();
    private readonly Dictionary<string, (string Token, DateTime Exp)> _tokens = new();
    private GoogleCache _cache;
    private Timer? _saveTimer;
    /// <summary>임시 키 → 구글에 올라가 새로 받은 일정 (만들기를 부른 쪽이 결과를 찾을 수 있게)</summary>
    private readonly Dictionary<string, GoogleEvent> _createdFromTemp = new();

    public GoogleService(HttpClient http, DeviceSettings settings, Action saveSettings, ISecretProtector protector,
        string dataDir, GoogleClientConfig config)
    {
        _http = http;
        _settings = settings;
        _saveSettings = saveSettings;
        _protector = protector;
        Config = config;
        _cachePath = Path.Combine(dataDir, "google-cache.json");
        _api = new GoogleCalendarApi(http);
        _cache = SafeFile.ReadJson(_cachePath, t => JsonSerializer.Deserialize<GoogleCache>(t, Json.Options)) ?? new GoogleCache();
    }

    public GoogleClientConfig Config { get; set; }
    public bool HasAccounts => _settings.GoogleAccounts.Count > 0;
    public IReadOnlyList<GoogleAccountInfo> Accounts => _settings.GoogleAccounts;
    public int PendingCount { get { lock (_gate) return _cache.Outbox.Count; } }
    public DateTime? LastFetchUtc { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>캐시가 바뀜 (다른 스레드에서 부를 수 있음)</summary>
    public event Action? Changed;
    /// <summary>계정 문제 (다시 연결 필요 등)</summary>
    public event Action<string>? Problem;
    /// <summary>구글이 새 일정을 받지 않음 (권한 없음 등) — 내용은 넘겨줌</summary>
    public event Action<GoogleEventDraft, string>? InsertRejected;
    /// <summary>인터넷이 없을 때 넣어 둔 일정이 구글에 올라가 키가 바뀜 (옛 임시 키, 새 키) — 형광펜·메모를 옮겨 달 때 씀</summary>
    public event Action<string, string>? KeyReplaced;

    private void ScheduleSave()
    {
        _saveTimer ??= new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        _saveTimer.Change(800, Timeout.Infinite);
    }

    public void Flush()
    {
        string json;
        lock (_gate) json = JsonSerializer.Serialize(_cache, Json.Options);
        try { SafeFile.WriteAllText(_cachePath, json); } catch { }
    }

    // ───────────── 조회 ─────────────

    public GoogleCalendarInfo? CalendarOf(string account, string calendarId) =>
        _settings.GoogleAccounts.FirstOrDefault(a => a.Email == account)?.Calendars.FirstOrDefault(c => c.Id == calendarId);

    public IEnumerable<(GoogleAccountInfo Account, GoogleCalendarInfo Calendar)> VisibleCalendars() =>
        _settings.GoogleAccounts.ToList()
            .SelectMany(a => a.Calendars.Where(c => c.Visible).Select(c => (a, c)));

    public IEnumerable<(GoogleAccountInfo Account, GoogleCalendarInfo Calendar)> WritableCalendars() =>
        _settings.GoogleAccounts.ToList().SelectMany(a => a.Calendars.Where(c => c.CanWrite).Select(c => (a, c)));

    /// <summary>기간 안의 구글 일정 (이 기기에서 보이게 한 달력만)</summary>
    public List<GoogleEvent> EventsBetween(DateOnly from, DateOnly to)
    {
        var visible = new HashSet<string>(VisibleCalendars().Select(x => $"{x.Account.Email}|{x.Calendar.Id}"));
        lock (_gate)
            return _cache.Events.Values
                .Where(e => visible.Contains(e.CalendarKey) && e.StartDate <= to && e.LastDate >= from)
                .OrderBy(e => e.Start)
                .ToList();
    }

    public List<GoogleEvent> AllCached()
    {
        var visible = new HashSet<string>(VisibleCalendars().Select(x => $"{x.Account.Email}|{x.Calendar.Id}"));
        lock (_gate) return _cache.Events.Values.Where(e => visible.Contains(e.CalendarKey)).ToList();
    }

    public GoogleEvent? Find(string key)
    {
        lock (_gate) return _cache.Events.TryGetValue(key, out var e) ? e : null;
    }

    // ───────────── 계정 ─────────────

    private async Task<string> TokenAsync(GoogleAccountInfo acc, CancellationToken ct)
    {
        lock (_gate)
            if (_tokens.TryGetValue(acc.Email, out var t) && t.Exp > DateTime.UtcNow.AddMinutes(2)) return t.Token;
        var refresh = _protector.Unprotect(acc.RefreshTokenProtected);
        if (string.IsNullOrEmpty(refresh)) throw new GoogleAuthException("구글 연결 정보가 없어요. 다시 연결해 주세요", true);
        try
        {
            var tok = await GoogleOAuth.RefreshAsync(_http, Config, refresh, ct);
            lock (_gate) _tokens[acc.Email] = (tok.AccessToken, tok.ExpiresUtc);
            if (acc.NeedsReconnect) { acc.NeedsReconnect = false; _saveSettings(); }
            if (tok.RefreshToken != null && tok.RefreshToken != refresh)
            {
                acc.RefreshTokenProtected = _protector.Protect(tok.RefreshToken);
                _saveSettings();
            }
            return tok.AccessToken;
        }
        catch (GoogleAuthException ex) when (ex.NeedsReconnect)
        {
            acc.NeedsReconnect = true;
            _saveSettings();
            Problem?.Invoke($"{acc.Email} — {ex.Message}");
            throw;
        }
    }

    /// <summary>구글 계정 연결 (브라우저로 로그인)</summary>
    public async Task<GoogleAccountInfo> ConnectAsync(Action<string> openBrowser, string? loginHint, CancellationToken ct)
    {
        var tok = await GoogleOAuth.AuthorizeAsync(_http, Config, openBrowser, loginHint, ct);
        if (tok.RefreshToken == null) throw new GoogleAuthException("구글이 연결 토큰을 주지 않았어요. 다시 시도해 주세요", false);
        var email = tok.Email ?? "구글 계정";
        var acc = _settings.GoogleAccounts.FirstOrDefault(a => a.Email == email);
        if (acc == null)
        {
            acc = new GoogleAccountInfo { Email = email };
            _settings.GoogleAccounts.Add(acc);
        }
        acc.RefreshTokenProtected = _protector.Protect(tok.RefreshToken);
        acc.NeedsReconnect = false;
        lock (_gate) _tokens[email] = (tok.AccessToken, tok.ExpiresUtc);
        await RefreshCalendarsAsync(acc, ct);
        _saveSettings();
        return acc;
    }

    public async Task RefreshCalendarsAsync(GoogleAccountInfo acc, CancellationToken ct)
    {
        var token = await TokenAsync(acc, ct);
        var cals = await _api.ListCalendarsAsync(token, ct);
        // 이전에 숨긴 달력은 계속 숨김
        foreach (var c in cals)
        {
            var old = acc.Calendars.FirstOrDefault(x => x.Id == c.Id);
            if (old != null) c.Visible = old.Visible;
        }
        acc.Calendars = cals;
        try
        {
            var colors = await _api.EventColorsAsync(token, ct);
            lock (_gate) _cache.Colors[acc.Email] = colors;
        }
        catch { }
        _saveSettings();
        ScheduleSave();
    }

    public async Task DisconnectAsync(string email)
    {
        var acc = _settings.GoogleAccounts.FirstOrDefault(a => a.Email == email);
        if (acc == null) return;
        var refresh = _protector.Unprotect(acc.RefreshTokenProtected);
        if (!string.IsNullOrEmpty(refresh)) await GoogleOAuth.RevokeAsync(_http, refresh);
        _settings.GoogleAccounts.Remove(acc);
        lock (_gate)
        {
            _tokens.Remove(email);
            foreach (var k in _cache.Events.Keys.Where(k => k.StartsWith(email + "|", StringComparison.Ordinal)).ToList()) _cache.Events.Remove(k);
            _cache.Ranges.RemoveAll(r => r.CalendarKey.StartsWith(email + "|", StringComparison.Ordinal));
            _cache.Outbox.RemoveAll(o => o.Account == email);
        }
        _saveSettings();
        ScheduleSave();
        Changed?.Invoke();
    }

    private Dictionary<string, string> ColorsOf(string email)
    {
        lock (_gate) return _cache.Colors.TryGetValue(email, out var c) ? new Dictionary<string, string>(c) : new();
    }

    // ───────────── 받아오기 ─────────────

    /// <summary>기간의 일정을 받아 둠. 최근(maxAge 안)에 받은 기간이면 건너뜀</summary>
    /// <summary>점검(스모크)용: 구글과 주고받지 않음 — 화면만 그려 볼 때</summary>
    public bool Offline { get; set; }

    public async Task RefreshRangeAsync(DateOnly from, DateOnly to, TimeSpan maxAge, CancellationToken ct)
    {
        if (Offline) return;
        bool changed = false;
        await FlushOutboxAsync(ct);
        foreach (var (acc, cal) in VisibleCalendars().ToList())
        {
            if (acc.NeedsReconnect) continue;
            var key = $"{acc.Email}|{cal.Id}";
            bool fresh;
            lock (_gate)
                fresh = _cache.Ranges.Any(r => r.CalendarKey == key && r.From <= from && r.To >= to && DateTime.UtcNow - r.FetchedUtc < maxAge);
            if (fresh) continue;
            try
            {
                var token = await TokenAsync(acc, ct);
                var f = from.AddDays(-7);
                var t = to.AddDays(7);
                var events = await _api.ListEventsAsync(token, acc.Email, cal, ColorsOf(acc.Email),
                    f.ToDateTime(TimeOnly.MinValue), t.AddDays(1).ToDateTime(TimeOnly.MinValue), ct);
                lock (_gate)
                {
                    var pendingKeys = new HashSet<string>(_cache.Outbox.Where(o => o.TempKey != null).Select(o => o.TempKey!));
                    foreach (var k in _cache.Events.Values
                                 .Where(e => e.CalendarKey == key && !e.Pending && e.StartDate <= t && e.LastDate >= f)
                                 .Select(e => e.Key).ToList())
                        _cache.Events.Remove(k);
                    foreach (var e in events) _cache.Events[e.Key] = e;
                    _cache.Ranges.RemoveAll(r => r.CalendarKey == key && r.From >= f && r.To <= t);
                    _cache.Ranges.Add(new FetchedRange { CalendarKey = key, From = f, To = t, FetchedUtc = DateTime.UtcNow });
                    // 오래된 캐시 정리 (2년 넘게 지난 일정)
                    var old = DateOnly.FromDateTime(DateTime.Today.AddYears(-2));
                    foreach (var k in _cache.Events.Values.Where(e => e.LastDate < old).Select(e => e.Key).ToList()) _cache.Events.Remove(k);
                }
                changed = true;
                LastError = null;
            }
            catch (GoogleAuthException) { lock (_gate) _tokens.Remove(acc.Email); } // 다음에 새 토큰으로 다시
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }
        LastFetchUtc = DateTime.UtcNow;
        if (changed)
        {
            ScheduleSave();
            Changed?.Invoke();
        }
    }

    private readonly Dictionary<string, DateTime> _polledUtc = new();
    private int _polling;

    /// <summary>
    /// 구글 쪽에서 바뀐 일정만 받아 반영 (거의 실시간 동기화). 받아 둔 기간 안의 일정만 보며, 바뀐 게 없으면 요청 한 번으로 끝.
    /// 반영하지 못한 내 쪽 작업(올리기 대기)이 있는 일정은 덮어쓰지 않음
    /// </summary>
    public async Task PollChangesAsync(CancellationToken ct)
    {
        if (Offline || !HasAccounts || Interlocked.Exchange(ref _polling, 1) == 1) return;
        try
        {
            await FlushOutboxAsync(ct);
            bool changed = false;
            foreach (var (acc, cal) in VisibleCalendars().ToList())
            {
                if (acc.NeedsReconnect) continue;
                var key = $"{acc.Email}|{cal.Id}";
                DateOnly from, to;
                DateTime since;
                HashSet<string> busy;
                lock (_gate)
                {
                    var ranges = _cache.Ranges.Where(r => r.CalendarKey == key).ToList();
                    if (ranges.Count == 0) continue; // 아직 한 번도 안 받았으면 전체 받기가 맡음
                    from = ranges.Min(r => r.From);
                    to = ranges.Max(r => r.To);
                    since = _polledUtc.TryGetValue(key, out var p) ? p : ranges.Max(r => r.FetchedUtc);
                    busy = new HashSet<string>(_cache.Outbox.Where(o => o.Account == acc.Email && o.CalendarId == cal.Id && o.EventId != null).Select(o => o.EventId!));
                }
                var startedUtc = DateTime.UtcNow;
                try
                {
                    var token = await TokenAsync(acc, ct);
                    // 2분 겹쳐서 물어봄 (구글 서버 시각과 이 PC 시각이 조금 달라도 빠지지 않게)
                    var changes = await _api.ListChangesAsync(token, acc.Email, cal, ColorsOf(acc.Email),
                        from.ToDateTime(TimeOnly.MinValue), to.AddDays(1).ToDateTime(TimeOnly.MinValue), since.AddMinutes(-2), ct);
                    lock (_gate)
                    {
                        foreach (var (eventId, ev) in changes)
                        {
                            // 올리기를 기다리는 내 수정이 있으면 그것이 먼저
                            if (busy.Contains(eventId) || busy.Any(b => eventId.StartsWith(b + "_", StringComparison.Ordinal))) continue;
                            var k = $"{key}|{eventId}";
                            // 방금 넣은 반복 일정은 처음엔 한 건(원본)으로 들고 있다가, 날마다 나뉜 일정이 오면 원본을 뺌 (겹쳐 보이지 않게)
                            if (ev?.RecurringEventId is string master && _cache.Events.Remove($"{key}|{master}")) changed = true;
                            if (ev == null)
                            {
                                if (_cache.Events.Remove(k)) changed = true;
                            }
                            else
                            {
                                // 겹쳐 물어본 2분 동안 같은 일정이 또 오므로, 내용이 실제로 달라졌을 때만 다시 그림
                                if (!_cache.Events.TryGetValue(k, out var old) || JsonSerializer.Serialize(old, Json.Options) != JsonSerializer.Serialize(ev, Json.Options))
                                    changed = true;
                                _cache.Events[k] = ev;
                            }
                        }
                        _polledUtc[key] = startedUtc;
                    }
                    LastError = null;
                }
                catch (GoogleAuthException) { lock (_gate) _tokens.Remove(acc.Email); }
                catch (OperationCanceledException) { throw; }
                catch (GoogleApiException ex) when ((int)ex.Status == 410)
                {
                    // 구글이 '너무 오래전부터 바뀐 것'은 못 준다고 하면 그 달력은 다음에 전체를 새로 받음
                    lock (_gate) { _cache.Ranges.RemoveAll(r => r.CalendarKey == key); _polledUtc.Remove(key); }
                }
                catch (Exception ex) { LastError = ex.Message; }
            }
            LastFetchUtc = DateTime.UtcNow;
            if (changed)
            {
                ScheduleSave();
                Changed?.Invoke();
            }
        }
        finally { Interlocked.Exchange(ref _polling, 0); }
    }

    /// <summary>다음 새로 고침 때 모두 다시 받게 함</summary>
    public void Invalidate()
    {
        lock (_gate) _cache.Ranges.Clear();
    }

    // ───────────── 쓰기 (인터넷이 없으면 미뤄 둠) ─────────────

    public async Task<GoogleEvent?> CreateAsync(string account, string calendarId, GoogleEventDraft draft, CancellationToken ct)
    {
        var cal = CalendarOf(account, calendarId) ?? throw new InvalidOperationException("달력을 찾지 못했어요");
        var temp = new GoogleEvent
        {
            Account = account, CalendarId = calendarId, EventId = "pending-" + Ids.New(), Summary = draft.Summary,
            Description = draft.Description, Location = draft.Location, Start = draft.Start, End = draft.End, AllDay = draft.AllDay,
            Color = cal.Color, CanEdit = true, Pending = true, Reminders = draft.Reminders ?? cal.DefaultReminders.ToList(),
        };
        if (draft.AllDay && temp.End <= temp.Start) temp.End = temp.Start.Date.AddDays(1);
        var op = new OutboxOp
        {
            Op = "insert", Account = account, CalendarId = calendarId, DraftJson = JsonSerializer.Serialize(draft, Json.Options),
            IncludeRecurrence = true, TempKey = temp.Key,
        };
        lock (_gate)
        {
            _cache.Events[temp.Key] = temp;
            _cache.Outbox.Add(op);
        }
        ScheduleSave();
        Changed?.Invoke();
        await FlushOutboxAsync(ct, wait: true);
        // 올라갔으면 임시 일정은 지워지고 새 키로 바뀌므로, 바뀐 일정을 돌려줌 (그래야 형광펜·메모·마감을 바로 달 수 있음)
        lock (_gate)
            return _cache.Events.TryGetValue(temp.Key, out var still) ? still
                : _createdFromTemp.TryGetValue(temp.Key, out var made) ? made
                : temp;
    }

    public async Task UpdateAsync(GoogleEvent ev, GoogleEventDraft draft, bool includeRecurrence, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_cache.Events.TryGetValue(ev.Key, out var cur))
            {
                cur.Summary = draft.Summary; cur.Description = draft.Description; cur.Location = draft.Location;
                cur.Start = draft.Start; cur.End = draft.AllDay && draft.End <= draft.Start ? draft.Start.Date.AddDays(1) : draft.End;
                cur.AllDay = draft.AllDay;
            }
            if (ev.Pending)
            {
                // 아직 안 올라간 일정이면 올릴 내용을 바꿈
                var ins = _cache.Outbox.FirstOrDefault(o => o.TempKey == ev.Key);
                if (ins != null) ins.DraftJson = JsonSerializer.Serialize(draft, Json.Options);
            }
            else
            {
                _cache.Outbox.Add(new OutboxOp
                {
                    Op = "patch", Account = ev.Account, CalendarId = ev.CalendarId, EventId = ev.EventId,
                    DraftJson = JsonSerializer.Serialize(draft, Json.Options), IncludeRecurrence = includeRecurrence,
                });
            }
        }
        ScheduleSave();
        Changed?.Invoke();
        await FlushOutboxAsync(ct);
    }

    public async Task DeleteAsync(GoogleEvent ev, CancellationToken ct)
    {
        lock (_gate)
        {
            _cache.Events.Remove(ev.Key);
            if (ev.Pending) _cache.Outbox.RemoveAll(o => o.TempKey == ev.Key);
            else _cache.Outbox.Add(new OutboxOp { Op = "delete", Account = ev.Account, CalendarId = ev.CalendarId, EventId = ev.EventId });
        }
        ScheduleSave();
        Changed?.Invoke();
        await FlushOutboxAsync(ct);
    }

    private readonly SemaphoreSlim _flushLock = new(1, 1);

    /// <param name="wait">다른 쪽에서 올리는 중이면 끝날 때까지 기다림 (새로 넣은 일정이 올라갔는지 바로 알아야 할 때)</param>
    public async Task FlushOutboxAsync(CancellationToken ct, bool wait = false)
    {
        if (Offline || !await _flushLock.WaitAsync(wait ? 20000 : 0, ct)) return;
        bool changed = false;
        var replaced = new List<(string Old, string New)>();
        try
        {
            while (true)
            {
                OutboxOp? op;
                lock (_gate) op = _cache.Outbox.FirstOrDefault();
                if (op == null) break;
                var acc = _settings.GoogleAccounts.FirstOrDefault(a => a.Email == op.Account);
                var cal = CalendarOf(op.Account, op.CalendarId);
                if (acc == null || cal == null)
                {
                    lock (_gate) _cache.Outbox.Remove(op);
                    continue;
                }
                try
                {
                    var token = await TokenAsync(acc, ct);
                    var draft = op.DraftJson != null ? JsonSerializer.Deserialize<GoogleEventDraft>(op.DraftJson, Json.Options) : null;
                    var colors = ColorsOf(acc.Email);
                    switch (op.Op)
                    {
                        case "insert":
                            var created = await _api.InsertAsync(token, acc.Email, cal, draft!, colors, ct);
                            lock (_gate)
                            {
                                if (op.TempKey != null) _cache.Events.Remove(op.TempKey);
                                if (created != null)
                                {
                                    _cache.Events[created.Key] = created;
                                    if (op.TempKey != null)
                                    {
                                        if (_createdFromTemp.Count > 64) _createdFromTemp.Clear();
                                        _createdFromTemp[op.TempKey] = created;
                                        replaced.Add((op.TempKey, created.Key));
                                    }
                                }
                            }
                            break;
                        case "patch":
                            var updated = await _api.PatchAsync(token, acc.Email, cal, op.EventId!, draft!, op.IncludeRecurrence, colors, ct);
                            if (updated != null) lock (_gate) _cache.Events[updated.Key] = updated;
                            if (op.IncludeRecurrence) Invalidate();
                            break;
                        case "delete":
                            await _api.DeleteAsync(token, cal.Id, op.EventId!, ct);
                            break;
                    }
                    lock (_gate) _cache.Outbox.Remove(op);
                    changed = true;
                }
                catch (GoogleApiException ex) when (!ex.Retryable && (int)ex.Status is 400 or 403 or 404 or 410)
                {
                    // 다시 해도 안 되는 작업은 버림 (권한 없음, 이미 지워짐 등)
                    Drop(op, ex.Message);
                    changed = true;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    // 구글이 로그인이 풀렸다고 하면 받아 둔 접근 토큰을 버려 다음에 새로 받게 함 (안 버리면 만료될 때까지 계속 실패)
                    if (ex is GoogleAuthException or GoogleApiException { Status: System.Net.HttpStatusCode.Unauthorized }) lock (_gate) _tokens.Remove(acc.Email);
                    // 인터넷·응답 시간·사용량 제한·로그인 문제는 나중에 다시
                    bool transient = ex is HttpRequestException or OperationCanceledException or TimeoutException or IOException or GoogleAuthException
                        or GoogleApiException { Retryable: true } or GoogleApiException { Status: System.Net.HttpStatusCode.Unauthorized };
                    int attempts;
                    lock (_gate) attempts = ++op.Attempts;
                    if (transient || attempts < 3) break;
                    // 같은 까닭으로 세 번 넘게 안 되는 작업은 빼서, 뒤에 쌓인 작업까지 막히지 않게 (만들기는 '내 일정'으로 보관)
                    Drop(op, ex.Message);
                    changed = true;
                }
            }
        }
        finally
        {
            _flushLock.Release();
            foreach (var (o, n) in replaced)
            {
                try { KeyReplaced?.Invoke(o, n); } catch { /* 받는 쪽 문제로 올리기가 멈추지 않게 */ }
            }
            if (changed)
            {
                ScheduleSave();
                Changed?.Invoke();
            }
        }
    }

    /// <summary>올릴 수 없는 작업 빼기 — 새 일정이면 내용을 잃지 않게 넘겨줌</summary>
    private void Drop(OutboxOp op, string reason)
    {
        lock (_gate)
        {
            _cache.Outbox.Remove(op);
            if (op.TempKey != null) _cache.Events.Remove(op.TempKey);
        }
        LastError = reason;
        if (op.Op == "insert" && op.DraftJson != null)
        {
            try
            {
                var d = JsonSerializer.Deserialize<GoogleEventDraft>(op.DraftJson, Json.Options);
                if (d != null) InsertRejected?.Invoke(d, reason);
            }
            catch { }
        }
        else Problem?.Invoke(reason);
    }

    public static GoogleEventDraft DraftOf(GoogleEvent e) => new()
    {
        Summary = e.Summary, Description = e.Description, Location = e.Location, Start = e.Start, End = e.End, AllDay = e.AllDay,
        Reminders = e.Reminders.ToList(), ColorId = e.ColorId,
    };
}
