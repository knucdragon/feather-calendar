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

    public static void ShowNew(AppHost host, DateOnly? date, string? title = null, bool deadline = false) =>
        new TodoEditorWindow(host, null, date, title, deadline).ShowAndFocus();

    public static void ShowEdit(AppHost host, TodoItem item) =>
        new TodoEditorWindow(host, item, item.Date, null, false).ShowAndFocus();

    private TodoEditorWindow(AppHost host, TodoItem? item, DateOnly? date, string? title, bool deadline)
        : base(item == null ? (deadline ? "새 마감" : "새 할 일") : "할 일 고치기", 520, 680, deadline && item == null ? Emo.Alarm : Emo.Check)
    {
        _host = host;
        _item = item;
        var root = new StackPanel();
        (var th, _title) = U.Input(item?.Title ?? title ?? "", deadline ? "무엇이 마감인가요?" : "무엇을 할까요?", "TitleBox");
        root.Children.Add(th);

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
        var fileCard = U.Card(U.V(U.Section(Emo.Clip, "파일", 13.5), fileRow, U.Hint("달력 칸에 파일을 끌어다 놓아도 할 일이 생겨요")));
        _note = new MarkupEditor(item?.Note ?? "") { Height = 130 };
        var noteCard = U.Card(U.V(U.Section(Emo.Memo, "메모", 13.5), _note));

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
        UpdateDateState();
        UpdateRepeatInfo();
        Loaded += (_, _) => { _title.Focus(); _title.SelectAll(); };
        _title.KeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Save(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Save(); } };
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
        _host.Store.Save(t);
        if (t.Date is DateOnly dd) _host.Calendar?.GoTo(dd);
        Close();
    }

    private void Delete()
    {
        if (_item == null) return;
        _host.Store.Delete(_item.Id);
        var id = _item.Id;
        _host.Toast("할 일을 휴지통으로 옮겼어요", $"'{_item.Title}' — 눌러서 되돌리기", () => _host.Store.Restore(id));
        Close();
    }
}
