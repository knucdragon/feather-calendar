package kr.featherx.calendar.ui

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Color
import android.graphics.Typeface
import android.text.Editable
import android.text.Spannable
import android.text.SpannableStringBuilder
import android.text.Spanned
import android.text.TextWatcher
import android.text.style.BackgroundColorSpan
import android.text.style.ForegroundColorSpan
import android.text.style.StrikethroughSpan
import android.text.style.StyleSpan
import android.text.style.UnderlineSpan
import android.view.Gravity
import android.view.MotionEvent
import android.widget.EditText
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.res.ResourcesCompat
import kr.featherx.calendar.R
import kr.featherx.calendar.core.MarkLine
import kr.featherx.calendar.core.MarkRun
import kr.featherx.calendar.core.Markup
import kr.featherx.calendar.core.Palette

/**
 * 형광펜·굵게·체크 상자가 되는 메모 입력칸. 저장은 깃털 표시글(PC와 같은 모양).
 * 체크 상자는 줄 앞 "☐ "/"☑ " 글자 — 누르면 켜고 끔. 다른 앱에서 붙여 넣으면 글자만.
 */
@SuppressLint("AppCompatCustomView")
class MarkupEditText(ctx: Context) : EditText(ctx) {
    var onChanged: (() -> Unit)? = null
    private var loading = false

    init {
        background = null
        gravity = Gravity.TOP or Gravity.START
        textSize = 15f
        setPadding(0, 0, 0, 0)
        runCatching { typeface = ResourcesCompat.getFont(ctx, R.font.pretendard_regular) }
        addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun afterTextChanged(s: Editable?) { if (!loading) onChanged?.invoke() }
        })
    }

    override fun onTextContextMenuItem(id: Int): Boolean =
        super.onTextContextMenuItem(if (id == android.R.id.paste) android.R.id.pasteAsPlainText else id)

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (event.action == MotionEvent.ACTION_UP) {
            val off = getOffsetForPosition(event.x, event.y)
            val t = text ?: return super.onTouchEvent(event)
            val lineStart = t.lastIndexOf('\n', (off - 1).coerceAtLeast(0)).let { if (off == 0) 0 else it + 1 }
            if (lineStart < t.length && (t[lineStart] == '☐' || t[lineStart] == '☑') && off <= lineStart + 1) {
                t.replace(lineStart, lineStart + 1, if (t[lineStart] == '☐') "☑" else "☐")
                return true
            }
        }
        return super.onTouchEvent(event)
    }

    fun load(markup: String?) {
        loading = true
        setText(toSpans(markup), BufferType.EDITABLE)
        loading = false
    }

    fun markup(): String = fromSpans(text ?: SpannableStringBuilder())

    /** 고른 글자(없으면 그 줄)에 형광펜 */
    fun highlight(key: String?) {
        val t = text ?: return
        var (s, e) = selectionStart to selectionEnd
        if (s == e) { s = t.lastIndexOf('\n', (s - 1).coerceAtLeast(0)).let { if (selectionStart == 0) 0 else it + 1 }; e = t.indexOf('\n', s).let { if (it < 0) t.length else it } }
        if (s >= e) return
        for (sp in t.getSpans(s, e, BackgroundColorSpan::class.java)) splitRemove(t, sp, s, e)
        if (key != null) t.setSpan(BackgroundColorSpan(Color.parseColor(Palette.highlighterHex(key))), s, e, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
        onChanged?.invoke()
    }

    fun toggleBold() {
        val t = text ?: return
        val s = selectionStart; val e = selectionEnd
        if (s >= e) return
        val existing = t.getSpans(s, e, StyleSpan::class.java).filter { it.style == Typeface.BOLD }
        if (existing.isNotEmpty()) existing.forEach { splitRemove(t, it, s, e) }
        else t.setSpan(StyleSpan(Typeface.BOLD), s, e, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
        onChanged?.invoke()
    }

    fun toggleCheckLine() {
        val t = text ?: return
        val c = selectionStart.coerceAtLeast(0)
        val ls = if (c == 0) 0 else t.lastIndexOf('\n', c - 1) + 1
        if (ls < t.length && (t[ls] == '☐' || t[ls] == '☑')) t.delete(ls, minOf(t.length, ls + 2))
        else t.insert(ls, "☐ ")
    }

    /** 스팬 하나에서 [s,e) 부분만 빼기 (앞뒤는 남김) */
    private fun splitRemove(t: Editable, sp: Any, s: Int, e: Int) {
        val a = t.getSpanStart(sp); val b = t.getSpanEnd(sp)
        t.removeSpan(sp)
        val copy = { when (sp) { is BackgroundColorSpan -> BackgroundColorSpan(sp.backgroundColor); is StyleSpan -> StyleSpan(sp.style); else -> null } }
        if (a < s) copy()?.let { t.setSpan(it, a, s, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE) }
        if (b > e) copy()?.let { t.setSpan(it, e, b, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE) }
    }

    companion object {
        fun toSpans(markup: String?): SpannableStringBuilder {
            val sb = SpannableStringBuilder()
            Markup.parse(markup).forEachIndexed { i, line ->
                if (i > 0) sb.append('\n')
                when (line.check) { true -> sb.append("☑ "); false -> sb.append("☐ "); null -> {} }
                for (r in line.runs) {
                    val st = sb.length
                    sb.append(r.text)
                    val en = sb.length
                    fun set(x: Any) = sb.setSpan(x, st, en, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
                    if (r.bold) set(StyleSpan(Typeface.BOLD))
                    if (r.underline) set(UnderlineSpan())
                    if (r.strike) set(StrikethroughSpan())
                    r.highlight?.let { set(BackgroundColorSpan(Color.parseColor(Palette.highlighterHex(it)))) }
                    r.color?.let { c -> runCatching { set(ForegroundColorSpan(Color.parseColor(c))) } }
                }
            }
            return sb
        }

        private fun nearestHighlighter(c: Int): String = Palette.highlighters.minBy {
            val h = Color.parseColor(it.hex)
            val dr = Color.red(h) - Color.red(c); val dg = Color.green(h) - Color.green(c); val db = Color.blue(h) - Color.blue(c)
            dr * dr + dg * dg + db * db
        }.key

        fun fromSpans(t: Spanned): String {
            val lines = ArrayList<MarkLine>()
            var start = 0
            val s = t.toString()
            while (true) {
                val nl = s.indexOf('\n', start)
                val end = if (nl < 0) s.length else nl
                val line = MarkLine()
                var i = start
                while (i < end) {
                    // 같은 꾸밈이 이어지는 만큼 묶음
                    val style = styleAt(t, i)
                    var j = i + 1
                    while (j < end && styleAt(t, j) == style) j++
                    line.runs.add(MarkRun(s.substring(i, j), style.bold, style.underline, style.strike, style.highlight, style.color))
                    i = j
                }
                // 줄 앞 체크 상자 글자 → 체크 표시
                val first = line.runs.firstOrNull()
                if (first != null && (first.text.startsWith("☐") || first.text.startsWith("☑"))) {
                    line.check = first.text.startsWith("☑")
                    val rest = first.text.substring(1).trimStart(' ')
                    if (rest.isEmpty()) line.runs.removeAt(0) else line.runs[0] = first.copy(text = rest)
                }
                lines.add(line)
                if (nl < 0) break
                start = nl + 1
            }
            while (lines.isNotEmpty() && lines.last().check == null && lines.last().plainText.isEmpty()) lines.removeAt(lines.size - 1)
            return Markup.serialize(lines)
        }

        private data class St(val bold: Boolean, val underline: Boolean, val strike: Boolean, val highlight: String?, val color: String?)

        private fun styleAt(t: Spanned, i: Int): St {
            var b = false; var u = false; var st = false; var hl: String? = null; var col: String? = null
            for (sp in t.getSpans(i, i + 1, Any::class.java)) {
                if (t.getSpanStart(sp) > i || t.getSpanEnd(sp) <= i) continue
                if ((t.getSpanFlags(sp) and Spanned.SPAN_COMPOSING) != 0) continue // 글자 조합 중 밑줄은 꾸밈이 아님
                when (sp) {
                    is StyleSpan -> if (sp.style == Typeface.BOLD || sp.style == Typeface.BOLD_ITALIC) b = true
                    is UnderlineSpan -> if (sp.javaClass == UnderlineSpan::class.java) u = true
                    is StrikethroughSpan -> st = true
                    is BackgroundColorSpan -> if (Color.alpha(sp.backgroundColor) > 40) hl = nearestHighlighter(sp.backgroundColor)
                    is ForegroundColorSpan -> col = "#%06X".format(sp.foregroundColor and 0xFFFFFF)
                }
            }
            return St(b, u, st, hl, col)
        }
    }
}

/** 표시글 편집 칸 + 꾸미기 도구 줄 (형광펜 6색 · 굵게 · 체크 상자) */
@Composable
fun MarkupField(initial: String?, minH: Dp = 120.dp, placeholder: String = "메모", onChange: (String) -> Unit) {
    val f = F.c
    var editor by remember { mutableStateOf<MarkupEditText?>(null) }
    Column(Modifier.fillMaxWidth()) {
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            for (h in Palette.highlighters) {
                Box(Modifier.padding(end = 7.dp).size(24.dp).clip(CircleShape).background(hexColor(h.hex)).border(1.dp, androidx.compose.ui.graphics.Color.Black.copy(alpha = 0.08f), CircleShape)
                    .clickable { editor?.highlight(h.key) })
            }
            ToolText("지움") { editor?.highlight(null) }
            ToolText("굵게", bold = true) { editor?.toggleBold() }
            ToolText("☑ 체크") { editor?.toggleCheckLine() }
        }
        AndroidView(
            factory = { ctx ->
                MarkupEditText(ctx).apply {
                    load(initial)
                    hint = placeholder
                    setTextColor(f.ink.toArgb())
                    setHintTextColor(f.sub.toArgb())
                    minHeight = (minH.value * ctx.resources.displayMetrics.density).toInt()
                    onChanged = { onChange(markup()) }
                    editor = this
                }
            },
            modifier = Modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(f.surface).border(1.dp, f.line, RoundedCornerShape(12.dp)).padding(12.dp),
        )
    }
}

@Composable
private fun ToolText(text: String, bold: Boolean = false, onClick: () -> Unit) {
    Text(text, fontSize = 13.sp, fontWeight = if (bold) FontWeight.Bold else FontWeight.Normal, color = F.c.ink,
        modifier = Modifier.padding(end = 6.dp).clip(RoundedCornerShape(8.dp)).background(F.c.surface).border(1.dp, F.c.line, RoundedCornerShape(8.dp))
            .clickable(onClick = onClick).padding(horizontal = 9.dp, vertical = 4.dp))
}
