using System.Windows.Threading;
using FeatherCalendar.App.Services;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>
/// 빠른 입력 (어디서든 Ctrl+Alt+A). 한 줄로 "내일 오후 3시 주간회의", "할일 보고서 마감 12/15", "매주 월요일 9시 팀회의 #업무".
/// 쓰는 동안 알아들은 내용을 꼬리표로 보여 줌. Gemini 키가 있으면 Ctrl+Enter로 AI가 긴 글(메일 등)을 해석.
/// </summary>
internal sealed class QuickAddWindow : Window
{
    private static QuickAddWindow? _open;
    private readonly AppHost _host;
    private readonly TextBox _box;
    private readonly StackPanel _preview = new() { Margin = new Thickness(2, 12, 0, 4), MinHeight = 58 };
    private readonly ComboBox _target;
    private readonly DateOnly _baseDate;
    private QuickResult? _aiResult;
    private string? _aiNote;
    private readonly DispatcherTimer _timer;
    private readonly bool _hasAi;
    private readonly bool _todo;
    private readonly TextBlock _keys;
    private readonly string _keysText;
    private string? _restored;          // 아까 쓰다 만 글을 불러왔으면 그 글
    private bool _committed;
    private readonly DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private const string DraftKey = "quick";
    // 구글 캘린더(일정) / 내 할 일 고르기 — 누르기 전에는 쓴 글로 알아서 정함("할일 …"이면 할 일)
    private readonly Border _dest;
    private readonly TextBlock _where;
    private QuickKind? _forced;
    private bool _targetsForTodo;
    private bool _fillingTargets;

    public static void Open(AppHost host, DateOnly? date, bool todo)
    {
        _open?.SafeClose();
        _open = new QuickAddWindow(host, date ?? DateOnly.FromDateTime(DateTime.Today), todo);
        _open.Show();
        _open.Activate();
    }

    private QuickAddWindow(AppHost host, DateOnly baseDate, bool todo)
    {
        _host = host;
        _baseDate = baseDate;
        _todo = todo;
        Title = "빠른 입력";
        Width = 640;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Topmost = true;
        ShowInTaskbar = false;
        FontFamily = Theme.Body;
        FontSize = 13;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowStartupLocation = WindowStartupLocation.Manual;
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = wa.Top + wa.Height * 0.2;
        _hasAi = host.Settings.GeminiKeyProtected != null;

        var stack = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(2, 0, 0, 10) };
        _keysText = (_hasAi ? "Ctrl+Enter AI로 해석 · " : "") + "Enter 넣기 · Esc 닫기";
        var keys = _keys = new TextBlock
        {
            Text = _keysText, FontSize = 11.5, Foreground = Theme.Brush(Theme.Faint), VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(keys, Dock.Right);
        top.Children.Add(keys);
        var dateNote = baseDate != DateOnly.FromDateTime(DateTime.Today) ? $"  ·  {Theme.DateLabel(baseDate)}에 넣기" : "";
        top.Children.Add(Emo.With(Emo.Feather, (todo ? "할 일 빠르게 넣기" : "빠른 입력") + dateNote, 18, 13.5, FontWeights.SemiBold, Theme.Brush(Theme.Ink)));
        stack.Children.Add(top);

        var hint = todo ? "할 일을 써 주세요  (예: 보고서 초안 12/15 마감)" : "한 줄로 써 주세요  (예: 내일 오후 3시 주간회의)";
        (var host2, _box) = U.Input(todo ? "할일 " : "", hint);
        _box.FontSize = 18;
        _box.Padding = new Thickness(14, 11, 14, 11);
        // 아까 쓰다가 닫힌 글이 있으면 그대로 불러옴 (전부 골라 둬서 새로 쓰면 바로 바뀜)
        var qd = host.Drafts.Get(DraftKey);
        if (qd != null && DateTime.UtcNow - qd.SavedUtc < TimeSpan.FromHours(12) && qd["todo"] == (todo ? "1" : "0") && !string.IsNullOrWhiteSpace(qd["text"]))
        {
            _restored = qd["text"]!;
            _box.Text = _restored;
            _keys.Text = "아까 쓰던 글이에요 · 새로 쓰면 바뀌어요";
            _keys.Foreground = Theme.Brush(Theme.AccentDeep);
        }
        stack.Children.Add(host2);
        stack.Children.Add(_preview);

        // ── 어디에 넣을까요
        bool googleOn = host.Google.WritableCalendars().Any();
        _dest = U.Segmented(new (string, string, string?)[]
        {
            (Emo.Calendar, googleOn ? "구글 캘린더에 넣기" : "일정으로 넣기", googleOn ? "구글 캘린더에 바로 들어가고, 휴대폰 등 다른 곳의 구글 캘린더와 함께 맞춰져요" : "달력에 일정으로 넣어요"),
            (Emo.Check, "내 할 일로 넣기", "구글에는 올리지 않고 깃털의 할 일로 넣어요 (체크해서 끝내는 할 일)"),
        }, todo ? 1 : 0, i =>
        {
            _forced = i == 0 ? QuickKind.Event : QuickKind.Todo;
            FillTargets();
            UpdatePreview();
            _box.Focus();
        }, 13);
        var destRow = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
        if (!googleOn)
        {
            var link = U.Btn(Emo.Link, "구글 캘린더 연결하기", () => { _committing = true; SafeClose(); _host.OpenSettings("google"); }, "GhostPill", "연결하면 일정이 구글 캘린더에도 들어가요");
            link.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(link, Dock.Right);
            destRow.Children.Add(link);
        }
        destRow.Children.Add(_dest);
        stack.Children.Add(destRow);

        _target = U.OptCombo(Array.Empty<Opt>(), null, "PillCombo");
        _target.MinWidth = 210;
        _target.MaxWidth = 300;
        var bottom = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var detail = U.Btn("자세히", Detail, "Ghost", "편집 창에서 이어서 쓰기");
        var commit = U.Btn("넣기", () => Commit(), "Primary");
        commit.MinWidth = 76;
        var buttons = U.H(detail, commit);
        commit.Margin = new Thickness(0);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        var where = _where = U.T("넣을 곳", 12.5, FontWeights.Medium, Theme.Brush(Theme.Sub));
        where.Margin = new Thickness(2, 0, 8, 0);
        bottom.Children.Add(U.H(where, _target));
        stack.Children.Add(bottom);
        _targetsForTodo = !todo;   // FillTargets가 처음 한 번은 꼭 채우게
        FillTargets(todo);

        Content = U.Floating(new Border
        {
            Background = Theme.Brush(Theme.Surface), CornerRadius = new CornerRadius(24), Padding = new Thickness(20, 16, 20, 18),
            Margin = new Thickness(18), BorderBrush = Theme.Brush(Theme.LineStrong), BorderThickness = new Thickness(1),
            Child = stack,
        }, Theme.Shadow(30, 6, 0.22));
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _timer.Tick += (_, _) => { _timer.Stop(); UpdatePreview(); };
        _box.TextChanged += (_, _) =>
        {
            _aiResult = null; _aiNote = null; _timer.Stop(); _timer.Start();
            _draftTimer.Stop(); _draftTimer.Start();
            if (_restored != null && _box.Text != _restored) { _restored = null; _keys.Text = _keysText; _keys.Foreground = Theme.Brush(Theme.Faint); }
        };
        _draftTimer.Tick += (_, _) => { _draftTimer.Stop(); KeepDraft(); };
        _target.SelectionChanged += (_, _) => { if (!_fillingTargets) UpdatePreview(); };
        _box.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && _hasAi) { e.Handled = true; await AiParse(); }
            else if (e.Key == Key.Enter) { e.Handled = true; Commit(); }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_target.IsDropDownOpen) _target.IsDropDownOpen = false;
            else SafeClose();
        };
        Deactivated += (_, _) => { if (IsLoaded && !_committing && !_target.IsDropDownOpen) SafeClose(); };
        Closing += (_, _) => _closing = true;
        Closed += (_, _) =>
        {
            _closed = true;
            _draftTimer.Stop();
            if (_open == this) _open = null;
            KeepDraft(); // 넣지 않고 닫혔으면 쓰던 글을 남겨 둠 (다른 곳을 눌러 닫혀도 날아가지 않게)
        };
        Loaded += (_, _) =>
        {
            _box.Focus();
            if (_restored != null) _box.SelectAll();
            else _box.CaretIndex = _box.Text.Length;
            UpdatePreview();
        };
    }

    /// <summary>할 일에 날짜를 붙일지 — 날짜를 썼거나 반복이거나, 오늘이 아닌 날짜 칸에서 열었을 때</summary>
    private bool TodoHasDate(QuickResult r) => r.DateGiven || r.Recurrence != null || _baseDate != DateOnly.FromDateTime(DateTime.Today);

    /// <summary>지금 넣을 종류: 날짜 칸 메모는 그대로, 아니면 고른 쪽(안 골랐으면 쓴 글로 알아낸 쪽)</summary>
    private QuickKind KindOf(QuickResult r) => r.Kind == QuickKind.Memo ? QuickKind.Memo : _forced ?? r.Kind;

    /// <summary>넣을 곳 목록 — 일정이면 구글 달력 + '깃털에만' 분류, 할 일이면 분류</summary>
    private void FillTargets(bool? forTodo = null)
    {
        bool todo = forTodo ?? (_forced == QuickKind.Todo || (_forced == null && Parse().Kind == QuickKind.Todo));
        if (todo == _targetsForTodo && _target.Items.Count > 0) return;
        _targetsForTodo = todo;
        _fillingTargets = true;
        var prev = U.Val<string>(_target);
        List<Opt> items;
        string def;
        if (todo)
        {
            items = _host.Store.Live<CategoryItem>().OrderBy(c => c.Order)
                .Select(c => new Opt { Label = c.Name, Value = "cat:" + c.Id, Dot = Theme.Brush(c.Color) }).ToList();
            if (items.Count == 0) items.Add(new Opt { Label = "개인", Value = "cat:" + CategoryItem.Personal, Dot = Theme.Brush(Theme.Accent) });
            def = prev != null && prev.StartsWith("cat:") ? prev : "cat:" + _host.Settings.DefaultCategoryId;
            _where.Text = "분류";
            _target.ToolTip = "할 일의 분류 (#분류를 쓰면 그 분류로)";
        }
        else
        {
            items = _host.EventTargets();
            def = _host.DefaultEventTarget();
            _where.Text = "넣을 곳";
            _target.ToolTip = "'구글 캘린더'는 구글과 함께 맞춰지고, '깃털에만'은 구글에 올리지 않아요";
        }
        if (!items.Any(t => (string?)t.Value == def)) def = (string)items.First().Value!;
        U.FillOpts(_target, items, def);
        _fillingTargets = false;
    }

    /// <summary>쓰는 글을 임시 보관함에 (넣었거나 비었으면 지움)</summary>
    private void KeepDraft()
    {
        var text = _box.Text.Trim();
        if (_committed || text.Length == 0 || text == "할일") { _host.Drafts.Remove(DraftKey); return; }
        var cur = _host.Drafts.Get(DraftKey);
        if (cur != null && cur["text"] == _box.Text && cur["todo"] == (_todo ? "1" : "0")) return;
        _host.Drafts.Put(new Draft { Key = DraftKey, Kind = "quick", Title = text, Fields = new() { ["text"] = _box.Text, ["todo"] = _todo ? "1" : "0" } });
    }

    private bool _committing;
    private bool _closed;
    private bool _closing;

    /// <summary>닫히는 중에 다시 닫으면 WPF가 오류를 내므로 한 번만</summary>
    private void SafeClose() { if (!_closed && !_closing) Close(); }

    /// <summary>해석 — 혹시 해석기에서 문제가 나도 창이 멈추지 않게 글 전체를 제목으로</summary>
    private QuickResult Parse()
    {
        if (_aiResult != null) return _aiResult;
        try { return QuickParser.Parse(_box.Text, _baseDate); }
        catch (Exception ex)
        {
            Diagnostics.Log("quickparse: " + ex.Message);
            return new QuickResult { Title = _box.Text.Trim(), Date = _baseDate };
        }
    }


    private void UpdatePreview()
    {
        _preview.Children.Clear();
        var text = _box.Text.Trim();
        if (string.IsNullOrWhiteSpace(text) || text == "할일")
        {
            // 처음: 이렇게 써 보세요 (누르면 채워짐)
            _preview.Children.Add(new TextBlock { Text = "이렇게 써 보세요", FontSize = 12, Foreground = Theme.Brush(Theme.Sub), Margin = new Thickness(0, 0, 0, 6) });
            var ex = new WrapPanel();
            foreach (var sample in new[] { "내일 오후 3시 주간회의", "할일 보고서 초안 12/15 마감", "매주 월요일 9시 팀회의 #업무", "메모: 오늘 점심 약속 확인" })
            {
                var sm = sample;
                var b = U.Btn(sm, () => { _box.Text = sm; _box.Focus(); _box.CaretIndex = sm.Length; }, "Pill");
                b.Background = Theme.Brush(Theme.Hover);
                b.BorderBrush = Theme.Brush(Theme.Hover);
                b.FontWeight = FontWeights.Normal;
                b.Padding = new Thickness(11, 5, 11, 5);
                b.Margin = new Thickness(0, 0, 6, 6);
                ex.Children.Add(b);
            }
            _preview.Children.Add(ex);
            return;
        }
        var r = Parse();
        var kind = KindOf(r);
        // 고르기 단추를 아직 안 눌렀으면 쓴 글에 맞춰 따라감 ("할일 …" → 내 할 일)
        if (_forced == null && kind != QuickKind.Memo && _dest.Tag is Action<int> paint) paint(kind == QuickKind.Todo ? 1 : 0);
        ((FrameworkElement)_dest.Parent).Visibility = kind == QuickKind.Memo ? Visibility.Collapsed : Visibility.Visible;
        if (kind != QuickKind.Memo) FillTargets(kind == QuickKind.Todo);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var titleLine = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8) };
        titleLine.Inlines.Add(new Run("→  ") { Foreground = Theme.Brush(Theme.Accent) });
        titleLine.Inlines.Add(new Run(string.IsNullOrWhiteSpace(r.Title) ? "(제목 없음)" : r.Title));
        if (_aiNote != null) titleLine.Inlines.Add(new Run("   " + _aiNote) { FontSize = 12, FontWeight = FontWeights.Normal, Foreground = Theme.Brush(Theme.AccentDeep) });
        _preview.Children.Add(titleLine);

        var chips = new WrapPanel();
        var (kindEmoji, kindText) = kind switch
        {
            QuickKind.Todo => (r.IsDeadline ? Emo.Alarm : Emo.Check, r.IsDeadline ? "할 일 · 마감" : "할 일"),
            QuickKind.Memo => (Emo.Memo, "날짜 칸 메모"),
            _ => (r.IsDeadline ? Emo.Alarm : Emo.Calendar, r.IsDeadline ? "마감 일정" : "일정"),
        };
        chips.Children.Add(U.EmoChip(kindEmoji, kindText, Theme.AccentDeep, Theme.AccentSoft));
        bool showDate = kind != QuickKind.Todo || TodoHasDate(r);
        if (showDate)
        {
            int diff = r.Date.DayNumber - today.DayNumber;
            var rel = diff switch { 0 => "오늘 · ", 1 => "내일 · ", 2 => "모레 · ", _ => "" };
            chips.Children.Add(U.EmoChip(Emo.Spiral, rel + r.Date.ToString(r.Date.Year == today.Year ? "M월 d일 (ddd)" : "yyyy년 M월 d일 (ddd)", Theme.Ko)));
        }
        else chips.Children.Add(U.EmoChip(Emo.Spiral, "날짜 없음 · 오늘 할 일에 보여요"));
        if (r.Start is TimeOnly s) chips.Children.Add(U.EmoChip(Emo.Clock, QuickResult.TimeRange(s, r.End)));
        else if (kind == QuickKind.Event) chips.Children.Add(U.EmoChip(Emo.Clock, "종일"));
        if (r.Recurrence != null) chips.Children.Add(U.EmoChip(Emo.Repeat, r.Recurrence.Describe(r.Date)));
        var catId = _host.CategoryIdByName(r.Category);
        var cat = catId != null ? _host.Store.Get<CategoryItem>(catId) : null;
        var tgt = U.Val<string>(_target) ?? "";
        bool wantGoogle = tgt.StartsWith("g:") && kind == QuickKind.Event;
        bool toGoogle = wantGoogle && GoogleRrule.Supported(r.Recurrence);
        if (kind != QuickKind.Memo)
        {
            if (toGoogle) chips.Children.Add(U.EmoChip(Emo.Sync, "구글 캘린더 · " + ((_target.SelectedItem as Opt)?.Label.Split(" · ")[0] ?? ""), Theme.AccentDeep, Theme.AccentSoft));
            else if (wantGoogle) chips.Children.Add(U.EmoChip(Emo.Moon, "음력 반복은 구글에 못 넣어 깃털에만 넣어요", Theme.Hex("#9A5B00"), Theme.WarnSoft));
            if (!toGoogle)
            {
                // 깃털에만 넣는 일정·할 일: #분류가 먼저, 없으면 고른 분류
                var suffix = kind == QuickKind.Event ? " · 깃털에만" : "";
                var shown = cat ?? (r.Category == null && tgt.StartsWith("cat:") ? _host.Store.Get<CategoryItem>(tgt[4..]) : null);
                if (shown != null) chips.Children.Add(U.EmoChip(Emo.Label, shown.Name + suffix, Theme.Hex(shown.Color), Theme.Mix(Colors.White, Theme.Hex(shown.Color), 0.14)));
                else if (r.Category != null) chips.Children.Add(U.EmoChip(Emo.Label, $"#{r.Category} (없는 분류 — 기본 분류로)", Theme.Sub));
            }
        }
        if (kind == QuickKind.Event && r.Start is TimeOnly st)
        {
            var start = r.Date.ToDateTime(st);
            var end = r.End is TimeOnly en ? r.Date.ToDateTime(en) : start.AddHours(1);
            var hits = _host.View.FindOverlaps(start, end, null);
            if (hits.Count > 0) chips.Children.Add(U.EmoChip(Emo.Warn, "겹침: " + string.Join(", ", hits.Take(2)), Theme.Hex("#9A5B00"), Theme.WarnSoft));
        }
        _preview.Children.Add(chips);
    }

    private async Task AiParse()
    {
        var key = _host.Settings.GeminiKeyProtected is string p ? _host.Protector.Unprotect(p) : null;
        if (string.IsNullOrEmpty(key)) return;
        _aiNote = "✨ AI가 읽는 중…";
        UpdatePreview();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _aiResult = await AiParser.ParseAsync(_host.Http, key, _box.Text, _baseDate, cts.Token);
            _aiNote = _aiResult == null ? "AI가 읽지 못해서 기본 해석을 써요" : "✨ AI 해석";
        }
        catch (Exception ex)
        {
            _aiNote = "AI 해석 실패: " + ex.Message;
        }
        UpdatePreview();
    }

    private void Detail()
    {
        var r = Parse();
        var kind = KindOf(r);
        var target = U.Val<string>(_target);
        var catId = _host.CategoryIdByName(r.Category);
        var repeat = r.Recurrence != null ? RecurrencePresets.KeyOf(r.Recurrence) : null;
        _committing = true;
        _committed = true; // 편집 창으로 넘김 — 편집 창이 따로 자동 저장함
        SafeClose();
        // 쓴 내용(제목·날짜·시각·반복·마감·넣을 곳)을 그대로 들고 감
        if (kind == QuickKind.Todo)
            TodoEditorWindow.ShowHandoff(_host, TodoEditorWindow.HandoffDraft(_host, r.Title, TodoHasDate(r) ? r.Date : null,
                r.Start, repeat, r.IsDeadline, null, catId ?? (target != null && target.StartsWith("cat:") ? target[4..] : null)), null);
        else
        {
            var d = EventEditorWindow.HandoffDraft(_host, r.Title, r.Date, r.Start, repeat, r.IsDeadline, null,
                catId != null && (target == null || !target.StartsWith("g:")) ? "cat:" + catId : target);
            if (r.Start is TimeOnly s && r.End is TimeOnly e && e > s) d.Fields["et"] = e.ToString("HH:mm");
            EventEditorWindow.ShowHandoff(_host, d, null);
        }
    }

    private async void Commit()
    {
        if (string.IsNullOrWhiteSpace(_box.Text) || _box.Text.Trim() == "할일") { SafeClose(); return; }
        var r = Parse();
        _committing = true;
        var catId = _host.CategoryIdByName(r.Category);
        var target = U.Val<string>(_target) ?? "cat:" + _host.Settings.DefaultCategoryId;
        try
        {
            switch (KindOf(r))
            {
                case QuickKind.Todo:
                    _host.Store.Save(new TodoItem
                    {
                        Title = r.Title, Date = TodoHasDate(r) ? r.Date : null, Time = r.Start, Recurrence = r.Recurrence,
                        IsDeadline = r.IsDeadline, CategoryId = catId ?? (target.StartsWith("cat:") ? target[4..] : _host.Settings.DefaultCategoryId),
                        Order = DateTime.UtcNow.Ticks / 1e7,
                    });
                    _host.Toast("할 일을 넣었어요", r.Title + (TodoHasDate(r) || r.Start != null ? "\n" + r.DescribeWhen(TodoHasDate(r)) : ""), null);
                    break;
                case QuickKind.Memo:
                    var existing = _host.Store.Get<DayMemoItem>(DayMemoItem.IdFor(r.Date))?.Text ?? "";
                    _host.SetDayMemo(r.Date, existing.Length > 0 ? existing + "\n" + Markup.FromPlain(r.Title) : Markup.FromPlain(r.Title));
                    _host.Toast("메모를 넣었어요", Theme.DateLabel(r.Date), () => _host.OpenDay(r.Date));
                    break;
                default:
                    var start = r.Start is TimeOnly s ? r.Date.ToDateTime(s) : r.Date.ToDateTime(TimeOnly.MinValue);
                    var end = r.Start == null ? start.AddDays(1) : r.End is TimeOnly e ? r.Date.ToDateTime(e) : start.AddHours(1);
                    if (end <= start) end = start.AddHours(1);
                    bool google = target.StartsWith("g:") && GoogleRrule.Supported(r.Recurrence);
                    if (google)
                    {
                        var t = target[2..];
                        int bar = t.IndexOf('|');
                        _host.Settings.LastEventTarget = target;
                        SafeClose();
                        var created = await _host.Google.CreateAsync(t[..bar], t[(bar + 1)..], new GoogleEventDraft
                        {
                            Summary = r.Title, Start = start, End = end, AllDay = r.Start == null, Recurrence = r.Recurrence,
                        }, CancellationToken.None);
                        // '마감'은 구글에 없는 개념이라 깃털 쪽 덧붙임으로 남김 (아직 못 올렸으면 올라갈 때 새 키로 옮겨 붙음)
                        if (r.IsDeadline && created != null)
                            _host.Store.Save(new AnnotationItem
                            {
                                Id = AnnotationItem.IdFor(created.Key), GoogleKey = created.Key, IsDeadline = true,
                                CachedTitle = r.Title, CachedDate = r.Date,
                            });
                    }
                    else
                    {
                        _host.Store.Save(new EventItem
                        {
                            Title = r.Title, Start = start, End = end, AllDay = r.Start == null, Recurrence = r.Recurrence, IsDeadline = r.IsDeadline,
                            CategoryId = catId ?? (target.StartsWith("cat:") ? target[4..] : _host.Settings.DefaultCategoryId),
                            Reminders = r.Start == null || _host.Settings.DefaultEventReminder < 0 ? new List<int>() : new List<int> { _host.Settings.DefaultEventReminder },
                        });
                    }
                    _host.Settings.QuickAddTarget = target;
                    _host.SaveSettings();
                    _host.Toast((r.IsDeadline ? "마감을 " : "일정을 ") + (google ? "구글 캘린더에 넣었어요" : "넣었어요"), r.Title + "\n" + r.DescribeWhen(), () => _host.OpenDay(r.Date));
                    break;
            }
            _host.Calendar?.GoTo(r.Date);
            _committed = true;
            _host.Drafts.Remove(DraftKey);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("quickadd: " + ex);
            Ask.Info(null, "넣지 못했어요", ex.Message, Emo.Warn);
        }
        SafeClose();
    }
}
