using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace FeatherCalendar.Core.Google;

/// <summary>구글 연결 키 (데스크톱 앱용 OAuth 클라이언트)</summary>
public sealed class GoogleClientConfig
{
    public GoogleClientConfig(string? clientId, string? clientSecret)
    {
        ClientId = clientId?.Trim() ?? "";
        ClientSecret = clientSecret?.Trim() ?? "";
    }

    public string ClientId { get; }
    public string ClientSecret { get; }
    public bool IsConfigured => ClientId.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal);
}

public sealed record GoogleTokens(string AccessToken, string? RefreshToken, DateTime ExpiresUtc, string? Email);

public sealed class GoogleAuthException : Exception
{
    public GoogleAuthException(string message, bool needsReconnect) : base(message) { NeedsReconnect = needsReconnect; }
    public bool NeedsReconnect { get; }
}

/// <summary>구글 로그인 — 기본 브라우저로 로그인하고 이 PC(127.0.0.1)로 돌아오는 방식 (PKCE)</summary>
public static class GoogleOAuth
{
    public const string Scopes =
        "openid email https://www.googleapis.com/auth/calendar.events https://www.googleapis.com/auth/calendar.readonly";

    private static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public static async Task<GoogleTokens> AuthorizeAsync(HttpClient http, GoogleClientConfig cfg, Action<string> openBrowser,
        string? loginHint, CancellationToken ct)
    {
        if (!cfg.IsConfigured) throw new GoogleAuthException("구글 연결 키가 아직 없어요", false);
        int port = FreePort();
        var redirect = $"http://127.0.0.1:{port}/";
        var verifier = B64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = B64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = B64Url(RandomNumberGenerator.GetBytes(16));

        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();

        var url = "https://accounts.google.com/o/oauth2/v2/auth"
                  + "?client_id=" + Uri.EscapeDataString(cfg.ClientId)
                  + "&redirect_uri=" + Uri.EscapeDataString(redirect)
                  + "&response_type=code"
                  + "&scope=" + Uri.EscapeDataString(Scopes)
                  + "&code_challenge=" + challenge
                  + "&code_challenge_method=S256"
                  + "&state=" + state
                  + "&access_type=offline&prompt=consent"
                  + (string.IsNullOrEmpty(loginHint) ? "" : "&login_hint=" + Uri.EscapeDataString(loginHint));
        openBrowser(url);

        var ctxTask = listener.GetContextAsync();
        var done = await Task.WhenAny(ctxTask, Task.Delay(TimeSpan.FromMinutes(5), ct));
        if (done != ctxTask)
        {
            listener.Stop();
            throw new GoogleAuthException(ct.IsCancellationRequested ? "연결을 취소했어요" : "5분 안에 로그인하지 않아 연결을 멈췄어요", false);
        }
        var ctx = await ctxTask;
        var q = ParseQuery(ctx.Request.Url?.Query ?? "");
        q.TryGetValue("code", out var code);
        q.TryGetValue("state", out var gotState);
        q.TryGetValue("error", out var error);
        bool ok = code != null && gotState == state && error == null;
        var html = ok
            ? "<html><head><meta charset='utf-8'><title>깃털 캘린더</title></head><body style=\"font-family:'Pretendard','Malgun Gothic',sans-serif;text-align:center;padding-top:80px;background:#F7F8FA\"><div style='font-size:48px'>🪶</div><h2>깃털 캘린더에 구글 캘린더를 연결했어요</h2><p>이 창은 닫아도 돼요.</p></body></html>"
            : "<html><head><meta charset='utf-8'></head><body style=\"font-family:'Pretendard','Malgun Gothic',sans-serif;text-align:center;padding-top:80px\"><h2>연결하지 못했어요</h2><p>깃털 캘린더에서 다시 시도해 주세요.</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes, ct);
        ctx.Response.Close();
        listener.Stop();
        if (!ok) throw new GoogleAuthException(error == "access_denied" ? "구글 권한 허용을 취소했어요" : $"구글 로그인 실패 ({error ?? "state"})", false);

        var form = new Dictionary<string, string>
        {
            ["code"] = code!,
            ["client_id"] = cfg.ClientId,
            ["client_secret"] = cfg.ClientSecret,
            ["redirect_uri"] = redirect,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = verifier,
        };
        return await TokenRequest(http, form, ct);
    }

    public static async Task<GoogleTokens> RefreshAsync(HttpClient http, GoogleClientConfig cfg, string refreshToken, CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = cfg.ClientId,
            ["client_secret"] = cfg.ClientSecret,
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token",
        };
        var t = await TokenRequest(http, form, ct);
        return t with { RefreshToken = t.RefreshToken ?? refreshToken };
    }

    public static async Task RevokeAsync(HttpClient http, string token)
    {
        try
        {
            using var res = await http.PostAsync("https://oauth2.googleapis.com/revoke",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token }));
        }
        catch { }
    }

    private static async Task<GoogleTokens> TokenRequest(HttpClient http, Dictionary<string, string> form, CancellationToken ct)
    {
        using var res = await http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            string? err = null;
            try { err = (string?)JsonNode.Parse(text)?["error"]; } catch { }
            bool reconnect = err is "invalid_grant" or "unauthorized_client" or "invalid_client";
            throw new GoogleAuthException(err == "invalid_grant" ? "구글 연결이 만료됐어요. 다시 연결해 주세요" : $"구글 토큰 오류 ({err ?? ((int)res.StatusCode).ToString(CultureInfo.InvariantCulture)})", reconnect);
        }
        var j = JsonNode.Parse(text)!;
        var access = (string)j["access_token"]!;
        var refresh = (string?)j["refresh_token"];
        int expires = (int?)j["expires_in"] ?? 3600;
        string? email = null;
        var idToken = (string?)j["id_token"];
        if (idToken != null) email = EmailFromIdToken(idToken);
        return new GoogleTokens(access, refresh, DateTime.UtcNow.AddSeconds(expires), email);
    }

    public static string? EmailFromIdToken(string idToken)
    {
        try
        {
            var parts = idToken.Split('.');
            if (parts.Length < 2) return null;
            var p = parts[1].Replace('-', '+').Replace('_', '/');
            p = p.PadRight(p.Length + (4 - p.Length % 4) % 4, '=');
            var json = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(p)));
            return (string?)json?["email"];
        }
        catch { return null; }
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var d = new Dictionary<string, string>();
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int i = part.IndexOf('=');
            var k = Uri.UnescapeDataString(i < 0 ? part : part[..i]);
            var v = i < 0 ? "" : Uri.UnescapeDataString(part[(i + 1)..].Replace('+', ' '));
            d[k] = v;
        }
        return d;
    }
}
