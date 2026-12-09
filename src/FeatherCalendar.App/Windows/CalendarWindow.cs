using System.Windows.Interop;
using System.Windows.Shapes;
using FeatherCalendar.App.Native;
using FeatherCalendar.App.Ui;
using WinForms = System.Windows.Forms;

namespace FeatherCalendar.App.Windows;

/// <summary>
/// 바탕화면 달력. 큰 달력(바탕화면 대부분을 쓰는 한 달)과 작은 위젯(작은 달력 + 고른 날 목록) 두 모양.
/// 종이 카드 한 장 위에 그리고, 바탕화면이 어두우면 어두운 종이로 바뀜.
/// 바탕화면 층에 붙어 있고 눌러도 앞으로 나오지 않음. 편집은 따로 뜨는 창에서.
/// </summary>
internal sealed class CalendarWindow : Window
{
    private readonly AppHost _host;
    private DateOnly _month;
    private DateOnly _selected;
    private Pal _pal = Pal.Light;
    private readonly Border _root = new();
    private Dictionary<DateOnly, DayData> _days = new();
    private Point _dragStart;
    private bool _placing;
    private Size _renderedSize;

    public CalendarWindow(AppHost host)
    {
        _host = host;
        // 달력을 누르면 구글에서 바뀐 것을 바로 한 번 받아 봄 (휴대폰에서 방금 넣은 일정도 곧바로 보이게)
        Activated += (_, _) => _host.PollGoogle();
        var today = DateOnly.FromDateTime(DateTime.Today);
        _month = new DateOnly(today.Year, today.Month, 1);
        _selected = today;
        Title = "깃털 캘린더";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = Theme.Body;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        Content = _root;
        AllowDrop = true;
        SourceInitialized += (_, _) =>
        {
            DesktopPinner.Pin(this, noActivate: true);
            var src = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            src?.AddHook(WndProc);
        };
        SizeChanged += (_, e) =>
        {
            SizeChangedCount++;
            if (_placing) return;
            // 크기가 실제로 달라졌을 때만 다시 그림 (같은 크기로 오는 알림에 다시 그리면 끝없이 돌 수 있음).
            // 작은 위젯은 높이가 내용에 맞춰 바뀌므로 너비만 봄 (그리고 나서 높이가 바뀌어 한 번 더 그리지 않게)
            bool sameW = Math.Abs(e.NewSize.Width - _renderedSize.Width) < 1;
            if (sameW && (Mode == WidgetMode.Mini || Math.Abs(e.NewSize.Height - _renderedSize.Height) < 1)) return;
            Render();
        };
        // Alt+F4 등으로 바탕화면 달력이 닫혀 사라지지 않게 (모양을 바꿀 때·끝낼 때만 닫힘)
        Closing += (_, e) => { if (ReferenceEquals(_host.Calendar, this) && !_host.ShuttingDown) e.Cancel = true; };
        DpiChanged += (_, e) =>
        {
            DpiChangedCount++;
            // 배율이 정말 바뀌었을 때만 (같은 배율로 오는 알림에 자리를 다시 잡으면 끝없이 돌 수 있음)
            if (Math.Abs(e.OldDpi.DpiScaleX - e.NewDpi.DpiScaleX) < 0.001 && Math.Abs(e.OldDpi.DpiScaleY - e.NewDpi.DpiScaleY) < 0.001) return;
            SchedulePlace();
        };
    }

    public static int DpiChangedCount, DisplayChangeCount, PlaceCount;
    private bool _placeQueued;

    /// <summary>자리 잡기를 한 번으로 모아서 (알림이 몰려와도 한 번만)</summary>
    private void SchedulePlace()
    {
        if (_placeQueued) return;
        _placeQueued = true;
        Dispatcher.BeginInvoke(new Action(() => { _placeQueued = false; Place(); }), System.Windows.Threading.DispatcherPriority.Background);
    }

    public WidgetMode Mode => _host.Settings.Mode;

    /// <summary>지금 쓰는 색 묶음 (화면 점검용)</summary>
    public Pal CurrentPal => _pal;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_SETTINGCHANGE && wParam.ToInt32() == 0x14)
            Dispatcher.BeginInvoke(new Action(() => { UpdateTheme(); Render(); }));
        else if (msg == Win32.WM_DISPLAYCHANGE)
        {
            DisplayChangeCount++;
            SchedulePlace();
        }
        return IntPtr.Zero;
    }

    // ───────────────────────── 자리 잡기 ─────────────────────────

    public WinForms.Screen TargetScreen()
    {
        var name = _host.Settings.Monitor;
        return WinForms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == name) ?? WinForms.Screen.PrimaryScreen ?? WinForms.Screen.AllScreens[0];
    }

    private Win32.RECT _placedRect;
    private bool _rendered;

    /// <summary>모니터·아이콘·여백을 보고 창 자리를 정함. 자리·색이 그대로면 다시 그리지 않음 (force면 늘 다시 그림)</summary>
    public void Place() => Place(false);

    public void Place(bool force)
    {
        PlaceCount++;
        _placing = true;
        var oldPal = _pal;
        bool moved = false;
        try
        {
            var scr = TargetScreen();
            var wa = scr.WorkingArea;
            double scale = Win32.ScaleAt(wa.Left + 10, wa.Top + 10);
            var s = _host.Settings;
            if (Mode == WidgetMode.Big)
            {
                int left = wa.Left + (int)(s.BigMarginLeft * scale);
                int right = wa.Right - (int)(s.BigMarginRight * scale);
                int top = wa.Top + (int)(s.BigMarginTop * scale);
                int bottom = wa.Bottom - (int)(s.BigMarginBottom * scale);
                if (s.AvoidIcons)
                {
                    var icons = DesktopIcons.GetIconRects()
                        .Where(r => r.Left >= scr.Bounds.Left && r.Left < scr.Bounds.Right && r.Top >= scr.Bounds.Top && r.Top < scr.Bounds.Bottom)
                        .ToList();
                    int mid = (wa.Left + wa.Right) / 2;
                    var leftIcons = icons.Where(r => r.Left < mid).ToList();
                    var rightIcons = icons.Where(r => r.Left >= mid).ToList();
                    int l2 = leftIcons.Count > 0 ? Math.Max(left, leftIcons.Max(r => r.Right) + (int)(12 * scale)) : left;
                    int r2 = rightIcons.Count > 0 ? Math.Min(right, rightIcons.Min(r => r.Left) - (int)(12 * scale)) : right;
                    if (r2 - l2 >= (right - left) * 0.5) { left = l2; right = r2; }
                }
                int width = (int)((right - left) * Math.Clamp(s.BigWidthRatio, 0.4, 1.0));
                left = right - width;
                var target = new Win32.RECT { Left = left, Top = top, Right = left + width, Bottom = top + Math.Max(200, bottom - top) };
                var hwnd = new WindowInteropHelper(this).Handle;
                bool same = hwnd != IntPtr.Zero && Win32.GetWindowRect(hwnd, out var cur)
                    && cur.Left == target.Left && cur.Top == target.Top && cur.Right == target.Right && cur.Bottom == target.Bottom;
                if (!same)
                {
                    DesktopPinner.PlacePhysical(this, target.Left, target.Top, target.Right - target.Left, target.Bottom - target.Top);
                    moved = true;
                }
                moved |= target.Left != _placedRect.Left || target.Top != _placedRect.Top || target.Right != _placedRect.Right || target.Bottom != _placedRect.Bottom;
                _placedRect = target;
            }
            else
            {
                double w = Math.Clamp(s.MiniWidth, 280, 520);
                double waL = wa.Left / scale, waT = wa.Top / scale, waR = wa.Right / scale;
                double x = double.IsNaN(s.MiniX) ? waR - w - 24 : waL + s.MiniX;
                double y = double.IsNaN(s.MiniY) ? waT + 24 : waT + s.MiniY;
                if (Math.Abs(Width - w) > 0.5 || double.IsNaN(Width)) { Width = w; moved = true; }
                if (SizeToContent != SizeToContent.Height) SizeToContent = SizeToContent.Height;
                if (Math.Abs(Left - x) > 0.5 || double.IsNaN(Left)) { Left = x; moved = true; }
                if (Math.Abs(Top - y) > 0.5 || double.IsNaN(Top)) { Top = y; moved = true; }
            }
            UpdateTheme();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("place: " + ex);
        }
        finally
        {
            _placing = false;
        }
        if (force || moved || !_rendered || !ReferenceEquals(oldPal, _pal)) Render();
    }

    /// <summary>밝은 종이 / 어두운 종이 고르기 — 자동이면 달력 뒤 바탕화면 밝기를 봄</summary>
    private void UpdateTheme()
    {
        var s = _host.Settings;
        if (s.TextTheme == TextTheme.Dark) { _pal = Pal.Light; return; }
        if (s.TextTheme == TextTheme.Light) { _pal = Pal.DarkPal; return; }
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !Win32.GetWindowRect(hwnd, out var r)) return;
            var scr = TargetScreen();
            var mon = new Win32.RECT { Left = scr.Bounds.Left, Top = scr.Bounds.Top, Right = scr.Bounds.Right, Bottom = scr.Bounds.Bottom };
            var lum = Wallpaper.Luminance(mon, r);
            if (lum != null) _pal = lum.Value >= 0.42 ? Pal.Light : Pal.DarkPal;
        }
        catch { }
    }

    /// <summary>화면 점검에서 어두운 종이를 찍어 볼 때</summary>
    public void ForcePalette(Pal p) => _pal = p;

    // ───────────────────────── 색·크기 ─────────────────────────

    private double Op => Math.Clamp(_host.Settings.CardOpacity, 20, 100) / 100.0;
    private Brush B(Color c, double a = 1) => Theme.Brush(c, a);
    private Brush Ink => B(_pal.Ink);
    private Brush SubB => B(_pal.Sub);
    private double Fs(double px) => px * _host.Settings.FontScale;
    private bool Privacy => _host.PrivacyActive;

    /// <summary>분류 색을 종이에 섞은 파스텔 (불투명이라 가볍고 또렷함)</summary>
    private Color Pastel(string hex, double strength) =>
        Theme.Mix(_pal.Paper, Theme.Hex(hex), _pal.Dark ? strength * 1.35 : strength);

    // ───────────────────────── 이동 ─────────────────────────

    public void GoToday()
    {
        var t = DateOnly.FromDateTime(DateTime.Today);
        _month = new DateOnly(t.Year, t.Month, 1);
        _selected = t;
        _host.EnsureGoogleRange(VisibleRange());
        Render();
    }

    public void GoTo(DateOnly d)
    {
        _month = new DateOnly(d.Year, d.Month, 1);
        _selected = d;
        _host.EnsureGoogleRange(VisibleRange());
        Render();
    }

    private void Shift(int months)
    {
        _month = _month.AddMonths(months);
        if (Mode == WidgetMode.Mini)
        {
            var t = DateOnly.FromDateTime(DateTime.Today);
            _selected = _month.Year == t.Year && _month.Month == t.Month ? t : _month;
        }
        _host.EnsureGoogleRange(VisibleRange());
        Render();
    }

    public (DateOnly From, DateOnly To) VisibleRange()
    {
        var first = FirstCell();
        int weeks = WeekCount();
        return (first, first.AddDays(weeks * 7 - 1));
    }

    private DateOnly FirstCell()
    {
        int startDow = _host.Settings.WeekStartsMonday ? 1 : 0;
        int offset = ((int)_month.DayOfWeek - startDow + 7) % 7;
        return _month.AddDays(-offset);
    }

    private int WeekCount()
    {
        if (Mode == WidgetMode.Mini) return 6;
        var first = FirstCell();
        var last = _month.AddMonths(1).AddDays(-1);
        return (last.DayNumber - first.DayNumber) / 7 + 1;
    }

    private bool IsThisMonth(DateOnly today) => _month.Year == today.Year && _month.Month == today.Month;

    // ───────────────────────── 그리기 ─────────────────────────

    /// <summary>화면 점검용: 몇 번 그렸는지·마지막으로 누가 불렀는지</summary>
    public static int RenderCount, SizeChangedCount;
    public static string? LastRenderCaller;
    /// <summary>화면 점검(/smoke)에서만 켬 — 평소에는 호출 기록을 남기지 않음 (가볍게)</summary>
    public static bool Diag;

    public void Render()
    {
        RenderCount++;
        if (Diag && RenderCount % 50 == 1) LastRenderCaller = Environment.StackTrace;
        _syncSlots.Clear();
        try
        {
            var (from, to) = VisibleRange();
            var today = DateOnly.FromDateTime(DateTime.Today);
            // 보이는 칸만 계산 (먼 달을 볼 때 오늘까지 길게 계산하지 않음). 오늘 칸에 쓸 오늘은 따로
            _days = _host.View.Build(from, to, today);
            if (today < from || today > to)
                foreach (var kv in _host.View.Build(today, today, today)) _days[kv.Key] = kv.Value;
            TextElement.SetForeground(_root, Ink); // 단색 아이콘이 종이(밝게·어둡게)에 맞는 색을 따라가게
            _root.Child = Mode == WidgetMode.Big ? BuildBig(today) : BuildMini(today);
            _renderedSize = new Size(ActualWidth, ActualHeight);
            _rendered = true;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("render: " + ex);
            _root.Child = new Border
            {
                Background = Theme.Brush(Theme.Surface), CornerRadius = new CornerRadius(16), Padding = new Thickness(18), Margin = new Thickness(20),
                Child = U.T("달력을 그리다 문제가 생겼어요: " + ex.Message, 13, null, Theme.Brush(Theme.Holiday), true),
            };
        }
    }

    /// <summary>종이 카드 (가벼운 그림자 포함)</summary>
    private UIElement Paper(UIElement child, Thickness pad, double radius)
    {
        var card = new Border
        {
            Background = B(_pal.Paper, Op), CornerRadius = new CornerRadius(radius), Padding = pad,
            BorderBrush = _pal.Dark ? B(Colors.White, 0.07) : B(Colors.White, 0.9), BorderThickness = new Thickness(1),
            Child = child,
        };
        // 종이가 완전히 불투명하면(진하기 100%) 바탕화면이 비치지 않으므로 ClearType로 또렷하게.
        // 비치는 종이 위에서는 윈도가 ClearType를 쓸 수 없어 회색조로 그림
        if (Op >= 0.999) RenderOptions.SetClearTypeHint(card, ClearTypeHint.Enabled);
        return Theme.SoftShadow(card, radius, _pal.Dark);
    }

    // ───────────── 큰 달력 ─────────────

    private UIElement BuildBig(DateOnly today)
    {
        var s = _host.Settings;
        var outer = new Grid();
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (s.ShowTodoPanel) outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Fs(276)) });

        var header = BuildHeader(today);
        Grid.SetColumnSpan(header, outer.ColumnDefinitions.Count);
        outer.Children.Add(header);

        // 요일 머리줄
        var dowRow = new Grid { Margin = new Thickness(0, 10, 0, 4) };
        if (s.ShowWeekNumbers) dowRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Fs(28)) });
        for (int i = 0; i < 7; i++) dowRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string[] names = { "일", "월", "화", "수", "목", "금", "토" };
        for (int i = 0; i < 7; i++)
        {
            int dow = (i + (s.WeekStartsMonday ? 1 : 0)) % 7;
            var t = new TextBlock
            {
                Text = names[dow], FontSize = Fs(12.5), FontWeight = FontWeights.SemiBold, Margin = new Thickness(Fs(13), 0, 0, 0),
                Foreground = dow == 0 ? B(_pal.Holiday) : dow == 6 ? B(_pal.Saturday) : SubB,
            };
            Grid.SetColumn(t, i + (s.ShowWeekNumbers ? 1 : 0));
            dowRow.Children.Add(t);
        }
        Grid.SetRow(dowRow, 1);
        outer.Children.Add(dowRow);

        // 날짜 칸
        int weeks = WeekCount();
        var grid = new Grid();
        if (s.ShowWeekNumbers) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Fs(28)) });
        for (int i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int r = 0; r < weeks; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        double availH = Math.Max(200, ActualHeight - Fs(150) - 40);
        double cellH = availH / weeks;
        var first = FirstCell();
        int cols = 7 + (s.ShowWeekNumbers ? 1 : 0);
        if (_pal.Kind == SkinKind.Clean)
        {
            // 칸을 칠하지 않는 대신 주마다 가는 선 (맨 위 한 줄 + 줄마다 아래)
            var topLine = new Border { Height = 1, Background = B(_pal.Line), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            Grid.SetColumnSpan(topLine, cols);
            grid.Children.Add(topLine);
            for (int r = 0; r < weeks; r++)
            {
                var line = new Border { Height = 1, Background = B(_pal.Line), VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
                Grid.SetRow(line, r);
                Grid.SetColumnSpan(line, cols);
                grid.Children.Add(line);
            }
        }
        for (int r = 0; r < weeks; r++)
        {
            if (s.ShowWeekNumbers)
            {
                var wd = first.AddDays(r * 7 + 3);
                int wn = WorkCalendar.IsoWeek(wd);
                var wnText = new TextBlock
                {
                    Text = wn.ToString(), FontSize = Fs(11), Foreground = B(_pal.Faint), FontWeight = FontWeights.Medium,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, Fs(11), 0, 0), ToolTip = $"{wn}주차",
                };
                Grid.SetRow(wnText, r);
                grid.Children.Add(wnText);
            }
            for (int c = 0; c < 7; c++)
            {
                var d = first.AddDays(r * 7 + c);
                var cell = BuildBigCell(d, today, cellH);
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c + (s.ShowWeekNumbers ? 1 : 0));
                grid.Children.Add(cell);
            }
        }
        Grid.SetRow(grid, 2);
        outer.Children.Add(grid);

        if (s.ShowTodoPanel)
        {
            var panel = BuildTodayPanel(today);
            Grid.SetRow(panel, 1);
            Grid.SetRowSpan(panel, 2);
            Grid.SetColumn(panel, 1);
            outer.Children.Add(panel);
        }
        return Paper(outer, new Thickness(18, 14, 16, 16), 26);
    }

    private FrameworkElement BuildHeader(DateOnly today)
    {
        var s = _host.Settings;
        var g = new Grid { Margin = new Thickness(4, 0, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 왼쪽: 12월 2026 ‹ › (오늘로)
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        var title = new TextBlock { FontFamily = Theme.Title, FontWeight = FontWeights.ExtraBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.Hand, ToolTip = "오늘로" };
        title.Inlines.Add(new Run($"{_month.Month}월") { FontSize = Fs(34) });
        title.Inlines.Add(new Run($"  {_month.Year}") { FontSize = Fs(16), FontFamily = Theme.Body, FontWeight = FontWeights.SemiBold, Foreground = SubB });
        title.MouseLeftButtonUp += (_, e) => { e.Handled = true; GoToday(); };
        titleRow.Children.Add(title);
        var nav = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 6, 0, 0) };
        nav.Children.Add(NavBtn("‹", () => Shift(-1), "지난달"));
        nav.Children.Add(NavBtn("›", () => Shift(1), "다음 달"));
        if (!IsThisMonth(today))
        {
            var back = U.Btn("오늘로", GoToday, "SoftPill", $"오늘로 ({s.Hotkeys.Today})");
            back.Padding = new Thickness(11, 4, 11, 4);
            back.FontSize = Fs(12.5);
            back.Margin = new Thickness(4, 0, 0, 0);
            if (_pal.Dark) { back.Background = B(_pal.AccentSoft); back.BorderBrush = B(_pal.AccentSoft); back.Foreground = B(_pal.Accent); }
            nav.Children.Add(back);
        }
        titleRow.Children.Add(nav);
        var left = new StackPanel();
        left.Children.Add(titleRow);
        if (s.ShowWorkdayInfo)
        {
            var info = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            int total = WorkCalendar.WorkdaysInMonth(_month.Year, _month.Month, s.WorkDays);
            if (_pal.Modern)
            {
                var line = new TextBlock { FontSize = Fs(13), Foreground = SubB, Margin = new Thickness(2, 2, 0, 0) };
                if (IsThisMonth(today))
                {
                    var (mw2, wk2) = WorkCalendar.MonthWeek(today);
                    line.Inlines.Add(new Run($"{mw2}월 {wk2}주차 · 남은 근무일 "));
                    line.Inlines.Add(new Run($"{WorkCalendar.RemainingWorkdays(today, s.WorkDays)}일") { Foreground = Ink, FontWeight = FontWeights.SemiBold });
                    line.ToolTip = $"이달 근무일 {total}일 · 올해 {WorkCalendar.IsoWeek(today)}주";
                }
                else line.Inlines.Add(new Run($"근무일 {total}일"));
                info.Children.Add(line);
            }
            else if (IsThisMonth(today))
            {
                var (mw, wk) = WorkCalendar.MonthWeek(today);
                info.Children.Add(InfoChip(Emo.Work, $"남은 근무일 {WorkCalendar.RemainingWorkdays(today, s.WorkDays)}일", $"이달 근무일 {total}일"));
                info.Children.Add(InfoChip(Emo.Spiral, $"{mw}월 {wk}주차", $"올해 {WorkCalendar.IsoWeek(today)}주"));
            }
            else info.Children.Add(InfoChip(Emo.Work, $"근무일 {total}일", null));
            left.Children.Add(info);
        }
        g.Children.Add(left);

        // 가운데: 마감 띠
        if (s.ShowDeadlineBar && !Privacy)
        {
            var dl = new WrapPanel { Margin = new Thickness(22, 4, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            foreach (var d in _host.View.UpcomingDeadlines(today).Take(4)) dl.Children.Add(DeadlineChip(d, Fs(13)));
            Grid.SetColumn(dl, 1);
            g.Children.Add(dl);
        }

        // 오른쪽: 도구
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var naver in new[] { false, true })
            if (_host.Google.Accounts.Any(a => a.NeedsReconnect && a.IsNaver == naver))
            {
                var warn = naver
                    ? U.Btn(Emo.Warn, "네이버 다시 연결", () => _host.OpenSettings("naver"), "Pill", "네이버 연결이 끊겼어요 (애플리케이션 비밀번호를 지웠거나 바뀌었을 때)")
                    : U.Btn(Emo.Warn, "구글 다시 연결", () => _host.OpenSettings("google"), "Pill", "구글 연결이 만료됐어요");
                warn.Foreground = B(_pal.Warn);
                tools.Children.Add(warn);
            }
        var add = U.Btn("＋  새로 만들기", () => _host.OpenQuickAdd(), "PrimaryPill", $"일정·할 일을 한 줄로 넣기 ({s.Hotkeys.QuickAdd})");
        add.Height = Fs(36);
        add.FontSize = Fs(13);
        add.Padding = new Thickness(Fs(16), 0, Fs(18), 0);
        add.Margin = new Thickness(0, 0, 8, 0);
        tools.Children.Add(add);
        tools.Children.Add(Tool(Emo.Search, () => _host.OpenSearch(), $"검색 ({s.Hotkeys.Search})"));
        tools.Children.Add(Tool(Emo.Memo, () => _host.Notes.NewNote(), $"새 메모지 ({s.Hotkeys.NewNote})"));
        var privacy = Tool(Emo.Monkey, () => _host.SetPrivacy(!_host.Settings.PrivacyOn), Privacy ? $"가림 모드 끄기 ({s.Hotkeys.Privacy})" : $"가림 모드 — 회의·화면 공유 때 내용을 가려요 ({s.Hotkeys.Privacy})");
        if (Privacy) { privacy.Background = B(_pal.AccentSoft); privacy.BorderBrush = B(_pal.Accent); }
        tools.Children.Add(privacy);
        tools.Children.Add(SyncSlot(Fs(36)));
        var more = NavBtn("⋯", () => { }, "더 보기", Fs(36));
        more.Click += (_, _) => ShowMoreMenu(more);
        more.Margin = new Thickness(0);
        tools.Children.Add(more);
        Grid.SetColumn(tools, 2);
        g.Children.Add(tools);
        return g;
    }

    private Button Tool(string emoji, Action onClick, string tip)
    {
        var b = U.IconBtn(emoji, onClick, tip, Fs(36), Fs(_pal.Modern ? 18 : 19), B(_pal.Btn), B(_pal.BtnLine));
        if (_pal.Modern) b.Foreground = ToolInk;
        return b;
    }

    /// <summary>새 스킨의 도구 아이콘 색 (글자보다 한 단계 옅게)</summary>
    private Brush ToolInk => _pal.Dark ? B(Theme.Hex("#C5CAD3")) : B(Theme.Hex("#4E5968"));

    private Button NavBtn(string glyph, Action onClick, string tip, double size = -1)
    {
        double sz = size > 0 ? size : Fs(30);
        var b = U.GlyphBtn(glyph, onClick, tip, sz, Fs(glyph == "⋯" ? 15 : 18), Ink, B(_pal.Btn), B(_pal.BtnLine));
        b.Margin = new Thickness(0, 0, 6, 0);
        return b;
    }

    private Border InfoChip(string emoji, string text, string? tip)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        var img = Emo.Img(emoji, Fs(14));
        img.Margin = new Thickness(0, 0, 5, 0);
        p.Children.Add(img);
        p.Children.Add(new TextBlock { Text = text, FontSize = Fs(12), Foreground = SubB, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center });
        return new Border
        {
            Background = B(_pal.Tile, Math.Max(0.6, Op)), CornerRadius = new CornerRadius(Fs(11)), Padding = new Thickness(8, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0),
            Child = p, ToolTip = tip,
        };
    }

    private Border DeadlineChip(DeadlineEntry d, double size)
    {
        var color = d.DaysLeft <= 1 ? _pal.Holiday : d.DaysLeft <= 3 ? _pal.Warn : _pal.Accent;
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        if (!_pal.Modern)
        {
            var img = Emo.Img(Emo.Alarm, size + 2);
            img.Margin = new Thickness(0, 0, 6, 0);
            p.Children.Add(img);
        }
        p.Children.Add(new TextBlock { Text = d.Label, FontSize = size, FontWeight = FontWeights.Bold, Foreground = B(color), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        p.Children.Add(new TextBlock { Text = d.Title, FontSize = size, Foreground = Ink, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center, MaxWidth = Fs(210), TextTrimming = TextTrimming.CharacterEllipsis });
        var chip = new Border
        {
            Background = _pal.Modern ? B(_pal.Dark ? Theme.Hex("#2A2D34") : Theme.Hex("#F2F4F6")) : B(Theme.Mix(_pal.Paper, color, _pal.Dark ? 0.22 : 0.12)),
            CornerRadius = new CornerRadius(_pal.Modern ? Fs(9) : size + 1),
            Padding = _pal.Modern ? new Thickness(10, 5, 12, 5) : new Thickness(9, 4, 12, 4), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand,
            ToolTip = $"{d.Date.ToString("M월 d일 (ddd)", Theme.Ko)} 마감", Child = p,
        };
        var dd = d;
        chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenRef(dd.Ref, dd.Date, dd.Source == EntrySource.Google); };
        return chip;
    }

    private readonly List<(ContentControl Host, double Size)> _syncSlots = new();

    /// <summary>동기화 단추 자리 — 상태가 바뀌면 달력 전체 대신 이 단추만 다시 그림</summary>
    private FrameworkElement SyncSlot(double size)
    {
        var host = new ContentControl { Focusable = false, Content = SyncButton(size), VerticalAlignment = VerticalAlignment.Center };
        _syncSlots.Add((host, size));
        return host;
    }

    public void RefreshSync()
    {
        if (_syncSlots.Count == 0) { Render(); return; }
        foreach (var (host, size) in _syncSlots) host.Content = SyncButton(size);
    }

    /// <summary>동기화 단추: 구름 그림 + 상태 점 (초록 됨 · 파랑 하는 중 · 주황 문제 · 회색 꺼짐)</summary>
    private FrameworkElement SyncButton(double size)
    {
        var st = _host.Sync.State;
        var (dot, tip) = st switch
        {
            SyncState.Off => (_pal.Faint, "기기 동기화 꺼짐 — 눌러서 켜기"),
            SyncState.Syncing => (_pal.Accent, "동기화하는 중…"),
            SyncState.Error => (_pal.Warn, "동기화 문제: " + _host.Sync.LastError),
            _ => (_pal.Ok, _host.Sync.LastSyncLocal is DateTime t ? $"동기화됨 · {t:HH:mm}" : "동기화됨"),
        };
        var b = U.IconBtn(st == SyncState.Syncing ? Emo.Sync : Emo.Cloud, () =>
        {
            if (st == SyncState.Off) _host.OpenSettings("sync"); else _host.Sync.Trigger(0);
        }, tip + (st != SyncState.Off ? "\n누르면 지금 동기화" : ""), size, size * (_pal.Modern ? 0.5 : 0.53), B(_pal.Btn), B(_pal.BtnLine));
        if (_pal.Modern) b.Foreground = ToolInk;
        var g = new Grid { Margin = b.Margin };
        b.Margin = new Thickness(0);
        g.Children.Add(b);
        g.Children.Add(new Ellipse
        {
            Width = size * 0.27, Height = size * 0.27, Fill = B(dot), Stroke = B(_pal.Btn), StrokeThickness = 2,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 1, 1), IsHitTestVisible = false,
        });
        g.Margin = new Thickness(0, 0, 6, 0);
        return g;
    }

    private void ShowMoreMenu(UIElement target) => Popover.Show(target, BuildMoreMenu(), PlacementMode.Bottom);

    private System.Windows.Threading.DispatcherTimer? _opTimer;

    /// <summary>
    /// 투명도 바로 바꾸기 — 끌면 달력이 바로 따라 바뀜 (종이만 비치고 글자는 그대로).
    /// 달력을 다시 그려도 사라지지 않게 창 자체에 붙여 띄움
    /// </summary>
    public void ShowOpacityPanel() => Popover.Show(this, BuildOpacityPanel(), PlacementMode.Relative,
        Math.Max(0, ActualWidth - 330), Mode == WidgetMode.Big ? 76 : 60);

    /// <summary>투명도 판 내용 (화면 점검에서도 씀)</summary>
    public StackPanel BuildOpacityPanel()
    {
        var s = _host.Settings;
        int Now() => 100 - Math.Clamp(s.CardOpacity, 20, 100);
        var value = new TextBlock { Text = $"{Now()}%", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Theme.Brush(Theme.AccentDeep), VerticalAlignment = VerticalAlignment.Center };
        var head = new DockPanel { Margin = new Thickness(4, 2, 4, 8) };
        DockPanel.SetDock(value, Dock.Right);
        head.Children.Add(value);
        head.Children.Add(Emo.With(Emo.Eye, "투명도", 18, 14, FontWeights.SemiBold));
        var slider = new Slider { Minimum = 0, Maximum = 80, Value = Now(), TickFrequency = 5, IsSnapToTickEnabled = true, Margin = new Thickness(4, 0, 4, 0) };
        slider.ValueChanged += (_, _) =>
        {
            s.CardOpacity = 100 - (int)slider.Value;
            value.Text = $"{(int)slider.Value}%";
            // 끄는 동안은 잠깐 모아서 한 번만 다시 그림 (가볍게)
            _opTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _opTimer.Stop();
            _opTimer.Tick -= OpTick;
            _opTimer.Tick += OpTick;
            _opTimer.Start();
        };
        // 자주 쓰는 값 바로 고르기
        var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (label, tip, v) in new[] { ("0%", "또렷하게 (비치지 않음)", 0), ("15%", "살짝 비침", 15), ("40%", "반쯤 비침", 40), ("65%", "많이 비침", 65) })
        {
            var b = U.Btn(label, () => slider.Value = v, "SoftPill", tip);
            b.FontSize = 12.5;
            b.MinWidth = 58;
            b.Padding = new Thickness(10, 5, 10, 5);
            b.Margin = new Thickness(4, 0, 4, 0);
            presets.Children.Add(b);
        }
        var note = new TextBlock
        {
            Text = "높을수록 바탕화면이 비쳐요. 종이만 비치고 글자는 그대로예요 · 0%면 글자가 가장 또렷해요",
            FontSize = 11.5, Foreground = Theme.Brush(Theme.Sub), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 10, 4, 2), MaxWidth = 280,
        };
        return new StackPanel { Width = 300, Children = { head, slider, presets, note } };
    }

    private void OpTick(object? sender, EventArgs e)
    {
        _opTimer?.Stop();
        _host.SaveSettings();
        Render();
    }

    /// <summary>⋯ 더 보기 메뉴 내용</summary>
    public StackPanel BuildMoreMenu()
    {
        var s = _host.Settings;
        var items = new List<UIElement>();
        if (Mode == WidgetMode.Mini)
        {
            items.Add(Popover.Item(Emo.Memo, "새 메모지", () => _host.Notes.NewNote(), keys: s.Hotkeys.NewNote));
            items.Add(Popover.Item(Emo.Monkey, Privacy ? "가림 모드 끄기" : "가림 모드 켜기", () => _host.SetPrivacy(!s.PrivacyOn), keys: s.Hotkeys.Privacy));
        }
        items.Add(Popover.Item(Mode == WidgetMode.Big ? Emo.Phone : Emo.Desktop, Mode == WidgetMode.Big ? "작은 위젯으로 바꾸기" : "큰 달력으로 바꾸기", _host.ToggleMode, keys: s.Hotkeys.ToggleMode));
        items.Add(Popover.Item(Emo.Eye, $"투명도 바꾸기  ·  지금 {100 - Math.Clamp(s.CardOpacity, 20, 100)}%", ShowOpacityPanel));
        items.Add(Popover.Item(Emo.Clock, "변경 이력·휴지통", () => _host.OpenHistory(0)));
        items.Add(Popover.Sep());
        items.Add(Popover.Item(Emo.Bulb, "쓰는 법·단축키", _host.ShowTips));
        items.Add(Popover.Item(Emo.Gear, "설정", () => _host.OpenSettings(null)));
        var v = new StackPanel { MinWidth = 236 };
        foreach (var i in items) v.Children.Add(i);
        return v;
    }

    private Border BuildBigCell(DateOnly d, DateOnly today, double cellH)
    {
        var s = _host.Settings;
        _days.TryGetValue(d, out var day);
        bool other = d.Month != _month.Month;
        bool isToday = d == today;
        string? hl = day?.Highlight;
        // 새 스킨은 주말 칸을 칠하지 않음 (날짜 숫자 색으로만)
        var tile = _pal.Modern ? _pal.Tile
            : d.DayOfWeek == DayOfWeek.Sunday || day?.IsHoliday == true ? Theme.Mix(_pal.Tile, _pal.Holiday, _pal.Dark ? 0.06 : 0.035)
            : d.DayOfWeek == DayOfWeek.Saturday ? Theme.Mix(_pal.Tile, _pal.Saturday, _pal.Dark ? 0.06 : 0.035)
            : _pal.Tile;
        bool clean = _pal.Kind == SkinKind.Clean;
        Brush bg = hl != null ? B(Theme.Mix(_pal.Paper, Theme.Hex(Palette.HighlighterHex(hl)), _pal.Dark ? (_pal.Modern ? 0.32 : 0.40) : _pal.Modern ? 0.4 : 0.62))
            : isToday ? B(_pal.AccentSoft, Math.Max(clean ? 0.7 : 0.85, Op))
            : clean ? Brushes.Transparent
            : B(tile, other ? Op * 0.4 : Math.Max(0.35, Op * 0.95));
        var cell = new Border
        {
            Background = bg, CornerRadius = new CornerRadius(Fs(_pal.Modern ? 11 : 14)),
            Margin = clean ? new Thickness(1, 4, 1, 4) : new Thickness(3), Padding = new Thickness(Fs(9), Fs(6), Fs(7), Fs(4)),
            AllowDrop = true, ClipToBounds = true,
        };
        bool hlOnLight = hl != null && !_pal.Dark;
        var ink = hlOnLight ? Theme.Brush(Theme.Ink) : Ink;
        var sub = hlOnLight ? Theme.Brush("#5B606B") : SubB;
        var stack = new StackPanel { Opacity = other ? 0.45 : 1 };

        // 머리줄: 날짜 · 마감 · 공휴일 또는 음력
        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, Fs(3)), Height = Fs(26) };
        bool red = day?.IsHoliday == true || d.DayOfWeek == DayOfWeek.Sunday;
        var numColor = red ? _pal.Holiday : d.DayOfWeek == DayOfWeek.Saturday ? _pal.Saturday : _pal.Ink;
        FrameworkElement num;
        if (isToday)
            num = new Border
            {
                Width = Fs(25), Height = Fs(25), CornerRadius = new CornerRadius(Fs(12.5)), Background = B(red ? _pal.Holiday : _pal.Accent),
                Child = new TextBlock { Text = d.Day.ToString(), FontSize = Fs(13.5), FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                ToolTip = "오늘",
            };
        else
            num = new TextBlock
            {
                Text = d.Day.ToString(), FontSize = Fs(14.5), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                Foreground = hlOnLight && !red && d.DayOfWeek != DayOfWeek.Saturday ? Theme.Brush(Theme.Ink) : B(numColor),
            };
        DockPanel.SetDock(num, Dock.Left);
        head.Children.Add(num);
        if (day?.HasDeadline == true && !Privacy && !_pal.Modern)
        {
            var alarm = Emo.Img(Emo.Alarm, Fs(14), "마감");
            alarm.Margin = new Thickness(Fs(5), 0, 0, 0);
            DockPanel.SetDock(alarm, Dock.Left);
            head.Children.Add(alarm);
        }
        string? right = day?.HolidayName;
        bool rightIsHoliday = right != null;
        if (right == null && !string.IsNullOrEmpty(day?.LunarLabel))
        {
            var lab = day!.LunarLabel;
            bool key = lab.EndsWith(".1") || lab.EndsWith(".15");
            if (s.LunarEveryDay || key) right = key && !s.LunarEveryDay ? "음 " + lab : lab;
        }
        head.Children.Add(new TextBlock
        {
            Text = right ?? "", FontSize = Fs(rightIsHoliday ? 11.5 : 10.5), TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Right,
            Foreground = rightIsHoliday ? B(_pal.Holiday) : B(_pal.Faint), FontWeight = rightIsHoliday ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Fs(6), 0, Fs(2), 0),
        });
        stack.Children.Add(head);

        // 줄: 메모 → 종일 일정 → 시간 일정 → 할 일. 넘치면 "+N"
        if (day != null && !Privacy)
        {
            double lineH = Fs(19);
            int capacity = Math.Max(1, (int)((cellH - Fs(34) - 6) / lineH));
            var lines = new List<FrameworkElement>();
            if (day.Memo != null && !string.IsNullOrWhiteSpace(day.Memo.Text))
            {
                var memo = new TextBlock { FontSize = Fs(11.5), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, Fs(2)), Cursor = Cursors.Hand, ToolTip = "하루 메모 — 눌러서 고치기" };
                int memoLines = Math.Min(3, Math.Max(1, capacity / 3));
                U.FillMarkup(memo, day.Memo.Text, memoLines, sub, !_pal.Dark || hlOnLight);
                memo.MaxHeight = Fs(16) * memoLines + 2;
                memo.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenDay(d); };
                lines.Add(memo);
            }
            foreach (var e in day.Events.Where(e => e.AllDay)) lines.Add(EventLine(e, d, ink, sub, Fs(12), compact: true));
            foreach (var e in day.Events.Where(e => !e.AllDay)) lines.Add(EventLine(e, d, ink, sub, Fs(12), compact: true));
            foreach (var t in day.Todos) lines.Add(TodoLine(t, ink, sub, Fs(12)));
            if (lines.Count > capacity)
            {
                int shown = Math.Max(0, capacity - 1);
                foreach (var l in lines.Take(shown)) stack.Children.Add(l);
                var more = new Border
                {
                    Background = B(_pal.Dark ? Colors.White : Colors.Black, 0.06), CornerRadius = new CornerRadius(Fs(8)), Padding = new Thickness(Fs(7), 0, Fs(7), Fs(1)),
                    HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand, Margin = new Thickness(0, Fs(1), 0, 0), ToolTip = "이 날 모두 보기",
                    Child = new TextBlock { Text = $"+{lines.Count - shown}개 더", FontSize = Fs(11), Foreground = sub, FontWeight = FontWeights.Medium },
                };
                more.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenDay(d); };
                stack.Children.Add(more);
            }
            else foreach (var l in lines) stack.Children.Add(l);
        }

        // 마우스를 올리면 오른쪽 위에 ＋ (이 날에 바로 넣기)
        var layers = new Grid();
        layers.Children.Add(stack);
        var addBtn = new Border
        {
            Width = Fs(24), Height = Fs(24), CornerRadius = new CornerRadius(Fs(12)), Background = B(_pal.Accent), Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
            ToolTip = "이 날에 넣기",
            Child = new TextBlock { Text = "+", FontSize = Fs(16), FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        addBtn.MouseLeftButtonDown += (_, e) => e.Handled = true;
        addBtn.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenQuickAdd(d); };
        layers.Children.Add(addBtn);
        cell.Child = layers;
        if (!Privacy)
        {
            cell.MouseEnter += (_, _) => addBtn.Visibility = Visibility.Visible;
            cell.MouseLeave += (_, _) => addBtn.Visibility = Visibility.Collapsed;
        }
        HookCell(cell, d);
        return cell;
    }

    /// <summary>
    /// 그림은 글 밖(왼쪽)에 둠. 줄임표(…)가 붙는 글 안에 그림을 넣으면 WPF가 배치를 끝없이 다시 해서 멈춤
    /// </summary>
    private static void AddIcons(DockPanel dock, double size, params string?[] icons)
    {
        foreach (var ic in icons)
        {
            if (ic == null) continue;
            var im = Emo.Img(ic, size);
            im.Margin = new Thickness(0, 0, Math.Max(2, size * 0.25), 0);
            DockPanel.SetDock(im, Dock.Left);
            dock.Children.Add(im);
        }
    }

    /// <summary>일정 한 줄 — 종일은 파스텔 알약, 시간 일정은 색 점 + 시각</summary>
    /// <param name="compact">달 칸처럼 좁은 곳 — 겹침(⚠) 그림을 빼서 제목이 보이게 (겹침은 풍선 도움말·하루 보기에)</param>
    private FrameworkElement EventLine(EventEntry e, DateOnly day, Brush ink, Brush sub, double size, bool compact = false)
    {
        bool warn = e.Overlaps && !compact;
        var text = new TextBlock { FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { LastChildFill = true, Background = Brushes.Transparent };
        FrameworkElement line;
        bool modern = _pal.Modern;
        if (modern)
        {
            // 그림 대신 짧은 글자 표시 (오른쪽, 제목이 잘려도 보이게)
            if (warn) row.Children.Add(MarkTag("겹침", _pal.Warn, size));
            if (e.IsDeadline) row.Children.Add(MarkTag("마감", _pal.Holiday, size));
        }
        if (e.AllDay || e.Highlight != null)
        {
            bool hl = e.Highlight != null;
            if (!modern) AddIcons(row, size, warn ? Emo.Warn : null, e.IsDeadline ? Emo.Alarm : null, e.Pending ? Emo.Hourglass : null);
            else AddIcons(row, size * 0.9, e.Pending ? Emo.Hourglass : null);
            var timeRun = new Run((modern && compact ? " " : "") + e.TimeOn(day) + (modern && compact ? "" : " ")) { Foreground = hl ? Theme.Brush("#5B606B") : sub, FontSize = size * 0.9 };
            if (!e.AllDay && !(modern && compact)) text.Inlines.Add(timeRun);
            text.Inlines.Add(new Run(e.Title) { Foreground = hl ? Theme.Brush(Theme.Ink) : ink, FontWeight = FontWeights.Medium });
            if (!e.AllDay && modern && compact) text.Inlines.Add(timeRun); // 좁은 달 칸: 제목 먼저
            row.Children.Add(text);
            line = new Border
            {
                Background = hl ? Theme.Brush(Palette.HighlighterHex(e.Highlight)) : B(Pastel(e.Color, 0.20)),
                CornerRadius = new CornerRadius(Fs(6)), Padding = new Thickness(Fs(6), 0, Fs(5), Fs(1)), Margin = new Thickness(0, 0, 0, Fs(2)),
                Child = row,
            };
        }
        else
        {
            row.Margin = new Thickness(0, 0, 0, Fs(2));
            FrameworkElement dot = modern
                ? new Border { Width = Fs(3), Height = size * 1.1, CornerRadius = new CornerRadius(Fs(1.5)), Background = B(Theme.Hex(e.Color)), Margin = new Thickness(Fs(1), 0, Fs(6), 0), VerticalAlignment = VerticalAlignment.Center }
                : new Ellipse { Width = Fs(7), Height = Fs(7), Fill = B(Theme.Hex(e.Color)), Margin = new Thickness(Fs(1), 0, Fs(6), 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            if (!modern) AddIcons(row, size, warn ? Emo.Warn : null, e.IsDeadline ? Emo.Alarm : null, e.Pending ? Emo.Hourglass : null);
            else AddIcons(row, size * 0.9, e.Pending ? Emo.Hourglass : null);
            if (modern && compact)
            {
                // 좁은 달 칸: 제목을 먼저, 시각은 뒤에 옅게 (잘려도 무슨 일정인지 보이게)
                text.Inlines.Add(new Run(e.Title) { Foreground = ink });
                text.Inlines.Add(new Run(" " + e.TimeOn(day)) { Foreground = sub, FontSize = size * 0.86 });
            }
            else
            {
                text.Inlines.Add(new Run(e.TimeOn(day) + " ") { Foreground = sub, FontSize = size * (modern ? 0.88 : 0.92) });
                text.Inlines.Add(new Run(e.Title) { Foreground = ink });
            }
            row.Children.Add(text);
            line = row;
        }
        line.Cursor = Cursors.Hand;
        line.ToolTip = $"{e.Title}\n{(e.AllDay ? "종일" : DateOnly.FromDateTime(e.Start) == DateOnly.FromDateTime(e.End) ? $"{e.Start:HH:mm}~{e.End:HH:mm}" : $"{e.Start:M/d HH:mm} ~ {e.End:M/d HH:mm}")}{(e.Location != null ? " · " + e.Location : "")}\n{_host.SourceLabel(e)}{(e.Overlaps ? "\n다른 일정과 시간이 겹쳐요" : "")}{(e.IsDeadline ? "\n마감" : "")}";
        line.MouseLeftButtonUp += (_, ev) => { ev.Handled = true; _host.OpenEntry(e); };
        line.MouseLeftButtonDown += (_, ev) => { if (ev.ClickCount >= 2) ev.Handled = true; };
        MakeDraggable(line, "ev|" + (e.Source == EntrySource.Google ? "g|" : "l|") + e.Ref + "|" + e.OccurrenceDate.ToString("yyyyMMdd"));
        return line;
    }

    /// <summary>새 스킨의 작은 글자 표시 ('마감'·'겹침') — 오른쪽에 붙음</summary>
    private Border MarkTag(string text, Color color, double size)
    {
        var t = new Border
        {
            Background = B(Theme.Mix(_pal.Paper, color, _pal.Dark ? 0.25 : 0.12)), CornerRadius = new CornerRadius(Fs(4)),
            Padding = new Thickness(Fs(4), 0, Fs(4), Fs(1)), Margin = new Thickness(Fs(4), 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = text, FontSize = Math.Max(9, size * 0.8), FontWeight = FontWeights.Bold, Foreground = B(_pal.Dark ? Theme.Mix(color, Colors.White, 0.2) : Theme.Mix(color, Colors.Black, 0.12)) },
        };
        DockPanel.SetDock(t, Dock.Right);
        return t;
    }

    /// <summary>할 일 한 줄 — 동그라미를 누르면 완료</summary>
    private FrameworkElement TodoLine(TodoEntry t, Brush ink, Brush sub, double size)
    {
        var check = U.CircleCheck(t.Done, Theme.Hex(t.Color), size * 1.05, () => _host.ToggleTodo(t.Item, t.ShownOn));
        check.Margin = new Thickness(0, 0, Fs(6), 0);
        var text = new TextBlock { FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = t.Done ? sub : ink };
        var title = new Run(t.Item.Title);
        if (t.Done) title.TextDecorations = TextDecorations.Strikethrough;
        text.Inlines.Add(title);
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, Fs(2)), Cursor = Cursors.Hand, Background = Brushes.Transparent, Opacity = t.CarriedDays < 0 ? 0.45 : 1 };
        DockPanel.SetDock(check, Dock.Left);
        dock.Children.Add(check);
        if (_pal.Modern)
        {
            if (t.Item.IsDeadline && !t.Done) dock.Children.Add(MarkTag("마감", _pal.Holiday, size));
            AddIcons(dock, size * 0.9, !string.IsNullOrEmpty(t.Item.FilePath) ? Emo.Clip : null);
        }
        else AddIcons(dock, size, t.Item.IsDeadline && !t.Done ? Emo.Alarm : null, !string.IsNullOrEmpty(t.Item.FilePath) ? Emo.Clip : null);
        if (t.CarriedDays > 0)
        {
            // 며칠째 넘어온 할 일: 글 끝이 잘려도 보이게 오른쪽에 따로
            var carried = new TextBlock { Text = $"↪{t.CarriedDays}일", Foreground = B(_pal.Warn), FontSize = size * 0.86, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Fs(4), 0, 0, 0) };
            DockPanel.SetDock(carried, Dock.Right);
            dock.Children.Add(carried);
        }
        dock.Children.Add(text);
        dock.ToolTip = t.CarriedDays > 0 ? $"{t.Item.Date:M월 d일} 할 일 — 아직 못 끝내서 오늘로 넘어왔어요" : t.CarriedDays < 0 ? "오늘로 넘어간 할 일" : t.Item.Title;
        text.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenTodo(t.Item, t.ShownOn); };
        dock.MouseLeftButtonDown += (_, e) => { if (e.ClickCount >= 2) e.Handled = true; };
        if (!t.Item.IsRecurring) MakeDraggable(dock, "todo|" + t.Item.Id);
        return dock;
    }

    private void MakeDraggable(FrameworkElement el, string payload)
    {
        bool armed = false;
        el.PreviewMouseLeftButtonDown += (_, e) => { _dragStart = e.GetPosition(this); armed = true; };
        el.PreviewMouseLeftButtonUp += (_, _) => armed = false;
        el.MouseLeave += (_, e) => { if (e.LeftButton != MouseButtonState.Pressed) armed = false; };
        el.MouseMove += (_, e) =>
        {
            if (!armed || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - _dragStart.X) < 8 && Math.Abs(p.Y - _dragStart.Y) < 8) return;
            armed = false;
            try { DragDrop.DoDragDrop(el, new DataObject("feather-calendar", payload), DragDropEffects.Move); }
            catch (Exception ex) { Diagnostics.Log("drag: " + ex.Message); }
        };
    }

    /// <summary>src가 target 안(자기 자신 포함)에 있는지 — 글 덩이(Run)처럼 화면 조각이 아닌 것도 따라 올라감</summary>
    private static bool Within(object? src, DependencyObject target)
    {
        for (var d = src as DependencyObject; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (ReferenceEquals(d, target)) return true;
        return false;
    }

    private void HookCell(Border cell, DateOnly d)
    {
        cell.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { e.Handled = true; _host.OpenDay(d); }
            else if (Mode == WidgetMode.Mini) { _selected = d; Render(); }
        };
        cell.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowCellMenu(cell, d); };
        // 칸 안의 글·그림 사이를 옮겨 다닐 때도 DragLeave가 오므로, 바로 떼지 않고 잠깐 뒤에도 칸 위에 없을 때만 뗌 (깜빡임 방지).
        // Esc로 끌기를 그만두면 DragOver가 더 오지 않으므로 테두리가 남지 않음
        bool dragOver = false;
        void Mark()
        {
            dragOver = true;
            if (cell.BorderThickness.Left != 2) { cell.BorderBrush = B(_pal.Accent); cell.BorderThickness = new Thickness(2); }
        }
        cell.DragEnter += (_, _) => Mark();
        cell.DragLeave += (_, _) =>
        {
            dragOver = false;
            cell.Dispatcher.BeginInvoke(new Action(() => { if (!dragOver) cell.BorderThickness = new Thickness(0); }), System.Windows.Threading.DispatcherPriority.Background);
        };
        cell.DragOver += (_, e) =>
        {
            Mark();
            e.Effects = e.Data.GetDataPresent("feather-calendar") ? DragDropEffects.Move
                : e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        };
        cell.Drop += (_, e) =>
        {
            e.Handled = true;
            cell.BorderThickness = new Thickness(0);
            try
            {
                if (e.Data.GetData("feather-calendar") is string payload) _host.MoveByPayload(payload, d);
                else if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                    foreach (var f in files.Take(10)) _host.AddFileTodo(d, f);
            }
            catch (Exception ex) { Diagnostics.Log("drop: " + ex); }
        };
    }

    /// <summary>날짜 칸 오른쪽 단추: 형광펜 색이 한 줄로 바로 보이는 작은 카드</summary>
    private void ShowCellMenu(UIElement target, DateOnly d) => Popover.Show(target, BuildCellMenu(d), PlacementMode.MousePoint, 4, 4);

    /// <summary>날짜 칸 메뉴 내용</summary>
    public StackPanel BuildCellMenu(DateOnly d)
    {
        _days.TryGetValue(d, out var day);
        var v = new StackPanel { Width = 252 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 2, 0, 8) };
        head.Children.Add(new TextBlock { Text = d.ToString("M월 d일 (ddd)", Theme.Ko), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (day?.HolidayName != null) { var c = U.Chip(day.HolidayName, Theme.Holiday, 11.5); c.Margin = new Thickness(8, 0, 0, 0); head.Children.Add(c); }
        v.Children.Add(head);
        v.Children.Add(new TextBlock { Text = "날짜 칸 형광펜", FontSize = 12, Foreground = Theme.Brush(Theme.Sub), Margin = new Thickness(6, 0, 0, 6) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 4) };
        foreach (var (key, name, hex) in Palette.Highlighters)
        {
            var k = key;
            row.Children.Add(U.Swatch(Theme.Hex(hex), day?.Highlight == key, () =>
            {
                Popover.CloseAll();
                _host.SetHighlight(d, day?.Highlight == k ? null : k);
            }, name, 26));
        }
        var clear = U.GlyphBtn("✕", () => { Popover.CloseAll(); _host.SetHighlight(d, null); }, "형광펜 지우기", 26, 11, Theme.Brush(Theme.Sub), Theme.Brush(Theme.Hover));
        row.Children.Add(clear);
        v.Children.Add(row);
        v.Children.Add(Popover.Sep());
        var grid = new UniformGrid { Columns = 2 };
        grid.Children.Add(Popover.Item(Emo.Calendar, "일정", () => _host.NewEvent(d, null)));
        grid.Children.Add(Popover.Item(Emo.Check, "할 일", () => _host.NewTodo(d)));
        grid.Children.Add(Popover.Item(Emo.Alarm, "마감", () => _host.NewTodo(d, deadline: true)));
        grid.Children.Add(Popover.Item(Emo.Memo, "메모", () => _host.OpenDay(d)));
        v.Children.Add(grid);
        v.Children.Add(Popover.Sep());
        v.Children.Add(Popover.Item(Emo.Feather, "한 줄로 빠르게 넣기", () => _host.OpenQuickAdd(d), keys: _host.Settings.Hotkeys.QuickAdd));
        v.Children.Add(Popover.Item(Emo.Spiral, "이 날 자세히 보기", () => _host.OpenDay(d), keys: "두 번 누르기"));
        return v;
    }

    // ───────────── 오늘 칸 (큰 달력 오른쪽) ─────────────

    private UIElement BuildTodayPanel(DateOnly today)
    {
        var panel = new StackPanel();
        var s = _host.Settings;
        var hour = DateTime.Now.Hour;
        var (emoji, hello) = hour switch
        {
            >= 5 and < 11 => (Emo.Sun, "좋은 아침이에요"),
            >= 11 and < 17 => (Emo.SunCloud, "좋은 오후예요"),
            >= 17 and < 22 => (Emo.Moon, "좋은 저녁이에요"),
            _ => (Emo.Moon, "늦은 밤이에요"),
        };
        var greet = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var gimg = Emo.Img(emoji, Fs(30));
        gimg.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(gimg, Dock.Left);
        greet.Children.Add(gimg);
        greet.Children.Add(U.V(
            new TextBlock { Text = hello, FontFamily = Theme.Title, FontWeight = FontWeights.ExtraBold, FontSize = Fs(17), Foreground = Ink },
            new TextBlock { Text = today.ToString("M월 d일 dddd", Theme.Ko), FontSize = Fs(12.5), Foreground = SubB, Margin = new Thickness(0, 2, 0, 0) }));
        panel.Children.Add(greet);

        if (Privacy)
        {
            panel.Children.Add(PrivacyNote());
            return PanelCard(panel);
        }

        // 오늘 할 일 + 진행 막대
        _days.TryGetValue(today, out var td);
        var todos = (td?.Todos ?? new List<TodoEntry>()).Where(t => t.CarriedDays >= 0).ToList();
        int done = todos.Count(t => t.Done);
        var th = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (todos.Count > 0)
        {
            var cnt = new TextBlock { Text = $"{done}/{todos.Count}", FontSize = Fs(12.5), FontWeight = FontWeights.SemiBold, Foreground = done == todos.Count ? B(_pal.Ok) : SubB, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(cnt, Dock.Right);
            th.Children.Add(cnt);
        }
        th.Children.Add(PanelHead(Emo.Check, "오늘 할 일"));
        panel.Children.Add(th);
        if (todos.Count > 0)
        {
            var bar = new Grid { Height = 6, Margin = new Thickness(0, 0, 0, 10) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(done, 0.0001), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(todos.Count - done, 0.0001), GridUnitType.Star) });
            var track = new Border { CornerRadius = new CornerRadius(3), Background = B(_pal.Line) };
            Grid.SetColumnSpan(track, 2);
            bar.Children.Add(track);
            if (done > 0) bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = B(done == todos.Count ? _pal.Ok : _pal.Accent) });
            panel.Children.Add(bar);
        }
        if (todos.Count == 0)
            panel.Children.Add(MiniEmpty(Emo.MascotSleepy, "오늘 할 일이 없어요", "푹 쉬어도 되는 날이에요"));
        else if (done == todos.Count)
            panel.Children.Add(MiniEmpty(Emo.MascotCheer, "오늘 할 일을 다 했어요!", null));
        foreach (var t in todos) panel.Children.Add(TodoLine(t, Ink, SubB, Fs(13.5)));
        panel.Children.Add(DashedAdd("할 일 추가", () => _host.OpenQuickAdd(today, todo: true)));

        // 다가오는 일정 (오늘 포함 3일)
        var up = PanelHead(Emo.Calendar, "다가오는 일정");
        up.Margin = new Thickness(0, 20, 0, 4);
        panel.Children.Add(up);
        int shown = 0;
        var upcoming = _host.View.Build(today, today.AddDays(3), today);
        var now = DateTime.Now;
        for (int i = 0; i < 4 && shown < 10; i++)
        {
            var d = today.AddDays(i);
            if (!upcoming.TryGetValue(d, out var dd)) continue;
            var evs = dd.Events.Where(e => i > 0 || e.AllDay || e.End > now).Take(5).ToList();
            if (evs.Count == 0) continue;
            panel.Children.Add(new TextBlock
            {
                Text = i == 0 ? "오늘" : i == 1 ? "내일" : d.ToString("M월 d일 (ddd)", Theme.Ko),
                FontSize = Fs(11.5), FontWeight = FontWeights.SemiBold, Foreground = i == 0 ? B(_pal.Accent) : SubB, Margin = new Thickness(0, 8, 0, 3),
            });
            foreach (var e in evs) { panel.Children.Add(EventLine(e, d, Ink, SubB, Fs(13))); shown++; }
        }
        if (shown == 0)
        {
            var none = Emo.With(Emo.Coffee, "3일 안에 남은 일정이 없어요", Fs(16), Fs(12.5), null, SubB);
            none.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(none);
        }
        return PanelCard(panel);
    }

    /// <summary>오늘 칸의 칸 제목 (새 스킨은 그림 없이 굵은 글만)</summary>
    private FrameworkElement PanelHead(string emoji, string text) => _pal.Modern
        ? new TextBlock { Text = text, FontSize = Fs(15), FontWeight = FontWeights.Bold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center }
        : Emo.With(emoji, text, Fs(17), Fs(14.5), FontWeights.SemiBold, Ink);

    private Border PanelCard(UIElement content) => new()
    {
        Background = B(_pal.Panel, Math.Max(0.7, Math.Min(1, Op + 0.06))), CornerRadius = new CornerRadius(_pal.Modern ? 18 : 22), Padding = new Thickness(18, 16, 16, 14),
        Margin = new Thickness(12, 2, 0, 3), BorderBrush = B(_pal.Line, 0.8), BorderThickness = new Thickness(_pal.Modern ? 0 : 1),
        Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = content, Focusable = false },
    };

    private FrameworkElement MiniEmpty(string mascot, string text, string? sub)
    {
        var p = new DockPanel { Margin = new Thickness(0, 2, 0, 8) };
        var img = Emo.Img(mascot, Fs(46));
        img.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(img, Dock.Left);
        p.Children.Add(img);
        var v = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        v.Children.Add(new TextBlock { Text = text, FontSize = Fs(13), FontWeight = FontWeights.SemiBold, Foreground = Ink, TextWrapping = TextWrapping.Wrap });
        if (sub != null) v.Children.Add(new TextBlock { Text = sub, FontSize = Fs(12), Foreground = SubB, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
        p.Children.Add(v);
        return p;
    }

    /// <summary>점선 테두리 "＋ …추가"</summary>
    private FrameworkElement DashedAdd(string text, Action onClick)
    {
        if (_pal.Modern)
        {
            // 새 스킨: 점선 상자 대신 강조색 글자 단추
            var add = new TextBlock
            {
                Text = "+ " + text, FontSize = Fs(13), FontWeight = FontWeights.SemiBold, Foreground = B(_pal.Accent), Cursor = Cursors.Hand,
                Margin = new Thickness(2, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent,
            };
            add.MouseEnter += (_, _) => add.TextDecorations = TextDecorations.Underline;
            add.MouseLeave += (_, _) => add.TextDecorations = null;
            add.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
            return add;
        }
        var g = new Grid { Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand, Height = Fs(34), Background = Brushes.Transparent };
        var dash = new Rectangle
        {
            RadiusX = 12, RadiusY = 12, Stroke = B(_pal.Sub, 0.5), StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 4, 3 },
        };
        g.Children.Add(dash);
        g.Children.Add(new TextBlock { Text = "＋  " + text, FontSize = Fs(12.5), Foreground = SubB, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        g.MouseEnter += (_, _) => dash.Stroke = B(_pal.Accent);
        g.MouseLeave += (_, _) => dash.Stroke = B(_pal.Sub, 0.5);
        g.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return g;
    }

    private FrameworkElement PrivacyNote()
    {
        var v = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 30, 0, 0) };
        var img = Emo.Img(Emo.Monkey, Fs(64));
        img.HorizontalAlignment = HorizontalAlignment.Center;
        v.Children.Add(img);
        v.Children.Add(new TextBlock { Text = "가림 모드예요", FontFamily = Theme.Title, FontWeight = FontWeights.ExtraBold, FontSize = Fs(17), Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 4) });
        v.Children.Add(new TextBlock { Text = "일정·할 일·메모 내용을 숨겼어요", FontSize = Fs(12.5), Foreground = SubB, HorizontalAlignment = HorizontalAlignment.Center });
        var off = U.Btn($"풀기  ({_host.Settings.Hotkeys.Privacy})", () => _host.SetPrivacy(false), "SoftPill");
        off.Margin = new Thickness(0, 14, 0, 0);
        off.HorizontalAlignment = HorizontalAlignment.Center;
        if (_host.Settings.PrivacyOn) v.Children.Add(off);
        else v.Children.Add(new TextBlock { Text = "발표·전체 화면이 끝나면 저절로 풀려요", FontSize = Fs(12), Foreground = SubB, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) });
        return v;
    }

    // ───────────── 작은 위젯 ─────────────

    private UIElement BuildMini(DateOnly today)
    {
        var s = _host.Settings;
        var stack = new StackPanel();
        // 머리줄 (끌어서 옮기기)
        var head = new DockPanel { Margin = new Thickness(2, 0, 0, 8), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tools.Children.Add(NavBtn("‹", () => Shift(-1), "지난달", Fs(28)));
        tools.Children.Add(NavBtn("›", () => Shift(1), "다음 달", Fs(28)));
        var search = U.IconBtn(Emo.Search, () => _host.OpenSearch(), $"검색 ({s.Hotkeys.Search})", Fs(28), Fs(15), B(_pal.Btn), B(_pal.BtnLine));
        if (_pal.Modern) search.Foreground = ToolInk;
        tools.Children.Add(search);
        tools.Children.Add(SyncSlot(Fs(28)));
        var more = NavBtn("⋯", () => { }, "더 보기", Fs(28));
        more.Click += (_, _) => ShowMoreMenu(more);
        more.Margin = new Thickness(0);
        tools.Children.Add(more);
        DockPanel.SetDock(tools, Dock.Right);
        head.Children.Add(tools);
        var title = new TextBlock { FontFamily = Theme.Title, FontWeight = FontWeights.ExtraBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "오늘로" };
        title.Inlines.Add(new Run($"{_month.Month}월") { FontSize = Fs(23) });
        title.Inlines.Add(new Run($" {_month.Year}") { FontSize = Fs(12.5), FontFamily = Theme.Body, FontWeight = FontWeights.SemiBold, Foreground = SubB });
        head.Children.Add(title);
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 1 || e.OriginalSource is Button) return;
            // 끌기(DragMove)가 마우스 떼기를 먹어 버리므로, 제자리에서 뗐고 제목 위였으면 '오늘로'
            bool onTitle = Within(e.OriginalSource, title);
            double l = Left, t = Top;
            try { DragMove(); } catch { }
            if (Math.Abs(Left - l) < 1 && Math.Abs(Top - t) < 1) { if (onTitle) GoToday(); }
            else SaveMiniPosition();
        };
        stack.Children.Add(head);

        // 마감 한 줄
        var dls = _host.View.UpcomingDeadlines(today).Take(2).ToList();
        if (s.ShowDeadlineBar && dls.Count > 0 && !Privacy)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var d in dls) wrap.Children.Add(DeadlineChip(d, Fs(12)));
            stack.Children.Add(wrap);
        }

        // 요일 + 작은 달력
        var dow = new UniformGrid { Columns = 7, Margin = new Thickness(0, 2, 0, 2) };
        string[] names = { "일", "월", "화", "수", "목", "금", "토" };
        for (int i = 0; i < 7; i++)
        {
            int dw = (i + (s.WeekStartsMonday ? 1 : 0)) % 7;
            dow.Children.Add(new TextBlock { Text = names[dw], FontSize = Fs(11.5), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Foreground = dw == 0 ? B(_pal.Holiday) : dw == 6 ? B(_pal.Saturday) : SubB });
        }
        stack.Children.Add(dow);
        var grid = new UniformGrid { Columns = 7, Rows = 6 };
        var first = FirstCell();
        for (int i = 0; i < 42; i++) grid.Children.Add(MiniCell(first.AddDays(i), today));
        stack.Children.Add(grid);

        // 고른 날
        stack.Children.Add(new Border { Height = 1, Background = B(_pal.Line), Margin = new Thickness(2, 10, 2, 10) });
        _days.TryGetValue(_selected, out var sel);
        sel ??= _host.View.Build(_selected, _selected, today).GetValueOrDefault(_selected);
        var selHead = new DockPanel { Margin = new Thickness(2, 0, 0, 6) };
        var addBtn = U.GlyphBtn("+", () => _host.OpenQuickAdd(_selected), "이 날에 넣기", Fs(28), Fs(17), Brushes.White, B(_pal.Accent), B(_pal.Accent));
        addBtn.Margin = new Thickness(0);
        DockPanel.SetDock(addBtn, Dock.Right);
        selHead.Children.Add(addBtn);
        var selTitle = new TextBlock { FontSize = Fs(14), FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "이 날 자세히" };
        if (_selected == today) selTitle.Inlines.Add(new Run("오늘  ") { Foreground = B(_pal.Accent) });
        selTitle.Inlines.Add(new Run(_selected.ToString("M월 d일 (ddd)", Theme.Ko)));
        if (sel?.HolidayName != null) selTitle.Inlines.Add(new Run("  " + sel.HolidayName) { Foreground = B(_pal.Holiday), FontSize = Fs(12) });
        var selDate = _selected;
        selTitle.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenDay(selDate); };
        selHead.Children.Add(selTitle);
        stack.Children.Add(selHead);

        var list = new StackPanel { Margin = new Thickness(2, 0, 0, 0) };
        if (Privacy)
        {
            list.Children.Add(Emo.With(Emo.Monkey, "가림 모드예요 — 내용을 숨겼어요", Fs(18), Fs(12.5), null, SubB));
        }
        else if (sel != null)
        {
            if (sel.Memo != null && !string.IsNullOrWhiteSpace(sel.Memo.Text))
            {
                var memo = new TextBlock { FontSize = Fs(12.5), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand };
                U.FillMarkup(memo, sel.Memo.Text, 3, SubB, !_pal.Dark);
                memo.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenDay(selDate); };
                list.Children.Add(memo);
            }
            foreach (var e in sel.Events.Where(e => e.AllDay)) list.Children.Add(EventLine(e, selDate, Ink, SubB, Fs(13)));
            foreach (var e in sel.Events.Where(e => !e.AllDay)) list.Children.Add(EventLine(e, selDate, Ink, SubB, Fs(13)));
            foreach (var t in sel.Todos) list.Children.Add(TodoLine(t, Ink, SubB, Fs(13)));
        }
        if (list.Children.Count == 0)
            list.Children.Add(MiniEmpty(Emo.MascotSleepy, "비어 있는 날이에요", "＋를 누르거나 날짜를 두 번 눌러 넣어 보세요"));
        stack.Children.Add(new ScrollViewer { Content = list, MaxHeight = Fs(240), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });

        return Paper(stack, new Thickness(14, 12, 14, 14), 24);
    }

    private void SaveMiniPosition()
    {
        var scr = TargetScreen();
        double scale = Win32.ScaleAt(scr.WorkingArea.Left + 10, scr.WorkingArea.Top + 10);
        _host.Settings.MiniX = Left - scr.WorkingArea.Left / scale;
        _host.Settings.MiniY = Top - scr.WorkingArea.Top / scale;
        _host.SaveSettings();
    }

    private Border MiniCell(DateOnly d, DateOnly today)
    {
        _days.TryGetValue(d, out var day);
        bool other = d.Month != _month.Month;
        bool isToday = d == today, sel = d == _selected;
        bool red = day?.IsHoliday == true || d.DayOfWeek == DayOfWeek.Sunday;
        var numColor = red ? _pal.Holiday : d.DayOfWeek == DayOfWeek.Saturday ? _pal.Saturday : _pal.Ink;
        double size = Fs(30);
        var cell = new Border
        {
            Height = Fs(42), Background = Brushes.Transparent, Cursor = Cursors.Hand, AllowDrop = true, Opacity = other ? 0.4 : 1,
            Margin = new Thickness(1),
        };
        var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var circle = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(day?.Highlight != null && !isToday ? Fs(9) : size / 2),
            Background = isToday ? B(red ? _pal.Holiday : _pal.Accent)
                : day?.Highlight != null ? B(Theme.Mix(_pal.Paper, Theme.Hex(Palette.HighlighterHex(day.Highlight)), _pal.Dark ? 0.45 : 0.75))
                : sel ? B(_pal.AccentSoft) : Brushes.Transparent,
            BorderBrush = B(_pal.Accent), BorderThickness = new Thickness(sel && !isToday && day?.Highlight != null ? 1.5 : 0),
            Child = new TextBlock
            {
                Text = d.Day.ToString(), FontSize = Fs(13), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                FontWeight = isToday || sel ? FontWeights.Bold : FontWeights.Medium,
                Foreground = isToday ? Brushes.White : day?.Highlight != null && !_pal.Dark ? (red ? B(_pal.Holiday) : Theme.Brush(Theme.Ink)) : sel && !red ? B(_pal.Accent) : B(numColor),
            },
        };
        st.Children.Add(circle);
        var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = Fs(6), Margin = new Thickness(0, 2, 0, 0) };
        if (day != null && !Privacy)
        {
            var colors = day.Events.Select(e => e.IsDeadline ? Theme.ToHex(_pal.Holiday) : e.Color)
                .Concat(day.Todos.Where(t => !t.Done && t.CarriedDays >= 0).Select(t => t.Color)).Take(3).ToList();
            foreach (var c in colors) dots.Children.Add(new Ellipse { Width = Fs(5), Height = Fs(5), Fill = B(Theme.Hex(c)), Margin = new Thickness(1, 0, 1, 0) });
            if (day.Memo != null && colors.Count < 3) dots.Children.Add(new Ellipse { Width = Fs(5), Height = Fs(5), Fill = B(_pal.Faint), Margin = new Thickness(1, 0, 1, 0) });
            var tip = new List<string>();
            if (day.HolidayName != null) tip.Add(day.HolidayName);
            tip.AddRange(day.Events.Take(6).Select(e => (e.AllDay ? "" : e.TimeOn(d) + " ") + e.Title));
            tip.AddRange(day.Todos.Take(4).Select(t => (t.Done ? "✓ " : "○ ") + t.Item.Title));
            if (tip.Count > 0) cell.ToolTip = string.Join("\n", tip);
        }
        st.Children.Add(dots);
        cell.Child = st;
        if (!isToday && !sel && day?.Highlight == null)
        {
            cell.MouseEnter += (_, _) => circle.Background = B(_pal.Kind == SkinKind.Clean ? _pal.Line : _pal.Tile);
            cell.MouseLeave += (_, _) => circle.Background = Brushes.Transparent;
        }
        HookCell(cell, d);
        return cell;
    }
}
