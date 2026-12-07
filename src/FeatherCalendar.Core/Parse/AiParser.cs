using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace FeatherCalendar.Core.Parse;

/// <summary>
/// AI 문장 입력 (선택). 설정에 Gemini 키를 넣으면 긴 문장·메일 글도 일정으로 바꿈.
/// 키가 없거나 실패하면 내장 규칙(QuickParser)으로 처리.
/// </summary>
public static class AiParser
{
    public const string Model = "gemini-flash-latest";

    public static async Task<QuickResult?> ParseAsync(HttpClient http, string apiKey, string input, DateOnly today, CancellationToken ct)
    {
        var prompt = new StringBuilder()
            .AppendLine("너는 한국어 일정 입력을 해석하는 도우미야. 아래 글을 일정 하나로 바꿔 JSON 하나만 답해.")
            .AppendLine($"오늘은 {today:yyyy-MM-dd} ({CultureInfo.GetCultureInfo("ko-KR").DateTimeFormat.GetDayName(today.DayOfWeek)})야.")
            .AppendLine("형식: {\"kind\":\"event|todo\",\"title\":\"짧은 제목\",\"date\":\"yyyy-MM-dd\",\"start\":\"HH:mm 또는 null\",\"end\":\"HH:mm 또는 null\",\"deadline\":true|false,\"location\":\"장소 또는 null\"}")
            .AppendLine("시간이 없으면 start와 end는 null. 마감·제출 기한이면 deadline true. 제목은 20자 안으로.")
            .AppendLine("글:")
            .AppendLine(input)
            .ToString();
        var body = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt }) }),
            ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json", ["temperature"] = 0.1 },
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://generativelanguage.googleapis.com/v1beta/models/{Model}:generateContent");
        req.Headers.Add("x-goog-api-key", apiKey);
        req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var res = await http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) return null;
        var answer = (string?)JsonNode.Parse(text)?["candidates"]?[0]?["content"]?["parts"]?[0]?["text"];
        if (string.IsNullOrWhiteSpace(answer)) return null;
        JsonNode? j;
        try { j = JsonNode.Parse(answer.Trim().Trim('`').Replace("json\n", "")); }
        catch (System.Text.Json.JsonException) { return null; }
        if (j is JsonArray arr) j = arr.Count > 0 ? arr[0] : null; // 여러 개로 답하면 첫 번째만
        if (j is not JsonObject o) return null;
        // 모델이 형식을 조금 다르게 답해도(true를 "true"로 등) 멈추지 않게 글자로 읽음
        string? Str(string k) => o[k] is JsonValue v ? v.ToString() : null;
        var r = new QuickResult
        {
            Kind = Str("kind") == "todo" ? QuickKind.Todo : QuickKind.Event,
            Title = (Str("title") ?? "").Trim(),
            IsDeadline = string.Equals(Str("deadline"), "true", StringComparison.OrdinalIgnoreCase),
        };
        if (DateOnly.TryParseExact(Str("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        { r.Date = d; r.DateGiven = true; }
        else r.Date = today;
        if (TimeOnly.TryParseExact(Str("start"), new[] { "HH:mm", "H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var s)) r.Start = s;
        if (TimeOnly.TryParseExact(Str("end"), new[] { "HH:mm", "H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var e)) r.End = e;
        if (r.Title.Length == 0 || r.Title == "null") return null;
        return r;
    }
}
