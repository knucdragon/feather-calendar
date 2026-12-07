using System.Windows.Threading;
using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>통합 검색 — 일정·할 일·메모·메모지·구글 일정 (초성 검색: ㅈㄱㅂㄱ → 주간보고)</summary>
internal sealed class SearchWindow : FeatherWindow
{
    private static SearchWindow? _open;
    private readonly AppHost _host;
    private readonly TextBox _box;
    private readonly ListBox _list;
    private readonly TextBlock _count;
    private readonly ContentControl _empty = new() { Focusable = false };
    private readonly DispatcherTimer _timer;
    private List<SearchHit> _hits = new();

    public static void Open(AppHost host)
    {
        if (_open != null) { _open.ShowAndFocus(); _open._box.SelectAll(); return; }
        _open = new SearchWindow(host);
        _open.ShowAndFocus();
    }

    private SearchWindow(AppHost host) : base("검색", 640, 600, Emo.Search)
    {
        _host = host;
        var root = new DockPanel();
        (var bh, _box) = U.Input("", "무엇을 찾을까요?  (초성도 돼요: ㅈㄱㅂㄱ)");
        _box.FontSize = 16;
        _box.Padding = new Thickness(40, 10, 12, 10);
        var icon = Emo.Img(Emo.Search, 18);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(14, 0, 0, 0);
        icon.IsHitTestVisible = false;
        bh.Children.Add(icon);
        DockPanel.SetDock(bh, Dock.Top);
        root.Children.Add(bh);
        _count = U.Sub("", 12);
        _count.Margin = new Thickness(6, 10, 0, 6);
        DockPanel.SetDock(_count, Dock.Top);
        root.Children.Add(_count);
        _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        var layers = new Grid();
        layers.Children.Add(_list);
        layers.Children.Add(_empty);
        root.Children.Add(layers);
        SetBody(root, false, new Thickness(18, 2, 18, 14));

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        _timer.Tick += (_, _) => { _timer.Stop(); Run(); };
        _box.TextChanged += (_, _) => { _timer.Stop(); _timer.Start(); };
        _box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && _list.Items.Count > 0) { _list.SelectedIndex = 0; (_list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus(); e.Handled = true; }
            else if (e.Key == Key.Enter && _hits.Count > 0) { e.Handled = true; OpenHit(_hits[0]); }
        };
        _list.KeyDown += (_, e) => { if (e.Key == Key.Enter && _list.SelectedIndex >= 0) OpenHit(_hits[_list.SelectedIndex]); };
        Closed += (_, _) => _open = null;
        Loaded += (_, _) => { _box.Focus(); Run(); };
    }

    private static (string Emoji, Color Color) KindLook(SearchHit h) =>
        h.IsNote ? (Emo.Pushpin, Theme.Feather)
        : h.Kind.Contains("마감") ? (Emo.Alarm, Theme.Holiday)
        : h.Kind.Contains("할 일") ? (Emo.Check, Theme.Ok)
        : h.Kind.Contains("메모") ? (Emo.Memo, Theme.Warn)
        : h.IsGoogle ? (Emo.Calendar, Theme.Hex("#4285F4"))
        : (Emo.Calendar, Theme.Accent);

    private void Run()
    {
        var q = _box.Text;
        _hits = string.IsNullOrWhiteSpace(q) ? new List<SearchHit>() : SearchEngine.Search(q, _host.Store, _host.Google, _host.Settings);
        _list.Items.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var h in _hits)
        {
            var (emoji, color) = KindLook(h);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var badge = new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(12), Background = Theme.Brush(Theme.Mix(Colors.White, color, 0.14)),
                Child = Emo.Img(emoji, 20), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = h.Kind,
            };
            row.Children.Add(badge);
            var texts = U.V(U.T(h.Title, 14, FontWeights.SemiBold));
            var sub = string.IsNullOrWhiteSpace(h.Snippet) || h.Snippet == h.Title ? h.Kind : $"{h.Kind} · {h.Snippet}";
            texts.Children.Add(U.Sub(sub, 12, false));
            texts.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(texts, 1);
            row.Children.Add(texts);
            if (h.Date is DateOnly d)
            {
                int diff = d.DayNumber - today.DayNumber;
                var when = diff == 0 ? "오늘" : diff == 1 ? "내일" : diff == -1 ? "어제" : d.ToString(d.Year == today.Year ? "M월 d일 (ddd)" : "yyyy.M.d (ddd)", Theme.Ko);
                var dt = U.T(when, 12, FontWeights.Medium, Theme.Brush(diff == 0 ? Theme.Accent : Theme.Sub));
                dt.Margin = new Thickness(10, 0, 4, 0);
                Grid.SetColumn(dt, 2);
                row.Children.Add(dt);
            }
            var item = new ListBoxItem { Content = row, Padding = new Thickness(8, 7, 10, 7) };
            var hit = h;
            item.PreviewMouseLeftButtonUp += (_, _) => OpenHit(hit);
            _list.Items.Add(item);
        }
        if (string.IsNullOrWhiteSpace(q))
        {
            _count.Text = "Enter: 첫 결과 열기 · ↓: 목록으로";
            _empty.Content = U.Empty(Emo.MascotSearch, "일정·할 일·메모·메모지를 한 번에 찾아요", "구글 캘린더 일정도 함께 찾아요", 84);
        }
        else if (_hits.Count == 0)
        {
            _count.Text = "";
            _empty.Content = U.Empty(Emo.MascotSleepy, $"'{q.Trim()}'(은)는 찾지 못했어요", "초성만 써도 돼요 (예: ㅈㄱㅂㄱ → 주간보고)", 84);
        }
        else
        {
            _count.Text = $"{_hits.Count}개 찾음";
            _empty.Content = null;
        }
        _empty.Visibility = _empty.Content == null ? Visibility.Collapsed : Visibility.Visible;
        _empty.VerticalAlignment = VerticalAlignment.Center;
    }

    private void OpenHit(SearchHit h)
    {
        if (h.Date is DateOnly d) _host.Calendar?.GoTo(d);
        if (h.IsNote) _host.Notes.Focus(h.Ref);
        else _host.OpenRef(h.Ref, h.Date ?? DateOnly.FromDateTime(DateTime.Today), h.IsGoogle);
    }
}
