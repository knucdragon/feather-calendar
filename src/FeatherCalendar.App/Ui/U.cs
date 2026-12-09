using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Shapes;

namespace FeatherCalendar.App.Ui;

/// <summary>고르기 칸 항목: 글 + (분류 색 점 또는 토스페이스 그림)</summary>
internal sealed class Opt
{
    public string Label { get; init; } = "";
    public object? Value { get; init; }
    public Brush? Dot { get; init; }
    public double DotSize => Dot != null ? 9 : 0;
    public Thickness DotMargin => Dot != null ? new Thickness(1, 0, 8, 0) : new Thickness(0);
    public ImageSource? Img { get; init; }
    public double ImgSize => Img != null ? 16 : 0;
    public Thickness ImgMargin => Img != null ? new Thickness(0, 0, 7, 0) : new Thickness(0);
    public override string ToString() => Label;
}

/// <summary>화면 조각을 짧게 만드는 도우미</summary>
internal static class U
{
    public static TextBlock T(string text, double size = 13, FontWeight? weight = null, Brush? fg = null, bool wrap = false)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight ?? FontWeights.Normal,
            Foreground = fg ?? Theme.Brush(Theme.Ink),
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    public static TextBlock Sub(string text, double size = 12.5, bool wrap = true) => T(text, size, null, Theme.Brush(Theme.Sub), wrap);

    public static TextBlock Head(string text, double size = 15) =>
        new() { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), Margin = new Thickness(0, 2, 0, 8) };

    /// <summary>토스페이스 그림 + 굵은 글 (칸 제목)</summary>
    public static FrameworkElement Section(string emoji, string text, double size = 14.5)
    {
        var p = Emo.With(emoji, text, size + 3, size, FontWeights.SemiBold, Theme.Brush(Theme.Ink));
        p.Margin = new Thickness(0, 0, 0, 10);
        return p;
    }

    /// <summary>제목 + 설명 (설정·안내 머리)</summary>
    public static FrameworkElement PageHead(string emoji, string title, string? desc)
    {
        var v = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        var h = new StackPanel { Orientation = Orientation.Horizontal };
        var img = Emo.Img(emoji, 30);
        img.Margin = new Thickness(0, 0, 10, 0);
        h.Children.Add(img);
        h.Children.Add(new TextBlock { Text = title, FontFamily = Theme.Title, FontSize = 22, FontWeight = FontWeights.ExtraBold, Foreground = Theme.Brush(Theme.Ink), VerticalAlignment = VerticalAlignment.Center });
        v.Children.Add(h);
        if (desc != null) { var d = Sub(desc, 13); d.Margin = new Thickness(0, 8, 0, 0); v.Children.Add(d); }
        return v;
    }

    public static Button Btn(string text, Action onClick, string? style = null, string? tip = null)
    {
        var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(0, 0, 6, 0) };
        ApplyStyle(b, style);
        b.Click += (_, _) => Run(onClick);
        return b;
    }

    /// <summary>토스페이스 그림이 들어간 단추</summary>
    public static Button Btn(string emoji, string text, Action onClick, string? style = null, string? tip = null, double img = 16)
    {
        var b = new Button { ToolTip = tip, Margin = new Thickness(0, 0, 6, 0) };
        ApplyStyle(b, style);
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        var im = Emo.Img(emoji, img);
        im.Margin = new Thickness(0, 0, text.Length > 0 ? 6 : 0, 0);
        p.Children.Add(im);
        if (text.Length > 0) p.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        b.Content = p;
        b.Click += (_, _) => Run(onClick);
        return b;
    }

    /// <summary>동그란 그림 단추 (머리줄 도구)</summary>
    public static Button IconBtn(string emoji, Action onClick, string tip, double size = 34, double img = 18, Brush? bg = null, Brush? line = null)
    {
        var b = new Button
        {
            ToolTip = tip, Width = size, Height = size, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0),
            Background = bg ?? Theme.Brush(Theme.Surface), BorderBrush = line ?? Theme.Brush(Theme.LineStrong),
            Content = Emo.Img(emoji, img),
        };
        ApplyStyle(b, "Pill");
        b.Padding = new Thickness(0);
        b.Click += (_, _) => Run(onClick);
        return b;
    }

    /// <summary>글자 하나짜리 동그란 단추 (‹ › ✕ ＋)</summary>
    public static Button GlyphBtn(string glyph, Action onClick, string tip, double size = 30, double font = 15, Brush? fg = null, Brush? bg = null, Brush? line = null)
    {
        var b = new Button
        {
            ToolTip = tip, Width = size, Height = size, Margin = new Thickness(0, 0, 4, 0),
            Background = bg ?? Brushes.Transparent, BorderBrush = line ?? Brushes.Transparent,
            Foreground = fg ?? Theme.Brush(Theme.Ink), FontSize = font, FontWeight = FontWeights.SemiBold,
            Content = new TextBlock { Text = glyph, Margin = new Thickness(0, -1, 0, 1), HorizontalAlignment = HorizontalAlignment.Center },
        };
        ApplyStyle(b, "Pill");
        b.Padding = new Thickness(0);
        b.Click += (_, _) => Run(onClick);
        return b;
    }

    public static void ApplyStyle(FrameworkElement b, string? style)
    {
        if (style != null && Application.Current?.TryFindResource(style) is Style s) b.Style = s;
    }

    public static void Run(Action a)
    {
        try { a(); }
        catch (Exception ex) { Diagnostics.Log("button: " + ex); Ask.Info(null, "문제가 생겼어요", ex.Message); }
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

    public static Border Card(UIElement child, double pad = 16) => new()
    {
        Background = Theme.Brush(Theme.Surface),
        BorderBrush = Theme.Brush(Theme.Line),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(18),
        Padding = new Thickness(pad),
        Margin = new Thickness(0, 0, 0, 12),
        Child = child,
    };

    /// <summary>왼쪽 이름표 + 오른쪽 입력 (편집 창)</summary>
    public static FrameworkElement Field(string label, UIElement control, string? hint = null, double labelWidth = 70)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = T(label, 13, FontWeights.Medium, Theme.Brush(Theme.Sub));
        l.VerticalAlignment = VerticalAlignment.Top;
        l.Margin = new Thickness(0, 8, 8, 0);
        g.Children.Add(l);
        UIElement right = control;
        if (hint != null) right = V(control, Hint(hint));
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return g;
    }

    /// <summary>설정 줄: 왼쪽 제목·설명, 오른쪽 조절 칸</summary>
    public static FrameworkElement Row(string title, string? desc, UIElement control, double controlWidth = double.NaN)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = V(T(title, 13.5, FontWeights.Medium));
        if (desc != null) { var d = Sub(desc, 12); d.Margin = new Thickness(0, 2, 12, 0); left.Children.Add(d); }
        left.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(left);
        if (control is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
            if (!double.IsNaN(controlWidth)) fe.Width = controlWidth;
        }
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    public static TextBlock Hint(string text) => new()
    {
        Text = text, FontSize = 12, Foreground = Theme.Brush(Theme.Sub), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 5, 0, 0),
    };

    /// <summary>안내 글이 보이는 입력칸</summary>
    public static (Grid Host, TextBox Box) Input(string text = "", string? placeholder = null, string? style = null)
    {
        var g = new Grid();
        var box = new TextBox { Text = text };
        ApplyStyle(box, style);
        g.Children.Add(box);
        if (placeholder != null)
        {
            var ph = new TextBlock
            {
                Text = placeholder, Foreground = Theme.Brush(Theme.Faint), IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed,
            };
            // 입력칸 글자 크기·여백을 그대로 따라감
            void Sync()
            {
                ph.FontSize = box.FontSize;
                ph.FontWeight = box.FontWeight;
                ph.Margin = new Thickness(box.Padding.Left + (style == "TitleBox" ? 2 : 3), 0, box.Padding.Right, 0);
            }
            box.Loaded += (_, _) => Sync();
            Sync();
            box.TextChanged += (_, _) => ph.Visibility = string.IsNullOrEmpty(box.Text) ? Visibility.Visible : Visibility.Collapsed;
            g.Children.Add(ph);
        }
        return (g, box);
    }

    public static Border Swatch(Color c, bool selected, Action onClick, string tip, double size = 24)
    {
        var b = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Theme.Brush(c),
            BorderBrush = selected ? Theme.Brush(Theme.Ink) : Theme.Brush(Colors.Black, 0.08),
            BorderThickness = new Thickness(selected ? 2.5 : 1), Margin = new Thickness(0, 0, 7, 0), Cursor = Cursors.Hand, ToolTip = tip,
        };
        if (selected)
            b.Child = new TextBlock { Text = "✓", FontSize = size * 0.5, FontWeight = FontWeights.Bold, Foreground = Theme.Brush(Theme.Ink), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Run(onClick); };
        return b;
    }

    /// <summary>연한 색 꼬리표</summary>
    public static Border Chip(string text, Color color, double size = 12, double soft = 0.14)
    {
        return new Border
        {
            Background = Theme.Brush(color, soft), CornerRadius = new CornerRadius(size), Padding = new Thickness(9, 3, 9, 3),
            Margin = new Thickness(0, 0, 6, 4), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = text, FontSize = size, Foreground = Theme.Brush(color), FontWeight = FontWeights.SemiBold },
        };
    }

    /// <summary>그림 + 글 꼬리표 (흰 바탕)</summary>
    public static Border EmoChip(string emoji, string text, Color? fg = null, Color? bg = null, double size = 12.5)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        var img = Emo.Img(emoji, size + 3);
        img.Margin = new Thickness(0, 0, 5, 0);
        p.Children.Add(img);
        p.Children.Add(new TextBlock { Text = text, FontSize = size, Foreground = Theme.Brush(fg ?? Theme.Ink), FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center });
        return new Border
        {
            Background = Theme.Brush(bg ?? Theme.Hover), CornerRadius = new CornerRadius(size + 1), Padding = new Thickness(9, 4, 11, 4),
            Margin = new Thickness(0, 0, 6, 6), VerticalAlignment = VerticalAlignment.Center, Child = p,
        };
    }

    public static Ellipse Dot(Color c, double size = 8) => new()
    {
        Width = size, Height = size, Fill = Theme.Brush(c), VerticalAlignment = VerticalAlignment.Center,
    };

    public static Rectangle Divider() => new() { Height = 1, Fill = Theme.Brush(Theme.Line), Margin = new Thickness(0, 10, 0, 10) };

    public static ComboBox Combo<T>(IEnumerable<(string Label, T Value)> items, T selected, string? style = null)
    {
        var cb = new ComboBox();
        ApplyStyle(cb, style);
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

    private static DataTemplate? _optTemplate;

    /// <summary>색 점·그림이 붙는 고르기 칸</summary>
    public static ComboBox OptCombo(IEnumerable<Opt> items, object? selected, string? style = null)
    {
        var cb = new ComboBox();
        ApplyStyle(cb, style);
        cb.ItemTemplate = _optTemplate ??= BuildOptTemplate();
        int i = 0, sel = 0;
        foreach (var o in items)
        {
            cb.Items.Add(o);
            if (Equals(o.Value, selected)) sel = i;
            i++;
        }
        cb.SelectedIndex = cb.Items.Count > 0 ? sel : -1;
        return cb;
    }

    /// <summary>
    /// 그림자가 있는 떠 있는 판 (빠른 입력·알림·팝오버·메모지).
    /// 그림자 효과를 글자가 있는 판에 바로 걸면 윈도가 그 안의 글자를 회색조로만 그려 흐려지므로,
    /// 그림자는 뒤쪽 빈 판에만 걸고 글자 판은 위에 겹친 뒤 ClearType를 다시 허용함
    /// </summary>
    public static Grid Floating(Border face, System.Windows.Media.Effects.Effect shadow)
    {
        var g = new Grid { Margin = face.Margin, HorizontalAlignment = face.HorizontalAlignment, VerticalAlignment = face.VerticalAlignment };
        face.Margin = new Thickness(0);
        var back = new Border
        {
            Background = face.Background ?? Brushes.White, CornerRadius = face.CornerRadius, Effect = shadow, IsHitTestVisible = false,
        };
        g.Children.Add(back);
        g.Children.Add(face);
        RenderOptions.SetClearTypeHint(face, ClearTypeHint.Enabled);
        return g;
    }

    /// <summary>OptCombo로 만든 고르기 칸의 항목을 새로 채움</summary>
    public static void FillOpts(ComboBox cb, IEnumerable<Opt> items, object? selected)
    {
        cb.ItemTemplate ??= _optTemplate ??= BuildOptTemplate();
        cb.Items.Clear();
        int i = 0, sel = 0;
        foreach (var o in items)
        {
            cb.Items.Add(o);
            if (Equals(o.Value, selected)) sel = i;
            i++;
        }
        cb.SelectedIndex = cb.Items.Count > 0 ? sel : -1;
    }

    public static T? Val<T>(ComboBox cb) => cb.SelectedItem is Opt o && o.Value is T v ? v : default;

    /// <summary>값(글자로 비교)이 같은 항목을 고름 — Opt·ComboBoxItem 둘 다. 없으면 그대로 둠</summary>
    public static bool SelectValue(ComboBox cb, string? value)
    {
        for (int i = 0; i < cb.Items.Count; i++)
        {
            var v = cb.Items[i] is Opt o ? o.Value : cb.Items[i] is ComboBoxItem it ? it.Tag : null;
            if (v?.ToString() == value) { cb.SelectedIndex = i; return true; }
        }
        return false;
    }

    /// <summary>
    /// 둘 중 하나 고르기 (알약 두세 개가 붙은 모양). 고른 쪽은 흰 바탕에 파란 글씨.
    /// 돌려준 Border의 Tag에 고르기 함수(Action&lt;int&gt;)를 넣어 둠 — 밖에서 바꿀 때 씀
    /// </summary>
    public static Border Segmented(IReadOnlyList<(string Emoji, string Label, string? Tip)> items, int selected, Action<int> changed, double fontSize = 13.5)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var box = new Border
        {
            Background = Theme.Brush(Theme.Hover), CornerRadius = new CornerRadius(14), Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Left, Child = row,
        };
        var pills = new List<Border>();
        void Paint(int sel)
        {
            for (int i = 0; i < pills.Count; i++)
            {
                bool on = i == sel;
                pills[i].Background = on ? Theme.Brush(Theme.Surface) : Brushes.Transparent;
                pills[i].Effect = on ? Theme.Shadow(6, 1, 0.10) : null;
                if (pills[i].Child is StackPanel sp && sp.Children.Count > 1 && sp.Children[1] is TextBlock tb)
                {
                    tb.Foreground = Theme.Brush(on ? Theme.AccentDeep : Theme.Sub);
                    tb.FontWeight = on ? FontWeights.SemiBold : FontWeights.Medium;
                }
            }
        }
        for (int i = 0; i < items.Count; i++)
        {
            var (emoji, label, tip) = items[i];
            int idx = i;
            var img = Emo.Img(emoji, fontSize + 4);
            img.Margin = new Thickness(0, 0, 6, 0);
            img.VerticalAlignment = VerticalAlignment.Center;
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(img);
            content.Children.Add(new TextBlock { Text = label, FontSize = fontSize, VerticalAlignment = VerticalAlignment.Center });
            var pill = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7, 14, 7), Cursor = Cursors.Hand,
                Child = content, ToolTip = tip, Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0),
            };
            RenderOptions.SetClearTypeHint(content, ClearTypeHint.Enabled); // 고른 쪽 그림자 안 글자도 또렷하게
            pill.MouseLeftButtonUp += (_, e) => { e.Handled = true; Paint(idx); changed(idx); };
            pills.Add(pill);
            row.Children.Add(pill);
        }
        Paint(selected);
        box.Tag = new Action<int>(Paint);
        return box;
    }

    /// <summary>위쪽 안내 띠 (그림 + 글 + 오른쪽 단추)</summary>
    public static Border Notice(string emoji, string title, string? sub, Button? action = null, Color? bg = null)
    {
        var img = Emo.Img(emoji, 22);
        img.Margin = new Thickness(0, 0, 10, 0);
        img.VerticalAlignment = VerticalAlignment.Center;
        var d = new DockPanel();
        DockPanel.SetDock(img, Dock.Left);
        d.Children.Add(img);
        if (action != null)
        {
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(action, Dock.Right);
            d.Children.Add(action);
        }
        var text = V(T(title, 13.5, FontWeights.SemiBold));
        if (sub != null) text.Children.Add(Sub(sub, 12));
        text.VerticalAlignment = VerticalAlignment.Center;
        d.Children.Add(text);
        return new Border { Background = Theme.Brush(bg ?? Theme.FeatherSoft), CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 9, 10, 9), Margin = new Thickness(0, 0, 0, 12), Child = d };
    }

    private static DataTemplate BuildOptTemplate()
    {
        var sp = new FrameworkElementFactory(typeof(StackPanel));
        sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var dot = new FrameworkElementFactory(typeof(Ellipse));
        dot.SetBinding(Shape.FillProperty, new Binding(nameof(Opt.Dot)));
        dot.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(Opt.DotSize)));
        dot.SetBinding(FrameworkElement.HeightProperty, new Binding(nameof(Opt.DotSize)));
        dot.SetBinding(FrameworkElement.MarginProperty, new Binding(nameof(Opt.DotMargin)));
        dot.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        sp.AppendChild(dot);
        var img = new FrameworkElementFactory(typeof(Image));
        img.SetBinding(Image.SourceProperty, new Binding(nameof(Opt.Img)));
        img.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(Opt.ImgSize)));
        img.SetBinding(FrameworkElement.HeightProperty, new Binding(nameof(Opt.ImgSize)));
        img.SetBinding(FrameworkElement.MarginProperty, new Binding(nameof(Opt.ImgMargin)));
        img.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        img.SetValue(RenderOptions.BitmapScalingModeProperty, BitmapScalingMode.HighQuality);
        sp.AppendChild(img);
        var tb = new FrameworkElementFactory(typeof(TextBlock));
        tb.SetBinding(TextBlock.TextProperty, new Binding(nameof(Opt.Label)));
        tb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        tb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        sp.AppendChild(tb);
        var t = new DataTemplate { VisualTree = sp };
        t.Seal();
        return t;
    }

    /// <summary>켜고 끄는 스위치 (글은 왼쪽)</summary>
    public static CheckBox Switch(string text, bool value, Action<bool>? changed = null, string? desc = null)
    {
        var c = new CheckBox { IsChecked = value };
        ApplyStyle(c, "Switch");
        if (desc == null) c.Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        else
        {
            var v = V(new TextBlock { Text = text, FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap });
            var d = Sub(desc, 12);
            d.Margin = new Thickness(0, 2, 0, 0);
            v.Children.Add(d);
            c.Content = v;
        }
        if (changed != null) c.Click += (_, _) => Run(() => changed(c.IsChecked == true));
        return c;
    }

    /// <summary>할 일 동그라미 (누르면 완료)</summary>
    public static Border CircleCheck(bool done, Color color, double size, Action? onClick, Brush? paper = null)
    {
        var b = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            BorderThickness = new Thickness(done ? 0 : Math.Max(1.4, size / 9)),
            BorderBrush = Theme.Brush(color), Background = done ? Theme.Brush(Theme.Mix(color, Colors.White, 0.35)) : (paper ?? Brushes.Transparent),
            VerticalAlignment = VerticalAlignment.Center, Cursor = onClick != null ? Cursors.Hand : null, ToolTip = onClick != null ? (done ? "완료 취소" : "완료") : null,
        };
        if (done)
        {
            // 늘이기(Stretch) 없이 크기에 맞춘 좌표로 그림 — 늘이기와 픽셀 맞춤이 겹치면 배치가 끝없이 반복될 수 있음
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(size * 0.28, size * 0.52), false, false);
                ctx.LineTo(new Point(size * 0.44, size * 0.68), true, true);
                ctx.LineTo(new Point(size * 0.73, size * 0.35), true, true);
            }
            g.Freeze();
            b.Child = new System.Windows.Shapes.Path
            {
                Data = g, Stroke = Brushes.White, StrokeThickness = Math.Max(1.5, size / 8), Width = size, Height = size,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.None, IsHitTestVisible = false,
            };
        }
        if (onClick != null) b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Run(onClick); };
        return b;
    }

    /// <summary>깃털이 + 한마디 (빈 화면)</summary>
    public static FrameworkElement Empty(string mascot, string text, string? sub = null, double size = 72)
    {
        var v = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 10) };
        var img = Emo.Img(mascot, size);
        img.HorizontalAlignment = HorizontalAlignment.Center;
        v.Children.Add(img);
        v.Children.Add(new TextBlock { Text = text, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
        if (sub != null) v.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = Theme.Brush(Theme.Sub), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
        return v;
    }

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

/// <summary>
/// 깃털 캘린더 창 기본: 윈도 제목 줄 대신 우리 머리줄(그림·제목·닫기), 아래 고정 단추 줄, Esc로 닫기.
/// 창 틀은 윈도가 그대로 그려 줘서 그림자·둥근 모서리(윈도 11)·끌어서 크기 바꾸기가 됨
/// </summary>
internal class FeatherWindow : Window
{
    private readonly Border _root;
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly Border _footer;
    private readonly TextBlock _titleText;
    private readonly ContentControl _titleIcon = new() { Focusable = false };
    protected readonly StackPanel HeadExtras = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

    public FeatherWindow(string title, double width, double height, string emoji = Emo.Feather)
    {
        Title = title;
        Width = width;
        Height = height;
        MinWidth = Math.Min(width, 360);
        MinHeight = Math.Min(height, 200);
        FontFamily = Theme.Body;
        FontSize = 13;
        Foreground = Theme.Brush(Theme.Ink);
        Background = Theme.Brush(Theme.Back);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        // 나눔고딕 + Ideal: 글자 모양을 고르게 유지 (Display보다 또렷하다고 실제 화면 비교로 고름)
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 46, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false,
        });

        // 머리줄
        var head = new DockPanel { Height = 46, Margin = new Thickness(16, 0, 8, 0), LastChildFill = true };
        var close = U.GlyphBtn("✕", Close, "닫기 (Esc)", 32, 13, Theme.Brush(Theme.Sub));
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        DockPanel.SetDock(HeadExtras, Dock.Right);
        head.Children.Add(HeadExtras);
        _titleIcon.Content = Emo.Img(emoji, 20);
        _titleIcon.Margin = new Thickness(0, 0, 9, 0);
        _titleIcon.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_titleIcon, Dock.Left);
        head.Children.Add(_titleIcon);
        _titleText = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Ink), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        head.Children.Add(_titleText);

        _footer = new Border
        {
            BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(0, 1, 0, 0), Background = Theme.Brush(Theme.Back),
            Padding = new Thickness(18, 12, 18, 14), Visibility = Visibility.Collapsed,
        };

        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        DockPanel.SetDock(_footer, Dock.Bottom);
        dock.Children.Add(_footer);
        dock.Children.Add(_body);
        // 1px 테두리: 창끼리 겹쳐도(같은 바탕색) 경계가 보이게 — 그림자가 안 그려지는 환경에서도 뒤 창 글자가 잘려 '깨져' 보이지 않음
        _root = new Border { Background = Theme.Brush(Theme.Back), BorderBrush = Theme.Brush(Theme.WindowEdge), BorderThickness = new Thickness(1), Child = dock };
        // 창 테두리 그림자(WindowChrome) 때문에 윈도가 창 전체를 '비칠 수 있는 바탕'으로 보고 글자를 회색조로만 그림
        // → 바탕이 불투명하므로 ClearType를 다시 허용 (글자가 훨씬 또렷해짐)
        RenderOptions.SetClearTypeHint(_root, ClearTypeHint.Enabled);
        Content = _root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !CloseOnEscape) return;
            if (Popover.AnyOpen) { e.Handled = true; Popover.CloseAll(); return; }
            if (IsComboOpen()) return; // 고르기 칸이 열려 있으면 Esc는 그것만 닫음
            e.Handled = true;
            Close();
        };
        StateChanged += (_, _) =>
        {
            // 최대화하면 창 틀만큼 안으로 (내용이 화면 밖으로 밀리지 않게)
            _root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            _root.BorderThickness = WindowState == WindowState.Maximized ? new Thickness(0) : new Thickness(1);
        };
        SourceInitialized += (_, _) => RoundCorners(this);
    }

    protected bool CloseOnEscape { get; set; } = true;

    /// <summary>창 높이를 내용에 맞춤 (화면 높이의 90%까지, 넘치면 스크롤)</summary>
    protected void FitHeight()
    {
        MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height * 0.9);
        SizeToContent = SizeToContent.Height;
    }

    public string HeadTitle { get => _titleText.Text; set { _titleText.Text = value; Title = value; } }

    public void SetHeadEmoji(string emoji) => _titleIcon.Content = Emo.Img(emoji, 20);

    /// <summary>본문 (scroll이면 넘칠 때 스크롤)</summary>
    protected void SetBody(UIElement body, bool scroll = true, Thickness? pad = null)
    {
        var p = pad ?? new Thickness(20, 4, 20, 16);
        if (scroll)
        {
            if (body is FrameworkElement fe) fe.Margin = p;
            _body.Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        }
        else
        {
            if (body is FrameworkElement fe) fe.Margin = p;
            _body.Content = body;
        }
    }

    /// <summary>아래 고정 단추 줄: 왼쪽(이력·지우기)과 오른쪽(닫기·저장)</summary>
    protected void SetFooter(IEnumerable<UIElement> left, IEnumerable<UIElement> right)
    {
        var dock = new DockPanel { LastChildFill = false };
        var r = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var e in right) r.Children.Add(e);
        if (r.Children.Count > 0 && r.Children[^1] is FrameworkElement last) last.Margin = new Thickness(0);
        DockPanel.SetDock(r, Dock.Right);
        dock.Children.Add(r);
        var l = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var e in left) l.Children.Add(e);
        DockPanel.SetDock(l, Dock.Left);
        dock.Children.Add(l);
        _footer.Child = dock;
        _footer.Visibility = Visibility.Visible;
    }

    private static bool IsComboOpen()
    {
        if (Keyboard.FocusedElement is not DependencyObject d) return false;
        for (var cur = d; cur != null; cur = cur is Visual ? VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur) : LogicalTreeHelper.GetParent(cur))
            if (cur is ComboBox cb && cb.IsDropDownOpen) return true;
        return false;
    }

    public void ShowAndFocus()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>윈도 11이면 창 모서리를 둥글게</summary>
    public static void RoundCorners(Window w)
    {
        try
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            int round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
        }
        catch { }
    }
}
