using System.Globalization;
using FeatherCalendar.App.Services;
using FeatherCalendar.App.Ui;
using FeatherCalendar.Core.Naver;

namespace FeatherCalendar.App.Windows;

/// <summary>
/// 일정 만들기·고치기 — 내 일정(구글에 안 올라감) 또는 구글 캘린더.
/// 자주 쓰는 것(제목·언제·반복·알림)만 먼저 보이고, 장소·마감·형광펜·메모는 칩을 눌러 펼침
/// </summary>
internal sealed class EventEditorWindow : FeatherWindow
{
    private readonly AppHost _host;
    private readonly EventItem? _local;       // 고치는 내 일정 (새 것이면 null)
    private readonly GoogleEvent? _google;    // 고치는 구글 일정
    private readonly DateOnly? _occurrence;   // 반복 일정에서 고른 날
    private readonly TextBox _title;
    private readonly ComboBox _target;
    // 새 일정: 넣을 곳(내 할 일·구글·네이버·구글+네이버·깃털)과 '구글+네이버'일 때 네이버 쪽 달력
    private string _dest = AppHost.DestLocal;
    private readonly List<string> _destKeys = new();
    private readonly Border? _destView;
    private readonly ComboBox _target2;
    private readonly StackPanel _targetRow;
    private readonly TextBlock _targetLabel1, _targetLabel2;
    private readonly string _svc;   // 고치는 일정이 어디 것인지: 구글 · 네이버
    private readonly CheckBox _allDay;
    private readonly DateField _startDate, _endDate;
    private readonly ComboBox _startTime, _endTime;
    private readonly ComboBox _repeat;
    private readonly CheckBox _hasUntil;
    private readonly DateField _until;
    private readonly ComboBox _reminder;
    private readonly TextBox _location;
    private readonly TextBox? _description;
    private bool _deadline;
    private readonly MarkupEditor _note;
    private readonly Border _overlap;
    private readonly TextBlock _overlapText = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush("#9A5B00"), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _duration = new() { FontSize = 12, Foreground = Theme.Brush(Theme.Sub), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
    private string? _highlight;
    private readonly StackPanel _hlRow = new() { Orientation = Orientation.Horizontal };
    private readonly AnnotationItem? _annotation;
    private readonly TextBlock _repeatInfo;
    private readonly StackPanel _untilRow;
    private readonly List<int> _initialReminders;
    private readonly int _initialReminderChoice;
    private readonly List<Action> _chipRefresh = new();
    private readonly TextBlock _deadlineHint;
    private readonly Border _locCard, _hlCard, _noteCard;
    private readonly Border? _descCard;
    private readonly DraftKeeper _keeper;

    public static void ShowNew(AppHost host, DateOnly date, TimeOnly? time, string? title = null, bool deadline = false)
    {
        new EventEditorWindow(host, null, null, null, date, time, title, deadline).ShowAndFocus();
    }

    public static void ShowLocal(AppHost host, EventItem item, DateOnly? occurrence) =>
        new EventEditorWindow(host, item, null, occurrence, occurrence ?? DateOnly.FromDateTime(item.Start), null, null, false).ShowAndFocus();

    public static void ShowGoogle(AppHost host, GoogleEvent ev) =>
        new EventEditorWindow(host, null, ev, null, ev.StartDate, null, null, false).ShowAndFocus();

    /// <summary>지난번에 저장하지 못한 내용으로 편집 창 열기</summary>
    public static void OpenDraft(AppHost host, Draft d)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (d.Key.StartsWith("event:new:", StringComparison.Ordinal))
        {
            new EventEditorWindow(host, null, null, null, today, null, null, false, d).ShowAndFocus();
            return;
        }
        if (d.Key.StartsWith("gevent:", StringComparison.Ordinal))
        {
            if (host.Google.Find(d.Key["gevent:".Length..]) is GoogleEvent g) { ShowGoogle(host, g); return; }
        }
        else if (d.Key.StartsWith("event:", StringComparison.Ordinal))
        {
            var rest = d.Key["event:".Length..];
            int at = rest.LastIndexOf('@');
            var id = at >= 0 ? rest[..at] : rest;
            DateOnly? occ = at >= 0 && DateOnly.TryParseExact(rest[(at + 1)..], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var o) ? o : null;
            if (host.Store.Get<EventItem>(id) is EventItem item)
            {
                new EventEditorWindow(host, item, null, occ, occ ?? DateOnly.FromDateTime(item.Start), null, null, false, d).ShowAndFocus();
                return;
            }
        }
        // 원래 일정이 없어졌으면 새 일정으로 이어 씀
        host.Drafts.Remove(d.Key);
        var copy = new Draft { Key = "event:new:" + Ids.New(), Kind = "event", Title = d.Title, Fields = d.Fields };
        new EventEditorWindow(host, null, null, null, today, null, null, false, copy).ShowAndFocus();
    }

    /// <summary>'내 할 일' 창에서 '구글 캘린더에 넣기'로 바꿨을 때 — 쓰던 내용을 그대로 들고 같은 자리에 엶</summary>
    public static void ShowHandoff(AppHost host, Draft d, Window? from)
    {
        var w = new EventEditorWindow(host, null, null, null, DateOnly.FromDateTime(DateTime.Today), null, null, false, d, handoff: true);
        if (from != null)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = from.Left;
            w.Top = from.Top;
        }
        w.ShowAndFocus();
    }

    private EventEditorWindow(AppHost host, EventItem? local, GoogleEvent? google, DateOnly? occurrence, DateOnly date, TimeOnly? time, string? title, bool deadline,
        Draft? draft = null, bool handoff = false)
        : base(local != null || google != null ? "일정 고치기" : "새 일정", 540, 720, Emo.Calendar)
    {
        _host = host;
        _local = local;
        _google = google;
        _occurrence = local?.Recurrence is { IsNone: false } ? occurrence : null;
        bool isNew = local == null && google == null;
        if (google != null) _annotation = host.Store.Get<AnnotationItem>(AnnotationItem.IdFor(google.Key));

        // 처음 값
        DateTime start, end;
        bool allDay;
        if (local != null)
        {
            var dur = local.End > local.Start ? local.End - local.Start : TimeSpan.FromHours(1);
            start = (_occurrence ?? DateOnly.FromDateTime(local.Start)).ToDateTime(TimeOnly.FromDateTime(local.Start));
            end = start + dur;
            allDay = local.AllDay;
        }
        else if (google != null) { start = google.Start; end = google.End; allDay = google.AllDay; }
        else
        {
            allDay = time == null;
            var t = time ?? new TimeOnly(9, 0);
            start = date.ToDateTime(t);
            end = allDay ? start.AddDays(1) : start.AddHours(1);
        }
        if (allDay && end > start) end = end.AddDays(-1); // 화면에는 끝 날짜 포함으로

        var root = new StackPanel();

        // 읽기 전용 구글 달력 안내
        bool readOnly = google != null && !google.CanEdit;
        if (readOnly)
            root.Children.Add(Banner(Emo.Lock, "읽기만 할 수 있는 달력이에요", "형광펜·메모·마감 표시만 바꿀 수 있어요"));

        // 제목
        (var titleHost, _title) = U.Input(local?.Title ?? google?.Summary ?? title ?? "", "무슨 일정인가요?", "TitleBox");
        root.Children.Add(titleHost);

        // ── 어디에 넣을까요: 내 할 일 · 구글 · 네이버 · 구글+네이버 (연결된 곳만)
        _svc = google != null && NaverEvents.IsNaver(google.Account) ? "네이버" : "구글";
        _target2 = U.OptCombo(Array.Empty<Opt>(), null, "PillCombo");
        _target2.MinWidth = 160;
        _target2.MaxWidth = 260;
        if (isNew)
        {
            var dests = host.Destinations(includeTodo: true);
            _destKeys.AddRange(dests.Select(d => d.Key));
            _dest = host.DefaultDestination();
            _destView = U.Segmented(dests.Select(d => (d.Emoji, d.Label, (string?)d.Tip)).ToList(), Math.Max(0, _destKeys.IndexOf(_dest)), i =>
            {
                if (_destKeys[i] == AppHost.DestTodo) { SwitchToTodo(); return; }
                SetDest(_destKeys[i]);
            }, 13);
            var destRow = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            var links = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!host.HasGoogleCalendar) links.Children.Add(U.Btn("구글 연결", () => _host.OpenSettings("google"), "GhostPill", "구글 캘린더를 연결하면 일정이 구글에도 들어가요"));
            if (!host.HasNaverCalendar) links.Children.Add(U.Btn("네이버 연결", () => _host.OpenSettings("naver"), "GhostPill", "네이버 캘린더를 연결하면 일정이 네이버에도 들어가요"));
            DockPanel.SetDock(links, Dock.Right);
            destRow.Children.Add(links);
            destRow.Children.Add(_destView);
            root.Children.Add(destRow);
        }

        // 넣을 곳 달력 — 새 일정이면 고른 곳의 달력들, 깃털에만 있던 일정이면 분류 + 구글·네이버로 옮기기
        var targets = google != null || isNew ? new List<Opt>()
            : host.EventTargets(includeGoogle: true, googleSuffix: "구글 캘린더로 옮기기", naverSuffix: "네이버 캘린더로 옮기기");
        string current = local != null ? "cat:" + (local.CategoryId ?? CategoryItem.Personal)
            : google != null ? $"g:{google.Account}|{google.CalendarId}"
            : host.DefaultTargetOf(_dest == AppHost.DestBoth ? AppHost.DestGoogle : _dest);
        if (google != null)
        {
            var cal = host.Google.CalendarOf(google.Account, google.CalendarId);
            targets.Add(new Opt { Label = $"{cal?.Name ?? google.CalendarId} · {_svc} 캘린더", Value = current, Dot = Theme.Brush(cal?.Color ?? "#4285F4") });
        }
        _target = U.OptCombo(targets, current, "PillCombo");
        _target.HorizontalAlignment = HorizontalAlignment.Left;
        _target.MinWidth = 230;
        _target.MaxWidth = 440;
        _target.ToolTip = "구글·네이버 캘린더는 그쪽과 함께 맞춰지고, '깃털에만'은 내 기기끼리만 맞춰져요";
        // 구글·네이버 일정을 '깃털에만'으로 내리는 것은 지원하지 않음 (깃털에만 있는 일정은 옮길 수 있음)
        if (google != null) _target.IsEnabled = false;
        _targetRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 14) };
        _targetLabel1 = U.T("구글", 12.5, FontWeights.Medium, Theme.Brush(Theme.Sub));
        _targetLabel1.Margin = new Thickness(2, 0, 8, 0);
        _targetLabel1.VerticalAlignment = VerticalAlignment.Center;
        var label2 = U.T("네이버", 12.5, FontWeights.Medium, Theme.Brush(Theme.Sub));
        label2.Margin = new Thickness(14, 0, 8, 0);
        label2.VerticalAlignment = VerticalAlignment.Center;
        _targetLabel2 = label2;
        _targetRow.Children.Add(_targetLabel1);
        _targetRow.Children.Add(_target);
        _targetRow.Children.Add(label2);
        _targetRow.Children.Add(_target2);
        root.Children.Add(_targetRow);
        if (isNew) SetDest(_dest);
        else { _targetLabel1.Visibility = label2.Visibility = _target2.Visibility = Visibility.Collapsed; }

        // ── 언제
        _allDay = new CheckBox { Content = new TextBlock { Text = "종일", FontWeight = FontWeights.Medium }, IsChecked = allDay, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0) };
        U.ApplyStyle(_allDay, "Switch");
        _allDay.HorizontalAlignment = HorizontalAlignment.Right;
        _startDate = new DateField(DateOnly.FromDateTime(start));
        _startTime = TimeCombo(TimeOnly.FromDateTime(start));
        _endDate = new DateField(DateOnly.FromDateTime(end));
        _endTime = TimeCombo(TimeOnly.FromDateTime(end));
        var whenHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_allDay, Dock.Right);
        whenHead.Children.Add(_allDay);
        var whenTitle = U.Section(Emo.Clock, "언제");
        whenTitle.Margin = new Thickness(0);
        whenHead.Children.Add(whenTitle);
        var times = new Grid();
        times.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        times.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        times.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        times.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        times.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        times.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Put(UIElement e, int r, int c) { Grid.SetRow(e, r); Grid.SetColumn(e, c); times.Children.Add(e); }
        Put(U.T("시작", 13, FontWeights.Medium, Theme.Brush(Theme.Sub)), 0, 0);
        Put(_startDate, 0, 1);
        Put(U.H(_startTime), 0, 2);
        Put(U.T("끝", 13, FontWeights.Medium, Theme.Brush(Theme.Sub)), 2, 0);
        Put(_endDate, 2, 1);
        Put(U.H(_endTime, _duration), 2, 2);
        var warnImg = Emo.Img(Emo.Warn, 16);
        warnImg.Margin = new Thickness(0, 0, 8, 0);
        var warnDock = new DockPanel();
        DockPanel.SetDock(warnImg, Dock.Left);
        warnDock.Children.Add(warnImg);
        warnDock.Children.Add(_overlapText);
        _overlap = new Border { Background = Theme.Brush(Theme.WarnSoft), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed, Child = warnDock };
        root.Children.Add(U.Card(U.V(whenHead, times, _overlap)));

        // ── 반복·알림
        var rec = local?.Recurrence;
        var repeatItems = RecurrencePresets.All.Where(x => google == null || x.Key != "lunar").Select(x => (x.Label, x.Key)).ToList();
        _repeat = U.Combo(repeatItems, RecurrencePresets.KeyOf(rec), "PillCombo");
        _hasUntil = new CheckBox { Content = "끝나는 날", IsChecked = rec?.Until != null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        _until = new DateField(rec?.Until ?? DateOnly.FromDateTime(start).AddMonths(3));
        if (google != null)
        {
            _repeat.IsEnabled = google.RecurringEventId == null;
            _hasUntil.IsEnabled = _until.IsEnabled = google.RecurringEventId == null;
        }
        _repeatInfo = new TextBlock { FontSize = 12.5, Foreground = Theme.Brush(Theme.AccentDeep), FontWeight = FontWeights.Medium, Margin = new Thickness(2, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        _untilRow = U.H(_hasUntil, _until);
        _untilRow.Margin = new Thickness(0, 8, 0, 0);

        _initialReminders = (local?.Reminders ?? google?.Reminders ?? new List<int>()).ToList();
        bool existing = local != null || google != null;
        int rem = existing ? (_initialReminders.Count == 0 ? -1 : _initialReminders.Min()) : host.Settings.DefaultEventReminder;
        var remItems = new List<(string, int)>
        {
            ("알림 없음", -1), ("정각에", 0), ("5분 전", 5), ("10분 전", 10), ("15분 전", 15), ("30분 전", 30), ("1시간 전", 60),
            ("2시간 전", 120), ("하루 전", 1440), ("이틀 전", 2880), ("일주일 전", 10080),
        };
        if (!remItems.Any(x => x.Item2 == rem)) remItems.Insert(1, (ReminderLabel(rem), rem));
        _initialReminderChoice = rem;
        _reminder = U.Combo(remItems, rem, "PillCombo");

        var rr = new Grid();
        rr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        rr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var repCol = U.V(U.Section(Emo.Repeat, "반복", 13.5), _repeat);
        var remCol = U.V(U.Section(Emo.Bell, "알림", 13.5), _reminder);
        Grid.SetColumn(remCol, 2);
        rr.Children.Add(repCol);
        rr.Children.Add(remCol);
        var rrBox = U.V(rr, _repeatInfo, _untilRow);
        if (google?.RecurringEventId != null) rrBox.Children.Add(U.Hint($"{_svc} 반복 일정은 이 날 일정만 바뀌어요"));
        if (google != null && host.TwinOf(google) != null)
            rrBox.Children.Add(U.Hint(_svc == "구글" ? "네이버 캘린더에도 함께 넣은 일정이에요 — 고치거나 지우면 양쪽이 같이 바뀌어요" : "구글 캘린더에도 함께 넣은 일정이에요 — 고치거나 지우면 양쪽이 같이 바뀌어요"));
        else if (_occurrence != null) rrBox.Children.Add(U.Hint("저장할 때 이 날만 바꿀지, 반복 전체를 바꿀지 물어봐요"));
        if (_initialReminders.Count > 1)
            rrBox.Children.Add(U.Hint($"알림 {_initialReminders.Count}개 ({string.Join(", ", _initialReminders.OrderByDescending(x => x).Select(ReminderLabel))}) — 바꾸지 않으면 그대로 둬요"));
        root.Children.Add(U.Card(rrBox));

        // ── 더 넣기: 장소 · 마감 · 형광펜 · 메모 (· 구글 설명)
        (var locHost, _location) = U.Input(local?.Location ?? google?.Location ?? "", "어디서 하나요? (예: 3층 회의실)");
        var locCard = _locCard = U.Card(U.V(U.Section(Emo.Pin, "장소", 13.5), locHost));
        _deadline = local?.IsDeadline ?? _annotation?.IsDeadline ?? deadline;
        _highlight = local?.Highlight ?? _annotation?.Highlight;
        BuildHighlightRow();
        var hlCard = _hlCard = U.Card(U.V(U.Section(Emo.Crayon, "형광펜", 13.5), _hlRow, U.Hint("달력에서 이 일정이 형광펜 색으로 칠해져요")));
        _note = new MarkupEditor(local?.Note ?? _annotation?.Note ?? "") { Height = 140 };
        var noteCard = _noteCard = U.Card(U.V(U.Section(Emo.Memo, "메모", 13.5), _note,
            U.Hint(google != null || isNew ? $"메모·형광펜은 깃털 캘린더에만 저장되고 {(google != null ? _svc : "구글·네이버")}에는 올라가지 않아요" : "글자를 고르고 색을 누르면 형광펜이 칠해져요")));
        Border? descCard = null;
        if (google != null || host.Google.WritableCalendars().Any())
        {
            _description = new TextBox { Text = google?.Description ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 64, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
            descCard = U.Card(U.V(U.Section(Emo.Speech, "설명", 13.5), _description, U.Hint("구글·네이버 캘린더에 함께 저장되는 설명이에요")));
        }
        _descCard = descCard;

        bool locOn = !string.IsNullOrWhiteSpace(_location.Text), hlOn = _highlight != null, noteOn = !string.IsNullOrWhiteSpace(Markup.ToPlain(_note.GetMarkup()));
        bool descOn = !string.IsNullOrWhiteSpace(_description?.Text);
        var chips = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        chips.Children.Add(U.T("더 넣기", 12.5, FontWeights.Medium, Theme.Brush(Theme.Sub)));
        ((TextBlock)chips.Children[0]).Margin = new Thickness(2, 0, 10, 6);
        chips.Children.Add(SectionChip(Emo.Pin, "장소", locCard, locOn, () => _location.Focus()));
        chips.Children.Add(ToggleChip(Emo.Alarm, "마감", () => _deadline, () => _deadline = !_deadline));
        chips.Children.Add(SectionChip(Emo.Crayon, "형광펜", hlCard, hlOn, null));
        chips.Children.Add(SectionChip(Emo.Memo, "메모", noteCard, noteOn, () => _note.Box.Focus()));
        Button? descChip = null;
        if (descCard != null)
        {
            descChip = SectionChip(Emo.Speech, "설명", descCard, descOn, () => _description!.Focus());
            chips.Children.Add(descChip);
        }
        root.Children.Add(chips);
        _deadlineHint = U.Hint("마감으로 표시해요 — 위쪽 D-day 띠와 D-7·D-3·D-1 알림에 나와요");
        _deadlineHint.Margin = new Thickness(4, -4, 0, 10);
        root.Children.Add(_deadlineHint);
        root.Children.Add(locCard);
        root.Children.Add(hlCard);
        root.Children.Add(noteCard);
        if (descCard != null) root.Children.Add(descCard);
        RefreshChips();

        if (google == null && descChip != null)
        {
            // 구글 설명은 구글에 넣을 때만
            void Toggle()
            {
                bool g = (U.Val<string>(_target) ?? "").StartsWith("g:");
                descChip.Visibility = g ? Visibility.Visible : Visibility.Collapsed;
                if (!g) descCard!.Visibility = Visibility.Collapsed;
            }
            _target.SelectionChanged += (_, _) => Toggle();
            Toggle();
        }

        if (readOnly)
            foreach (var c in new Control[] { _title, _allDay, _startDate, _startTime, _endDate, _endTime, _location, _repeat, _reminder, _hasUntil, _until })
                c.IsEnabled = false;
        if (readOnly && _description != null) _description.IsEnabled = false;

        SetBody(root);
        FitHeight();

        // 단추
        var left = new List<UIElement>();
        if (!isNew)
        {
            if (local != null) left.Add(U.Btn(Emo.Clock, "이력", () => _host.OpenHistory(0, local.Id), "Ghost", "고치기 전 내용으로 되돌리기"));
            if (google?.HtmlLink != null) left.Add(U.Btn(Emo.Link, "구글에서 열기", () => AppHost.OpenUrl(google.HtmlLink), "Ghost"));
            else if (google != null && NaverEvents.IsNaver(google.Account)) left.Add(U.Btn(Emo.Link, "네이버에서 열기", () => AppHost.OpenUrl("https://calendar.naver.com/"), "Ghost"));
            if (!readOnly) left.Add(U.Btn(Emo.Trash, "지우기", Delete, "Ghost"));
        }
        var save = U.Btn("저장", Save, "Primary", "저장 (Ctrl+Enter)");
        save.MinWidth = 84;
        SetFooter(left, new UIElement[] { U.Btn("닫기", Close), save });

        _repeat.SelectionChanged += (_, _) => UpdateRepeatInfo();
        _hasUntil.Click += (_, _) => UpdateRepeatInfo();
        _until.Changed += () => { _hasUntil.IsChecked = true; UpdateRepeatInfo(); };
        _startDate.Changed += () =>
        {
            // 시작 날을 옮기면 끝 날도 같은 만큼 (기간 그대로)
            _endDate.Value = _endDate.Value.AddDays(_startDate.Value.DayNumber - _lastStartDate.DayNumber);
            if (_endDate.Value < _startDate.Value) _endDate.Value = _startDate.Value;
            _lastStartDate = _startDate.Value;
            UpdateRepeatInfo();
            CheckOverlap();
        };
        _endDate.Changed += () => { if (_endDate.Value < _startDate.Value) _endDate.Value = _startDate.Value; CheckOverlap(); };
        UpdateRepeatInfo();
        _allDay.Checked += (_, _) => UpdateTimeEnabled();
        _allDay.Unchecked += (_, _) => UpdateTimeEnabled();
        _startTime.LostFocus += (_, _) => { ShiftEnd(); CheckOverlap(); };
        _startTime.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() => { ShiftEnd(); CheckOverlap(); }));
        _endTime.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(new Action(CheckOverlap));
        _endTime.LostFocus += (_, _) => CheckOverlap();
        _lastStartDate = _startDate.Value;
        UpdateTimeEnabled();
        CheckOverlap();
        Loaded += (_, _) => { _title.Focus(); _title.SelectAll(); };
        _title.KeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Save(); } };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Save(); }
        };
        _lastStart = ParseTime(_startTime.Text) ?? new TimeOnly(9, 0);

        // ── 작성 중 자동 저장: 쓰는 동안 임시 보관, 저장 안 하고 닫으면 물어봄, 꺼져도 다음에 이어 쓰기
        // 반복 일정은 그날 것만 따로(@날짜), 한 번뿐인 일정은 아이디만 — 다른 곳에서 날짜가 바뀌어도 쓰던 내용을 찾을 수 있게
        var key = local != null ? (_occurrence is DateOnly od ? $"event:{local.Id}@{od:yyyyMMdd}" : $"event:{local.Id}")
            : google != null ? "gevent:" + google.Key
            : draft?.Key ?? "event:new:" + Ids.New();
        _keeper = new DraftKeeper(host, this, key, "event", Capture, () => _title.Text.Trim(), Save);
        draft ??= isNew ? null : host.Drafts.Get(key);
        // 예전 이름표로 보관된 것을 불러왔으면 새 이름표로 옮김 (같은 내용이 두 번 남지 않게)
        if (draft != null && draft.Key != key) host.Drafts.Remove(draft.Key);
        _keeper.Start(recaptureOnLoad: draft == null);
        if (draft != null && handoff) Apply(draft);
        else if (draft != null)
        {
            Apply(draft);
            Button? undo = null;
            if (!isNew)
            {
                undo = U.Btn("원래대로", () =>
                {
                    _keeper.Finish();
                    Close();
                    // 그사이 다른 기기에서 바뀌었을 수 있으니 저장소의 지금 내용으로 다시 엶
                    if (local != null) { if (host.Store.Get<EventItem>(local.Id) is EventItem now) ShowLocal(host, now, occurrence); }
                    else if (google != null) ShowGoogle(host, host.Google.Find(google.Key) ?? google);
                }, "GhostPill", "저장하지 않은 내용을 지우고 원래 일정으로");
            }
            root.Children.Insert(0, U.Notice(Emo.Floppy, "저장하지 못한 내용을 불러왔어요",
                $"{draft.SavedUtc.ToLocalTime():M월 d일 HH:mm}까지 쓰던 그대로예요. 저장을 눌러야 반영돼요", undo));
        }
    }

    // ───────────── 작성 중 자동 저장 ─────────────

    /// <summary>넣을 곳 바꾸기 — 그곳의 달력들로 고르기 칸을 다시 채움 ('구글+네이버'면 칸 두 개)</summary>
    private void SetDest(string key)
    {
        _dest = key;
        if (_destView?.Tag is Action<int> paint && _destKeys.IndexOf(key) is int idx and >= 0) paint(idx);
        bool both = key == AppHost.DestBoth;
        var main = both ? AppHost.DestGoogle : key;
        var prev = U.Val<string>(_target);
        var items = _host.TargetsOf(main);
        U.FillOpts(_target, items, prev != null && items.Any(o => (string?)o.Value == prev) ? prev : _host.DefaultTargetOf(main));
        _targetLabel1.Text = key switch { AppHost.DestGoogle or AppHost.DestBoth => "구글", AppHost.DestNaver => "네이버", _ => "분류" };
        _targetLabel1.Visibility = Visibility.Visible;
        _targetLabel2.Visibility = _target2.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
        if (both)
        {
            var n = _host.TargetsOf(AppHost.DestNaver);
            var prev2 = U.Val<string>(_target2);
            U.FillOpts(_target2, n, prev2 != null && n.Any(o => (string?)o.Value == prev2) ? prev2 : _host.DefaultTargetOf(AppHost.DestNaver));
        }
        _target.MinWidth = both ? 150 : 230;
        _target.MaxWidth = both ? 230 : 440;
    }

    private Dictionary<string, string?> Capture() => new()
    {
        ["title"] = _title.Text,
        ["target"] = U.Val<string>(_target),
        ["dest"] = _destView != null ? _dest : null,
        ["target2"] = _target2.Visibility == Visibility.Visible ? U.Val<string>(_target2) : null,
        ["allDay"] = _allDay.IsChecked == true ? "1" : "0",
        ["sd"] = _startDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["st"] = _startTime.Text,
        ["ed"] = _endDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["et"] = _endTime.Text,
        ["repeat"] = U.Selected<string>(_repeat),
        ["hasUntil"] = _hasUntil.IsChecked == true ? "1" : "0",
        ["until"] = _until.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["reminder"] = U.Selected<int>(_reminder).ToString(CultureInfo.InvariantCulture),
        ["location"] = _location.Text,
        ["desc"] = _description?.Text,
        ["deadline"] = _deadline ? "1" : "0",
        ["highlight"] = _highlight,
        ["note"] = _note.GetMarkup(),
    };

    private void Apply(Draft d)
    {
        static DateOnly? Day(string? s) => DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var v) ? v : null;
        if (d["title"] is string t) _title.Text = t;
        if (_destView != null)
        {
            // 넣을 곳: 저장해 둔 곳이 지금도 있으면 그대로, 옛 임시 저장이면 달력으로 짐작
            var dest = d["dest"];
            if (dest == null && d["target"] is string t0)
                dest = t0.StartsWith("g:") ? (NaverEvents.IsNaver(t0[2..]) ? AppHost.DestNaver : AppHost.DestGoogle) : AppHost.DestLocal;
            if (dest != null && dest != AppHost.DestTodo && _destKeys.Contains(dest)) SetDest(dest);
        }
        if (_target.IsEnabled && d["target"] is string tg) U.SelectValue(_target, tg);
        if (d["target2"] is string tg2) U.SelectValue(_target2, tg2);
        _allDay.IsChecked = d["allDay"] == "1";
        if (Day(d["sd"]) is DateOnly sd) _startDate.Value = sd;
        if (Day(d["ed"]) is DateOnly ed) _endDate.Value = ed;
        if (d["st"] is string st) _startTime.Text = st;
        if (d["et"] is string et) _endTime.Text = et;
        if (_repeat.IsEnabled && d["repeat"] is string rp) U.SelectValue(_repeat, rp);
        _hasUntil.IsChecked = d["hasUntil"] == "1";
        if (Day(d["until"]) is DateOnly u) _until.Value = u;
        if (d["reminder"] is string rm) U.SelectValue(_reminder, rm);
        if (d["location"] is string loc) _location.Text = loc;
        if (_description != null && d["desc"] is string desc) _description.Text = desc;
        _deadline = d["deadline"] == "1";
        _highlight = d["highlight"];
        BuildHighlightRow();
        if (d["note"] is string note) _note.Load(note);
        // 내용이 있는 칸은 펼쳐서 보여 줌
        if (!string.IsNullOrWhiteSpace(_location.Text)) _locCard.Visibility = Visibility.Visible;
        if (_highlight != null) _hlCard.Visibility = Visibility.Visible;
        if (!string.IsNullOrWhiteSpace(Markup.ToPlain(_note.GetMarkup()))) _noteCard.Visibility = Visibility.Visible;
        bool toGoogle = _google != null || (U.Val<string>(_target) ?? "").StartsWith("g:");
        if (_descCard != null && toGoogle && !string.IsNullOrWhiteSpace(_description?.Text)) _descCard.Visibility = Visibility.Visible;
        _lastStartDate = _startDate.Value;
        _lastStart = ParseTime(_startTime.Text) ?? _lastStart;
        RefreshChips();
        UpdateRepeatInfo();
        UpdateTimeEnabled();
    }

    private DateOnly _lastStartDate;

    private static Border Banner(string emoji, string title, string sub)
    {
        var img = Emo.Img(emoji, 22);
        img.Margin = new Thickness(0, 0, 10, 0);
        var d = new DockPanel();
        DockPanel.SetDock(img, Dock.Left);
        d.Children.Add(img);
        d.Children.Add(U.V(U.T(title, 13.5, FontWeights.SemiBold), U.Sub(sub, 12)));
        return new Border { Background = Theme.Brush(Theme.FeatherSoft), CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 12), Child = d };
    }

    /// <summary>칸을 펼치고 접는 칩</summary>
    private Button SectionChip(string emoji, string text, Border section, bool on, Action? focus)
    {
        section.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        return ToggleChip(emoji, text, () => section.Visibility == Visibility.Visible, () =>
        {
            bool show = section.Visibility != Visibility.Visible;
            section.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show && focus != null) Dispatcher.BeginInvoke(focus, System.Windows.Threading.DispatcherPriority.Input);
        });
    }

    private Button ToggleChip(string emoji, string text, Func<bool> isOn, Action toggle)
    {
        Button? b = null;
        b = U.Btn(emoji, text, () => { toggle(); RefreshChips(); }, "Pill", null, 15);
        b.Margin = new Thickness(0, 0, 6, 6);
        b.Padding = new Thickness(10, 5, 12, 5);
        _chipRefresh.Add(() =>
        {
            bool v = isOn();
            b.Background = Theme.Brush(v ? Theme.AccentSoft : Theme.Surface);
            b.BorderBrush = Theme.Brush(v ? Theme.Accent : Theme.LineStrong);
            b.Foreground = Theme.Brush(v ? Theme.AccentDeep : Theme.Ink);
        });
        return b;
    }

    private void RefreshChips()
    {
        foreach (var r in _chipRefresh) r();
        if (_deadlineHint != null) _deadlineHint.Visibility = _deadline ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string ReminderLabel(int m) =>
        m < 0 ? "알림 없음" : m == 0 ? "정각에" : m % 1440 == 0 ? $"{m / 1440}일 전" : m % 60 == 0 ? $"{m / 60}시간 전" : $"{m}분 전";

    /// <summary>고른 반복 종류로 규칙을 만듦 — 같은 종류면 기존 규칙(여러 요일·간격·빠진 날·횟수)을 이어받음</summary>
    private Recurrence? BuildRecurrence(DateOnly start)
    {
        var key = U.Selected<string>(_repeat) ?? "none";
        DateOnly? until = _hasUntil.IsChecked == true ? _until.Value : null;
        return RecurrencePresets.Build(key, start, _local?.Recurrence, _local != null ? DateOnly.FromDateTime(_local.Start) : null, until);
    }

    private void UpdateRepeatInfo()
    {
        try
        {
            var r = BuildRecurrence(_startDate.Value);
            _repeatInfo.Text = r == null ? "" : "→ " + r.Describe(_startDate.Value);
            _repeatInfo.Visibility = r == null ? Visibility.Collapsed : Visibility.Visible;
            _untilRow.Visibility = r == null ? Visibility.Collapsed : Visibility.Visible;
        }
        catch { _repeatInfo.Text = ""; }
    }

    private void BuildHighlightRow()
    {
        _hlRow.Children.Clear();
        foreach (var (key, name, hex) in Palette.Highlighters)
        {
            var k = key;
            _hlRow.Children.Add(U.Swatch(Theme.Hex(hex), _highlight == key, () => { _highlight = _highlight == k ? null : k; BuildHighlightRow(); }, name, 28));
        }
        var none = U.Btn("없음", () => { _highlight = null; BuildHighlightRow(); }, "GhostPill");
        none.Padding = new Thickness(10, 4, 10, 4);
        _hlRow.Children.Add(none);
    }

    internal static ComboBox TimeCombo(TimeOnly t)
    {
        var cb = new ComboBox { IsEditable = true, Width = 104, MaxDropDownHeight = 280, ToolTip = "고르거나 직접 쓰기 (예: 14:30, 오후 3시)" };
        U.ApplyStyle(cb, "PillCombo");
        for (int m = 0; m < 24 * 60; m += 30) cb.Items.Add($"{m / 60:00}:{m % 60:00}");
        cb.Text = t.ToString("HH:mm");
        // 목록을 열면 지금 시각 근처로
        cb.DropDownOpened += (_, _) =>
        {
            var cur = ParseTime(cb.Text);
            if (cur == null) return;
            int idx = Math.Clamp((cur.Value.Hour * 60 + cur.Value.Minute) / 30, 0, cb.Items.Count - 1);
            cb.Dispatcher.BeginInvoke(new Action(() => (cb.ItemContainerGenerator.ContainerFromIndex(idx) as FrameworkElement)?.BringIntoView()),
                System.Windows.Threading.DispatcherPriority.Loaded);
        };
        return cb;
    }

    private TimeOnly _lastStart;

    private void ShiftEnd()
    {
        // 시작 시각을 옮기면 끝 시각도 같은 만큼 옮김
        var ns = ParseTime(_startTime.Text);
        var ne = ParseTime(_endTime.Text);
        if (ns == null || ne == null) return;
        var delta = ns.Value - _lastStart;
        if (delta != TimeSpan.Zero && _startDate.Value == _endDate.Value)
        {
            var moved = ne.Value.Add(delta);
            if (moved > ns.Value) _endTime.Text = moved.ToString("HH:mm");
            else _endTime.Text = ns.Value.AddHours(1).ToString("HH:mm");
        }
        _lastStart = ns.Value;
    }

    public static TimeOnly? ParseTime(string? s)
    {
        s = (s ?? "").Trim().Replace("시", ":").Replace("분", "").Replace(" ", "");
        bool pm = s.StartsWith("오후"), am = s.StartsWith("오전");
        s = s.Replace("오후", "").Replace("오전", "");
        if (TimeOnly.TryParseExact(s, new[] { "H:mm", "HH:mm", "H:m", "Hmm", "HHmm", "H" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            || TimeOnly.TryParse(s.TrimEnd(':'), CultureInfo.InvariantCulture, out t))
        {
            if (pm && t.Hour < 12) t = t.AddHours(12);
            if (am && t.Hour == 12) t = t.AddHours(-12);
            return t;
        }
        if (int.TryParse(s.TrimEnd(':'), out var h) && h >= 0 && h < 24) return new TimeOnly(pm && h < 12 ? h + 12 : h, 0);
        return null;
    }

    private void UpdateTimeEnabled()
    {
        bool timed = _allDay.IsChecked != true;
        _startTime.Visibility = _endTime.Visibility = timed ? Visibility.Visible : Visibility.Collapsed;
        CheckOverlap();
    }

    private (DateTime Start, DateTime End, bool AllDay)? ReadTimes()
    {
        var sd = _startDate.Value.ToDateTime(TimeOnly.MinValue);
        var ed = _endDate.Value.ToDateTime(TimeOnly.MinValue);
        bool allDay = _allDay.IsChecked == true;
        if (ed < sd) ed = sd;
        if (allDay) return (sd, ed.AddDays(1), true);
        var st = ParseTime(_startTime.Text);
        var et = ParseTime(_endTime.Text);
        if (st == null || et == null) return null;
        var s = DateTime.SpecifyKind(sd + st.Value.ToTimeSpan(), DateTimeKind.Unspecified);
        var e = DateTime.SpecifyKind(ed + et.Value.ToTimeSpan(), DateTimeKind.Unspecified);
        if (e <= s) e = s.AddHours(1);
        return (s, e, false);
    }

    private static string DurationLabel(TimeSpan d)
    {
        if (d.TotalDays >= 1 && d.Hours == 0 && d.Minutes == 0) return $"{(int)d.TotalDays}일";
        var parts = new List<string>();
        if (d.TotalHours >= 24) parts.Add($"{(int)d.TotalDays}일");
        if (d.Hours > 0) parts.Add($"{d.Hours}시간");
        if (d.Minutes > 0) parts.Add($"{d.Minutes}분");
        return string.Join(" ", parts);
    }

    private void CheckOverlap()
    {
        try
        {
            var t = ReadTimes();
            if (t == null) { _duration.Text = ""; _overlap.Visibility = Visibility.Collapsed; return; }
            _duration.Text = t.Value.AllDay
                ? (_endDate.Value > _startDate.Value ? $"{_endDate.Value.DayNumber - _startDate.Value.DayNumber + 1}일 동안" : "")
                : DurationLabel(t.Value.End - t.Value.Start);
            if (t.Value.AllDay) { _overlap.Visibility = Visibility.Collapsed; return; }
            var exceptRef = _local?.Id ?? _google?.Key;
            var hits = _host.View.FindOverlaps(t.Value.Start, t.Value.End, exceptRef);
            _overlapText.Text = hits.Count == 0 ? "" : "시간이 겹쳐요: " + string.Join(", ", hits.Take(3)) + (hits.Count > 3 ? $" 외 {hits.Count - 3}개" : "");
            _overlap.Visibility = hits.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        catch { _overlap.Visibility = Visibility.Collapsed; }
    }

    private List<int> ReadReminders()
    {
        int m = U.Selected<int>(_reminder);
        // 바꾸지 않았으면 원래 알림(여러 개일 수 있음)을 그대로 둠
        if (m == _initialReminderChoice && (_local != null || _google != null)) return _initialReminders.ToList();
        return m < 0 ? new List<int>() : new List<int> { m };
    }

    private bool _saving;

    private void Save()
    {
        if (_saving) return; // 구글에 올리는 동안 Enter를 또 눌러 두 번 저장되지 않게
        var times = ReadTimes();
        if (times == null) { Ask.Info(this, "시각을 알아보지 못했어요", "예: 09:30, 14:00, 오후 3시"); return; }
        var title = _title.Text.Trim();
        if (title.Length == 0) title = "새 일정";
        var (start, end, allDay) = times.Value;
        var target = U.Val<string>(_target) ?? "cat:" + CategoryItem.Personal;
        var rec = BuildRecurrence(DateOnly.FromDateTime(start));
        var note = _note.GetMarkup();

        if (_google != null) { SaveGoogleExisting(title, start, end, allDay, rec, note); return; }
        bool both = _destView != null && _dest == AppHost.DestBoth;
        if ((target.StartsWith("g:") || both) && !GoogleRrule.Supported(rec))
        {
            // 구글·네이버 캘린더에는 음력 반복이 없음 → 깃털에만 넣을지 물어봄
            int c = Ask.Choice(this, Emo.Moon, "음력 반복은 구글·네이버 캘린더에 넣을 수 없어요", "구글·네이버 캘린더는 음력 반복을 지원하지 않아요. 이 일정은 깃털에만 넣을까요?",
                ("취소", null), ("깃털에만 넣기", "Primary"));
            if (c != 1) return;
            target = _local != null ? "cat:" + (_local.CategoryId ?? CategoryItem.Personal) : "cat:" + _host.Settings.DefaultCategoryId;
            both = false;
        }
        if (both && U.Val<string>(_target2) is string naverTarget && target.StartsWith("g:"))
        {
            SaveBoth(target, naverTarget, title, start, end, allDay, rec, note);
            return;
        }
        if (target.StartsWith("g:") && _local != null) { MoveLocalToGoogle(target[2..], title, start, end, allDay, note); return; }
        if (target.StartsWith("g:")) { SaveGoogleNew(target[2..], title, start, end, allDay, rec, note); return; }

        var catId = target[4..];
        if (_destView != null && _dest == AppHost.DestLocal) _host.RememberTarget(AppHost.DestLocal, null);
        _host.Settings.LastEventTarget = target;
        _host.SaveSettings();
        if (_local != null && _occurrence != null && _local.Recurrence is { IsNone: false })
        {
            int choice = Ask.Choice(this, Emo.Repeat, "반복 일정이에요", "이 날 일정만 바꿀까요, 반복되는 일정 전부를 바꿀까요?",
                ("취소", null), ("이 날만", null), ("모든 반복", "Primary"));
            if (choice <= 0) return;
            if (choice == 1)
            {
                // 이 날을 반복에서 빼고, 따로 한 건 만듦
                var series = (EventItem)_local.Clone();
                series.Recurrence = series.Recurrence!.Clone();
                series.Recurrence.Exceptions ??= new();
                series.Recurrence.Exceptions.Add(_occurrence.Value);
                _host.Store.Save(series);
                var single = new EventItem();
                Fill(single, title, start, end, allDay, null, note, catId);
                _host.Store.Save(single);
                Done(start);
                return;
            }
            // 전체: 시작 날짜는 원래 시리즈 시작으로 두고 시각·길이만 반영
            var origStart = DateOnly.FromDateTime(_local.Start);
            var shift = DateOnly.FromDateTime(start).DayNumber - _occurrence.Value.DayNumber;
            var newStartDate = origStart.AddDays(shift);
            var dur = end - start;
            start = newStartDate.ToDateTime(TimeOnly.FromDateTime(start));
            end = start + dur;
            rec = BuildRecurrence(newStartDate);
        }
        var item = _local != null ? (EventItem)_local.Clone() : new EventItem();
        Fill(item, title, start, end, allDay, rec, note, catId);
        _host.Store.Save(item);
        Done(start);
    }

    private void Fill(EventItem item, string title, DateTime start, DateTime end, bool allDay, Recurrence? rec, string note, string catId)
    {
        item.Title = title;
        item.Start = start;
        item.End = end;
        item.AllDay = allDay;
        item.Recurrence = rec;
        item.Location = string.IsNullOrWhiteSpace(_location.Text) ? null : _location.Text.Trim();
        item.Note = string.IsNullOrWhiteSpace(note) ? null : note;
        item.Reminders = ReadReminders();
        item.IsDeadline = _deadline;
        item.Highlight = _highlight;
        item.CategoryId = catId;
    }

    private void Done(DateTime start)
    {
        _keeper.Finish();
        _host.Calendar?.GoTo(DateOnly.FromDateTime(start));
        Close();
    }

    private void SaveAnnotation(string googleKey, string title, DateTime start, string note) =>
        // 묶음('구글+네이버')은 그대로 두고 형광펜·메모·마감만 바꿈
        _host.SaveAnnotation(googleKey, _highlight, note, _deadline, title, DateOnly.FromDateTime(start));

    private GoogleEventDraft Draft(string title, DateTime start, DateTime end, bool allDay, Recurrence? rec) => new()
    {
        Summary = title, Start = start, End = end, AllDay = allDay, Recurrence = rec,
        Location = string.IsNullOrWhiteSpace(_location.Text) ? null : _location.Text.Trim(),
        Description = _description?.Text, Reminders = ReadReminders(), ColorId = _google?.ColorId,
    };

    private async void SaveGoogleExisting(string title, DateTime start, DateTime end, bool allDay, Recurrence? rec, string note)
    {
        _saving = true;
        IsEnabled = false;
        var g = _google!;
        var twin = _host.TwinOf(g); // 고치기 전에 찾아 둠 (고치면 날짜가 바뀔 수 있음)
        SaveAnnotation(g.Key, title, start, note);
        if (g.CanEdit)
        {
            bool includeRec = g.RecurringEventId == null && (U.Selected<string>(_repeat) ?? "none") != "none";
            try { await _host.Google.UpdateAsync(g, Draft(title, start, end, allDay, rec), includeRec, CancellationToken.None); }
            catch (Exception ex) { Diagnostics.Log("google update: " + ex.Message); }
            // '구글+네이버'로 묶인 다른 쪽도 같이 (형광펜·메모·마감 포함)
            if (twin is { CanEdit: true })
            {
                SaveAnnotation(twin.Key, title, start, note);
                var d2 = Draft(title, start, end, allDay, rec);
                d2.ColorId = null;
                try { await _host.Google.UpdateAsync(twin, d2, includeRec, CancellationToken.None); }
                catch (Exception ex) { Diagnostics.Log("twin update: " + ex.Message); }
            }
        }
        Done(start);
    }

    private async void SaveGoogleNew(string target, string title, DateTime start, DateTime end, bool allDay, Recurrence? rec, string note)
    {
        int bar = target.IndexOf('|');
        var account = target[..bar];
        var calId = target[(bar + 1)..];
        var svc = NaverEvents.IsNaver(account) ? "네이버" : "구글";
        _host.RememberTarget(svc == "네이버" ? AppHost.DestNaver : AppHost.DestGoogle, "g:" + target);
        _saving = true;
        IsEnabled = false;
        try
        {
            var created = await _host.Google.CreateAsync(account, calId, Draft(title, start, end, allDay, rec), CancellationToken.None);
            // 아직 못 올렸어도(인터넷 없음) 임시 키에 달아 두면, 올라갈 때 새 키로 옮겨 붙음
            if (created != null) SaveAnnotation(created.Key, title, start, note);
            if (created?.Pending == true) _host.Toast($"{svc} 캘린더에 올릴 준비가 됐어요", "인터넷이 연결되면 바로 올라가요", null);
        }
        catch (Exception ex)
        {
            _saving = false;
            IsEnabled = true;
            Ask.Info(this, $"{svc} 캘린더에 넣지 못했어요", ex.Message, Emo.Warn);
            return;
        }
        Done(start);
    }

    /// <summary>구글과 네이버에 함께 넣고 묶음</summary>
    private async void SaveBoth(string googleTarget, string naverTarget, string title, DateTime start, DateTime end, bool allDay, Recurrence? rec, string note)
    {
        _host.RememberTarget(AppHost.DestBoth, googleTarget);
        _host.RememberTarget(AppHost.DestBoth, naverTarget);
        _saving = true;
        IsEnabled = false;
        var d = Draft(title, start, end, allDay, rec);
        d.ColorId = null;
        var (g, n) = await _host.CreateBothAsync(googleTarget, naverTarget, d, _highlight, note, _deadline);
        if (g == null && n == null)
        {
            _saving = false;
            IsEnabled = true;
            return;
        }
        if (g?.Pending == true || n?.Pending == true) _host.Toast("구글·네이버 캘린더에 올릴 준비가 됐어요", "인터넷이 연결되면 바로 올라가요", null);
        Done(start);
    }

    /// <summary>깃털에만 있던 일정을 구글 캘린더로 옮김 — 구글에 새로 넣고, 올라가면 깃털 쪽 것은 휴지통으로 (반복이면 반복 전체)</summary>
    private async void MoveLocalToGoogle(string target, string title, DateTime start, DateTime end, bool allDay, string note)
    {
        var local = _local!;
        bool series = local.Recurrence is { IsNone: false };
        var svc = NaverEvents.IsNaver(target[..target.IndexOf('|')]) ? "네이버" : "구글";
        if (!Ask.Confirm(this, Emo.Calendar, $"{svc} 캘린더로 옮길까요?",
                series ? $"반복 일정 전체가 {svc} 캘린더로 옮겨지고, 휴대폰 등 다른 곳의 {svc} 캘린더에도 보여요. 깃털에만 있던 것은 휴지통으로 가요."
                       : $"{svc} 캘린더에 들어가고, 휴대폰 등 다른 곳의 {svc} 캘린더에도 보여요. 깃털에만 있던 것은 휴지통으로 가요.",
                "옮기기")) return;
        Recurrence? rec = null;
        if (series)
        {
            // 반복은 처음 날짜 그대로 두고 시각·길이만 이번에 고친 대로
            var origStart = DateOnly.FromDateTime(local.Start);
            var shift = _occurrence is DateOnly occ ? DateOnly.FromDateTime(start).DayNumber - occ.DayNumber : 0;
            var newStartDate = origStart.AddDays(shift);
            var dur = end - start;
            start = newStartDate.ToDateTime(TimeOnly.FromDateTime(start));
            end = start + dur;
            rec = BuildRecurrence(newStartDate);
            if (rec != null && local.Recurrence?.Exceptions is { Count: > 0 } ex && rec.Kind == local.Recurrence.Kind)
            {
                rec.Exceptions = ex.Select(d => d.AddDays(shift)).ToList();
            }
        }
        else rec = BuildRecurrence(DateOnly.FromDateTime(start));
        int bar = target.IndexOf('|');
        _host.RememberTarget(svc == "네이버" ? AppHost.DestNaver : AppHost.DestGoogle, "g:" + target);
        _saving = true;
        IsEnabled = false;
        try
        {
            var draft = Draft(title, start, end, allDay, rec);
            // 깃털 종일 일정의 '며칠 전 오전 9시' 알림을 구글 방식(0시 기준 몇 분 전)으로
            draft.Reminders = GoogleReminders.FromLocal(draft.Reminders, allDay);
            var created = await _host.Google.CreateAsync(target[..bar], target[(bar + 1)..], draft, CancellationToken.None);
            if (created == null) throw new InvalidOperationException($"{svc} 캘린더에 넣지 못했어요");
            SaveAnnotation(created.Key, title, start, note);
            // 구글이 받아 줬거나(또는 인터넷이 돌아오면 올라갈 준비가 됐으면) 깃털 쪽은 휴지통으로 — 되살릴 수 있음
            _host.Store.Delete(local.Id);
            _host.Toast(created.Pending ? $"{svc} 캘린더로 옮길 준비가 됐어요" : $"{svc} 캘린더로 옮겼어요",
                created.Pending ? "인터넷이 연결되면 바로 올라가요" : $"'{title}' — 이제 {svc} 캘린더와 함께 맞춰져요", null);
        }
        catch (Exception ex)
        {
            _saving = false;
            IsEnabled = true;
            Ask.Info(this, $"{svc} 캘린더로 옮기지 못했어요", ex.Message, Emo.Warn);
            return;
        }
        Done(start);
    }

    /// <summary>'내 할 일로 넣기' — 쓰던 제목·날짜·시각·메모·마감·반복을 들고 할 일 창으로 바꿈</summary>
    private void SwitchToTodo()
    {
        var target = U.Val<string>(_target) ?? "";
        var startT = ParseTime(_startTime.Text);
        var d = TodoEditorWindow.HandoffDraft(_host, _title.Text, _startDate.Value, _allDay.IsChecked != true ? startT : null,
            U.Selected<string>(_repeat), _deadline, _note.GetMarkup(), target.StartsWith("cat:") ? target[4..] : null);
        _keeper.Finish();
        TodoEditorWindow.ShowHandoff(_host, d, this);
        Close();
    }

    /// <summary>할 일 창에서 넘겨받을 때 쓰는 빈 일정 내용 (그 창이 채움)</summary>
    internal static Draft HandoffDraft(AppHost host, string title, DateOnly date, TimeOnly? time, string? repeat, bool deadline, string? note,
        string? target = null, string? dest = null, string? target2 = null)
    {
        var dd = dest ?? (target == null ? host.DefaultDestination() : null);
        target ??= host.DefaultTargetOf(dd == AppHost.DestBoth ? AppHost.DestGoogle : dd ?? AppHost.DestLocal);
        if (dd == AppHost.DestBoth) target2 ??= host.DefaultTargetOf(AppHost.DestNaver);
        var st = time ?? new TimeOnly(9, 0);
        var et = st.AddHours(1) < st ? new TimeOnly(23, 59) : st.AddHours(1);
        return new Draft
        {
            Key = "event:new:" + Ids.New(), Kind = "event", Title = title.Trim(),
            Fields = new Dictionary<string, string?>
            {
                ["title"] = title,
                ["target"] = target,
                ["dest"] = dd,
                ["target2"] = target2,
                ["allDay"] = time == null ? "1" : "0",
                ["sd"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["st"] = st.ToString("HH:mm"),
                ["ed"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["et"] = et.ToString("HH:mm"),
                ["repeat"] = repeat ?? "none",
                ["hasUntil"] = "0",
                ["until"] = date.AddMonths(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["reminder"] = host.Settings.DefaultEventReminder.ToString(CultureInfo.InvariantCulture),
                ["location"] = "",
                ["desc"] = "",
                ["deadline"] = deadline ? "1" : "0",
                ["highlight"] = null,
                ["note"] = note ?? "",
            },
        };
    }

    private async void Delete()
    {
        if (_google != null)
        {
            if (!_google.CanEdit) { Ask.Info(this, "지울 수 없어요", "읽기만 할 수 있는 달력이에요", Emo.Lock); return; }
            var twin = _host.TwinOf(_google);
            var where = twin != null ? "구글·네이버 캘린더 양쪽에서 지워져요." : _svc == "네이버" ? "네이버 캘린더에서 지워져요." : "구글 캘린더에서 지워져요. 구글 휴지통에서 30일 안에 되살릴 수 있어요.";
            if (!Ask.Confirm(this, Emo.Trash, $"'{_google.Summary}' 일정을 지울까요?", where, "지우기", true)) return;
            _keeper.Finish();
            foreach (var ev in twin is { CanEdit: true } ? new[] { _google, twin } : new[] { _google })
            {
                try { await _host.Google.DeleteAsync(ev, CancellationToken.None); }
                catch (Exception ex) { Diagnostics.Log("google delete: " + ex.Message); }
                var an = _host.Store.Get<AnnotationItem>(AnnotationItem.IdFor(ev.Key));
                if (an != null) _host.Store.Delete(an.Id);
            }
            Close();
            return;
        }
        if (_local == null) return;
        if (_occurrence != null && _local.Recurrence is { IsNone: false })
        {
            int choice = Ask.Choice(this, Emo.Trash, "반복 일정이에요", "이 날 일정만 지울까요, 반복 전체를 휴지통으로 옮길까요?",
                ("취소", null), ("이 날만", null), ("반복 전체", "DangerFill"));
            if (choice <= 0) return;
            if (choice == 1)
            {
                var series = (EventItem)_local.Clone();
                series.Recurrence = series.Recurrence!.Clone();
                series.Recurrence.Exceptions ??= new();
                series.Recurrence.Exceptions.Add(_occurrence.Value);
                _host.Store.Save(series);
                _keeper.Finish();
                Close();
                return;
            }
        }
        _keeper.Finish();
        _host.Store.Delete(_local.Id);
        var id = _local.Id;
        _host.Toast("일정을 휴지통으로 옮겼어요", $"'{_local.Title}' — 눌러서 되돌리기", () => _host.Store.Restore(id));
        Close();
    }
}
