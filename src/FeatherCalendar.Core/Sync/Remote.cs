using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FeatherCalendar.Core.Util;

namespace FeatherCalendar.Core.Sync;

public sealed record RemoteDoc(string Id, string Data, string UpdateTime, DateTime ServerTimeUtc, bool Deleted, string Device);
public sealed record PushDoc(string Id, string Data, bool Deleted, string Device, string? PreconditionUpdateTime);
public sealed record PushResult(string Id, bool Ok, string? UpdateTime, bool Conflict, string? Error);

/// <summary>동기화 서버 (실제는 Firestore, 시험용은 가짜 서버)</summary>
public interface ISyncRemote
{
    Task<IReadOnlyList<RemoteDoc>> PullSinceAsync(string spaceId, DateTime? sinceUtc, CancellationToken ct);
    Task<IReadOnlyList<PushResult>> PushAsync(string spaceId, IReadOnlyList<PushDoc> docs, CancellationToken ct);
    Task<RemoteDoc?> GetAsync(string spaceId, string id, CancellationToken ct);
}

public sealed class SyncException : Exception
{
    public SyncException(string message, HttpStatusCode? status = null) : base(message) { Status = status; }
    public HttpStatusCode? Status { get; }
}

/// <summary>Firebase 설정 (우리아이 앨범 프로젝트 안의 깃털 캘린더 공간)</summary>
public sealed class FirebaseConfig
{
    public string ProjectId { get; init; } = "baby-album-b6447";
    public string ApiKey { get; init; } = "AIzaSyBFu9stwJ1X1SHqehWZX3whX0bcX7xYFVI";
    /// <summary>키가 웹 주소 제한이면 붙여 보낼 주소</summary>
    public string? Referer { get; init; }
    public static FirebaseConfig Default { get; } = new();
}

/// <summary>Firebase 익명 로그인 (기기마다 하나). 갱신 토큰은 보호해서 보관</summary>
public sealed class FirebaseAuthClient
{
    private readonly HttpClient _http;
    private readonly FirebaseConfig _cfg;
    private string? _idToken;
    private DateTime _expiresUtc;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public FirebaseAuthClient(HttpClient http, FirebaseConfig cfg, string? refreshToken)
    {
        _http = http;
        _cfg = cfg;
        RefreshToken = refreshToken;
    }

    public string? RefreshToken { get; private set; }
    public event Action<string>? RefreshTokenChanged;

    private HttpRequestMessage Req(HttpMethod m, string url, HttpContent body)
    {
        var r = new HttpRequestMessage(m, url) { Content = body };
        if (_cfg.Referer != null) r.Headers.Referrer = new Uri(_cfg.Referer);
        return r;
    }

    public async Task<string> GetIdTokenAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_idToken != null && DateTime.UtcNow < _expiresUtc.AddMinutes(-3)) return _idToken;
            if (RefreshToken != null)
            {
                var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = RefreshToken,
                });
                using var res = await _http.SendAsync(Req(HttpMethod.Post, $"https://securetoken.googleapis.com/v1/token?key={_cfg.ApiKey}", form), ct);
                var text = await res.Content.ReadAsStringAsync(ct);
                if (res.IsSuccessStatusCode)
                {
                    var j = JsonNode.Parse(text)!;
                    _idToken = (string)j["id_token"]!;
                    var rt = (string?)j["refresh_token"];
                    _expiresUtc = DateTime.UtcNow.AddSeconds(int.Parse((string?)j["expires_in"] ?? "3600", CultureInfo.InvariantCulture));
                    if (rt != null && rt != RefreshToken) { RefreshToken = rt; RefreshTokenChanged?.Invoke(rt); }
                    return _idToken;
                }
                if (res.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized))
                    throw new SyncException($"로그인 갱신 실패 ({(int)res.StatusCode}) {Short(text)}", res.StatusCode);
                RefreshToken = null; // 갱신 토큰이 무효 → 새로 로그인
            }
            var body = new StringContent("{\"returnSecureToken\":true}", Encoding.UTF8, "application/json");
            using (var res = await _http.SendAsync(Req(HttpMethod.Post, $"https://identitytoolkit.googleapis.com/v1/accounts:signUp?key={_cfg.ApiKey}", body), ct))
            {
                var text = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode) throw new SyncException($"동기화 서버 로그인 실패 ({(int)res.StatusCode}) {Short(text)}", res.StatusCode);
                var j = JsonNode.Parse(text)!;
                _idToken = (string)j["idToken"]!;
                RefreshToken = (string)j["refreshToken"]!;
                _expiresUtc = DateTime.UtcNow.AddSeconds(int.Parse((string?)j["expiresIn"] ?? "3600", CultureInfo.InvariantCulture));
                RefreshTokenChanged?.Invoke(RefreshToken);
                return _idToken;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Invalidate() => _idToken = null;

    internal static string Short(string s) => s.Length > 300 ? s[..300] : s;
}

/// <summary>Firestore REST로 주고받기. 경로: featherCalendar/{공간}/items/{항목}</summary>
public sealed class FirestoreRemote : ISyncRemote
{
    private readonly HttpClient _http;
    private readonly FirebaseConfig _cfg;
    private readonly FirebaseAuthClient _auth;
    private const int PageSize = 300;

    public FirestoreRemote(HttpClient http, FirebaseConfig cfg, FirebaseAuthClient auth)
    {
        _http = http;
        _cfg = cfg;
        _auth = auth;
    }

    private string Root => $"projects/{_cfg.ProjectId}/databases/(default)/documents";
    private string Base => $"https://firestore.googleapis.com/v1/{Root}";
    private string DocName(string space, string id) => $"{Root}/featherCalendar/{space}/items/{id}";

    private async Task<(HttpStatusCode, string)> SendAsync(HttpMethod method, string url, string? json, CancellationToken ct, bool retried = false)
    {
        var token = await _auth.GetIdTokenAsync(ct);
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (_cfg.Referer != null) req.Headers.Referrer = new Uri(_cfg.Referer);
        if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var res = await _http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized && !retried)
        {
            _auth.Invalidate();
            return await SendAsync(method, url, json, ct, true);
        }
        return (res.StatusCode, text);
    }

    public async Task<IReadOnlyList<RemoteDoc>> PullSinceAsync(string space, DateTime? sinceUtc, CancellationToken ct)
    {
        var all = new List<RemoteDoc>();
        var since = (sinceUtc ?? new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)).ToUniversalTime();
        JsonNode? startAfter = null;
        while (true)
        {
            var sq = new JsonObject
            {
                ["from"] = new JsonArray(new JsonObject { ["collectionId"] = "items" }),
                ["where"] = new JsonObject
                {
                    ["fieldFilter"] = new JsonObject
                    {
                        ["field"] = new JsonObject { ["fieldPath"] = "u" },
                        ["op"] = "GREATER_THAN_OR_EQUAL",
                        ["value"] = new JsonObject { ["timestampValue"] = Rfc3339(since) },
                    },
                },
                ["orderBy"] = new JsonArray(
                    new JsonObject { ["field"] = new JsonObject { ["fieldPath"] = "u" }, ["direction"] = "ASCENDING" },
                    new JsonObject { ["field"] = new JsonObject { ["fieldPath"] = "__name__" }, ["direction"] = "ASCENDING" }),
                ["limit"] = PageSize,
            };
            if (startAfter != null) sq["startAt"] = startAfter;
            var body = new JsonObject { ["structuredQuery"] = sq }.ToJsonString();
            var (status, text) = await SendAsync(HttpMethod.Post, $"{Base}/featherCalendar/{space}:runQuery", body, ct);
            if (status != HttpStatusCode.OK) throw new SyncException($"받아오기 실패 ({(int)status}) {FirebaseAuthClient.Short(text)}", status);
            var arr = JsonNode.Parse(text) as JsonArray ?? new JsonArray();
            int got = 0;
            RemoteDoc? last = null;
            string? lastName = null;
            string? lastU = null;
            foreach (var row in arr)
            {
                var doc = row?["document"];
                if (doc == null) continue;
                got++;
                var rd = ParseDoc(doc);
                if (rd == null) continue;
                all.Add(rd);
                last = rd;
                lastName = (string?)doc["name"];
                lastU = (string?)doc["fields"]?["u"]?["timestampValue"];
            }
            if (got < PageSize || last == null || lastName == null || lastU == null) break;
            startAfter = new JsonObject
            {
                ["values"] = new JsonArray(
                    new JsonObject { ["timestampValue"] = lastU },
                    new JsonObject { ["referenceValue"] = lastName }),
                ["before"] = false,
            };
        }
        return all;
    }

    private static RemoteDoc? ParseDoc(JsonNode doc)
    {
        var name = (string?)doc["name"];
        var f = doc["fields"];
        if (name == null || f == null) return null;
        var id = name[(name.LastIndexOf('/') + 1)..];
        var data = (string?)f["d"]?["stringValue"] ?? "";
        var u = (string?)f["u"]?["timestampValue"];
        var del = (bool?)f["del"]?["booleanValue"] ?? false;
        var dev = (string?)f["dev"]?["stringValue"] ?? "";
        var updateTime = (string?)doc["updateTime"] ?? "";
        var server = u != null ? DateTime.Parse(u, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal) : DateTime.MinValue;
        return new RemoteDoc(id, data, updateTime, server, del, dev);
    }

    public async Task<IReadOnlyList<PushResult>> PushAsync(string space, IReadOnlyList<PushDoc> docs, CancellationToken ct)
    {
        var results = new List<PushResult>();
        foreach (var chunk in docs.Chunk(200))
        {
            var writes = new JsonArray();
            foreach (var d in chunk)
            {
                var w = new JsonObject
                {
                    ["update"] = new JsonObject
                    {
                        ["name"] = DocName(space, d.Id),
                        ["fields"] = new JsonObject
                        {
                            ["d"] = new JsonObject { ["stringValue"] = d.Data },
                            ["dev"] = new JsonObject { ["stringValue"] = d.Device },
                            ["del"] = new JsonObject { ["booleanValue"] = d.Deleted },
                        },
                    },
                    ["updateTransforms"] = new JsonArray(new JsonObject { ["fieldPath"] = "u", ["setToServerValue"] = "REQUEST_TIME" }),
                    ["currentDocument"] = d.PreconditionUpdateTime != null
                        ? new JsonObject { ["updateTime"] = d.PreconditionUpdateTime }
                        : new JsonObject { ["exists"] = false },
                };
                writes.Add(w);
            }
            var body = new JsonObject { ["writes"] = writes }.ToJsonString();
            var (status, text) = await SendAsync(HttpMethod.Post, $"{Base}:batchWrite", body, ct);
            if (status != HttpStatusCode.OK) throw new SyncException($"올리기 실패 ({(int)status}) {FirebaseAuthClient.Short(text)}", status);
            var j = JsonNode.Parse(text)!;
            var wr = j["writeResults"] as JsonArray ?? new JsonArray();
            var st = j["status"] as JsonArray ?? new JsonArray();
            for (int i = 0; i < chunk.Length; i++)
            {
                int code = (int?)st.ElementAtOrDefault(i)?["code"] ?? 0;
                var msg = (string?)st.ElementAtOrDefault(i)?["message"];
                if (code == 0)
                    results.Add(new PushResult(chunk[i].Id, true, (string?)wr.ElementAtOrDefault(i)?["updateTime"], false, null));
                else
                    // 9 = 조건 불일치, 6 = 이미 있음, 5 = 없음 → 다른 기기가 먼저 고침
                    results.Add(new PushResult(chunk[i].Id, false, null, code is 5 or 6 or 9, msg ?? $"code {code}"));
            }
        }
        return results;
    }

    public async Task<RemoteDoc?> GetAsync(string space, string id, CancellationToken ct)
    {
        var (status, text) = await SendAsync(HttpMethod.Get, $"{Base}/featherCalendar/{space}/items/{id}", null, ct);
        if (status == HttpStatusCode.NotFound) return null;
        if (status != HttpStatusCode.OK) throw new SyncException($"가져오기 실패 ({(int)status})", status);
        return ParseDoc(JsonNode.Parse(text)!);
    }

    public static string Rfc3339(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);
}
