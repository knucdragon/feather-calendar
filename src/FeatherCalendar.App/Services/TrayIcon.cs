using WinForms = System.Windows.Forms;

namespace FeatherCalendar.App.Services;

/// <summary>알림 영역 아이콘과 메뉴</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly AppHost _host;

    public TrayIcon(AppHost host)
    {
        _host = host;
        System.Drawing.Icon? ico = null;
        try { if (Environment.ProcessPath is string p) ico = System.Drawing.Icon.ExtractAssociatedIcon(p); } catch { }
        _icon = new WinForms.NotifyIcon
        {
            Icon = ico ?? System.Drawing.SystemIcons.Application,
            Text = "깃털 캘린더",
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) _host.Dispatcher.BeginInvoke(new Action(_host.ShowCalendarToday));
        };
        Rebuild();
    }

    public void Rebuild()
    {
        var m = new WinForms.ContextMenuStrip { Font = new System.Drawing.Font("Malgun Gothic", 9.5f) };
        var s = _host.Settings;
        void Add(string text, Action a, bool check = false)
        {
            var it = new WinForms.ToolStripMenuItem(text) { Checked = check };
            it.Click += (_, _) => _host.Dispatcher.BeginInvoke(a);
            m.Items.Add(it);
        }
        Add("달력 보기 (오늘로)", _host.ShowCalendarToday);
        Add($"빠른 입력\t{s.Hotkeys.QuickAdd}", () => _host.OpenQuickAdd());
        Add($"검색\t{s.Hotkeys.Search}", () => _host.OpenSearch());
        Add($"새 메모지\t{s.Hotkeys.NewNote}", () => _host.Notes.NewNote());
        m.Items.Add(new WinForms.ToolStripSeparator());
        Add(s.Mode == WidgetMode.Big ? "작은 위젯으로 바꾸기" : "큰 달력으로 바꾸기", _host.ToggleMode);
        Add("가림 모드", () => _host.SetPrivacy(!_host.Settings.PrivacyOn), s.PrivacyOn);
        Add("메모지 모두 보이기", () => _host.Notes.ShowAll());
        Add("지금 동기화", () => _host.Sync.Trigger(0));
        m.Items.Add(new WinForms.ToolStripSeparator());
        Add("변경 이력·휴지통", () => _host.OpenHistory(0));
        Add("설정", () => _host.OpenSettings(null));
        m.Items.Add(new WinForms.ToolStripSeparator());
        Add("끝내기", _host.Quit);
        var old = _icon.ContextMenuStrip;
        _icon.ContextMenuStrip = m;
        old?.Dispose();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
