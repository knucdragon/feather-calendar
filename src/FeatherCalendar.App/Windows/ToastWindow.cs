using System.Media;
using System.Windows.Threading;
using FeatherCalendar.App.Ui;
using WinForms = System.Windows.Forms;

namespace FeatherCalendar.App.Windows;

/// <summary>오른쪽 아래 알림 (여러 개면 위로 쌓임)</summary>
internal sealed class ToastWindow : Window
{
    private static readonly List<ToastWindow> Open = new();
    private readonly DispatcherTimer _timer;

    public sealed record ToastAction(string Label, Action Run);

    private ToastWindow(string title, string body, Action? onClick, IReadOnlyList<ToastAction> actions, int seconds)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 340;
        FontFamily = Theme.Body;

        var stack = new StackPanel();
        var head = new DockPanel();
        var close = U.Icon("✕", Close, "닫기", 12);
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = "🪶 깃털 캘린더", FontSize = 11.5, Foreground = Theme.Brush(Theme.Sub), VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(head);
        stack.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
        if (!string.IsNullOrWhiteSpace(body))
            stack.Children.Add(new TextBlock { Text = body, FontSize = 13, Foreground = Theme.Brush(Theme.Sub), TextWrapping = TextWrapping.Wrap });
        if (actions.Count > 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var a in actions)
            {
                var act = a;
                row.Children.Add(U.Btn(a.Label, () => { act.Run(); Close(); }, row.Children.Count == 0 ? "Primary" : null));
            }
            stack.Children.Add(row);
        }
        var card = new Border
        {
            Background = Theme.Brush(Theme.Surface), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 10, 10, 12),
            BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(1), Margin = new Thickness(12), Effect = Theme.Shadow(22, 4, 0.2),
            Child = stack, Cursor = onClick != null ? Cursors.Hand : null,
        };
        if (onClick != null)
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is FrameworkElement fe && FindParent<Button>(fe) != null) return;
                onClick();
                Close();
            };
        Content = card;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _timer.Tick += (_, _) => { if (!IsMouseOver) Close(); };
        MouseLeave += (_, _) => { _timer.Stop(); _timer.Interval = TimeSpan.FromSeconds(4); _timer.Start(); };
        Loaded += (_, _) => { Restack(); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); Open.Remove(this); Restack(); };
    }

    private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    public static void Show(string title, string body, Action? onClick, IReadOnlyList<ToastAction>? actions = null, int seconds = 12, bool sound = false)
    {
        var w = new ToastWindow(title, body, onClick, actions ?? Array.Empty<ToastAction>(), seconds);
        Open.Add(w);
        while (Open.Count > 4) Open[0].Close();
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
            bottom -= h - 8;
        }
    }
}
