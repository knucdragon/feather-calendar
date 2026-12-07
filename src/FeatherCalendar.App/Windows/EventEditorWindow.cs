using System.Globalization;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>일정 만들기·고치기 — 내 일정(구글에 안 올라감) 또는 구글 캘린더</summary>
internal sealed class EventEditorWindow : FeatherWindow
{
    private readonly AppHost _host;
    private readonly EventItem? _local;       // 고치는 내 일정 (새 것이면 null)
    private readonly GoogleEvent? _google;    // 고치는 구글 일정
    private readonly DateOnly? _occurrence;   // 반복 일정에서 고른 날
    private readonly TextBox _title;
    private readonly ComboBox _target;
    private readonly CheckBox _allDay;
    private readonly DatePicker _startDate, _endDate;
    private readonly ComboBox _startTime, _endTime;
    private readonly ComboBox _repeat;
    private readonly CheckBox _hasUntil;
    private readonly DatePicker _until;
    private readonly ComboBox _reminder;
    private readonly TextBox _location;
    private readonly TextBox? _description;
    private readonly CheckBox _deadline;
    private readonly MarkupEditor _note;
    private readonly TextBlock _overlap;
    private string? _highlight;
    private readonly StackPanel _hlRow;
    private readonly AnnotationItem? _annotation;
    private readonly TextBlock _repeatInfo;
    private readonly List<int> _initialReminders;
    private readonly int _initialReminderChoice;

    public static void ShowNew(AppHost host, DateOnly date, TimeOnly? time, string? title = null, bool deadline = false)
    {
        new EventEditorWindow(host, null, null, null, date, time, title, deadline).ShowAndFocus();
    }

    public static void ShowLocal(AppHost host, EventItem item, DateOnly? occurrence) =>
        new EventEditorWindow(host, item, null, occurrence, occurrence ?? DateOnly.FromDateTime(item.Start), null, null, false).ShowAndFocus();

    public static void ShowGoogle(AppHost host, GoogleEvent ev) =>
        new EventEditorWindow(host, null, ev, null, ev.StartDate, null, null, false).ShowAndFocus();

    private EventEditorWindow(AppHost host, EventItem? local, GoogleEvent? google, DateOnly? occurrence, DateOnly date, TimeOnly? time, string? title, bool deadline)
        : base(local != null || google != null ? "일정 고치기" : "새 일정", 560, 760)
    {
        _host = host;
        _local = local;
        _google = google;
        _occurrence = local?.Recurrence is { IsNone: false } ? occurrence : null;
        bool isNew = local == null && google == null;
        if (google != null) _annotation = host.Store.Get<AnnotationItem>(AnnotationItem.IdFor(google.Key));

        // 처음 값
        DateTime start, end;
        bool allDay;
        if (local != null)
        {
            var dur = local.End > local.Start ? local.End - local.Start : TimeSpan.FromHours(1);
            start = (_occurrence ?? DateOnly.FromDateTime(local.Start)).ToDateTime(TimeOnly.FromDateTime(local.Start));
            end = start + dur;
            allDay = local.AllDay;
        }
        else if (google != null) { start = google.Start; end = google.End; allDay = google.AllDay; }
        else
        {
            allDay = time == null;
            var t = time ?? new TimeOnly(9, 0);
            start = date.ToDateTime(t);
            end = allDay ? start.AddDays(1) : start.AddHours(1);
        }
        if (allDay && end > start) end = end.AddDays(-1); // 화면에는 끝 날짜 포함으로

        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };

        (var titleHost, _title) = U.Input(local?.Title ?? google?.Summary ?? title ?? "", "제목");
        _title.FontSize = 16;
        _title.Padding = new Thickness(10, 8, 10, 8);
        root.Children.Add(titleHost);
        root.Children.Add(new Border { Height = 10 });

        // 저장할 곳
        var targets = new List<(string Label, string Value)>();
        foreach (var c in host.Store.Live<CategoryItem>().OrderBy(c => c.Order))
            targets.Add(($"내 일정 · {c.Name}", "cat:" + c.Id));
        foreach (var (acc, cal) in host.Google.WritableCalendars())
            targets.Add(($"구글 · {cal.Name} ({acc.Email})", $"g:{acc.Email}|{cal.Id}"));
        string current = local != null ? "cat:" + (local.CategoryId ?? CategoryItem.Personal)
            : google != null ? $"g:{google.Account}|{google.CalendarId}"
            : host.Settings.LastEventTarget ?? "cat:" + host.Settings.DefaultCategoryId;
        if (google != null && !targets.Any(t => t.Value == current))
            targets.Add(($"구글 · {host.Google.CalendarOf(google.Account, google.CalendarId)?.Name ?? google.CalendarId}", current));
        if (!targets.Any(t => t.Value == current)) current = targets.First().Value;
        _target = U.Combo(targets, current);
        // 구글 ↔ 내 일정 사이 옮기기는 지원하지 않음 (분류끼리는 바꿀 수 있음)
        if (google != null) _target.IsEnabled = false;
        if (local != null)
        {
            var only = targets.Where(t => t.Value.StartsWith("cat:")).ToList();
            _target = U.Combo(only, current);
        }
        root.Children.Add(U.Field("저장할 곳", _target, isNew ? "'내 일정'은 이 PC와 동기화한 기기에만, '구글'은 구글 캘린더에 저장돼요" : null));

        _allDay = new CheckBox { Content = "종일", IsChecked = allDay };
        root.Children.Add(U.Field("", _allDay));

        _startDate = new DatePicker { SelectedDate = start.Date, Width = 150 };
        _startTime = TimeCombo(TimeOnly.FromDateTime(start));
        _endDate = new DatePicker { SelectedDate = end.Date, Width = 150 };
        _endTime = TimeCombo(TimeOnly.FromDateTime(end));
        root.Children.Add(U.Field("시작", U.H(_startDate, Space(), _startTime)));
        root.Children.Add(U.Field("끝", U.H(_endDate, Space(), _endTime)));
        _overlap = new TextBlock { Foreground = Theme.Brush(Theme.Warn), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(92, 0, 0, 4) };
        root.Children.Add(_overlap);

        // 반복
        var rec = local?.Recurrence;
        var repeatItems = RecurrencePresets.All.Where(x => google == null || x.Key != "lunar").Select(x => (x.Label, x.Key)).ToList();
        _repeat = U.Combo(repeatItems, RecurrencePresets.KeyOf(rec));
        _hasUntil = new CheckBox { Content = "끝나는 날", IsChecked = rec?.Until != null, Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        _until = new DatePicker { SelectedDate = rec?.Until?.ToDateTime(TimeOnly.MinValue) ?? start.Date.AddMonths(3), Width = 140 };
        var repeatRow = U.H(_repeat, _hasUntil, _until);
        if (google != null)
        {
            _repeat.IsEnabled = google.RecurringEventId == null;
            _hasUntil.IsEnabled = _until.IsEnabled = google.RecurringEventId == null;
        }
        _repeatInfo = new TextBlock { FontSize = 12, Foreground = Theme.Brush(Theme.Accent), Margin = new Thickness(2, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        root.Children.Add(U.Field("반복", U.V(repeatRow, _repeatInfo), google?.RecurringEventId != null ? "구글 반복 일정은 이 날 일정만 바뀌어요" : _occurrence != null ? "저장할 때 이 날만 바꿀지, 반복 전체를 바꿀지 물어봐요" : null));

        // 알림
        _initialReminders = (local?.Reminders ?? google?.Reminders ?? new List<int>()).ToList();
        bool existing = local != null || google != null;
        int rem = existing ? (_initialReminders.Count == 0 ? -1 : _initialReminders.Min()) : host.Settings.DefaultEventReminder;
        var remItems = new List<(string, int)>
        {
            ("알림 없음", -1), ("정각에", 0), ("5분 전", 5), ("10분 전", 10), ("15분 전", 15), ("30분 전", 30), ("1시간 전", 60),
            ("2시간 전", 120), ("하루 전", 1440), ("이틀 전", 2880), ("일주일 전", 10080),
        };
        if (!remItems.Any(x => x.Item2 == rem)) remItems.Insert(1, (ReminderLabel(rem), rem));
        _initialReminderChoice = rem;
        _reminder = U.Combo(remItems, rem);
        root.Children.Add(U.Field("알림", _reminder, _initialReminders.Count > 1 ? $"알림 {_initialReminders.Count}개 ({string.Join(", ", _initialReminders.OrderByDescending(x => x).Select(ReminderLabel))}) — 바꾸지 않으면 그대로 둬요" : null));

        (var locHost, _location) = U.Input(local?.Location ?? google?.Location ?? "", "장소 (선택)");
        root.Children.Add(U.Field("장소", locHost));

        if (google != null || (isNew && host.Google.HasAccounts))
        {
            _description = new TextBox { Text = google?.Description ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 54, MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
            var descField = U.Field("구글 설명", _description, "구글 캘린더에 함께 저장되는 설명이에요");
            root.Children.Add(descField);
            if (isNew)
            {
                void Toggle() => descField.Visibility = (U.Selected<string>(_target) ?? "").StartsWith("g:") ? Visibility.Visible : Visibility.Collapsed;
                _target.SelectionChanged += (_, _) => Toggle();
                Toggle();
            }
        }

        _deadline = new CheckBox { Content = "마감 일정 (D-day 띠와 단계 알림에 보임)", IsChecked = local?.IsDeadline ?? _annotation?.IsDeadline ?? deadline };
        root.Children.Add(U.Field("마감", _deadline));

        _highlight = local?.Highlight ?? _annotation?.Highlight;
        _hlRow = new StackPanel { Orientation = Orientation.Horizontal };
        BuildHighlightRow();
        root.Children.Add(U.Field("형광펜", _hlRow));

        _note = new MarkupEditor(local?.Note ?? _annotation?.Note ?? "") { Height = 150 };
        root.Children.Add(U.Field("메모", _note, google != null || isNew ? "메모·형광펜은 깃털 캘린더에만 저장되고 구글에는 올라가지 않아요" : null));

        // 단추
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        if (!isNew)
        {
            if (google?.HtmlLink != null) buttons.Children.Add(U.Btn("구글에서 열기", () => AppHost.OpenUrl(google.HtmlLink)));
            if (local != null) buttons.Children.Add(U.Btn("변경 이력", () => _host.OpenHistory(0, local.Id)));
            buttons.Children.Add(U.Btn("지우기", Delete, "Danger"));
        }
        buttons.Children.Add(U.Btn("닫기", Close));
        var save = U.Btn("저장", Save, "Primary");
        buttons.Children.Add(save);
        root.Children.Add(buttons);

        if (google != null && !google.CanEdit)
        {
            foreach (var c in new Control[] { _title, _allDay, _startDate, _startTime, _endDate, _endTime, _location, _repeat, _reminder })
                c.IsEnabled = false;
            if (_description != null) _description.IsEnabled = false;
            root.Children.Insert(1, U.Sub("이 달력은 읽기만 할 수 있어요. 형광펜·메모·마감 표시만 바꿀 수 있어요."));
        }

        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        _repeat.SelectionChanged += (_, _) => UpdateRepeatInfo();
        _hasUntil.Click += (_, _) => UpdateRepeatInfo();
        _until.SelectedDateChanged += (_, _) => UpdateRepeatInfo();
        _startDate.SelectedDateChanged += (_, _) => UpdateRepeatInfo();
        UpdateRepeatInfo();
        _allDay.Checked += (_, _) => UpdateTimeEnabled();
        _allDay.Unchecked += (_, _) => UpdateTimeEnabled();
        _startDate.SelectedDateChanged += (_, _) =>
        {
            if (_endDate.SelectedDate < _startDate.SelectedDate) _endDate.SelectedDate = _startDate.SelectedDate;
            CheckOverlap();
        };
        _endDate.SelectedDateChanged += (_, _) => CheckOverlap();
        _startTime.LostFocus += (_, _) => { ShiftEnd(); CheckOverlap(); };
        _startTime.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() => { ShiftEnd(); CheckOverlap(); }));
        _endTime.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(new Action(CheckOverlap));
        _endTime.LostFocus += (_, _) => CheckOverlap();
        UpdateTimeEnabled();
        CheckOverlap();
        Loaded += (_, _) => { _title.Focus(); _title.SelectAll(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Save(); }
        };
        _lastStart = ParseTime(_startTime.Text) ?? new TimeOnly(9, 0);
    }

    private static FrameworkElement Space() => new Border { Width = 8 };

    private static string ReminderLabel(int m) =>
        m < 0 ? "알림 없음" : m == 0 ? "정각에" : m % 1440 == 0 ? $"{m / 1440}일 전" : m % 60 == 0 ? $"{m / 60}시간 전" : $"{m}분 전";

    /// <summary>고른 반복 종류로 규칙을 만듦 — 같은 종류면 기존 규칙(여러 요일·간격·빠진 날·횟수)을 이어받음</summary>
    private Recurrence? BuildRecurrence(DateOnly start)
    {
        var key = U.Selected<string>(_repeat) ?? "none";
        DateOnly? until = _hasUntil.IsChecked == true && _until.SelectedDate is DateTime u ? DateOnly.FromDateTime(u) : null;
        return RecurrencePresets.Build(key, start, _local?.Recurrence, _local != null ? DateOnly.FromDateTime(_local.Start) : null, until);
    }

    private void UpdateRepeatInfo()
    {
        try
        {
            var start = _startDate.SelectedDate is DateTime sd ? DateOnly.FromDateTime(sd) : DateOnly.FromDateTime(DateTime.Today);
            var r = BuildRecurrence(start);
            _repeatInfo.Text = r == null ? "" : "→ " + r.Describe(start);
            _repeatInfo.Visibility = r == null ? Visibility.Collapsed : Visibility.Visible;
            _hasUntil.Visibility = _until.Visibility = r == null ? Visibility.Collapsed : Visibility.Visible;
        }
        catch { _repeatInfo.Text = ""; }
    }

    private void BuildHighlightRow()
    {
        _hlRow.Children.Clear();
        foreach (var (key, name, hex) in Palette.Highlighters)
        {
            var k = key;
            _hlRow.Children.Add(U.Swatch(Theme.Hex(hex), _highlight == key, () => { _highlight = _highlight == k ? null : k; BuildHighlightRow(); }, name));
        }
        _hlRow.Children.Add(U.Btn("없음", () => { _highlight = null; BuildHighlightRow(); }, "Ghost"));
    }

    private static ComboBox TimeCombo(TimeOnly t)
    {
        var cb = new ComboBox { IsEditable = true, Width = 110, MaxDropDownHeight = 260 };
        for (int m = 0; m < 24 * 60; m += 30) cb.Items.Add($"{m / 60:00}:{m % 60:00}");
        cb.Text = t.ToString("HH:mm");
        return cb;
    }

    private TimeOnly _lastStart;

    private void ShiftEnd()
    {
        // 시작 시각을 옮기면 끝 시각도 같은 만큼 옮김
        var ns = ParseTime(_startTime.Text);
        var ne = ParseTime(_endTime.Text);
        if (ns == null || ne == null) return;
        var delta = ns.Value - _lastStart;
        if (delta != TimeSpan.Zero && _startDate.SelectedDate == _endDate.SelectedDate)
        {
            var moved = ne.Value.Add(delta);
            if (moved > ns.Value) _endTime.Text = moved.ToString("HH:mm");
            else _endTime.Text = ns.Value.AddHours(1).ToString("HH:mm");
        }
        _lastStart = ns.Value;
    }

    public static TimeOnly? ParseTime(string? s)
    {
        s = (s ?? "").Trim().Replace("시", ":").Replace("분", "").Replace(" ", "");
        bool pm = s.StartsWith("오후"), am = s.StartsWith("오전");
        s = s.Replace("오후", "").Replace("오전", "");
        if (TimeOnly.TryParseExact(s, new[] { "H:mm", "HH:mm", "H:m", "Hmm", "HHmm", "H" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            || TimeOnly.TryParse(s.TrimEnd(':'), CultureInfo.InvariantCulture, out t))
        {
            if (pm && t.Hour < 12) t = t.AddHours(12);
            if (am && t.Hour == 12) t = t.AddHours(-12);
            return t;
        }
        if (int.TryParse(s.TrimEnd(':'), out var h) && h >= 0 && h < 24) return new TimeOnly(pm && h < 12 ? h + 12 : h, 0);
        return null;
    }

    private void UpdateTimeEnabled()
    {
        bool timed = _allDay.IsChecked != true;
        _startTime.Visibility = _endTime.Visibility = timed ? Visibility.Visible : Visibility.Collapsed;
        CheckOverlap();
    }

    private (DateTime Start, DateTime End, bool AllDay)? ReadTimes()
    {
        if (_startDate.SelectedDate is not DateTime sd || _endDate.SelectedDate is not DateTime ed) return null;
        bool allDay = _allDay.IsChecked == true;
        if (allDay) return (sd.Date, ed.Date.AddDays(1), true);
        var st = ParseTime(_startTime.Text);
        var et = ParseTime(_endTime.Text);
        if (st == null || et == null) return null;
        var s = DateTime.SpecifyKind(sd.Date + st.Value.ToTimeSpan(), DateTimeKind.Unspecified);
        var e = DateTime.SpecifyKind(ed.Date + et.Value.ToTimeSpan(), DateTimeKind.Unspecified);
        if (e <= s) e = s.AddHours(1);
        return (s, e, false);
    }

    private void CheckOverlap()
    {
        try
        {
            var t = ReadTimes();
            if (t == null || t.Value.AllDay) { _overlap.Text = ""; return; }
            var exceptRef = _local?.Id ?? _google?.Key;
            var hits = _host.View.FindOverlaps(t.Value.Start, t.Value.End, exceptRef);
            _overlap.Text = hits.Count == 0 ? "" : "⚠ 시간이 겹쳐요: " + string.Join(", ", hits.Take(3)) + (hits.Count > 3 ? $" 외 {hits.Count - 3}개" : "");
        }
        catch { _overlap.Text = ""; }
    }

    private List<int> ReadReminders()
    {
        int m = U.Selected<int>(_reminder);
        // 바꾸지 않았으면 원래 알림(여러 개일 수 있음)을 그대로 둠
        if (m == _initialReminderChoice && (_local != null || _google != null)) return _initialReminders.ToList();
        return m < 0 ? new List<int>() : new List<int> { m };
    }

    private void Save()
    {
        var times = ReadTimes();
        if (times == null) { MessageBox.Show(this, "날짜와 시각을 확인해 주세요 (예: 09:30)", "깃털 캘린더"); return; }
        var title = _title.Text.Trim();
        if (title.Length == 0) title = "새 일정";
        var (start, end, allDay) = times.Value;
        var target = U.Selected<string>(_target) ?? "cat:" + CategoryItem.Personal;
        var rec = BuildRecurrence(DateOnly.FromDateTime(start));
        var note = _note.GetMarkup();

        if (_google != null) { SaveGoogleExisting(title, start, end, allDay, rec, note); return; }
        if (target.StartsWith("g:")) { SaveGoogleNew(target[2..], title, start, end, allDay, rec, note); return; }

        var catId = target[4..];
        _host.Settings.LastEventTarget = target;
        _host.SaveSettings();
        if (_local != null && _occurrence != null && _local.Recurrence is { IsNone: false })
        {
            var choice = MessageBox.Show(this, "반복 일정이에요.\n\n[예] 이 날만 바꾸기\n[아니요] 반복 전체 바꾸기", "깃털 캘린더",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (choice == MessageBoxResult.Cancel) return;
            if (choice == MessageBoxResult.Yes)
            {
                // 이 날을 반복에서 빼고, 따로 한 건 만듦
                var series = (EventItem)_local.Clone();
                series.Recurrence = series.Recurrence!.Clone();
                series.Recurrence.Exceptions ??= new();
                series.Recurrence.Exceptions.Add(_occurrence.Value);
                _host.Store.Save(series);
                var single = new EventItem();
                Fill(single, title, start, end, allDay, null, note, catId);
                _host.Store.Save(single);
                Done(single.Title, start);
                return;
            }
            // 전체: 시작 날짜는 원래 시리즈 시작으로 두고 시각·길이만 반영
            var origStart = DateOnly.FromDateTime(_local.Start);
            var shift = DateOnly.FromDateTime(start).DayNumber - _occurrence.Value.DayNumber;
            var newStartDate = origStart.AddDays(shift);
            var dur = end - start;
            start = newStartDate.ToDateTime(TimeOnly.FromDateTime(start));
            end = start + dur;
            rec = BuildRecurrence(newStartDate);
        }
        var item = _local != null ? (EventItem)_local.Clone() : new EventItem();
        Fill(item, title, start, end, allDay, rec, note, catId);
        _host.Store.Save(item);
        Done(item.Title, start);
    }

    private void Fill(EventItem item, string title, DateTime start, DateTime end, bool allDay, Recurrence? rec, string note, string catId)
    {
        item.Title = title;
        item.Start = start;
        item.End = end;
        item.AllDay = allDay;
        item.Recurrence = rec;
        item.Location = string.IsNullOrWhiteSpace(_location.Text) ? null : _location.Text.Trim();
        item.Note = string.IsNullOrWhiteSpace(note) ? null : note;
        item.Reminders = ReadReminders();
        item.IsDeadline = _deadline.IsChecked == true;
        item.Highlight = _highlight;
        item.CategoryId = catId;
    }

    private void Done(string title, DateTime start)
    {
        _host.Calendar?.GoTo(DateOnly.FromDateTime(start));
        Close();
    }

    private void SaveAnnotation(string googleKey, string title, DateTime start, string note)
    {
        var id = AnnotationItem.IdFor(googleKey);
        var existing = _host.Store.Get<AnnotationItem>(id);
        bool want = _highlight != null || !string.IsNullOrWhiteSpace(note) || _deadline.IsChecked == true;
        if (!want)
        {
            if (existing != null) _host.Store.Delete(id);
            return;
        }
        var a = existing != null ? (AnnotationItem)existing.Clone() : new AnnotationItem { Id = id, GoogleKey = googleKey };
        a.Highlight = _highlight;
        a.Note = string.IsNullOrWhiteSpace(note) ? null : note;
        a.IsDeadline = _deadline.IsChecked == true;
        a.CachedTitle = title;
        a.CachedDate = DateOnly.FromDateTime(start);
        _host.Store.Save(a);
    }

    private GoogleEventDraft Draft(string title, DateTime start, DateTime end, bool allDay, Recurrence? rec) => new()
    {
        Summary = title, Start = start, End = end, AllDay = allDay, Recurrence = rec,
        Location = string.IsNullOrWhiteSpace(_location.Text) ? null : _location.Text.Trim(),
        Description = _description?.Text, Reminders = ReadReminders(), ColorId = _google?.ColorId,
    };

    private async void SaveGoogleExisting(string title, DateTime start, DateTime end, bool allDay, Recurrence? rec, string note)
    {
        var g = _google!;
        SaveAnnotation(g.Key, title, start, note);
        if (g.CanEdit)
        {
            bool includeRec = g.RecurringEventId == null && (U.Selected<string>(_repeat) ?? "none") != "none";
            try { await _host.Google.UpdateAsync(g, Draft(title, start, end, allDay, rec), includeRec, CancellationToken.None); }
            catch (Exception ex) { Diagnostics.Log("google update: " + ex.Message); }
        }
        Done(title, start);
    }

    private async void SaveGoogleNew(string target, string title, DateTime start, DateTime end, bool allDay, Recurrence? rec, string note)
    {
        int bar = target.IndexOf('|');
        var account = target[..bar];
        var calId = target[(bar + 1)..];
        _host.Settings.LastEventTarget = "g:" + target;
        _host.SaveSettings();
        try
        {
            var created = await _host.Google.CreateAsync(account, calId, Draft(title, start, end, allDay, rec), CancellationToken.None);
            if (created != null && (_highlight != null || !string.IsNullOrWhiteSpace(note) || _deadline.IsChecked == true))
            {
                if (created.Pending) _host.Toast("구글에 올릴 준비가 됐어요", "인터넷이 연결되면 올라가요. 형광펜·메모는 올라간 뒤 다시 달아 주세요.", null);
                else SaveAnnotation(created.Key, title, start, note);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "깃털 캘린더");
            return;
        }
        Done(title, start);
    }

    private async void Delete()
    {
        if (_google != null)
        {
            if (!_google.CanEdit) { MessageBox.Show(this, "읽기만 할 수 있는 달력이라 지울 수 없어요", "깃털 캘린더"); return; }
            if (MessageBox.Show(this, $"구글 캘린더에서 '{_google.Summary}' 일정을 지울까요?\n(구글 휴지통에서 30일 안에 되살릴 수 있어요)", "깃털 캘린더", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            try { await _host.Google.DeleteAsync(_google, CancellationToken.None); }
            catch (Exception ex) { Diagnostics.Log("google delete: " + ex.Message); }
            var an = _host.Store.Get<AnnotationItem>(AnnotationItem.IdFor(_google.Key));
            if (an != null) _host.Store.Delete(an.Id);
            Close();
            return;
        }
        if (_local == null) return;
        if (_occurrence != null && _local.Recurrence is { IsNone: false })
        {
            var choice = MessageBox.Show(this, "반복 일정이에요.\n\n[예] 이 날만 지우기\n[아니요] 반복 전체 지우기 (휴지통으로)", "깃털 캘린더",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (choice == MessageBoxResult.Cancel) return;
            if (choice == MessageBoxResult.Yes)
            {
                var series = (EventItem)_local.Clone();
                series.Recurrence = series.Recurrence!.Clone();
                series.Recurrence.Exceptions ??= new();
                series.Recurrence.Exceptions.Add(_occurrence.Value);
                _host.Store.Save(series);
                Close();
                return;
            }
        }
        _host.Store.Delete(_local.Id);
        var id = _local.Id;
        _host.Toast("일정을 휴지통으로 옮겼어요", $"'{_local.Title}' — 눌러서 되돌리기", () => _host.Store.Restore(id));
        Close();
    }
}
