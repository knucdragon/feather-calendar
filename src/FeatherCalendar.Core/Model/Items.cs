using System.Text.Json;
using System.Text.Json.Serialization;
using FeatherCalendar.Core.Time;
using FeatherCalendar.Core.Util;

namespace FeatherCalendar.Core.Model;

/// <summary>기기끼리 동기화되는 항목의 공통 부분</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(EventItem), "event")]
[JsonDerivedType(typeof(TodoItem), "todo")]
[JsonDerivedType(typeof(DayMemoItem), "memo")]
[JsonDerivedType(typeof(HighlightItem), "highlight")]
[JsonDerivedType(typeof(AnnotationItem), "annotation")]
[JsonDerivedType(typeof(NoteItem), "note")]
[JsonDerivedType(typeof(CategoryItem), "category")]
public abstract class SyncItem
{
    public string Id { get; set; } = Ids.New();
    public DateTime ModifiedUtc { get; set; }
    public string ModifiedBy { get; set; } = "";
    public bool Deleted { get; set; }
    public DateTime? DeletedUtc { get; set; }
    public string? CategoryId { get; set; }

    [JsonIgnore] public abstract string KindLabel { get; }
    /// <summary>검색·목록에 쓰는 제목</summary>
    [JsonIgnore] public abstract string DisplayTitle { get; }
    /// <summary>검색 대상 글</summary>
    public abstract string SearchText();
    /// <summary>항목이 걸린 대표 날짜 (없으면 null)</summary>
    public abstract DateOnly? AnchorDate();

    public SyncItem Clone() => Json.Clone(this);

    /// <summary>수정 시각·기기 등 기록용 값을 뺀 내용이 같은지</summary>
    public bool SameContent(SyncItem other)
    {
        if (other.GetType() != GetType()) return false;
        var a = Clone(); var b = other.Clone();
        a.ModifiedUtc = b.ModifiedUtc = default;
        a.ModifiedBy = b.ModifiedBy = "";
        return Json.Serialize(a) == Json.Serialize(b);
    }
}

/// <summary>내 일정 (구글에 올리지 않는 일정)</summary>
public sealed class EventItem : SyncItem
{
    public string Title { get; set; } = "";
    /// <summary>시작 (현지 시각, 시간대 없음)</summary>
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public bool AllDay { get; set; }
    public string? Location { get; set; }
    /// <summary>깃털 표시글(형광펜·굵게 등)</summary>
    public string? Note { get; set; }
    /// <summary>개별 색 (없으면 분류 색)</summary>
    public string? Color { get; set; }
    public Recurrence? Recurrence { get; set; }
    /// <summary>미리 알림 (몇 분 전). 종일 일정은 전날 오후 9시 기준이 아니라 당일 오전 9시 기준</summary>
    public List<int> Reminders { get; set; } = new() { 10 };
    /// <summary>마감 일정 — D-day 띠와 단계 알림 대상</summary>
    public bool IsDeadline { get; set; }
    /// <summary>일정 형광펜 (선택)</summary>
    public string? Highlight { get; set; }

    public override string KindLabel => IsDeadline ? "마감" : "일정";
    public override string DisplayTitle => Title;
    public override string SearchText() => $"{Title} {Location} {Markup.ToPlain(Note)}";
    public override DateOnly? AnchorDate() => DateOnly.FromDateTime(Start);

    [JsonIgnore] public TimeSpan Duration => End > Start ? End - Start : (AllDay ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1));
}

/// <summary>할 일. 날짜가 지나도 못 끝내면 오늘로 넘어와 보임(이월). 반복 할 일은 날마다 따로 완료</summary>
public sealed class TodoItem : SyncItem
{
    public string Title { get; set; } = "";
    public DateOnly? Date { get; set; }
    /// <summary>알림 받을 시각 (선택)</summary>
    public TimeOnly? Time { get; set; }
    public bool Done { get; set; }
    public DateTime? DoneUtc { get; set; }
    public Recurrence? Recurrence { get; set; }
    /// <summary>반복 할 일에서 완료한 날</summary>
    public List<DateOnly> DoneDates { get; set; } = new();
    /// <summary>못 끝내면 다음 날로 넘기기</summary>
    public bool CarryOver { get; set; } = true;
    public string? Note { get; set; }
    /// <summary>날짜 칸에 끌어다 놓은 파일</summary>
    public string? FilePath { get; set; }
    public bool IsDeadline { get; set; }
    public double Order { get; set; }

    public override string KindLabel => IsDeadline ? "마감" : "할 일";
    public override string DisplayTitle => Title;
    public override string SearchText() => $"{Title} {Markup.ToPlain(Note)} {Path.GetFileName(FilePath ?? "")}";
    public override DateOnly? AnchorDate() => Date;

    [JsonIgnore] public bool IsRecurring => Recurrence is { IsNone: false } && Date != null;

    public bool IsDoneOn(DateOnly d) => IsRecurring ? DoneDates.Contains(d) : Done;
}

/// <summary>날짜 칸 메모 (하루에 하나, 아이디 = memo-yyyyMMdd)</summary>
public sealed class DayMemoItem : SyncItem
{
    public DateOnly Date { get; set; }
    public string Text { get; set; } = "";

    public static string IdFor(DateOnly d) => $"memo-{d:yyyyMMdd}";
    public override string KindLabel => "메모";
    public override string DisplayTitle => Markup.FirstLine(Text);
    public override string SearchText() => Markup.ToPlain(Text);
    public override DateOnly? AnchorDate() => Date;
}

/// <summary>날짜 칸 형광펜 (하루에 하나, 아이디 = hl-yyyyMMdd)</summary>
public sealed class HighlightItem : SyncItem
{
    public DateOnly Date { get; set; }
    /// <summary>형광펜 색 이름 (Palette.Highlighters)</summary>
    public string Color { get; set; } = "yellow";

    public static string IdFor(DateOnly d) => $"hl-{d:yyyyMMdd}";
    public override string KindLabel => "형광펜";
    public override string DisplayTitle => $"{Date:M월 d일} 형광펜";
    public override string SearchText() => "";
    public override DateOnly? AnchorDate() => Date;
}

/// <summary>구글 일정에 덧붙인 형광펜·메모 (구글 쪽에는 저장하지 않음)</summary>
public sealed class AnnotationItem : SyncItem
{
    /// <summary>"계정|달력|일정" 키</summary>
    public string GoogleKey { get; set; } = "";
    public string? Highlight { get; set; }
    public string? Note { get; set; }
    public bool IsDeadline { get; set; }
    /// <summary>'구글+네이버'로 함께 넣어 묶인 다른 쪽 일정 키 (한쪽을 고치거나 지우면 같이)</summary>
    public string? TwinKey { get; set; }
    /// <summary>표시용 (검색 결과 등)</summary>
    public string? CachedTitle { get; set; }
    public DateOnly? CachedDate { get; set; }

    public static string IdFor(string googleKey) => "an-" + Ids.Hash(googleKey);
    public override string KindLabel => "구글 일정 메모";
    public override string DisplayTitle => CachedTitle ?? "구글 일정";
    public override string SearchText() => $"{CachedTitle} {Markup.ToPlain(Note)}";
    public override DateOnly? AnchorDate() => CachedDate;
}

/// <summary>바탕화면 메모지</summary>
public sealed class NoteItem : SyncItem
{
    public string Text { get; set; } = "";
    /// <summary>메모지 색 이름 (Palette.NoteColors)</summary>
    public string Color { get; set; } = "yellow";
    public double Order { get; set; }

    public override string KindLabel => "메모지";
    public override string DisplayTitle => string.IsNullOrWhiteSpace(Markup.FirstLine(Text)) ? "빈 메모지" : Markup.FirstLine(Text);
    public override string SearchText() => Markup.ToPlain(Text);
    public override DateOnly? AnchorDate() => null;
}

/// <summary>분류 (업무·개인·가족 …). 기기별 보기 범위를 이것으로 나눔</summary>
public sealed class CategoryItem : SyncItem
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#3B82F6";
    public double Order { get; set; }

    public const string Work = "cat-work";
    public const string Personal = "cat-personal";
    public const string Family = "cat-family";

    public override string KindLabel => "분류";
    public override string DisplayTitle => Name;
    public override string SearchText() => Name;
    public override DateOnly? AnchorDate() => null;

    public static IEnumerable<CategoryItem> Defaults() => new[]
    {
        new CategoryItem { Id = Work, Name = "업무", Color = "#3B82F6", Order = 1 },
        new CategoryItem { Id = Personal, Name = "개인", Color = "#10B981", Order = 2 },
        new CategoryItem { Id = Family, Name = "가족", Color = "#F59E0B", Order = 3 },
    };
}

/// <summary>형광펜·메모지·분류 색</summary>
public static class Palette
{
    public static readonly (string Key, string Name, string Hex)[] Highlighters =
    {
        ("yellow", "노랑", "#FFF176"),
        ("green", "연두", "#C5F29B"),
        ("sky", "하늘", "#A7DBFA"),
        ("pink", "분홍", "#F9B4CF"),
        ("orange", "주황", "#FFC680"),
        ("purple", "보라", "#D3C2F2"),
    };

    public static readonly (string Key, string Name, string Hex)[] NoteColors =
    {
        ("yellow", "노랑", "#FFF6B8"),
        ("green", "연두", "#DFF5C9"),
        ("sky", "하늘", "#D6ECFB"),
        ("pink", "분홍", "#FBDDE8"),
        ("purple", "보라", "#E7DDF8"),
        ("white", "하양", "#FFFFFF"),
        ("dark", "어둠", "#2B2F36"),
    };

    public static readonly string[] CategoryColors =
        { "#3B82F6", "#10B981", "#F59E0B", "#EF4444", "#8B5CF6", "#EC4899", "#14B8A6", "#64748B" };

    public static string HighlighterHex(string? key) =>
        Highlighters.FirstOrDefault(h => h.Key == key).Hex ?? Highlighters[0].Hex;

    public static string NoteHex(string? key) =>
        NoteColors.FirstOrDefault(h => h.Key == key).Hex ?? NoteColors[0].Hex;
}
