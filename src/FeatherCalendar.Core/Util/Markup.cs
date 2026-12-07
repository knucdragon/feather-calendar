using System.Text;

namespace FeatherCalendar.Core.Util;

/// <summary>글자 한 덩이의 꾸밈</summary>
public sealed record MarkRun(string Text, bool Bold = false, bool Underline = false, bool Strike = false, string? Highlight = null, string? Color = null)
{
    public bool SameStyle(MarkRun o) =>
        Bold == o.Bold && Underline == o.Underline && Strike == o.Strike && Highlight == o.Highlight && Color == o.Color;
}

/// <summary>한 줄 (체크 상자 줄이면 Check가 true/false)</summary>
public sealed class MarkLine
{
    public bool? Check { get; set; }
    public List<MarkRun> Runs { get; } = new();
    public string PlainText => string.Concat(Runs.Select(r => r.Text));
}

/// <summary>
/// 깃털 표시글 — PC·안드로이드가 함께 읽는 가벼운 꾸밈 글.
/// 줄 앞 "[ ] "/"[x] " = 체크 상자, {h:yellow}…{/h} 형광펜, {b}…{/b} 굵게, {u}…{/u} 밑줄, {s}…{/s} 취소선, {c:#RRGGBB}…{/c} 글자색, "{{" = 글자 "{"
/// </summary>
public static class Markup
{
    public static List<MarkLine> Parse(string? text)
    {
        var lines = new List<MarkLine>();
        foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = new MarkLine();
            var s = raw;
            if (s.StartsWith("[ ] ")) { line.Check = false; s = s[4..]; }
            else if (s.StartsWith("[x] ") || s.StartsWith("[X] ")) { line.Check = true; s = s[4..]; }
            ParseInline(s, line.Runs);
            lines.Add(line);
        }
        return lines;
    }

    private static void ParseInline(string s, List<MarkRun> runs)
    {
        bool b = false, u = false, st = false;
        var hl = new Stack<string>();
        var col = new Stack<string>();
        var sb = new StringBuilder();

        void Flush()
        {
            if (sb.Length == 0) return;
            runs.Add(new MarkRun(sb.ToString(), b, u, st, hl.Count > 0 ? hl.Peek() : null, col.Count > 0 ? col.Peek() : null));
            sb.Clear();
        }

        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch != '{') { sb.Append(ch); continue; }
            if (i + 1 < s.Length && s[i + 1] == '{') { sb.Append('{'); i++; continue; }
            int end = s.IndexOf('}', i + 1);
            if (end < 0) { sb.Append(ch); continue; }
            var tag = s.Substring(i + 1, end - i - 1);
            bool known = true;
            switch (tag)
            {
                case "b": Flush(); b = true; break;
                case "/b": Flush(); b = false; break;
                case "u": Flush(); u = true; break;
                case "/u": Flush(); u = false; break;
                case "s": Flush(); st = true; break;
                case "/s": Flush(); st = false; break;
                case "/h": Flush(); if (hl.Count > 0) hl.Pop(); break;
                case "/c": Flush(); if (col.Count > 0) col.Pop(); break;
                default:
                    if (tag.StartsWith("h:") && tag.Length > 2) { Flush(); hl.Push(tag[2..]); }
                    else if (tag.StartsWith("c:#") && tag.Length is 9 or 11) { Flush(); col.Push(tag[2..]); }
                    else known = false;
                    break;
            }
            if (!known) { sb.Append(ch); continue; }
            i = end;
        }
        Flush();
    }

    public static string Serialize(IEnumerable<MarkLine> lines)
    {
        var sb = new StringBuilder();
        bool first = true;
        foreach (var line in lines)
        {
            if (!first) sb.Append('\n');
            first = false;
            if (line.Check == true) sb.Append("[x] ");
            else if (line.Check == false) sb.Append("[ ] ");
            foreach (var r in Merge(line.Runs))
            {
                if (r.Text.Length == 0) continue;
                var open = new StringBuilder();
                var close = new StringBuilder();
                if (r.Color != null) { open.Append("{c:").Append(r.Color).Append('}'); close.Insert(0, "{/c}"); }
                if (r.Highlight != null) { open.Append("{h:").Append(r.Highlight).Append('}'); close.Insert(0, "{/h}"); }
                if (r.Bold) { open.Append("{b}"); close.Insert(0, "{/b}"); }
                if (r.Underline) { open.Append("{u}"); close.Insert(0, "{/u}"); }
                if (r.Strike) { open.Append("{s}"); close.Insert(0, "{/s}"); }
                sb.Append(open).Append(r.Text.Replace("{", "{{")).Append(close);
            }
        }
        return sb.ToString();
    }

    private static IEnumerable<MarkRun> Merge(List<MarkRun> runs)
    {
        MarkRun? cur = null;
        foreach (var r in runs)
        {
            if (cur != null && cur.SameStyle(r)) cur = cur with { Text = cur.Text + r.Text };
            else
            {
                if (cur != null) yield return cur;
                cur = r;
            }
        }
        if (cur != null) yield return cur;
    }

    /// <summary>꾸밈을 뺀 글 (체크 상자는 ☐/☑)</summary>
    public static string ToPlain(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder();
        bool first = true;
        foreach (var l in Parse(text))
        {
            if (!first) sb.Append('\n');
            first = false;
            if (l.Check == true) sb.Append("☑ ");
            else if (l.Check == false) sb.Append("☐ ");
            sb.Append(l.PlainText);
        }
        return sb.ToString();
    }

    public static string FirstLine(string? text) =>
        ToPlain(text).Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? "";

    /// <summary>그냥 글을 표시글로 (중괄호만 이스케이프)</summary>
    public static string FromPlain(string plain) => (plain ?? "").Replace("{", "{{");

    /// <summary>체크 상자 줄 하나를 켜고 끔</summary>
    public static string ToggleCheck(string text, int lineIndex)
    {
        var lines = Parse(text);
        if (lineIndex < 0 || lineIndex >= lines.Count || lines[lineIndex].Check == null) return text;
        lines[lineIndex].Check = !lines[lineIndex].Check;
        return Serialize(lines);
    }
}
