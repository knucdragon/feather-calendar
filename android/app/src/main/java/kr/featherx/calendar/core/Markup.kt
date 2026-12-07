package kr.featherx.calendar.core

/** 글자 한 덩이의 꾸밈 */
data class MarkRun(
    val text: String, val bold: Boolean = false, val underline: Boolean = false, val strike: Boolean = false,
    val highlight: String? = null, val color: String? = null,
) {
    fun sameStyle(o: MarkRun) = bold == o.bold && underline == o.underline && strike == o.strike && highlight == o.highlight && color == o.color
}

/** 한 줄 (체크 상자 줄이면 check가 true/false) */
class MarkLine(var check: Boolean? = null, val runs: MutableList<MarkRun> = ArrayList()) {
    val plainText: String get() = runs.joinToString("") { it.text }
}

/**
 * 깃털 표시글 — PC·안드로이드가 함께 읽는 가벼운 꾸밈 글.
 * 줄 앞 "[ ] "/"[x] " = 체크 상자, {h:yellow}…{/h} 형광펜, {b}…{/b} 굵게, {u}…{/u} 밑줄, {s}…{/s} 취소선,
 * {c:#RRGGBB}…{/c} 글자색, "{{" = 글자 "{"
 */
object Markup {
    fun parse(text: String?): List<MarkLine> {
        val lines = ArrayList<MarkLine>()
        for (raw in (text ?: "").replace("\r\n", "\n").split('\n')) {
            val line = MarkLine()
            var s = raw
            if (s.startsWith("[ ] ")) { line.check = false; s = s.substring(4) }
            else if (s.startsWith("[x] ") || s.startsWith("[X] ")) { line.check = true; s = s.substring(4) }
            parseInline(s, line.runs)
            lines.add(line)
        }
        return lines
    }

    private fun parseInline(s: String, runs: MutableList<MarkRun>) {
        var b = false; var u = false; var st = false
        val hl = ArrayDeque<String>()
        val col = ArrayDeque<String>()
        val sb = StringBuilder()
        fun flush() {
            if (sb.isEmpty()) return
            runs.add(MarkRun(sb.toString(), b, u, st, hl.lastOrNull(), col.lastOrNull()))
            sb.setLength(0)
        }
        var i = 0
        while (i < s.length) {
            val ch = s[i]
            if (ch != '{') { sb.append(ch); i++; continue }
            if (i + 1 < s.length && s[i + 1] == '{') { sb.append('{'); i += 2; continue }
            val end = s.indexOf('}', i + 1)
            if (end < 0) { sb.append(ch); i++; continue }
            val tag = s.substring(i + 1, end)
            var known = true
            when (tag) {
                "b" -> { flush(); b = true }
                "/b" -> { flush(); b = false }
                "u" -> { flush(); u = true }
                "/u" -> { flush(); u = false }
                "s" -> { flush(); st = true }
                "/s" -> { flush(); st = false }
                "/h" -> { flush(); hl.removeLastOrNull() }
                "/c" -> { flush(); col.removeLastOrNull() }
                else -> when {
                    tag.startsWith("h:") && tag.length > 2 -> { flush(); hl.addLast(tag.substring(2)) }
                    tag.startsWith("c:#") && (tag.length == 9 || tag.length == 11) -> { flush(); col.addLast(tag.substring(2)) }
                    else -> known = false
                }
            }
            if (!known) { sb.append(ch); i++; continue }
            i = end + 1
        }
        flush()
    }

    fun serialize(lines: List<MarkLine>): String {
        val sb = StringBuilder()
        lines.forEachIndexed { idx, line ->
            if (idx > 0) sb.append('\n')
            when (line.check) { true -> sb.append("[x] "); false -> sb.append("[ ] "); null -> {} }
            for (r in merge(line.runs)) {
                if (r.text.isEmpty()) continue
                val open = StringBuilder(); val close = StringBuilder()
                if (r.color != null) { open.append("{c:").append(r.color).append('}'); close.insert(0, "{/c}") }
                if (r.highlight != null) { open.append("{h:").append(r.highlight).append('}'); close.insert(0, "{/h}") }
                if (r.bold) { open.append("{b}"); close.insert(0, "{/b}") }
                if (r.underline) { open.append("{u}"); close.insert(0, "{/u}") }
                if (r.strike) { open.append("{s}"); close.insert(0, "{/s}") }
                sb.append(open).append(r.text.replace("{", "{{")).append(close)
            }
        }
        return sb.toString()
    }

    private fun merge(runs: List<MarkRun>): List<MarkRun> {
        val out = ArrayList<MarkRun>()
        for (r in runs) {
            val last = out.lastOrNull()
            if (last != null && last.sameStyle(r)) out[out.size - 1] = last.copy(text = last.text + r.text) else out.add(r)
        }
        return out
    }

    /** 꾸밈을 뺀 글 (체크 상자는 ☐/☑) */
    fun toPlain(text: String?): String {
        if (text.isNullOrEmpty()) return ""
        return parse(text).joinToString("\n") { l ->
            (when (l.check) { true -> "☑ "; false -> "☐ "; null -> "" }) + l.plainText
        }
    }

    fun firstLine(text: String?): String = toPlain(text).split('\n').map { it.trim() }.firstOrNull { it.isNotEmpty() } ?: ""

    fun fromPlain(plain: String?): String = (plain ?: "").replace("{", "{{")

    fun toggleCheck(text: String, lineIndex: Int): String {
        val lines = parse(text)
        if (lineIndex !in lines.indices || lines[lineIndex].check == null) return text
        lines[lineIndex].check = !(lines[lineIndex].check!!)
        return serialize(lines)
    }
}

/** 초성 검색 (ㅈㄱㅂㄱ → 주간보고) */
object Hangul {
    private val CHO = charArrayOf('ㄱ', 'ㄲ', 'ㄴ', 'ㄷ', 'ㄸ', 'ㄹ', 'ㅁ', 'ㅂ', 'ㅃ', 'ㅅ', 'ㅆ', 'ㅇ', 'ㅈ', 'ㅉ', 'ㅊ', 'ㅋ', 'ㅌ', 'ㅍ', 'ㅎ')

    fun isChoseongOnly(s: String) = s.isNotEmpty() && s.all { it in CHO || it.isWhitespace() }

    fun toChoseong(s: String): String = buildString(s.length) {
        for (c in s) if (c in '가'..'힣') append(CHO[(c - '가') / 588]) else append(c)
    }

    fun matches(text: String, query: String): Boolean {
        if (query.isBlank()) return false
        val q = query.trim()
        if (text.contains(q, ignoreCase = true)) return true
        val t = text.replace(" ", "")
        val q2 = q.replace(" ", "")
        if (t.contains(q2, ignoreCase = true)) return true
        if (isChoseongOnly(q2)) return toChoseong(t).contains(q2)
        return false
    }
}
