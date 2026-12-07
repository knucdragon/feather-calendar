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
    private readonly DispatcherTimer _timer;
    private List<SearchHit> _hits = new();

    public static void Open(AppHost host)
    {
        if (_open != null) { _open.ShowAndFocus(); _open._box.SelectAll(); return; }
        _open = new SearchWindow(host);
        _open.ShowAndFocus();
    }

    private SearchWindow(AppHost host) : base("검색 — 깃털 캘린더", 620, 560)
    {
        _host = host;
        var root = new DockPanel { Margin = new Thickness(16) };
        (var bh, _box) = U.Input("", "검색어 (초성도 돼요: ㅈㄱㅂㄱ)");
        _box.FontSize = 16;
        DockPanel.SetDock(bh, Dock.Top);
        root.Children.Add(bh);
        _count = U.Sub("", 12);
        _count.Margin = new Thickness(4, 6, 0, 6);
        DockPanel.SetDock(_count, Dock.Top);
        root.Children.Add(_count);
        _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        root.Children.Add(_list);
        Content = root;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _timer.Tick += (_, _) => { _timer.Stop(); Run(); };
        _box.TextChanged += (_, _) => { _timer.Stop(); _timer.Start(); };
        _box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && _list.Items.Count > 0) { _list.SelectedIndex = 0; (_list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus(); e.Handled = true; }
            else if (e.Key == Key.Enter && _hits.Count > 0) { e.Handled = true; OpenHit(_hits[0]); }
        };
        _list.KeyDown += (_, e) => { if (e.Key == Key.Enter && _list.SelectedIndex >= 0) OpenHit(_hits[_list.SelectedIndex]); };
        _list.MouseDoubleClick += (_, _) => { if (_list.SelectedIndex >= 0) OpenHit(_hits[_list.SelectedIndex]); };
        Closed += (_, _) => _open = null;
        Loaded += (_, _) => _box.Focus();
    }

    private void Run()
    {
        _hits = SearchEngine.Search(_box.Text, _host.Store, _host.Google, _host.Settings);
        _list.Items.Clear();
        foreach (var h in _hits)
        {
            var row = new Grid { Margin = new Thickness(2, 4, 2, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var kind = U.Chip(h.Kind, h.IsGoogle ? Theme.Hex("#4285F4") : h.Kind.Contains("마감") ? Theme.Holiday : Theme.Accent, 11);
            kind.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(kind);
            var texts = U.V(U.T(h.Title, 14, FontWeights.SemiBold));
            if (!string.IsNullOrWhiteSpace(h.Snippet) && h.Snippet != h.Title) texts.Children.Add(U.Sub(h.Snippet, 12, false));
            Grid.SetColumn(texts, 1);
            row.Children.Add(texts);
            if (h.Date is DateOnly d)
            {
                var dt = U.Sub(d.ToString("yyyy.M.d (ddd)", Theme.Ko), 12, false);
                dt.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(dt, 2);
                row.Children.Add(dt);
            }
            _list.Items.Add(new ListBoxItem { Content = row, Cursor = Cursors.Hand });
        }
        _count.Text = string.IsNullOrWhiteSpace(_box.Text) ? "Enter: 첫 결과 열기 · ↓: 목록으로" : _hits.Count == 0 ? "찾지 못했어요" : $"{_hits.Count}개 찾음";
    }

    private void OpenHit(SearchHit h)
    {
        if (h.Date is DateOnly d) _host.Calendar?.GoTo(d);
        if (h.IsNote) _host.Notes.Focus(h.Ref);
        else _host.OpenRef(h.Ref, h.Date ?? DateOnly.FromDateTime(DateTime.Today), h.IsGoogle);
    }
}
