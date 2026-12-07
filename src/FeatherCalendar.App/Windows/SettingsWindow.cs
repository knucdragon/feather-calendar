using FeatherCalendar.App.Native;
using FeatherCalendar.App.Services;
using FeatherCalendar.App.Ui;
using WinForms = System.Windows.Forms;

namespace FeatherCalendar.App.Windows;

/// <summary>설정 — 화면 · 구글 캘린더 · 동기화 · 보기 범위·분류 · 알림 · 가림 모드·단축키 · AI · 자료</summary>
internal sealed class SettingsWindow : FeatherWindow
{
    private static SettingsWindow? _open;
    private readonly AppHost _host;
    private readonly ListBox _nav;
    private readonly ScrollViewer _page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private static readonly (string Key, string Label)[] Pages =
    {
        ("view", "🖥  화면"), ("google", "📅  구글 캘린더"), ("sync", "☁  기기 동기화"), ("scope", "👁  보기 범위·분류"),
        ("alarm", "🔔  알림·마감"), ("privacy", "🔒  가림 모드·단축키"), ("ai", "✨  AI 문장 입력"), ("data", "🗂  자료·정보"),
    };

    private DeviceSettings S => _host.Settings;

    public static void Open(AppHost host, string? page)
    {
        _open ??= new SettingsWindow(host);
        _open.Go(page ?? "view");
        _open.ShowAndFocus();
    }

    private SettingsWindow(AppHost host) : base("설정 — 깃털 캘린더", 860, 680)
    {
        _host = host;
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _nav = new ListBox { BorderThickness = new Thickness(0), Background = Theme.Brush(Theme.Surface), Padding = new Thickness(8, 12, 8, 12), FontSize = 14 };
        foreach (var (key, label) in Pages) _nav.Items.Add(new ListBoxItem { Content = label, Tag = key, Padding = new Thickness(10, 8, 10, 8) });
        _nav.SelectionChanged += (_, _) => { if (_nav.SelectedItem is ListBoxItem it && it.Tag is string k) Render(k); };
        root.Children.Add(_nav);
        _page.Padding = new Thickness(22, 16, 22, 16);
        Grid.SetColumn(_page, 1);
        root.Children.Add(_page);
        Content = root;
        Closed += (_, _) => _open = null;
        host.Sync.StateChanged += OnSyncChanged;
        Closed += (_, _) => host.Sync.StateChanged -= OnSyncChanged;
    }

    private string _current = "view";

    private void OnSyncChanged() { if (_current == "sync") Render("sync"); }

    public void Go(string key)
    {
        var item = _nav.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == key) ?? (ListBoxItem)_nav.Items[0];
        if (_nav.SelectedItem == item) Render(key);
        else _nav.SelectedItem = item;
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

    private CheckBox Check(string text, bool value, Action<bool> set, bool replace = true)
    {
        var c = new CheckBox { Content = text, IsChecked = value };
        c.Click += (_, _) => { set(c.IsChecked == true); Changed(replace); };
        return c;
    }

    private void Render(string key)
    {
        _current = key;
        var p = new StackPanel { MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left };
        switch (key)
        {
            case "view": PageView(p); break;
            case "google": PageGoogle(p); break;
            case "sync": PageSync(p); break;
            case "scope": PageScope(p); break;
            case "alarm": PageAlarm(p); break;
            case "privacy": PagePrivacy(p); break;
            case "ai": PageAi(p); break;
            case "data": PageData(p); break;
        }
        _page.Content = p;
    }

    // ───────────── 화면 ─────────────
    private void PageView(StackPanel p)
    {
        p.Children.Add(U.Head("화면", 20));
        var mode = U.Combo(new List<(string, WidgetMode)> { ("큰 달력 (바탕화면 대부분)", WidgetMode.Big), ("작은 위젯 (작은 달력 + 일정 목록)", WidgetMode.Mini) }, S.Mode);
        mode.SelectionChanged += (_, _) =>
        {
            // 모양이 바뀌면 창을 새로 만들어야 해서 단축키와 같은 길로
            if (U.Selected<WidgetMode>(mode) != S.Mode) _host.ToggleMode();
        };
        p.Children.Add(U.Field("모양", mode, $"단축키 {S.Hotkeys.ToggleMode} 로 바로 바꿀 수 있어요"));

        var screens = WinForms.Screen.AllScreens.Select((s, i) => ($"모니터 {i + 1}{(s.Primary ? " (주 모니터)" : "")} — {s.Bounds.Width}×{s.Bounds.Height}", s.DeviceName)).ToList();
        var mon = U.Combo(screens, S.Monitor ?? (WinForms.Screen.PrimaryScreen?.DeviceName ?? ""));
        mon.SelectionChanged += (_, _) => { S.Monitor = U.Selected<string>(mon); Changed(); };
        p.Children.Add(U.Field("모니터", mon));

        var op = new Slider { Minimum = 0, Maximum = 85, Value = S.CellOpacity, Width = 260, TickFrequency = 5, IsSnapToTickEnabled = true };
        op.ValueChanged += (_, _) => { S.CellOpacity = (int)op.Value; ChangedSoon(); };
        p.Children.Add(U.Field("칸 진하기", op, "낮을수록 바탕화면이 많이 비쳐요"));
        var fs = new Slider { Minimum = 0.8, Maximum = 1.6, Value = S.FontScale, Width = 260, TickFrequency = 0.05, IsSnapToTickEnabled = true };
        fs.ValueChanged += (_, _) => { S.FontScale = Math.Round(fs.Value, 2); ChangedSoon(); };
        p.Children.Add(U.Field("글자 크기", fs));
        var tt = U.Combo(new List<(string, TextTheme)> { ("자동 (바탕화면 밝기에 맞춤)", TextTheme.Auto), ("어두운 글자", TextTheme.Dark), ("밝은 글자", TextTheme.Light) }, S.TextTheme);
        tt.SelectionChanged += (_, _) => { S.TextTheme = U.Selected<TextTheme>(tt); Changed(); };
        p.Children.Add(U.Field("글자색", tt, "자동: 바탕화면 그림이 밝으면 어두운 글자, 어두우면 밝은 글자(그림자 포함)"));
        var width = new Slider { Minimum = 0.5, Maximum = 1.0, Value = S.BigWidthRatio, Width = 260, TickFrequency = 0.05, IsSnapToTickEnabled = true };
        width.ValueChanged += (_, _) => { S.BigWidthRatio = Math.Round(width.Value, 2); ChangedSoon(); };
        p.Children.Add(U.Field("큰 달력 너비", width, "오른쪽에 붙여서 줄어들어요"));

        p.Children.Add(U.Divider());
        p.Children.Add(Check("바탕화면 아이콘 피해서 놓기", S.AvoidIcons, v => S.AvoidIcons = v));
        p.Children.Add(Check("월요일부터 시작", S.WeekStartsMonday, v => S.WeekStartsMonday = v));
        p.Children.Add(Check("음력 날짜 보이기", S.ShowLunar, v => S.ShowLunar = v));
        p.Children.Add(Check("주차 번호 보이기", S.ShowWeekNumbers, v => S.ShowWeekNumbers = v));
        p.Children.Add(Check("근무일·남은 근무일 보이기", S.ShowWorkdayInfo, v => S.ShowWorkdayInfo = v));
        p.Children.Add(Check("마감 D-day 띠 보이기", S.ShowDeadlineBar, v => S.ShowDeadlineBar = v));
        p.Children.Add(Check("큰 달력 오른쪽에 '오늘 할 일' 칸 보이기", S.ShowTodoPanel, v => S.ShowTodoPanel = v));
        p.Children.Add(Check("바탕화면 메모지 보이기", S.ShowNotes, v => S.ShowNotes = v));

        p.Children.Add(U.Divider());
        var margins = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, get, set) in new (string, Func<double>, Action<double>)[]
                 {
                     ("위", () => S.BigMarginTop, v => S.BigMarginTop = v), ("오른쪽", () => S.BigMarginRight, v => S.BigMarginRight = v),
                     ("아래", () => S.BigMarginBottom, v => S.BigMarginBottom = v), ("왼쪽", () => S.BigMarginLeft, v => S.BigMarginLeft = v),
                 })
        {
            var tb = new TextBox { Text = get().ToString("0"), Width = 50 };
            var setter = set;
            tb.LostFocus += (_, _) => { if (double.TryParse(tb.Text, out var v)) { setter(Math.Clamp(v, 0, 600)); Changed(); } };
            margins.Children.Add(U.T(label + " ", 12, null, Theme.Brush(Theme.Sub)));
            margins.Children.Add(tb);
            margins.Children.Add(new Border { Width = 10 });
        }
        p.Children.Add(U.Field("여백", margins, "큰 달력 둘레 여백 (화면 단위)"));
        var workdays = new StackPanel { Orientation = Orientation.Horizontal };
        string[] names = { "일", "월", "화", "수", "목", "금", "토" };
        for (int i = 0; i < 7; i++)
        {
            var dow = (DayOfWeek)i;
            var cb = new CheckBox { Content = names[i], IsChecked = S.WorkDays.Contains(dow), Margin = new Thickness(0, 0, 10, 0) };
            cb.Click += (_, _) => { if (cb.IsChecked == true) { if (!S.WorkDays.Contains(dow)) S.WorkDays.Add(dow); } else S.WorkDays.Remove(dow); Changed(); };
            workdays.Children.Add(cb);
        }
        p.Children.Add(U.Field("근무 요일", workdays, "근무일 수 계산에 써요 (공휴일·대체공휴일은 자동으로 빠짐)"));
    }

    // ───────────── 구글 ─────────────
    private void PageGoogle(StackPanel p)
    {
        p.Children.Add(U.Head("구글 캘린더 연결", 20));
        p.Children.Add(U.Sub("구글 캘린더 일정을 보고, 깃털 캘린더에서 만들고·고치고·지우면 구글에도 그대로 반영돼요. 형광펜·메모는 구글에 올리지 않고 깃털 동기화로만 오가요."));
        var cfg = _host.Google.Config;
        if (!cfg.IsConfigured)
        {
            p.Children.Add(U.Card(U.V(
                U.T("구글 연결 키가 아직 없어요", 14, FontWeights.SemiBold),
                U.Sub("이 설치본에는 구글 연결 키(데스크톱 앱용 OAuth 클라이언트)가 들어 있지 않아요. 아래에 넣으면 바로 쓸 수 있어요."),
                KeyFields())));
        }
        foreach (var acc in _host.Google.Accounts.ToList())
        {
            var box = new StackPanel();
            var head = new DockPanel();
            var a = acc;
            var buttons = U.H(
                U.Btn("달력 목록 새로 고침", async () => { await Guard(() => _host.Google.RefreshCalendarsAsync(a, CancellationToken.None)); Render("google"); }, "Ghost"),
                U.Btn(a.NeedsReconnect ? "다시 연결" : "연결 끊기", async () =>
                {
                    if (a.NeedsReconnect) { await Connect(a.Email); return; }
                    if (MessageBox.Show(this, $"{a.Email} 연결을 끊을까요?\n(구글 캘린더 일정은 그대로 남아요)", "깃털 캘린더", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                    await _host.Google.DisconnectAsync(a.Email);
                    _host.RefreshAll();
                    Render("google");
                }, a.NeedsReconnect ? "Primary" : "Danger"));
            DockPanel.SetDock(buttons, Dock.Right);
            head.Children.Add(buttons);
            head.Children.Add(U.V(U.T(a.Email, 15, FontWeights.SemiBold), U.Sub(a.NeedsReconnect ? "⚠ 연결이 만료됐어요 — [다시 연결]을 눌러 주세요" : "연결됨", 12)));
            box.Children.Add(head);
            box.Children.Add(U.Sub("이 PC에서 보일 달력 (기기별 보기 범위)", 12));
            foreach (var cal in a.Calendars)
            {
                var c = cal;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                row.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = Theme.Brush(c.Color), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                var cb = new CheckBox
                {
                    Content = c.Name + (c.Primary ? " (기본)" : "") + (c.IsHolidayCalendar ? " — 공휴일은 달력에 이미 나와요" : "") + (c.CanWrite ? "" : " · 읽기 전용"),
                    IsChecked = c.Visible,
                };
                cb.Click += (_, _) => { c.Visible = cb.IsChecked == true; Changed(); _host.Google.Invalidate(); _host.EnsureGoogleRange(null); };
                row.Children.Add(cb);
                box.Children.Add(row);
            }
            p.Children.Add(U.Card(box));
        }
        var add = U.Btn(_host.Google.HasAccounts ? "＋ 구글 계정 더 연결 (회사·개인 등)" : "구글 계정 연결하기", async () => await Connect(null), "Primary");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.IsEnabled = cfg.IsConfigured;
        p.Children.Add(add);
        p.Children.Add(U.Hint("누르면 기본 브라우저가 열려요. 구글 로그인 후 '확인되지 않은 앱' 화면이 나오면 [고급] → [깃털 캘린더(으)로 이동]을 눌러 주세요 (가족용 앱이라 구글 심사를 받지 않았어요)."));
        if (cfg.IsConfigured)
        {
            p.Children.Add(U.Divider());
            var exp = new Expander { Header = "구글 연결 키 바꾸기 (고급)", Content = KeyFields(), Margin = new Thickness(0, 4, 0, 0) };
            p.Children.Add(exp);
        }
        if (_host.Google.LastError != null) p.Children.Add(U.Sub("마지막 문제: " + _host.Google.LastError, 12));
        if (_host.Google.PendingCount > 0) p.Children.Add(U.Sub($"⏳ 구글에 아직 못 올린 작업 {_host.Google.PendingCount}개 (인터넷이 연결되면 올라가요)", 12));
    }

    private UIElement KeyFields()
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
        save.Margin = new Thickness(0, 6, 0, 0);
        return U.V(idHost, new Border { Height = 6 }, secHost, save);
    }

    private async Task Connect(string? hint)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(6));
            _host.Toast("브라우저에서 구글 로그인을 해 주세요", "로그인하고 권한을 허용하면 자동으로 돌아와요", null);
            var acc = await _host.Google.ConnectAsync(AppHost.OpenUrl, hint, cts.Token);
            _host.Toast("구글 캘린더를 연결했어요", $"{acc.Email} · 달력 {acc.Calendars.Count}개", null);
            _host.Google.Invalidate();
            _host.EnsureGoogleRange(null);
            ShowAndFocus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "구글 연결");
        }
        Render("google");
    }

    private async Task Guard(Func<Task> f)
    {
        try { await f(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "깃털 캘린더"); }
    }

    // ───────────── 동기화 ─────────────
    private void PageSync(StackPanel p)
    {
        p.Children.Add(U.Head("기기 동기화 (깃털 자체 동기화)", 20));
        p.Children.Add(U.Sub("회사 PC·집 PC·안드로이드 위젯끼리 내 일정·할 일·메모·형광펜·메모지를 똑같이 맞춰요. 내용은 이 PC에서 암호화한 뒤 올라가서 서버에서도 볼 수 없어요. 같은 '동기화 코드'를 넣은 기기끼리만 이어져요."));
        var sync = _host.Sync;
        string status = sync.State switch
        {
            SyncState.Off => "꺼짐",
            SyncState.Syncing => "동기화하는 중…",
            SyncState.Error => "문제 있음 — " + sync.LastError,
            _ => sync.LastSyncLocal is DateTime t ? $"켜짐 · 마지막 동기화 {t:M월 d일 HH:mm:ss}" : "켜짐",
        };
        p.Children.Add(U.Card(U.V(U.T("상태: " + status, 14, FontWeights.SemiBold), U.Sub($"올릴 항목 {_host.Store.DirtyCount}개", 12))));
        if (sync.State == SyncState.Off)
        {
            var make = U.Btn("이 PC에서 새로 시작하기 (코드 만들기)", () =>
            {
                var code = sync.CreateSpace();
                ShowCode(code);
                Render("sync");
            }, "Primary");
            p.Children.Add(U.Card(U.V(U.T("처음 쓰는 기기라면", 14, FontWeights.SemiBold), U.Sub("새 동기화 코드를 만들어요. 다른 기기에서는 이 코드를 넣으면 돼요."), make)));
            var (codeHost, codeBox) = U.Input("", "다른 기기에서 받은 코드 (예: K7Q2M-…)");
            var join = U.Btn("이 코드로 이어 쓰기", () =>
            {
                try
                {
                    sync.Join(codeBox.Text);
                    _host.Toast("동기화를 켰어요", "이 PC의 자료와 서버 자료를 합치는 중이에요", null);
                    Render("sync");
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "동기화"); }
            }, "Primary");
            join.Margin = new Thickness(0, 8, 0, 0);
            join.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(U.Card(U.V(U.T("이미 다른 기기에서 쓰고 있다면", 14, FontWeights.SemiBold), U.Sub("그 기기의 설정 → 기기 동기화에서 코드를 보고 여기에 넣어 주세요. 이 PC의 자료도 합쳐져요 (지워지지 않아요)."), codeHost, join)));
        }
        else
        {
            p.Children.Add(U.H(
                U.Btn("지금 동기화", () => sync.Trigger(0), "Primary"),
                U.Btn("동기화 코드 보기", () => ShowCode(sync.CurrentCode() ?? "")),
                U.Btn("동기화 끄기", () =>
                {
                    if (MessageBox.Show(this, "이 PC의 동기화를 끌까요?\n(이 PC 자료는 그대로 남고, 다른 기기와 맞추지 않게 돼요)", "동기화", MessageBoxButton.OKCancel) == MessageBoxResult.OK)
                    { sync.Disable(); Render("sync"); }
                }, "Danger")));
            p.Children.Add(U.Hint("동기화 코드는 비밀번호처럼 다뤄 주세요. 코드를 아는 기기는 내용을 볼 수 있어요."));
        }
    }

    private void ShowCode(string code)
    {
        var w = new FeatherWindow("동기화 코드", 460, 300) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var tb = new TextBox { Text = code, FontSize = 22, FontFamily = new FontFamily("Consolas"), IsReadOnly = true, HorizontalContentAlignment = HorizontalAlignment.Center };
        var copy = U.Btn("복사", () => { Clipboard.SetText(code); _host.Toast("복사했어요", "다른 기기의 '이 코드로 이어 쓰기'에 붙여 넣어 주세요", null); }, "Primary");
        w.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                U.Head("이 코드를 다른 기기에 넣어 주세요"),
                tb,
                U.Hint("안드로이드 위젯에서도 같은 코드를 넣으면 이어져요. 남에게 알려 주지 마세요."),
                new Border { Height = 12 },
                copy,
            },
        };
        w.ShowDialog();
    }

    // ───────────── 보기 범위·분류 ─────────────
    private void PageScope(StackPanel p)
    {
        p.Children.Add(U.Head("이 PC에서 보일 것 (기기별 보기 범위)", 20));
        p.Children.Add(U.Sub("자료는 모든 기기에 똑같이 동기화되고, 보이는 범위만 기기마다 따로 정해요. 예: 회사 PC는 '업무'만, 집 PC는 전부."));
        var cats = _host.Store.Live<CategoryItem>().OrderBy(c => c.Order).ToList();
        foreach (var c in cats)
        {
            var cc = c;
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var edit = U.H(
                U.Btn("이름", () => RenameCategory(cc), "Ghost"),
                U.Btn("색", () => CycleColor(cc), "Ghost"),
                U.Btn("지우기", () => DeleteCategory(cc), "Ghost"));
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
            var cb = new CheckBox { IsChecked = S.IsCategoryVisible(c.Id), VerticalAlignment = VerticalAlignment.Center };
            cb.Click += (_, _) =>
            {
                if (cb.IsChecked == true) S.HiddenCategoryIds.Remove(cc.Id);
                else if (!S.HiddenCategoryIds.Contains(cc.Id)) S.HiddenCategoryIds.Add(cc.Id);
                Changed();
            };
            cb.Content = U.H(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = Theme.Brush(c.Color), Margin = new Thickness(0, 0, 8, 0) }, U.T(c.Name, 14));
            row.Children.Add(cb);
            p.Children.Add(row);
        }
        p.Children.Add(Check("분류 없는 항목 보이기", S.ShowUncategorized, v => S.ShowUncategorized = v));
        p.Children.Add(U.Btn("＋ 분류 추가", AddCategory, "Ghost"));
        p.Children.Add(U.Divider());
        var def = U.Combo(cats.Select(c => (c.Name, c.Id)), S.DefaultCategoryId);
        def.SelectionChanged += (_, _) => { S.DefaultCategoryId = U.Selected<string>(def) ?? CategoryItem.Personal; Changed(false); };
        p.Children.Add(U.Field("새 항목 분류", def, "이 PC에서 새로 만드는 일정·할 일·메모지의 기본 분류"));
        p.Children.Add(U.Hint("구글 달력별 보기 범위는 '구글 캘린더' 쪽에서 정해요."));
    }

    private void AddCategory()
    {
        var name = Prompt("새 분류 이름", "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var n = _host.Store.Live<CategoryItem>().Count;
        _host.Store.Save(new CategoryItem { Name = name.Trim(), Color = Palette.CategoryColors[n % Palette.CategoryColors.Length], Order = n + 1 });
        Render("scope");
    }

    private void RenameCategory(CategoryItem c)
    {
        var name = Prompt("분류 이름", c.Name);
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
        if (MessageBox.Show(this, $"'{c.Name}' 분류를 지울까요?\n이 분류의 일정·할 일·메모는 지워지지 않고 그대로 보여요.", "분류", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _host.Store.Delete(c.Id);
        Render("scope");
    }

    private string? Prompt(string title, string value)
    {
        var w = new FeatherWindow(title, 380, 170) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var tb = new TextBox { Text = value };
        string? result = null;
        var ok = U.Btn("확인", () => { result = tb.Text; w.Close(); }, "Primary");
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { result = tb.Text; w.Close(); } };
        w.Content = new StackPanel { Margin = new Thickness(18), Children = { tb, new Border { Height = 10 }, ok } };
        w.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        w.ShowDialog();
        return result;
    }

    // ───────────── 알림 ─────────────
    private void PageAlarm(StackPanel p)
    {
        p.Children.Add(U.Head("알림·마감", 20));
        var rem = U.Combo(new List<(string, int)> { ("알림 없음", -1), ("정각", 0), ("5분 전", 5), ("10분 전", 10), ("15분 전", 15), ("30분 전", 30), ("1시간 전", 60) }, S.DefaultEventReminder);
        rem.SelectionChanged += (_, _) => { S.DefaultEventReminder = U.Selected<int>(rem); Changed(false); };
        p.Children.Add(U.Field("새 일정 알림", rem));
        p.Children.Add(Check("구글 일정도 알림 받기 (구글에 정한 알림 시각대로)", S.GoogleReminders, v => S.GoogleReminders = v, false));
        p.Children.Add(Check("알림 소리", S.ReminderSound, v => S.ReminderSound = v, false));
        p.Children.Add(Check("아침 요약 (그날 첫 켜짐·7시 이후: 오늘 일정·할 일·밀린 일·이번 주 마감)", S.TodoMorningSummary, v => S.TodoMorningSummary = v, false));
        p.Children.Add(U.Divider());
        p.Children.Add(U.T("마감 단계 알림", 14, FontWeights.SemiBold));
        var steps = new WrapPanel();
        foreach (var d in new[] { 30, 14, 7, 5, 3, 2, 1, 0 })
        {
            var dd = d;
            var cb = new CheckBox { Content = d == 0 ? "당일(D-day)" : $"D-{d}", IsChecked = S.DeadlineSteps.Contains(d), Margin = new Thickness(0, 0, 14, 0) };
            cb.Click += (_, _) => { if (cb.IsChecked == true) { if (!S.DeadlineSteps.Contains(dd)) S.DeadlineSteps.Add(dd); } else S.DeadlineSteps.Remove(dd); Changed(false); };
            steps.Children.Add(cb);
        }
        p.Children.Add(steps);
        var hour = U.Combo(Enumerable.Range(6, 15).Select(h => ($"{h}시", h)), S.DeadlineHour);
        hour.SelectionChanged += (_, _) => { S.DeadlineHour = U.Selected<int>(hour); Changed(false); };
        p.Children.Add(U.Field("알림 시각", hour, "마감 일정·할 일에 'D-7, D-3, D-1, 당일' 같은 알림을 이 시각에 보내요"));
    }

    // ───────────── 가림 모드·단축키 ─────────────
    private void PagePrivacy(StackPanel p)
    {
        p.Children.Add(U.Head("가림 모드", 20));
        p.Children.Add(U.Sub("회의실 화면 공유·발표 때 바탕화면 달력과 메모지 내용을 흐리게 가려요. 알림도 내용을 숨겨요."));
        p.Children.Add(Check("지금 가림 모드 켜기", S.PrivacyOn, v => _host.SetPrivacy(v), false));
        p.Children.Add(Check("발표·전체 화면(파워포인트 슬라이드 쇼, 동영상 전체 화면 등)일 때 자동으로 가리기", S.AutoPrivacyOnPresentation, v => S.AutoPrivacyOnPresentation = v, false));
        p.Children.Add(U.Divider());
        p.Children.Add(U.Head("단축키 (어디서든)", 18));
        p.Children.Add(U.Sub("칸을 누르고 원하는 키 조합을 누르면 바뀌어요 (Ctrl·Alt·Shift·Win 중 하나 이상 포함)."));
        var hk = S.Hotkeys;
        foreach (var (label, get, set) in new (string, Func<string>, Action<string>)[]
                 {
                     ("빠른 입력", () => hk.QuickAdd, v => hk.QuickAdd = v), ("검색", () => hk.Search, v => hk.Search = v),
                     ("가림 모드", () => hk.Privacy, v => hk.Privacy = v), ("큰 달력/작은 위젯", () => hk.ToggleMode, v => hk.ToggleMode = v),
                     ("새 메모지", () => hk.NewNote, v => hk.NewNote = v), ("오늘로", () => hk.Today, v => hk.Today = v),
                 })
        {
            var box = new TextBox { Text = get(), Width = 180, IsReadOnly = true, Cursor = Cursors.Hand };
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
            p.Children.Add(U.Field(label, box));
        }
        p.Children.Add(U.Btn("기본값으로", () =>
        {
            S.Hotkeys = new Hotkeys();
            Changed(false);
            _host.ApplyHotkeys();
            Render("privacy");
        }, "Ghost"));
    }

    // ───────────── AI ─────────────
    private void PageAi(StackPanel p)
    {
        p.Children.Add(U.Head("AI 문장 입력 (선택)", 20));
        p.Children.Add(U.Sub("빠른 입력은 키 없이도 '내일 오후 3시 회의' 같은 문장을 알아들어요. 메일 글처럼 긴 문장을 붙여 넣어 일정으로 바꾸고 싶으면 Google Gemini 키를 넣어 주세요. 그러면 빠른 입력에서 Ctrl+Enter로 AI가 해석해요."));
        var has = S.GeminiKeyProtected != null;
        var (h, box) = U.Input("", has ? "키가 저장돼 있어요 (바꾸려면 새 키 입력)" : "Gemini API 키 (AIza…)");
        p.Children.Add(h);
        p.Children.Add(U.H(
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
                    MessageBox.Show(this, r == null ? "응답을 해석하지 못했어요" : $"성공: {r.Title} · {r.Describe()}", "AI 문장 입력");
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "AI 문장 입력"); }
            }),
            U.Btn("키 지우기", () => { S.GeminiKeyProtected = null; Changed(false); Render("ai"); }, "Danger")));
        p.Children.Add(U.Hint("키는 이 PC에서만 윈도 계정으로 암호화해 보관하고, 다른 기기로 동기화하지 않아요. AI를 쓸 때만 입력한 글이 구글 Gemini로 전송돼요."));
    }

    // ───────────── 자료 ─────────────
    private void PageData(StackPanel p)
    {
        p.Children.Add(U.Head("자료·정보", 20));
        p.Children.Add(Check("윈도를 켜면 깃털 캘린더 자동 시작", S.StartWithWindows, v => { S.StartWithWindows = v; _host.ApplyStartup(); }, false));
        p.Children.Add(U.Divider());
        p.Children.Add(U.H(
            U.Btn("변경 이력·휴지통", () => _host.OpenHistory(0)),
            U.Btn("지금 백업", () =>
            {
                var path = _host.Store.BackupNow();
                _host.Toast(path != null ? "백업했어요" : "백업할 자료가 아직 없어요", path ?? "", path != null ? () => AppHost.OpenUrl(_host.Store.BackupDir) : null);
            }),
            U.Btn("자료 폴더 열기", () => AppHost.OpenUrl(_host.DataDir))));
        p.Children.Add(U.Hint("자료는 하루 한 번 자동 백업(14개 보관)되고, 저장할 때마다 이전 파일(.bak)을 남겨요. 지운 항목은 30일 동안 휴지통에 있어요."));
        p.Children.Add(U.Divider());
        p.Children.Add(U.T($"깃털 캘린더 {AppHost.Version}", 14, FontWeights.SemiBold));
        p.Children.Add(U.Sub($"자료 폴더: {_host.DataDir}\n이 PC 이름: {S.DeviceName} ({S.DeviceId})\n저장된 항목 {_host.Store.Count}개", 12));
        p.Children.Add(U.Sub("글꼴: Pretendard·Paperlogy (SIL OFL 1.1) · 이모지: 토스페이스(설치된 경우)", 12));
    }
}
