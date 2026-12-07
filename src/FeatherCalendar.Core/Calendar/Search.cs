using FeatherCalendar.Core.Google;
using FeatherCalendar.Core.Model;
using FeatherCalendar.Core.Store;
using FeatherCalendar.Core.Util;

namespace FeatherCalendar.Core.Calendar;

public sealed class SearchHit
{
    public string Kind { get; init; } = "";
    public string Title { get; init; } = "";
    public string Snippet { get; init; } = "";
    public DateOnly? Date { get; init; }
    public string Ref { get; init; } = "";
    public bool IsGoogle { get; init; }
    public bool IsNote { get; init; }
    public int Score { get; init; }
}

/// <summary>일정·할 일·메모·메모지·구글 일정 통합 검색 (초성 검색 지원: "ㅈㄱㅂㄱ" → 주간보고)</summary>
public static class SearchEngine
{
    public static List<SearchHit> Search(string query, DataStore store, GoogleService? google, DeviceSettings scope, int max = 80)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0) return new List<SearchHit>();
        var hits = new List<SearchHit>();
        var today = DateOnly.FromDateTime(DateTime.Today);

        foreach (var it in store.All())
        {
            if (it is HighlightItem or CategoryItem) continue;
            if (!scope.IsCategoryVisible(it.CategoryId)) continue;
            if (it is NoteItem && !scope.ShowNotes) continue;
            var title = it.DisplayTitle;
            var text = it.SearchText();
            bool inTitle = Hangul.Matches(title, q);
            if (!inTitle && !Hangul.Matches(text, q)) continue;
            hits.Add(new SearchHit
            {
                Kind = it.KindLabel,
                Title = string.IsNullOrWhiteSpace(title) ? "(제목 없음)" : title,
                Snippet = Snip(text, q),
                Date = it.AnchorDate(),
                Ref = it.Id,
                IsNote = it is NoteItem,
                Score = (inTitle ? 100 : 50) - Distance(it.AnchorDate(), today),
            });
        }
        if (google != null)
            foreach (var g in google.AllCached())
            {
                bool inTitle = Hangul.Matches(g.Summary, q);
                var text = $"{g.Summary} {g.Location} {g.Description}";
                if (!inTitle && !Hangul.Matches(text, q)) continue;
                hits.Add(new SearchHit
                {
                    Kind = "구글 일정",
                    Title = g.Summary,
                    Snippet = Snip($"{g.Location} {g.Description}".Trim(), q),
                    Date = g.StartDate,
                    Ref = g.Key,
                    IsGoogle = true,
                    Score = (inTitle ? 100 : 50) - Distance(g.StartDate, today),
                });
            }
        return hits.OrderByDescending(h => h.Score).ThenByDescending(h => h.Date).Take(max).ToList();
    }

    private static int Distance(DateOnly? d, DateOnly today) =>
        d == null ? 10 : Math.Min(40, Math.Abs(d.Value.DayNumber - today.DayNumber) / 7);

    private static string Snip(string text, string q)
    {
        var flat = text.Replace('\n', ' ').Trim();
        if (flat.Length <= 60) return flat;
        int i = flat.IndexOf(q, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return flat[..60] + "…";
        int s = Math.Max(0, i - 20);
        var part = flat.Substring(s, Math.Min(60, flat.Length - s));
        return (s > 0 ? "…" : "") + part + (s + 60 < flat.Length ? "…" : "");
    }
}
