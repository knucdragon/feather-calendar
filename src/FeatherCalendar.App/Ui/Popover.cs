using System.Windows.Shapes;

namespace FeatherCalendar.App.Ui;

/// <summary>
/// 단추 옆에 뜨는 작은 카드 (날짜 칸 메뉴·날짜 고르기·더 보기 메뉴).
/// 밖을 누르거나 Esc를 누르면 닫힘
/// </summary>
internal static class Popover
{
    private static readonly List<Popup> Open = new();

    public static bool AnyOpen => Open.Count > 0;

    public static Popup Show(UIElement target, UIElement content, PlacementMode mode = PlacementMode.Bottom, double hOffset = 0, double vOffset = 6, Action? closed = null)
    {
        var card = Card(content);
        var p = new Popup
        {
            Child = card, PlacementTarget = target, Placement = mode, StaysOpen = false, AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade, HorizontalOffset = hOffset - 12, VerticalOffset = vOffset - 4, UseLayoutRounding = true,
        };
        card.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; p.IsOpen = false; } };
        p.Closed += (_, _) =>
        {
            Open.Remove(p);
            try { closed?.Invoke(); } catch (Exception ex) { Diagnostics.Log("popover: " + ex.Message); }
        };
        Open.Add(p);
        p.IsOpen = true;
        return p;
    }

    /// <summary>떠 있는 카드 모양 (화면 점검에서도 씀)</summary>
    public static FrameworkElement Card(UIElement content)
    {
        var face = new Border
        {
            Background = Theme.Brush(Theme.Surface), BorderBrush = Theme.Brush(Theme.LineStrong), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18), Padding = new Thickness(10), Margin = new Thickness(12, 4, 12, 16), Child = content,
        };
        var card = U.Floating(face, Theme.Shadow(20, 4, 0.14));
        TextElement.SetFontFamily(card, Theme.Body);
        TextElement.SetFontSize(card, 13);
        TextElement.SetForeground(card, Theme.Brush(Theme.Ink));
        TextOptions.SetTextFormattingMode(card, TextFormattingMode.Display);
        return card;
    }

    public static void CloseAll()
    {
        foreach (var p in Open.ToList()) p.IsOpen = false;
    }

    /// <summary>메뉴 한 줄 (그림 + 글, 넓게)</summary>
    public static Button Item(string emoji, string text, Action onClick, bool danger = false, string? keys = null)
    {
        var dock = new DockPanel { LastChildFill = true };
        var img = Emo.Img(emoji, 17);
        img.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(img, Dock.Left);
        dock.Children.Add(img);
        if (keys != null)
        {
            var k = new TextBlock { Text = keys, FontSize = 11.5, Foreground = Theme.Brush(Theme.Faint), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(k, Dock.Right);
            dock.Children.Add(k);
        }
        dock.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5 });
        var b = new Button
        {
            Content = dock, HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8, 12, 8), Margin = new Thickness(0, 0, 0, 1),
        };
        U.ApplyStyle(b, "Ghost");
        b.Padding = new Thickness(10, 8, 12, 8);
        if (danger) b.Foreground = Theme.Brush(Theme.Holiday);
        b.Click += (_, _) => { CloseAll(); U.Run(onClick); };
        return b;
    }

    /// <summary>메뉴 카드 (줄 목록)</summary>
    public static Popup Menu(UIElement target, IEnumerable<UIElement> items, PlacementMode mode = PlacementMode.Bottom, double minWidth = 220)
    {
        var v = new StackPanel { MinWidth = minWidth };
        foreach (var i in items) v.Children.Add(i);
        return Show(target, v, mode);
    }

    public static UIElement Sep() => new Rectangle { Height = 1, Fill = Theme.Brush(Theme.Line), Margin = new Thickness(6, 5, 6, 5) };
}

/// <summary>확인·선택·입력 창 (윈도 기본 메시지 상자 대신 우리 모양)</summary>
internal static class Ask
{
    private sealed class Dlg : FeatherWindow
    {
        public int Result = -1;
        public Dlg(string emoji, string title, double width) : base(title, width, 260, emoji)
        {
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            ShowInTaskbar = false;
        }

        public void Build(UIElement body, IEnumerable<UIElement> left, IEnumerable<UIElement> right)
        {
            SetBody(body, false, new Thickness(22, 2, 22, 18));
            SetFooter(left, right);
        }
    }

    private static Dlg Make(Window? owner, string emoji, string title, double width = 420)
    {
        var w = new Dlg(emoji, title, width);
        var o = owner ?? Application.Current?.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive && x is FeatherWindow);
        if (o != null && o.IsVisible) { w.Owner = o; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else w.Topmost = true;
        return w;
    }

    private static UIElement Body(string title, string? body, UIElement? extra = null)
    {
        var v = new StackPanel();
        v.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(body))
            v.Children.Add(new TextBlock { Text = body, FontSize = 13, Foreground = Theme.Brush(Theme.Sub), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), LineHeight = 20 });
        if (extra != null) { if (extra is FrameworkElement fe) fe.Margin = new Thickness(0, 14, 0, 0); v.Children.Add(extra); }
        return v;
    }

    /// <summary>단추 여럿 중 고르기 — 고른 번호 (닫으면 -1). 단추 모양: "Primary"·"Danger"·null</summary>
    public static int Choice(Window? owner, string emoji, string title, string? body, params (string Label, string? Style)[] buttons)
    {
        var w = Make(owner, emoji, title);
        var right = new List<UIElement>();
        for (int i = 0; i < buttons.Length; i++)
        {
            int idx = i;
            var b = U.Btn(buttons[i].Label, () => { w.Result = idx; w.Close(); }, buttons[i].Style);
            b.MinWidth = 72;
            if (buttons[i].Style == "Primary") b.IsDefault = true;
            right.Add(b);
        }
        w.Build(Body(title, body), Array.Empty<UIElement>(), right);
        w.HeadTitle = "깃털 캘린더";
        w.ShowDialog();
        return w.Result;
    }

    public static bool Confirm(Window? owner, string emoji, string title, string? body, string ok = "확인", bool danger = false) =>
        Choice(owner, emoji, title, body, ("취소", null), (ok, danger ? "DangerFill" : "Primary")) == 1;

    public static void Info(Window? owner, string title, string? body, string emoji = Emo.Bulb)
    {
        try { Choice(owner, emoji, title, body, ("확인", "Primary")); }
        catch (Exception ex) { Diagnostics.Log("ask: " + ex.Message); }
    }

    /// <summary>글 한 줄 받기 (취소하면 null)</summary>
    public static string? Text(Window? owner, string emoji, string title, string value, string? placeholder = null)
    {
        var w = Make(owner, emoji, title, 400);
        var (host, box) = U.Input(value, placeholder);
        string? result = null;
        void Ok() { result = box.Text; w.Close(); }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ok(); } };
        var ok = U.Btn("확인", Ok, "Primary");
        w.Build(Body(title, null, host), Array.Empty<UIElement>(), new UIElement[] { U.Btn("취소", w.Close), ok });
        w.HeadTitle = "깃털 캘린더";
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        w.ShowDialog();
        return result;
    }

    /// <summary>안내 + 길게 보여 줄 글 (동기화 코드 등)</summary>
    public static void Show(Window? owner, string emoji, string title, string? body, UIElement extra, params (string Label, Action Run, string? Style)[] buttons)
    {
        var w = Make(owner, emoji, title, 460);
        var right = new List<UIElement>();
        foreach (var (label, run, style) in buttons) right.Add(U.Btn(label, run, style));
        right.Add(U.Btn("닫기", w.Close, buttons.Length == 0 ? "Primary" : null));
        w.Build(Body(title, body, extra), Array.Empty<UIElement>(), right);
        w.HeadTitle = "깃털 캘린더";
        w.ShowDialog();
    }
}

/// <summary>날짜 고르기 단추: "12월 7일 (월)"을 누르면 작은 달력이 뜸</summary>
internal sealed class DateField : Button
{
    private DateOnly _value;
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };

    public event Action? Changed;

    public DateField(DateOnly value)
    {
        U.ApplyStyle(this, "Pill");
        Background = Theme.Brush(Theme.Hover);
        BorderBrush = Theme.Brush(Theme.Hover);
        Padding = new Thickness(11, 6, 13, 6);
        Margin = new Thickness(0, 0, 6, 0);
        HorizontalAlignment = HorizontalAlignment.Left;
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        var img = Emo.Img(Emo.Calendar, 15);
        img.Margin = new Thickness(0, 0, 7, 0);
        p.Children.Add(img);
        p.Children.Add(_text);
        Content = p;
        Value = value;
        Click += (_, _) => OpenPicker();
    }

    public DateOnly Value
    {
        get => _value;
        set
        {
            _value = value;
            var today = DateOnly.FromDateTime(DateTime.Today);
            _text.Text = value.Year == today.Year ? value.ToString("M월 d일 (ddd)", Theme.Ko) : value.ToString("yyyy년 M월 d일 (ddd)", Theme.Ko);
        }
    }

    private void OpenPicker()
    {
        Popup? pop = null;
        var cal = new MiniMonth(_value, d =>
        {
            Value = d;
            if (pop != null) pop.IsOpen = false;
            Changed?.Invoke();
        });
        pop = Popover.Show(this, cal);
    }
}

/// <summary>작은 달 달력 (날짜 고르기용) — 오늘 동그라미, 고른 날 채움, 공휴일 빨강</summary>
internal sealed class MiniMonth : StackPanel
{
    private DateOnly _month;
    private readonly DateOnly _selected;
    private readonly Action<DateOnly> _pick;
    private readonly TextBlock _title = new() { FontSize = 14.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly UniformGrid _grid = new() { Columns = 7 };

    public MiniMonth(DateOnly selected, Action<DateOnly> pick)
    {
        _selected = selected;
        _pick = pick;
        _month = new DateOnly(selected.Year, selected.Month, 1);
        Width = 7 * 36;
        var head = new DockPanel { Margin = new Thickness(4, 0, 0, 6) };
        var nav = U.H(
            U.GlyphBtn("‹", () => Go(-1), "지난달", 28, 17, Theme.Brush(Theme.Sub)),
            U.GlyphBtn("›", () => Go(1), "다음 달", 28, 17, Theme.Brush(Theme.Sub)));
        DockPanel.SetDock(nav, Dock.Right);
        head.Children.Add(nav);
        var todayBtn = U.Btn("오늘", () => _pick(DateOnly.FromDateTime(DateTime.Today)), "SoftPill");
        todayBtn.Padding = new Thickness(9, 3, 9, 3);
        todayBtn.FontSize = 11.5;
        todayBtn.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(todayBtn, Dock.Right);
        head.Children.Add(todayBtn);
        head.Children.Add(_title);
        Children.Add(head);
        var dow = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 2) };
        string[] names = { "일", "월", "화", "수", "목", "금", "토" };
        for (int i = 0; i < 7; i++)
            dow.Children.Add(new TextBlock
            {
                Text = names[i], FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = Theme.Brush(i == 0 ? Theme.Holiday : i == 6 ? Theme.Saturday : Theme.Sub),
            });
        Children.Add(dow);
        Children.Add(_grid);
        Render();
        PreviewMouseWheel += (_, e) => { e.Handled = true; Go(e.Delta > 0 ? -1 : 1); };
    }

    private void Go(int months) { _month = _month.AddMonths(months); Render(); }

    private void Render()
    {
        _title.Text = _month.ToString("yyyy년 M월", Theme.Ko);
        _grid.Children.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var first = _month.AddDays(-(int)_month.DayOfWeek);
        for (int i = 0; i < 42; i++)
        {
            var d = first.AddDays(i);
            bool other = d.Month != _month.Month;
            bool sel = d == _selected, isToday = d == today;
            bool red = d.DayOfWeek == DayOfWeek.Sunday || KoreanHolidays.NameOf(d) != null;
            var fg = sel ? Brushes.White
                : red ? Theme.Brush(Theme.Holiday)
                : d.DayOfWeek == DayOfWeek.Saturday ? Theme.Brush(Theme.Saturday)
                : Theme.Brush(Theme.Ink);
            var cell = new Border
            {
                Width = 32, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(2, 1, 2, 1), Cursor = Cursors.Hand,
                Background = sel ? Theme.Brush(Theme.Accent) : Brushes.Transparent,
                BorderBrush = Theme.Brush(Theme.Accent), BorderThickness = new Thickness(isToday && !sel ? 1.5 : 0),
                Opacity = other ? 0.4 : 1, ToolTip = KoreanHolidays.NameOf(d),
                Child = new TextBlock { Text = d.Day.ToString(), FontSize = 12.5, Foreground = fg, FontWeight = sel || isToday ? FontWeights.SemiBold : FontWeights.Normal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            if (!sel)
            {
                cell.MouseEnter += (_, _) => cell.Background = Theme.Brush(Theme.Hover);
                cell.MouseLeave += (_, _) => cell.Background = Brushes.Transparent;
            }
            var dd = d;
            cell.MouseLeftButtonUp += (_, e) => { e.Handled = true; _pick(dd); };
            _grid.Children.Add(cell);
        }
    }
}
