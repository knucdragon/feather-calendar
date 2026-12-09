using System.Media;
using System.Windows.Threading;
using FeatherCalendar.App.Ui;
using WinForms = System.Windows.Forms;

namespace FeatherCalendar.App.Windows;

/// <summary>오른쪽 아래 알림 (여러 개면 위로 쌓임). 내용에 맞는 토스페이스 그림이 붙음</summary>
internal sealed class ToastWindow : Window
{
    private static readonly List<ToastWindow> Open = new();
    private readonly DispatcherTimer _timer;

    public sealed record ToastAction(string Label, Action Run);

    /// <summary>제목을 보고 그림을 고름 (따로 정하지 않았을 때)</summary>
    public static string GuessEmoji(string title)
    {
        if (title.Contains("휴지통") || title.Contains("지웠")) return Emo.Trash;
        if (title.Contains("되돌") || title.Contains("되살")) return Emo.Return;
        if (title.Contains("마감") || title.StartsWith("D-")) return Emo.Alarm;
        if (title.Contains("가림")) return Emo.Monkey;
        if (title.Contains("동기화") || title.Contains("다른 기기")) return Emo.Cloud;
        if (title.Contains("구글")) return Emo.Calendar;
        if (title.Contains("백업")) return Emo.Floppy;
        if (title.Contains("복사")) return Emo.Clip;
        if (title.Contains("단축키")) return Emo.Key;
        if (title.Contains("메모")) return Emo.Memo;
        if (title.Contains("할 일")) return Emo.Check;
        if (title.Contains("일정")) return Emo.Calendar;
        if (title.Contains("문제") || title.Contains("못했") || title.Contains("실패") || title.Contains("없는")) return Emo.Warn;
        if (title.Contains("시작")) return Emo.MascotHappy;
        return Emo.Bell;
    }

    private ToastWindow(string title, string body, Action? onClick, IReadOnlyList<ToastAction> actions, int seconds, string? emoji)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 372;
        FontFamily = Theme.Body;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var em = emoji ?? GuessEmoji(title);
        var icon = new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(14), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 12, 0),
            Background = Theme.Brush(em.StartsWith("m-") ? Theme.FeatherSoft : Theme.Hover),
            Child = Emo.Img(em, em.StartsWith("m-") ? 36 : 24),
        };
        var stack = new StackPanel();
        var head = new DockPanel();
        var close = U.GlyphBtn("✕", Close, "닫기", 24, 11, Theme.Brush(Theme.Faint));
        close.Margin = new Thickness(0, -2, -4, 0);
        close.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 2) });
        stack.Children.Add(head);
        if (!string.IsNullOrWhiteSpace(body))
            stack.Children.Add(new TextBlock { Text = body, FontSize = 12.5, Foreground = Theme.Brush(Theme.Sub), TextWrapping = TextWrapping.Wrap, LineHeight = 19 });
        if (actions.Count > 0)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var a in actions)
            {
                var act = a;
                var b = U.Btn(a.Label, () => { act.Run(); Close(); }, row.Children.Count == 0 ? "PrimaryPill" : "Pill");
                b.Padding = new Thickness(12, 5, 12, 5);
                b.Margin = new Thickness(0, 0, 6, 4);
                row.Children.Add(b);
            }
            stack.Children.Add(row);
        }
        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        dock.Children.Add(stack);
        var card = new Border
        {
            Background = Theme.Brush(Theme.Surface), CornerRadius = new CornerRadius(20), Padding = new Thickness(14, 12, 12, 14),
            BorderBrush = Theme.Brush(Theme.LineStrong), BorderThickness = new Thickness(1), Margin = new Thickness(14),
            Child = dock, Cursor = onClick != null ? Cursors.Hand : null,
        };
        if (onClick != null)
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject src && FindParent<Button>(src) != null) return;
                U.Run(onClick);
                Close();
            };
        Content = U.Floating(card, Theme.Shadow(24, 5, 0.18));
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _timer.Tick += (_, _) => { if (!IsMouseOver) Close(); };
        MouseLeave += (_, _) => { _timer.Stop(); _timer.Interval = TimeSpan.FromSeconds(4); _timer.Start(); };
        Loaded += (_, _) => { Restack(); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); Open.Remove(this); Restack(); };
    }

    private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        DependencyObject? cur = d;
        while (cur != null)
        {
            if (cur is T t) return t;
            cur = cur is Visual ? VisualTreeHelper.GetParent(cur) : LogicalTreeHelper.GetParent(cur);
        }
        return null;
    }

    public static void Show(string title, string body, Action? onClick, IReadOnlyList<ToastAction>? actions = null, int seconds = 12, bool sound = false, string? emoji = null)
    {
        var w = new ToastWindow(title, body, onClick, actions ?? Array.Empty<ToastAction>(), seconds, emoji);
        Open.Add(w);
        while (Open.Count > 4)
        {
            var old = Open[0];
            Open.RemoveAt(0);
            try { old.Close(); } catch (Exception ex) { Diagnostics.Log("toast: " + ex.Message); }
        }
        w.Show();
        if (sound) { try { SystemSounds.Asterisk.Play(); } catch { } }
    }

    private static void Restack()
    {
        var wa = (WinForms.Screen.PrimaryScreen ?? WinForms.Screen.AllScreens[0]).WorkingArea;
        var src = Open.FirstOrDefault();
        double scale = 1;
        if (src != null)
        {
            var ps = PresentationSource.FromVisual(src);
            if (ps?.CompositionTarget != null) scale = ps.CompositionTarget.TransformToDevice.M11;
        }
        double bottom = wa.Bottom / scale - 4;
        double right = wa.Right / scale - 4;
        foreach (var w in Open.AsEnumerable().Reverse())
        {
            double h = w.ActualHeight > 0 ? w.ActualHeight : 120;
            w.Left = right - w.Width;
            w.Top = bottom - h;
            bottom -= h - 12;
        }
    }
}
