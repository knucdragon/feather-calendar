using System.Windows.Threading;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>하루 보기: 형광펜·일정·할 일·메모를 한 곳에서</summary>
internal sealed class DayEditorWindow : FeatherWindow
{
    private static readonly Dictionary<DateOnly, DayEditorWindow> OpenWindows = new();
    private readonly AppHost _host;
    private DateOnly _date;
    private readonly StackPanel _top = new();
    private readonly StackPanel _events = new();
    private readonly StackPanel _todos = new();
    private MarkupEditor _memo = null!;
    private readonly Border _memoHost = new();
    private readonly DispatcherTimer _memoTimer;
    private bool _memoDirty;
    private TextBox _newTodo = null!;

    public static void Open(AppHost host, DateOnly date)
    {
        if (OpenWindows.TryGetValue(date, out var w)) { w.ShowAndFocus(); return; }
        var win = new DayEditorWindow(host, date);
        win.ShowAndFocus();
    }

    private DayEditorWindow(AppHost host, DateOnly date) : base("하루 보기", 540, 780, Emo.Spiral)
    {
        _host = host;
        _date = date;
        _memoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _memoTimer.Tick += (_, _) => { _memoTimer.Stop(); SaveMemo(); };
        var root = new StackPanel();
        root.Children.Add(_top);

        // 일정
        var evHead = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var addEv = U.Btn("＋ 일정", () => _host.NewEvent(_date, null), "SoftPill");
        addEv.Padding = new Thickness(10, 4, 10, 4);
        DockPanel.SetDock(addEv, Dock.Right);
        evHead.Children.Add(addEv);
        var evTitle = U.Section(Emo.Calendar, "일정");
        evTitle.Margin = new Thickness(0);
        evHead.Children.Add(evTitle);
        root.Children.Add(U.Card(U.V(evHead, _events)));

        // 할 일
        var tdHead = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var addTd = U.Btn("＋ 자세히", () => _host.NewTodo(_date), "SoftPill", "날짜·알림·반복을 정해서 할 일 넣기");
        addTd.Padding = new Thickness(10, 4, 10, 4);
        DockPanel.SetDock(addTd, Dock.Right);
        tdHead.Children.Add(addTd);
        var tdTitle = U.Section(Emo.Check, "할 일");
        tdTitle.Margin = new Thickness(0);
        tdHead.Children.Add(tdTitle);
        (var newHost, _newTodo) = U.Input("", "＋ 할 일을 쓰고 Enter  (예: 보고서 초안 #업무)");
        newHost.Margin = new Thickness(0, 8, 0, 0);
        _newTodo.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddQuickTodo(); } };
        root.Children.Add(U.Card(U.V(tdHead, _todos, newHost)));

        // 메모
        var memoHint = U.Hint("글자를 고르고 색을 누르면 형광펜 · ☑ 단추로 체크 줄 · 쓰는 대로 저장돼요");
        root.Children.Add(U.Card(U.V(U.Section(Emo.Memo, "메모"), _memoHost, memoHint)));
        SetBody(root);

        LoadAll();
        OpenWindows[_date] = this;
        host.DataChanged += OnData;
        Closing += (_, _) => { _memoTimer.Stop(); if (_memoDirty) SaveMemo(); };
        Closed += (_, _) =>
        {
            host.DataChanged -= OnData;
            if (OpenWindows.TryGetValue(_date, out var w) && w == this) OpenWindows.Remove(_date);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Alt && (e.Key == Key.Left || e.SystemKey == Key.Left)) { e.Handled = true; Move(-1); }
            else if (Keyboard.Modifiers == ModifierKeys.Alt && (e.Key == Key.Right || e.SystemKey == Key.Right)) { e.Handled = true; Move(1); }
        };
    }

    private void Move(int days)
    {
        _memoTimer.Stop();
        if (_memoDirty) SaveMemo();
        if (OpenWindows.TryGetValue(_date, out var w) && w == this) OpenWindows.Remove(_date);
        _date = _date.AddDays(days);
        if (OpenWindows.TryGetValue(_date, out var other) && other != this) other.Close();
        OpenWindows[_date] = this;
        LoadAll();
    }

    private void GoToday()
    {
        var t = DateOnly.FromDateTime(DateTime.Today);
        if (t != _date) Move(t.DayNumber - _date.DayNumber);
    }

    private void OnData()
    {
        RefreshLists();
        // 다른 기기에서 메모가 바뀌었고 지금 쓰는 중이 아니면 새로 불러옴
        if (!_memo.Box.IsKeyboardFocusWithin && !_memoDirty)
        {
            var m = _host.Store.Get<DayMemoItem>(DayMemoItem.IdFor(_date));
            var cur = _memo.GetMarkup();
            if ((m?.Text ?? "") != cur) _memo.Load(m?.Text);
        }
    }

    private void LoadAll()
    {
        Title = $"{Theme.DateLabel(_date)} — 깃털 캘린더";
        var memo = _host.Store.Get<DayMemoItem>(DayMemoItem.IdFor(_date));
        _memo = new MarkupEditor(memo?.Text) { Height = 200 };
        _memo.Changed += () => { _memoDirty = true; _memoTimer.Stop(); _memoTimer.Start(); };
        _memoHost.Child = _memo;
        RefreshLists();
    }

    private void RefreshLists()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var day = _host.View.Build(_date, _date, today).GetValueOrDefault(_date);

        // 머리: 큰 날짜 · 이동 · 꼬리표 · 형광펜
        _top.Children.Clear();
        var head = new DockPanel { Margin = new Thickness(0, 2, 0, 10) };
        var nav = U.H(
            U.GlyphBtn("‹", () => Move(-1), "전날 (Alt+←)", 32, 18, null, Theme.Brush(Theme.Surface), Theme.Brush(Theme.LineStrong)),
            U.GlyphBtn("›", () => Move(1), "다음 날 (Alt+→)", 32, 18, null, Theme.Brush(Theme.Surface), Theme.Brush(Theme.LineStrong)));
        if (_date != today)
        {
            var back = U.Btn("오늘", GoToday, "SoftPill");
            back.Padding = new Thickness(10, 4, 10, 4);
            nav.Children.Insert(0, back);
        }
        nav.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(nav, Dock.Right);
        head.Children.Add(nav);
        bool red = day?.IsHoliday == true || _date.DayOfWeek == DayOfWeek.Sunday;
        var title = new TextBlock { FontFamily = Theme.Title, FontWeight = FontWeights.ExtraBold, Foreground = Theme.Brush(red ? Theme.Holiday : Theme.Ink), VerticalAlignment = VerticalAlignment.Center };
        title.Inlines.Add(new Run(_date.ToString(_date.Year == today.Year ? "M월 d일" : "yyyy년 M월 d일", Theme.Ko)) { FontSize = 26 });
        title.Inlines.Add(new Run("  " + _date.ToString("dddd", Theme.Ko)) { FontSize = 15, FontFamily = Theme.Body, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Sub) });
        head.Children.Add(title);
        _top.Children.Add(head);

        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        if (_date == today) chips.Children.Add(U.Chip("오늘", Theme.Accent));
        else chips.Children.Add(U.Chip(_date > today ? $"{_date.DayNumber - today.DayNumber}일 뒤" : $"{today.DayNumber - _date.DayNumber}일 전", Theme.Sub, 12, 0.12));
        if (day?.HolidayName != null) chips.Children.Add(U.Chip(day.HolidayName, Theme.Holiday));
        if (Lunar.InRange(_date)) { var l = Lunar.ToLunar(_date); chips.Children.Add(U.Chip($"음력 {(l.Leap ? "윤" : "")}{l.Month}월 {l.Day}일", Theme.Sub, 12, 0.12)); }
        chips.Children.Add(U.Chip(day?.IsWorkday == true ? "근무일" : "쉬는 날", day?.IsWorkday == true ? Theme.Sub : Theme.Ok, 12, 0.12));
        var (mw, wk) = WorkCalendar.MonthWeek(_date);
        chips.Children.Add(U.Chip($"{mw}월 {wk}주차", Theme.Sub, 12, 0.12));
        _top.Children.Add(chips);

        var hlRow = new StackPanel { Orientation = Orientation.Horizontal };
        var hlLabel = Emo.With(Emo.Crayon, "날짜 칸 형광펜", 17, 13, FontWeights.SemiBold, Theme.Brush(Theme.Ink));
        hlLabel.Margin = new Thickness(0, 0, 14, 0);
        hlRow.Children.Add(hlLabel);
        var hl = day?.Highlight;
        foreach (var (key, name, hex) in Palette.Highlighters)
        {
            var k = key;
            hlRow.Children.Add(U.Swatch(Theme.Hex(hex), hl == key, () => _host.SetHighlight(_date, hl == k ? null : k), $"날짜 칸을 {name}색으로", 26));
        }
        if (hl != null)
        {
            var clear = U.Btn("지우기", () => _host.SetHighlight(_date, null), "GhostPill");
            clear.Padding = new Thickness(8, 3, 8, 3);
            hlRow.Children.Add(clear);
        }
        _top.Children.Add(U.Card(hlRow, 12));

        // 일정
        _events.Children.Clear();
        if (day == null || day.Events.Count == 0) _events.Children.Add(EmptyLine(Emo.Coffee, "일정이 없어요"));
        else foreach (var e in day.Events)
            {
                var row = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 7, 8, 7), Cursor = Cursors.Hand, Background = Brushes.Transparent };
                var dock = new DockPanel();
                var bar = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = Theme.Brush(e.Color), Margin = new Thickness(0, 1, 10, 1) };
                DockPanel.SetDock(bar, Dock.Left);
                dock.Children.Add(bar);
                var time = new TextBlock { Text = TimeText(e), FontSize = 12, Foreground = Theme.Brush(Theme.Sub), Width = 48, VerticalAlignment = VerticalAlignment.Center, LineHeight = 16 };
                DockPanel.SetDock(time, Dock.Left);
                dock.Children.Add(time);
                var t = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                foreach (var ic in new[] { e.Overlaps ? Emo.Warn : null, e.IsDeadline ? Emo.Alarm : null })
                {
                    if (ic == null) continue;
                    var im = Emo.Img(ic, 16, ic == Emo.Warn ? "다른 일정과 시간이 겹쳐요" : "마감");
                    im.Margin = new Thickness(0, 0, 5, 0);
                    DockPanel.SetDock(im, Dock.Left);
                    dock.Children.Add(im);
                }
                var tr = new Run(e.Title) { FontWeight = FontWeights.SemiBold };
                if (e.Highlight != null) tr.Background = Theme.Brush(Palette.HighlighterHex(e.Highlight));
                t.Inlines.Add(tr);
                t.Inlines.Add(new LineBreak());
                t.Inlines.Add(new Run($"{_host.SourceLabel(e)}{(e.Location != null ? " · " + e.Location : "")}{(e.Recurring ? " · 반복" : "")}") { Foreground = Theme.Brush(Theme.Sub), FontSize = 12 });
                dock.Children.Add(t);
                row.Child = dock;
                row.MouseEnter += (_, _) => row.Background = Theme.Brush(Theme.Hover);
                row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
                var ee = e;
                row.MouseLeftButtonUp += (_, _) => _host.OpenEntry(ee);
                _events.Children.Add(row);
            }

        // 할 일
        _todos.Children.Clear();
        if (day == null || day.Todos.Count == 0) _todos.Children.Add(EmptyLine(Emo.Seedling, "할 일이 없어요"));
        else foreach (var t in day.Todos)
            {
                var tt = t;
                var row = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 6, 4, 6), Background = Brushes.Transparent };
                var dock = new DockPanel();
                var check = U.CircleCheck(t.Done, Theme.Hex(t.Color), 18, () => _host.ToggleTodo(tt.Item, tt.ShownOn));
                check.Margin = new Thickness(0, 0, 10, 0);
                DockPanel.SetDock(check, Dock.Left);
                dock.Children.Add(check);
                var edit = U.GlyphBtn("✎", () => _host.OpenTodo(tt.Item, tt.ShownOn), "자세히 고치기", 28, 13, Theme.Brush(Theme.Sub));
                edit.Opacity = 0.35;
                DockPanel.SetDock(edit, Dock.Right);
                dock.Children.Add(edit);
                var text = new TextBlock { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = t.Done ? Theme.Brush(Theme.Sub) : Theme.Brush(Theme.Ink), Cursor = Cursors.Hand };
                if (t.Item.IsDeadline)
                {
                    var im = Emo.Img(Emo.Alarm, 16, "마감");
                    im.Margin = new Thickness(0, 0, 5, 0);
                    DockPanel.SetDock(im, Dock.Left);
                    dock.Children.Add(im);
                }
                var r = new Run(t.Item.Title);
                if (t.Done) r.TextDecorations = TextDecorations.Strikethrough;
                text.Inlines.Add(r);
                if (t.CarriedDays > 0) text.Inlines.Add(new Run($"  ↪ {t.CarriedDays}일째") { Foreground = Theme.Brush(Theme.Warn), FontSize = 12, FontWeight = FontWeights.SemiBold });
                if (t.CarriedDays < 0) text.Inlines.Add(new Run("  오늘로 넘어감") { Foreground = Theme.Brush(Theme.Sub), FontSize = 12 });
                if (t.Item.IsRecurring) text.Inlines.Add(new Run("  · 반복") { Foreground = Theme.Brush(Theme.Sub), FontSize = 12 });
                if (t.Item.Time is TimeOnly tm) text.Inlines.Add(new Run($"  · {tm:HH:mm}") { Foreground = Theme.Brush(Theme.Sub), FontSize = 12 });
                if (t.Item.FilePath != null)
                {
                    var link = new Hyperlink(new Run("  · 파일 " + Path.GetFileName(t.Item.FilePath))) { Foreground = Theme.Brush(Theme.AccentDeep) };
                    var path = t.Item.FilePath;
                    link.Click += (_, _) => AppHost.OpenUrl(path);
                    text.Inlines.Add(link);
                }
                // 파일 글자(Hyperlink 안의 Run)를 누른 것이면 파일만 열고 편집 창은 열지 않음
                text.MouseLeftButtonUp += (_, e) => { if (!InLink(e.OriginalSource)) _host.OpenTodo(tt.Item, tt.ShownOn); };
                dock.Children.Add(text);
                row.Child = dock;
                row.MouseEnter += (_, _) => { row.Background = Theme.Brush(Theme.Hover); edit.Opacity = 1; };
                row.MouseLeave += (_, _) => { row.Background = Brushes.Transparent; edit.Opacity = 0.35; };
                _todos.Children.Add(row);
            }
    }

    /// <summary>시작·끝 시각 두 줄 — 며칠에 걸친 일정은 이 날 기준으로 (앞날부터 이어지면 '이어서', 다음 날로 넘어가면 '다음 날')</summary>
    private string TimeText(EventEntry e)
    {
        if (e.AllDay) return "종일";
        var dayStart = _date.ToDateTime(TimeOnly.MinValue);
        var dayEnd = dayStart.AddDays(1);
        if (e.Start <= dayStart && e.End >= dayEnd) return "종일";
        var a = e.Start < dayStart ? "이어서" : e.Start.ToString("HH:mm");
        var b = e.End > dayEnd ? "다음 날" : e.End == dayEnd ? "24:00" : e.End.ToString("HH:mm");
        return a + "\n" + b;
    }

    private static bool InLink(object? src)
    {
        for (var d = src as DependencyObject; d != null && d is not TextBlock; d = LogicalTreeHelper.GetParent(d))
            if (d is Hyperlink) return true;
        return false;
    }

    private static FrameworkElement EmptyLine(string emoji, string text)
    {
        var p = Emo.With(emoji, text, 18, 13, null, Theme.Brush(Theme.Sub));
        p.Margin = new Thickness(6, 4, 0, 4);
        return p;
    }

    private void AddQuickTodo()
    {
        var text = _newTodo.Text.Trim();
        if (text.Length == 0) return;
        var q = QuickParser.Parse("할일 " + text, _date);
        var t = new TodoItem
        {
            Title = q.Title,
            Date = q.DateGiven ? q.Date : _date,
            IsDeadline = q.IsDeadline,
            Recurrence = q.Recurrence,
            Time = q.Start,
            CategoryId = _host.CategoryIdByName(q.Category) ?? _host.Settings.DefaultCategoryId,
            Order = DateTime.UtcNow.Ticks / 1e7,
        };
        _host.Store.Save(t);
        _newTodo.Text = "";
    }

    private void SaveMemo()
    {
        _memoDirty = false;
        _host.SetDayMemo(_date, _memo.GetMarkup());
    }
}
