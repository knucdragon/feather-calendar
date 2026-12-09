namespace FeatherCalendar.App.Ui;

/// <summary>
/// 형광펜·굵게·밑줄·취소선·체크 상자가 되는 메모 입력칸.
/// 저장은 깃털 표시글(Markup)로 — 안드로이드 위젯과 같은 모양으로 읽힘.
/// 체크 상자는 줄 앞 "☐ "/"☑ " 글자로 두고, 그 글자를 누르면 켜고 끔.
/// </summary>
internal sealed class MarkupEditor : DockPanel
{
    private const string Unchecked = "☐ ";
    private const string Checked = "☑ ";
    private readonly RichTextBox _box;
    private readonly StackPanel _toolbar;
    private bool _loading;
    private readonly Brush _defaultFg;

    public event Action? Changed;

    public MarkupEditor(string? markup, bool compact = false, Brush? foreground = null, bool showToolbar = true)
    {
        _defaultFg = foreground ?? Theme.Brush(Theme.Ink);
        _box = new RichTextBox
        {
            AcceptsReturn = true,
            AcceptsTab = false,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            CaretBrush = Theme.Brush(Theme.Accent),
            SelectionBrush = Theme.Brush(Theme.Accent),
            FocusVisualStyle = null,
            Foreground = _defaultFg,
            FontFamily = Theme.Body,
            FontSize = compact ? 13.5 : 14,
            Padding = new Thickness(compact ? 2 : 10, compact ? 2 : 8, compact ? 2 : 10, compact ? 2 : 8),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            SpellCheck = { IsEnabled = false },
        };
        _box.Document.PagePadding = new Thickness(0);
        _box.Document.LineHeight = 1;
        _toolbar = BuildToolbar();
        if (showToolbar)
        {
            SetDock(_toolbar, Dock.Top);
            Children.Add(_toolbar);
        }
        if (compact) Children.Add(_box);
        else
        {
            // 둥근 테두리 (글을 쓸 때는 강조색)
            var frame = new Border
            {
                CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), BorderBrush = Theme.Brush(Theme.LineStrong),
                Background = Theme.Brush(Theme.GroupBack), Padding = new Thickness(2), Child = _box,
            };
            _box.GotKeyboardFocus += (_, _) => frame.BorderBrush = Theme.Brush(Theme.Accent);
            _box.LostKeyboardFocus += (_, _) => frame.BorderBrush = Theme.Brush(Theme.LineStrong);
            Children.Add(frame);
        }
        Load(markup);
        _box.TextChanged += (_, _) => { if (!_loading) Changed?.Invoke(); };
        _box.PreviewMouseLeftButtonUp += OnClickCheck;
        _box.PreviewKeyDown += OnKey;
        DataObject.AddPastingHandler(_box, OnPaste);
    }

    /// <summary>
    /// 다른 프로그램(웹·한글·워드)에서 붙여 넣으면 글자만 — 남의 글꼴·색이 섞이지 않게.
    /// 이 메모 안에서 복사한 것(형광펜 포함)은 그대로
    /// </summary>
    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(DataFormats.Xaml)) return;
        if (e.DataObject.GetData(DataFormats.UnicodeText) is string text)
        {
            var plain = new DataObject();
            plain.SetData(DataFormats.UnicodeText, text);
            e.DataObject = plain;
            e.FormatToApply = DataFormats.UnicodeText;
        }
    }

    public RichTextBox Box => _box;
    public StackPanel Toolbar => _toolbar;

    private StackPanel BuildToolbar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var (key, name, hex) in Palette.Highlighters)
        {
            var sw = U.Swatch(Theme.Hex(hex), false, () => Highlight(key), $"형광펜 {name} (고른 글자에, 안 고르면 그 줄)", 20);
            sw.Margin = new Thickness(0, 0, 5, 0);
            bar.Children.Add(sw);
        }
        bar.Children.Add(Tool("⌫", () => Highlight(null), "형광펜 지우기", 13));
        bar.Children.Add(new Border { Width = 1, Background = Theme.Brush(Theme.Line), Margin = new Thickness(6, 4, 6, 4) });
        bar.Children.Add(Tool("B", () => EditingCommands.ToggleBold.Execute(null, _box), "굵게 (Ctrl+B)", 14, FontWeights.Bold));
        var u = Tool("U", () => EditingCommands.ToggleUnderline.Execute(null, _box), "밑줄 (Ctrl+U)", 14);
        if (u.Content is TextBlock ut) ut.TextDecorations = TextDecorations.Underline;
        bar.Children.Add(u);
        var st = Tool("S", ToggleStrike, "취소선", 14);
        if (st.Content is TextBlock stt) stt.TextDecorations = TextDecorations.Strikethrough;
        bar.Children.Add(st);
        bar.Children.Add(Tool("☑", ToggleCheckLine, "체크 상자 줄 (Ctrl+Shift+C)", 14));
        return bar;
    }

    private static Button Tool(string glyph, Action onClick, string tip, double size, FontWeight? weight = null)
    {
        var b = U.GlyphBtn(glyph, onClick, tip, 28, size, Theme.Brush(Theme.Ink, 0.75));
        b.Margin = new Thickness(0, 0, 2, 0);
        if (b.Content is TextBlock t && weight != null) t.FontWeight = weight.Value;
        return b;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.H) { Highlight("yellow"); e.Handled = true; }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.C) { ToggleCheckLine(); e.Handled = true; }
        else if (mods == ModifierKeys.None && e.Key == Key.Enter)
        {
            // 체크 상자 줄에서 엔터 → 다음 줄도 체크 상자
            var para = _box.CaretPosition.Paragraph;
            if (para != null && ParagraphText(para) is string t && (t.StartsWith(Unchecked) || t.StartsWith(Checked)))
            {
                if (t.Trim() is "☐" or "☑")
                {
                    // 빈 체크 줄에서 엔터 → 체크 상자 끝내기
                    RemovePrefix(para);
                    e.Handled = true;
                    return;
                }
                e.Handled = true;
                var after = _box.CaretPosition.InsertParagraphBreak();
                _box.CaretPosition = after;
                var next = after.Paragraph;
                if (next != null)
                {
                    var start = next.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                    start.InsertTextInRun(Unchecked);
                    _box.CaretPosition = next.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
                }
            }
        }
    }

    private static string ParagraphText(Paragraph p) => new TextRange(p.ContentStart, p.ContentEnd).Text;

    private void RemovePrefix(Paragraph p)
    {
        var start = p.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        var end = start.GetPositionAtOffset(2);
        if (end != null) new TextRange(start, end).Text = "";
    }

    private void OnClickCheck(object sender, MouseButtonEventArgs e)
    {
        var pos = _box.GetPositionFromPoint(e.GetPosition(_box), false);
        var para = pos?.Paragraph;
        if (para == null) return;
        var text = ParagraphText(para);
        if (!(text.StartsWith(Unchecked) || text.StartsWith(Checked))) return;
        var start = para.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        var glyphEnd = start.GetPositionAtOffset(1);
        if (glyphEnd == null || pos!.CompareTo(glyphEnd) > 0) return;
        var range = new TextRange(start, glyphEnd);
        range.Text = text.StartsWith(Unchecked) ? "☑" : "☐";
        e.Handled = true;
    }

    private void ToggleCheckLine()
    {
        var para = _box.CaretPosition.Paragraph;
        if (para == null)
        {
            _box.CaretPosition.InsertTextInRun(Unchecked);
            return;
        }
        var t = ParagraphText(para);
        if (t.StartsWith(Unchecked) || t.StartsWith(Checked)) RemovePrefix(para);
        else para.ContentStart.GetInsertionPosition(LogicalDirection.Forward).InsertTextInRun(Unchecked);
        _box.Focus();
    }

    private void ToggleStrike()
    {
        var sel = _box.Selection;
        var cur = sel.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        bool has = cur != null && cur.Any(d => d.Location == TextDecorationLocation.Strikethrough);
        sel.ApplyPropertyValue(Inline.TextDecorationsProperty, has ? new TextDecorationCollection() : TextDecorations.Strikethrough);
        _box.Focus();
    }

    private void Highlight(string? key)
    {
        var sel = _box.Selection;
        if (sel.IsEmpty)
        {
            // 고른 글자가 없으면 그 줄 전체
            var para = _box.CaretPosition.Paragraph;
            if (para != null) sel.Select(para.ContentStart, para.ContentEnd);
        }
        sel.ApplyPropertyValue(TextElement.BackgroundProperty, key == null ? Brushes.Transparent : Theme.Brush(Palette.HighlighterHex(key)));
        _box.Focus();
    }

    // ───────────── 표시글 ↔ 문서 ─────────────

    public void Load(string? markup)
    {
        _loading = true;
        var doc = _box.Document;
        doc.Blocks.Clear();
        foreach (var line in Markup.Parse(markup))
        {
            var p = new Paragraph { Margin = new Thickness(0) };
            if (line.Check != null) p.Inlines.Add(new Run(line.Check == true ? Checked : Unchecked));
            foreach (var r in line.Runs)
            {
                var run = new Run(r.Text);
                if (r.Bold) run.FontWeight = FontWeights.Bold;
                var deco = new TextDecorationCollection();
                if (r.Underline) foreach (var d in TextDecorations.Underline) deco.Add(d);
                if (r.Strike) foreach (var d in TextDecorations.Strikethrough) deco.Add(d);
                if (deco.Count > 0) run.TextDecorations = deco;
                if (r.Highlight != null) run.Background = Theme.Brush(Palette.HighlighterHex(r.Highlight));
                if (r.Color != null) run.Foreground = Theme.Brush(r.Color);
                p.Inlines.Add(run);
            }
            doc.Blocks.Add(p);
        }
        if (doc.Blocks.Count == 0) doc.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
        _loading = false;
    }

    public string GetMarkup()
    {
        var lines = new List<MarkLine>();
        foreach (var block in _box.Document.Blocks)
            CollectBlock(block, lines);
        // 끝의 빈 줄 정리
        while (lines.Count > 0 && lines[^1].Check == null && lines[^1].PlainText.Length == 0) lines.RemoveAt(lines.Count - 1);
        return Markup.Serialize(lines);
    }

    private void CollectBlock(Block block, List<MarkLine> lines)
    {
        switch (block)
        {
            case Paragraph p:
            {
                var line = new MarkLine();
                lines.Add(line);
                foreach (var inline in p.Inlines) CollectInline(inline, lines);
                FixCheckPrefix(lines);
                break;
            }
            case List list:
                foreach (var item in list.ListItems)
                    foreach (var b in item.Blocks) CollectBlock(b, lines);
                break;
            case Section s:
                foreach (var b in s.Blocks) CollectBlock(b, lines);
                break;
        }
    }

    private void CollectInline(Inline inline, List<MarkLine> lines)
    {
        switch (inline)
        {
            case Run r:
                if (r.Text.Length == 0) return;
                var parts = r.Text.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0) { FixCheckPrefix(lines); lines.Add(new MarkLine()); }
                    if (parts[i].Length > 0) lines[^1].Runs.Add(StyleOf(r, parts[i]));
                }
                break;
            case LineBreak:
                FixCheckPrefix(lines);
                lines.Add(new MarkLine());
                break;
            case Span s:
                foreach (var child in s.Inlines) CollectInline(child, lines);
                break;
        }
    }

    /// <summary>줄 맨 앞 "☐ "/"☑ " 글자를 체크 상자 표시로 바꿈</summary>
    private static void FixCheckPrefix(List<MarkLine> lines)
    {
        var line = lines[^1];
        if (line.Check != null || line.Runs.Count == 0) return;
        var first = line.Runs[0];
        foreach (var (glyph, value) in new[] { ("☐", false), ("☑", true) })
            if (first.Text.StartsWith(glyph))
            {
                line.Check = value;
                var rest = first.Text[glyph.Length..].TrimStart(' ');
                if (rest.Length == 0) line.Runs.RemoveAt(0);
                else line.Runs[0] = first with { Text = rest };
                return;
            }
    }

    private MarkRun StyleOf(Run r, string text)
    {
        bool bold = r.FontWeight.ToOpenTypeWeight() >= FontWeights.SemiBold.ToOpenTypeWeight();
        bool under = false, strike = false;
        DependencyObject? cur = r;
        // 꾸밈은 위쪽 요소(Underline, Span 등)에서 물려받을 수 있음
        while (cur is Inline il)
        {
            if (il.TextDecorations != null)
                foreach (var d in il.TextDecorations)
                {
                    if (d.Location == TextDecorationLocation.Underline) under = true;
                    if (d.Location == TextDecorationLocation.Strikethrough) strike = true;
                }
            cur = il.Parent;
        }
        string? hl = null;
        if (r.Background is SolidColorBrush bg && bg.Color.A > 40) hl = NearestHighlighter(bg.Color);
        else if (r.Parent is Span sp && sp.Background is SolidColorBrush sbg && sbg.Color.A > 40) hl = NearestHighlighter(sbg.Color);
        string? color = null;
        if (r.ReadLocalValue(TextElement.ForegroundProperty) is SolidColorBrush fg && _defaultFg is SolidColorBrush dfg && fg.Color != dfg.Color)
            color = Theme.ToHex(fg.Color);
        return new MarkRun(text, bold, under, strike, hl, color);
    }

    private static string NearestHighlighter(Color c)
    {
        string best = "yellow";
        double bestD = double.MaxValue;
        foreach (var (key, _, hex) in Palette.Highlighters)
        {
            var h = Theme.Hex(hex);
            double d = Math.Pow(h.R - c.R, 2) + Math.Pow(h.G - c.G, 2) + Math.Pow(h.B - c.B, 2);
            if (d < bestD) { bestD = d; best = key; }
        }
        return best;
    }
}
