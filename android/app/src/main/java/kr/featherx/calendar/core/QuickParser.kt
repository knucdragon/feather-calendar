package kr.featherx.calendar.core

import java.time.DayOfWeek
import java.time.LocalDate
import java.time.LocalTime
import java.util.regex.Matcher
import java.util.regex.Pattern

enum class QuickKind { Event, Todo, Memo }

class QuickResult(var date: LocalDate) {
    var kind = QuickKind.Event
    var title = ""
    var dateGiven = false
    var start: LocalTime? = null
    var end: LocalTime? = null
    var recurrence: Recurrence? = null
    var category: String? = null
    var isDeadline = false
    var lunar = false
    val allDay get() = start == null

    fun describe(): String {
        val parts = ArrayList<String>()
        parts.add(when (kind) { QuickKind.Todo -> "할 일"; QuickKind.Memo -> "메모"; else -> if (isDeadline) "마감" else "일정" })
        parts.add("${date.monthValue}월 ${date.dayOfMonth}일(${Dates.ko(date.dayOfWeek)})")
        start?.let { s -> parts.add(end?.let { e -> "${fmt(s)}~${fmt(e)}" } ?: fmt(s)) }
        recurrence?.let { parts.add(it.describe(date)) }
        category?.let { parts.add("#$it") }
        return parts.joinToString(" · ")
    }

    private fun fmt(t: LocalTime) = (if (t.hour < 12) "오전 " else "오후 ") + (if (t.hour % 12 == 0) 12 else t.hour % 12) + "시" + (if (t.minute > 0) " ${t.minute}분" else "")
}

/**
 * 한국어 한 줄 입력을 일정·할 일로 (인터넷 없이) — PC판과 같은 규칙.
 * 예) "내일 오후 3시 주간회의", "다음주 화요일 10시~12시 투자심의", "할일 보고서 마감 12/15", "매주 월요일 9시 팀회의 #업무"
 */
object QuickParser {
    private const val DOW_KO = "일월화수목금토"

    private fun p(re: String, flags: Int = 0): Pattern = Pattern.compile(re, flags)
    private fun dow(ko: String): DayOfWeek? = DOW_KO.indexOf(ko).takeIf { it >= 0 }?.let { if (it == 0) DayOfWeek.SUNDAY else DayOfWeek.of(it) }
    private fun idx(d: DayOfWeek) = Dates.dowIndex(d)
    private fun cut(s: String, m: Matcher): String = s.substring(0, m.start()) + " " + s.substring(m.end())
    private fun find(re: String, s: String, flags: Int = 0): Matcher? = p(re, flags).matcher(s).takeIf { it.find() }
    private fun g(m: Matcher, i: Int): String = m.group(i) ?: ""
    private fun gs(m: Matcher, i: Int): Boolean = m.group(i) != null

    fun parse(input: String?, today: LocalDate): QuickResult {
        val r = QuickResult(today)
        var s = " " + (input ?: "").trim() + " "

        find("^\\s*(할\\s?일|투두|todo|to-do)\\s*[:：]?\\s*", s, Pattern.CASE_INSENSITIVE)?.let { r.kind = QuickKind.Todo; s = " " + s.substring(it.end()) }
            ?: find("^\\s*메모\\s*[:：]\\s*", s)?.let { r.kind = QuickKind.Memo; s = " " + s.substring(it.end()) }

        find("\\s#(\\S+)", s)?.let { r.category = g(it, 1); s = s.substring(0, it.start()) + s.substring(it.end()) + " " }

        if (find("마감|데드라인|기한|제출일", s) != null) r.isDeadline = true

        s = parseRecurrence(s, r)
        s = parseDate(s, r, today)
        s = parseTime(s, r)

        val rec = r.recurrence
        if (rec != null && rec.kind == RepeatKind.Weekly && !rec.days.isNullOrEmpty() && !r.dateGiven) {
            val target = rec.days!!.minBy { (idx(it) - idx(today.dayOfWeek) + 7) % 7 }
            r.date = today.plusDays(((idx(target) - idx(today.dayOfWeek) + 7) % 7).toLong())
        }
        val md = rec?.monthDay
        if (rec != null && rec.kind == RepeatKind.Monthly && md != null && md > 0 && !r.dateGiven) {
            val first = today.withDayOfMonth(1)
            for (i in 0 until 13) {
                val m = first.plusMonths(i.toLong())
                if (md > m.lengthOfMonth()) continue
                val cand = m.withDayOfMonth(md)
                if (cand.isBefore(today)) continue
                r.date = cand
                break
            }
            if (md <= 28) rec.monthDay = null
        }

        var title = s.replace(Regex("\\s+"), " ").trim()
        title = title.replace(Regex("^(에|에는|부터|까지|에서)\\s+"), "")
        title = title.replace(Regex("\\s+(에|에는|까지|부터)$"), "")
        title = title.trim(' ', ',', '.', '-', '~', ':')
        if (r.kind == QuickKind.Event && r.start == null && !r.dateGiven && r.recurrence == null && !r.isDeadline) r.kind = QuickKind.Todo
        r.title = title.ifEmpty { if (r.kind == QuickKind.Todo) "할 일" else "새 일정" }
        return r
    }

    private fun rec(kind: RepeatKind) = Recurrence().also { it.kind = kind }

    private fun parseRecurrence(s: String, r: QuickResult): String {
        find("(매일|날마다)", s)?.let { r.recurrence = rec(RepeatKind.Daily); return cut(s, it) }
        find("(평일마다|매주\\s?평일|평일\\s?매일|주중\\s?매일)", s)?.let { r.recurrence = rec(RepeatKind.Weekdays); return cut(s, it) }
        find("(매주|격주|(\\d)주마다)\\s?(([일월화수목금토])(?:요일|(?=\\s?[,·/、]))(?:\\s?[,·/、]\\s?|\\s?(?:와|과|하고)\\s?)?)+", s)?.let { m ->
            val days = ArrayList<DayOfWeek>()
            val body = m.group().substring(g(m, 1).length)
            val dm = p("([일월화수목금토])(?:요일|(?=\\s?[,·/、]))").matcher(body)
            while (dm.find()) dow(dm.group(1) ?: continue)?.let { if (it !in days) days.add(it) }
            val interval = if (g(m, 1) == "격주") 2 else if (gs(m, 2)) g(m, 2).toInt() else 1
            r.recurrence = rec(RepeatKind.Weekly).also { it.days = days; it.interval = interval }
            return cut(s, m)
        }
        find("(매주|격주)", s)?.let { m -> r.recurrence = rec(RepeatKind.Weekly).also { it.interval = if (m.group() == "격주") 2 else 1 }; return cut(s, m) }
        find("(매월|매달)\\s?(말일|마지막\\s?날)", s)?.let { r.recurrence = rec(RepeatKind.Monthly).also { x -> x.monthDay = -1 }; return cut(s, it) }
        find("(매월|매달)\\s?(\\d{1,2})\\s?일", s)?.let { m -> r.recurrence = rec(RepeatKind.Monthly).also { it.monthDay = g(m, 2).toInt() }; return cut(s, m) }
        find("(매월|매달)", s)?.let { r.recurrence = rec(RepeatKind.Monthly); return cut(s, it) }
        find("(매년|해마다)", s)?.let { r.recurrence = rec(RepeatKind.Yearly); return cut(s, it) }
        return s
    }

    private fun safeDate(y: Int, m: Int, d: Int): LocalDate { val f = LocalDate.of(y, m, 1); return f.withDayOfMonth(minOf(d, f.lengthOfMonth())) }

    private fun tryDate(y: Int, m: Int, d: Int): LocalDate? {
        if (y < 1900 || y > 2200 || m < 1 || m > 12 || d < 1) return null
        val f = LocalDate.of(y, m, 1)
        return if (d > f.lengthOfMonth()) null else f.withDayOfMonth(d)
    }

    private fun parseDate(s: String, r: QuickResult, today: LocalDate): String {
        find("음력\\s?(윤\\s?)?(\\d{1,2})\\s?월\\s?(\\d{1,2})\\s?일", s)?.let { m ->
            val mo = g(m, 2).toInt(); val d = g(m, 3).toInt(); val leap = gs(m, 1)
            val ly = if (Lunar.inRange(today)) Lunar.toLunar(today).year else today.year
            var sol = Lunar.toSolarClamped(ly, mo, d, leap)
            if (sol == null || sol.isBefore(today)) sol = Lunar.toSolarClamped(ly + 1, mo, d, leap)
            if (sol != null) {
                r.date = sol; r.dateGiven = true; r.lunar = true
                if (r.recurrence?.kind == RepeatKind.Yearly) r.recurrence!!.kind = RepeatKind.LunarYearly
            }
            return cut(s, m)
        }
        find("(\\d{4})\\s?[년.\\-/]\\s?(\\d{1,2})\\s?[월.\\-/]\\s?(\\d{1,2})\\s?일?", s)?.let { m ->
            tryDate(g(m, 1).toInt(), g(m, 2).toInt(), g(m, 3).toInt())?.let { r.date = it; r.dateGiven = true; return cut(s, m) }
        }
        (find("(?<![\\d.:])(\\d{1,2})\\s?월\\s?(\\d{1,2})\\s?일", s) ?: find("(?<![\\d.:])(\\d{1,2})\\s?[/.]\\s?(\\d{1,2})(?![\\d:]|\\s?[시분%])", s))?.let { m ->
            val mo = g(m, 1).toInt(); val d = g(m, 2).toInt()
            var x = tryDate(today.year, mo, d)
            if (x != null) {
                if (x.isBefore(today.minusDays(30))) x = tryDate(today.year + 1, mo, d) ?: x
                r.date = x; r.dateGiven = true; return cut(s, m)
            }
        }
        find("(다음\\s?달|담달|이번\\s?달)\\s?(\\d{1,2})\\s?일", s)?.let { m ->
            val base = if (g(m, 1).startsWith("이번")) today else today.plusMonths(1)
            r.date = safeDate(base.year, base.monthValue, g(m, 2).toInt()); r.dateGiven = true
            return cut(s, m)
        }
        find("(이번\\s?주|금주|다음\\s?주|담주|다다음\\s?주|저번\\s?주|지난\\s?주)\\s?([일월화수목금토])요일", s)?.let { m ->
            val weeks = when (g(m, 1).replace(" ", "")) { "다음주", "담주" -> 1; "다다음주" -> 2; "저번주", "지난주" -> -1; else -> 0 }
            val target = dow(g(m, 2))!!
            val monday = today.minusDays((today.dayOfWeek.value - 1).toLong()).plusWeeks(weeks.toLong())
            r.date = monday.plusDays((target.value - 1).toLong()); r.dateGiven = true
            return cut(s, m)
        }
        for ((pat, days) in listOf("(오늘|금일)" to 0, "(내일|낼|명일)" to 1, "(모레|모래)" to 2, "글피" to 3, "(어제|어저께)" to -1, "그저께|그제" to -2)) {
            find("(?<![가-힣])$pat", s)?.let { r.date = today.plusDays(days.toLong()); r.dateGiven = true; return cut(s, it) }
        }
        find("(\\d{1,3})\\s?(일|주|달|개월)\\s?(후|뒤)", s)?.let { m ->
            val n = g(m, 1).toLong()
            r.date = when (g(m, 2)) { "일" -> today.plusDays(n); "주" -> today.plusWeeks(n); else -> today.plusMonths(n) }
            r.dateGiven = true
            return cut(s, m)
        }
        find("(이번\\s?)?주말", s)?.let { m ->
            r.date = today.plusDays(((6 - idx(today.dayOfWeek) + 7) % 7).toLong()); r.dateGiven = true; return cut(s, m)
        }
        if (r.recurrence == null) find("(?<![가-힣])([일월화수목금토])요일", s)?.let { m ->
            val target = dow(g(m, 1))!!
            r.date = today.plusDays(((idx(target) - idx(today.dayOfWeek) + 7) % 7).toLong()); r.dateGiven = true
            return cut(s, m)
        }
        find("(?<![\\d월])\\s(\\d{1,2})\\s?일(?![간])", s)?.let { m ->
            val d = g(m, 1).toInt()
            if (d in 1..31) {
                var x = safeDate(today.year, today.monthValue, d)
                if (x.isBefore(today)) { val nm = today.plusMonths(1); x = safeDate(nm.year, nm.monthValue, d) }
                r.date = x; r.dateGiven = true; return cut(s, m)
            }
        }
        return s
    }

    private const val PERIOD = "(오전|오후|아침|점심|저녁|밤|새벽|낮)"

    private fun toHour(period: String?, h: Int): Int = when (period) {
        "오전", "아침", "새벽" -> if (h == 12) 0 else h
        "오후", "저녁", "밤", "낮" -> if (h < 12) h + 12 else h
        "점심" -> if (h <= 5) h + 12 else h
        else -> if (h in 1..6) h + 12 else h // 시간대 말이 없으면 1~6시는 오후 (업무 시간 기준)
    }

    private fun timeOf(period: String, hour: String, colonMin: String, half: String, min: String): Pair<Int, Int> {
        val h = hour.toInt()
        var mi = 0
        if (colonMin.isNotEmpty()) mi = colonMin.toInt() else if (half == "반") mi = 30 else if (min.isNotEmpty()) mi = min.toInt()
        if (h > 12 || colonMin.isNotEmpty() && period.isEmpty() && h >= 7) return h to mi
        return toHour(period.ifEmpty { null }, h) to mi
    }

    private fun parseTime(input: String, r: QuickResult): String {
        var s = input
        val one = "$PERIOD?\\s?(\\d{1,2})(?:\\s?:\\s?(\\d{2})|\\s?시(?!간)(?:\\s?(반|(\\d{1,2})\\s?분))?)"
        find("$one\\s?(?:~|-|–|부터)\\s?$one(?:\\s?까지)?", s)?.let { m ->
            val (h1, m1) = timeOf(g(m, 1), g(m, 2), g(m, 3), g(m, 4), g(m, 5))
            val p2 = if (g(m, 6).isNotEmpty()) g(m, 6) else g(m, 1)
            var (h2, mi2) = timeOf(p2, g(m, 7), g(m, 8), g(m, 9), g(m, 10))
            if (g(m, 1).isEmpty() && h2 < h1 && h2 + 12 < 24 && (g(m, 7).toIntOrNull() ?: 99) <= 12) h2 += 12
            if (h1 < 24 && h2 < 24 && m1 < 60 && mi2 < 60) {
                r.start = LocalTime.of(h1, m1)
                var e = LocalTime.of(h2, mi2)
                if (!e.isAfter(r.start)) e = r.start!!.plusHours(1)
                r.end = e
                return cut(s, m)
            }
        }
        val noon = find("정오", s); val midnight = find("자정", s)
        if (noon != null) { r.start = LocalTime.NOON; s = cut(s, noon) }
        else if (midnight != null) { r.start = LocalTime.MIDNIGHT; s = cut(s, midnight) }
        else {
            val m = find(one, s)
            if (m != null) {
                val (h, mi) = timeOf(g(m, 1), g(m, 2), g(m, 3), g(m, 4), g(m, 5))
                if (h < 24 && mi < 60) { r.start = LocalTime.of(h, mi); s = cut(s, m) }
            } else if (r.kind != QuickKind.Todo) {
                find("(점심|저녁)(?:\\s?(?:시간|때))?(?=\\s)", s)?.let { mm ->
                    r.start = if (g(mm, 1) == "점심") LocalTime.NOON else LocalTime.of(18, 30)
                    s = cut(s, mm)
                }
            }
        }
        val st = r.start
        if (st != null && r.end == null) {
            val d1 = find("(\\d{1,2})\\s?시간(\\s?(\\d{1,2})\\s?분)?\\s?(동안)?", s)
            if (d1 != null) {
                r.end = st.plusHours(g(d1, 1).toLong()).plusMinutes(if (gs(d1, 3)) g(d1, 3).toLong() else 0)
                s = cut(s, d1)
            } else find("(\\d{1,3})\\s?분\\s?(간|동안)", s)?.let { d2 ->
                r.end = st.plusMinutes(g(d2, 1).toLong())
                s = cut(s, d2)
            }
        }
        return s
    }
}
