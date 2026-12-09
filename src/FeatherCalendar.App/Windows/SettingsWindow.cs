using FeatherCalendar.App.Native;
using FeatherCalendar.App.Ui;
using WinForms = System.Windows.Forms;

namespace FeatherCalendar.App.Windows;

/// <summary>설정 — 화면 · 구글 캘린더 · 동기화 · 보기 범위·분류 · 알림 · 가림 모드·단축키 · AI · 자료</summary>
internal sealed class SettingsWindow : FeatherWindow
{
    private static SettingsWindow? _open;
    private readonly AppHost _host;
    private readonly StackPanel _nav = new() { Margin = new Thickness(12, 4, 12, 12) };
    private readonly ScrollViewer _page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private static readonly (string Key, string Emoji, string Label)[] Pages =
    {
        ("view", Emo.Desktop, "화면"), ("google", Emo.Calendar, "구글 캘린더"), ("naver", Emo.Spiral, "네이버 캘린더"), ("sync", Emo.Cloud, "기기 동기화"), ("scope", Emo.Eye, "보기 범위·분류"),
        ("alarm", Emo.Bell, "알림·마감"), ("privacy", Emo.Monkey, "가림 모드·단축키"), ("ai", Emo.Sparkles, "AI 문장 입력"), ("data", Emo.Dividers, "자료·정보"),
    };

    private DeviceSettings S => _host.Settings;

    /// <summary>설정 창이 그 쪽을 보고 있으면 다시 그림 (다른 창에서 연결했을 때)</summary>
    public static void RefreshIfShowing(string page)
    {
        if (_open != null && _open._current == page) _open.Render(page);
    }

    public static void Open(AppHost host, string? page)
    {
        _open ??= new SettingsWindow(host);
        _open.Go(page ?? "view");
        _open.ShowAndFocus();
    }

    private SettingsWindow(AppHost host) : base("설정", 900, 720, Emo.Gear)
    {
        _host = host;
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(214) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(new ScrollViewer { Content = _nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var pageHost = new Border { Background = Theme.Brush(Theme.Surface), CornerRadius = new CornerRadius(22, 0, 0, 0), BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(1, 1, 0, 0), Child = _page };
        _page.Padding = new Thickness(28, 22, 28, 22);
        Grid.SetColumn(pageHost, 1);
        root.Children.Add(pageHost);
        SetBody(root, false, new Thickness(0));
        Closed += (_, _) => _open = null;
        host.Sync.StateChanged += OnSyncChanged;
        Closed += (_, _) => host.Sync.StateChanged -= OnSyncChanged;
    }

    private string _current = "view";

    private void OnSyncChanged() { if (_current == "sync") Dispatcher.BeginInvoke(new Action(() => Render("sync"))); }

    public void Go(string key)
    {
        if (!Pages.Any(p => p.Key == key)) key = "view";
        Render(key);
    }

    private void BuildNav()
    {
        _nav.Children.Clear();
        foreach (var (key, emoji, label) in Pages)
        {
            bool on = key == _current;
            var k = key;
            var p = Emo.With(emoji, label, 19, 13.5, on ? FontWeights.SemiBold : FontWeights.Medium);
            var b = new Button { Content = p, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 2) };
            U.ApplyStyle(b, "Ghost");
            b.Padding = new Thickness(12, 9, 12, 9);
            if (on) { b.Background = Theme.Brush(Theme.Surface); b.BorderBrush = Theme.Brush(Theme.LineStrong); b.Foreground = Theme.Brush(Theme.AccentDeep); }
            b.Click += (_, _) => Render(k);
            _nav.Children.Add(b);
        }
        _nav.Children.Add(new TextBlock { Text = $"깃털 캘린더 {AppHost.Version}", FontSize = 11.5, Foreground = Theme.Brush(Theme.Faint), Margin = new Thickness(14, 14, 0, 0) });
    }

    private void Changed(bool replace = true)
    {
        _host.SaveSettings();
        if (replace) _host.ApplySettings();
    }

    private System.Windows.Threading.DispatcherTimer? _soon;

    /// <summary>끌기 막대처럼 연달아 바뀌는 값은 손을 멈춘 뒤 한 번만 반영 (가볍게)</summary>
    private void ChangedSoon()
    {
        _soon ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _soon.Stop();
        _soon.Tick -= SoonTick;
        _soon.Tick += SoonTick;
        _soon.Start();
    }

    private void SoonTick(object? s, EventArgs e)
    {
        _soon?.Stop();
        Changed();
    }

    private CheckBox Sw(string text, bool value, Action<bool> set, bool replace = true, string? desc = null) =>
        U.Switch(text, value, v => { set(v); Changed(replace); }, desc);

    private static Border Group(params UIElement[] items)
    {
        var v = new StackPanel();
        foreach (var i in items) v.Children.Add(i);
        var c = U.Card(v, 16);
        c.Background = Theme.Brush(Theme.GroupBack);
        c.Margin = new Thickness(0, 0, 0, 14);
        return c;
    }

    private static TextBlock GroupTitle(string text) => new()
    {
        Text = text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Sub), Margin = new Thickness(4, 4, 0, 8),
    };

    private void Render(string key)
    {
        _current = key;
        BuildNav();
        var p = new StackPanel { MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
        switch (key)
        {
            case "view": PageView(p); break;
            case "google": PageGoogle(p); break;
            case "naver": PageNaver(p); break;
            case "sync": PageSync(p); break;
            case "scope": PageScope(p); break;
            case "alarm": PageAlarm(p); break;
            case "privacy": PagePrivacy(p); break;
            case "ai": PageAi(p); break;
            case "data": PageData(p); break;
        }
        _page.Content = p;
        _page.ScrollToTop();
    }

    // ───────────── 화면 ─────────────
    /// <summary>스킨 고르기: 미리 보기 그림 세 장 — 누르면 바로 바뀜</summary>
    private FrameworkElement SkinPicker()
    {
        var current = Theme.ParseSkin(S.Skin);
        var row = new UniformGrid { Columns = 3 };
        foreach (var (kind, name, desc) in new[]
                 {
                     (SkinKind.Clean, "정돈", "칸 없이 주마다 가는 선 · 색은 오늘과 일정에만"),
                     (SkinKind.Tiles, "칸", "옅은 회색 칸 하나로 통일 · 그림 대신 단색 아이콘"),
                     (SkinKind.Classic, "처음 모양", "베이지 종이 · 주말 칸 색 · 토스페이스 그림"),
                 })
        {
            bool on = kind == current;
            var k = kind;
            var card = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(10), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand,
                Background = Theme.Brush(Theme.Surface), BorderThickness = new Thickness(on ? 2 : 1),
                BorderBrush = Theme.Brush(on ? Theme.Accent : Theme.LineStrong), ToolTip = on ? "지금 쓰는 스킨" : "누르면 바로 바뀌어요",
                Child = U.V(SkinPreview(kind),
                    new TextBlock { Text = name + (on ? "  ✓" : ""), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 8, 0, 2), Foreground = Theme.Brush(on ? Theme.AccentDeep : Theme.Ink) },
                    U.Sub(desc, 11.5)),
            };
            card.MouseLeftButtonUp += (_, _) =>
            {
                if (k == Theme.ParseSkin(S.Skin)) return;
                _host.SetSkin(Theme.SkinKey(k));
                // 설정 창도 새 모양으로 다시 엶 (같은 쪽)
                var page = _current;
                Dispatcher.BeginInvoke(new Action(() => { Close(); SettingsWindow.Open(_host, page); }));
            };
            row.Children.Add(card);
        }
        var hint = U.Hint("달력과 설정 창은 바로 바뀌어요. 이미 열려 있는 다른 창은 다시 열면 바뀌어요.");
        return U.V(row, hint);
    }

    /// <summary>스킨 미리 보기 (작은 달력 그림)</summary>
    private static FrameworkElement SkinPreview(SkinKind k)
    {
        string paper = k == SkinKind.Classic ? "#FFFCF6" : "#FFFFFF";
        var g = new Grid { Height = 74, Margin = new Thickness(0) };
        var bg = new Border { CornerRadius = new CornerRadius(9), Background = Theme.Brush(paper), BorderBrush = Theme.Brush(k == SkinKind.Classic ? "#ECE6DC" : "#E5E8EB"), BorderThickness = new Thickness(1) };
        g.Children.Add(bg);
        var grid = new UniformGrid { Columns = 5, Rows = 3, Margin = new Thickness(6, 8, 6, 6) };
        for (int i = 0; i < 15; i++)
        {
            int col = i % 5;
            bool today = i == 7;
            string? fill = k switch
            {
                SkinKind.Classic => today ? "#E9EDFF" : col == 0 ? "#FBEDEA" : col == 4 ? "#EEF0F6" : "#F6F2EA",
                SkinKind.Tiles => today ? "#EEF1FE" : "#F4F5F7",
                _ => today ? "#EEF1FE" : null,
            };
            var cell = new Border
            {
                Margin = new Thickness(k == SkinKind.Clean ? 0 : 1.5), CornerRadius = new CornerRadius(k == SkinKind.Clean ? 0 : 4),
                Background = fill != null ? Theme.Brush(fill) : Brushes.Transparent,
                BorderBrush = Theme.Brush("#EBEDF0"), BorderThickness = new Thickness(0, 0, 0, k == SkinKind.Clean ? 1 : 0),
            };
            // 날짜 점 + 일정 막대
            var dot = new Border
            {
                Width = 5, Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(3, 3, 0, 0),
                Background = Theme.Brush(today ? "#4F6BED" : col == 0 ? (k == SkinKind.Classic ? "#EE5A5F" : "#F04452") : "#B0B8C1"),
            };
            var bar = new Border
            {
                Height = 3, Width = 14, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(3, 0, 0, 4),
                Background = Theme.Brush(i % 3 == 1 ? "#4285F4" : i % 4 == 2 ? "#F06292" : "#00FFFFFF"),
            };
            cell.Child = new Grid { Children = { dot, bar } };
            grid.Children.Add(cell);
        }
        g.Children.Add(grid);
        return g;
    }

    private void PageView(StackPanel p)
    {
        p.Children.Add(U.PageHead(Emo.Desktop, "화면", "바탕화면 달력의 모양과 보이는 것을 정해요"));
        p.Children.Add(GroupTitle("스킨"));
        p.Children.Add(Group(SkinPicker()));
        var mode = U.Combo(new List<(string, WidgetMode)> { ("큰 달력", WidgetMode.Big), ("작은 위젯", WidgetMode.Mini) }, S.Mode);
        mode.SelectionChanged += (_, _) =>
        {
            // 모양이 바뀌면 창을 새로 만들어야 해서 단축키와 같은 길로
            if (U.Selected<WidgetMode>(mode) != S.Mode) _host.ToggleMode();
        };
        var screens = WinForms.Screen.AllScreens.Select((s, i) => ($"모니터 {i + 1}{(s.Primary ? " (주)" : "")} · {s.Bounds.Width}×{s.Bounds.Height}", s.DeviceName)).ToList();
        var mon = U.Combo(screens, S.Monitor ?? (WinForms.Screen.PrimaryScreen?.DeviceName ?? ""));
        mon.SelectionChanged += (_, _) => { S.Monitor = U.Selected<string>(mon); Changed(); };
        var tt = U.Combo(new List<(string, TextTheme)> { ("자동 (바탕화면에 맞춤)", TextTheme.Auto), ("밝은 종이", TextTheme.Dark), ("어두운 종이", TextTheme.Light) }, S.TextTheme);
        tt.SelectionChanged += (_, _) => { S.TextTheme = U.Selected<TextTheme>(tt); Changed(); };
        // 투명도: 0%(불투명) ~ 80% — 저장은 종이 진하기(100 - 투명도)로
        var op = new Slider { Minimum = 0, Maximum = 80, Value = 100 - Math.Clamp(S.CardOpacity, 20, 100), TickFrequency = 5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        var opText = new TextBlock { Text = $"{(int)op.Value}%", Width = 40, TextAlignment = TextAlignment.Right, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush(Theme.AccentDeep) };
        op.ValueChanged += (_, _) => { S.CardOpacity = 100 - (int)op.Value; opText.Text = $"{(int)op.Value}%"; ChangedSoon(); };
        var opRow = new DockPanel();
        DockPanel.SetDock(opText, Dock.Right);
        opRow.Children.Add(opText);
        opRow.Children.Add(op);
        var fs = new Slider { Minimum = 0.8, Maximum = 1.6, Value = S.FontScale, TickFrequency = 0.05, IsSnapToTickEnabled = true };
        fs.ValueChanged += (_, _) => { S.FontScale = Math.Round(fs.Value, 2); ChangedSoon(); };
        var width = new Slider { Minimum = 0.5, Maximum = 1.0, Value = S.BigWidthRatio, TickFrequency = 0.05, IsSnapToTickEnabled = true };
        width.ValueChanged += (_, _) => { S.BigWidthRatio = Math.Round(width.Value, 2); ChangedSoon(); };
        p.Children.Add(GroupTitle("모양"));
        p.Children.Add(Group(
            U.Row("달력 모양", $"큰 달력은 바탕화면 대부분, 작은 위젯은 작은 달력과 목록 · {S.Hotkeys.ToggleMode}", mode, 170),
            U.Row("모니터", null, mon, 230),
            U.Row("색", "자동: 바탕화면이 밝으면 밝은 종이, 어두우면 어두운 종이", tt, 200),
            U.Row("투명도", "높을수록 바탕화면이 비쳐요 (글자는 그대로) · 0%면 글자가 가장 또렷해요 · 달력의 ⋯ 메뉴에서도 바로 바꿀 수 있어요", opRow, 250),
            U.Row("글자 크기", null, fs, 220),
            U.Row("큰 달력 너비", "오른쪽에 붙여서 줄어들어요", width, 220)));

        p.Children.Add(GroupTitle("보이기"));
        var lunarAll = Sw("음력 날마다 보이기", S.LunarEveryDay, v => S.LunarEveryDay = v, true, "끄면 초하루·보름에만 보여요");
        lunarAll.Margin = new Thickness(22, 2, 0, 6);
        lunarAll.IsEnabled = S.ShowLunar;
        p.Children.Add(Group(
            Sw("바탕화면 아이콘 피해서 놓기", S.AvoidIcons, v => S.AvoidIcons = v),
            Sw("월요일부터 시작", S.WeekStartsMonday, v => S.WeekStartsMonday = v),
            Sw("음력 보이기", S.ShowLunar, v => { S.ShowLunar = v; lunarAll.IsEnabled = v; }),
            lunarAll,
            Sw("주차 번호 보이기", S.ShowWeekNumbers, v => S.ShowWeekNumbers = v),
            Sw("근무일·남은 근무일 보이기", S.ShowWorkdayInfo, v => S.ShowWorkdayInfo = v),
            Sw("마감 D-day 띠 보이기", S.ShowDeadlineBar, v => S.ShowDeadlineBar = v),
            Sw("큰 달력 오른쪽에 '오늘' 칸 보이기", S.ShowTodoPanel, v => S.ShowTodoPanel = v, true, "오늘 할 일·다가오는 일정"),
            Sw("바탕화면 메모지 보이기", S.ShowNotes, v => S.ShowNotes = v)));

        p.Children.Add(GroupTitle("자리·근무"));
        var margins = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, get, set) in new (string, Func<double>, Action<double>)[]
                 {
                     ("위", () => S.BigMarginTop, v => S.BigMarginTop = v), ("오른쪽", () => S.BigMarginRight, v => S.BigMarginRight = v),
                     ("아래", () => S.BigMarginBottom, v => S.BigMarginBottom = v), ("왼쪽", () => S.BigMarginLeft, v => S.BigMarginLeft = v),
                 })
        {
            var tb = new TextBox { Text = get().ToString("0"), Width = 52, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(4, 6, 4, 6) };
            var setter = set;
            tb.LostFocus += (_, _) => { if (double.TryParse(tb.Text, out var v)) { setter(Math.Clamp(v, 0, 600)); Changed(); } };
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { if (double.TryParse(tb.Text, out var v)) { setter(Math.Clamp(v, 0, 600)); Changed(); } } };
            var l = U.T(label, 12.5, null, Theme.Brush(Theme.Sub));
            l.Margin = new Thickness(0, 0, 5, 0);
            margins.Children.Add(l);
            margins.Children.Add(tb);
            margins.Children.Add(new Border { Width = 10 });
        }
        var workdays = new WrapPanel();
        string[] names = { "일", "월", "화", "수", "목", "금", "토" };
        for (int i = 0; i < 7; i++)
        {
            var dow = (DayOfWeek)i;
            Button? b = null;
            void Look() { bool on = S.WorkDays.Contains(dow); b!.Background = Theme.Brush(on ? Theme.AccentSoft : Theme.Surface); b.BorderBrush = Theme.Brush(on ? Theme.Accent : Theme.LineStrong); b.Foreground = Theme.Brush(on ? Theme.AccentDeep : Theme.Sub); }
            b = U.GlyphBtn(names[i], () =>
            {
                if (S.WorkDays.Contains(dow)) S.WorkDays.Remove(dow); else S.WorkDays.Add(dow);
                Look();
                Changed();
            }, $"{names[i]}요일 근무", 34, 13);
            Look();
            workdays.Children.Add(b);
        }
        p.Children.Add(Group(
            U.Row("큰 달력 둘레 여백", "화면 단위", margins),
            U.Divider(),
            U.Row("근무 요일", "근무일 수 계산에 써요 (공휴일·대체공휴일은 자동으로 빠짐)", workdays)));
    }

    // ───────────── 구글 ─────────────
    private void PageGoogle(StackPanel p)
    {
        p.Children.Add(U.PageHead(Emo.Calendar, "구글 캘린더",
            "구글 캘린더와 양쪽으로 맞춰요. 여기서 넣고·고치고·지우면 구글에 바로 반영되고, 구글(휴대폰·웹)에서 바뀐 것은 30초 안에 여기에도 보여요. 형광펜·메모는 구글에 올리지 않고 깃털 동기화로만 오가요."));
        var cfg = _host.Google.Config;
        if (!cfg.IsConfigured)
        {
            p.Children.Add(Group(
                U.Section(Emo.Key, "구글 연결 키가 아직 없어요"),
                U.Sub("이 설치본에는 구글 연결 키(데스크톱 앱용 OAuth 클라이언트)가 들어 있지 않아요. 아래에 넣으면 바로 쓸 수 있어요."),
                KeyFields()));
        }
        foreach (var acc in _host.Google.Accounts.Where(a => !a.IsNaver).ToList())
            p.Children.Add(Group(AccountBox(acc, "google")));
        TargetGroup(p, AppHost.DestGoogle);
        BothGroup(p);

        var add = U.Btn(Emo.Plus, _host.Google.Accounts.Any(a => !a.IsNaver) ? "구글 계정 더 연결 (회사·개인 등)" : "구글 계정 연결하기", async () => await Connect(null), "PrimaryPill", null, 14);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.IsEnabled = cfg.IsConfigured;
        p.Children.Add(add);
        p.Children.Add(U.Hint("누르면 기본 브라우저가 열려요. 구글 로그인 뒤 '확인되지 않은 앱' 화면이 나오면 [고급] → [깃털x(으)로 이동(안전하지 않음)]을 눌러 주세요 (팀 안에서 쓰는 앱이라 구글 심사를 받지 않았어요)."));
        if (cfg.IsConfigured)
        {
            var keys = KeyFields();
            keys.Visibility = Visibility.Collapsed;
            var toggle = U.Btn(Emo.Key, "구글 연결 키 바꾸기 (고급)", () => keys.Visibility = keys.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible, "GhostPill", null, 15);
            toggle.HorizontalAlignment = HorizontalAlignment.Left;
            toggle.Margin = new Thickness(0, 16, 0, 6);
            p.Children.Add(toggle);
            p.Children.Add(keys);
        }
        StatusLines(p);
    }

    private void StatusLines(StackPanel p)
    {
        if (_host.Google.LastError != null) p.Children.Add(U.Sub("마지막 문제: " + _host.Google.LastError, 12));
        if (_host.Google.PendingCount > 0) p.Children.Add(U.Sub($"구글·네이버에 아직 못 올린 작업 {_host.Google.PendingCount}개 — 인터넷이 연결되면 올라가요", 12));
    }

    /// <summary>연결된 계정 하나: 이름·상태·새로 고침·끊기(또는 다시 연결)·이 PC에서 보일 달력</summary>
    private FrameworkElement AccountBox(GoogleAccountInfo a, string page)
    {
        bool naver = a.IsNaver;
        var name = FeatherCalendar.Core.Naver.NaverEvents.Display(a.Email);
        var svc = naver ? "네이버" : "구글";
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var buttons = U.H(
            U.Btn("새로 고침", async () => { await Guard(() => _host.Google.RefreshCalendarsAsync(a, CancellationToken.None)); Render(page); }, "GhostPill", "달력 목록 새로 고침"),
            U.Btn(a.NeedsReconnect ? "다시 연결" : "연결 끊기", async () =>
            {
                if (a.NeedsReconnect)
                {
                    if (naver)
                    {
                        _naverReconnect = FeatherCalendar.Core.Naver.NaverEvents.UserOf(a.Email);
                        Render("naver");
                        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() => _naverForm?.FocusFirst()));
                    }
                    else await Connect(a.Email);
                    return;
                }
                if (!Ask.Confirm(this, Emo.Link, $"{name} 연결을 끊을까요?",
                        naver ? "네이버 캘린더 일정은 네이버에 그대로 남아요. 이 PC에 보관한 애플리케이션 비밀번호는 지워요 (네이버 보안설정에서도 지울 수 있어요)."
                              : "구글 캘린더 일정은 구글에 그대로 남아요.", "끊기", true)) return;
                await _host.Google.DisconnectAsync(a.Email);
                _host.RefreshAll();
                Render(page);
            }, a.NeedsReconnect ? "PrimaryPill" : "Pill"));
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        var state = !a.NeedsReconnect ? "연결됨"
            : naver ? "연결이 끊겼어요 — 애플리케이션 비밀번호를 지웠거나 바뀌었을 때예요. [다시 연결]을 눌러 새 비밀번호를 넣어 주세요"
            : "연결이 만료됐어요 — [다시 연결]을 눌러 주세요";
        var who = U.V(U.T(name, 14.5, FontWeights.SemiBold), U.Sub(state, 12));
        if (a.NeedsReconnect && who.Children[1] is TextBlock wt) wt.Foreground = Theme.Brush(Theme.Warn);
        head.Children.Add(who);
        var box = new StackPanel();
        box.Children.Add(head);
        box.Children.Add(U.Sub($"이 PC에서 보일 {svc} 달력 (기기마다 따로 정해요)", 12));
        foreach (var cal in a.Calendars)
        {
            var c = cal;
            var label = U.H(U.Dot(Theme.Hex(c.Color), 10), U.T(" " + c.Name + (c.Primary ? " (기본)" : ""), 13.5));
            if (!c.CanWrite || c.IsHolidayCalendar)
                label.Children.Add(U.Sub(c.IsHolidayCalendar ? "  공휴일은 달력에 이미 나와요" : "  읽기 전용", 12, false));
            var sw = new CheckBox { Content = label, IsChecked = c.Visible };
            U.ApplyStyle(sw, "Switch");
            sw.Click += (_, _) => { c.Visible = sw.IsChecked == true; Changed(); _host.Google.Invalidate(); _host.EnsureGoogleRange(null); };
            box.Children.Add(sw);
        }
        return box;
    }

    /// <summary>새 일정 넣을 기본 달력 + 깃털에만 있던 일정을 그 달력으로 옮기기 (구글·네이버 공통)</summary>
    private void TargetGroup(StackPanel p, string dest)
    {
        bool naver = dest == AppHost.DestNaver;
        var svc = naver ? "네이버" : "구글";
        var targets = _host.TargetsOf(dest);
        if (targets.Count == 0) return;
        var defTarget = _host.DefaultTargetOf(dest);
        var pick = U.OptCombo(targets, targets.Any(o => (string?)o.Value == defTarget) ? defTarget : targets[0].Value, "PillCombo");
        pick.SelectionChanged += (_, _) =>
        {
            if (U.Val<string>(pick) is not string v) return;
            if (naver) S.LastNaverTarget = v; else S.LastEventTarget = v;
            Changed(false);
        };
        var last = _host.Google.LastFetchUtc is DateTime lf ? $"마지막 확인 {lf.ToLocalTime():HH:mm:ss}" : "아직 확인 전";
        var box = U.V(
            U.Section(Emo.Sync, $"{svc} 캘린더와 맞추기"),
            U.Sub($"일정을 넣을 때 '{svc}'를 고르면 {svc} 캘린더에 바로 들어가요. '내 할 일'을 고르면 깃털에만 남아요. · {last}", 12),
            U.Row($"{svc}에 넣을 달력", $"'{svc}'를 골랐을 때 처음 골라져 있는 달력", pick, 230));
        var local = _host.LocalOnlyEvents();
        int lunar = _host.Store.Live<EventItem>().Count(e => !GoogleRrule.Supported(e.Recurrence));
        if (local.Count > 0)
        {
            var moveRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var moveBtn = U.Btn(Emo.Calendar, $"{svc} 캘린더로 모두 옮기기", async () =>
            {
                var to = U.Val<string>(pick) ?? defTarget;
                var calName = (pick.SelectedItem as Opt)?.Label ?? $"{svc} 캘린더";
                if (!Ask.Confirm(this, Emo.Calendar, $"깃털에만 있는 일정 {local.Count}개를 {svc} 캘린더로 옮길까요?",
                        $"'{calName}' 달력에 넣고, 휴대폰 등 다른 곳의 {svc} 캘린더에도 보여요. 형광펜·메모·마감은 그대로 붙어 있고, 깃털 쪽 것은 휴지통으로 가요(되살릴 수 있어요).",
                        "옮기기")) return;
                IsEnabled = false;
                try
                {
                    var (moved, failed) = await _host.MoveLocalEventsToGoogleAsync(to);
                    _host.Toast($"일정 {moved}개를 {svc} 캘린더로 옮겼어요",
                        failed > 0 ? $"{failed}개는 옮기지 못해 깃털에 그대로 뒀어요" : $"이제 {svc} 캘린더와 함께 맞춰져요", null);
                }
                finally { IsEnabled = true; }
                Render(naver ? "naver" : "google");
            }, "PrimaryPill", $"깃털에만 있던 일정을 {svc} 캘린더로 옮겨요", 15);
            DockPanel.SetDock(moveBtn, Dock.Right);
            moveRow.Children.Add(moveBtn);
            moveRow.Children.Add(U.V(U.T($"깃털에만 있는 일정 {local.Count}개", 13.5, FontWeights.Medium),
                U.Sub("구글·네이버에 올리지 않고 내 기기끼리만 맞추던 일정이에요", 12)));
            box.Children.Add(moveRow);
        }
        if (lunar > 0) box.Children.Add(U.Hint($"음력 반복 일정 {lunar}개는 {svc} 캘린더에 넣을 수 없어 깃털에만 둬요"));
        p.Children.Add(Group(box));
    }

    /// <summary>구글과 네이버가 둘 다 연결됐을 때: '구글+네이버'가 어떻게 움직이는지</summary>
    private void BothGroup(StackPanel p)
    {
        if (!_host.HasGoogleCalendar || !_host.HasNaverCalendar) return;
        p.Children.Add(Group(
            U.Section(Emo.Link, "구글+네이버 함께 넣기"),
            U.Sub("일정을 넣을 때 '구글+네이버'를 고르면 두 캘린더에 함께 들어가고 서로 묶여요. 깃털에서 고치거나 지우면 양쪽이 같이 바뀌고, 달력에는 한 번만 보여요. 휴대폰 등에서 한쪽만 고치면 그쪽만 바뀌어요.", 12)));
    }

    // ───────────── 네이버 캘린더 ─────────────
    private string? _naverReconnect;
    private NaverConnectForm? _naverForm;

    private void PageNaver(StackPanel p)
    {
        p.Children.Add(U.PageHead(Emo.Spiral, "네이버 캘린더",
            "네이버 캘린더와 양쪽으로 맞춰요. 여기서 넣고·고치고·지우면 네이버에 바로 반영되고, 네이버(앱·웹)에서 바뀐 것은 30초마다 확인해 여기에도 보여요. 형광펜·메모는 네이버에 올리지 않고 깃털 동기화로만 오가요."));
        var accounts = _host.Google.Accounts.Where(a => a.IsNaver).ToList();
        foreach (var acc in accounts) p.Children.Add(Group(AccountBox(acc, "naver")));
        TargetGroup(p, AppHost.DestNaver);
        BothGroup(p);

        // 연결하기: 안내 보기 + 아이디·애플리케이션 비밀번호
        var guide = U.Btn(Emo.Point, "그림으로 따라 하기 (처음이라면 여기부터)", () => NaverGuideWindow.Open(_host, _naverReconnect), "PrimaryPill",
            "네이버에서 애플리케이션 비밀번호를 만드는 길을 장면마다 짚어 줘요", 16);
        guide.HorizontalAlignment = HorizontalAlignment.Left;
        guide.Margin = new Thickness(0, 10, 0, 14);
        var form = _naverForm = new NaverConnectForm(_host, this, _naverReconnect);
        form.Connected += (acc, cleared) =>
        {
            _naverReconnect = null;
            _host.Toast("네이버 캘린더를 연결했어요", $"{FeatherCalendar.Core.Naver.NaverEvents.Display(acc.Email)} · 달력 {acc.Calendars.Count}개"
                + (cleared ? "\n복사해 둔 비밀번호는 클립보드에서 지웠어요" : ""), null);
            Render("naver");
        };
        bool reconnect = _naverReconnect != null;
        p.Children.Add(Group(
            U.Section(Emo.LockKey, reconnect ? "새 애플리케이션 비밀번호로 다시 연결" : accounts.Count > 0 ? "네이버 계정 더 연결" : "네이버 캘린더 연결하기"),
            U.Sub("네이버 로그인 비밀번호 대신, 네이버 보안설정에서 만든 '애플리케이션 비밀번호'로 연결해요. 처음이라면 아래 안내를 먼저 봐 주세요 — 3분이면 돼요.", 12),
            guide, form.View));
        p.Children.Add(U.Hint("다른 PC에서도 쓰려면 그 PC의 깃털 캘린더에서 한 번 더 연결해 주세요 (비밀번호는 PC마다 따로 보관해요). 필요 없어진 비밀번호는 네이버 보안설정 › 2단계 인증 관리에서 지울 수 있어요."));
        StatusLines(p);
    }

    private FrameworkElement KeyFields()
    {
        var (idHost, id) = U.Input(S.GoogleClientIdOverride ?? "", "클라이언트 ID (….apps.googleusercontent.com)");
        var (secHost, sec) = U.Input(S.GoogleClientSecretOverride ?? "", "클라이언트 보안 비밀");
        var save = U.Btn("키 저장", () =>
        {
            S.GoogleClientIdOverride = string.IsNullOrWhiteSpace(id.Text) ? null : id.Text.Trim();
            S.GoogleClientSecretOverride = string.IsNullOrWhiteSpace(sec.Text) ? null : sec.Text.Trim();
            Changed(false);
            _host.ReloadGoogleConfig();
            Render("google");
        }, "Primary");
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 8, 0, 0);
        var v = U.V(idHost, new Border { Height = 6 }, secHost, save);
        v.Margin = new Thickness(0, 10, 0, 0);
        return v;
    }

    private async Task Connect(string? hint)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(6));
            _host.Toast("브라우저에서 구글 로그인을 해 주세요", "로그인하고 권한을 허용하면 자동으로 돌아와요", null);
            var acc = await _host.Google.ConnectAsync(AppHost.OpenUrl, hint, cts.Token);
            _host.Toast("구글 캘린더를 연결했어요", $"{acc.Email} · 이제 새 일정은 구글 캘린더에 바로 들어가요", null);
            _host.Google.Invalidate();
            _host.EnsureGoogleRange(null);
            ShowAndFocus();
        }
        catch (Exception ex)
        {
            Ask.Info(this, "구글 연결이 되지 않았어요", ex.Message, Emo.Warn);
        }
        Render("google");
    }

    private async Task Guard(Func<Task> f)
    {
        try { await f(); }
        catch (Exception ex) { Ask.Info(this, "문제가 생겼어요", ex.Message, Emo.Warn); }
    }

    // ───────────── 동기화 ─────────────
    private void PageSync(StackPanel p)
    {
        p.Children.Add(U.PageHead(Emo.Cloud, "기기 동기화",
            "회사 PC·집 PC·안드로이드 위젯끼리 내 일정·할 일·메모·형광펜·메모지를 똑같이 맞춰요. 이 PC에서 암호화한 뒤 올라가서 서버에서도 내용을 볼 수 없어요."));
        var sync = _host.Sync;
        var (emoji, status, color) = sync.State switch
        {
            SyncState.Off => (Emo.Cloud, "꺼져 있어요", Theme.Sub),
            SyncState.Syncing => (Emo.Sync, "맞추는 중이에요…", Theme.Accent),
            SyncState.Error => (Emo.Warn, "문제가 있어요 — " + sync.LastError, Theme.Warn),
            _ => (Emo.Check, sync.LastSyncLocal is DateTime t ? $"켜져 있어요 · 마지막 동기화 {t:M월 d일 HH:mm}" : "켜져 있어요", Theme.Ok),
        };
        var statusRow = new DockPanel();
        var img = Emo.Img(emoji, 30);
        img.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(img, Dock.Left);
        statusRow.Children.Add(img);
        statusRow.Children.Add(U.V(U.T(status, 14.5, FontWeights.SemiBold, Theme.Brush(color), true), U.Sub($"올릴 항목 {_host.Store.DirtyCount}개", 12)));
        p.Children.Add(Group(statusRow));
        if (sync.State == SyncState.Off)
        {
            var make = U.Btn("이 PC에서 새로 시작하기", () =>
            {
                var code = sync.CreateSpace();
                ShowCode(code);
                Render("sync");
            }, "Primary");
            make.HorizontalAlignment = HorizontalAlignment.Left;
            make.Margin = new Thickness(0, 10, 0, 0);
            p.Children.Add(GroupTitle("처음 쓰는 기기라면"));
            p.Children.Add(Group(U.Sub("새 동기화 코드를 만들어요. 다른 기기에서는 이 코드를 넣으면 돼요."), make));
            var (codeHost, codeBox) = U.Input("", "다른 기기에서 받은 코드 (예: K7Q2M-…)");
            codeHost.Margin = new Thickness(0, 10, 0, 0);
            var join = U.Btn("이 코드로 이어 쓰기", () =>
            {
                try
                {
                    sync.Join(codeBox.Text);
                    _host.Toast("동기화를 켰어요", "이 PC의 자료와 서버 자료를 합치는 중이에요", null);
                    Render("sync");
                }
                catch (Exception ex) { Ask.Info(this, "코드를 확인해 주세요", ex.Message, Emo.Warn); }
            }, "Primary");
            join.Margin = new Thickness(0, 10, 0, 0);
            join.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(GroupTitle("이미 다른 기기에서 쓰고 있다면"));
            p.Children.Add(Group(U.Sub("그 기기의 설정 › 기기 동기화에서 코드를 보고 여기에 넣어 주세요. 이 PC의 자료도 합쳐져요 (지워지지 않아요)."), codeHost, join));
        }
        else
        {
            var row = U.H(
                U.Btn(Emo.Sync, "지금 동기화", () => sync.Trigger(0), "Primary"),
                U.Btn(Emo.Key, "동기화 코드 보기", () => ShowCode(sync.CurrentCode() ?? "")),
                U.Btn("동기화 끄기", () =>
                {
                    if (Ask.Confirm(this, Emo.Cloud, "이 PC의 동기화를 끌까요?", "이 PC 자료는 그대로 남고, 다른 기기와 맞추지 않게 돼요.", "끄기", true))
                    { sync.Disable(); Render("sync"); }
                }, "Danger"));
            p.Children.Add(row);
            p.Children.Add(U.Hint("동기화 코드는 비밀번호처럼 다뤄 주세요. 코드를 아는 기기는 내용을 볼 수 있어요."));
        }
    }

    private void ShowCode(string code)
    {
        var tb = new TextBox
        {
            Text = code, FontSize = 22, FontFamily = new FontFamily("Consolas"), IsReadOnly = true, HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(10, 12, 10, 12), Background = Theme.Brush(Theme.Hover),
        };
        Ask.Show(this, Emo.Key, "이 코드를 다른 기기에 넣어 주세요", "안드로이드 위젯에서도 같은 코드를 넣으면 이어져요. 남에게 알려 주지 마세요.", tb,
            ("복사", () => { Clipboard.SetText(code); _host.Toast("복사했어요", "다른 기기의 '이 코드로 이어 쓰기'에 붙여 넣어 주세요", null); }, "Primary"));
    }

    // ───────────── 보기 범위·분류 ─────────────
    private void PageScope(StackPanel p)
    {
        p.Children.Add(U.PageHead(Emo.Eye, "보기 범위·분류",
            "자료는 모든 기기에 똑같이 동기화되고, 보이는 범위만 기기마다 따로 정해요. 예: 회사 PC는 '업무'만, 집 PC는 전부."));
        var cats = _host.Store.Live<CategoryItem>().OrderBy(c => c.Order).ToList();
        var list = new StackPanel();
        foreach (var c in cats)
        {
            var cc = c;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var edit = U.H(
                U.Btn("이름", () => RenameCategory(cc), "GhostPill"),
                U.Btn("색", () => CycleColor(cc), "GhostPill", "누를 때마다 다음 색"),
                U.Btn("지우기", () => DeleteCategory(cc), "GhostPill"));
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
            var cb = new CheckBox { IsChecked = S.IsCategoryVisible(c.Id), VerticalAlignment = VerticalAlignment.Center, ToolTip = "이 PC에서 보이기" };
            cb.Click += (_, _) =>
            {
                if (cb.IsChecked == true) S.HiddenCategoryIds.Remove(cc.Id);
                else if (!S.HiddenCategoryIds.Contains(cc.Id)) S.HiddenCategoryIds.Add(cc.Id);
                Changed();
            };
            cb.Content = U.H(U.Dot(Theme.Hex(c.Color), 11), U.T("  " + c.Name, 14, FontWeights.Medium));
            row.Children.Add(cb);
            list.Children.Add(row);
        }
        var addCat = U.Btn("＋ 분류 추가", AddCategory, "SoftPill");
        addCat.HorizontalAlignment = HorizontalAlignment.Left;
        addCat.Margin = new Thickness(0, 10, 0, 0);
        list.Children.Add(addCat);
        p.Children.Add(GroupTitle("분류 (체크한 것만 이 PC에서 보여요)"));
        p.Children.Add(Group(list));
        var def = U.OptCombo(cats.Select(c => new Opt { Label = c.Name, Value = c.Id, Dot = Theme.Brush(c.Color) }), S.DefaultCategoryId);
        def.SelectionChanged += (_, _) => { S.DefaultCategoryId = U.Val<string>(def) ?? CategoryItem.Personal; Changed(false); };
        p.Children.Add(Group(
            Sw("분류 없는 항목 보이기", S.ShowUncategorized, v => S.ShowUncategorized = v),
            U.Divider(),
            U.Row("새 항목 기본 분류", "이 PC에서 새로 만드는 일정·할 일·메모지", def, 170)));
        p.Children.Add(U.Hint("구글 달력별로 보일지는 '구글 캘린더'에서 정해요."));
    }

    private void AddCategory()
    {
        var name = Ask.Text(this, Emo.Label, "새 분류 이름", "", "예: 회의, 공부, 운동");
        if (string.IsNullOrWhiteSpace(name)) return;
        var n = _host.Store.Live<CategoryItem>().Count;
        _host.Store.Save(new CategoryItem { Name = name.Trim(), Color = Palette.CategoryColors[n % Palette.CategoryColors.Length], Order = n + 1 });
        Render("scope");
    }

    private void RenameCategory(CategoryItem c)
    {
        var name = Ask.Text(this, Emo.Label, "분류 이름 바꾸기", c.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        var copy = (CategoryItem)c.Clone();
        copy.Name = name.Trim();
        _host.Store.Save(copy);
        Render("scope");
    }

    private void CycleColor(CategoryItem c)
    {
        var colors = Palette.CategoryColors;
        int i = Array.IndexOf(colors, c.Color);
        var copy = (CategoryItem)c.Clone();
        copy.Color = colors[(i + 1) % colors.Length];
        _host.Store.Save(copy);
        Render("scope");
    }

    private void DeleteCategory(CategoryItem c)
    {
        var others = _host.Store.Live<CategoryItem>().Where(x => x.Id != c.Id).OrderBy(x => x.Order).ToList();
        if (others.Count == 0) { Ask.Info(this, "분류는 하나 이상 있어야 해요", "새 일정·할 일을 넣을 곳이 필요해요. 다른 분류를 먼저 만든 뒤 지워 주세요.", Emo.Label); return; }
        if (!Ask.Confirm(this, Emo.Trash, $"'{c.Name}' 분류를 지울까요?", "이 분류의 일정·할 일·메모는 지워지지 않고 그대로 보여요.", "지우기", true)) return;
        _host.Store.Delete(c.Id);
        // 기본 분류였으면 남은 분류로 바꿈 (지운 분류로 새 항목이 들어가지 않게)
        bool changed = false;
        if (S.DefaultCategoryId == c.Id) { S.DefaultCategoryId = others[0].Id; changed = true; }
        if (S.HiddenCategoryIds.Remove(c.Id)) changed = true;
        if (S.LastEventTarget == "cat:" + c.Id) { S.LastEventTarget = null; changed = true; }
        if (S.QuickAddTarget == "cat:" + c.Id) { S.QuickAddTarget = null; changed = true; }
        if (changed) Changed(false);
        Render("scope");
    }

    // ───────────── 알림 ─────────────
    private void PageAlarm(StackPanel p)
    {
        p.Children.Add(U.PageHead(Emo.Bell, "알림·마감", "일정 알림과 마감 단계 알림을 정해요"));
        var rem = U.Combo(new List<(string, int)> { ("알림 없음", -1), ("정각", 0), ("5분 전", 5), ("10분 전", 10), ("15분 전", 15), ("30분 전", 30), ("1시간 전", 60) }, S.DefaultEventReminder);
        rem.SelectionChanged += (_, _) => { S.DefaultEventReminder = U.Selected<int>(rem); Changed(false); };
        p.Children.Add(Group(
            U.Row("새 일정 기본 알림", null, rem, 150),
            U.Divider(),
            Sw("구글 일정도 알림 받기", S.GoogleReminders, v => S.GoogleReminders = v, false, "구글에 정한 알림 시각대로"),
            Sw("알림 소리", S.ReminderSound, v => S.ReminderSound = v, false),
            Sw("아침 요약", S.TodoMorningSummary, v => S.TodoMorningSummary = v, false, "그날 처음 켤 때(7시 이후): 오늘 일정·할 일·밀린 일·이번 주 마감")));
        var steps = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var d in new[] { 30, 14, 7, 5, 3, 2, 1, 0 })
        {
            var dd = d;
            Button? b = null;
            void Look() { bool on = S.DeadlineSteps.Contains(dd); b!.Background = Theme.Brush(on ? Theme.AccentSoft : Theme.Surface); b.BorderBrush = Theme.Brush(on ? Theme.Accent : Theme.LineStrong); b.Foreground = Theme.Brush(on ? Theme.AccentDeep : Theme.Sub); }
            b = U.Btn(d == 0 ? "당일" : $"D-{d}", () =>
            {
                if (S.DeadlineSteps.Contains(dd)) S.DeadlineSteps.Remove(dd); else S.DeadlineSteps.Add(dd);
                Look();
                Changed(false);
            }, "Pill");
            b.Padding = new Thickness(12, 5, 12, 5);
            b.Margin = new Thickness(0, 0, 6, 6);
            Look();
            steps.Children.Add(b);
        }
        var hour = U.Combo(Enumerable.Range(6, 15).Select(h => ($"{h}시", h)), S.DeadlineHour);
        hour.SelectionChanged += (_, _) => { S.DeadlineHour = U.Selected<int>(hour); Changed(false); };
        p.Children.Add(GroupTitle("마감 단계 알림"));
        p.Children.Add(Group(
            U.Sub("마감 일정·할 일에 고른 날마다 알려 줘요"), steps,
            U.Divider(),
            U.Row("알림 시각", null, hour, 110)));
    }

    // ───────────── 가림 모드·단축키 ─────────────
    private void PagePrivacy(StackPanel p)
    {
        p.Children.Add(U.PageHead(Emo.Monkey, "가림 모드·단축키", "회의실 화면 공유·발표 때 바탕화면 달력과 메모지 내용을 가려요. 알림도 내용을 숨겨요."));
        p.Children.Add(Group(
            Sw("지금 가림 모드 켜기", S.PrivacyOn, v => _host.SetPrivacy(v), false),
            Sw("발표·전체 화면일 때 자동으로 가리기", S.AutoPrivacyOnPresentation, v => S.AutoPrivacyOnPresentation = v, false, "파워포인트 슬라이드 쇼, 동영상 전체 화면 등")));
        p.Children.Add(GroupTitle("단축키 (어디서든)"));
        var keys = new StackPanel();
        keys.Children.Add(U.Sub("칸을 누르고 원하는 키 조합을 누르면 바뀌어요 (Ctrl·Alt·Shift·Win 중 하나 이상 포함)"));
        var hk = S.Hotkeys;
        foreach (var (emoji, label, get, set) in new (string, string, Func<string>, Action<string>)[]
                 {
                     (Emo.Feather, "빠른 입력", () => hk.QuickAdd, v => hk.QuickAdd = v), (Emo.Search, "검색", () => hk.Search, v => hk.Search = v),
                     (Emo.Monkey, "가림 모드", () => hk.Privacy, v => hk.Privacy = v), (Emo.Desktop, "큰 달력/작은 위젯", () => hk.ToggleMode, v => hk.ToggleMode = v),
                     (Emo.Memo, "새 메모지", () => hk.NewNote, v => hk.NewNote = v), (Emo.Spiral, "오늘로", () => hk.Today, v => hk.Today = v),
                 })
        {
            var box = new TextBox { Text = get(), IsReadOnly = true, Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Center, FontWeight = FontWeights.SemiBold };
            var setter = set;
            box.PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                var text = HotkeyManager.Format(Keyboard.Modifiers, key);
                if (text == null) return;
                box.Text = text;
                setter(text);
                Changed(false);
                var failed = _host.ApplyHotkeys();
                if (failed.Count > 0) _host.Toast("단축키를 등록하지 못했어요", string.Join(", ", failed) + " — 다른 프로그램이 쓰고 있어요", null);
            };
            var name = Emo.With(emoji, label, 17, 13.5, FontWeights.Medium);
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            box.Width = 170;
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            row.Children.Add(name);
            keys.Children.Add(row);
        }
        var reset = U.Btn("기본값으로", () =>
        {
            S.Hotkeys = new Hotkeys();
            Changed(false);
            _host.ApplyHotkeys();
            Render("privacy");
        }, "GhostPill");
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 8, 0, 0);
        keys.Children.Add(reset);
        p.Children.Add(Group(keys));
    }

    // ───────────── AI ─────────────
    private void PageAi(StackPanel p)
    {
        p.Children.Add(U.PageHead(Emo.Sparkles, "AI 문장 입력 (선택)",
            "빠른 입력은 키 없이도 '내일 오후 3시 회의' 같은 문장을 알아들어요. 메일처럼 긴 글을 붙여 넣어 일정으로 바꾸고 싶으면 Google Gemini 키를 넣어 주세요. 그러면 빠른 입력에서 Ctrl+Enter로 AI가 읽어요."));
        var has = S.GeminiKeyProtected != null;
        var (h, box) = U.Input("", has ? "키가 저장돼 있어요 (바꾸려면 새 키 입력)" : "Gemini API 키 (AIza…)");
        var row = U.H(
            U.Btn("저장", () =>
            {
                if (string.IsNullOrWhiteSpace(box.Text)) return;
                S.GeminiKeyProtected = _host.Protector.Protect(box.Text.Trim());
                Changed(false);
                Render("ai");
            }, "Primary"),
            U.Btn("시험해 보기", async () =>
            {
                var key = S.GeminiKeyProtected is string pk ? _host.Protector.Unprotect(pk) : null;
                if (key == null) return;
                try
                {
                    var r = await AiParser.ParseAsync(_host.Http, key, "다음 주 수요일 오후 2시에 고결 투자 검토 회의", DateOnly.FromDateTime(DateTime.Today), CancellationToken.None);
                    Ask.Info(this, r == null ? "응답을 읽지 못했어요" : "잘 돼요!", r == null ? null : $"{r.Title} · {r.Describe()}", r == null ? Emo.Warn : Emo.Sparkles);
                }
                catch (Exception ex) { Ask.Info(this, "AI 시험이 실패했어요", ex.Message, Emo.Warn); }
            }),
            U.Btn("키 지우기", () => { S.GeminiKeyProtected = null; Changed(false); Render("ai"); }, "Danger"));
        row.Margin = new Thickness(0, 10, 0, 0);
        p.Children.Add(Group(h, row));
        p.Children.Add(U.Hint("키는 이 PC에서만 윈도 계정으로 암호화해 보관하고, 다른 기기로 동기화하지 않아요. AI를 쓸 때만 입력한 글이 구글 Gemini로 전송돼요."));
    }

    // ───────────── 자료 ─────────────
    private void PageData(StackPanel p)
    {
        p.Children.Add(U.PageHead(Emo.Dividers, "자료·정보", null));
        p.Children.Add(Group(Sw("윈도를 켜면 깃털 캘린더 자동 시작", S.StartWithWindows, v => { S.StartWithWindows = v; _host.ApplyStartup(); }, false)));
        var row = new WrapPanel();
        row.Children.Add(U.Btn(Emo.Clock, "변경 이력·휴지통", () => _host.OpenHistory(0)));
        row.Children.Add(U.Btn(Emo.Floppy, "지금 백업", () =>
        {
            var path = _host.Store.BackupNow();
            _host.Toast(path != null ? "백업했어요" : "백업할 자료가 아직 없어요", path ?? "", path != null ? () => AppHost.OpenUrl(_host.Store.BackupDir) : null);
        }));
        row.Children.Add(U.Btn(Emo.Dividers, "자료 폴더 열기", () => AppHost.OpenUrl(_host.DataDir)));
        row.Children.Add(U.Btn(Emo.Bulb, "쓰는 법·단축키", _host.ShowTips));
        foreach (var c in row.Children.OfType<Button>()) c.Margin = new Thickness(0, 0, 8, 8);
        p.Children.Add(Group(row, U.Hint("자료는 하루 한 번 자동 백업(14개 보관)되고, 저장할 때마다 이전 파일(.bak)을 남겨요. 지운 항목은 30일 동안 휴지통에 있어요.")));
        var about = new DockPanel();
        var mascot = Emo.Img(Emo.MascotHappy, 64);
        mascot.Margin = new Thickness(0, 0, 14, 0);
        DockPanel.SetDock(mascot, Dock.Left);
        about.Children.Add(mascot);
        about.Children.Add(U.V(
            new TextBlock { Text = $"깃털 캘린더 {AppHost.Version}", FontFamily = Theme.Title, FontWeight = FontWeights.ExtraBold, FontSize = 17, Foreground = Theme.Brush(Theme.Ink) },
            U.Sub($"자료 폴더: {_host.DataDir}\n이 PC: {S.DeviceName} ({S.DeviceId}) · 저장된 항목 {_host.Store.Count}개", 12),
            U.Sub("글꼴: 나눔고딕·Paperlogy (SIL OFL 1.1) · 그림: 토스페이스", 12)));
        p.Children.Add(Group(about));
    }
}
