using FeatherCalendar.App.Ui;

namespace FeatherCalendar.App.Windows;

/// <summary>변경 이력(고치기 전 내용으로 되돌리기)과 휴지통(30일 안에 되살리기)</summary>
internal sealed class HistoryWindow : FeatherWindow
{
    private readonly AppHost _host;
    private readonly string? _itemId;
    private readonly StackPanel _list = new();
    private int _tab;
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };

    public HistoryWindow(AppHost host, int tab, string? itemId) : base("변경 이력·휴지통 — 깃털 캘린더", 640, 640)
    {
        _host = host;
        _tab = tab;
        _itemId = itemId;
        var root = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(_tabs, Dock.Top);
        root.Children.Add(_tabs);
        var undo = U.Btn("마지막으로 한 일 되돌리기 (Ctrl+Z)", () =>
        {
            var msg = _host.Store.Undo();
            _host.Toast(msg ?? "되돌릴 것이 없어요", "", null);
            Render();
        });
        DockPanel.SetDock(undo, Dock.Bottom);
        undo.HorizontalAlignment = HorizontalAlignment.Left;
        undo.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(undo);
        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        host.DataChanged += Render;
        Closed += (_, _) => host.DataChanged -= Render;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { _host.Store.Undo(); e.Handled = true; } };
        Render();
    }

    private void Render()
    {
        _tabs.Children.Clear();
        _tabs.Children.Add(U.Btn(_itemId != null ? "이 항목 변경 이력" : "변경 이력", () => { _tab = 0; Render(); }, _tab == 0 ? "Primary" : null));
        _tabs.Children.Add(U.Btn("휴지통 (30일)", () => { _tab = 1; Render(); }, _tab == 1 ? "Primary" : null));
        _list.Children.Clear();
        if (_tab == 0) RenderHistory(); else RenderTrash();
    }

    private void RenderHistory()
    {
        var entries = _itemId != null ? _host.Store.HistoryOf(_itemId) : _host.Store.RecentHistory(300);
        if (entries.Count == 0) { _list.Children.Add(U.Sub("아직 이력이 없어요. 항목을 고치거나 지우면 이전 내용이 여기에 남아요.")); return; }
        _list.Children.Add(U.Sub("고치기 전 내용이 남아 있어요. [되돌리기]를 누르면 그 내용으로 돌아가고, 지금 내용은 다시 이력에 남아요.", 12));
        foreach (var e in entries)
        {
            var item = e.ToItem();
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var restore = U.Btn("되돌리기", () =>
            {
                if (_host.Store.RestoreVersion(e)) _host.Toast("되돌렸어요", e.Summary, null);
            }, "Ghost");
            DockPanel.SetDock(restore, Dock.Right);
            row.Children.Add(restore);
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
            row.Children.Add(U.V(
                U.T($"{e.ReasonLabel} · {when:M월 d일 HH:mm}", 12, null, Theme.Brush(Theme.Sub)),
                U.T(detail, 13.5, null, null, true)));
            _list.Children.Add(U.Card(row, 10));
        }
    }

    private static string Trim(string s)
    {
        s = s.Replace('\n', ' ');
        return s.Length > 80 ? s[..80] + "…" : s;
    }

    private void RenderTrash()
    {
        var items = _host.Store.Trash();
        if (items.Count == 0) { _list.Children.Add(U.Sub("휴지통이 비어 있어요")); return; }
        _list.Children.Add(U.Sub("지운 지 30일 안 된 항목이에요. 되살리면 다른 기기에서도 다시 보여요.", 12));
        foreach (var it in items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var id = it.Id;
            var btn = U.Btn("되살리기", () => { _host.Store.Restore(id); _host.Toast("되살렸어요", it.DisplayTitle, null); }, "Ghost");
            DockPanel.SetDock(btn, Dock.Right);
            row.Children.Add(btn);
            var when = (it.DeletedUtc ?? it.ModifiedUtc).ToLocalTime();
            row.Children.Add(U.V(
                U.T($"{it.KindLabel} · {when:M월 d일 HH:mm}에 지움", 12, null, Theme.Brush(Theme.Sub)),
                U.T(string.IsNullOrWhiteSpace(it.DisplayTitle) ? "(제목 없음)" : it.DisplayTitle, 13.5)));
            _list.Children.Add(U.Card(row, 10));
        }
    }
}
