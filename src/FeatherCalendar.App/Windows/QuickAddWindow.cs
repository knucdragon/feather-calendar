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

        var targets = new List<Opt>();
        foreach (var c in host.Store.Live<CategoryItem>().OrderBy(c => c.Order)) targets.Add(new Opt { Label = $"{c.Name} · 내 일정", Value = "cat:" + c.Id, Dot = Theme.Brush(c.Color) });
        foreach (var (acc, cal) in host.Google.WritableCalendars()) targets.Add(new Opt { Label = $"{cal.Name} · 구글", Value = $"g:{acc.Email}|{cal.Id}", Dot = Theme.Brush(cal.Color) });
        var def = host.Settings.QuickAddTarget ?? host.Settings.LastEventTarget ?? "cat:" + host.Settings.DefaultCategoryId;
        if (targets.Count == 0) targets.Add(new Opt { Label = "개인 · 내 일정", Value = "cat:" + CategoryItem.Personal, Dot = Theme.Brush(Theme.Accent) });
        if (!targets.Any(t => (string?)t.Value == def)) def = (string)targets.First().Value!;
        _target = U.OptCombo(targets, def, "PillCombo");
        _target.MinWidth = 190;
        _target.ToolTip = "일정을 넣을 곳 (#분류를 쓰면 그 분류로)";
        var bottom = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var detail = U.Btn("자세히", Detail, "Ghost", "편집 창에서 이어서 쓰기");
        var commit = U.Btn("넣기", () => Commit(), "Primary");
        commit.MinWidth = 76;
        var buttons = U.H(detail, commit);
        commit.Margin = new Thickness(0);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        var where = U.T("넣을 곳", 12.5, FontWeights.Medium, Theme.Brush(Theme.Sub));
        where.Margin = new Thickness(2, 0, 8, 0);
        bottom.Children.Add(U.H(where, _target));
        stack.Children.Add(bottom);

        Content = new Border
        {
            Background = Theme.Brush(Theme.Surface), CornerRadius = new CornerRadius(24), Padding = new Thickness(20, 16, 20, 18),
            Margin = new Thickness(18), Effect = Theme.Shadow(30, 6, 0.22), BorderBrush = Theme.Brush(Theme.LineStrong), BorderThickness = new Thickness(1),
            Child = stack,
        };
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _timer.Tick += (_, _) => { _timer.Stop(); UpdatePreview(); };
        _box.TextChanged += (_, _) =>
        {
            _aiResult = null; _aiNote = null; _timer.Stop(); _timer.Start();
            _draftTimer.Stop(); _draftTimer.Start();
            if (_restored != null && _box.Text != _restored) { _restored = null; _keys.Text = _keysText; _keys.Foreground = Theme.Brush(Theme.Faint); }
        };
        _draftTimer.Tick += (_, _) => { _draftTimer.Stop(); KeepDraft(); };
        _target.SelectionChanged += (_, _) => UpdatePreview();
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
        var today = DateOnly.FromDateTime(DateTime.Today);
        var titleLine = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8) };
        titleLine.Inlines.Add(new Run("→  ") { Foreground = Theme.Brush(Theme.Accent) });
        titleLine.Inlines.Add(new Run(string.IsNullOrWhiteSpace(r.Title) ? "(제목 없음)" : r.Title));
        if (_aiNote != null) titleLine.Inlines.Add(new Run("   " + _aiNote) { FontSize = 12, FontWeight = FontWeights.Normal, Foreground = Theme.Brush(Theme.AccentDeep) });
        _preview.Children.Add(titleLine);

        var chips = new WrapPanel();
        var (kindEmoji, kindText) = r.Kind switch
        {
            QuickKind.Todo => (r.IsDeadline ? Emo.Alarm : Emo.Check, r.IsDeadline ? "할 일 · 마감" : "할 일"),
            QuickKind.Memo => (Emo.Memo, "날짜 칸 메모"),
            _ => (r.IsDeadline ? Emo.Alarm : Emo.Calendar, r.IsDeadline ? "마감 일정" : "일정"),
        };
        chips.Children.Add(U.EmoChip(kindEmoji, kindText, Theme.AccentDeep, Theme.AccentSoft));
        bool showDate = r.Kind != QuickKind.Todo || r.DateGiven || r.Recurrence != null;
        if (showDate)
        {
            int diff = r.Date.DayNumber - today.DayNumber;
            var rel = diff switch { 0 => "오늘 · ", 1 => "내일 · ", 2 => "모레 · ", _ => "" };
            chips.Children.Add(U.EmoChip(Emo.Spiral, rel + r.Date.ToString(r.Date.Year == today.Year ? "M월 d일 (ddd)" : "yyyy년 M월 d일 (ddd)", Theme.Ko)));
        }
        else chips.Children.Add(U.EmoChip(Emo.Spiral, "날짜 없음 · 오늘 할 일에 보여요"));
        if (r.Start is TimeOnly s) chips.Children.Add(U.EmoChip(Emo.Clock, QuickResult.TimeRange(s, r.End)));
        else if (r.Kind == QuickKind.Event) chips.Children.Add(U.EmoChip(Emo.Clock, "종일"));
        if (r.Recurrence != null) chips.Children.Add(U.EmoChip(Emo.Repeat, r.Recurrence.Describe(r.Date)));
        var catId = _host.CategoryIdByName(r.Category);
        var cat = catId != null ? _host.Store.Get<CategoryItem>(catId) : null;
        bool toGoogle = (U.Val<string>(_target) ?? "").StartsWith("g:") && r.Kind == QuickKind.Event && GoogleRrule.Supported(r.Recurrence);
        if (r.Kind != QuickKind.Memo)
        {
            if (toGoogle) chips.Children.Add(U.EmoChip(Emo.Label, "구글 · " + ((_target.SelectedItem as Opt)?.Label.Split(" · ")[0] ?? "")));
            else if (cat != null) chips.Children.Add(U.EmoChip(Emo.Label, cat.Name, Theme.Hex(cat.Color), Theme.Mix(Colors.White, Theme.Hex(cat.Color), 0.14)));
            else if (r.Category != null) chips.Children.Add(U.EmoChip(Emo.Label, $"#{r.Category} (없는 분류 — 기본 분류로)", Theme.Sub));
        }
        if (r.Kind == QuickKind.Event && r.Start is TimeOnly st)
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
        _committing = true;
        _committed = true; // 편집 창으로 넘김 — 편집 창이 따로 자동 저장함
        SafeClose();
        if (r.Kind == QuickKind.Todo) TodoEditorWindow.ShowNew(_host, r.DateGiven ? r.Date : _baseDate, r.Title, r.IsDeadline);
        else EventEditorWindow.ShowNew(_host, r.Date, r.Start, r.Title, r.IsDeadline);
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
            switch (r.Kind)
            {
                case QuickKind.Todo:
                    _host.Store.Save(new TodoItem
                    {
                        Title = r.Title, Date = r.DateGiven || r.Recurrence != null ? r.Date : null, Time = r.Start, Recurrence = r.Recurrence,
                        IsDeadline = r.IsDeadline, CategoryId = catId ?? (target.StartsWith("cat:") ? target[4..] : _host.Settings.DefaultCategoryId),
                        Order = DateTime.UtcNow.Ticks / 1e7,
                    });
                    _host.Toast("할 일을 넣었어요", r.Title + (r.DateGiven || r.Recurrence != null || r.Start != null ? "\n" + r.DescribeWhen(r.DateGiven || r.Recurrence != null) : ""), null);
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
                    if (target.StartsWith("g:") && GoogleRrule.Supported(r.Recurrence))
                    {
                        var t = target[2..];
                        int bar = t.IndexOf('|');
                        SafeClose();
                        var created = await _host.Google.CreateAsync(t[..bar], t[(bar + 1)..], new GoogleEventDraft
                        {
                            Summary = r.Title, Start = start, End = end, AllDay = r.Start == null, Recurrence = r.Recurrence,
                        }, CancellationToken.None);
                        // '마감'은 구글에 없는 개념이라 깃털 쪽 덧붙임으로 남김
                        if (r.IsDeadline && created is { Pending: false })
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
                    _host.Toast(r.IsDeadline ? "마감을 넣었어요" : "일정을 넣었어요", r.Title + "\n" + r.DescribeWhen(), () => _host.OpenDay(r.Date));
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
