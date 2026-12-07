// PC(C#)와 안드로이드(Kotlin) 핵심 규칙이 같은 답을 내는지 맞춰 보는 도구.
// 사용: dotnet run -- dump <폴더>  → lunar.txt·holidays.txt·parser.txt·recurrence.txt 를 씀
//       dotnet run -- encrypt <코드> <아이디> <글>  /  decrypt <코드> <아이디> <암호문>
//       dotnet run -- roundtrip <파일>  (안드로이드가 쓴 항목 JSON 배열을 읽어 다시 씀)
using System.Globalization;
using System.Text;
using System.Text.Json;
using FeatherCalendar.Core.Model;
using FeatherCalendar.Core.Parse;
using FeatherCalendar.Core.Sync;
using FeatherCalendar.Core.Time;
using FeatherCalendar.Core.Util;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ko-KR");
var cmd = args.Length > 0 ? args[0] : "dump";
if (cmd == "encrypt") { Console.Write(new SyncCrypto(args[1]).Encrypt(args[2], args[3])); return; }
if (cmd == "decrypt") { Console.Write(new SyncCrypto(args[1]).Decrypt(args[2], args[3]) ?? "(실패)"); return; }
if (cmd == "space") { Console.Write(new SyncCrypto(args[1]).SpaceId); return; }
if (cmd == "roundtrip")
{
    var list = JsonSerializer.Deserialize<List<SyncItem>>(File.ReadAllText(args[1]), Json.Options)!;
    Console.Write(JsonSerializer.Serialize(list, Json.Options));
    return;
}
var dir = args.Length > 1 ? args[1] : ".";
Directory.CreateDirectory(dir);

// 음력: 1900-02-01 ~ 2050-12-31 모든 날
var sb = new StringBuilder();
for (var d = new DateOnly(1900, 2, 1); d <= new DateOnly(2050, 12, 31); d = d.AddDays(1))
{
    var l = Lunar.ToLunar(d);
    sb.Append(d.ToString("yyyy-MM-dd")).Append(' ').Append(l.Year).Append(' ').Append(l.Month).Append(' ').Append(l.Day).Append(' ').Append(l.Leap ? 1 : 0).Append('\n');
}
File.WriteAllText(Path.Combine(dir, "lunar.txt"), sb.ToString());

// 공휴일 2000~2050
sb.Clear();
for (int y = 2000; y <= 2050; y++)
    foreach (var h in KoreanHolidays.ForYear(y)) sb.Append(h.Date.ToString("yyyy-MM-dd")).Append(' ').Append(h.Name).Append('\n');
File.WriteAllText(Path.Combine(dir, "holidays.txt"), sb.ToString());

// 빠른 입력
var today = new DateOnly(2026, 12, 7);
sb.Clear();
foreach (var line in File.ReadAllLines(Path.Combine(dir, "parser-input.txt")))
{
    if (line.Length == 0) continue;
    var r = QuickParser.Parse(line, today);
    sb.Append(line).Append(" => ").Append(r.Kind).Append(" | ").Append(r.Title).Append(" | ").Append(r.Date.ToString("yyyy-MM-dd"))
      .Append(" | ").Append(r.Start?.ToString("HH:mm") ?? "-").Append(" | ").Append(r.End?.ToString("HH:mm") ?? "-")
      .Append(" | ").Append(r.Recurrence == null ? "-" : r.Recurrence.Describe(r.Date)).Append(" | ").Append(r.Category ?? "-")
      .Append(" | ").Append(r.IsDeadline ? "마감" : "-").Append('\n');
}
File.WriteAllText(Path.Combine(dir, "parser.txt"), sb.ToString());

// 반복 규칙
sb.Clear();
var rules = new (string Name, Recurrence R, DateOnly Start)[]
{
    ("weekly-mon-wed", new Recurrence { Kind = RepeatKind.Weekly, Days = new() { DayOfWeek.Monday, DayOfWeek.Wednesday } }, new DateOnly(2026, 12, 7)),
    ("biweekly-fri", new Recurrence { Kind = RepeatKind.Weekly, Interval = 2, Days = new() { DayOfWeek.Friday } }, new DateOnly(2026, 12, 11)),
    ("monthly-31", new Recurrence { Kind = RepeatKind.Monthly }, new DateOnly(2026, 1, 31)),
    ("monthly-last", new Recurrence { Kind = RepeatKind.Monthly, MonthDay = -1 }, new DateOnly(2026, 1, 31)),
    ("monthly-2nd-mon", new Recurrence { Kind = RepeatKind.Monthly, WeekOfMonth = 2 }, new DateOnly(2026, 12, 14)),
    ("monthly-last-fri", new Recurrence { Kind = RepeatKind.Monthly, WeekOfMonth = -1 }, new DateOnly(2026, 12, 25)),
    ("bimonthly", new Recurrence { Kind = RepeatKind.Monthly, Interval = 2 }, new DateOnly(2026, 12, 15)),
    ("yearly-feb29", new Recurrence { Kind = RepeatKind.Yearly }, new DateOnly(2024, 2, 29)),
    ("lunar-chuseok", new Recurrence { Kind = RepeatKind.LunarYearly }, new DateOnly(2025, 10, 6)),
    ("lunar-30", new Recurrence { Kind = RepeatKind.LunarYearly }, new DateOnly(2026, 2, 16)),
    ("daily-count", new Recurrence { Kind = RepeatKind.Daily, Count = 5, Exceptions = new() { new DateOnly(2026, 12, 9) } }, new DateOnly(2026, 12, 7)),
    ("weekdays-until", new Recurrence { Kind = RepeatKind.Weekdays, Until = new DateOnly(2027, 1, 15) }, new DateOnly(2026, 12, 24)),
};
foreach (var (name, r, start) in rules)
{
    var occ = r.Occurrences(start, new DateOnly(2026, 1, 1), new DateOnly(2030, 12, 31)).Select(x => x.ToString("yyyy-MM-dd"));
    sb.Append(name).Append(" | ").Append(r.Describe(start)).Append(" | ").Append(string.Join(",", occ)).Append('\n');
}
File.WriteAllText(Path.Combine(dir, "recurrence.txt"), sb.ToString());

// 항목 JSON (안드로이드가 읽어 볼 것)
var items = new List<SyncItem>
{
    new EventItem { Id = "ev1", Title = "주간 회의 {중괄호}", Start = new DateTime(2026, 12, 7, 10, 0, 0), End = new DateTime(2026, 12, 7, 11, 0, 0), CategoryId = "cat-work",
        Recurrence = new Recurrence { Kind = RepeatKind.Weekly, Days = new() { DayOfWeek.Monday }, Exceptions = new() { new DateOnly(2026, 12, 21) } }, Reminders = new() { 30, 10 },
        Note = "{h:yellow}형광펜{/h}\n[ ] 할 일", ModifiedUtc = new DateTime(2026, 12, 7, 1, 2, 3, DateTimeKind.Utc).AddTicks(1234567), ModifiedBy = "pc-x" },
    new TodoItem { Id = "td1", Title = "보고서", Date = new DateOnly(2026, 12, 8), Time = new TimeOnly(9, 30), DoneDates = new() { new DateOnly(2026, 12, 1) }, Order = 63905000000.1234, IsDeadline = true },
    new DayMemoItem { Id = DayMemoItem.IdFor(new DateOnly(2026, 12, 7)), Date = new DateOnly(2026, 12, 7), Text = "메모 \"따옴표\" \\ 역슬래시 😀" },
    new HighlightItem { Id = HighlightItem.IdFor(new DateOnly(2026, 12, 9)), Date = new DateOnly(2026, 12, 9), Color = "pink", Deleted = true, DeletedUtc = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc) },
    new AnnotationItem { Id = AnnotationItem.IdFor("a@b.com|a@b.com|evt"), GoogleKey = "a@b.com|a@b.com|evt", IsDeadline = true, CachedTitle = "구글", CachedDate = new DateOnly(2026, 12, 10) },
    new NoteItem { Id = "nt1", Text = "[x] 끝", Color = "dark", Order = 2 },
    new CategoryItem { Id = "cat-x", Name = "연구", Color = "#8B5CF6", Order = 4 },
};
File.WriteAllText(Path.Combine(dir, "items-pc.json"), JsonSerializer.Serialize(items, Json.Options));
Console.WriteLine("ok");
