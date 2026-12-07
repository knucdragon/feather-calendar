using System.Windows.Interop;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using FeatherCalendar.App.Native;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>바탕화면 메모지. 형광펜·체크 상자가 되고, 쓰는 동안 저장하며 다른 기기에도 동기화됨</summary>
internal sealed class NoteWindow : Window
{
    private readonly AppHost _host;
    private NoteItem _note;
    private readonly MarkupEditor _editor;
    private readonly DispatcherTimer _saveTimer;
    private readonly Border _card;
    private readonly Grid _privacyCover;
    private bool _dirty;

    public string NoteId => _note.Id;

    public NoteWindow(AppHost host, NoteItem note)
    {
        _host = host;
        _note = note;
        Title = "깃털 메모지";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        FontFamily = Theme.Body;
        MinWidth = 180;
        MinHeight = 120;

        var place = host.Settings.Notes.TryGetValue(note.Id, out var p) ? p : new NotePlacement();
        Width = place.W;
        Height = place.H;
        if (!double.IsNaN(place.X))
        {
            // 모니터 구성이 바뀌어 화면 밖에 놓이지 않게 (가상 화면 안으로)
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
            double vr = vl + SystemParameters.VirtualScreenWidth, vb = vt + SystemParameters.VirtualScreenHeight;
            Left = Math.Clamp(place.X, vl, Math.Max(vl, vr - 80));
            Top = Math.Clamp(place.Y, vt, Math.Max(vt, vb - 60));
            WindowStartupLocation = WindowStartupLocation.Manual;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            int n = host.Settings.Notes.Count;
            Left = wa.Right - Width - 300 - (n % 5) * 24;
            Top = wa.Top + 120 + (n % 5) * 24;
            WindowStartupLocation = WindowStartupLocation.Manual;
        }

        bool dark = note.Color == "dark";
        var fg = dark ? Brushes.White : Theme.Brush(Theme.Ink);
        _editor = new MarkupEditor(note.Text, compact: true, foreground: fg, showToolbar: false);
        _editor.Changed += () => { _dirty = true; _saveTimer.Stop(); _saveTimer.Start(); };
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveText(); };

        // 머리줄 (끌어서 옮기기)
        var head = new DockPanel { Background = Brushes.Transparent, Height = 26, Cursor = Cursors.SizeAll };
        var menuBtn = U.Icon("⋯", ShowMenu, "메모지 메뉴", 14);
        var addBtn = U.Icon("＋", () => _host.Notes.NewNote(), "새 메모지", 14);
        var hideBtn = U.Icon("–", HideNote, "숨기기 (트레이 메뉴 '메모지 모두 보이기'로 다시 보임)", 14);
        foreach (var b in new[] { hideBtn, menuBtn, addBtn }) { DockPanel.SetDock(b, Dock.Right); head.Children.Add(b); }
        foreach (var b in new[] { hideBtn, menuBtn, addBtn })
            if (b.Content is TextBlock tb) tb.Foreground = dark ? Brushes.White : Theme.Brush(Theme.Sub);
        head.Children.Add(new TextBlock());
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { ToggleCollapse(); return; }
            try { DragMove(); } catch { }
            SavePlacement();
        };

        var toolbar = _editor.Toolbar;
        toolbar.Margin = new Thickness(0, 4, 0, 0);
        toolbar.Visibility = Visibility.Collapsed;

        // 꾸미기 도구 줄은 메모지 아래쪽에 (글을 쓸 때만 보임)
        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        DockPanel.SetDock(toolbar, Dock.Bottom);
        dock.Children.Add(toolbar);
        dock.Children.Add(_editor);

        _privacyCover = new Grid { Visibility = Visibility.Collapsed, Background = Theme.Brush(Palette.NoteHex(note.Color)) };
        _privacyCover.Children.Add(new TextBlock { Text = "🔒", FontSize = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.5 });

        var layers = new Grid();
        layers.Children.Add(dock);
        layers.Children.Add(_privacyCover);

        _card = new Border
        {
            Background = Theme.Brush(Palette.NoteHex(note.Color)), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 2, 8, 10), Margin = new Thickness(8), Effect = Theme.Shadow(16, 3, 0.18), Child = layers,
        };
        Content = _card;

        _editor.Box.GotKeyboardFocus += (_, _) => { toolbar.Visibility = Visibility.Visible; DesktopPinner.AllowFront(this, true); };
        _editor.Box.LostKeyboardFocus += (_, _) => toolbar.Visibility = toolbar.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
        Deactivated += (_, _) =>
        {
            toolbar.Visibility = Visibility.Collapsed;
            if (_dirty) SaveText();
            DesktopPinner.AllowFront(this, false);
        };
        SourceInitialized += (_, _) => DesktopPinner.Pin(this, noActivate: false);
        SizeChanged += (_, _) => { if (IsLoaded) SavePlacementSoon(); };
        LocationChanged += (_, _) => { if (IsLoaded) SavePlacementSoon(); };
        Closing += (_, _) => { if (_dirty) SaveText(); };
        if (place.Collapsed) Dispatcher.BeginInvoke(new Action(() => ApplyCollapse(true)));
        ApplyPrivacy(host.PrivacyActive);
    }

    private double _expandedHeight;
    private bool _collapsed;

    private void ToggleCollapse() => ApplyCollapse(!_collapsed);

    private void ApplyCollapse(bool collapse)
    {
        _collapsed = collapse;
        if (collapse) { _expandedHeight = Height; _editor.Visibility = Visibility.Collapsed; Height = 52; }
        else { _editor.Visibility = Visibility.Visible; Height = Math.Max(120, _expandedHeight > 0 ? _expandedHeight : 220); }
        if (!_host.Settings.Notes.TryGetValue(_note.Id, out var p))
            _host.Settings.Notes[_note.Id] = p = new NotePlacement { X = Left, Y = Top, W = Width, H = collapse ? _expandedHeight : Height };
        p.Collapsed = collapse;
        _host.SaveSettings();
    }

    public void ApplyPrivacy(bool on) => _privacyCover.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>바로 글을 쓸 수 있게 입력칸에 커서</summary>
    public void FocusEditor()
    {
        DesktopPinner.AllowFront(this, true);
        Activate();
        _editor.Box.Focus();
        Keyboard.Focus(_editor.Box);
    }

    /// <summary>다른 기기에서 바뀐 내용 반영 (쓰는 중이 아니면)</summary>
    public void UpdateFrom(NoteItem n)
    {
        bool colorChanged = n.Color != _note.Color;
        _note = n;
        if (!_editor.Box.IsKeyboardFocusWithin && !_dirty) _editor.Load(n.Text);
        if (colorChanged)
        {
            _card.Background = Theme.Brush(Palette.NoteHex(n.Color));
            _privacyCover.Background = _card.Background;
        }
    }

    private void SaveText()
    {
        _dirty = false;
        var text = _editor.GetMarkup();
        var cur = _host.Store.Get<NoteItem>(_note.Id);
        if (cur == null) return;
        if (cur.Text == text) return;
        var copy = (NoteItem)cur.Clone();
        copy.Text = text;
        _host.Store.Save(copy);
        _note = copy;
    }

    private DispatcherTimer? _placeTimer;

    private void SavePlacementSoon()
    {
        _placeTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _placeTimer.Stop();
        _placeTimer.Tick -= PlaceTick;
        _placeTimer.Tick += PlaceTick;
        _placeTimer.Start();
    }

    private void PlaceTick(object? sender, EventArgs e)
    {
        _placeTimer?.Stop();
        SavePlacement();
    }

    private void SavePlacement()
    {
        if (!_host.Settings.Notes.TryGetValue(_note.Id, out var p)) _host.Settings.Notes[_note.Id] = p = new NotePlacement();
        p.X = Left; p.Y = Top;
        if (!_collapsed) { p.W = Width; p.H = Height; }
        _host.SaveSettings();
    }

    private void HideNote()
    {
        if (_dirty) SaveText();
        if (_host.Settings.Notes.TryGetValue(_note.Id, out var p)) p.Hidden = true;
        _host.SaveSettings();
        Tag = "hidden";
        Hide();
    }

    private void ShowMenu()
    {
        var menu = new ContextMenu();
        var colors = new MenuItem { Header = "색 바꾸기" };
        foreach (var (key, name, hex) in Palette.NoteColors)
        {
            var k = key;
            var mi = new MenuItem { Header = name, Icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = Theme.Brush(hex), BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(1) } };
            mi.Click += (_, _) =>
            {
                var cur = _host.Store.Get<NoteItem>(_note.Id);
                if (cur == null) return;
                var c = (NoteItem)cur.Clone();
                c.Color = k;
                _host.Store.Save(c);
                _host.Notes.Recreate(c.Id);
            };
            colors.Items.Add(mi);
        }
        menu.Items.Add(colors);
        var fmt = new MenuItem { Header = "꾸미기 도구 보이기" };
        fmt.Click += (_, _) => { _editor.Toolbar.Visibility = Visibility.Visible; _editor.Box.Focus(); };
        menu.Items.Add(fmt);
        var fold = new MenuItem { Header = _collapsed ? "펼치기" : "접기 (머리줄 두 번 눌러도 됨)" };
        fold.Click += (_, _) => ToggleCollapse();
        menu.Items.Add(fold);
        var hist = new MenuItem { Header = "변경 이력 (이전 내용으로 되돌리기)" };
        hist.Click += (_, _) => _host.OpenHistory(0, _note.Id);
        menu.Items.Add(hist);
        menu.Items.Add(new Separator());
        var del = new MenuItem { Header = "휴지통으로 (30일 안에 되살릴 수 있음)", Foreground = Theme.Brush(Theme.Holiday) };
        del.Click += (_, _) =>
        {
            if (_dirty) SaveText();
            _host.Store.Delete(_note.Id);
            _host.Toast("메모지를 휴지통으로 옮겼어요", "되돌리려면 눌러 주세요", () => { _host.Store.Restore(_note.Id); });
        };
        menu.Items.Add(del);
        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }
}

/// <summary>메모지 창들 관리 (저장소의 메모지와 화면을 맞춤)</summary>
internal sealed class NoteManager
{
    private readonly AppHost _host;
    private readonly Dictionary<string, NoteWindow> _windows = new();

    public NoteManager(AppHost host) { _host = host; }

    public void Sync()
    {
        var notes = _host.Settings.ShowNotes
            ? _host.Store.Live<NoteItem>().Where(n => _host.Settings.IsCategoryVisible(n.CategoryId)).ToDictionary(n => n.Id)
            : new Dictionary<string, NoteItem>();
        foreach (var id in _windows.Keys.Where(id => !notes.ContainsKey(id)).ToList())
        {
            _windows[id].Close();
            _windows.Remove(id);
        }
        foreach (var n in notes.Values)
        {
            bool hidden = _host.Settings.Notes.TryGetValue(n.Id, out var p) && p.Hidden;
            if (_windows.TryGetValue(n.Id, out var w)) { w.UpdateFrom(n); continue; }
            if (hidden) continue;
            var nw = new NoteWindow(_host, n);
            _windows[n.Id] = nw;
            nw.Show();
        }
    }

    public void NewNote()
    {
        var n = new NoteItem { Text = "", Color = "yellow", CategoryId = _host.Settings.DefaultCategoryId };
        _host.Store.Save(n);
        if (!_host.Settings.ShowNotes) { _host.Settings.ShowNotes = true; _host.SaveSettings(); }
        Sync();
        if (_windows.TryGetValue(n.Id, out var w))
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(w.FocusEditor), DispatcherPriority.Input);
    }

    public void ShowAll()
    {
        foreach (var p in _host.Settings.Notes.Values) p.Hidden = false;
        if (!_host.Settings.ShowNotes) _host.Settings.ShowNotes = true;
        _host.SaveSettings();
        foreach (var w in _windows.Values) { w.Tag = null; w.Show(); }
        Sync();
    }

    public void Focus(string id)
    {
        if (_host.Settings.Notes.TryGetValue(id, out var p) && p.Hidden) { p.Hidden = false; _host.SaveSettings(); }
        Sync();
        if (_windows.TryGetValue(id, out var w)) { w.Tag = null; w.Show(); w.Activate(); }
    }

    public void Recreate(string id)
    {
        if (_windows.TryGetValue(id, out var w)) { w.Close(); _windows.Remove(id); }
        Sync();
    }

    public void ApplyPrivacy(bool on)
    {
        foreach (var w in _windows.Values) w.ApplyPrivacy(on);
    }

    public void CloseAll()
    {
        foreach (var w in _windows.Values.ToList()) w.Close();
        _windows.Clear();
    }
}
