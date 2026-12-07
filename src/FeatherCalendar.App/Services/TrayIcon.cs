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

    private static readonly Dictionary<string, System.Drawing.Image?> Icons = new();

    /// <summary>토스페이스 그림을 메뉴 그림으로 (처음 한 번만 읽음)</summary>
    private static System.Drawing.Image? Icon(string name)
    {
        if (Icons.TryGetValue(name, out var hit)) return hit;
        System.Drawing.Image? img = null;
        try
        {
            var info = Application.GetResourceStream(new Uri($"pack://application:,,,/FeatherCalendar;component/res/emoji/{name}.png", UriKind.Absolute));
            if (info != null)
            {
                using var src = new System.Drawing.Bitmap(info.Stream);
                var bmp = new System.Drawing.Bitmap(20, 20);
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, 20, 20);
                }
                img = bmp;
            }
        }
        catch (Exception ex) { Diagnostics.Log("tray icon: " + ex.Message); }
        Icons[name] = img;
        return img;
    }

    public void Rebuild()
    {
        var m = new WinForms.ContextMenuStrip { Font = new System.Drawing.Font("Malgun Gothic", 9.5f), ImageScalingSize = new System.Drawing.Size(20, 20) };
        var s = _host.Settings;
        void Add(string emoji, string text, Action a, bool check = false)
        {
            var it = new WinForms.ToolStripMenuItem(text) { Checked = check, Image = Icon(emoji), Padding = new System.Windows.Forms.Padding(2, 3, 2, 3) };
            it.Click += (_, _) => _host.Dispatcher.BeginInvoke(a);
            m.Items.Add(it);
        }
        Add(Emo.Spiral, "달력 보기 (오늘로)", _host.ShowCalendarToday);
        Add(Emo.Feather, $"빠른 입력\t{s.Hotkeys.QuickAdd}", () => _host.OpenQuickAdd());
        Add(Emo.Search, $"검색\t{s.Hotkeys.Search}", () => _host.OpenSearch());
        Add(Emo.Memo, $"새 메모지\t{s.Hotkeys.NewNote}", () => _host.Notes.NewNote());
        m.Items.Add(new WinForms.ToolStripSeparator());
        Add(s.Mode == WidgetMode.Big ? Emo.Phone : Emo.Desktop, s.Mode == WidgetMode.Big ? "작은 위젯으로 바꾸기" : "큰 달력으로 바꾸기", _host.ToggleMode);
        Add(Emo.Monkey, "가림 모드", () => _host.SetPrivacy(!_host.Settings.PrivacyOn), s.PrivacyOn);
        Add(Emo.Pushpin, "메모지 모두 보이기", () => _host.Notes.ShowAll());
        Add(Emo.Cloud, "지금 동기화", () => _host.Sync.Trigger(0));
        m.Items.Add(new WinForms.ToolStripSeparator());
        Add(Emo.Clock, "변경 이력·휴지통", () => _host.OpenHistory(0));
        Add(Emo.Bulb, "쓰는 법·단축키", _host.ShowTips);
        Add(Emo.Gear, "설정", () => _host.OpenSettings(null));
        m.Items.Add(new WinForms.ToolStripSeparator());
        Add(Emo.Wave, "끝내기", _host.Quit);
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
