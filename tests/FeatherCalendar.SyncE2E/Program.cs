using FeatherCalendar.Core.Model;
using FeatherCalendar.Core.Store;
using FeatherCalendar.Core.Sync;

// 실제 동기화 서버(Firestore) 시험: 익명 계정 1개로 기기 두 대를 흉내 냄 (수동 실행 전용)
int fail = 0;
void Check(bool ok, string name) { Console.WriteLine((ok ? "  ✓ " : "  ✗ ") + name); if (!ok) fail++; }

using var http = new HttpClient();
var auth = new FirebaseAuthClient(http, FirebaseConfig.Default, null);
var remote = new FirestoreRemote(http, FirebaseConfig.Default, auth);
var code = SyncCrypto.NewCode();
var tmp = Path.Combine(Path.GetTempPath(), "fc-e2e-" + Guid.NewGuid().ToString("N")[..6]);
var a = new DataStore(Path.Combine(tmp, "a"), "e2e-a"); a.Load(); a.EnsureDefaults();
var b = new DataStore(Path.Combine(tmp, "b"), "e2e-b"); b.Load(); b.EnsureDefaults();
var ea = new SyncEngine(a, remote, new SyncCrypto(code));
var eb = new SyncEngine(b, remote, new SyncCrypto(code));
try
{
    var today = DateOnly.FromDateTime(DateTime.Today);
    var memo = new DayMemoItem { Id = DayMemoItem.IdFor(today), Date = today, Text = "시험 메모 {h:yellow}형광펜{/h}" };
    a.Save(memo);
    var todo = new TodoItem { Title = "시험 할 일", Date = today };
    a.Save(todo);
    var r1 = await ea.SyncOnceAsync(default);
    Check(r1 != null && r1.Pushed >= 5 && a.DirtyCount == 0, $"A 올리기 ({r1?.Pushed}건)");
    var r2 = await eb.SyncOnceAsync(default);
    Check(b.Get<DayMemoItem>(memo.Id)?.Text == memo.Text, $"B 받기 (받음 {r2?.Pulled}건)");
    Check(b.Live<CategoryItem>().Count == 3, "같은 기본 분류는 하나로 합쳐짐");
    var tb = (TodoItem)b.Get<TodoItem>(todo.Id)!.Clone(); tb.Done = true; b.Save(tb);
    await eb.SyncOnceAsync(default);
    await ea.SyncOnceAsync(default);
    Check(a.Get<TodoItem>(todo.Id)?.Done == true, "B에서 완료 → A에 반영");
    var ma = (DayMemoItem)a.Get<DayMemoItem>(memo.Id)!.Clone(); ma.Text = "A 수정"; a.Save(ma);
    await Task.Delay(50);
    var mb = (DayMemoItem)b.Get<DayMemoItem>(memo.Id)!.Clone(); mb.Text = "B 수정(나중)"; b.Save(mb);
    await ea.SyncOnceAsync(default);
    var rc = await eb.SyncOnceAsync(default);
    await ea.SyncOnceAsync(default);
    Check(a.Get<DayMemoItem>(memo.Id)?.Text == "B 수정(나중)" && b.Get<DayMemoItem>(memo.Id)?.Text == "B 수정(나중)", "동시 수정 → 나중 것으로 맞춰짐");
    Check(rc!.Conflicts.Count == 1 && b.HistoryOf(memo.Id).Any(h => h.Reason == "conflict"), "밀린 내용은 변경 이력에");
    a.Delete(todo.Id);
    await ea.SyncOnceAsync(default);
    await eb.SyncOnceAsync(default);
    Check(b.Get<TodoItem>(todo.Id) == null, "지우기 전파");
    var raw = await remote.GetAsync(new SyncCrypto(code).SpaceId, memo.Id, default);
    Check(raw != null && !raw.Data.Contains("수정") && !raw.Data.Contains("형광펜"), "서버에는 암호문만");
}
catch (Exception ex)
{
    Console.WriteLine("오류: " + ex);
    fail++;
}
Console.WriteLine(fail == 0 ? "실서버 동기화 시험 통과" : $"실패 {fail}건");
return fail == 0 ? 0 : 1;
