using System.Globalization;
using FeatherCalendar.Core.Calendar;
using FeatherCalendar.Core.Model;
using FeatherCalendar.Core.Parse;
using FeatherCalendar.Core.Store;
using FeatherCalendar.Core.Sync;
using FeatherCalendar.Core.Time;
using FeatherCalendar.Core.Util;

// 깃털 캘린더 핵심 기능 자동 시험 — 실패가 하나라도 있으면 종료 코드 1
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ko-KR");
int pass = 0, fail = 0;
var failures = new List<string>();

void Check(bool cond, string name)
{
    if (cond) pass++;
    else { fail++; failures.Add(name); Console.WriteLine("  ✗ " + name); }
}
void Eq<T>(T expected, T actual, string name)
{
    bool ok = EqualityComparer<T>.Default.Equals(expected, actual);
    if (!ok) name += $" (기대 {expected}, 실제 {actual})";
    Check(ok, name);
}
void Section(string s) => Console.WriteLine("■ " + s);
DateOnly D(int y, int m, int d) => new(y, m, d);

// ───────────── 음력 ─────────────
Section("음력");
Eq(D(2026, 2, 17), Lunar.ToSolar(2026, 1, 1), "2026 설날");
Eq(D(2026, 9, 25), Lunar.ToSolar(2026, 8, 15), "2026 추석");
Eq(D(2027, 2, 7), Lunar.ToSolar(2027, 1, 1), "2027 설날");
Eq(D(2025, 10, 6), Lunar.ToSolar(2025, 8, 15), "2025 추석");
var l = Lunar.ToLunar(D(2026, 9, 25));
Check(l.Month == 8 && l.Day == 15 && !l.Leap, "양력→음력 추석");
// 2025년 윤6월
Check(Lunar.ToSolar(2025, 6, 1, leap: true) != null, "2025 윤6월 있음");
Check(Lunar.ToSolar(2026, 6, 1, leap: true) == null, "2026 윤6월 없음");
var leapDay = Lunar.ToSolar(2025, 6, 10, leap: true)!.Value;
Check(Lunar.ToLunar(leapDay).Leap && Lunar.ToLunar(leapDay).Month == 6, "윤달 왕복");

// ───────────── 공휴일 ─────────────
Section("공휴일·대체공휴일");
List<DateOnly> Subs(int y) => KoreanHolidays.ForYear(y).Where(h => h.Type == HolidayType.Substitute).Select(h => h.Date).ToList();
var s2027 = Subs(2027);
Eq(7, s2027.Count, "2027 대체공휴일 7일");
foreach (var d in new[] { D(2027, 2, 9), D(2027, 5, 3), D(2027, 7, 19), D(2027, 8, 16), D(2027, 10, 4), D(2027, 10, 11), D(2027, 12, 27) })
    Check(s2027.Contains(d), $"2027 대체 {d:M/d}");
Check(!KoreanHolidays.IsHoliday(D(2027, 6, 7)), "2027 현충일 대체 없음");
var s2026 = Subs(2026);
foreach (var d in new[] { D(2026, 3, 2), D(2026, 5, 25), D(2026, 8, 17), D(2026, 10, 5) })
    Check(s2026.Contains(d), $"2026 대체 {d:M/d}");
Eq(4, s2026.Count, "2026 대체공휴일 4일");
Check(KoreanHolidays.IsHoliday(D(2026, 6, 3)), "2026 지방선거일");
Check(KoreanHolidays.IsHoliday(D(2026, 5, 1)), "2026 노동절");
Check(KoreanHolidays.IsHoliday(D(2026, 7, 17)), "2026 제헌절");
Check(!KoreanHolidays.IsHoliday(D(2025, 7, 17)), "2025 제헌절은 공휴일 아님");
var s2025 = Subs(2025);
foreach (var d in new[] { D(2025, 3, 3), D(2025, 5, 6), D(2025, 10, 8) })
    Check(s2025.Contains(d), $"2025 대체 {d:M/d}");
Eq(3, s2025.Count, "2025 대체공휴일 3일");
Check(KoreanHolidays.NameOf(D(2025, 5, 5))!.Contains("부처님오신날") && KoreanHolidays.NameOf(D(2025, 5, 5))!.Contains("어린이날"), "2025.5.5 겹친 이름");
Eq(D(2028, 10, 5), Subs(2028).FirstOrDefault(d => d.Month == 10), "2028 추석·개천절 겹침 → 10/5");

// ───────────── 근무일·주차 ─────────────
Section("근무일·주차");
Eq(22, WorkCalendar.WorkdaysInMonth(2026, 12), "2026년 12월 근무일 (성탄절 빼고)");
Eq(20, WorkCalendar.WorkdaysInMonth(2026, 10), "2026년 10월 근무일 (개천절 대체·한글날 빼고)");
Eq(18, WorkCalendar.RemainingWorkdays(D(2026, 12, 7)), "12/7부터 남은 근무일");
Eq(50, WorkCalendar.IsoWeek(D(2026, 12, 7)), "ISO 주차");
Eq((12, 2), WorkCalendar.MonthWeek(D(2026, 12, 7)), "12월 2주차");

// ───────────── 반복 ─────────────
Section("반복 규칙");
var weekly = new Recurrence { Kind = RepeatKind.Weekly, Days = new() { DayOfWeek.Monday, DayOfWeek.Wednesday } };
var occ = weekly.Occurrences(D(2026, 12, 7), D(2026, 12, 1), D(2026, 12, 20)).ToList();
Eq(4, occ.Count, "매주 월·수 2주 = 4번");
Eq(D(2026, 12, 9), occ[1], "두 번째는 수요일");
var monthly31 = new Recurrence { Kind = RepeatKind.Monthly };
Eq(7, monthly31.Occurrences(D(2026, 1, 31), D(2026, 1, 1), D(2026, 12, 31)).Count(), "31일 매월 (31일 있는 달만)");
var lastDay = new Recurrence { Kind = RepeatKind.Monthly, MonthDay = -1 };
Eq(D(2026, 2, 28), lastDay.Occurrences(D(2026, 1, 31), D(2026, 2, 1), D(2026, 2, 28)).Single(), "매월 말일 2월");
var count3 = new Recurrence { Kind = RepeatKind.Daily, Count = 3 };
Eq(1, count3.Occurrences(D(2026, 12, 1), D(2026, 12, 3), D(2026, 12, 31)).Count(), "횟수 제한은 시작일부터 셈");
var lunarYear = new Recurrence { Kind = RepeatKind.LunarYearly };
var lunarOcc = lunarYear.Occurrences(D(2025, 10, 6), D(2026, 1, 1), D(2027, 12, 31)).ToList();
Check(lunarOcc.Contains(D(2026, 9, 25)) && lunarOcc.Count == 2, "음력 매년 (추석)");
var nth = new Recurrence { Kind = RepeatKind.Monthly, WeekOfMonth = 2 };
Eq(D(2027, 1, 11), nth.Occurrences(D(2026, 12, 14), D(2027, 1, 1), D(2027, 1, 31)).Single(), "매월 둘째 월요일");
var exc = new Recurrence { Kind = RepeatKind.Daily, Exceptions = new() { D(2026, 12, 2) } };
Eq(2, exc.Occurrences(D(2026, 12, 1), D(2026, 12, 1), D(2026, 12, 3)).Count(), "빠진 날 건너뜀");
Eq("매주 월·수요일", weekly.Describe(D(2026, 12, 7)), "반복 설명");
Eq("2개월마다 15일", new Recurrence { Kind = RepeatKind.Monthly, Interval = 2 }.Describe(D(2026, 12, 15)), "2개월마다 설명");
// 편집 창에서 같은 종류를 다시 고르면 기존 규칙(여러 요일·빠진 날·횟수)을 지킴
var keep = new Recurrence { Kind = RepeatKind.Weekly, Days = new() { DayOfWeek.Monday, DayOfWeek.Wednesday }, Exceptions = new() { D(2026, 12, 9) }, Count = 10 };
var kept = RecurrencePresets.Build("weekly", D(2026, 12, 7), keep, D(2026, 12, 7), null)!;
Check(kept.Days!.Count == 2 && kept.Exceptions!.Count == 1 && kept.Count == 10, "반복 고치기: 여러 요일·빠진 날·횟수 유지");
var moved = RecurrencePresets.Build("weekly", D(2026, 12, 8), new Recurrence { Kind = RepeatKind.Weekly, Days = new() { DayOfWeek.Monday } }, D(2026, 12, 7), null)!;
Eq(DayOfWeek.Tuesday, moved.Days!.Single(), "반복 고치기: 요일 하나면 새 시작 요일을 따라감");
var withUntil = RecurrencePresets.Build("weekly", D(2026, 12, 7), keep, D(2026, 12, 7), D(2027, 3, 1))!;
Check(withUntil.Until == D(2027, 3, 1) && withUntil.Count == null, "반복 고치기: 끝나는 날을 정하면 횟수 대신");
Eq("monthly-nth", RecurrencePresets.KeyOf(new Recurrence { Kind = RepeatKind.Monthly, WeekOfMonth = 2 }), "반복 종류 이름");
Eq(-1, RecurrencePresets.NthOf(D(2026, 12, 29)), "다섯째 주는 '마지막'");
Eq("RRULE:FREQ=MONTHLY;BYMONTHDAY=31", FeatherCalendar.Core.Google.GoogleRrule.From(new Recurrence { Kind = RepeatKind.Monthly, MonthDay = 31 }, D(2026, 12, 31)), "구글 반복: 매월 31일");
Eq("RRULE:FREQ=DAILY;UNTIL=20270131", FeatherCalendar.Core.Google.GoogleRrule.From(new Recurrence { Kind = RepeatKind.Daily, Until = D(2027, 1, 31) }, D(2027, 1, 1), allDay: true), "구글 반복: 종일 일정 끝나는 날은 날짜로");
var untilUtc = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2027, 1, 31, 23, 59, 59, DateTimeKind.Unspecified), TimeZoneInfo.Local).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
Eq("RRULE:FREQ=DAILY;UNTIL=" + untilUtc, FeatherCalendar.Core.Google.GoogleRrule.From(new Recurrence { Kind = RepeatKind.Daily, Until = D(2027, 1, 31) }, D(2027, 1, 1)), "구글 반복: 시간 일정 끝나는 날은 그날 밤 끝(UTC)");

// 깃털에만 있던 반복 일정을 구글로 옮길 때: 빠진 날 · 알림
{
    var exRec = new Recurrence { Kind = RepeatKind.Weekly, Exceptions = new() { D(2026, 12, 22), D(2026, 12, 15), D(2026, 12, 15) } };
    Eq("EXDATE;VALUE=DATE:20261215,20261222", FeatherCalendar.Core.Google.GoogleRrule.ExDate(exRec, new DateTime(2026, 12, 8), true), "구글 반복: 종일 일정 빠진 날 (겹친 날은 한 번)");
    var tz = FeatherCalendar.Core.Google.GoogleEventDraft.IanaZone();
    Eq($"EXDATE;TZID={tz}:20261215T093000,20261222T093000", FeatherCalendar.Core.Google.GoogleRrule.ExDate(exRec, new DateTime(2026, 12, 8, 9, 30, 0), false), "구글 반복: 시간 일정 빠진 날은 시작 시각과 시간대로");
    Check(FeatherCalendar.Core.Google.GoogleRrule.ExDate(new Recurrence { Kind = RepeatKind.Weekly }, new DateTime(2026, 12, 8), false) == null, "구글 반복: 빠진 날 없으면 EXDATE 없음");
    var draftJson = new FeatherCalendar.Core.Google.GoogleEventDraft { Summary = "주간회의", Start = new DateTime(2026, 12, 8, 9, 30, 0), End = new DateTime(2026, 12, 8, 10, 30, 0), Recurrence = exRec }.ToJson(true);
    var recArr = draftJson["recurrence"]!.AsArray();
    Check(recArr.Count == 2 && ((string?)recArr[0])!.StartsWith("RRULE:FREQ=WEEKLY") && ((string?)recArr[1])!.StartsWith("EXDATE;TZID="), "구글로 보낼 반복: RRULE + EXDATE");
    var lunarJson = new FeatherCalendar.Core.Google.GoogleEventDraft { Summary = "생신", Start = new DateTime(2026, 12, 8), End = new DateTime(2026, 12, 9), AllDay = true, Recurrence = new Recurrence { Kind = RepeatKind.LunarYearly, Exceptions = new() { D(2027, 1, 1) } } }.ToJson(true);
    Eq(0, lunarJson["recurrence"]!.AsArray().Count, "음력 반복은 구글 반복 줄을 만들지 않음 (빠진 날도 안 붙음)");
    Check(!FeatherCalendar.Core.Google.GoogleRrule.Supported(new Recurrence { Kind = RepeatKind.LunarYearly }), "음력 반복은 구글에 못 넣음");

    Eq("10,30", string.Join(",", FeatherCalendar.Core.Google.GoogleReminders.FromLocal(new[] { 30, 10, -1, 10 }, false)), "알림 옮기기: 시간 일정은 그대로 (없음·겹침 뺌, 작은 것부터)");
    Eq("0,900,9540", string.Join(",", FeatherCalendar.Core.Google.GoogleReminders.FromLocal(new[] { 1440, 0, 10080 }, true)), "알림 옮기기: 종일 일정 '며칠 전 오전 9시' → 구글 '0시 기준 몇 분 전'");
    Eq(40320, FeatherCalendar.Core.Google.GoogleReminders.FromLocal(new[] { 99999 }, false).Single(), "알림 옮기기: 구글은 4주 전까지");
    Eq(5, FeatherCalendar.Core.Google.GoogleReminders.FromLocal(new[] { 1, 2, 3, 4, 5, 6, 7 }, false).Count, "알림 옮기기: 구글은 5개까지");
    Eq(0, FeatherCalendar.Core.Google.GoogleReminders.FromLocal(null, true).Count, "알림 옮기기: 알림 없음");
}

// ───────────── 기기 설정 저장 ─────────────
Section("기기 설정 저장");
{
    var sdir = Path.Combine(Path.GetTempPath(), "fc-settings-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(sdir);
    var st = new DeviceSettings { SyncEnabled = true };
    st.Notes["n1"] = new NotePlacement();
    st.Save(sdir);
    var back = DeviceSettings.Load(sdir);
    Check(back.SyncEnabled && double.IsNaN(back.MiniX) && double.IsNaN(back.Notes["n1"].X), "정하지 않은 위치(NaN)가 있어도 설정이 저장·읽힘");
    Directory.Delete(sdir, true);
}

// ───────────── 표시글 ─────────────
Section("깃털 표시글(형광펜·체크)");
var mk = "[ ] 보고서 {h:yellow}꼭{/h} 쓰기\n[x] {b}굵게{/b} {{괄호}\n평범";
var lines = Markup.Parse(mk);
Eq(3, lines.Count, "줄 수");
Eq(false, lines[0].Check, "체크 안 함");
Eq(true, lines[1].Check, "체크 함");
Check(lines[0].Runs.Any(r => r.Highlight == "yellow" && r.Text == "꼭"), "형광펜 덩이");
Check(lines[1].Runs.Any(r => r.Bold && r.Text == "굵게"), "굵게 덩이");
Eq(mk, Markup.Serialize(lines), "왕복 그대로");
Eq("☐ 보고서 꼭 쓰기\n☑ 굵게 {괄호}\n평범", Markup.ToPlain(mk), "일반 글");
Check(Markup.ToggleCheck(mk, 0).StartsWith("[x] "), "체크 켜기");
Eq("{{a}", Markup.FromPlain("{a}"), "중괄호 이스케이프");

// ───────────── 저장소 ─────────────
Section("저장소(휴지통·변경 이력·되돌리기)");
var tmp = Path.Combine(Path.GetTempPath(), "fc-test-" + Guid.NewGuid().ToString("N")[..8]);
var store = new DataStore(Path.Combine(tmp, "a"), "dev-a");
store.Load();
store.EnsureDefaults();
Eq(3, store.Live<CategoryItem>().Count, "기본 분류 3개");
var ev = new EventItem { Title = "주간회의", Start = new DateTime(2026, 12, 7, 10, 0, 0), End = new DateTime(2026, 12, 7, 11, 0, 0), CategoryId = CategoryItem.Work };
store.Save(ev);
var ev2 = store.Get<EventItem>(ev.Id)!.Clone() as EventItem;
ev2!.Title = "주간회의(변경)";
store.Save(ev2);
Eq("주간회의(변경)", store.Get<EventItem>(ev.Id)!.Title, "고친 내용");
Eq(1, store.HistoryOf(ev.Id).Count, "이력 1건");
Eq("주간회의", (store.HistoryOf(ev.Id)[0].ToItem() as EventItem)!.Title, "이력은 고치기 전 내용");
store.Undo();
Eq("주간회의", store.Get<EventItem>(ev.Id)!.Title, "되돌리기");
store.Delete(ev.Id);
Check(store.Get<EventItem>(ev.Id) == null, "지우면 안 보임");
Check(store.Trash().Any(t => t.Id == ev.Id), "휴지통에 있음");
store.Restore(ev.Id);
Check(store.Get<EventItem>(ev.Id) != null, "휴지통에서 되살림");
store.Flush();
store.Save(new TodoItem { Title = "두 번째 저장" });
store.Flush();
var reopened = new DataStore(Path.Combine(tmp, "a"), "dev-a");
reopened.Load();
Check(reopened.Get<EventItem>(ev.Id) != null, "다시 열어도 그대로");
Check(reopened.HistoryOf(ev.Id).Count >= 3, "이력도 파일에 남음");
// 깨진 파일 → .bak 복구
File.WriteAllText(Path.Combine(tmp, "a", "items.json"), "{깨짐");
var recovered = new DataStore(Path.Combine(tmp, "a"), "dev-a");
recovered.Load();
Check(recovered.Count > 0, "깨진 파일은 .bak에서 복구");

// ───────────── 동기화 ─────────────
Section("자체 동기화(암호화·충돌)");
var code = SyncCrypto.NewCode();
Eq(29, code.Length, "코드 모양 (25자 + 하이픈 4)");
var cryptoA = new SyncCrypto(code);
var cryptoB = new SyncCrypto(code.ToLowerInvariant().Replace("-", " "));
Eq(cryptoA.SpaceId, cryptoB.SpaceId, "같은 코드 → 같은 공간");
var enc = cryptoA.Encrypt("x1", "{\"a\":1}");
Eq("{\"a\":1}", cryptoB.Decrypt("x1", enc), "복호화");
Check(cryptoB.Decrypt("x2", enc) == null, "다른 항목에 옮겨 붙이면 못 읽음");
Check(new SyncCrypto(SyncCrypto.NewCode()).Decrypt("x1", enc) == null, "다른 코드로는 못 읽음");
Check(!enc.Contains("\"a\""), "서버에는 암호문만");

var server = new FakeRemote();
var sa = new DataStore(Path.Combine(tmp, "sa"), "dev-a"); sa.Load(); sa.EnsureDefaults();
var sb = new DataStore(Path.Combine(tmp, "sb"), "dev-b"); sb.Load(); sb.EnsureDefaults();
var engA = new SyncEngine(sa, server, cryptoA);
var engB = new SyncEngine(sb, server, cryptoB);
var memo = new DayMemoItem { Id = DayMemoItem.IdFor(D(2026, 12, 7)), Date = D(2026, 12, 7), Text = "A가 쓴 메모" };
sa.Save(memo);
var todo = new TodoItem { Title = "보고서", Date = D(2026, 12, 8) };
sa.Save(todo);
await engA.SyncOnceAsync(default);
Eq(0, sa.DirtyCount, "A 올리기 끝");
await engB.SyncOnceAsync(default);
Eq("A가 쓴 메모", sb.Get<DayMemoItem>(memo.Id)?.Text, "B가 받음");
Check(sb.Get<TodoItem>(todo.Id) != null, "할 일도 받음");
Eq(3, sb.Live<CategoryItem>().Count, "같은 아이디 기본 분류는 하나로");
// B가 고침 → A가 받음
var tb = (TodoItem)sb.Get<TodoItem>(todo.Id)!.Clone();
tb.Done = true;
sb.Save(tb);
await engB.SyncOnceAsync(default);
await engA.SyncOnceAsync(default);
Check(sa.Get<TodoItem>(todo.Id)!.Done, "A에 완료 반영");
// 동시에 고침 → 나중 것이 이기고, 진 쪽은 이력에
var ma = (DayMemoItem)sa.Get<DayMemoItem>(memo.Id)!.Clone(); ma.Text = "A가 고침";
sa.Save(ma);
Thread.Sleep(20);
var mb = (DayMemoItem)sb.Get<DayMemoItem>(memo.Id)!.Clone(); mb.Text = "B가 나중에 고침";
sb.Save(mb);
await engA.SyncOnceAsync(default);
var rep = await engB.SyncOnceAsync(default);
Eq("B가 나중에 고침", sb.Get<DayMemoItem>(memo.Id)!.Text, "B는 자기 것 유지");
Check(rep!.Conflicts.Count == 1, "충돌 1건 알림");
Check(sb.HistoryOf(memo.Id).Any(h => h.Reason == "conflict" && (h.ToItem() as DayMemoItem)!.Text == "A가 고침"), "A 내용은 B 이력에");
await engA.SyncOnceAsync(default);
Eq("B가 나중에 고침", sa.Get<DayMemoItem>(memo.Id)!.Text, "A도 나중 것으로");
Check(sa.HistoryOf(memo.Id).Any(h => h.Reason == "conflict"), "A의 밀린 내용은 A 이력에");
// 지우기 전파
sa.Delete(todo.Id);
await engA.SyncOnceAsync(default);
await engB.SyncOnceAsync(default);
Check(sb.Get<TodoItem>(todo.Id) == null, "지우기 전파");
Check(server.AllData().All(d => !d.Contains("보고서")), "서버에 글자 그대로 없음");
// 다른 코드 공간은 섞이지 않음
var sc = new DataStore(Path.Combine(tmp, "sc"), "dev-c"); sc.Load();
await new SyncEngine(sc, server, new SyncCrypto(SyncCrypto.NewCode())).SyncOnceAsync(default);
Eq(0, sc.Count, "다른 코드 공간은 비어 있음");

// ───────────── 빠른 입력 ─────────────
Section("빠른 입력(한국어 문장)");
var today = D(2026, 12, 7); // 월요일
var q1 = QuickParser.Parse("내일 오후 3시 주간회의", today);
Check(q1.Kind == QuickKind.Event && q1.Date == D(2026, 12, 8) && q1.Start == new TimeOnly(15, 0) && q1.Title == "주간회의", "내일 오후 3시");
var q2 = QuickParser.Parse("다음주 화요일 10시~12시 투자심의위원회", today);
Check(q2.Date == D(2026, 12, 15) && q2.Start == new TimeOnly(10, 0) && q2.End == new TimeOnly(12, 0) && q2.Title == "투자심의위원회", "다음주 화요일 범위");
var q3 = QuickParser.Parse("할일 사업계획서 마감 12/15", today);
Check(q3.Kind == QuickKind.Todo && q3.Date == D(2026, 12, 15) && q3.IsDeadline, "할 일 마감");
var q4 = QuickParser.Parse("매주 월요일 9시 팀회의 #업무", today);
Check(q4.Recurrence?.Kind == RepeatKind.Weekly && q4.Start == new TimeOnly(9, 0) && q4.Category == "업무" && q4.Title == "팀회의", "매주 월요일 + 분류");
var q5 = QuickParser.Parse("음력 3월 5일 어머니 생신 매년", today);
Check(q5.Recurrence?.Kind == RepeatKind.LunarYearly && q5.Lunar && q5.Title.Contains("어머니 생신"), "음력 매년");
var q6 = QuickParser.Parse("3시 반 치과", today);
Check(q6.Start == new TimeOnly(15, 30) && q6.Date == today, "3시 반 → 15:30");
var q7 = QuickParser.Parse("12월 24일 저녁 7시 가족 식사", today);
Check(q7.Date == D(2026, 12, 24) && q7.Start == new TimeOnly(19, 0) && q7.Title == "가족 식사", "12월 24일 저녁 7시");
var q8 = QuickParser.Parse("우유 사기", today);
Check(q8.Kind == QuickKind.Todo && q8.Title == "우유 사기", "날짜 없으면 할 일");
var q9 = QuickParser.Parse("금요일 14:00 강의 2시간", today);
Check(q9.Date == D(2026, 12, 11) && q9.Start == new TimeOnly(14, 0) && q9.End == new TimeOnly(16, 0), "요일 + 2시간");
var q10 = QuickParser.Parse("매월 25일 급여일", today);
Check(q10.Recurrence?.Kind == RepeatKind.Monthly && q10.Date == D(2026, 12, 25), "매월 25일");
var q10b = QuickParser.Parse("매월 31일 정산", D(2026, 11, 7));
Check(q10b.Date == D(2026, 12, 31) && q10b.Recurrence?.MonthDay == 31, "매월 31일 — 31일 없는 달은 건너뜀");
var q11 = QuickParser.Parse("매주 수업 준비", today);
Check(q11.Recurrence?.Kind == RepeatKind.Weekly && q11.Title.Contains("수업"), "'수업'을 수요일로 보지 않음");
var q12 = QuickParser.Parse("2시간 동안 공부", today);
Check(q12.Start == null, "'2시간'을 2시로 보지 않음");
// 이상한 입력에도 멈추지 않음
foreach (var odd in new[] { "매월 0일 정산", "매월 45일 정산", "이번 달 0일 회의", "다음 달 40일 회의", "음력 13월 5일 제사", "음력 0월 0일", "10:75~11:00 회의", "2월 30일 회의", "99시간 동안 작업 오후 3시" })
{
    try
    {
        var qo = QuickParser.Parse(odd, today);
        if (qo.Recurrence != null) _ = qo.Recurrence.Occurrences(qo.Date, qo.Date, qo.Date.AddMonths(3)).Count();
        Check(true, $"이상한 입력 '{odd}' 처리");
    }
    catch (Exception ex) { Check(false, $"이상한 입력 '{odd}' → {ex.GetType().Name}"); }
}
Check(new Recurrence { Kind = RepeatKind.Monthly, MonthDay = 0 }.Occurrences(today, today, today.AddMonths(2)).Count() == 0, "매월 0일 규칙이 들어와도 멈추지 않음");
Eq("오후 3시~5시", QuickResult.TimeRange(new TimeOnly(15, 0), new TimeOnly(17, 0)), "시간 범위: 오후 한 번만");
Eq("오전 11시~오후 1시 30분", QuickResult.TimeRange(new TimeOnly(11, 0), new TimeOnly(13, 30)), "시간 범위: 오전~오후");

// ───────────── 화면 자료 ─────────────
Section("날짜 칸 자료(이월·겹침·마감·알림·범위)");
var vs = new DataStore(Path.Combine(tmp, "v"), "dev-v"); vs.Load(); vs.EnsureDefaults();
var settings = new DeviceSettings();
vs.Save(new TodoItem { Title = "밀린 일", Date = D(2026, 12, 3), CategoryId = CategoryItem.Work });
vs.Save(new TodoItem { Title = "끝낸 일", Date = D(2026, 12, 3), Done = true });
vs.Save(new TodoItem { Title = "매일 운동", Date = D(2026, 12, 1), Recurrence = new Recurrence { Kind = RepeatKind.Daily }, DoneDates = new() { D(2026, 12, 7) } });
vs.Save(new EventItem { Title = "회의1", Start = new DateTime(2026, 12, 7, 10, 0, 0), End = new DateTime(2026, 12, 7, 11, 0, 0), CategoryId = CategoryItem.Work });
vs.Save(new EventItem { Title = "회의2", Start = new DateTime(2026, 12, 7, 10, 30, 0), End = new DateTime(2026, 12, 7, 12, 0, 0), CategoryId = CategoryItem.Personal });
vs.Save(new EventItem { Title = "도약 신청 마감", Start = new DateTime(2026, 12, 10), End = new DateTime(2026, 12, 11), AllDay = true, IsDeadline = true, CategoryId = CategoryItem.Work });
var view = new CalendarView(vs, null, settings);
var data = view.Build(D(2026, 12, 1), D(2026, 12, 31), today);
var d7 = data[today];
Check(d7.Todos.Any(t => t.Item.Title == "밀린 일" && t.CarriedDays == 4), "못 끝낸 일 오늘로 이월(4일)");
Check(!d7.Todos.Any(t => t.Item.Title == "끝낸 일"), "끝낸 일은 이월 안 함");
Check(d7.Todos.Any(t => t.Item.Title == "매일 운동" && t.Done), "반복 할 일 오늘 완료");
Check(data[D(2026, 12, 8)].Todos.Any(t => t.Item.Title == "매일 운동" && !t.Done), "반복 할 일 내일은 안 함");
Check(d7.Events.Count(e => e.Overlaps) == 2, "겹치는 일정 2개 표시");
Eq(1, view.FindOverlaps(new DateTime(2026, 12, 7, 11, 30, 0), new DateTime(2026, 12, 7, 12, 30, 0), null).Count, "새 일정 겹침 경고");
Check(data[D(2026, 12, 25)].IsHoliday && !data[D(2026, 12, 25)].IsWorkday, "성탄절");
var dls = view.UpcomingDeadlines(today);
Check(dls.Any(x => x.Title == "도약 신청 마감" && x.DaysLeft == 3 && x.Label == "D-3"), "마감 D-3");
var due = view.DueReminders(new DateTime(2026, 12, 7, 8, 59, 0), new DateTime(2026, 12, 7, 9, 55, 0));
Check(due.Any(r => r.Kind == "deadline" && r.Title.StartsWith("D-3")), "마감 3일 전 9시 알림");
Check(due.Any(r => r.Kind == "event" && r.Title == "회의1"), "회의1 10분 전 알림");
vs.Save(new EventItem { Title = "워크숍", Start = new DateTime(2026, 12, 8), End = new DateTime(2026, 12, 9), AllDay = true, Reminders = new() { 1440, 10 } });
var dueAllDay = view.DueReminders(new DateTime(2026, 12, 7, 8, 59, 0), new DateTime(2026, 12, 8, 9, 1, 0));
Check(dueAllDay.Any(r => r.Title == "워크숍" && r.Body == "내일 종일" && r.At == new DateTime(2026, 12, 7, 9, 0, 0)), "종일 일정 하루 전 오전 9시 알림");
Check(dueAllDay.Any(r => r.Title == "워크숍" && r.Body == "오늘 종일" && r.At == new DateTime(2026, 12, 8, 9, 0, 0)), "종일 일정 당일 오전 9시 알림");
vs.Save(new EventItem { Title = "야간 작업", Start = new DateTime(2026, 12, 7, 22, 0, 0), End = new DateTime(2026, 12, 9, 2, 0, 0) });
var night = view.Build(D(2026, 12, 7), D(2026, 12, 9), today);
EventEntry Night(DateOnly d) => night[d].Events.First(e => e.Title == "야간 작업");
Eq("22:00", Night(D(2026, 12, 7)).TimeOn(D(2026, 12, 7)), "며칠 걸친 일정 첫날 시작 시각");
Eq("종일", Night(D(2026, 12, 8)).TimeOn(D(2026, 12, 8)), "며칠 걸친 일정 가운데 날");
Eq("~02:00", Night(D(2026, 12, 9)).TimeOn(D(2026, 12, 9)), "며칠 걸친 일정 끝날 끝 시각");
settings.HiddenCategoryIds.Add(CategoryItem.Work);
var scoped = new CalendarView(vs, null, settings).Build(today, today, today)[today];
Check(!scoped.Events.Any(e => e.Title == "회의1") && scoped.Events.Any(e => e.Title == "회의2"), "기기별 보기 범위(업무 숨김)");
Check(!scoped.Todos.Any(t => t.Item.Title == "밀린 일"), "숨긴 분류 할 일도 숨김");

// ───────────── 검색 ─────────────
Section("통합 검색(초성)");
settings.HiddenCategoryIds.Clear();
vs.Save(new DayMemoItem { Id = DayMemoItem.IdFor(today), Date = today, Text = "주간보고 {h:yellow}초안{/h} 정리" });
vs.Save(new NoteItem { Text = "[ ] 고결 특허 목록 확인" });
Check(SearchEngine.Search("주간보고", vs, null, settings).Any(h => h.Kind == "메모"), "글자 검색");
Check(SearchEngine.Search("ㅈㄱㅂㄱ", vs, null, settings).Any(h => h.Kind == "메모"), "초성 검색");
Check(SearchEngine.Search("특허", vs, null, settings).Any(h => h.IsNote), "메모지 검색");
Check(SearchEngine.Search("회의", vs, null, settings).Count >= 2, "일정 검색");
Check(Hangul.Matches("투자 심의 위원회", "투자심의"), "띄어쓰기 무시");

// ───────────── 구글 캘린더 양쪽 맞추기 (가짜 구글 서버) ─────────────
Section("구글 캘린더 양쪽 맞추기(가짜 구글)");
{
    var gdir = Path.Combine(Path.GetTempPath(), "fc-gtest-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(gdir);
    var fg = new FakeGoogle();
    var gset = new DeviceSettings();
    gset.GoogleAccounts.Add(new GoogleAccountInfo
    {
        Email = "me@x.kr", RefreshTokenProtected = "refresh",
        Calendars = { new GoogleCalendarInfo { Id = "me@x.kr", Name = "내 캘린더", Primary = true, AccessRole = "owner" } },
    });
    var gs = new FeatherCalendar.Core.Google.GoogleService(new HttpClient(fg), gset, () => { }, new PlainProtector(), gdir,
        new FeatherCalendar.Core.Google.GoogleClientConfig("test.apps.googleusercontent.com", "test-secret-0123456789"));
    var g0 = DateOnly.FromDateTime(DateTime.Today);
    var gct = CancellationToken.None;
    fg.Put("a1", "주간회의", g0.ToDateTime(new TimeOnly(9, 0)), g0.ToDateTime(new TimeOnly(10, 0)));
    await gs.RefreshRangeAsync(g0, g0.AddDays(30), TimeSpan.Zero, gct);
    List<string> Titles() => gs.EventsBetween(g0.AddDays(-1), g0.AddDays(40)).Select(e => e.Summary).OrderBy(x => x).ToList();
    Eq("주간회의", string.Join(",", Titles()), "구글: 처음 받기");

    // 구글(휴대폰·웹)에서 고치고·넣고 → 바뀐 것만 받기
    int listsBefore = fg.ListCalls;
    fg.Put("a1", "주간회의 (장소 변경)", g0.ToDateTime(new TimeOnly(9, 0)), g0.ToDateTime(new TimeOnly(10, 0)));
    fg.Put("b2", "투자심의", g0.AddDays(2).ToDateTime(new TimeOnly(15, 0)), g0.AddDays(2).ToDateTime(new TimeOnly(17, 0)));
    int changedEvents = 0;
    gs.Changed += () => changedEvents++;
    await gs.PollChangesAsync(gct);
    Eq("주간회의 (장소 변경),투자심의", string.Join(",", Titles()), "구글: 저쪽에서 고치고 넣은 일정이 바로 들어옴");
    Check(fg.LastQuery.Contains("updatedMin=") && fg.LastQuery.Contains("showDeleted=true"), "구글: 바뀐 것만 묻기 (updatedMin·지운 것 포함)");
    Eq(1, fg.ListCalls - listsBefore, "구글: 달력 하나에 요청 한 번");
    Check(changedEvents >= 1, "구글: 바뀌면 달력 다시 그리기 알림");

    // 바뀐 게 없으면 다시 그리지 않음 (가볍게)
    changedEvents = 0;
    await gs.PollChangesAsync(gct);
    Eq(0, changedEvents, "구글: 바뀐 게 없으면 다시 그리지 않음");

    // 구글에서 지움 → 여기서도 사라짐
    fg.Cancel("b2");
    await gs.PollChangesAsync(gct);
    Eq("주간회의 (장소 변경)", string.Join(",", Titles()), "구글: 저쪽에서 지운 일정이 여기서도 사라짐");

    // 여기서 넣음 → 구글에 들어감
    var made = await gs.CreateAsync("me@x.kr", "me@x.kr", new FeatherCalendar.Core.Google.GoogleEventDraft
    {
        Summary = "팀 점심", Start = g0.AddDays(1).ToDateTime(new TimeOnly(12, 0)), End = g0.AddDays(1).ToDateTime(new TimeOnly(13, 0)),
    }, gct);
    Check(made is { Pending: false } && fg.Has(made.EventId, "팀 점심"), "구글: 여기서 넣은 일정이 구글에 들어감");

    // 반복 일정: 처음엔 한 건(원본) → 날마다 나뉜 일정이 오면 원본은 빠짐 (겹쳐 보이지 않게)
    var grep1 = await gs.CreateAsync("me@x.kr", "me@x.kr", new FeatherCalendar.Core.Google.GoogleEventDraft
    {
        Summary = "스탠드업", Start = g0.ToDateTime(new TimeOnly(8, 30)), End = g0.ToDateTime(new TimeOnly(8, 45)),
        Recurrence = new Recurrence { Kind = RepeatKind.Daily, Count = 3 },
    }, gct);
    Check(fg.LastInsertRecurrence?.StartsWith("RRULE:FREQ=DAILY") == true, "구글: 반복 규칙을 함께 보냄");
    await gs.PollChangesAsync(gct);
    var stand = gs.EventsBetween(g0.AddDays(-1), g0.AddDays(40)).Where(e => e.Summary == "스탠드업").ToList();
    Check(stand.Count == 3 && stand.All(e => e.RecurringEventId == grep1!.EventId), $"구글: 반복 일정은 날마다 한 건씩 (원본 빠짐) — {stand.Count}건");

    // 인터넷이 없을 때 넣은 것 → 올라가면 새 키로 바뀜 알림 (형광펜·메모 옮겨 달기)
    fg.Down = true;
    string? oldKey = null, newKey = null;
    gs.KeyReplaced += (o, n) => { oldKey = o; newKey = n; };
    var off = await gs.CreateAsync("me@x.kr", "me@x.kr", new FeatherCalendar.Core.Google.GoogleEventDraft
    {
        Summary = "오프라인 일정", Start = g0.AddDays(3).ToDateTime(new TimeOnly(10, 0)), End = g0.AddDays(3).ToDateTime(new TimeOnly(11, 0)),
    }, gct);
    Check(off is { Pending: true } && gs.PendingCount == 1, "구글: 인터넷이 없으면 올리기 대기");
    fg.Down = false;
    await gs.PollChangesAsync(gct);
    Check(gs.PendingCount == 0 && oldKey == off!.Key && newKey != null && newKey != oldKey && fg.Has(newKey.Split('|')[2], "오프라인 일정"),
        "구글: 인터넷이 돌아오면 올라가고 새 키를 알려 줌");
    gs.Flush();
    try { Directory.Delete(gdir, true); } catch { }
}

// ───────────── 네이버 캘린더 (iCalendar · CalDAV) ─────────────
Section("네이버 캘린더: iCalendar 읽기·쓰기");
{
    // 접힌 줄·이스케이프·따옴표 매개변수
    var icsText = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:a1\r\nSUMMARY:회의\\, 보고\\; 정리\\n둘째 줄\r\nDESCRIPTION:긴 설명이 이어\r\n 지는 줄\r\nX-NAVER-STICKER;X-P=\"a:b;c\":5\r\nDTSTART;TZID=Asia/Seoul:20261210T100000\r\nDTEND;TZID=Asia/Seoul:20261210T113000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
    var root = FeatherCalendar.Core.Naver.Ics.Parse(icsText)!;
    var ve = root.Kids("VEVENT").Single();
    Eq("회의, 보고; 정리\n둘째 줄", ve.Text("SUMMARY"), "ICS: 이스케이프 풀기");
    Eq("긴 설명이 이어지는 줄", ve.Text("DESCRIPTION"), "ICS: 접힌 줄 잇기");
    Eq("a:b;c", ve.Get("X-NAVER-STICKER")!.Param("X-P"), "ICS: 따옴표 안의 : ; 는 그대로");
    var again = FeatherCalendar.Core.Naver.Ics.Parse(FeatherCalendar.Core.Naver.Ics.Serialize(root))!;
    Eq("회의, 보고; 정리\n둘째 줄", again.Kids("VEVENT").Single().Text("SUMMARY"), "ICS: 다시 써도 같음");
    Check(again.Kids("VEVENT").Single().Get("X-NAVER-STICKER") != null, "ICS: 모르는 줄(네이버 스티커 등)도 그대로 남김");
    var longLine = new IcsComponentFactory().Long();
    Check(FeatherCalendar.Core.Naver.Ics.Serialize(longLine).Split("\r\n").All(l => System.Text.Encoding.UTF8.GetByteCount(l) <= 75), "ICS: 75바이트마다 접기 (한글 안 깨짐)");
    Eq(new string('가', 80), FeatherCalendar.Core.Naver.Ics.Parse(FeatherCalendar.Core.Naver.Ics.Serialize(longLine))!.Text("SUMMARY"), "ICS: 접은 한글 줄 다시 읽기");

    var seoul = FeatherCalendar.Core.Naver.Ics.FindZone("Asia/Seoul")!;
    var want = TimeZoneInfo.ConvertTime(new DateTime(2026, 12, 10, 10, 0, 0), seoul, TimeZoneInfo.Local);
    Eq(want, FeatherCalendar.Core.Naver.Ics.ReadDate(ve.Get("DTSTART"))!.Value.Local, "ICS: 서울 시각 → 이 PC 시각");
    Eq(true, FeatherCalendar.Core.Naver.Ics.ReadDate("20261225", "DATE", null)!.Value.AllDay, "ICS: 종일 날짜");
    Eq(TimeZoneInfo.ConvertTimeFromUtc(new DateTime(2026, 12, 10, 1, 0, 0, DateTimeKind.Utc), TimeZoneInfo.Local),
        FeatherCalendar.Core.Naver.Ics.ReadDate("20261210T010000Z", null, null)!.Value.Local, "ICS: UTC 시각");
    Eq(-10, FeatherCalendar.Core.Naver.Ics.DurationMinutes("-PT10M"), "ICS: 알림 10분 전");
    Eq(-1440 - 90, FeatherCalendar.Core.Naver.Ics.DurationMinutes("-P1DT1H30M"), "ICS: 알림 하루 1시간 30분 전");
    Eq("-PT1H30M", FeatherCalendar.Core.Naver.Ics.MinutesToTrigger(90), "ICS: 90분 전 쓰기");
    Eq("-P1D", FeatherCalendar.Core.Naver.Ics.MinutesToTrigger(1440), "ICS: 하루 전 쓰기");

    var st = new DateTime(2026, 12, 9, 10, 0, 0); // 수요일
    Recurrence? R(string rule) => FeatherCalendar.Core.Naver.Ics.ParseRrule(rule, st);
    Eq(RepeatKind.Weekdays, R("FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR")!.Kind, "RRULE: 평일");
    var wk = R("FREQ=WEEKLY;INTERVAL=2;BYDAY=WE,FR;UNTIL=20270301T145959Z")!;
    Check(wk.Kind == RepeatKind.Weekly && wk.Interval == 2 && wk.Days!.SequenceEqual(new[] { DayOfWeek.Wednesday, DayOfWeek.Friday }) && wk.Until != null, "RRULE: 격주 수·금 + 끝나는 날");
    Eq(-1, R("FREQ=MONTHLY;BYMONTHDAY=-1")!.MonthDay, "RRULE: 매월 말일");
    Eq(2, R("FREQ=MONTHLY;BYDAY=2WE")!.WeekOfMonth, "RRULE: 매월 둘째 수요일");
    Eq(-1, R("FREQ=MONTHLY;BYDAY=WE;BYSETPOS=-1")!.WeekOfMonth, "RRULE: 매월 마지막 수요일 (BYSETPOS)");
    Eq(5, R("FREQ=DAILY;COUNT=5")!.Count, "RRULE: 5번");
    Check(R("FREQ=HOURLY") == null && R("FREQ=MONTHLY;BYDAY=2MO") == null && R("FREQ=YEARLY;BYMONTH=3") == null, "RRULE: 깃털이 못 나타내는 규칙은 null (첫 일정만 보임)");
    // 깃털 → RRULE → 깃털 되돌리기
    foreach (var key in new[] { "daily", "weekdays", "weekly", "monthly", "yearly" })
    {
        var orig = RecurrencePresets.Build(key, DateOnly.FromDateTime(st), null, null, null)!;
        var rule = FeatherCalendar.Core.Google.GoogleRrule.From(orig, DateOnly.FromDateTime(st))!;
        var back = R(rule[6..]);
        Check(back != null && back.Kind == orig.Kind && back.Occurrences(DateOnly.FromDateTime(st), D(2026, 12, 1), D(2027, 6, 30)).SequenceEqual(orig.Occurrences(DateOnly.FromDateTime(st), D(2026, 12, 1), D(2027, 6, 30))),
            $"RRULE: {key} 되돌려도 같은 날짜");
    }
}

Section("네이버 캘린더 양쪽 맞추기(가짜 CalDAV 서버)");
{
    var ndir = Path.Combine(Path.GetTempPath(), "fc-ntest-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(ndir);
    var fn = new FakeCalDav();
    var nset = new DeviceSettings();
    var problems = new List<string>();
    var ns = new FeatherCalendar.Core.Google.GoogleService(new HttpClient(fn), nset, () => { }, new PlainProtector(), ndir,
        new FeatherCalendar.Core.Google.GoogleClientConfig("test.apps.googleusercontent.com", "test-secret-0123456789"))
    { NaverBaseUrl = "https://caldav.test" };
    ns.Problem += m => problems.Add(m);
    var nct = CancellationToken.None;
    var n0 = DateOnly.FromDateTime(DateTime.Today);
    string Seoul(DateOnly d, int h, int m) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + $"T{h:00}{m:00}00";
    DateTime SeoulLocal(DateOnly d, int h, int m) => TimeZoneInfo.ConvertTime(d.ToDateTime(new TimeOnly(h, m)), FeatherCalendar.Core.Naver.Ics.FindZone("Asia/Seoul")!, TimeZoneInfo.Local);

    // 네이버에 미리 있던 일정: 보통 일정(스티커 포함) · 종일 · 매주 반복(빠진 날 + 옮긴 날)
    fn.Seed("ev1.ics", $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:ev1\r\nSUMMARY:투자심의\r\nX-NAVER-STICKER:7\r\nDTSTART;TZID=Asia/Seoul:{Seoul(n0.AddDays(1), 14, 0)}\r\nDTEND;TZID=Asia/Seoul:{Seoul(n0.AddDays(1), 15, 0)}\r\nBEGIN:VALARM\r\nACTION:DISPLAY\r\nTRIGGER:-PT30M\r\nEND:VALARM\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
    fn.Seed("ev2.ics", $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:ev2\r\nSUMMARY:창립기념일\r\nDTSTART;VALUE=DATE:{n0.AddDays(3):yyyyMMdd}\r\nDTEND;VALUE=DATE:{n0.AddDays(4):yyyyMMdd}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
    fn.Seed("ev3.ics", $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:ev3\r\nSUMMARY:주간회의\r\nDTSTART;TZID=Asia/Seoul:{Seoul(n0, 9, 0)}\r\nDTEND;TZID=Asia/Seoul:{Seoul(n0, 10, 0)}\r\nRRULE:FREQ=WEEKLY;COUNT=4\r\nEXDATE;TZID=Asia/Seoul:{Seoul(n0.AddDays(7), 9, 0)}\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nUID:ev3\r\nRECURRENCE-ID;TZID=Asia/Seoul:{Seoul(n0.AddDays(14), 9, 0)}\r\nSUMMARY:주간회의 (장소 변경)\r\nDTSTART;TZID=Asia/Seoul:{Seoul(n0.AddDays(14), 11, 0)}\r\nDTEND;TZID=Asia/Seoul:{Seoul(n0.AddDays(14), 12, 0)}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");

    // 연결: 틀린 비밀번호 → 알아듣기 쉬운 안내 / 맞으면 일정 달력만 (할 일 목록은 뺌)
    string? wrong = null;
    try { await ns.ConnectNaverAsync("tester", "wrong", nct); } catch (FeatherCalendar.Core.Google.GoogleAuthException ex) { wrong = ex.Message; }
    Check(wrong != null && wrong.Contains("애플리케이션 비밀번호"), "네이버: 틀린 비밀번호면 애플리케이션 비밀번호 안내");
    var nacc = await ns.ConnectNaverAsync("tester@naver.com", "abcd efgh ijkl", nct);
    Check(nacc.IsNaver && nacc.Email == "naver:tester" && nacc.Calendars.Count == 1 && nacc.Calendars[0].Name == "내 캘린더" && nacc.Calendars[0].Primary && nacc.Calendars[0].CanWrite,
        "네이버: 연결 — '@naver.com'·띄어쓰기 정리, 일정 달력만, 기본 달력");
    var cal = nacc.Calendars[0];

    await ns.RefreshRangeAsync(n0, n0.AddDays(30), TimeSpan.Zero, nct);
    List<FeatherCalendar.Core.Google.GoogleEvent> All() => ns.EventsBetween(n0.AddDays(-1), n0.AddDays(40));
    var e1 = All().Single(e => e.EventId == "ev1");
    Check(e1.Summary == "투자심의" && e1.Start == SeoulLocal(n0.AddDays(1), 14, 0) && e1.Reminders.SequenceEqual(new[] { 30 }) && e1.Href!.EndsWith("ev1.ics"),
        "네이버: 받기 — 제목·시각·알림·파일 주소");
    Check(All().Single(e => e.EventId == "ev2").AllDay, "네이버: 종일 일정");
    var nWeekly = All().Where(e => e.RecurringEventId == "ev3").OrderBy(e => e.Start).ToList();
    Check(nWeekly.Count == 3 && nWeekly[1].Summary == "주간회의 (장소 변경)" && nWeekly[1].Start == SeoulLocal(n0.AddDays(14), 11, 0) && nWeekly.All(w => w.StartDate != n0.AddDays(7)),
        $"네이버: 반복 펼치기 — 빠진 날 빼고, 옮긴 날 반영 ({nWeekly.Count}건)");

    // 바뀐 게 없으면 표시만 묻고 끝
    int reports = fn.Reports;
    await ns.PollChangesAsync(nct);
    Eq(reports, fn.Reports, "네이버: 바뀐 게 없으면 일정 목록을 다시 받지 않음");

    // 네이버(휴대폰)에서 고치고 지움 → 반영
    fn.Edit("ev1.ics", t => t.Replace("SUMMARY:투자심의", "SUMMARY:투자심의위원회"));
    fn.Remove("ev2.ics");
    await ns.PollChangesAsync(nct);
    Check(All().Any(e => e.Summary == "투자심의위원회") && All().All(e => e.EventId != "ev2"), "네이버: 저쪽에서 고치고 지운 것이 들어옴");

    // 여기서 넣기
    var made = await ns.CreateAsync(nacc.Email, cal.Id, new FeatherCalendar.Core.Google.GoogleEventDraft
    {
        Summary = "팀 점심, 회식", Location = "본관 1층", Start = n0.AddDays(2).ToDateTime(new TimeOnly(12, 0)), End = n0.AddDays(2).ToDateTime(new TimeOnly(13, 0)),
        Reminders = new() { 10 },
    }, nct);
    var putIcs = fn.Body(made!.Href!);
    var putRoot = FeatherCalendar.Core.Naver.Ics.Parse(putIcs)!;
    var putEv = putRoot.Kids("VEVENT").Single();
    Check(!made.Pending && putEv.Text("SUMMARY") == "팀 점심, 회식" && putEv.Text("LOCATION") == "본관 1층" && putEv.Kids("VALARM").Single().Get("TRIGGER")!.Value == "-PT10M"
          && (putEv.Get("DTSTART")!.Param("TZID") == null || putRoot.Kids("VTIMEZONE").Any()),
        "네이버: 여기서 넣은 일정이 네이버에 들어감 (제목·장소·알림·시간대)");
    Eq(made.Start, FeatherCalendar.Core.Naver.Ics.ReadDate(putEv.Get("DTSTART"))!.Value.Local, "네이버: 넣은 시각 그대로");

    // 반복 일정 넣기 → 날마다 바로 보임
    var nRep = await ns.CreateAsync(nacc.Email, cal.Id, new FeatherCalendar.Core.Google.GoogleEventDraft
    {
        Summary = "스탠드업", Start = n0.ToDateTime(new TimeOnly(8, 30)), End = n0.ToDateTime(new TimeOnly(8, 45)),
        Recurrence = new Recurrence { Kind = RepeatKind.Daily, Count = 3 },
    }, nct);
    Eq(3, All().Count(e => e.Summary == "스탠드업"), "네이버: 반복 일정 넣으면 날마다 바로 보임");

    // 고치기 (모르는 줄은 남김)
    var e1n = All().Single(e => e.EventId == "ev1");
    await ns.UpdateAsync(e1n, new FeatherCalendar.Core.Google.GoogleEventDraft { Summary = "투자심의(확정)", Start = e1n.Start, End = e1n.End.AddMinutes(30) }, false, nct);
    var ev1Ics = FeatherCalendar.Core.Naver.Ics.Parse(fn.Body("ev1.ics"))!.Kids("VEVENT").Single();
    Check(ev1Ics.Text("SUMMARY") == "투자심의(확정)" && ev1Ics.Get("X-NAVER-STICKER") != null && ev1Ics.Get("SEQUENCE") != null, "네이버: 고치기 — 스티커 같은 네이버 정보는 남김");

    // 반복 중 그날만 고치기·지우기
    var third = All().Where(e => e.Summary == "스탠드업").OrderBy(e => e.Start).ToList();
    var lateStart = third[1].Start.AddHours(1);
    await ns.UpdateAsync(third[1], new FeatherCalendar.Core.Google.GoogleEventDraft { Summary = "스탠드업(이날만 늦게)", Start = lateStart, End = third[1].End.AddHours(1) }, false, nct);
    await ns.DeleteAsync(third[2], nct);
    var repRoot = FeatherCalendar.Core.Naver.Ics.Parse(fn.Body(nRep!.Href!))!;
    Check(repRoot.Kids("VEVENT").Count() == 2 && repRoot.Kids("VEVENT").Any(v => v.Get("RECURRENCE-ID") != null) && repRoot.Kids("VEVENT").First().Get("EXDATE") != null,
        "네이버: 그날만 고치기(떼어 낸 일정)·그날만 지우기(빠진 날)");
    var stand = All().Where(e => e.Summary.StartsWith("스탠드업")).OrderBy(e => e.Start).ToList();
    Check(stand.Count == 2 && stand[1].Summary == "스탠드업(이날만 늦게)" && stand[1].Start == lateStart, "네이버: 그날만 바뀐 것이 바로 보임");

    // 그사이 네이버에서 바뀌었으면(412) 새로 받아 한 번 더
    fn.FailNextPutWith412 = true;
    var e1c = All().Single(e => e.EventId == "ev1");
    await ns.UpdateAsync(e1c, new FeatherCalendar.Core.Google.GoogleEventDraft { Summary = "투자심의(재확정)", Start = e1c.Start, End = e1c.End }, false, nct);
    Eq("투자심의(재확정)", FeatherCalendar.Core.Naver.Ics.Parse(fn.Body("ev1.ics"))!.Kids("VEVENT").Single().Text("SUMMARY"), "네이버: 겹쳐 고쳐짐(412)이면 다시 받아 한 번 더");

    // 통째로 지우기
    await ns.DeleteAsync(All().Single(e => e.Summary == "팀 점심, 회식"), nct);
    Check(!fn.Has(made.Href!) && ns.PendingCount == 0, "네이버: 지우기");

    // 일정 내용을 따로 주는 서버(모아 받기)
    fn.OmitDataInQuery = true;
    await ns.RefreshRangeAsync(n0, n0.AddDays(30), TimeSpan.Zero, nct);
    Check(All().Any(e => e.Summary == "투자심의(재확정)"), "네이버: 목록에 내용이 없으면 모아 받기로 받음");
    fn.OmitDataInQuery = false;

    // 비밀번호가 바뀌면 다시 연결 안내 (계속 두드리지 않음)
    fn.Password = "changed";
    fn.Edit("ev1.ics", t => t.Replace("투자심의(재확정)", "x"));
    await ns.PollChangesAsync(nct);
    Check(nacc.NeedsReconnect && problems.Any(p => p.Contains("tester@naver.com")), "네이버: 비밀번호가 바뀌면 다시 연결 안내");

    ns.Flush();
    try { Directory.Delete(ndir, true); } catch { }
}

try { Directory.Delete(tmp, true); } catch { }

Console.WriteLine();
Console.WriteLine($"통과 {pass} · 실패 {fail}");
if (fail > 0)
{
    Console.WriteLine("실패 목록:");
    foreach (var f in failures) Console.WriteLine(" - " + f);
}
return fail == 0 ? 0 : 1;

/// <summary>시험용 가짜 서버 (Firestore와 같은 규칙: 서버 시각·버전 조건부 쓰기)</summary>
sealed class FakeRemote : ISyncRemote
{
    private readonly Dictionary<(string, string), RemoteDoc> _docs = new();
    private long _tick = 1_000_000;
    private DateTime Now() => new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(_tick++);

    public IEnumerable<string> AllData() => _docs.Values.Select(d => d.Data);

    public Task<IReadOnlyList<RemoteDoc>> PullSinceAsync(string space, DateTime? since, CancellationToken ct)
    {
        var s = since ?? DateTime.MinValue;
        IReadOnlyList<RemoteDoc> r = _docs.Where(kv => kv.Key.Item1 == space && kv.Value.ServerTimeUtc >= s)
            .Select(kv => kv.Value).OrderBy(d => d.ServerTimeUtc).ToList();
        return Task.FromResult(r);
    }

    public Task<IReadOnlyList<PushResult>> PushAsync(string space, IReadOnlyList<PushDoc> docs, CancellationToken ct)
    {
        var res = new List<PushResult>();
        foreach (var d in docs)
        {
            _docs.TryGetValue((space, d.Id), out var cur);
            bool ok = d.PreconditionUpdateTime == null ? cur == null : cur != null && cur.UpdateTime == d.PreconditionUpdateTime;
            if (!ok) { res.Add(new PushResult(d.Id, false, null, true, "precondition")); continue; }
            var now = Now();
            var ut = now.ToString("o");
            _docs[(space, d.Id)] = new RemoteDoc(d.Id, d.Data, ut, now, d.Deleted, d.Device);
            res.Add(new PushResult(d.Id, true, ut, false, null));
        }
        return Task.FromResult<IReadOnlyList<PushResult>>(res);
    }

    public Task<RemoteDoc?> GetAsync(string space, string id, CancellationToken ct) =>
        Task.FromResult(_docs.TryGetValue((space, id), out var d) ? d : null);
}

sealed class PlainProtector : ISecretProtector
{
    public string Protect(string plain) => plain;
    public string? Unprotect(string protectedText) => protectedText;
}

/// <summary>시험용 가짜 구글 캘린더 서버 (토큰 · 일정 목록 · 바뀐 것만 · 넣기). 반복 일정은 날마다 한 건씩 펼쳐서 돌려줌</summary>
sealed class FakeGoogle : HttpMessageHandler
{
    private sealed class Ev
    {
        public string Id = "", Summary = "", Status = "confirmed";
        public string? RecurringId;
        public DateTime Start, End, UpdatedUtc;
    }
    private readonly Dictionary<string, Ev> _ev = new();
    private int _n;
    public int ListCalls;
    public string LastQuery = "";
    public string? LastInsertRecurrence;
    public bool Down;

    public void Put(string id, string summary, DateTime start, DateTime end, string? recurringId = null)
    {
        lock (_ev) _ev[id] = new Ev { Id = id, Summary = summary, Start = start, End = end, RecurringId = recurringId, UpdatedUtc = DateTime.UtcNow };
    }
    public void Cancel(string id) { lock (_ev) { _ev[id].Status = "cancelled"; _ev[id].UpdatedUtc = DateTime.UtcNow; } }
    public bool Has(string id, string summary) { lock (_ev) return _ev.TryGetValue(id, out var e) && e.Summary == summary && e.Status == "confirmed"; }

    private static string Iso(DateTime local) =>
        new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local.GetUtcOffset(local)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static System.Text.Json.Nodes.JsonObject Json(Ev e) => new()
    {
        ["id"] = e.Id, ["status"] = e.Status, ["summary"] = e.Summary,
        ["recurringEventId"] = e.RecurringId,
        ["start"] = new System.Text.Json.Nodes.JsonObject { ["dateTime"] = Iso(e.Start) },
        ["end"] = new System.Text.Json.Nodes.JsonObject { ["dateTime"] = Iso(e.End) },
        ["updated"] = e.UpdatedUtc.ToString("o", CultureInfo.InvariantCulture),
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (Down) throw new HttpRequestException("인터넷 없음 (시험)");
        var url = req.RequestUri!;
        string body = req.Content != null ? await req.Content.ReadAsStringAsync(ct) : "";
        HttpResponseMessage Ok(string json) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        if (url.Host == "oauth2.googleapis.com") return Ok("{\"access_token\":\"t\",\"expires_in\":3600}");
        if (req.Method == HttpMethod.Get && url.AbsolutePath.EndsWith("/events"))
        {
            ListCalls++;
            LastQuery = url.Query;
            var q = System.Web.HttpUtility.ParseQueryString(url.Query);
            DateTime? since = q["updatedMin"] is string um ? DateTime.Parse(um, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal) : null;
            var items = new System.Text.Json.Nodes.JsonArray();
            lock (_ev)
                foreach (var e in _ev.Values)
                {
                    if (since != null ? e.UpdatedUtc < since : e.Status == "cancelled") continue;
                    if (e.RecurringId == null && _ev.Values.Any(x => x.RecurringId == e.Id)) continue; // 펼친 반복의 원본은 안 줌
                    items.Add(Json(e));
                }
            return Ok(new System.Text.Json.Nodes.JsonObject { ["items"] = items }.ToJsonString());
        }
        if (req.Method == HttpMethod.Post && url.AbsolutePath.EndsWith("/events"))
        {
            var j = System.Text.Json.Nodes.JsonNode.Parse(body)!;
            var id = "n" + (++_n);
            var start = DateTimeOffset.Parse((string)j["start"]!["dateTime"]!, CultureInfo.InvariantCulture).LocalDateTime;
            var end = DateTimeOffset.Parse((string)j["end"]!["dateTime"]!, CultureInfo.InvariantCulture).LocalDateTime;
            Put(id, (string)j["summary"]!, start, end);
            var rule = (j["recurrence"] as System.Text.Json.Nodes.JsonArray)?.Select(x => (string?)x).FirstOrDefault();
            if (rule != null)
            {
                LastInsertRecurrence = rule;
                // 하루씩 3번 (COUNT=3) 펼침
                for (int i = 0; i < 3; i++)
                    Put($"{id}_{start.AddDays(i):yyyyMMdd'T'HHmmss}", (string)j["summary"]!, start.AddDays(i), end.AddDays(i), id);
            }
            Ev made;
            lock (_ev) made = _ev[id];
            var res = Json(made);
            if (rule != null) res["recurrence"] = new System.Text.Json.Nodes.JsonArray(rule);
            return Ok(res.ToJsonString());
        }
        return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent("{}") };
    }
}

/// <summary>시험용: 아주 긴 한글 제목 하나짜리 묶음</summary>
sealed class IcsComponentFactory
{
    public FeatherCalendar.Core.Naver.IcsComponent Long()
    {
        var c = new FeatherCalendar.Core.Naver.IcsComponent { Name = "VEVENT" };
        c.SetText("SUMMARY", new string('가', 80));
        return c;
    }
}

/// <summary>시험용 가짜 네이버 CalDAV 서버 (로그인·달력 찾기·바뀜 표시·조회·모아 받기·넣기·고치기·지우기)</summary>
sealed class FakeCalDav : HttpMessageHandler
{
    private const string Cal = "/caldav/tester/calendar/111/";
    private const string Todo = "/caldav/tester/calendar/222/";
    private readonly Dictionary<string, (string Ics, int Ver)> _res = new();
    private int _ctag = 1;
    public string User = "tester";
    public string Password = "abcdefghijkl";
    public int Reports;
    public bool OmitDataInQuery;
    public bool FailNextPutWith412;

    public void Seed(string name, string ics) { lock (_res) { _res[Cal + name] = (ics, 1); _ctag++; } }
    public void Edit(string name, Func<string, string> f)
    {
        lock (_res) { var href = name.StartsWith('/') ? name : Cal + name; var r = _res[href]; _res[href] = (f(r.Ics), r.Ver + 1); _ctag++; }
    }
    public void Remove(string name) { lock (_res) { _res.Remove(Cal + name); _ctag++; } }
    public string Body(string hrefOrName) { lock (_res) return _res[hrefOrName.StartsWith('/') ? hrefOrName : Cal + hrefOrName].Ics; }
    public bool Has(string href) { lock (_res) return _res.ContainsKey(href); }

    private static HttpResponseMessage Xml(int code, string xml) => new((System.Net.HttpStatusCode)code)
    { Content = new StringContent(xml, System.Text.Encoding.UTF8, "application/xml") };

    private static string Esc(string s) => System.Security.SecurityElement.Escape(s)!;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var auth = req.Headers.Authorization;
        var expect = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{User}:{Password}"));
        if (auth?.Scheme != "Basic" || auth.Parameter != expect) return new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized);
        var path = req.RequestUri!.AbsolutePath;
        var body = req.Content != null ? await req.Content.ReadAsStringAsync(ct) : "";
        var m = req.Method.Method;
        lock (_res)
        {
            if (m == "PROPFIND" && path == "/principals/")
                return Xml(207, "<d:multistatus xmlns:d=\"DAV:\"><d:response><d:href>/principals/</d:href><d:propstat><d:prop><d:current-user-principal><d:href>/principals/users/tester/</d:href></d:current-user-principal></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response></d:multistatus>");
            if (m == "PROPFIND" && path == "/principals/users/tester/")
                return Xml(207, "<d:multistatus xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\"><d:response><d:href>/principals/users/tester/</d:href><d:propstat><d:prop><c:calendar-home-set><d:href>/caldav/tester/calendar/</d:href></c:calendar-home-set></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response></d:multistatus>");
            if (m == "PROPFIND" && path == "/caldav/tester/calendar/")
                return Xml(207, "<d:multistatus xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\" xmlns:cs=\"http://calendarserver.org/ns/\" xmlns:ap=\"http://apple.com/ns/ical/\">"
                    + "<d:response><d:href>/caldav/tester/calendar/</d:href><d:propstat><d:prop><d:resourcetype><d:collection/></d:resourcetype></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>"
                    + $"<d:response><d:href>{Cal}</d:href><d:propstat><d:prop><d:resourcetype><d:collection/><c:calendar/></d:resourcetype><d:displayname>내 캘린더</d:displayname><cs:getctag>{_ctag}</cs:getctag><ap:calendar-color>#2DB400FF</ap:calendar-color><c:supported-calendar-component-set><c:comp name=\"VEVENT\"/></c:supported-calendar-component-set><d:current-user-privilege-set><d:privilege><d:read/></d:privilege><d:privilege><d:write/></d:privilege></d:current-user-privilege-set></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>"
                    + $"<d:response><d:href>{Todo}</d:href><d:propstat><d:prop><d:resourcetype><d:collection/><c:calendar/></d:resourcetype><d:displayname>내 할 일</d:displayname><c:supported-calendar-component-set><c:comp name=\"VTODO\"/></c:supported-calendar-component-set></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>"
                    + "</d:multistatus>");
            if (m == "PROPFIND" && path == Cal)
                return Xml(207, $"<d:multistatus xmlns:d=\"DAV:\" xmlns:cs=\"http://calendarserver.org/ns/\"><d:response><d:href>{Cal}</d:href><d:propstat><d:prop><cs:getctag>{_ctag}</cs:getctag></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response></d:multistatus>");
            if (m == "REPORT" && path == Cal)
            {
                var sb = new System.Text.StringBuilder("<d:multistatus xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\">");
                IEnumerable<string> hrefs = body.Contains("calendar-multiget")
                    ? System.Text.RegularExpressions.Regex.Matches(body, "<d:href>(.*?)</d:href>").Select(x => System.Net.WebUtility.HtmlDecode(x.Groups[1].Value))
                    : _res.Keys.ToList();
                bool withData = body.Contains("calendar-multiget") || !OmitDataInQuery;
                if (!body.Contains("calendar-multiget")) Reports++;
                foreach (var h in hrefs)
                {
                    if (!_res.TryGetValue(h, out var r)) continue;
                    sb.Append($"<d:response><d:href>{Esc(h)}</d:href><d:propstat><d:prop><d:getetag>\"{r.Ver}\"</d:getetag>");
                    if (withData) sb.Append($"<c:calendar-data>{Esc(r.Ics)}</c:calendar-data>");
                    sb.Append("</d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>");
                }
                return Xml(207, sb.Append("</d:multistatus>").ToString());
            }
            if (m == "GET")
            {
                if (!_res.TryGetValue(path, out var r)) return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
                var res = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(r.Ics, System.Text.Encoding.UTF8, "text/calendar") };
                res.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue($"\"{r.Ver}\"");
                return res;
            }
            if (m == "PUT")
            {
                bool exists = _res.TryGetValue(path, out var r);
                if (req.Headers.TryGetValues("If-None-Match", out var inm) && inm.Contains("*") && exists) return new HttpResponseMessage(System.Net.HttpStatusCode.PreconditionFailed);
                if (FailNextPutWith412 && exists) { FailNextPutWith412 = false; _res[path] = (r.Ics, r.Ver + 1); _ctag++; return new HttpResponseMessage(System.Net.HttpStatusCode.PreconditionFailed); }
                if (req.Headers.TryGetValues("If-Match", out var im) && exists && im.First() != $"\"{r.Ver}\"") return new HttpResponseMessage(System.Net.HttpStatusCode.PreconditionFailed);
                if (FeatherCalendar.Core.Naver.Ics.Parse(body)?.Kids("VEVENT").Any() != true) return new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest);
                _res[path] = (body, exists ? r.Ver + 1 : 1);
                _ctag++;
                var res = new HttpResponseMessage(exists ? System.Net.HttpStatusCode.NoContent : System.Net.HttpStatusCode.Created);
                res.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue($"\"{_res[path].Ver}\"");
                return res;
            }
            if (m == "DELETE")
            {
                if (!_res.Remove(path)) return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
                _ctag++;
                return new HttpResponseMessage(System.Net.HttpStatusCode.NoContent);
            }
        }
        return new HttpResponseMessage(System.Net.HttpStatusCode.MethodNotAllowed);
    }
}
