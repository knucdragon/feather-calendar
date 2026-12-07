using System.Windows.Threading;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>
/// 빠른 입력 (어디서든 Ctrl+Alt+A). 한 줄로 "내일 오후 3시 주간회의", "할일 보고서 마감 12/15", "매주 월요일 9시 팀회의 #업무".
/// Gemini 키가 있으면 Ctrl+Enter로 AI가 긴 글(메일 등)을 해석.
/// </summary>
internal sealed class QuickAddWindow : FeatherWindow
{
    private static QuickAddWindow? _open;
    private readonly AppHost _host;
    private readonly TextBox _box;
    private readonly TextBlock _preview;
    private readonly ComboBox _target;
    private readonly DateOnly _baseDate;
    private QuickResult? _aiResult;
    private readonly DispatcherTimer _timer;

    public static void Open(AppHost host, DateOnly? date, bool todo)
    {
        _open?.Close();
        _open = new QuickAddWindow(host, date ?? DateOnly.FromDateTime(DateTime.Today), todo);
        _open.ShowAndFocus();
    }

    private QuickAddWindow(AppHost host, DateOnly baseDate, bool todo) : base("빠른 입력", 620, 250)
    {
        _host = host;
        _baseDate = baseDate;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = wa.Top + wa.Height * 0.22;

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "🪶 빠른 입력", FontSize = 12, Foreground = Theme.Brush(Theme.Sub), Margin = new Thickness(2, 0, 0, 6) });
        var hint = todo ? "할 일을 써 주세요 (예: 보고서 초안 12/15 마감)" : "예: 내일 오후 3시 주간회의 · 할일 보고서 마감 12/15 · 매주 월요일 9시 팀회의 #업무";
        (var host2, _box) = U.Input(todo ? "할일 " : "", hint);
        _box.FontSize = 17;
        _box.Padding = new Thickness(12, 10, 12, 10);
        stack.Children.Add(host2);
        _preview = new TextBlock { FontSize = 13, Foreground = Theme.Brush(Theme.Accent), Margin = new Thickness(4, 8, 0, 6), TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(_preview);

        var targets = new List<(string, string)>();
        foreach (var c in host.Store.Live<CategoryItem>().OrderBy(c => c.Order)) targets.Add(($"내 일정 · {c.Name}", "cat:" + c.Id));
        foreach (var (acc, cal) in host.Google.WritableCalendars()) targets.Add(($"구글 · {cal.Name}", $"g:{acc.Email}|{cal.Id}"));
        var def = host.Settings.QuickAddTarget ?? host.Settings.LastEventTarget ?? "cat:" + host.Settings.DefaultCategoryId;
        if (!targets.Any(t => t.Item2 == def)) def = targets.First().Item2;
        _target = U.Combo(targets, def);
        _target.MinWidth = 220;
        var bottom = new DockPanel();
        var buttons = U.H(U.Btn("자세히", Detail, "Ghost", "편집 창에서 이어서 쓰기"), U.Btn("넣기 (Enter)", () => Commit(), "Primary"));
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bool hasAi = host.Settings.GeminiKeyProtected != null;
        bottom.Children.Add(U.H(U.T("일정 넣을 곳 ", 12, null, Theme.Brush(Theme.Sub)), _target,
            U.T(hasAi ? "   Ctrl+Enter: AI로 해석" : "   Esc: 닫기", 11.5, null, Theme.Brush(Theme.Sub))));
        stack.Children.Add(bottom);

        Content = new Border
        {
            Background = Theme.Brush(Theme.Surface), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 12, 16, 14),
            Margin = new Thickness(16), Effect = Theme.Shadow(28, 6, 0.25), BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(1),
            Child = stack,
        };
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _timer.Tick += (_, _) => { _timer.Stop(); UpdatePreview(); };
        _box.TextChanged += (_, _) => { _aiResult = null; _timer.Stop(); _timer.Start(); };
        _box.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && hasAi) { e.Handled = true; await AiParse(); }
            else if (e.Key == Key.Enter) { e.Handled = true; Commit(); }
        };
        Deactivated += (_, _) => { if (IsLoaded && !_committing) SafeClose(); };
        Closing += (_, _) => _closing = true;
        Closed += (_, _) => { _closed = true; if (_open == this) _open = null; };
        Loaded += (_, _) => { _box.Focus(); _box.CaretIndex = _box.Text.Length; UpdatePreview(); };
    }

    private bool _committing;
    private bool _closed;
    private bool _closing;

    /// <summary>닫히는 중에 다시 닫으면 WPF가 오류를 내므로 한 번만</summary>
    private void SafeClose() { if (!_closed && !_closing) Close(); }

    private QuickResult Parse() => _aiResult ?? QuickParser.Parse(_box.Text, _baseDate);

    private void UpdatePreview()
    {
        if (string.IsNullOrWhiteSpace(_box.Text) || _box.Text.Trim() == "할일") { _preview.Text = " "; return; }
        var r = Parse();
        var catName = _host.CategoryIdByName(r.Category) is string cid ? _host.Store.Get<CategoryItem>(cid)?.Name : null;
        var where = r.Kind == QuickKind.Todo ? "할 일" + (catName != null ? " · " + catName : "")
            : r.Kind == QuickKind.Memo ? "날짜 칸 메모"
            : catName != null && !(U.Selected<string>(_target) ?? "").StartsWith("g:") ? "내 일정 · " + catName
            : ((_target.SelectedItem as ComboBoxItem)?.Content as string ?? "");
        _preview.Text = $"→ '{r.Title}'  {r.Describe()}  ({where}){(_aiResult != null ? "  · AI 해석" : "")}";
        if (r.Kind == QuickKind.Event && r.Start is TimeOnly s)
        {
            var start = r.Date.ToDateTime(s);
            var end = r.End is TimeOnly e ? r.Date.ToDateTime(e) : start.AddHours(1);
            var hits = _host.View.FindOverlaps(start, end, null);
            if (hits.Count > 0) _preview.Text += $"\n⚠ 겹치는 일정: {string.Join(", ", hits.Take(2))}";
        }
    }

    private async Task AiParse()
    {
        var key = _host.Settings.GeminiKeyProtected is string p ? _host.Protector.Unprotect(p) : null;
        if (string.IsNullOrEmpty(key)) return;
        _preview.Text = "AI가 해석하는 중…";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _aiResult = await AiParser.ParseAsync(_host.Http, key, _box.Text, _baseDate, cts.Token);
            if (_aiResult == null) _preview.Text = "AI 해석에 실패해서 기본 해석을 써요";
            UpdatePreview();
        }
        catch (Exception ex)
        {
            _preview.Text = "AI 해석 실패: " + ex.Message;
        }
    }

    private void Detail()
    {
        var r = Parse();
        _committing = true;
        Close();
        if (r.Kind == QuickKind.Todo) TodoEditorWindow.ShowNew(_host, r.DateGiven ? r.Date : _baseDate, r.Title, r.IsDeadline);
        else EventEditorWindow.ShowNew(_host, r.Date, r.Start, r.Title, r.IsDeadline);
    }

    private async void Commit()
    {
        if (string.IsNullOrWhiteSpace(_box.Text)) { SafeClose(); return; }
        var r = Parse();
        _committing = true;
        var catId = _host.CategoryIdByName(r.Category);
        var target = U.Selected<string>(_target) ?? "cat:" + _host.Settings.DefaultCategoryId;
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
                    _host.Toast("할 일을 넣었어요", $"{r.Title} · {r.Describe()}", null);
                    break;
                case QuickKind.Memo:
                    var existing = _host.Store.Get<DayMemoItem>(DayMemoItem.IdFor(r.Date))?.Text ?? "";
                    _host.SetDayMemo(r.Date, existing.Length > 0 ? existing + "\n" + Markup.FromPlain(r.Title) : Markup.FromPlain(r.Title));
                    _host.Toast("메모를 넣었어요", Theme.DateLabel(r.Date), () => _host.OpenDay(r.Date));
                    break;
                default:
                    var start = r.Start is TimeOnly s ? r.Date.ToDateTime(s) : r.Date.ToDateTime(TimeOnly.MinValue);
                    var end = r.Start == null ? start.AddDays(1) : r.End is TimeOnly e ? r.Date.ToDateTime(e) : start.AddHours(1);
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
                    _host.Toast("일정을 넣었어요", $"{r.Title} · {r.Describe()}", () => _host.OpenDay(r.Date));
                    break;
            }
            _host.Calendar?.GoTo(r.Date);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("quickadd: " + ex);
            MessageBox.Show(ex.Message, "깃털 캘린더");
        }
        SafeClose();
    }
}
