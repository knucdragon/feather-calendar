using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>변경 이력(고치기 전 내용으로 되돌리기)과 휴지통(30일 안에 되살리기)</summary>
internal sealed class HistoryWindow : FeatherWindow
{
    private readonly AppHost _host;
    private readonly string? _itemId;
    private readonly StackPanel _list = new();
    private int _tab;
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };

    public HistoryWindow(AppHost host, int tab, string? itemId) : base("변경 이력·휴지통", 640, 680, Emo.Clock)
    {
        _host = host;
        _tab = tab;
        _itemId = itemId;
        var root = new DockPanel();
        DockPanel.SetDock(_tabs, Dock.Top);
        root.Children.Add(_tabs);
        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        SetBody(root, false, new Thickness(20, 4, 20, 10));
        var undo = U.Btn(Emo.Return, "마지막으로 한 일 되돌리기", () =>
        {
            var msg = _host.Store.Undo();
            _host.Toast(msg ?? "되돌릴 것이 없어요", "", null);
            Render();
        }, null, "Ctrl+Z");
        SetFooter(new UIElement[] { undo }, new UIElement[] { U.Btn("닫기", Close, "Primary") });
        host.DataChanged += Render;
        Closed += (_, _) => host.DataChanged -= Render;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { _host.Store.Undo(); e.Handled = true; } };
        Render();
    }

    private void Render()
    {
        _tabs.Children.Clear();
        _tabs.Children.Add(Tab(Emo.Clock, _itemId != null ? "이 항목 이력" : "변경 이력", 0));
        _tabs.Children.Add(Tab(Emo.Trash, "휴지통 (30일)", 1));
        _list.Children.Clear();
        if (_tab == 0) RenderHistory(); else RenderTrash();
    }

    private Button Tab(string emoji, string text, int index)
    {
        bool on = _tab == index;
        var b = U.Btn(emoji, text, () => { _tab = index; Render(); }, on ? "SoftPill" : "Pill", null, 15);
        if (on) b.BorderBrush = Theme.Brush(Theme.Accent);
        b.Padding = new Thickness(12, 6, 14, 6);
        return b;
    }

    private static string EmojiOf(SyncItem? it) => it switch
    {
        EventItem => Emo.Calendar,
        TodoItem t => t.IsDeadline ? Emo.Alarm : Emo.Check,
        DayMemoItem => Emo.Memo,
        NoteItem => Emo.Pushpin,
        HighlightItem => Emo.Crayon,
        CategoryItem => Emo.Label,
        AnnotationItem => Emo.Speech,
        _ => Emo.Feather,
    };

    private void RenderHistory()
    {
        var entries = _itemId != null ? _host.Store.HistoryOf(_itemId) : _host.Store.RecentHistory(300);
        if (entries.Count == 0) { _list.Children.Add(U.Empty(Emo.MascotSleepy, "아직 이력이 없어요", "항목을 고치거나 지우면 이전 내용이 여기에 남아요", 80)); return; }
        _list.Children.Add(Note("고치기 전 내용이 남아 있어요. [되돌리기]를 누르면 그 내용으로 돌아가고, 지금 내용은 다시 이력에 남아요."));
        foreach (var e in entries)
        {
            var item = e.ToItem();
            var restore = U.Btn("되돌리기", () =>
            {
                if (_host.Store.RestoreVersion(e)) _host.Toast("되돌렸어요", e.Summary, null);
            }, "SoftPill");
            restore.Padding = new Thickness(11, 4, 11, 4);
            var when = e.AtUtc.ToLocalTime();
            var detail = item switch
            {
                DayMemoItem m => $"{m.Date:M/d} 메모: {Trim(Markup.ToPlain(m.Text))}",
                NoteItem n => "메모지: " + Trim(Markup.ToPlain(n.Text)),
                EventItem ev => $"{ev.Start:M/d HH:mm} {ev.Title}",
                TodoItem t => $"{(t.Date is DateOnly d ? d.ToString("M/d ") : "")}{t.Title}{(t.Done ? " (완료)" : "")}",
                HighlightItem h => $"{h.Date:M/d} 형광펜 {h.Color}",
                _ => e.Summary,
            };
            _list.Children.Add(Row(EmojiOf(item), $"{e.ReasonLabel} · {when:M월 d일 HH:mm}", detail, restore));
        }
    }

    private static string Trim(string s)
    {
        s = s.Replace('\n', ' ');
        return s.Length > 80 ? s[..80] + "…" : s;
    }

    private static UIElement Note(string text)
    {
        var t = U.Sub(text, 12);
        t.Margin = new Thickness(2, 0, 0, 10);
        return t;
    }

    private static Border Row(string emoji, string top, string main, Button action)
    {
        var dock = new DockPanel();
        var icon = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(11), Background = Theme.Brush(Theme.Hover), Child = Emo.Img(emoji, 19), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        action.VerticalAlignment = VerticalAlignment.Center;
        action.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(action, Dock.Right);
        dock.Children.Add(action);
        dock.Children.Add(U.V(U.T(top, 12, null, Theme.Brush(Theme.Sub)), U.T(main, 13.5, FontWeights.Medium, null, true)));
        var card = U.Card(dock, 12);
        card.Margin = new Thickness(0, 0, 0, 8);
        return card;
    }

    private void RenderTrash()
    {
        var items = _host.Store.Trash();
        if (items.Count == 0) { _list.Children.Add(U.Empty(Emo.MascotHappy, "휴지통이 비어 있어요", "지운 항목은 30일 동안 여기서 되살릴 수 있어요", 80)); return; }
        _list.Children.Add(Note("지운 지 30일 안 된 항목이에요. 되살리면 다른 기기에서도 다시 보여요."));
        foreach (var it in items)
        {
            var id = it.Id;
            var btn = U.Btn("되살리기", () => { _host.Store.Restore(id); _host.Toast("되살렸어요", it.DisplayTitle, null); }, "SoftPill");
            btn.Padding = new Thickness(11, 4, 11, 4);
            var when = (it.DeletedUtc ?? it.ModifiedUtc).ToLocalTime();
            _list.Children.Add(Row(EmojiOf(it), $"{it.KindLabel} · {when:M월 d일 HH:mm}에 지움", string.IsNullOrWhiteSpace(it.DisplayTitle) ? "(제목 없음)" : it.DisplayTitle, btn));
        }
    }
}
