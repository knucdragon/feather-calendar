package kr.featherx.calendar.core

import java.time.DayOfWeek
import java.time.LocalDate
import java.time.temporal.ChronoUnit

enum class RepeatKind { None, Daily, Weekdays, Weekly, Monthly, Yearly, LunarYearly }

/** 반복 규칙 (PC와 같은 JSON 모양). 시작일을 기준으로 날짜를 펼침 */
class Recurrence(val m: MutableMap<String, Any?> = LinkedHashMap()) {
    init {
        m.putIfAbsent("kind", "None")
        m.putIfAbsent("interval", 1L)
    }

    var kind: RepeatKind
        get() = (m["kind"] as? String)?.let { k -> RepeatKind.entries.firstOrNull { it.name.equals(k, true) } }
            ?: (m["kind"] as? Number)?.let { RepeatKind.entries.getOrNull(it.toInt()) } ?: RepeatKind.None
        set(v) { m["kind"] = v.name }
    var interval: Int get() = m.int("interval") ?: 1; set(v) { m["interval"] = v.toLong() }
    var days: List<DayOfWeek>?
        get() = m.list("days")?.mapNotNull { Dates.dow(it?.toString()) }
        set(v) { m["days"] = v?.let { l -> ArrayList<Any?>(l.map { Dates.dowName(it) }) } }
    var monthDay: Int? get() = m.int("monthDay"); set(v) { m["monthDay"] = v?.toLong() }
    var weekOfMonth: Int? get() = m.int("weekOfMonth"); set(v) { m["weekOfMonth"] = v?.toLong() }
    var until: LocalDate? get() = Dates.date(m.str("until")); set(v) { m["until"] = v?.let(Dates::dateText) }
    var count: Int? get() = m.int("count"); set(v) { m["count"] = v?.toLong() }
    var exceptions: List<LocalDate>?
        get() = m.list("exceptions")?.mapNotNull { Dates.date(it as? String) }
        set(v) { m["exceptions"] = v?.let { l -> ArrayList<Any?>(l.map { Dates.dateText(it) }) } }

    val isNone get() = kind == RepeatKind.None

    @Suppress("UNCHECKED_CAST")
    fun copy() = Recurrence(Json.deepCopy(m) as MutableMap<String, Any?>)

    /** 시작일부터 펼쳐 [from, to] 사이 날짜만 */
    fun occurrences(start: LocalDate, from: LocalDate, to: LocalDate): List<LocalDate> {
        val out = ArrayList<LocalDate>()
        if (kind == RepeatKind.None) {
            if (!start.isBefore(from) && !start.isAfter(to)) out.add(start)
            return out
        }
        val iv = maxOf(1, interval)
        val u = until
        val last = if (u != null && u.isBefore(to)) u else to
        var produced = 0
        val max = count ?: Int.MAX_VALUE
        val exc = exceptions?.takeIf { it.isNotEmpty() }?.toHashSet()
        for (d in raw(start, last, iv)) {
            if (d.isBefore(start)) continue
            if (d.isAfter(last)) break
            produced++
            if (produced > max) break
            if (exc != null && d in exc) continue
            if (!d.isBefore(from)) out.add(d)
        }
        return out
    }

    private fun mondayIndex(d: DayOfWeek) = d.value - 1 // 월 0 … 일 6

    private fun raw(start: LocalDate, last: LocalDate, iv: Int): Sequence<LocalDate> = sequence {
        when (kind) {
            RepeatKind.Daily -> {
                var d = start
                while (!d.isAfter(last)) { yield(d); d = d.plusDays(iv.toLong()) }
            }
            RepeatKind.Weekdays -> {
                var d = start
                while (!d.isAfter(last)) {
                    if (d.dayOfWeek != DayOfWeek.SATURDAY && d.dayOfWeek != DayOfWeek.SUNDAY) yield(d)
                    d = d.plusDays(1)
                }
            }
            RepeatKind.Weekly -> {
                val ds = (days?.takeIf { it.isNotEmpty() } ?: listOf(start.dayOfWeek)).sortedBy { mondayIndex(it) }
                var ws = start.minusDays(mondayIndex(start.dayOfWeek).toLong())
                while (!ws.isAfter(last)) {
                    for (dow in ds) {
                        val d = ws.plusDays(mondayIndex(dow).toLong())
                        if (!d.isBefore(start) && !d.isAfter(last)) yield(d)
                    }
                    ws = ws.plusDays(7L * iv)
                }
            }
            RepeatKind.Monthly -> {
                var i = 0L
                val first = start.withDayOfMonth(1)
                while (true) {
                    val fm = first.plusMonths(i)
                    if (fm.isAfter(last)) break
                    monthlyDate(start, fm.year, fm.monthValue)?.let { yield(it) }
                    i += iv
                }
            }
            RepeatKind.Yearly -> {
                var y = start.year
                while (y <= last.year) {
                    if (!(start.monthValue == 2 && start.dayOfMonth == 29 && !java.time.Year.isLeap(y.toLong())))
                        yield(LocalDate.of(y, start.monthValue, start.dayOfMonth))
                    y += iv
                }
            }
            RepeatKind.LunarYearly -> {
                if (Lunar.inRange(start)) {
                    val l = Lunar.toLunar(start)
                    var y = l.year
                    while (y <= last.year + 1) {
                        val x = Lunar.toSolarClamped(y, l.month, l.day, false)
                        if (x != null) {
                            if (x.isAfter(last)) break
                            yield(x)
                        }
                        y += iv
                    }
                }
            }
            RepeatKind.None -> {}
        }
    }

    private fun monthlyDate(start: LocalDate, year: Int, month: Int): LocalDate? {
        val first = LocalDate.of(year, month, 1)
        val dim = first.lengthOfMonth()
        val wom = weekOfMonth
        if (wom != null && wom != 0) {
            val dow = start.dayOfWeek
            if (wom > 0) {
                val add = (Dates.dowIndex(dow) - Dates.dowIndex(first.dayOfWeek) + 7) % 7
                val d = first.plusDays((add + 7 * (wom - 1)).toLong())
                return if (d.monthValue == month) d else null
            }
            val lastDay = LocalDate.of(year, month, dim)
            val back = (Dates.dowIndex(lastDay.dayOfWeek) - Dates.dowIndex(dow) + 7) % 7
            return lastDay.minusDays(back.toLong())
        }
        val md = monthDay ?: start.dayOfMonth
        if (md == -1) return LocalDate.of(year, month, dim)
        if (md > dim) return null
        return LocalDate.of(year, month, md)
    }

    /** "매주 월·수요일", "매월 15일", "매년 음력 3월 5일" */
    fun describe(start: LocalDate): String {
        fun dowList(): String = (days?.takeIf { it.isNotEmpty() } ?: listOf(start.dayOfWeek))
            .sortedBy { mondayIndex(it) }.joinToString("·") { Dates.ko(it) }
        var text = when (kind) {
            RepeatKind.None -> "반복 안 함"
            RepeatKind.Daily -> if (interval > 1) "${interval}일마다" else "매일"
            RepeatKind.Weekdays -> "평일마다"
            RepeatKind.Weekly -> (if (interval == 2) "격주 " else if (interval > 2) "${interval}주마다 " else "매주 ") + dowList() + "요일"
            RepeatKind.Monthly -> (if (interval > 1) "${interval}개월마다" else "매월") + " " + run {
                val w = weekOfMonth
                if (w != null && w != 0) (if (w > 0) "${w}번째" else "마지막") + " ${Dates.ko(start.dayOfWeek)}요일"
                else if ((monthDay ?: start.dayOfMonth) == -1) "말일" else "${monthDay ?: start.dayOfMonth}일"
            }
            RepeatKind.Yearly -> (if (interval > 1) "${interval}년마다" else "매년") + " ${start.monthValue}월 ${start.dayOfMonth}일"
            RepeatKind.LunarYearly -> if (Lunar.inRange(start)) Lunar.toLunar(start).let { "매년 음력 ${it.month}월 ${it.day}일" } else "매년 음력"
        }
        val u = until
        val c = count
        if (u != null) text += " (${u.year}.${u.monthValue}.${u.dayOfMonth}까지)"
        else if (c != null) text += " (${c}회)"
        return text
    }
}

/** 편집 화면의 '반복' 목록 — 같은 종류를 다시 고르면 기존 규칙을 이어받음 (PC와 같은 규칙) */
object RecurrencePresets {
    val all = listOf(
        "none" to "반복 안 함", "daily" to "매일", "weekdays" to "평일마다 (월~금)", "weekly" to "매주", "biweekly" to "격주",
        "monthly" to "매월 같은 날짜", "monthly-nth" to "매월 N번째 같은 요일", "monthly-last" to "매월 말일", "yearly" to "매년",
        "lunar" to "매년 음력 같은 날",
    )

    fun keyOf(r: Recurrence?): String = if (r == null) "none" else when (r.kind) {
        RepeatKind.Daily -> "daily"
        RepeatKind.Weekdays -> "weekdays"
        RepeatKind.Weekly -> if (r.interval == 2) "biweekly" else "weekly"
        RepeatKind.Monthly -> if ((r.weekOfMonth ?: 0) != 0) "monthly-nth" else if (r.monthDay == -1) "monthly-last" else "monthly"
        RepeatKind.Yearly -> "yearly"
        RepeatKind.LunarYearly -> "lunar"
        RepeatKind.None -> "none"
    }

    fun nthOf(d: LocalDate): Int { val n = (d.dayOfMonth - 1) / 7 + 1; return if (n > 4) -1 else n }

    fun build(key: String, start: LocalDate, existing: Recurrence?, existingStart: LocalDate?, until: LocalDate?): Recurrence? {
        if (key == "none") return null
        val r: Recurrence
        if (existing != null && keyOf(existing) == key) {
            r = existing.copy()
            val ds = r.days
            if (r.kind == RepeatKind.Weekly && existingStart != null && (ds.isNullOrEmpty() || ds.size == 1 && ds[0] == existingStart.dayOfWeek))
                r.days = listOf(start.dayOfWeek)
            val md = r.monthDay
            if (r.kind == RepeatKind.Monthly && md != null && md > 0 && existingStart != null && md == existingStart.dayOfMonth) r.monthDay = null
            val w = r.weekOfMonth
            if (r.kind == RepeatKind.Monthly && w != null && w > 0) r.weekOfMonth = nthOf(start)
        } else {
            r = Recurrence()
            when (key) {
                "daily" -> r.kind = RepeatKind.Daily
                "weekdays" -> r.kind = RepeatKind.Weekdays
                "weekly" -> { r.kind = RepeatKind.Weekly; r.days = listOf(start.dayOfWeek) }
                "biweekly" -> { r.kind = RepeatKind.Weekly; r.interval = 2; r.days = listOf(start.dayOfWeek) }
                "monthly" -> r.kind = RepeatKind.Monthly
                "monthly-nth" -> { r.kind = RepeatKind.Monthly; r.weekOfMonth = nthOf(start) }
                "monthly-last" -> { r.kind = RepeatKind.Monthly; r.monthDay = -1 }
                "yearly" -> r.kind = RepeatKind.Yearly
                "lunar" -> r.kind = RepeatKind.LunarYearly
                else -> return null
            }
        }
        if (until != null) { r.until = until; r.count = null } else r.until = null
        return r
    }
}

internal fun LocalDate.daysUntil(other: LocalDate): Long = ChronoUnit.DAYS.between(this, other)
