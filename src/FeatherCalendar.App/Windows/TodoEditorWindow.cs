using System.Globalization;
using FeatherCalendar.App.Services;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>할 일 만들기·고치기 (날짜·알림 시각·반복·이월·마감·파일·메모)</summary>
internal sealed class TodoEditorWindow : FeatherWindow
{
    private readonly AppHost _host;
    private readonly TodoItem? _item;
    private readonly TextBox _title;
    private readonly CheckBox _hasDate;
    private readonly DateField _date;
    private readonly TextBlock _noDateHint;
    private readonly CheckBox _hasTime;
    private readonly ComboBox _time;
    private readonly ComboBox _repeat;
    private readonly CheckBox _carry;
    private bool _deadline;
    private readonly ComboBox _category;
    private readonly TextBox _file;
    private readonly MarkupEditor _note;
    private readonly TextBlock _repeatInfo;
    private readonly List<Action> _chipRefresh = new();
    private readonly TextBlock _deadlineHint;
    private readonly Border _fileCard, _noteCard;
    private readonly DraftKeeper _keeper;

    public static void ShowNew(AppHost host, DateOnly? date, string? title = null, bool deadline = false) =>
        new TodoEditorWindow(host, null, date, title, deadline).ShowAndFocus();

    public static void ShowEdit(AppHost host, TodoItem item) =>
        new TodoEditorWindow(host, item, item.Date, null, false).ShowAndFocus();

    /// <summary>지난번에 저장하지 못한 내용으로 편집 창 열기</summary>
    public static void OpenDraft(AppHost host, Draft d)
    {
        if (d.Key.StartsWith("todo:new:", StringComparison.Ordinal))
        {
            new TodoEditorWindow(host, null, null, null, false, d).ShowAndFocus();
            return;
        }
        if (host.Store.Get<TodoItem>(d.Key["todo:".Length..]) is TodoItem item) { ShowEdit(host, item); return; }
        // 원래 할 일이 없어졌으면 새 할 일로 이어 씀
        host.Drafts.Remove(d.Key);
        var copy = new Draft { Key = "todo:new:" + Ids.New(), Kind = "todo", Title = d.Title, Fields = d.Fields };
        new TodoEditorWindow(host, null, null, null, false, copy).ShowAndFocus();
    }

    /// <summary>일정 창에서 '내 할 일로 넣기'로 바꿨을 때 — 쓰던 내용을 그대로 들고 같은 자리에 엶</summary>
    public static void ShowHandoff(AppHost host, Draft d, Window? from)
    {
        var w = new TodoEditorWindow(host, null, null, null, d["deadline"] == "1", d, handoff: true);
        if (from != null)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = from.Left;
            w.Top = from.Top;
        }
        w.ShowAndFocus();
    }

    /// <summary>다른 창(일정 창·빠른 입력)에서 쓰던 내용을 할 일 창으로 넘길 때 쓰는 내용</summary>
    internal static Draft HandoffDraft(AppHost host, string title, DateOnly? date, TimeOnly? time, string? repeat, bool deadline, string? note, string? catId)
    {
        return new Draft
        {
            Key = "todo:new:" + Ids.New(), Kind = "todo", Title = title.Trim(),
            Fields = new Dictionary<string, string?>
            {
                ["title"] = title,
                ["cat"] = catId ?? host.Settings.DefaultCategoryId,
                ["hasDate"] = date != null ? "1" : "0",
                ["date"] = (date ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["hasTime"] = time != null ? "1" : "0",
                ["time"] = (time ?? new TimeOnly(9, 0)).ToString("HH:mm"),
                ["repeat"] = repeat ?? "none",
                ["carry"] = "1",
                ["deadline"] = deadline ? "1" : "0",
                ["file"] = "",
                ["note"] = note ?? "",
            },
        };
    }

    private TodoEditorWindow(AppHost host, TodoItem? item, DateOnly? date, string? title, bool deadline, Draft? draft = null, bool handoff = false)
        : base(item == null ? (deadline ? "새 마감" : "새 할 일") : "할 일 고치기", 520, 680, deadline && item == null ? Emo.Alarm : Emo.Check)
    {
        _host = host;
        _item = item;
        var root = new StackPanel();
        (var th, _title) = U.Input(item?.Title ?? title ?? "", deadline ? "무엇이 마감인가요?" : "무엇을 할까요?", "TitleBox");
        root.Children.Add(th);

        // ── 어디에 넣을까요: 구글 캘린더(일정) / 내 할 일
        if (item == null)
        {
            bool googleOn = host.Google.WritableCalendars().Any();
            var dest = U.Segmented(new (string, string, string?)[]
            {
                (Emo.Calendar, googleOn ? "구글 캘린더에 넣기" : "일정으로 넣기", googleOn ? "일정으로 바꿔 구글 캘린더에 넣어요 (휴대폰 등 다른 곳의 구글 캘린더와 함께 맞춰져요)" : "할 일 대신 일정으로 넣어요"),
                (Emo.Check, "내 할 일로 넣기", "구글에는 올리지 않고 깃털의 할 일로 넣어요 (체크해서 끝내는 할 일)"),
            }, 1, i => { if (i == 0) SwitchToEvent(); });
            dest.Margin = new Thickness(0, 14, 0, 0);
            root.Children.Add(dest);
        }

        // 분류
        var cats = host.Store.Live<CategoryItem>().OrderBy(c => c.Order)
            .Select(c => new Opt { Label = c.Name, Value = c.Id, Dot = Theme.Brush(c.Color) }).ToList();
        cats.Add(new Opt { Label = "분류 없음", Value = "", Dot = Theme.Brush(Theme.Faint) });
        var catNow = item != null ? item.CategoryId ?? "" : host.Settings.DefaultCategoryId;
        if (!cats.Any(c => (string?)c.Value == catNow)) catNow = "";
        _category = U.OptCombo(cats, catNow, "PillCombo");
        _category.HorizontalAlignment = HorizontalAlignment.Left;
        _category.MinWidth = 150;
        _category.Margin = new Thickness(0, 14, 0, 14);
        root.Children.Add(_category);

        // ── 언제
        var initialDate = item?.Date ?? date;
        _hasDate = U.Switch("날짜 정하기", initialDate != null);
        _hasDate.HorizontalAlignment = HorizontalAlignment.Right;
        _hasDate.Margin = new Thickness(0);
        _date = new DateField(initialDate ?? DateOnly.FromDateTime(DateTime.Today));
        _noDateHint = U.Hint("날짜가 없으면 끝낼 때까지 '오늘 할 일'에 계속 보여요");
        var whenHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_hasDate, Dock.Right);
        whenHead.Children.Add(_hasDate);
        var whenTitle = U.Section(Emo.Calendar, "언제");
        whenTitle.Margin = new Thickness(0);
        whenHead.Children.Add(whenTitle);
        _hasTime = new CheckBox { Content = "이 시각에 알림", IsChecked = item?.Time != null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        _time = EventEditorWindow.TimeCombo(item?.Time ?? new TimeOnly(9, 0));
        var timeRow = U.H(_hasTime, _time);
        timeRow.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(U.Card(U.V(whenHead, _date, _noDateHint, timeRow)));

        // ── 반복 · 넘기기
        _repeat = U.Combo(RecurrencePresets.All.Select(x => (x.Label, x.Key)), RecurrencePresets.KeyOf(item?.Recurrence), "PillCombo");
        _repeat.HorizontalAlignment = HorizontalAlignment.Left;
        _repeat.MinWidth = 180;
        _repeatInfo = new TextBlock { FontSize = 12.5, Foreground = Theme.Brush(Theme.AccentDeep), FontWeight = FontWeights.Medium, Margin = new Thickness(2, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        _carry = U.Switch("못 끝내면 다음 날로 넘기기", item?.CarryOver ?? true, null, "오늘 칸에 '↪ 2일'처럼 며칠째인지 보여요");
        var carryBox = new Border { BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(0, 10, 0, 0), Child = _carry };
        root.Children.Add(U.Card(U.V(U.Section(Emo.Repeat, "반복", 13.5), _repeat, _repeatInfo, U.Hint("반복 할 일은 날마다 따로 완료해요 (예: 매주 월요일 주간보고)"), carryBox)));

        // ── 더 넣기: 마감 · 파일 · 메모
        _deadline = item?.IsDeadline ?? deadline;
        (var fileHost, _file) = U.Input(item?.FilePath ?? "", "붙일 파일");
        _file.IsReadOnly = true;
        var fileRow = new DockPanel();
        var fileBtns = U.H(U.Btn("고르기", PickFile, "SoftPill"), U.Btn("열기", () => { if (_file.Text.Length > 0) AppHost.OpenUrl(_file.Text); }, "GhostPill"), U.Btn("빼기", () => _file.Text = "", "GhostPill"));
        fileBtns.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(fileBtns, Dock.Right);
        fileRow.Children.Add(fileBtns);
        fileRow.Children.Add(fileHost);
        var fileCard = _fileCard = U.Card(U.V(U.Section(Emo.Clip, "파일", 13.5), fileRow, U.Hint("달력 칸에 파일을 끌어다 놓아도 할 일이 생겨요")));
        _note = new MarkupEditor(item?.Note ?? "") { Height = 130 };
        var noteCard = _noteCard = U.Card(U.V(U.Section(Emo.Memo, "메모", 13.5), _note));

        var chips = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        var more = U.T("더 넣기", 12.5, FontWeights.Medium, Theme.Brush(Theme.Sub));
        more.Margin = new Thickness(2, 0, 10, 6);
        chips.Children.Add(more);
        chips.Children.Add(ToggleChip(Emo.Alarm, "마감", () => _deadline, () => _deadline = !_deadline));
        chips.Children.Add(SectionChip(Emo.Clip, "파일", fileCard, !string.IsNullOrEmpty(item?.FilePath)));
        chips.Children.Add(SectionChip(Emo.Memo, "메모", noteCard, !string.IsNullOrWhiteSpace(item?.Note)));
        root.Children.Add(chips);
        _deadlineHint = U.Hint("마감으로 표시해요 — 위쪽 D-day 띠와 D-7·D-3·D-1 알림에 나와요");
        _deadlineHint.Margin = new Thickness(4, -4, 0, 10);
        root.Children.Add(_deadlineHint);
        root.Children.Add(fileCard);
        root.Children.Add(noteCard);
        RefreshChips();
        SetBody(root);
        FitHeight();

        var left = new List<UIElement>();
        if (item != null)
        {
            left.Add(U.Btn(Emo.Clock, "이력", () => _host.OpenHistory(0, item.Id), "Ghost", "고치기 전 내용으로 되돌리기"));
            left.Add(U.Btn(Emo.Trash, "지우기", Delete, "Ghost"));
        }
        var save = U.Btn("저장", Save, "Primary", "저장 (Ctrl+Enter)");
        save.MinWidth = 84;
        SetFooter(left, new UIElement[] { U.Btn("닫기", Close), save });

        _repeat.SelectionChanged += (_, _) => UpdateRepeatInfo();
        _date.Changed += () => { _hasDate.IsChecked = true; UpdateDateState(); UpdateRepeatInfo(); };
        _hasDate.Click += (_, _) => UpdateDateState();
        // 시각을 고르거나 쓰면 알림도 켬
        _time.SelectionChanged += (_, _) => { if (_time.IsKeyboardFocusWithin || _time.IsDropDownOpen) _hasTime.IsChecked = true; };
        _time.PreviewKeyDown += (_, _) => _hasTime.IsChecked = true;
        // 알림을 끄면 시각 칸을 흐리게 (눌러서 고르면 알림이 켜짐)
        _hasTime.Checked += (_, _) => UpdateTimeLook();
        _hasTime.Unchecked += (_, _) => UpdateTimeLook();
        UpdateTimeLook();
        UpdateDateState();
        UpdateRepeatInfo();
        Loaded += (_, _) => { _title.Focus(); _title.SelectAll(); };
        _title.KeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Save(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Save(); } };

        // ── 작성 중 자동 저장
        var key = item != null ? "todo:" + item.Id : draft?.Key ?? "todo:new:" + Ids.New();
        _keeper = new DraftKeeper(host, this, key, "todo", Capture, () => _title.Text.Trim(), Save);
        draft ??= item != null ? host.Drafts.Get(key) : null;
        _keeper.Start(recaptureOnLoad: draft == null);
        if (draft != null && handoff) Apply(draft);
        else if (draft != null)
        {
            Apply(draft);
            Button? undo = null;
            if (item != null)
                undo = U.Btn("원래대로", () => { _keeper.Finish(); Close(); if (host.Store.Get<TodoItem>(item.Id) is TodoItem now) ShowEdit(host, now); }, "GhostPill", "저장하지 않은 내용을 지우고 원래 할 일로");
            root.Children.Insert(0, U.Notice(Emo.Floppy, "저장하지 못한 내용을 불러왔어요",
                $"{draft.SavedUtc.ToLocalTime():M월 d일 HH:mm}까지 쓰던 그대로예요. 저장을 눌러야 반영돼요", undo));
        }
    }

    private void UpdateTimeLook() => _time.Opacity = _hasTime.IsChecked == true ? 1 : 0.55;

    /// <summary>'구글 캘린더에 넣기' — 쓰던 제목·날짜·시각·반복·마감·메모를 들고 일정 창으로 바꿈</summary>
    private void SwitchToEvent()
    {
        var date = _hasDate.IsChecked == true ? _date.Value : DateOnly.FromDateTime(DateTime.Today);
        TimeOnly? time = _hasTime.IsChecked == true ? EventEditorWindow.ParseTime(_time.Text) : null;
        var d = EventEditorWindow.HandoffDraft(_host, _title.Text, date, time, U.Selected<string>(_repeat), _deadline, _note.GetMarkup());
        _keeper.Finish();
        EventEditorWindow.ShowHandoff(_host, d, this);
        Close();
    }

    // ───────────── 작성 중 자동 저장 ─────────────

    private Dictionary<string, string?> Capture() => new()
    {
        ["title"] = _title.Text,
        ["cat"] = U.Val<string>(_category),
        ["hasDate"] = _hasDate.IsChecked == true ? "1" : "0",
        ["date"] = _date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["hasTime"] = _hasTime.IsChecked == true ? "1" : "0",
        ["time"] = _time.Text,
        ["repeat"] = U.Selected<string>(_repeat),
        ["carry"] = _carry.IsChecked == true ? "1" : "0",
        ["deadline"] = _deadline ? "1" : "0",
        ["file"] = _file.Text,
        ["note"] = _note.GetMarkup(),
    };

    private void Apply(Draft d)
    {
        if (d["title"] is string t) _title.Text = t;
        if (d["cat"] is string c) U.SelectValue(_category, c);
        _hasDate.IsChecked = d["hasDate"] == "1";
        if (DateOnly.TryParseExact(d["date"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) _date.Value = day;
        if (d["time"] is string tm) _time.Text = tm;
        _hasTime.IsChecked = d["hasTime"] == "1";
        if (d["repeat"] is string rp) U.SelectValue(_repeat, rp);
        _carry.IsChecked = d["carry"] == "1";
        _deadline = d["deadline"] == "1";
        if (d["file"] is string f) _file.Text = f;
        if (d["note"] is string note) _note.Load(note);
        if (_file.Text.Length > 0) _fileCard.Visibility = Visibility.Visible;
        if (!string.IsNullOrWhiteSpace(Markup.ToPlain(_note.GetMarkup()))) _noteCard.Visibility = Visibility.Visible;
        RefreshChips();
        UpdateDateState();
        UpdateRepeatInfo();
        UpdateTimeLook();
    }

    private void UpdateDateState()
    {
        bool on = _hasDate.IsChecked == true;
        _date.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _noDateHint.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
    }

    private Button SectionChip(string emoji, string text, Border section, bool on)
    {
        section.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        return ToggleChip(emoji, text, () => section.Visibility == Visibility.Visible,
            () => section.Visibility = section.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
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

    private void UpdateRepeatInfo()
    {
        var start = _date.Value;
        var r = RecurrencePresets.Build(U.Selected<string>(_repeat) ?? "none", start, _item?.Recurrence, _item?.Date, _item?.Recurrence?.Until);
        _repeatInfo.Text = r == null ? "" : "→ " + r.Describe(start);
        _repeatInfo.Visibility = r == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PickFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "할 일에 붙일 파일" };
        if (dlg.ShowDialog(this) == true) _file.Text = dlg.FileName;
    }

    private void Save()
    {
        if (_hasTime.IsChecked == true && EventEditorWindow.ParseTime(_time.Text) == null)
        {
            Ask.Info(this, "알림 시각을 알아보지 못했어요", "예: 09:30, 14:00, 오후 3시");
            return;
        }
        var t = _item != null ? (TodoItem)_item.Clone() : new TodoItem();
        t.Title = _title.Text.Trim().Length == 0 ? "할 일" : _title.Text.Trim();
        t.Date = _hasDate.IsChecked == true ? _date.Value : null;
        t.Time = _hasTime.IsChecked == true ? EventEditorWindow.ParseTime(_time.Text) : null;
        var key = U.Selected<string>(_repeat) ?? "none";
        var start = t.Date ?? DateOnly.FromDateTime(DateTime.Today);
        if (key != "none" && t.Date == null) t.Date = start;
        // 같은 반복 종류면 기존 규칙(여러 요일·빠진 날·끝나는 날)을 그대로 이어받음
        t.Recurrence = RecurrencePresets.Build(key, start, _item?.Recurrence, _item?.Date, _item?.Recurrence?.Until);
        t.CarryOver = _carry.IsChecked == true;
        t.IsDeadline = _deadline;
        var cat = U.Val<string>(_category);
        t.CategoryId = string.IsNullOrEmpty(cat) ? null : cat;
        t.FilePath = _file.Text.Length > 0 ? _file.Text : null;
        var note = _note.GetMarkup();
        t.Note = string.IsNullOrWhiteSpace(note) ? null : note;
        if (_item == null && t.Order == 0) t.Order = DateTime.UtcNow.Ticks / 1e7;
        _keeper.Finish();
        _host.Store.Save(t);
        if (t.Date is DateOnly dd) _host.Calendar?.GoTo(dd);
        Close();
    }

    private void Delete()
    {
        if (_item == null) return;
        _keeper.Finish();
        _host.Store.Delete(_item.Id);
        var id = _item.Id;
        _host.Toast("할 일을 휴지통으로 옮겼어요", $"'{_item.Title}' — 눌러서 되돌리기", () => _host.Store.Restore(id));
        Close();
    }
}
