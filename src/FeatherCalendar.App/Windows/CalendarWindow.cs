using System.Windows.Interop;
using System.Windows.Media.Effects;
using FeatherCalendar.App.Native;
using FeatherCalendar.App.Ui;
using WinForms = System.Windows.Forms;

namespace FeatherCalendar.App.Windows;

/// <summary>
/// 바탕화면 달력. 큰 달력(바탕화면 대부분을 쓰는 한 달 칸)과 작은 위젯(작은 달력 + 일정 목록) 두 모양.
/// 바탕화면 층에 붙어 있고 눌러도 앞으로 나오지 않음. 편집은 따로 뜨는 창에서.
/// </summary>
internal sealed class CalendarWindow : Window
{
    private readonly AppHost _host;
    private DateOnly _month;
    private DateOnly _selected;
    private bool _darkText = true;
    private readonly Border _root = new();
    private Dictionary<DateOnly, DayData> _days = new();
    private Point _dragStart;
    private bool _placing;

    public CalendarWindow(AppHost host)
    {
        _host = host;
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
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Content = _root;
        AllowDrop = true;
        SourceInitialized += (_, _) =>
        {
            DesktopPinner.Pin(this, noActivate: true);
            var src = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            src?.AddHook(WndProc);
        };
        SizeChanged += (_, _) => { if (!_placing) Render(); };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(Place));
    }

    public WidgetMode Mode => _host.Settings.Mode;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_SETTINGCHANGE && wParam.ToInt32() == 0x14)
            Dispatcher.BeginInvoke(new Action(() => { UpdateTextTheme(); Render(); }));
        else if (msg == Win32.WM_DISPLAYCHANGE)
            Dispatcher.BeginInvoke(new Action(Place));
        return IntPtr.Zero;
    }

    // ───────────────────────── 자리 잡기 ─────────────────────────

    public WinForms.Screen TargetScreen()
    {
        var name = _host.Settings.Monitor;
        return WinForms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == name) ?? WinForms.Screen.PrimaryScreen ?? WinForms.Screen.AllScreens[0];
    }

    /// <summary>모니터·아이콘·여백을 보고 창 자리를 정함</summary>
    public void Place()
    {
        _placing = true;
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
                DesktopPinner.PlacePhysical(this, left, top, width, Math.Max(200, bottom - top));
            }
            else
            {
                double w = Math.Clamp(s.MiniWidth, 280, 520);
                Width = w;
                SizeToContent = SizeToContent.Height;
                double waL = wa.Left / scale, waT = wa.Top / scale, waR = wa.Right / scale;
                double x = double.IsNaN(s.MiniX) ? waR - w - 24 : waL + s.MiniX;
                double y = double.IsNaN(s.MiniY) ? waT + 24 : waT + s.MiniY;
                Left = x;
                Top = y;
            }
            UpdateTextTheme();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("place: " + ex);
        }
        finally
        {
            _placing = false;
        }
        Render();
    }

    private void UpdateTextTheme()
    {
        var s = _host.Settings;
        if (s.TextTheme == TextTheme.Dark) { _darkText = true; return; }
        if (s.TextTheme == TextTheme.Light) { _darkText = false; return; }
        if (Mode == WidgetMode.Mini) { _darkText = true; return; } // 작은 위젯은 카드 배경이 있음
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !Win32.GetWindowRect(hwnd, out var r)) return;
            var scr = TargetScreen();
            var mon = new Win32.RECT { Left = scr.Bounds.Left, Top = scr.Bounds.Top, Right = scr.Bounds.Right, Bottom = scr.Bounds.Bottom };
            var lum = Wallpaper.Luminance(mon, r);
            if (lum != null) _darkText = lum.Value >= 0.55;
        }
        catch { }
    }

    // ───────────────────────── 색 ─────────────────────────

    private Brush InkB => _darkText ? Theme.Brush(Theme.Ink) : Brushes.White;
    private Brush SubB => _darkText ? Theme.Brush("#4B5563") : Theme.Brush("#E5E7EB");
    private Color CellBase => _darkText ? Colors.White : Colors.Black;
    private double Fs(double px) => px * _host.Settings.FontScale;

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
        if (Mode == WidgetMode.Mini) _selected = _month;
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

    // ───────────────────────── 그리기 ─────────────────────────

    public void Render()
    {
        try
        {
            var (from, to) = VisibleRange();
            var today = DateOnly.FromDateTime(DateTime.Today);
            // 보이는 칸만 계산 (먼 달을 볼 때 오늘까지 길게 계산하지 않음). 오늘 할 일 칸에 쓸 오늘은 따로
            _days = _host.View.Build(from, to, today);
            if (today < from || today > to)
                foreach (var kv in _host.View.Build(today, today, today)) _days[kv.Key] = kv.Value;
            UIElement content = Mode == WidgetMode.Big ? BuildBig(today) : BuildMini(today);
            if (_host.PrivacyActive)
            {
                var g = new Grid();
                if (content is FrameworkElement fe) fe.Effect = new BlurEffect { Radius = 22, KernelType = KernelType.Gaussian };
                g.Children.Add(content);
                g.Children.Add(PrivacyBadge());
                content = g;
            }
            _root.Child = content;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("render: " + ex);
            _root.Child = new TextBlock { Text = "달력을 그리다 문제가 생겼어요: " + ex.Message, Foreground = Brushes.Red, Margin = new Thickness(20) };
        }
    }

    private UIElement PrivacyBadge()
    {
        var b = new Border
        {
            Background = Theme.Brush("#1E2228", 0.78), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 10, 18, 10),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand,
            Child = new TextBlock
            {
                Text = $"🔒 가림 모드  ·  {_host.Settings.Hotkeys.Privacy} 로 풀기", Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold,
            },
        };
        b.MouseLeftButtonUp += (_, _) => _host.SetPrivacy(false);
        return b;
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
        if (s.ShowTodoPanel) outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Fs(250)) });

        var header = BuildHeader(today);
        Grid.SetColumnSpan(header, outer.ColumnDefinitions.Count);
        outer.Children.Add(header);

        // 요일 머리줄
        var dowRow = new Grid { Margin = new Thickness(0, 6, 0, 4) };
        if (s.ShowWeekNumbers) dowRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Fs(30)) });
        for (int i = 0; i < 7; i++) dowRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string[] names = { "일", "월", "화", "수", "목", "금", "토" };
        for (int i = 0; i < 7; i++)
        {
            int dow = (i + (s.WeekStartsMonday ? 1 : 0)) % 7;
            var t = new TextBlock
            {
                Text = names[dow], FontSize = Fs(13), FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 0),
                Foreground = dow == 0 ? Theme.Brush(Theme.Holiday) : dow == 6 ? Theme.Brush(_darkText ? Theme.Saturday : Theme.Hex("#9DB7FF")) : SubB,
            };
            Grid.SetColumn(t, i + (s.ShowWeekNumbers ? 1 : 0));
            dowRow.Children.Add(t);
        }
        Grid.SetRow(dowRow, 1);
        outer.Children.Add(dowRow);

        // 날짜 칸
        int weeks = WeekCount();
        var grid = new Grid();
        if (s.ShowWeekNumbers) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Fs(30)) });
        for (int i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int r = 0; r < weeks; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        double availH = Math.Max(200, ActualHeight - Fs(120));
        double cellH = availH / weeks;
        var first = FirstCell();
        for (int r = 0; r < weeks; r++)
        {
            if (s.ShowWeekNumbers)
            {
                var wd = first.AddDays(r * 7 + 3);
                var wn = new TextBlock
                {
                    Text = $"{WorkCalendar.IsoWeek(wd)}", FontSize = Fs(11), Foreground = SubB, Opacity = 0.85,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), ToolTip = $"{WorkCalendar.IsoWeek(wd)}주차",
                };
                Grid.SetRow(wn, r);
                grid.Children.Add(wn);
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
            var panel = BuildTodoPanel(today);
            Grid.SetRow(panel, 1);
            Grid.SetRowSpan(panel, 2);
            Grid.SetColumn(panel, 1);
            outer.Children.Add(panel);
        }

        var host = new Border { Child = outer, Padding = new Thickness(4) };
        if (!_darkText) host.Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.75, Color = Colors.Black, Direction = 270 };
        return host;
    }

    private FrameworkElement BuildHeader(DateOnly today)
    {
        var s = _host.Settings;
        var g = new Grid { Margin = new Thickness(6, 0, 6, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = new TextBlock
        {
            Text = $"{_month.Year}년 {_month.Month}월", FontFamily = Theme.Title, FontSize = Fs(30), FontWeight = FontWeights.ExtraBold,
            Foreground = InkB, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "오늘로",
        };
        title.MouseLeftButtonUp += (_, _) => GoToday();
        var nav = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 4, 0, 0) };
        nav.Children.Add(HeadBtn("◀", () => Shift(-1), "지난달"));
        nav.Children.Add(HeadBtn("▶", () => Shift(1), "다음 달"));
        nav.Children.Add(HeadBtn("오늘", GoToday, $"오늘로 ({s.Hotkeys.Today})"));
        var left = new StackPanel();
        left.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { title, nav } });
        if (s.ShowWorkdayInfo)
        {
            var (mw, wk) = WorkCalendar.MonthWeek(today);
            int total = WorkCalendar.WorkdaysInMonth(_month.Year, _month.Month, s.WorkDays);
            string info = $"근무일 {total}일";
            if (_month.Year == today.Year && _month.Month == today.Month)
                info += $" · 남은 근무일 {WorkCalendar.RemainingWorkdays(today, s.WorkDays)}일 · 오늘 {mw}월 {wk}주차 ({WorkCalendar.IsoWeek(today)}주)";
            left.Children.Add(new TextBlock { Text = info, FontSize = Fs(12.5), Foreground = SubB, Margin = new Thickness(2, 2, 0, 0) });
        }
        g.Children.Add(left);

        // 마감 띠
        if (s.ShowDeadlineBar)
        {
            var dl = new WrapPanel { Margin = new Thickness(18, 6, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            foreach (var d in _host.View.UpcomingDeadlines(today).Take(4))
            {
                var color = d.DaysLeft <= 1 ? Theme.Holiday : d.DaysLeft <= 3 ? Theme.Warn : Theme.Accent;
                var chip = new Border
                {
                    Background = Theme.Brush(color, _darkText ? 0.14 : 0.55), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 3),
                    Margin = new Thickness(0, 0, 6, 4), Cursor = Cursors.Hand, ToolTip = $"{d.Date:M월 d일} 마감",
                    Child = new TextBlock
                    {
                        FontSize = Fs(12.5), Foreground = _darkText ? Theme.Brush(color) : Brushes.White, FontWeight = FontWeights.SemiBold,
                        Text = $"{d.Label}  {d.Title}", MaxWidth = Fs(220), TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                };
                var dd = d;
                chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenRef(dd.Ref, dd.Date, dd.Source == EntrySource.Google); };
                dl.Children.Add(chip);
            }
            Grid.SetColumn(dl, 1);
            g.Children.Add(dl);
        }

        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
        if (_host.Google.Accounts.Any(a => a.NeedsReconnect))
            tools.Children.Add(HeadBtn("⚠ 구글 다시 연결", () => _host.OpenSettings("google"), "구글 연결이 만료됐어요"));
        tools.Children.Add(SyncBadge());
        tools.Children.Add(HeadBtn("＋", () => _host.OpenQuickAdd(), $"빠른 입력 ({s.Hotkeys.QuickAdd})"));
        tools.Children.Add(HeadBtn("🔍", () => _host.OpenSearch(), $"검색 ({s.Hotkeys.Search})"));
        tools.Children.Add(HeadBtn("📝", () => _host.Notes.NewNote(), $"새 메모지 ({s.Hotkeys.NewNote})"));
        tools.Children.Add(HeadBtn("🔒", () => _host.SetPrivacy(!_host.Settings.PrivacyOn), $"가림 모드 ({s.Hotkeys.Privacy})"));
        tools.Children.Add(HeadBtn("⇲", () => _host.ToggleMode(), $"작은 위젯으로 ({s.Hotkeys.ToggleMode})"));
        tools.Children.Add(HeadBtn("⚙", () => _host.OpenSettings(null), "설정"));
        Grid.SetColumn(tools, 2);
        g.Children.Add(tools);
        return g;
    }

    private UIElement SyncBadge()
    {
        var st = _host.Sync.State;
        var (glyph, tip, color) = st switch
        {
            SyncState.Off => ("☁", "동기화 꺼짐 — 설정에서 켜기", Theme.Sub),
            SyncState.Syncing => ("⟳", "동기화하는 중…", Theme.Accent),
            SyncState.Error => ("☁!", "동기화 문제: " + _host.Sync.LastError, Theme.Warn),
            _ => ("☁✓", _host.Sync.LastSyncLocal is DateTime t ? $"동기화됨 {t:HH:mm}" : "동기화됨", Theme.Ok),
        };
        var b = HeadBtn(glyph, () => { if (st == SyncState.Off) _host.OpenSettings("sync"); else _host.Sync.Trigger(0); }, tip);
        if (b is Border bb && bb.Child is TextBlock tb) tb.Foreground = _darkText ? Theme.Brush(color) : Brushes.White;
        return b;
    }

    private FrameworkElement HeadBtn(string text, Action onClick, string tip)
    {
        var b = new Border
        {
            Background = Theme.Brush(CellBase, _darkText ? 0.55 : 0.35), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(text.Length > 2 ? 9 : 7, 3, text.Length > 2 ? 9 : 7, 3), Margin = new Thickness(3, 0, 0, 0),
            Cursor = Cursors.Hand, ToolTip = tip,
            Child = new TextBlock { Text = text, FontSize = Fs(13.5), Foreground = InkB, FontWeight = FontWeights.SemiBold },
        };
        b.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try { onClick(); } catch (Exception ex) { Diagnostics.Log("head: " + ex); }
        };
        return b;
    }

    private Border BuildBigCell(DateOnly d, DateOnly today, double cellH)
    {
        var s = _host.Settings;
        _days.TryGetValue(d, out var day);
        bool other = d.Month != _month.Month;
        bool isToday = d == today;
        var baseAlpha = Math.Max(s.CellOpacity / 100.0, 0.004);
        Brush bg = day?.Highlight != null
            ? Theme.Brush(Palette.HighlighterHex(day.Highlight), _darkText ? 0.62 : 0.55)
            : Theme.Brush(CellBase, baseAlpha);
        var cell = new Border
        {
            Background = bg,
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(2),
            Padding = new Thickness(7, 4, 6, 4),
            BorderThickness = new Thickness(isToday ? 2 : 0),
            BorderBrush = Theme.Brush(Theme.Accent),
            Opacity = other ? 0.5 : 1,
            AllowDrop = true,
            ClipToBounds = true,
        };
        bool hl = day?.Highlight != null;
        var ink = hl ? Theme.Brush(Theme.Ink) : InkB;
        var sub = hl ? Theme.Brush("#4B5563") : SubB;
        var stack = new StackPanel();
        // 머리줄: 날짜 · 공휴일 · 음력
        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 2) };
        bool red = day?.IsHoliday == true || d.DayOfWeek == DayOfWeek.Sunday;
        var num = new TextBlock
        {
            Text = d.Day.ToString(), FontSize = Fs(15), FontWeight = isToday ? FontWeights.ExtraBold : FontWeights.SemiBold,
            Foreground = red ? Theme.Brush(Theme.Holiday) : d.DayOfWeek == DayOfWeek.Saturday ? Theme.Brush(_darkText || hl ? Theme.Saturday : Theme.Hex("#A9C1FF")) : ink,
        };
        head.Children.Add(num);
        if (!string.IsNullOrEmpty(day?.LunarLabel) && (d.Day == 1 || day!.LunarLabel.EndsWith(".1") || day.LunarLabel.EndsWith(".15") || cellH > 110))
        {
            var lun = new TextBlock { Text = day!.LunarLabel, FontSize = Fs(10.5), Foreground = sub, Opacity = 0.8, Margin = new Thickness(6, 2, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
            DockPanel.SetDock(lun, Dock.Right);
            head.Children.Insert(0, lun);
        }
        if (day?.HolidayName != null)
            head.Children.Add(new TextBlock
            {
                Text = day.HolidayName, FontSize = Fs(11), Foreground = Theme.Brush(Theme.Holiday), Margin = new Thickness(6, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom,
            });
        else if (day?.HasDeadline == true)
            head.Children.Add(new TextBlock { Text = "⏰", FontSize = Fs(11), Margin = new Thickness(5, 1, 0, 0), ToolTip = "마감" });
        else head.Children.Add(new TextBlock());
        stack.Children.Add(head);

        // 줄 수 계산 — 넘치면 "+N개"
        double lineH = Fs(17.5);
        int capacity = Math.Max(1, (int)((cellH - Fs(30) - 8) / lineH));
        var lines = new List<FrameworkElement>();
        if (day != null)
        {
            if (day.Memo != null && !string.IsNullOrWhiteSpace(day.Memo.Text))
            {
                var memo = new TextBlock { FontSize = Fs(12), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 1), Cursor = Cursors.Hand };
                int memoLines = Math.Min(3, Math.Max(1, capacity / 3));
                U.FillMarkup(memo, day.Memo.Text, memoLines, ink, _darkText || hl);
                memo.MaxHeight = lineH * memoLines + 2;
                memo.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenDay(d); };
                lines.Add(memo);
            }
            foreach (var e in day.Events) lines.Add(EventLine(e, ink, sub));
            foreach (var t in day.Todos) lines.Add(TodoLine(t, d, ink, sub));
        }
        if (lines.Count > capacity)
        {
            int shown = Math.Max(0, capacity - 1);
            foreach (var l in lines.Take(shown)) stack.Children.Add(l);
            var more = new TextBlock { Text = $"+{lines.Count - shown}개 더", FontSize = Fs(11.5), Foreground = sub, Cursor = Cursors.Hand };
            more.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenDay(d); };
            stack.Children.Add(more);
        }
        else foreach (var l in lines) stack.Children.Add(l);

        cell.Child = stack;
        HookCell(cell, d);
        return cell;
    }

    private FrameworkElement EventLine(EventEntry e, Brush ink, Brush sub)
    {
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = Theme.Brush(e.Color), Margin = new Thickness(0, 2, 5, 2) };
        var text = new TextBlock { FontSize = Fs(12), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        if (e.Overlaps) text.Inlines.Add(new Run("⚠ ") { Foreground = Theme.Brush(Theme.Warn) });
        if (e.IsDeadline) text.Inlines.Add(new Run("⏰ "));
        if (e.Pending) text.Inlines.Add(new Run("⏳ "));
        if (!e.AllDay) text.Inlines.Add(new Run(e.Start.ToString("HH:mm") + " ") { Foreground = sub, FontSize = Fs(11) });
        var titleRun = new Run(e.Title) { Foreground = ink };
        text.Inlines.Add(titleRun);
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 1), Cursor = Cursors.Hand, Background = Brushes.Transparent };
        if (e.Highlight != null)
        {
            dock.Background = Theme.Brush(Palette.HighlighterHex(e.Highlight), 0.85);
            titleRun.Foreground = Theme.Brush(Theme.Ink);
        }
        DockPanel.SetDock(bar, Dock.Left);
        dock.Children.Add(bar);
        dock.Children.Add(text);
        dock.ToolTip = $"{e.Title}\n{(e.AllDay ? "종일" : $"{e.Start:HH:mm}~{e.End:HH:mm}")}{(e.Location != null ? " · " + e.Location : "")}\n{e.CalendarName}{(e.Overlaps ? "\n⚠ 다른 일정과 시간이 겹쳐요" : "")}";
        dock.MouseLeftButtonUp += (_, ev) => { ev.Handled = true; _host.OpenEntry(e); };
        dock.MouseLeftButtonDown += (_, ev) => { if (ev.ClickCount >= 2) ev.Handled = true; };
        MakeDraggable(dock, "ev|" + (e.Source == EntrySource.Google ? "g|" : "l|") + e.Ref + "|" + e.OccurrenceDate.ToString("yyyyMMdd"));
        return dock;
    }

    private FrameworkElement TodoLine(TodoEntry t, DateOnly d, Brush ink, Brush sub)
    {
        var box = new TextBlock { Text = t.Done ? "☑" : "☐", FontSize = Fs(13), Foreground = t.Done ? sub : Theme.Brush(t.Color), Margin = new Thickness(0, 0, 4, 0), Cursor = Cursors.Hand, ToolTip = "완료" };
        box.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.ToggleTodo(t.Item, t.ShownOn); };
        var text = new TextBlock { FontSize = Fs(12), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = t.Done ? sub : ink };
        if (t.Item.IsDeadline) text.Inlines.Add(new Run("⏰ "));
        if (t.CarriedDays > 0) text.Inlines.Add(new Run("↪ ") { Foreground = Theme.Brush(Theme.Warn) });
        if (!string.IsNullOrEmpty(t.Item.FilePath)) text.Inlines.Add(new Run("📎 "));
        var title = new Run(t.Item.Title);
        if (t.Done) title.TextDecorations = TextDecorations.Strikethrough;
        text.Inlines.Add(title);
        if (t.CarriedDays > 0) text.Inlines.Add(new Run($" {t.CarriedDays}일째") { Foreground = Theme.Brush(Theme.Warn), FontSize = Fs(10.5) });
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 1), Cursor = Cursors.Hand, Background = Brushes.Transparent, Opacity = t.CarriedDays < 0 ? 0.45 : 1 };
        DockPanel.SetDock(box, Dock.Left);
        dock.Children.Add(box);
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

    private void HookCell(FrameworkElement cell, DateOnly d)
    {
        cell.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { e.Handled = true; _host.OpenDay(d); }
            else if (Mode == WidgetMode.Mini) { _selected = d; Render(); }
        };
        cell.ContextMenu = BuildCellMenu(d);
        cell.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent("feather-calendar") ? DragDropEffects.Move
                : e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        };
        cell.Drop += (_, e) =>
        {
            e.Handled = true;
            try
            {
                if (e.Data.GetData("feather-calendar") is string payload) _host.MoveByPayload(payload, d);
                else if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                    foreach (var f in files.Take(10)) _host.AddFileTodo(d, f);
            }
            catch (Exception ex) { Diagnostics.Log("drop: " + ex); }
        };
    }

    private ContextMenu BuildCellMenu(DateOnly d)
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = Theme.DateLabel(d), IsEnabled = false, FontWeight = FontWeights.SemiBold });
        var hl = new MenuItem { Header = "형광펜 칠하기" };
        foreach (var (key, name, hex) in Palette.Highlighters)
        {
            var k = key;
            var mi = new MenuItem { Header = name, Icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Theme.Brush(hex) } };
            mi.Click += (_, _) => _host.SetHighlight(d, k);
            hl.Items.Add(mi);
        }
        var clear = new MenuItem { Header = "지우기" };
        clear.Click += (_, _) => _host.SetHighlight(d, null);
        hl.Items.Add(new Separator());
        hl.Items.Add(clear);
        menu.Items.Add(hl);
        menu.Items.Add(new Separator());
        Add(menu, "일정 추가", () => _host.NewEvent(d, null));
        Add(menu, "할 일 추가", () => _host.NewTodo(d));
        Add(menu, "마감 추가", () => _host.NewTodo(d, deadline: true));
        Add(menu, "메모 쓰기·이 날 자세히", () => _host.OpenDay(d));
        menu.Items.Add(new Separator());
        Add(menu, "빠른 입력", () => _host.OpenQuickAdd(d));
        return menu;
    }

    private static void Add(ContextMenu m, string header, Action a)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => a();
        m.Items.Add(mi);
    }

    private Border BuildTodoPanel(DateOnly today)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "오늘 할 일", FontSize = Fs(15), FontWeight = FontWeights.Bold, Foreground = Theme.Brush(Theme.Ink), Margin = new Thickness(0, 0, 0, 6) });
        _days.TryGetValue(today, out var td);
        var todos = td?.Todos ?? new List<TodoEntry>();
        if (todos.Count == 0 || todos.All(t => t.Done))
            panel.Children.Add(new TextBlock
            {
                Text = todos.Count == 0 ? "오늘 할 일이 없어요" : "오늘 할 일을 다 했어요 🎉",
                FontSize = Fs(12.5), Foreground = Theme.Brush(Theme.Sub), Margin = new Thickness(0, 2, 0, 6),
            });
        foreach (var t in todos.Where(t => t.CarriedDays >= 0)) panel.Children.Add(TodoLine(t, today, Theme.Brush(Theme.Ink), Theme.Brush(Theme.Sub)));
        var add = new Border
        {
            Background = Theme.Brush(Theme.Back), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand,
            Child = new TextBlock { Text = "＋ 할 일 추가", FontSize = Fs(12.5), Foreground = Theme.Brush(Theme.Sub) },
        };
        add.MouseLeftButtonUp += (_, _) => _host.OpenQuickAdd(today, todo: true);
        panel.Children.Add(add);

        // 다가오는 일정 (3일)
        panel.Children.Add(new TextBlock { Text = "다가오는 일정", FontSize = Fs(14), FontWeight = FontWeights.Bold, Foreground = Theme.Brush(Theme.Ink), Margin = new Thickness(0, 16, 0, 6) });
        int shown = 0;
        var upcoming = _host.View.Build(today, today.AddDays(3), today);
        for (int i = 0; i < 4 && shown < 10; i++)
        {
            var d = today.AddDays(i);
            if (!upcoming.TryGetValue(d, out var dd) || dd.Events.Count == 0) continue;
            panel.Children.Add(new TextBlock { Text = i == 0 ? "오늘" : i == 1 ? "내일" : Theme.DateLabel(d), FontSize = Fs(11.5), Foreground = Theme.Brush(Theme.Sub), Margin = new Thickness(0, 4, 0, 2) });
            foreach (var e in dd.Events.Take(5)) { panel.Children.Add(EventLine(e, Theme.Brush(Theme.Ink), Theme.Brush(Theme.Sub))); shown++; }
        }
        if (shown == 0) panel.Children.Add(new TextBlock { Text = "3일 안에 일정이 없어요", FontSize = Fs(12), Foreground = Theme.Brush(Theme.Sub) });

        return new Border
        {
            Background = Theme.Brush(Colors.White, 0.86), CornerRadius = new CornerRadius(12), Padding = new Thickness(12),
            Margin = new Thickness(8, 2, 2, 2), Effect = null, Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = panel },
        };
    }

    // ───────────── 작은 위젯 ─────────────

    private UIElement BuildMini(DateOnly today)
    {
        var s = _host.Settings;
        var stack = new StackPanel();
        // 머리줄
        var head = new DockPanel { Margin = new Thickness(2, 0, 0, 6), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        var title = new TextBlock { FontFamily = Theme.Title, FontSize = Fs(20), FontWeight = FontWeights.ExtraBold, Foreground = Theme.Brush(Theme.Ink), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "오늘로" };
        title.Inlines.Add(new Run($"{_month.Month}월"));
        title.Inlines.Add(new Run($" {_month.Year}") { FontSize = Fs(12), Foreground = Theme.Brush(Theme.Sub), FontFamily = Theme.Body, FontWeight = FontWeights.Medium });
        title.MouseLeftButtonUp += (_, e) => { e.Handled = true; GoToday(); };
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        var darkKeep = _darkText;
        _darkText = true;
        tools.Children.Add(HeadBtn("◀", () => Shift(-1), "지난달"));
        tools.Children.Add(HeadBtn("▶", () => Shift(1), "다음 달"));
        tools.Children.Add(SyncBadge());
        tools.Children.Add(HeadBtn("🔍", () => _host.OpenSearch(), "검색"));
        tools.Children.Add(HeadBtn("⇱", () => _host.ToggleMode(), "큰 달력으로"));
        tools.Children.Add(HeadBtn("⚙", () => _host.OpenSettings(null), "설정"));
        _darkText = darkKeep;
        DockPanel.SetDock(tools, Dock.Right);
        head.Children.Add(tools);
        head.Children.Add(title);
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 1)
            {
                try { DragMove(); } catch { }
                SaveMiniPosition();
            }
        };
        stack.Children.Add(head);

        // 마감 한 줄
        var dls = _host.View.UpcomingDeadlines(today).Take(2).ToList();
        if (s.ShowDeadlineBar && dls.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var d in dls)
            {
                var color = d.DaysLeft <= 1 ? Theme.Holiday : d.DaysLeft <= 3 ? Theme.Warn : Theme.Accent;
                var dd = d;
                var chip = U.Chip($"{d.Label} {d.Title}", color, Fs(11.5));
                chip.Cursor = Cursors.Hand;
                chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenRef(dd.Ref, dd.Date, dd.Source == EntrySource.Google); };
                wrap.Children.Add(chip);
            }
            stack.Children.Add(wrap);
        }

        // 작은 달력
        var grid = new Grid();
        for (int i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string[] names = { "일", "월", "화", "수", "목", "금", "토" };
        for (int i = 0; i < 7; i++)
        {
            int dow = (i + (s.WeekStartsMonday ? 1 : 0)) % 7;
            var t = new TextBlock { Text = names[dow], FontSize = Fs(11), HorizontalAlignment = HorizontalAlignment.Center, Foreground = dow == 0 ? Theme.Brush(Theme.Holiday) : dow == 6 ? Theme.Brush(Theme.Saturday) : Theme.Brush(Theme.Sub) };
            Grid.SetColumn(t, i);
            grid.Children.Add(t);
        }
        var first = FirstCell();
        for (int r = 0; r < 6; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Fs(36)) });
            for (int c = 0; c < 7; c++)
            {
                var d = first.AddDays(r * 7 + c);
                var cell = MiniCell(d, today);
                Grid.SetRow(cell, r + 1);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        stack.Children.Add(grid);

        // 고른 날 일정·할 일
        stack.Children.Add(new Border { Height = 1, Background = Theme.Brush(Theme.Line), Margin = new Thickness(0, 8, 0, 6) });
        _days.TryGetValue(_selected, out var sel);
        if (sel == null) sel = _host.View.Build(_selected, _selected, today).GetValueOrDefault(_selected);
        var selHead = new DockPanel();
        var addBtn = HeadBtn("＋", () => _host.OpenQuickAdd(_selected), "이 날에 빠른 입력");
        DockPanel.SetDock(addBtn, Dock.Right);
        selHead.Children.Add(addBtn);
        selHead.Children.Add(new TextBlock
        {
            Text = (_selected == today ? "오늘 · " : "") + Theme.DateLabel(_selected) + (sel?.HolidayName != null ? " · " + sel.HolidayName : ""),
            FontSize = Fs(13), FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), VerticalAlignment = VerticalAlignment.Center,
        });
        stack.Children.Add(selHead);
        var list = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        if (sel != null)
        {
            if (sel.Memo != null && !string.IsNullOrWhiteSpace(sel.Memo.Text))
            {
                var memo = new TextBlock { FontSize = Fs(12), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand };
                U.FillMarkup(memo, sel.Memo.Text, 3, Theme.Brush(Theme.Ink), true);
                var d = _selected;
                memo.MouseLeftButtonUp += (_, e) => { e.Handled = true; _host.OpenDay(d); };
                list.Children.Add(memo);
            }
            foreach (var e in sel.Events) list.Children.Add(EventLine(e, Theme.Brush(Theme.Ink), Theme.Brush(Theme.Sub)));
            foreach (var t in sel.Todos) list.Children.Add(TodoLine(t, _selected, Theme.Brush(Theme.Ink), Theme.Brush(Theme.Sub)));
        }
        if (list.Children.Count == 0)
            list.Children.Add(new TextBlock { Text = "일정이 없어요 · 날짜를 두 번 눌러 메모를 써 보세요", FontSize = Fs(12), Foreground = Theme.Brush(Theme.Sub), TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(new ScrollViewer { Content = list, MaxHeight = Fs(220), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        return new Border
        {
            Background = Theme.Brush(Colors.White, Math.Clamp(0.55 + s.CellOpacity / 100.0, 0.55, 0.97)),
            CornerRadius = new CornerRadius(16), Padding = new Thickness(12),
            BorderBrush = Theme.Brush(Colors.White, 0.7), BorderThickness = new Thickness(1),
            Margin = new Thickness(10), Effect = Theme.Shadow(20, 4, 0.18), Child = stack,
        };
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
        var cell = new Border
        {
            CornerRadius = new CornerRadius(8), Margin = new Thickness(1.5), Cursor = Cursors.Hand,
            Background = day?.Highlight != null ? Theme.Brush(Palette.HighlighterHex(day.Highlight), 0.8)
                : d == _selected ? Theme.Brush(Theme.AccentSoft) : Theme.Brush(Colors.White, 0.004),
            BorderBrush = Theme.Brush(Theme.Accent), BorderThickness = new Thickness(d == today ? 1.8 : 0),
            Opacity = other ? 0.4 : 1, AllowDrop = true,
        };
        var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        bool red = day?.IsHoliday == true || d.DayOfWeek == DayOfWeek.Sunday;
        st.Children.Add(new TextBlock
        {
            Text = d.Day.ToString(), FontSize = Fs(13), HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = d == today ? FontWeights.ExtraBold : FontWeights.Medium,
            Foreground = red ? Theme.Brush(Theme.Holiday) : d.DayOfWeek == DayOfWeek.Saturday ? Theme.Brush(Theme.Saturday) : Theme.Brush(Theme.Ink),
        });
        if (day != null)
        {
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 6 };
            var colors = day.Events.Select(e => e.IsDeadline ? Theme.ToHex(Theme.Holiday) : e.Color)
                .Concat(day.Todos.Where(t => !t.Done && t.CarriedDays >= 0).Select(t => t.Color)).Take(4).ToList();
            foreach (var c in colors) dots.Children.Add(new Border { Width = 4.5, Height = 4.5, CornerRadius = new CornerRadius(2.25), Background = Theme.Brush(c), Margin = new Thickness(1, 0, 1, 0) });
            if (day.Memo != null) dots.Children.Add(new TextBlock { Text = "✎", FontSize = 7, Foreground = Theme.Brush(Theme.Sub), Margin = new Thickness(1, -2, 0, 0) });
            st.Children.Add(dots);
            var tip = new List<string>();
            if (day.HolidayName != null) tip.Add(day.HolidayName);
            tip.AddRange(day.Events.Take(6).Select(e => (e.AllDay ? "" : e.Start.ToString("HH:mm ")) + e.Title));
            tip.AddRange(day.Todos.Take(4).Select(t => (t.Done ? "☑ " : "☐ ") + t.Item.Title));
            if (tip.Count > 0) cell.ToolTip = string.Join("\n", tip);
        }
        cell.Child = st;
        HookCell(cell, d);
        return cell;
    }
}
