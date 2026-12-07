using System.Windows.Threading;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>하루 자세히 보기: 형광펜·일정·할 일·메모를 한 곳에서</summary>
internal sealed class DayEditorWindow : FeatherWindow
{
    private static readonly Dictionary<DateOnly, DayEditorWindow> OpenWindows = new();
    private readonly AppHost _host;
    private DateOnly _date;
    private readonly StackPanel _top = new();
    private readonly StackPanel _events = new();
    private readonly StackPanel _todos = new();
    private readonly StackPanel _hlRow = new() { Orientation = Orientation.Horizontal };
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

    private DayEditorWindow(AppHost host, DateOnly date) : base("", 520, 720)
    {
        _host = host;
        _date = date;
        _memoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _memoTimer.Tick += (_, _) => { _memoTimer.Stop(); SaveMemo(); };
        var root = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
        root.Children.Add(_top);
        root.Children.Add(U.Card(U.V(U.Head("형광펜", 14), _hlRow)));
        var evHead = new DockPanel();
        var addEv = U.Btn("＋ 일정", () => _host.NewEvent(_date, null), "Ghost");
        DockPanel.SetDock(addEv, Dock.Right);
        evHead.Children.Add(addEv);
        evHead.Children.Add(U.Head("일정", 14));
        root.Children.Add(U.Card(U.V(evHead, _events)));
        var tdHead = new DockPanel();
        var addTd = U.Btn("자세히 추가", () => _host.NewTodo(_date), "Ghost");
        DockPanel.SetDock(addTd, Dock.Right);
        tdHead.Children.Add(addTd);
        tdHead.Children.Add(U.Head("할 일", 14));
        (var newHost, _newTodo) = U.Input("", "할 일을 쓰고 Enter (예: 보고서 초안 #업무)");
        _newTodo.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddQuickTodo(); } };
        root.Children.Add(U.Card(U.V(tdHead, _todos, newHost)));
        root.Children.Add(U.Card(U.V(U.Head("메모", 14), U.Sub("글자를 고르고 형광펜 색을 누르면 칠해져요 · ☑로 체크 상자 줄 · 쓰는 대로 저장", 11.5), _memoHost)));
        var close = U.Btn("닫기", Close, "Primary");
        close.HorizontalAlignment = HorizontalAlignment.Right;
        root.Children.Add(close);
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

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
            if (Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.Left) { e.Handled = true; Move(-1); }
            else if (Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.Right) { e.Handled = true; Move(1); }
        };
    }

    private void Move(int days)
    {
        _memoTimer.Stop();
        if (_memoDirty) SaveMemo();
        if (OpenWindows.TryGetValue(_date, out var w) && w == this) OpenWindows.Remove(_date);
        _date = _date.AddDays(days);
        OpenWindows[_date] = this;
        LoadAll();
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
        _memo = new MarkupEditor(memo?.Text) { Height = 220 };
        _memo.Changed += () => { _memoDirty = true; _memoTimer.Stop(); _memoTimer.Start(); };
        _memoHost.Child = _memo;
        RefreshLists();
    }

    private void RefreshLists()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var day = _host.View.Build(_date, _date, today).GetValueOrDefault(_date);

        _top.Children.Clear();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var nav = U.H(U.Btn("◀", () => Move(-1), "Ghost", "전날 (Alt+←)"), U.Btn("▶", () => Move(1), "Ghost", "다음 날 (Alt+→)"));
        DockPanel.SetDock(nav, Dock.Right);
        head.Children.Add(nav);
        var title = new TextBlock { Text = _date.ToString("yyyy년 M월 d일 (dddd)", Theme.Ko), FontFamily = Theme.Title, FontSize = 22, FontWeight = FontWeights.ExtraBold, Foreground = Theme.Brush(Theme.Ink) };
        var info = new List<string>();
        if (Lunar.InRange(_date)) { var l = Lunar.ToLunar(_date); info.Add($"음력 {(l.Leap ? "윤" : "")}{l.Month}월 {l.Day}일"); }
        if (day?.HolidayName != null) info.Add(day.HolidayName);
        info.Add(day?.IsWorkday == true ? "근무일" : "쉬는 날");
        var (mw, wk) = WorkCalendar.MonthWeek(_date);
        info.Add($"{mw}월 {wk}주차");
        if (_date == today) info.Insert(0, "오늘");
        else info.Insert(0, _date > today ? $"{_date.DayNumber - today.DayNumber}일 뒤" : $"{today.DayNumber - _date.DayNumber}일 전");
        head.Children.Add(U.V(title, U.Sub(string.Join(" · ", info), 12.5)));
        _top.Children.Add(head);

        // 형광펜
        _hlRow.Children.Clear();
        var hl = day?.Highlight;
        foreach (var (key, name, hex) in Palette.Highlighters)
        {
            var k = key;
            _hlRow.Children.Add(U.Swatch(Theme.Hex(hex), hl == key, () => _host.SetHighlight(_date, hl == k ? null : k), $"날짜 칸을 {name}색으로", 26));
        }
        _hlRow.Children.Add(U.Btn("지우기", () => _host.SetHighlight(_date, null), "Ghost"));

        // 일정
        _events.Children.Clear();
        if (day == null || day.Events.Count == 0) _events.Children.Add(U.Sub("일정이 없어요"));
        else foreach (var e in day.Events)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Cursor = Cursors.Hand, Background = Brushes.Transparent };
                var bar = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = Theme.Brush(e.Color), Margin = new Thickness(0, 2, 8, 2) };
                DockPanel.SetDock(bar, Dock.Left);
                row.Children.Add(bar);
                var t = new TextBlock { FontSize = 13.5, TextWrapping = TextWrapping.Wrap };
                if (e.Overlaps) t.Inlines.Add(new Run("⚠ ") { Foreground = Theme.Brush(Theme.Warn) });
                if (e.IsDeadline) t.Inlines.Add(new Run("⏰ "));
                t.Inlines.Add(new Run(e.AllDay ? "종일  " : $"{e.Start:HH:mm}~{e.End:HH:mm}  ") { Foreground = Theme.Brush(Theme.Sub) });
                var tr = new Run(e.Title) { FontWeight = FontWeights.SemiBold };
                if (e.Highlight != null) tr.Background = Theme.Brush(Palette.HighlighterHex(e.Highlight));
                t.Inlines.Add(tr);
                t.Inlines.Add(new Run($"   {e.CalendarName}{(e.Location != null ? " · " + e.Location : "")}") { Foreground = Theme.Brush(Theme.Sub), FontSize = 12 });
                row.Children.Add(t);
                var ee = e;
                row.MouseLeftButtonUp += (_, _) => _host.OpenEntry(ee);
                _events.Children.Add(row);
            }

        // 할 일
        _todos.Children.Clear();
        if (day == null || day.Todos.Count == 0) _todos.Children.Add(U.Sub("할 일이 없어요"));
        else foreach (var t in day.Todos)
            {
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var cb = new CheckBox { IsChecked = t.Done, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                var tt = t;
                cb.Click += (_, _) => _host.ToggleTodo(tt.Item, tt.ShownOn);
                DockPanel.SetDock(cb, Dock.Left);
                row.Children.Add(cb);
                var edit = U.Btn("✎", () => _host.OpenTodo(tt.Item, tt.ShownOn), "Ghost", "고치기");
                DockPanel.SetDock(edit, Dock.Right);
                row.Children.Add(edit);
                var text = new TextBlock { FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = t.Done ? Theme.Brush(Theme.Sub) : Theme.Brush(Theme.Ink) };
                if (t.Item.IsDeadline) text.Inlines.Add(new Run("⏰ "));
                if (t.CarriedDays > 0) text.Inlines.Add(new Run($"↪ {t.CarriedDays}일째  ") { Foreground = Theme.Brush(Theme.Warn) });
                if (t.CarriedDays < 0) text.Inlines.Add(new Run("(오늘로 넘어감) ") { Foreground = Theme.Brush(Theme.Sub) });
                var r = new Run(t.Item.Title);
                if (t.Done) r.TextDecorations = TextDecorations.Strikethrough;
                text.Inlines.Add(r);
                if (t.Item.IsRecurring) text.Inlines.Add(new Run("  🔁") { FontSize = 11 });
                if (t.Item.Time is TimeOnly tm) text.Inlines.Add(new Run($"  {tm:HH:mm}") { Foreground = Theme.Brush(Theme.Sub), FontSize = 12 });
                if (t.Item.FilePath != null)
                {
                    var link = new Hyperlink(new Run("  📎 " + Path.GetFileName(t.Item.FilePath)));
                    var path = t.Item.FilePath;
                    link.Click += (_, _) => AppHost.OpenUrl(path);
                    text.Inlines.Add(link);
                }
                row.Children.Add(text);
                _todos.Children.Add(row);
            }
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
