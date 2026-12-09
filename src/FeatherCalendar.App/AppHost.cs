using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Windows.Threading;
using FeatherCalendar.App.Native;
using FeatherCalendar.App.Services;
using FeatherCalendar.App.Ui;
using FeatherCalendar.App.Windows;
using Microsoft.Win32;

namespace FeatherCalendar.App;

/// <summary>깃털 캘린더 전체를 묶는 곳 — 자료·구글·동기화·알림·창</summary>
internal sealed class AppHost
{
    public static AppHost Current { get; private set; } = null!;
    public static string Version { get; } =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.1";

    private readonly object _settingsGate = new();
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _clockTimer;
    private DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    private bool _autoPrivacy;
    private HotkeyManager? _hotkeys;
    private TrayIcon? _tray;

    public AppHost(string dataDir)
    {
        Current = this;
        DataDir = dataDir;
        Directory.CreateDirectory(dataDir);
        Diagnostics.LogPath = Path.Combine(dataDir, "log.txt");
        Dispatcher = Dispatcher.CurrentDispatcher;
        Settings = DeviceSettings.Load(dataDir);
        Protector = new DpapiProtector();
        Http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"FeatherCalendar/{Version}");
        Store = new DataStore(dataDir, Settings.DeviceId);
        Store.Load();
        Store.EnsureDefaults();
        Google = new GoogleService(Http, Settings, SaveSettings, Protector, dataDir, GoogleConfig());
        View = new CalendarView(Store, Google, Settings);
        Sync = new SyncService(this);
        Reminders = new ReminderService(this);
        Notes = new NoteManager(this);
        Drafts = new DraftStore(dataDir);

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _refreshTimer.Tick += (_, _) => { _refreshTimer.Stop(); RefreshAll(); };
        Store.Changed += (_, e) =>
        {
            Dispatcher.BeginInvoke(new Action(ScheduleRefresh));
            if (e.Source != ChangeSource.Remote) Sync.Trigger(3000);
        };
        Google.Changed += () => Dispatcher.BeginInvoke(new Action(ScheduleRefresh));
        Google.Problem += msg => Dispatcher.BeginInvoke(new Action(() => Toast("구글 캘린더 문제", msg, () => OpenSettings("google"))));
        // 구글이 새 일정을 받지 않으면 내용을 잃지 않게 '내 일정'으로 보관
        Google.InsertRejected += (draft, msg) => Dispatcher.BeginInvoke(new Action(() =>
        {
            var ev = new EventItem
            {
                Title = draft.Summary, Start = draft.Start, End = draft.End, AllDay = draft.AllDay, Location = draft.Location,
                Recurrence = draft.Recurrence, CategoryId = Settings.DefaultCategoryId,
                Reminders = draft.Reminders ?? (draft.AllDay || Settings.DefaultEventReminder < 0 ? new List<int>() : new List<int> { Settings.DefaultEventReminder }),
                Note = string.IsNullOrWhiteSpace(draft.Description) ? null : Markup.FromPlain(draft.Description),
            };
            Store.Save(ev);
            Toast("구글에 올리지 못한 일정을 '내 일정'에 보관했어요", $"{draft.Summary} — {msg}", () => OpenRef(ev.Id, DateOnly.FromDateTime(draft.Start), false));
        }));

        // 인터넷이 없을 때 넣은 구글 일정이 올라가면, 달아 둔 형광펜·메모·마감을 새 키로 옮김
        Google.KeyReplaced += (oldKey, newKey) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Store.Get<AnnotationItem>(AnnotationItem.IdFor(oldKey)) is not AnnotationItem a) return;
            var moved = new AnnotationItem
            {
                Id = AnnotationItem.IdFor(newKey), GoogleKey = newKey, Highlight = a.Highlight, Note = a.Note,
                IsDeadline = a.IsDeadline, CachedTitle = a.CachedTitle, CachedDate = a.CachedDate,
            };
            Store.Save(moved);
            Store.Delete(a.Id);
        }));

        // 1분마다: 날짜가 바뀌었는지, 발표 중인지, 구글 일정 새로 고침(5분)
        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        int ticks = 0;
        _clockTimer.Tick += (_, _) =>
        {
            ticks++;
            CheckPresentation();
            if (ticks % 12 == 0)
            {
                var t = DateOnly.FromDateTime(DateTime.Today);
                if (t != _today)
                {
                    _today = t;
                    Store.DailyBackup();
                    Calendar?.GoToday();
                }
            }
            // 구글 캘린더: 30초마다 바뀐 것만 받아 거의 실시간으로 맞추고, 5분마다 보이는 기간 전체를 한 번 더 확인
            if (ticks % 6 == 3) PollGoogle();
            if (ticks % 60 == 0) EnsureGoogleRange(null, TimeSpan.FromMinutes(4));
            if (ticks % 720 == 0) Calendar?.Place(true); // 1시간마다 바탕화면 그림·아이콘 다시 확인 (인사말도 바뀜)
        };
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.Resume)
                Dispatcher.BeginInvoke(new Action(() => { Sync.Trigger(4000); EnsureGoogleRange(null, TimeSpan.Zero); RefreshAll(); }));
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() => Calendar?.Place()));
    }

    public Dispatcher Dispatcher { get; }

    /// <summary>구글에서 바뀐 일정만 받아 옴 (가벼움 — 바뀐 게 없으면 달력별 요청 한 번)</summary>
    private DateTime _lastPollUtc;

    public void PollGoogle()
    {
        // 달력을 누를 때도 부르므로, 10초 안에 또 부르면 건너뜀 (가볍게)
        if (!Google.HasAccounts || DateTime.UtcNow - _lastPollUtc < TimeSpan.FromSeconds(10)) return;
        _lastPollUtc = DateTime.UtcNow;
        _ = Task.Run(async () =>
        {
            try { await Google.PollChangesAsync(CancellationToken.None); }
            catch (Exception ex) { Diagnostics.Log("google poll: " + ex.Message); }
        });
    }
    public string DataDir { get; }
    public DeviceSettings Settings { get; }
    public DpapiProtector Protector { get; }
    public HttpClient Http { get; }
    public DataStore Store { get; }
    public GoogleService Google { get; }
    public CalendarView View { get; }
    public SyncService Sync { get; }
    public ReminderService Reminders { get; }
    public NoteManager Notes { get; }
    /// <summary>작성 중 임시 보관함 (저장하지 않고 꺼져도 이어 쓰기)</summary>
    public DraftStore Drafts { get; }
    public CalendarWindow? Calendar { get; private set; }

    /// <summary>화면에 보이는 자료가 바뀜 (UI 스레드, 몰아서 한 번)</summary>
    public event Action? DataChanged;
    public bool PrivacyActive => Settings.PrivacyOn || _autoPrivacy;

    private GoogleClientConfig GoogleConfig() =>
        new(Settings.GoogleClientIdOverride ?? BuildSecrets.GoogleClientId, Settings.GoogleClientSecretOverride ?? BuildSecrets.GoogleClientSecret);

    public void ReloadGoogleConfig() => Google.Config = GoogleConfig();

    // ───────────────────────── 시작·끝 ─────────────────────────

    public void Start(bool showToday)
    {
        Theme.Init();
        Calendar = new CalendarWindow(this);
        Calendar.Show();
        Calendar.Place();
        Notes.Sync();
        _tray = new TrayIcon(this);
        _hotkeys = new HotkeyManager();
        var failed = ApplyHotkeys();
        Sync.Start();
        Sync.StateChanged += () => Calendar?.RefreshSync();
        Reminders.Start();
        _clockTimer.Start();
        ApplyStartup();
        Store.DailyBackup();
        Store.Compact();
        EnsureGoogleRange(null, TimeSpan.Zero);
        if (!Settings.FirstRunDone)
        {
            Settings.FirstRunDone = true;
            SaveSettings();
            var first = new List<ToastWindow.ToastAction> { new("쓰는 법 보기", ShowTips) };
            if (Google.Config.IsConfigured) first.Add(new ToastWindow.ToastAction("구글 연결", () => OpenSettings("google")));
            first.Add(new ToastWindow.ToastAction("동기화 켜기", () => OpenSettings("sync")));
            Toast("깃털 캘린더를 시작했어요", $"날짜 칸에 마우스를 올리면 ＋가 떠요. 어디서든 {Settings.Hotkeys.QuickAdd} 로 한 줄 입력이 돼요.",
                null, first, 40, Emo.MascotHappy);
        }
        if (failed.Count > 0) Toast("단축키 일부를 등록하지 못했어요", string.Join(", ", failed) + " — 설정에서 바꿀 수 있어요", () => OpenSettings("privacy"));
        if (showToday) Calendar.GoToday();
        OfferDrafts();
    }

    /// <summary>지난번에 저장하지 못하고 꺼진 편집 내용이 있으면 이어 쓰기를 권함</summary>
    private void OfferDrafts()
    {
        var left = Drafts.Unfinished();
        if (left.Count == 0) return;
        var names = string.Join(", ", left.Take(3).Select(d => $"'{(string.IsNullOrWhiteSpace(d.Title) ? "제목 없음" : d.Title)}'"));
        void Resume() { foreach (var d in Drafts.Unfinished()) OpenDraft(d); }
        void Drop()
        {
            foreach (var d in Drafts.Unfinished()) Drafts.Remove(d.Key);
            Toast("쓰던 내용을 지웠어요", "", null, null, 6, Emo.Trash);
        }
        Toast("저장하지 못한 내용이 있어요", $"{names}{(left.Count > 3 ? $" 외 {left.Count - 3}개" : "")} — 쓰던 그대로 이어 쓸 수 있어요",
            Resume, new List<ToastWindow.ToastAction> { new("이어 쓰기", Resume), new("지우기", Drop) }, 120, Emo.Floppy);
    }

    public void OpenDraft(Draft d)
    {
        try
        {
            if (d.Kind == "event") EventEditorWindow.OpenDraft(this, d);
            else if (d.Kind == "todo") TodoEditorWindow.OpenDraft(this, d);
        }
        catch (Exception ex) { Diagnostics.Log("draft open: " + ex); }
    }

    /// <summary>끝내는 중(끝내기·윈도 로그오프) — 이때 닫히는 창은 숨기기로 바꾸지 않음</summary>
    public bool ShuttingDown { get; set; }

    public void Quit()
    {
        ShuttingDown = true;
        try
        {
            Notes.CloseAll();
            Store.Flush();
            Google.Flush();
            SaveSettings();
            Sync.Dispose();
            _hotkeys?.Dispose();
            _tray?.Dispose();
        }
        catch (Exception ex) { Diagnostics.Log("quit: " + ex); }
        Application.Current.Shutdown();
    }

    public void SaveSettings()
    {
        lock (_settingsGate)
        {
            try { Settings.Save(DataDir); }
            catch (Exception ex) { Diagnostics.Log("settings: " + ex.Message); }
        }
    }

    /// <summary>설정이 바뀐 뒤 화면에 반영</summary>
    public void ApplySettings()
    {
        Calendar?.Place(true);
        Notes.Sync();
        _tray?.Rebuild();
        RefreshAll();
    }

    public List<string> ApplyHotkeys()
    {
        var failed = new List<string>();
        if (_hotkeys == null) return failed;
        _hotkeys.UnregisterAll();
        var h = Settings.Hotkeys;
        void Reg(string key, Action a) { if (!_hotkeys.Register(key, () => Dispatcher.BeginInvoke(a))) failed.Add(key); }
        Reg(h.QuickAdd, () => OpenQuickAdd());
        Reg(h.Search, OpenSearch);
        Reg(h.Privacy, () => SetPrivacy(!Settings.PrivacyOn));
        Reg(h.ToggleMode, ToggleMode);
        Reg(h.NewNote, Notes.NewNote);
        Reg(h.Today, ShowCalendarToday);
        _tray?.Rebuild();
        return failed;
    }

    public void ApplyStartup()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (k == null) return;
            if (Settings.StartWithWindows && Environment.ProcessPath is string exe)
                k.SetValue("FeatherCalendar", $"\"{exe}\" /startup");
            else k.DeleteValue("FeatherCalendar", false);
        }
        catch (Exception ex) { Diagnostics.Log("startup: " + ex.Message); }
    }

    // ───────────────────────── 새로 그리기 ─────────────────────────

    private void ScheduleRefresh()
    {
        _refreshTimer.Stop();
        _refreshTimer.Start();
    }

    public void RefreshAll()
    {
        Calendar?.Render();
        Notes.Sync();
        try { DataChanged?.Invoke(); } catch (Exception ex) { Diagnostics.Log("datachanged: " + ex); }
    }

    /// <summary>보이는 달(앞뒤 여유 포함)과 알림용 40일의 구글 일정을 받아 둠</summary>
    public void EnsureGoogleRange((DateOnly From, DateOnly To)? range, TimeSpan? maxAge = null)
    {
        if (!Google.HasAccounts) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        (DateOnly, DateOnly) r = range ?? Calendar?.VisibleRange() ?? (today.AddDays(-7), today.AddDays(35));
        var from = r.Item1 < today ? r.Item1 : today;
        var to = r.Item2 > today.AddDays(40) ? r.Item2 : today.AddDays(40);
        var age = maxAge ?? TimeSpan.FromMinutes(10);
        _ = Task.Run(async () =>
        {
            try { await Google.RefreshRangeAsync(from, to, age, CancellationToken.None); }
            catch (Exception ex) { Diagnostics.Log("google refresh: " + ex.Message); }
        });
    }

    // ───────────────────────── 가림 모드 ─────────────────────────

    public void SetPrivacy(bool on)
    {
        Settings.PrivacyOn = on;
        SaveSettings();
        ApplyPrivacy();
        if (on) Toast("가림 모드를 켰어요", $"{Settings.Hotkeys.Privacy} 로 다시 풀 수 있어요", null, null, 5);
    }

    private void ApplyPrivacy()
    {
        Notes.ApplyPrivacy(PrivacyActive);
        Calendar?.Render();
        _tray?.Rebuild();
    }

    private void CheckPresentation()
    {
        if (!Settings.AutoPrivacyOnPresentation) { if (_autoPrivacy) { _autoPrivacy = false; ApplyPrivacy(); } return; }
        bool busy = false;
        try
        {
            // 3 = 전체 화면 D3D, 4 = 발표 모드(프레젠테이션 설정·슬라이드 쇼)
            if (Win32.SHQueryUserNotificationState(out int state) == 0) busy = state is 3 or 4;
        }
        catch { }
        if (busy != _autoPrivacy)
        {
            _autoPrivacy = busy;
            ApplyPrivacy();
        }
    }

    // ───────────────────────── 창 열기 ─────────────────────────

    public void ShowCalendarToday()
    {
        if (Calendar == null) return;
        Calendar.Show();
        Calendar.GoToday();
    }

    public void ToggleMode()
    {
        Settings.Mode = Settings.Mode == WidgetMode.Big ? WidgetMode.Mini : WidgetMode.Big;
        SaveSettings();
        if (Calendar != null)
        {
            // 모양이 바뀌면 창 크기 방식도 바뀌므로 새로 만듦
            var old = Calendar;
            Calendar = new CalendarWindow(this);
            Calendar.Show();
            Calendar.Place();
            old.Close();
        }
        _tray?.Rebuild();
    }

    public void OpenDay(DateOnly d) => DayEditorWindow.Open(this, d);
    public void OpenQuickAdd(DateOnly? date = null, bool todo = false) => QuickAddWindow.Open(this, date, todo);
    public void OpenSearch() => SearchWindow.Open(this);
    public void OpenSettings(string? page) => SettingsWindow.Open(this, page);
    public void OpenHistory(int tab, string? itemId = null) => new HistoryWindow(this, tab, itemId).ShowAndFocus();
    public void NewEvent(DateOnly d, TimeOnly? t) => EventEditorWindow.ShowNew(this, d, t);
    public void NewTodo(DateOnly d, bool deadline = false) => TodoEditorWindow.ShowNew(this, d, null, deadline);
    public void OpenTodo(TodoItem t, DateOnly shownOn) => TodoEditorWindow.ShowEdit(this, Store.Get<TodoItem>(t.Id) ?? t);

    public void OpenEntry(EventEntry e)
    {
        if (e.Source == EntrySource.Google)
        {
            var g = Google.Find(e.Ref);
            if (g != null) EventEditorWindow.ShowGoogle(this, g);
            return;
        }
        var item = Store.Get<EventItem>(e.Ref);
        if (item != null) EventEditorWindow.ShowLocal(this, item, e.OccurrenceDate);
    }

    /// <summary>아이디로 열기 (검색·알림·마감 띠에서)</summary>
    public void OpenRef(string reference, DateOnly date, bool google)
    {
        if (google || reference.Contains('|'))
        {
            var g = Google.Find(reference);
            if (g != null) { EventEditorWindow.ShowGoogle(this, g); return; }
            OpenDay(date);
            return;
        }
        var it = Store.GetAny(reference);
        switch (it)
        {
            case EventItem ev when !ev.Deleted: EventEditorWindow.ShowLocal(this, ev, date); break;
            case TodoItem t when !t.Deleted: TodoEditorWindow.ShowEdit(this, t); break;
            case DayMemoItem m when !m.Deleted: OpenDay(m.Date); break;
            case NoteItem n when !n.Deleted: Notes.Focus(n.Id); break;
            case AnnotationItem a when !a.Deleted:
                var g = Google.Find(a.GoogleKey);
                if (g != null) EventEditorWindow.ShowGoogle(this, g); else if (a.CachedDate is DateOnly cd) OpenDay(cd);
                break;
            default: OpenDay(date); break;
        }
    }

    public void Toast(string title, string body, Action? onClick, IReadOnlyList<ToastWindow.ToastAction>? actions = null, int seconds = 10, string? emoji = null) =>
        ToastWindow.Show(title, body, onClick, actions, seconds, false, emoji);

    /// <summary>쓰는 법·단축키 한눈에</summary>
    public void ShowTips()
    {
        var h = Settings.Hotkeys;
        var list = new StackPanel();
        void Tip(string emoji, string title, string desc)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var img = Emo.Img(emoji, 22);
            img.Margin = new Thickness(0, 1, 12, 0);
            img.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(img, Dock.Left);
            row.Children.Add(img);
            row.Children.Add(U.V(U.T(title, 13.5, FontWeights.SemiBold, null, true), U.Sub(desc, 12)));
            list.Children.Add(row);
        }
        Tip(Emo.Feather, $"어디서든 {h.QuickAdd} — 한 줄로 넣기", "내일 오후 3시 회의 · 할일 보고서 12/15 마감 · 매주 월요일 9시 팀회의 #업무");
        Tip(Emo.Plus, "날짜 칸에 마우스를 올리면 ＋", "그 날에 바로 일정·할 일을 넣어요");
        Tip(Emo.Spiral, "날짜 칸 두 번 누르기", "하루 보기: 메모·형광펜·할 일을 한 곳에서");
        Tip(Emo.Crayon, "날짜 칸 오른쪽 단추", "형광펜 색을 바로 칠하고, 일정·할 일·마감을 넣어요");
        Tip(Emo.Check, "동그라미 누르기", "할 일 완료 · 못 끝낸 일은 다음 날로 넘어가요");
        Tip(Emo.Calendar, "일정·할 일을 끌어서 다른 날에 놓기", "날짜가 바뀌어요 (파일을 끌어다 놓으면 파일 할 일)");
        Tip(Emo.Monkey, $"{h.Privacy} — 가림 모드", "회의·화면 공유 때 내용을 숨겨요 (발표 중엔 저절로)");
        Tip(Emo.Search, $"{h.Search} — 검색", "초성만 써도 돼요: ㅈㄱㅂㄱ → 주간보고");
        Tip(Emo.Memo, $"{h.NewNote} — 새 메모지", "바탕화면에 붙는 메모지 · 체크 상자·형광펜 가능");
        Tip(Emo.Desktop, $"{h.ToggleMode} — 큰 달력 ↔ 작은 위젯", "");
        Tip(Emo.Floppy, "쓰는 중인 내용은 자동으로 보관", "저장하기 전에 꺼져도 다음에 켜면 쓰던 그대로 이어 써요 · 메모·메모지는 쓰는 대로 저장");
        Ask.Show(null, Emo.Bulb, "깃털 캘린더 쓰는 법", null, list);
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Diagnostics.Log("open: " + ex.Message); }
    }

    // ───────────────────────── 자료 바꾸기 ─────────────────────────

    /// <summary>
    /// 새 일정을 넣을 기본 자리 — 구글이 연결돼 있으면 구글 캘린더(지난번에 고른 구글 달력, 없으면 기본 달력)가 먼저,
    /// 연결이 없으면 지난번 분류
    /// </summary>
    public string DefaultEventTarget()
    {
        var cals = Google.WritableCalendars().Where(x => !x.Account.NeedsReconnect && !x.Calendar.IsHolidayCalendar).ToList();
        if (cals.Count > 0)
        {
            var last = Settings.LastEventTarget;
            if (last != null && last.StartsWith("g:") && cals.Any(x => last == $"g:{x.Account.Email}|{x.Calendar.Id}")) return last;
            var pick = cals.FirstOrDefault(x => x.Calendar.Primary);
            if (pick.Calendar == null) pick = cals[0];
            return $"g:{pick.Account.Email}|{pick.Calendar.Id}";
        }
        var local = Settings.LastEventTarget;
        return local != null && local.StartsWith("cat:") ? local : "cat:" + Settings.DefaultCategoryId;
    }

    /// <summary>넣을 곳 목록: 구글 달력 먼저, 그 뒤에 '깃털에만'(구글에 안 올리는 내 분류)</summary>
    public List<Ui.Opt> EventTargets(bool includeGoogle = true, string googleSuffix = "구글 캘린더")
    {
        var list = new List<Ui.Opt>();
        if (includeGoogle)
            foreach (var (acc, cal) in Google.WritableCalendars().Where(x => !x.Calendar.IsHolidayCalendar))
                list.Add(new Ui.Opt
                {
                    Label = Google.Accounts.Count > 1 ? $"{cal.Name} · {googleSuffix} ({acc.Email})" : $"{cal.Name} · {googleSuffix}",
                    Value = $"g:{acc.Email}|{cal.Id}", Dot = Theme.Brush(cal.Color),
                });
        foreach (var c in Store.Live<CategoryItem>().OrderBy(c => c.Order))
            list.Add(new Ui.Opt { Label = $"{c.Name} · 깃털에만", Value = "cat:" + c.Id, Dot = Theme.Brush(c.Color) });
        if (list.Count == 0) list.Add(new Ui.Opt { Label = "개인 · 깃털에만", Value = "cat:" + CategoryItem.Personal, Dot = Theme.Brush(Theme.Accent) });
        return list;
    }

    /// <summary>일정이 어디 것인지 (구글 캘린더 · 달력 이름 / 분류 · 깃털에만)</summary>
    public string SourceLabel(EventEntry e) =>
        e.Source == EntrySource.Google ? $"구글 캘린더 · {e.CalendarName}{(e.Pending ? " (올리는 중)" : "")}"
        : Google.HasAccounts ? $"{e.CalendarName} · 깃털에만" : e.CalendarName ?? "내 일정";

    /// <summary>깃털에만 있는(구글에 없는) 일정 — 음력 반복은 구글에 넣을 수 없어 뺌</summary>
    public List<EventItem> LocalOnlyEvents() =>
        Store.Live<EventItem>().Where(e => GoogleRrule.Supported(e.Recurrence)).OrderBy(e => e.Start).ToList();

    /// <summary>
    /// 깃털에만 있던 일정을 모두 구글 캘린더로 옮김 — 구글에 새로 넣고(형광펜·메모·마감은 깃털 쪽 덧붙임으로) 깃털 쪽 것은 휴지통으로.
    /// 인터넷이 없으면 올리기 대기열에 들어갔다가 연결되면 올라감
    /// </summary>
    public async Task<(int Moved, int Failed)> MoveLocalEventsToGoogleAsync(string target, Action<int, int>? progress = null)
    {
        if (!target.StartsWith("g:")) return (0, 0);
        var t = target[2..];
        int bar = t.IndexOf('|');
        if (bar < 0) return (0, 0);
        var list = LocalOnlyEvents();
        int moved = 0, failed = 0;
        foreach (var e in list)
        {
            try
            {
                var draft = new GoogleEventDraft
                {
                    Summary = e.Title, Start = e.Start, End = e.End > e.Start ? e.End : e.AllDay ? e.Start.AddDays(1) : e.Start.AddHours(1),
                    AllDay = e.AllDay, Location = e.Location, Recurrence = e.Recurrence,
                    Reminders = GoogleReminders.FromLocal(e.Reminders, e.AllDay),
                };
                var created = await Google.CreateAsync(t[..bar], t[(bar + 1)..], draft, CancellationToken.None);
                if (created == null) { failed++; continue; }
                if (e.Highlight != null || !string.IsNullOrWhiteSpace(e.Note) || e.IsDeadline)
                    Store.Save(new AnnotationItem
                    {
                        Id = AnnotationItem.IdFor(created.Key), GoogleKey = created.Key, Highlight = e.Highlight, Note = e.Note,
                        IsDeadline = e.IsDeadline, CachedTitle = e.Title, CachedDate = DateOnly.FromDateTime(e.Start),
                    });
                Store.Delete(e.Id);
                moved++;
            }
            catch (Exception ex)
            {
                Diagnostics.Log("move to google: " + ex.Message);
                failed++;
            }
            progress?.Invoke(moved + failed, list.Count);
        }
        Settings.LastEventTarget = target;
        SaveSettings();
        return (moved, failed);
    }

    public string? CategoryIdByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return Store.Live<CategoryItem>().FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
    }

    public void ToggleTodo(TodoItem t, DateOnly on)
    {
        var cur = Store.Get<TodoItem>(t.Id);
        if (cur == null) return;
        var c = (TodoItem)cur.Clone();
        if (c.IsRecurring)
        {
            if (c.DoneDates.Contains(on)) c.DoneDates.Remove(on);
            else c.DoneDates.Add(on);
            // 오래된 완료 기록은 정리 (1년)
            c.DoneDates.RemoveAll(d => d < DateOnly.FromDateTime(DateTime.Today.AddYears(-1)));
        }
        else
        {
            c.Done = !c.Done;
            c.DoneUtc = c.Done ? DateTime.UtcNow : null;
        }
        Store.Save(c);
    }

    public void SetHighlight(DateOnly d, string? color)
    {
        var id = HighlightItem.IdFor(d);
        var cur = Store.GetAny(id) as HighlightItem;
        if (color == null)
        {
            if (cur != null && !cur.Deleted) Store.Delete(id);
            return;
        }
        var h = cur != null ? (HighlightItem)cur.Clone() : new HighlightItem { Id = id, Date = d };
        h.Color = color;
        h.Deleted = false;
        h.DeletedUtc = null;
        Store.Save(h);
    }

    public void SetDayMemo(DateOnly d, string markup)
    {
        var id = DayMemoItem.IdFor(d);
        var cur = Store.GetAny(id) as DayMemoItem;
        if (string.IsNullOrWhiteSpace(Markup.ToPlain(markup)))
        {
            if (cur != null && !cur.Deleted) Store.Delete(id);
            return;
        }
        if (cur != null && !cur.Deleted && cur.Text == markup) return;
        var m = cur != null ? (DayMemoItem)cur.Clone() : new DayMemoItem { Id = id, Date = d, CategoryId = Settings.DefaultCategoryId };
        m.Text = markup;
        m.Deleted = false;
        m.DeletedUtc = null;
        Store.Save(m);
    }

    public void AddFileTodo(DateOnly d, string path)
    {
        Store.Save(new TodoItem
        {
            Title = Path.GetFileNameWithoutExtension(path), Date = d, FilePath = path, CategoryId = Settings.DefaultCategoryId,
            Order = DateTime.UtcNow.Ticks / 1e7,
        });
        Toast("파일을 할 일로 넣었어요", $"{Theme.DateLabel(d)} · {Path.GetFileName(path)}", () => OpenDay(d));
    }

    /// <summary>끌어다 놓기로 날짜 옮기기 ("ev|l|아이디|원래날" · "ev|g|구글키|원래날" · "todo|아이디")</summary>
    public async void MoveByPayload(string payload, DateOnly to)
    {
        var parts = payload.Split('|');
        try
        {
            if (parts[0] == "todo")
            {
                var t = Store.Get<TodoItem>(parts[1]);
                if (t == null || t.Date == to) return;
                var c = (TodoItem)t.Clone();
                c.Date = to;
                Store.Save(c);
                return;
            }
            if (parts[0] != "ev") return;
            var occ = DateOnly.ParseExact(parts[^1], "yyyyMMdd");
            int shift = to.DayNumber - occ.DayNumber;
            if (shift == 0) return;
            if (parts[1] == "l")
            {
                var ev = Store.Get<EventItem>(parts[2]);
                if (ev == null) return;
                var c = (EventItem)ev.Clone();
                if (c.Recurrence is { IsNone: false })
                {
                    // 반복 일정은 그날 것만 옮김
                    var series = (EventItem)ev.Clone();
                    series.Recurrence = series.Recurrence!.Clone();
                    series.Recurrence.Exceptions ??= new();
                    series.Recurrence.Exceptions.Add(occ);
                    Store.Save(series);
                    c.Id = Ids.New();
                    c.Recurrence = null;
                    var start = occ.ToDateTime(TimeOnly.FromDateTime(ev.Start)).AddDays(shift);
                    c.End = start + (ev.End - ev.Start);
                    c.Start = start;
                }
                else
                {
                    c.Start = c.Start.AddDays(shift);
                    c.End = c.End.AddDays(shift);
                }
                Store.Save(c);
            }
            else
            {
                var key = string.Join('|', parts.Skip(2).Take(parts.Length - 3));
                var g = Google.Find(key);
                if (g == null || !g.CanEdit) { Toast("옮길 수 없는 일정이에요", "읽기 전용 달력이에요", null); return; }
                var d = GoogleService.DraftOf(g);
                d.Start = d.Start.AddDays(shift);
                d.End = d.End.AddDays(shift);
                await Google.UpdateAsync(g, d, false, CancellationToken.None);
            }
        }
        catch (Exception ex) { Diagnostics.Log("move: " + ex); }
    }
}
