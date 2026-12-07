using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>할 일 만들기·고치기 (반복·이월·마감·알림 시각·파일)</summary>
internal sealed class TodoEditorWindow : FeatherWindow
{
    private readonly AppHost _host;
    private readonly TodoItem? _item;
    private readonly TextBox _title;
    private readonly CheckBox _hasDate;
    private readonly DatePicker _date;
    private readonly CheckBox _hasTime;
    private readonly ComboBox _time;
    private readonly ComboBox _repeat;
    private readonly CheckBox _carry;
    private readonly CheckBox _deadline;
    private readonly ComboBox _category;
    private readonly TextBox _file;
    private readonly MarkupEditor _note;

    public static void ShowNew(AppHost host, DateOnly? date, string? title = null, bool deadline = false) =>
        new TodoEditorWindow(host, null, date, title, deadline).ShowAndFocus();

    public static void ShowEdit(AppHost host, TodoItem item) =>
        new TodoEditorWindow(host, item, item.Date, null, false).ShowAndFocus();

    private TodoEditorWindow(AppHost host, TodoItem? item, DateOnly? date, string? title, bool deadline)
        : base(item == null ? "새 할 일" : "할 일 고치기", 520, 640)
    {
        _host = host;
        _item = item;
        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        (var th, _title) = U.Input(item?.Title ?? title ?? "", "할 일");
        _title.FontSize = 16;
        root.Children.Add(th);
        root.Children.Add(new Border { Height = 10 });

        _hasDate = new CheckBox { Content = "날짜 정하기", IsChecked = (item?.Date ?? date) != null, Margin = new Thickness(0, 0, 10, 0) };
        _date = new DatePicker { SelectedDate = (item?.Date ?? date ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue), Width = 150 };
        root.Children.Add(U.Field("날짜", U.H(_hasDate, _date), "날짜를 안 정하면 오늘 할 일 목록에 계속 보여요"));

        _hasTime = new CheckBox { Content = "이 시각에 알림", IsChecked = item?.Time != null, Margin = new Thickness(0, 0, 10, 0) };
        _time = new ComboBox { IsEditable = true, Width = 110 };
        for (int m = 0; m < 24 * 60; m += 30) _time.Items.Add($"{m / 60:00}:{m % 60:00}");
        _time.Text = (item?.Time ?? new TimeOnly(9, 0)).ToString("HH:mm");
        root.Children.Add(U.Field("알림", U.H(_hasTime, _time)));

        string key = item?.Recurrence?.Kind switch
        {
            RepeatKind.Daily => "daily",
            RepeatKind.Weekdays => "weekdays",
            RepeatKind.Weekly => item!.Recurrence!.Interval == 2 ? "biweekly" : "weekly",
            RepeatKind.Monthly => item!.Recurrence!.MonthDay == -1 ? "monthly-last" : "monthly",
            RepeatKind.Yearly => "yearly",
            RepeatKind.LunarYearly => "lunar",
            _ => "none",
        };
        _repeat = U.Combo(new List<(string, string)>
        {
            ("반복 안 함", "none"), ("매일", "daily"), ("평일마다", "weekdays"), ("매주 같은 요일", "weekly"), ("격주", "biweekly"),
            ("매월 같은 날짜", "monthly"), ("매월 말일", "monthly-last"), ("매년", "yearly"), ("매년 음력 같은 날", "lunar"),
        }, key);
        root.Children.Add(U.Field("반복", _repeat, "반복 할 일은 날마다 따로 완료해요 (예: 매주 월요일 주간보고)"));

        _carry = new CheckBox { Content = "못 끝내면 다음 날로 넘기기 (오늘 칸에 '↪ N일째'로 보임)", IsChecked = item?.CarryOver ?? true };
        root.Children.Add(U.Field("이월", _carry));
        _deadline = new CheckBox { Content = "마감 (D-day 띠와 D-7·D-3·D-1 알림)", IsChecked = item?.IsDeadline ?? deadline };
        root.Children.Add(U.Field("마감", _deadline));

        var cats = host.Store.Live<CategoryItem>().OrderBy(c => c.Order).Select(c => (c.Name, c.Id)).ToList();
        _category = U.Combo(cats, item?.CategoryId ?? host.Settings.DefaultCategoryId);
        root.Children.Add(U.Field("분류", _category));

        _file = new TextBox { Text = item?.FilePath ?? "", IsReadOnly = true, Width = 260 };
        var fileRow = U.H(_file, U.Btn("고르기", PickFile, "Ghost"), U.Btn("열기", () => { if (_file.Text.Length > 0) AppHost.OpenUrl(_file.Text); }, "Ghost"), U.Btn("빼기", () => _file.Text = "", "Ghost"));
        root.Children.Add(U.Field("파일", fileRow, "달력 칸에 파일을 끌어다 놓아도 할 일이 생겨요"));

        _note = new MarkupEditor(item?.Note ?? "") { Height = 130 };
        root.Children.Add(U.Field("메모", _note));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        if (item != null)
        {
            buttons.Children.Add(U.Btn("변경 이력", () => _host.OpenHistory(0, item.Id)));
            buttons.Children.Add(U.Btn("지우기", Delete, "Danger"));
        }
        buttons.Children.Add(U.Btn("닫기", Close));
        buttons.Children.Add(U.Btn("저장", Save, "Primary"));
        root.Children.Add(buttons);
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Loaded += (_, _) => { _title.Focus(); _title.SelectAll(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Save(); } };
    }

    private void PickFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "할 일에 붙일 파일" };
        if (dlg.ShowDialog(this) == true) _file.Text = dlg.FileName;
    }

    private void Save()
    {
        var t = _item != null ? (TodoItem)_item.Clone() : new TodoItem();
        t.Title = _title.Text.Trim().Length == 0 ? "할 일" : _title.Text.Trim();
        t.Date = _hasDate.IsChecked == true && _date.SelectedDate is DateTime d ? DateOnly.FromDateTime(d) : null;
        t.Time = _hasTime.IsChecked == true ? EventEditorWindow.ParseTime(_time.Text) : null;
        var key = U.Selected<string>(_repeat) ?? "none";
        var start = t.Date ?? DateOnly.FromDateTime(DateTime.Today);
        if (key != "none" && t.Date == null) t.Date = start;
        t.Recurrence = key switch
        {
            "daily" => new Recurrence { Kind = RepeatKind.Daily },
            "weekdays" => new Recurrence { Kind = RepeatKind.Weekdays },
            "weekly" => new Recurrence { Kind = RepeatKind.Weekly, Days = new() { start.DayOfWeek } },
            "biweekly" => new Recurrence { Kind = RepeatKind.Weekly, Interval = 2, Days = new() { start.DayOfWeek } },
            "monthly" => new Recurrence { Kind = RepeatKind.Monthly },
            "monthly-last" => new Recurrence { Kind = RepeatKind.Monthly, MonthDay = -1 },
            "yearly" => new Recurrence { Kind = RepeatKind.Yearly },
            "lunar" => new Recurrence { Kind = RepeatKind.LunarYearly },
            _ => null,
        };
        t.CarryOver = _carry.IsChecked == true;
        t.IsDeadline = _deadline.IsChecked == true;
        t.CategoryId = U.Selected<string>(_category);
        t.FilePath = _file.Text.Length > 0 ? _file.Text : null;
        var note = _note.GetMarkup();
        t.Note = string.IsNullOrWhiteSpace(note) ? null : note;
        if (_item == null && t.Order == 0) t.Order = DateTime.UtcNow.Ticks / 1e7;
        _host.Store.Save(t);
        if (t.Date is DateOnly dd) _host.Calendar?.GoTo(dd);
        Close();
    }

    private void Delete()
    {
        if (_item == null) return;
        _host.Store.Delete(_item.Id);
        var id = _item.Id;
        _host.Toast("할 일을 휴지통으로 옮겼어요", $"'{_item.Title}' — 눌러서 되돌리기", () => _host.Store.Restore(id));
        Close();
    }
}
