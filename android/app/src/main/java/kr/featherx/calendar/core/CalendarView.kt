package kr.featherx.calendar.core

import java.time.DayOfWeek
import java.time.Duration
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.LocalTime

enum class EntrySource { Local, Phone }

/** 폰 캘린더(구글 등) 일정 한 건 */
data class ExtEvent(
    /** "계정|달력|일정" — PC의 구글 일정 키와 같은 모양 (덧붙임 메모가 기기끼리 이어지게) */
    val key: String,
    val title: String,
    val start: LocalDateTime,
    /** 끝 (종일 일정은 다음 날 0시 — 끝 날짜 미포함) */
    val end: LocalDateTime,
    val allDay: Boolean,
    val color: String,
    val location: String?,
    val description: String?,
    val calendarName: String?,
    val editable: Boolean,
    val recurring: Boolean,
    val reminders: List<Int>,
    val eventId: Long,
    val calendarId: Long,
    val beginMillis: Long,
) {
    val startDate: LocalDate get() = start.toLocalDate()
    val lastDate: LocalDate
        get() = if (allDay || end.toLocalTime() == LocalTime.MIDNIGHT && end.isAfter(start)) end.minusNanos(1).toLocalDate()
        else (if (end.isBefore(start)) start else end).toLocalDate()
}

/** 폰 캘린더 읽기 (안드로이드 쪽에서 채움, 시험에서는 가짜) */
interface ExternalSource {
    fun eventsBetween(from: LocalDate, to: LocalDate): List<ExtEvent>
}

class EventEntry(
    val source: EntrySource, val title: String, val start: LocalDateTime, val end: LocalDateTime, val allDay: Boolean,
    val color: String, val location: String?, val isDeadline: Boolean, val recurring: Boolean, val highlight: String?,
    val hasNote: Boolean, val ref: String, val occurrenceDate: LocalDate, val reminders: List<Int>, val calendarName: String?,
    val editable: Boolean = true, val ext: ExtEvent? = null,
) {
    var overlaps = false
    val isTimed get() = !allDay
    val timeLabel: String get() = if (allDay) "종일" else "%02d:%02d".format(start.hour, start.minute)
}

class TodoEntry(val item: TodoItem, val shownOn: LocalDate, val done: Boolean, val carriedDays: Int, val color: String)

class DayData(
    val date: LocalDate, val holidayName: String?, val isWorkday: Boolean, val lunarLabel: String, val highlight: String?, val memo: DayMemoItem?,
) {
    val isHoliday get() = holidayName != null
    val events = ArrayList<EventEntry>()
    val todos = ArrayList<TodoEntry>()
    val hasDeadline get() = events.any { it.isDeadline } || todos.any { it.item.isDeadline && !it.done }
}

class DeadlineEntry(val title: String, val date: LocalDate, val daysLeft: Int, val ref: String, val source: EntrySource, val isTodo: Boolean) {
    val label: String get() = if (daysLeft == 0) "D-day" else if (daysLeft > 0) "D-$daysLeft" else "D+${-daysLeft}"
}

class ReminderDue(val key: String, val at: LocalDateTime, val title: String, val body: String, val date: LocalDate, val ref: String, val kind: String)

/** 보기 범위·알림 설정 (기기마다 따로) */
interface ViewScope {
    fun isCategoryVisible(categoryId: String?): Boolean
    val showLunar: Boolean
    val workDays: Set<DayOfWeek>
    val deadlineSteps: List<Int>
    val deadlineHour: Int
    val phoneReminders: Boolean
}

/** 저장소·폰 캘린더·보기 범위를 합쳐 날짜별 화면 자료를 만듦 (PC와 같은 규칙) */
class CalendarView(private val store: DataStore, private val external: ExternalSource?, private val scope: ViewScope) {

    private fun categories() = store.live<CategoryItem>().associateBy { it.id }

    private fun colorFor(i: Item, cats: Map<String, CategoryItem>, own: String?, fallback: String): String =
        own ?: i.categoryId?.let { cats[it]?.color } ?: fallback

    fun build(from: LocalDate, to: LocalDate, today: LocalDate): LinkedHashMap<LocalDate, DayData> {
        val cats = categories()
        val days = LinkedHashMap<LocalDate, DayData>()
        val memos = store.live<DayMemoItem>().filter { !it.date.isBefore(from) && !it.date.isAfter(to) }.associateBy { it.date }
        val highlights = store.live<HighlightItem>().filter { !it.date.isBefore(from) && !it.date.isAfter(to) }.associate { it.date to it.color }
        var d = from
        while (!d.isAfter(to)) {
            val memo = memos[d]?.takeIf { scope.isCategoryVisible(it.categoryId) }
            days[d] = DayData(
                d, KoreanHolidays.nameOf(d), WorkCalendar.isWorkday(d, scope.workDays),
                if (scope.showLunar && Lunar.inRange(d)) Lunar.shortLabel(d) else "", highlights[d], memo,
            )
            d = d.plusDays(1)
        }

        // 내 일정
        for (ev in store.live<EventItem>().filter { scope.isCategoryVisible(it.categoryId) }) {
            for (occ in occurrences(ev, from, to)) for (day in span(occ.first, occ.second, ev.allDay)) {
                val dd = days[day] ?: continue
                dd.events.add(EventEntry(
                    EntrySource.Local, ev.title, occ.first, occ.second, ev.allDay, colorFor(ev, cats, ev.color, "#3B82F6"), ev.location,
                    ev.isDeadline, ev.recurrence?.isNone == false, ev.highlight, !ev.note.isNullOrBlank(), ev.id, occ.first.toLocalDate(),
                    ev.reminders, ev.categoryId?.let { cats[it]?.name } ?: "내 일정",
                ))
            }
        }

        // 폰 캘린더 (+ 형광펜·메모 덧붙임)
        val ext = external
        if (ext != null) {
            val notes = store.live<AnnotationItem>().associateBy { it.googleKey }
            for (g in runCatching { ext.eventsBetween(from, to) }.getOrDefault(emptyList())) {
                val an = notes[g.key]
                var day = if (g.startDate.isBefore(from)) from else g.startDate
                while (!day.isAfter(g.lastDate) && !day.isAfter(to)) {
                    days[day]?.events?.add(EventEntry(
                        EntrySource.Phone, g.title, g.start, g.end, g.allDay, g.color, g.location, an?.isDeadline ?: false, g.recurring,
                        an?.highlight, !an?.note.isNullOrBlank(), g.key, g.startDate, g.reminders, g.calendarName, g.editable, g,
                    ))
                    day = day.plusDays(1)
                }
            }
        }

        // 할 일 (이월·반복)
        for (t in store.live<TodoItem>().filter { scope.isCategoryVisible(it.categoryId) }) {
            val color = colorFor(t, cats, null, "#10B981")
            val date = t.date
            if (date == null) {
                if (!t.done) days[today]?.todos?.add(TodoEntry(t, today, false, 0, color))
                continue
            }
            if (t.isRecurring) {
                val done = t.doneDates.toHashSet()
                for (o in t.recurrence!!.occurrences(date, from, to)) days[o]?.todos?.add(TodoEntry(t, o, o in done, 0, color))
                continue
            }
            if (!t.done && t.carryOver && date.isBefore(today)) {
                days[today]?.todos?.add(TodoEntry(t, today, false, date.daysUntil(today).toInt(), color))
                days[date]?.todos?.add(TodoEntry(t, date, false, -1, color))
                continue
            }
            days[date]?.todos?.add(TodoEntry(t, date, t.done, 0, color))
        }

        for (day in days.values) {
            day.events.sortWith(compareBy<EventEntry>({ !it.allDay }, { it.start }, { it.title }))
            markOverlaps(day.events)
            day.todos.sortWith(compareBy<TodoEntry>({ it.done }, { !it.item.isDeadline }, { it.item.order }))
        }
        return days
    }

    /** 새 일정·고친 일정이 겹치는 다른 일정 (제목들) */
    fun findOverlaps(start: LocalDateTime, end: LocalDateTime, exceptRef: String?): List<String> {
        val from = start.toLocalDate()
        val to = (if (end.isAfter(start)) end.minusNanos(1) else start).toLocalDate()
        val hits = LinkedHashSet<String>()
        for (e in build(from, to, LocalDate.now()).values.flatMap { it.events }) {
            if (!e.isTimed || e.ref == exceptRef) continue
            if (e.start.isBefore(end) && start.isBefore(e.end)) hits.add("%02d:%02d %s".format(e.start.hour, e.start.minute, e.title))
        }
        return hits.toList()
    }

    /** 다가오는 마감 (지난 지 3일까지) */
    fun upcomingDeadlines(today: LocalDate, days: Int = 60): List<DeadlineEntry> {
        val list = ArrayList<DeadlineEntry>()
        val from = today.minusDays(3)
        val to = today.plusDays(days.toLong())
        for (day in build(from, to, today).values)
            for (e in day.events) if (e.isDeadline && e.occurrenceDate == day.date)
                list.add(DeadlineEntry(e.title, day.date, today.daysUntil(day.date).toInt(), e.ref, e.source, false))
        for (t in store.live<TodoItem>().filter { scope.isCategoryVisible(it.categoryId) && it.isDeadline && it.date != null }) {
            val dates = if (t.isRecurring) t.recurrence!!.occurrences(t.date!!, from, to).filter { it !in t.doneDates }
            else if (!t.done && !t.date!!.isBefore(from) && !t.date!!.isAfter(to)) listOf(t.date!!) else emptyList()
            for (d in dates) list.add(DeadlineEntry(t.title, d, today.daysUntil(d).toInt(), t.id, EntrySource.Local, true))
        }
        return list.filter { it.daysLeft >= -3 }.distinctBy { it.ref to it.date }
            .sortedWith(compareBy<DeadlineEntry>({ if (it.daysLeft < 0) 1000 - it.daysLeft else it.daysLeft }, { it.title }))
    }

    /** (fromExclusive, toInclusive] 사이에 울릴 알림 */
    fun dueReminders(fromExclusive: LocalDateTime, toInclusive: LocalDateTime): List<ReminderDue> {
        val list = ArrayList<ReminderDue>()
        val today = toInclusive.toLocalDate()
        val ahead = maxOf(8, (scope.deadlineSteps.maxOrNull() ?: 0) + 1).toLong()
        val data = build(fromExclusive.toLocalDate().minusDays(1), today.plusDays(ahead), today)
        fun inWindow(at: LocalDateTime) = at.isAfter(fromExclusive) && !at.isAfter(toInclusive)
        for (day in data.values) {
            for (e in day.events) {
                if (e.occurrenceDate != day.date) continue
                if (e.source == EntrySource.Phone && !scope.phoneReminders) continue
                val baseTime = if (e.allDay) e.start.toLocalDate().atTime(9, 0) else e.start
                for (min in e.reminders.distinct()) {
                    val at = if (e.allDay) baseTime else baseTime.minusMinutes(min.toLong())
                    if (inWindow(at)) {
                        val body = if (e.allDay) "오늘 종일" else "%02d:%02d 시작".format(e.start.hour, e.start.minute) +
                            (if (min > 0) " (${minLabel(min)} 전)" else "") + (e.location?.let { " · $it" } ?: "")
                        list.add(ReminderDue("ev|${e.ref}|${e.start}|$min", at, e.title, body, day.date, e.ref, if (e.source == EntrySource.Phone) "phone" else "event"))
                    }
                    if (e.allDay) break
                }
            }
            for (t in day.todos) {
                val tm = t.item.time ?: continue
                if (t.done || t.shownOn != day.date || t.carriedDays != 0) continue
                val at = day.date.atTime(tm)
                if (inWindow(at)) list.add(ReminderDue("todo|${t.item.id}|${day.date}", at, t.item.title, "할 일 시간이에요", day.date, t.item.id, "todo"))
            }
        }
        for (dl in upcomingDeadlines(today.minusDays(1), 40)) for (step in scope.deadlineSteps.distinct()) {
            val at = dl.date.minusDays(step.toLong()).atTime(scope.deadlineHour.coerceIn(0, 23), 0)
            if (inWindow(at)) list.add(ReminderDue(
                "dl|${dl.ref}|${dl.date}|$step", at, (if (step == 0) "D-day " else "D-$step ") + dl.title,
                if (step == 0) "오늘이 마감이에요" else "마감까지 ${step}일 남았어요 (${dl.date.monthValue}/${dl.date.dayOfMonth})", dl.date, dl.ref, "deadline",
            ))
        }
        return list.distinctBy { it.key }.sortedBy { it.at }
    }

    companion object {
        fun minLabel(min: Int) = if (min >= 1440 && min % 1440 == 0) "${min / 1440}일" else if (min >= 60 && min % 60 == 0) "${min / 60}시간" else "${min}분"

        /** 시간이 겹치는 일정 표시 (종일 제외) */
        fun markOverlaps(events: List<EventEntry>) {
            val timed = events.filter { it.isTimed }.sortedBy { it.start }
            for (i in timed.indices) for (j in i + 1 until timed.size) {
                if (!timed[j].start.isBefore(timed[i].end)) break
                if (timed[i].ref == timed[j].ref && timed[i].start == timed[j].start) continue
                timed[i].overlaps = true; timed[j].overlaps = true
            }
        }

        fun occurrences(ev: EventItem, from: LocalDate, to: LocalDate): List<Pair<LocalDateTime, LocalDateTime>> {
            val dur: Duration = ev.duration
            val spanDays = Math.ceil(dur.toMinutes() / 1440.0).toLong()
            val rec = ev.recurrence ?: Recurrence()
            val t = ev.start.toLocalTime()
            return rec.occurrences(ev.start.toLocalDate(), from.minusDays(spanDays), to).map { d -> val s = d.atTime(t); s to s.plus(dur) }
        }

        fun span(start: LocalDateTime, end: LocalDateTime, allDay: Boolean): List<LocalDate> {
            val first = start.toLocalDate()
            var last = if (allDay || (end.toLocalTime() == LocalTime.MIDNIGHT && end.isAfter(start)))
                (if (end.isAfter(start)) end.minusNanos(1) else start).toLocalDate()
            else (if (end.isBefore(start)) start else end).toLocalDate()
            if (last.isBefore(first)) last = first
            val out = ArrayList<LocalDate>()
            var d = first
            while (!d.isAfter(last)) { out.add(d); d = d.plusDays(1) }
            return out
        }
    }
}

class SearchHit(val kind: String, val title: String, val snippet: String, val date: LocalDate?, val ref: String, val isPhone: Boolean, val score: Int)

/** 일정·할 일·메모·메모지·폰 캘린더 통합 검색 (초성 검색) */
object SearchEngine {
    fun search(query: String, store: DataStore, external: ExternalSource?, scope: ViewScope, today: LocalDate, max: Int = 80): List<SearchHit> {
        val q = query.trim()
        if (q.isEmpty()) return emptyList()
        val hits = ArrayList<SearchHit>()
        for (it in store.all()) {
            if (it is HighlightItem || it is CategoryItem) continue
            if (!scope.isCategoryVisible(it.categoryId)) continue
            val title = it.displayTitle
            val text = it.searchText()
            val inTitle = Hangul.matches(title, q)
            if (!inTitle && !Hangul.matches(text, q)) continue
            hits.add(SearchHit(it.kindLabel, title.ifBlank { "(제목 없음)" }, snip(text, q), it.anchorDate(), it.id, false,
                (if (inTitle) 100 else 50) - distance(it.anchorDate(), today)))
        }
        val ext = external
        if (ext != null) {
            for (g in runCatching { ext.eventsBetween(today.minusYears(1), today.plusYears(1)) }.getOrDefault(emptyList())) {
                val inTitle = Hangul.matches(g.title, q)
                if (!inTitle && !Hangul.matches("${g.title} ${g.location ?: ""} ${g.description ?: ""}", q)) continue
                hits.add(SearchHit("폰 캘린더", g.title, snip("${g.location ?: ""} ${g.description ?: ""}".trim(), q), g.startDate, g.key, true,
                    (if (inTitle) 100 else 50) - distance(g.startDate, today)))
            }
        }
        return hits.distinctBy { it.ref + "|" + it.date }.sortedWith(compareByDescending<SearchHit> { it.score }.thenByDescending { it.date }).take(max)
    }

    private fun distance(d: LocalDate?, today: LocalDate) = if (d == null) 10 else minOf(40, Math.abs(d.daysUntil(today)).toInt() / 7)

    private fun snip(text: String, q: String): String {
        val flat = text.replace('\n', ' ').trim()
        if (flat.length <= 60) return flat
        val i = flat.indexOf(q, ignoreCase = true)
        if (i < 0) return flat.take(60) + "…"
        val s = maxOf(0, i - 20)
        val part = flat.substring(s, minOf(flat.length, s + 60))
        return (if (s > 0) "…" else "") + part + (if (s + 60 < flat.length) "…" else "")
    }
}
