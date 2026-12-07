using System.Text.Json;
using System.Windows.Threading;
using FeatherCalendar.App.Ui;
using FeatherCalendar.App.Windows;

namespace FeatherCalendar.App.Services;

/// <summary>일정·할 일·마감 단계 알림과 아침 요약. 울린 알림은 기록해서 다시 켜도 두 번 울리지 않음</summary>
internal sealed class ReminderService
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _timer;
    private readonly string _firedPath;
    private Dictionary<string, DateTime> _fired;
    private DateTime _lastCheck;
    private readonly Dictionary<string, DateTime> _snoozed = new();

    public ReminderService(AppHost host)
    {
        _host = host;
        _firedPath = Path.Combine(host.DataDir, "reminders-fired.json");
        _fired = SafeFile.ReadJson(_firedPath, t => JsonSerializer.Deserialize<Dictionary<string, DateTime>>(t, Json.Options)) ?? new();
        _lastCheck = DateTime.Now.AddMinutes(-2);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) => Check();
    }

    public void Start()
    {
        _timer.Start();
        _host.Dispatcher.BeginInvoke(new Action(Check), DispatcherPriority.ApplicationIdle);
    }

    private void Save()
    {
        var cutoff = DateTime.Now.AddDays(-3);
        foreach (var k in _fired.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList()) _fired.Remove(k);
        try { SafeFile.WriteAllText(_firedPath, JsonSerializer.Serialize(_fired, Json.Options)); } catch { }
    }

    private void Check()
    {
        try
        {
            var now = DateTime.Now;
            // 컴퓨터가 잠자다 깬 경우 최대 30분 전 알림까지만
            var from = _lastCheck < now.AddMinutes(-30) ? now.AddMinutes(-30) : _lastCheck;
            _lastCheck = now;
            bool changed = false;
            foreach (var r in _host.View.DueReminders(from, now))
            {
                if (_fired.ContainsKey(r.Key)) continue;
                _fired[r.Key] = now;
                changed = true;
                Fire(r);
            }
            foreach (var kv in _snoozed.Where(kv => kv.Value <= now).ToList())
            {
                _snoozed.Remove(kv.Key);
                var parts = kv.Key.Split('\u001f');
                if (parts.Length >= 3) ToastWindow.Show(parts[0], parts[1], () => _host.OpenRef(parts[2], DateOnly.FromDateTime(now), parts[2].Contains('|')), null, 30, _host.Settings.ReminderSound, Emo.Bell);
            }
            MorningSummary(now, ref changed);
            if (changed) Save();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("reminder: " + ex);
        }
    }

    private void Fire(ReminderDue r)
    {
        var actions = new List<ToastWindow.ToastAction>
        {
            new("열기", () => _host.OpenRef(r.Ref, r.Date, r.Kind == "google")),
        };
        if (r.Kind is "event" or "google" or "todo")
            actions.Add(new("5분 뒤 다시", () => _snoozed[$"{r.Title}\u001f{r.Body}\u001f{r.Ref}"] = DateTime.Now.AddMinutes(5)));
        if (_host.PrivacyActive)
            ToastWindow.Show("알림이 있어요", "가림 모드라 내용은 숨겼어요", () => _host.OpenRef(r.Ref, r.Date, r.Kind == "google"), actions, 30, _host.Settings.ReminderSound, Emo.Monkey);
        else
        {
            var icon = r.Kind switch { "deadline" => Emo.Alarm, "todo" => Emo.Check, _ => Emo.Bell };
            ToastWindow.Show(r.Title, r.Body, () => _host.OpenRef(r.Ref, r.Date, r.Kind == "google"), actions, r.Kind == "deadline" ? 60 : 30, _host.Settings.ReminderSound, icon);
        }
    }

    private void MorningSummary(DateTime now, ref bool changed)
    {
        if (!_host.Settings.TodoMorningSummary || now.Hour < 7) return;
        var key = $"morning|{now:yyyyMMdd}";
        if (_fired.ContainsKey(key)) return;
        // 발표·가림 모드 중에는 미뤘다가 풀린 뒤에 보여 줌 (일정 제목이 화면에 뜨지 않게)
        if (_host.PrivacyActive) return;
        _fired[key] = now;
        changed = true;
        var today = DateOnly.FromDateTime(now);
        var day = _host.View.Build(today, today, today).GetValueOrDefault(today);
        if (day == null) return;
        int events = day.Events.Count;
        int todos = day.Todos.Count(t => !t.Done && t.CarriedDays == 0);
        int carried = day.Todos.Count(t => t.CarriedDays > 0);
        var dl = _host.View.UpcomingDeadlines(today, 7).Where(d => d.DaysLeft >= 0).ToList();
        if (events + todos + carried + dl.Count == 0) return;
        // 한 줄에 하나씩 (긴 줄이 낱말 가운데서 끊기지 않게)
        var parts = new List<string>();
        if (events > 0) parts.Add($"일정 {events}개");
        if (todos > 0) parts.Add($"할 일 {todos}개");
        if (carried > 0) parts.Add($"밀린 할 일 {carried}개");
        var lines = new List<string>();
        if (parts.Count > 0) lines.Add("오늘 " + string.Join(" · ", parts));
        if (dl.Count > 0) lines.Add($"이번 주 마감 {dl.Count}개 · 가장 가까운 것 {dl[0].Label}");
        if (dl.Count > 0) lines.Add(dl[0].Title);
        ToastWindow.Show(now.Hour < 12 ? "좋은 아침이에요" : "오늘 요약", string.Join("\n", lines), () => _host.OpenDay(today), null, 20, false, now.Hour < 12 ? Emo.Sun : Emo.MascotHappy);
    }
}
