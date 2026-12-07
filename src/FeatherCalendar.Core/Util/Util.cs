using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FeatherCalendar.Core.Util;

public static class Ids
{
    public static string New() => Guid.NewGuid().ToString("N")[..20];

    public static string Hash(string s)
    {
        var h = SHA256.HashData(Encoding.UTF8.GetBytes(s));
        return Convert.ToHexStringLower(h)[..24];
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = Create(false);
    public static readonly JsonSerializerOptions Pretty = Create(true);

    private static JsonSerializerOptions Create(bool indent)
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            AllowOutOfOrderMetadataProperties = true,
            WriteIndented = indent,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            // 설정의 '아직 안 정한 위치'(NaN)도 저장·읽기 되게 (항목 자료에는 쓰지 않음)
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            // 계산으로 나오는 값(표시 이름 등)은 파일·동기화 자료에 쓰지 않음
            IgnoreReadOnlyProperties = true,
        };
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

    public static T Clone<T>(T value) where T : class
    {
        if (value is Model.SyncItem si)
            return (T)(object)JsonSerializer.Deserialize<Model.SyncItem>(JsonSerializer.Serialize<Model.SyncItem>(si, Options), Options)!;
        return JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;
    }

    public static string SerializeItem(Model.SyncItem item) => JsonSerializer.Serialize<Model.SyncItem>(item, Options);
    public static Model.SyncItem? DeserializeItem(string json) => JsonSerializer.Deserialize<Model.SyncItem>(json, Options);
}

/// <summary>원자적 파일 쓰기 — 임시 파일에 쓰고 확인한 뒤 바꿔 끼움 (이전 파일은 .bak)</summary>
public static class SafeFile
{
    public static void WriteAllText(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
        {
            sw.Write(content);
            sw.Flush();
            fs.Flush(true);
        }
        if (File.Exists(path))
        {
            try
            {
                File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
                return;
            }
            catch (PlatformNotSupportedException) { }
            catch (IOException) { }
            File.Copy(path, path + ".bak", true);
        }
        File.Move(tmp, path, true);
    }

    /// <summary>읽기 — 본 파일이 깨졌으면 .bak으로</summary>
    public static T? ReadJson<T>(string path, Func<string, T?> parse) where T : class
    {
        foreach (var p in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(p)) continue;
                var text = File.ReadAllText(p, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(text)) continue;
                var v = parse(text);
                if (v != null) return v;
            }
            catch (Exception) { }
        }
        return null;
    }
}

public interface IClock
{
    DateTime UtcNow { get; }
    DateTime Now { get; }
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime Now => DateTime.Now;
}

/// <summary>비밀값(토큰) 보호 — PC에서는 윈도 사용자 계정으로 암호화(DPAPI)</summary>
public interface ISecretProtector
{
    string Protect(string plain);
    string? Unprotect(string protectedText);
}

public sealed class PlainProtector : ISecretProtector
{
    public string Protect(string plain) => plain;
    public string? Unprotect(string protectedText) => protectedText;
}

public static class Hangul
{
    private static readonly char[] Choseong =
        { 'ㄱ', 'ㄲ', 'ㄴ', 'ㄷ', 'ㄸ', 'ㄹ', 'ㅁ', 'ㅂ', 'ㅃ', 'ㅅ', 'ㅆ', 'ㅇ', 'ㅈ', 'ㅉ', 'ㅊ', 'ㅋ', 'ㅌ', 'ㅍ', 'ㅎ' };

    public static bool IsChoseongOnly(string s) =>
        s.Length > 0 && s.All(c => Array.IndexOf(Choseong, c) >= 0 || char.IsWhiteSpace(c));

    /// <summary>글자마다 초성으로 (한글이 아니면 그대로)</summary>
    public static string ToChoseong(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c >= '가' && c <= '힣') sb.Append(Choseong[(c - '가') / 588]);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>검색어가 글에 들어 있는지 (대소문자 무시, 초성 검색 지원, 띄어쓰기 무시)</summary>
    public static bool Matches(string text, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return false;
        var q = query.Trim();
        if (text.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        var t = text.Replace(" ", "");
        var q2 = q.Replace(" ", "");
        if (t.Contains(q2, StringComparison.OrdinalIgnoreCase)) return true;
        if (IsChoseongOnly(q2)) return ToChoseong(t).Contains(q2);
        return false;
    }
}
