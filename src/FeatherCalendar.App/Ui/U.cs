using System.Windows.Shapes;

namespace FeatherCalendar.App.Ui;

/// <summary>화면 조각을 짧게 만드는 도우미</summary>
internal static class U
{
    public static TextBlock T(string text, double size = 13, FontWeight? weight = null, Brush? fg = null, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight ?? FontWeights.Normal,
            Foreground = fg ?? Theme.Brush(Theme.Ink),
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return t;
    }

    public static TextBlock Sub(string text, double size = 12, bool wrap = true) => T(text, size, null, Theme.Brush(Theme.Sub), wrap);

    public static TextBlock Head(string text, double size = 15) =>
        new() { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), Margin = new Thickness(0, 4, 0, 8) };

    public static Button Btn(string text, Action onClick, string? style = null, string? tip = null)
    {
        var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(0, 0, 6, 0) };
        if (style != null && Application.Current.TryFindResource(style) is Style s) b.Style = s;
        b.Click += (_, _) =>
        {
            try { onClick(); }
            catch (Exception ex) { Diagnostics.Log("button: " + ex); MessageBox.Show(ex.Message, "깃털 캘린더"); }
        };
        return b;
    }

    public static Button Icon(string glyph, Action onClick, string tip, double size = 15)
    {
        var b = Btn("", onClick, "Ghost", tip);
        b.Content = new TextBlock { Text = glyph, FontSize = size, FontFamily = Theme.Body, VerticalAlignment = VerticalAlignment.Center };
        b.Margin = new Thickness(0);
        b.Padding = new Thickness(6, 2, 6, 2);
        return b;
    }

    public static StackPanel H(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    public static StackPanel V(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Vertical };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    public static Border Card(UIElement child, double pad = 14) => new()
    {
        Background = Theme.Brush(Theme.Surface),
        BorderBrush = Theme.Brush(Theme.Line),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12),
        Padding = new Thickness(pad),
        Margin = new Thickness(0, 0, 0, 10),
        Child = child,
    };

    public static FrameworkElement Field(string label, UIElement control, string? hint = null)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = T(label, 13, null, Theme.Brush(Theme.Sub));
        l.VerticalAlignment = VerticalAlignment.Top;
        l.Margin = new Thickness(0, 7, 8, 0);
        g.Children.Add(l);
        UIElement right = control;
        if (hint != null) right = V(control, Hint(hint));
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return g;
    }

    public static TextBlock Hint(string text) => new()
    {
        Text = text, FontSize = 11.5, Foreground = Theme.Brush(Theme.Sub), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 3, 0, 0),
    };

    /// <summary>안내 글이 보이는 입력칸</summary>
    public static (Grid Host, TextBox Box) Input(string text = "", string? placeholder = null)
    {
        var g = new Grid();
        var box = new TextBox { Text = text };
        g.Children.Add(box);
        if (placeholder != null)
        {
            var ph = new TextBlock
            {
                Text = placeholder, Foreground = Theme.Brush(Theme.Sub, 0.75), FontSize = 13, IsHitTestVisible = false,
                Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed,
            };
            box.TextChanged += (_, _) => ph.Visibility = string.IsNullOrEmpty(box.Text) ? Visibility.Visible : Visibility.Collapsed;
            g.Children.Add(ph);
        }
        return (g, box);
    }

    public static Border Swatch(Color c, bool selected, Action onClick, string tip, double size = 22)
    {
        var b = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Theme.Brush(c),
            BorderBrush = selected ? Theme.Brush(Theme.Ink) : Theme.Brush("#00000022"),
            BorderThickness = new Thickness(selected ? 2.5 : 1), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, ToolTip = tip,
        };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return b;
    }

    public static Border Chip(string text, Color color, double size = 11.5)
    {
        return new Border
        {
            Background = Theme.Brush(color, 0.14), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = text, FontSize = size, Foreground = Theme.Brush(color), FontWeight = FontWeights.SemiBold },
        };
    }

    public static Rectangle Divider() => new() { Height = 1, Fill = Theme.Brush(Theme.Line), Margin = new Thickness(0, 8, 0, 8) };

    public static ComboBox Combo<T>(IEnumerable<(string Label, T Value)> items, T selected)
    {
        var cb = new ComboBox();
        int i = 0, sel = 0;
        foreach (var (label, value) in items)
        {
            cb.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            if (EqualityComparer<T>.Default.Equals(value, selected)) sel = i;
            i++;
        }
        cb.SelectedIndex = cb.Items.Count > 0 ? sel : -1;
        return cb;
    }

    public static T? Selected<T>(ComboBox cb) => cb.SelectedItem is ComboBoxItem it && it.Tag is T v ? v : default;

    /// <summary>깃털 표시글을 글자 덩이로 (형광펜·굵게 그대로)</summary>
    public static void FillMarkup(TextBlock tb, string? markup, int maxLines, Brush fg, bool darkText)
    {
        tb.Inlines.Clear();
        int n = 0;
        foreach (var line in Markup.Parse(markup))
        {
            if (n >= maxLines) break;
            if (line.Runs.Count == 0 && line.Check == null) continue;
            if (n > 0) tb.Inlines.Add(new LineBreak());
            if (line.Check != null) tb.Inlines.Add(new Run(line.Check == true ? "☑ " : "☐ ") { Foreground = fg });
            foreach (var r in line.Runs)
            {
                var run = new Run(r.Text) { Foreground = r.Color != null ? Theme.Brush(r.Color) : fg };
                if (r.Bold) run.FontWeight = FontWeights.Bold;
                var deco = new TextDecorationCollection();
                if (r.Underline) foreach (var d in TextDecorations.Underline) deco.Add(d);
                if (r.Strike || line.Check == true) foreach (var d in TextDecorations.Strikethrough) deco.Add(d);
                if (deco.Count > 0) run.TextDecorations = deco;
                if (r.Highlight != null)
                {
                    run.Background = Theme.Brush(Palette.HighlighterHex(r.Highlight), darkText ? 0.9 : 0.85);
                    run.Foreground = Theme.Brush(Theme.Ink);
                }
                tb.Inlines.Add(run);
            }
            n++;
        }
    }
}

/// <summary>깃털 캘린더 창 기본 (글꼴·배경·Esc로 닫기)</summary>
internal class FeatherWindow : Window
{
    public FeatherWindow(string title, double width, double height)
    {
        Title = title;
        Width = width;
        Height = height;
        FontFamily = Theme.Body;
        FontSize = 13;
        Background = Theme.Brush(Theme.Back);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && CloseOnEscape) { e.Handled = true; Close(); }
        };
    }

    protected bool CloseOnEscape { get; set; } = true;

    public void ShowAndFocus()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }
}
