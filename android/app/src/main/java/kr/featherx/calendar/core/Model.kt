package kr.featherx.calendar.core

import java.security.MessageDigest
import java.time.DayOfWeek
import java.time.Duration
import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.LocalTime
import java.time.format.DateTimeFormatter
import java.util.UUID

// ───────────── 날짜 글 ↔ 값 (PC 쪽과 같은 모양) ─────────────

object Dates {
    private val LDT: DateTimeFormatter = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ss")
    private val LT: DateTimeFormatter = DateTimeFormatter.ofPattern("HH:mm:ss")

    fun date(s: String?): LocalDate? = s?.let { runCatching { LocalDate.parse(it.take(10)) }.getOrNull() }
    fun dateText(d: LocalDate): String = d.toString()

    /** 시간대 없는 현지 시각 ("2026-12-07T15:00:00") */
    fun local(s: String?): LocalDateTime? = s?.let {
        runCatching { LocalDateTime.parse(it.removeSuffix("Z")) }.getOrNull()
    }
    fun localText(d: LocalDateTime): String = d.withNano(0).format(LDT)

    fun time(s: String?): LocalTime? = s?.let { runCatching { LocalTime.parse(it) }.getOrNull() }
    fun timeText(t: LocalTime): String = t.withNano(0).format(LT)

    /** UTC 시각 ("2026-12-07T05:31:44.1234567Z") */
    fun utc(s: String?): Instant? = s?.let {
        runCatching { Instant.parse(if (it.endsWith("Z") || it.contains('+')) it else it + "Z") }.getOrNull()
            ?: runCatching { java.time.OffsetDateTime.parse(it).toInstant() }.getOrNull()
    }
    fun utcText(i: Instant): String = i.toString()

    val DOW_NAMES = arrayOf("Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday")

    /** C# DayOfWeek 이름 ↔ java DayOfWeek */
    fun dow(name: String?): DayOfWeek? = when (name) {
        "Sunday" -> DayOfWeek.SUNDAY; "Monday" -> DayOfWeek.MONDAY; "Tuesday" -> DayOfWeek.TUESDAY
        "Wednesday" -> DayOfWeek.WEDNESDAY; "Thursday" -> DayOfWeek.THURSDAY; "Friday" -> DayOfWeek.FRIDAY
        "Saturday" -> DayOfWeek.SATURDAY
        else -> (name?.toIntOrNull())?.let { if (it == 0) DayOfWeek.SUNDAY else DayOfWeek.of(it) }
    }
    fun dowName(d: DayOfWeek): String = DOW_NAMES[d.value % 7]

    /** 일요일 0 … 토요일 6 (PC와 같은 번호) */
    fun dowIndex(d: DayOfWeek): Int = d.value % 7
    val KO_DOW = arrayOf("일", "월", "화", "수", "목", "금", "토")
    fun ko(d: DayOfWeek): String = KO_DOW[dowIndex(d)]
}

object Ids {
    fun new(): String = UUID.randomUUID().toString().replace("-", "").substring(0, 20)
    fun hash(s: String): String {
        val h = MessageDigest.getInstance("SHA-256").digest(s.toByteArray(Charsets.UTF_8))
        return h.joinToString("") { "%02x".format(it) }.substring(0, 24)
    }
}

// ───────────── 항목 ─────────────

/**
 * 기기끼리 동기화되는 항목. 내용은 JSON 지도(m)에 그대로 두어
 * 이 앱이 모르는 칸(PC 새 버전에서 생긴 것 등)도 지우지 않고 지킴
 */
abstract class Item(val m: MutableMap<String, Any?>) {
    abstract val kind: String
    abstract val kindLabel: String
    abstract val displayTitle: String
    abstract fun searchText(): String
    abstract fun anchorDate(): LocalDate?

    var id: String get() = m.str("id") ?: ""; set(v) { m["id"] = v }
    var modifiedUtc: Instant get() = Dates.utc(m.str("modifiedUtc")) ?: Instant.EPOCH; set(v) { m["modifiedUtc"] = Dates.utcText(v) }
    var modifiedBy: String get() = m.str("modifiedBy") ?: ""; set(v) { m["modifiedBy"] = v }
    var deleted: Boolean get() = m.bool("deleted"); set(v) { m["deleted"] = v }
    var deletedUtc: Instant? get() = Dates.utc(m.str("deletedUtc")); set(v) { m["deletedUtc"] = v?.let(Dates::utcText) }
    var categoryId: String? get() = m.str("categoryId"); set(v) { m["categoryId"] = v }

    @Suppress("UNCHECKED_CAST")
    fun copy(): Item {
        val mm = Json.deepCopy(m) as MutableMap<String, Any?>
        mm["kind"] = kind
        return Items.fromMap(mm)!!
    }

    /** 같은 종류로 복사 (고칠 때) */
    @Suppress("UNCHECKED_CAST")
    fun <T : Item> copyAs(): T = copy() as T

    /** 수정 시각·기기를 뺀 내용이 같은지 */
    fun sameContent(o: Item): Boolean {
        if (o.kind != kind) return false
        val a = LinkedHashMap(m); val b = LinkedHashMap(o.m)
        for (k in listOf("modifiedUtc", "modifiedBy")) { a.remove(k); b.remove(k) }
        a["kind"] = kind; b["kind"] = o.kind
        return Json.canonical(a) == Json.canonical(b)
    }

    fun toJson(): String = Json.write(LinkedHashMap<String, Any?>().also { it["kind"] = kind; it.putAll(m); it["kind"] = kind })

    protected fun ensureBase() {
        if (m["id"] == null) m["id"] = Ids.new()
        m.putIfAbsent("modifiedUtc", Dates.utcText(Instant.EPOCH))
        m.putIfAbsent("modifiedBy", "")
        m.putIfAbsent("deleted", false)
    }
}

class EventItem(m: MutableMap<String, Any?> = LinkedHashMap()) : Item(m) {
    init {
        ensureBase()
        m.putIfAbsent("title", ""); m.putIfAbsent("allDay", false); m.putIfAbsent("isDeadline", false)
        m.putIfAbsent("reminders", arrayListOf<Any?>(10L))
        m.putIfAbsent("start", Dates.localText(LocalDate.now().atStartOfDay()))
        m.putIfAbsent("end", m["start"])
    }
    override val kind = "event"
    override val kindLabel get() = if (isDeadline) "마감" else "일정"
    override val displayTitle get() = title
    override fun searchText() = "$title ${location ?: ""} ${Markup.toPlain(note)}"
    override fun anchorDate(): LocalDate = start.toLocalDate()

    var title: String get() = m.str("title") ?: ""; set(v) { m["title"] = v }
    var start: LocalDateTime get() = Dates.local(m.str("start")) ?: LocalDate.now().atStartOfDay(); set(v) { m["start"] = Dates.localText(v) }
    var end: LocalDateTime get() = Dates.local(m.str("end")) ?: start; set(v) { m["end"] = Dates.localText(v) }
    var allDay: Boolean get() = m.bool("allDay"); set(v) { m["allDay"] = v }
    var location: String? get() = m.str("location"); set(v) { m["location"] = v }
    var note: String? get() = m.str("note"); set(v) { m["note"] = v }
    var color: String? get() = m.str("color"); set(v) { m["color"] = v }
    var recurrence: Recurrence? get() = m.map("recurrence")?.let { Recurrence(it) }; set(v) { m["recurrence"] = v?.m }
    var reminders: List<Int>
        get() = m.list("reminders")?.mapNotNull { (it as? Number)?.toInt() } ?: listOf(10)
        set(v) { m["reminders"] = ArrayList<Any?>(v.map { it.toLong() }) }
    var isDeadline: Boolean get() = m.bool("isDeadline"); set(v) { m["isDeadline"] = v }
    var highlight: String? get() = m.str("highlight"); set(v) { m["highlight"] = v }

    val duration: Duration
        get() = if (end.isAfter(start)) Duration.between(start, end) else if (allDay) Duration.ofDays(1) else Duration.ofHours(1)
}

class TodoItem(m: MutableMap<String, Any?> = LinkedHashMap()) : Item(m) {
    init {
        ensureBase()
        m.putIfAbsent("title", ""); m.putIfAbsent("done", false); m.putIfAbsent("doneDates", arrayListOf<Any?>())
        m.putIfAbsent("carryOver", true); m.putIfAbsent("isDeadline", false); m.putIfAbsent("order", 0.0)
    }
    override val kind = "todo"
    override val kindLabel get() = if (isDeadline) "마감" else "할 일"
    override val displayTitle get() = title
    override fun searchText() = "$title ${Markup.toPlain(note)} ${filePath?.substringAfterLast('\\')?.substringAfterLast('/') ?: ""}"
    override fun anchorDate() = date

    var title: String get() = m.str("title") ?: ""; set(v) { m["title"] = v }
    var date: LocalDate? get() = Dates.date(m.str("date")); set(v) { m["date"] = v?.let(Dates::dateText) }
    var time: LocalTime? get() = Dates.time(m.str("time")); set(v) { m["time"] = v?.let(Dates::timeText) }
    var done: Boolean get() = m.bool("done"); set(v) { m["done"] = v }
    var doneUtc: Instant? get() = Dates.utc(m.str("doneUtc")); set(v) { m["doneUtc"] = v?.let(Dates::utcText) }
    var recurrence: Recurrence? get() = m.map("recurrence")?.let { Recurrence(it) }; set(v) { m["recurrence"] = v?.m }
    var doneDates: List<LocalDate>
        get() = m.list("doneDates")?.mapNotNull { Dates.date(it as? String) } ?: emptyList()
        set(v) { m["doneDates"] = ArrayList<Any?>(v.map { Dates.dateText(it) }) }
    var carryOver: Boolean get() = m.bool("carryOver", true); set(v) { m["carryOver"] = v }
    var note: String? get() = m.str("note"); set(v) { m["note"] = v }
    var filePath: String? get() = m.str("filePath"); set(v) { m["filePath"] = v }
    var isDeadline: Boolean get() = m.bool("isDeadline"); set(v) { m["isDeadline"] = v }
    var order: Double get() = m.dbl("order") ?: 0.0; set(v) { m["order"] = v }

    val isRecurring: Boolean get() = recurrence?.let { !it.isNone } == true && date != null
    fun isDoneOn(d: LocalDate): Boolean = if (isRecurring) doneDates.contains(d) else done
}

class DayMemoItem(m: MutableMap<String, Any?> = LinkedHashMap()) : Item(m) {
    init { ensureBase(); m.putIfAbsent("text", ""); m.putIfAbsent("date", Dates.dateText(LocalDate.now())) }
    override val kind = "memo"
    override val kindLabel get() = "메모"
    override val displayTitle get() = Markup.firstLine(text)
    override fun searchText() = Markup.toPlain(text)
    override fun anchorDate() = date

    var date: LocalDate get() = Dates.date(m.str("date")) ?: LocalDate.now(); set(v) { m["date"] = Dates.dateText(v) }
    var text: String get() = m.str("text") ?: ""; set(v) { m["text"] = v }

    companion object {
        fun idFor(d: LocalDate) = "memo-%04d%02d%02d".format(d.year, d.monthValue, d.dayOfMonth)
    }
}

class HighlightItem(m: MutableMap<String, Any?> = LinkedHashMap()) : Item(m) {
    init { ensureBase(); m.putIfAbsent("color", "yellow"); m.putIfAbsent("date", Dates.dateText(LocalDate.now())) }
    override val kind = "highlight"
    override val kindLabel get() = "형광펜"
    override val displayTitle get() = "${date.monthValue}월 ${date.dayOfMonth}일 형광펜"
    override fun searchText() = ""
    override fun anchorDate() = date

    var date: LocalDate get() = Dates.date(m.str("date")) ?: LocalDate.now(); set(v) { m["date"] = Dates.dateText(v) }
    var color: String get() = m.str("color") ?: "yellow"; set(v) { m["color"] = v }

    companion object {
        fun idFor(d: LocalDate) = "hl-%04d%02d%02d".format(d.year, d.monthValue, d.dayOfMonth)
    }
}

/** 구글(폰 캘린더) 일정에 덧붙인 형광펜·메모·마감 표시 (구글에는 올리지 않음) */
class AnnotationItem(m: MutableMap<String, Any?> = LinkedHashMap()) : Item(m) {
    init { ensureBase(); m.putIfAbsent("googleKey", ""); m.putIfAbsent("isDeadline", false) }
    override val kind = "annotation"
    override val kindLabel get() = "구글 일정 메모"
    override val displayTitle get() = cachedTitle ?: "구글 일정"
    override fun searchText() = "${cachedTitle ?: ""} ${Markup.toPlain(note)}"
    override fun anchorDate() = cachedDate

    var googleKey: String get() = m.str("googleKey") ?: ""; set(v) { m["googleKey"] = v }
    var highlight: String? get() = m.str("highlight"); set(v) { m["highlight"] = v }
    var note: String? get() = m.str("note"); set(v) { m["note"] = v }
    var isDeadline: Boolean get() = m.bool("isDeadline"); set(v) { m["isDeadline"] = v }
    var cachedTitle: String? get() = m.str("cachedTitle"); set(v) { m["cachedTitle"] = v }
    var cachedDate: LocalDate? get() = Dates.date(m.str("cachedDate")); set(v) { m["cachedDate"] = v?.let(Dates::dateText) }

    companion object {
        fun idFor(googleKey: String) = "an-" + Ids.hash(googleKey)
    }
}

class NoteItem(m: MutableMap<String, Any?> = LinkedHashMap()) : Item(m) {
    init { ensureBase(); m.putIfAbsent("text", ""); m.putIfAbsent("color", "yellow"); m.putIfAbsent("order", 0.0) }
    override val kind = "note"
    override val kindLabel get() = "메모지"
    override val displayTitle get() = Markup.firstLine(text).ifBlank { "빈 메모지" }
    override fun searchText() = Markup.toPlain(text)
    override fun anchorDate(): LocalDate? = null

    var text: String get() = m.str("text") ?: ""; set(v) { m["text"] = v }
    var color: String get() = m.str("color") ?: "yellow"; set(v) { m["color"] = v }
    var order: Double get() = m.dbl("order") ?: 0.0; set(v) { m["order"] = v }
}

class CategoryItem(m: MutableMap<String, Any?> = LinkedHashMap()) : Item(m) {
    init { ensureBase(); m.putIfAbsent("name", ""); m.putIfAbsent("color", "#3B82F6"); m.putIfAbsent("order", 0.0) }
    override val kind = "category"
    override val kindLabel get() = "분류"
    override val displayTitle get() = name
    override fun searchText() = name
    override fun anchorDate(): LocalDate? = null

    var name: String get() = m.str("name") ?: ""; set(v) { m["name"] = v }
    var color: String get() = m.str("color") ?: "#3B82F6"; set(v) { m["color"] = v }
    var order: Double get() = m.dbl("order") ?: 0.0; set(v) { m["order"] = v }

    companion object {
        const val WORK = "cat-work"
        const val PERSONAL = "cat-personal"
        const val FAMILY = "cat-family"
        fun defaults() = listOf(
            CategoryItem().apply { id = WORK; name = "업무"; color = "#3B82F6"; order = 1.0 },
            CategoryItem().apply { id = PERSONAL; name = "개인"; color = "#10B981"; order = 2.0 },
            CategoryItem().apply { id = FAMILY; name = "가족"; color = "#F59E0B"; order = 3.0 },
        )
    }
}

object Items {
    /** JSON 지도 → 항목 (모르는 종류면 null — 지우지 않고 건너뜀) */
    fun fromMap(m: MutableMap<String, Any?>): Item? {
        val kind = m.remove("kind") as? String ?: m.remove("\$type") as? String
        // 예전 PC판이 함께 쓰던 계산 값은 버림
        m.remove("kindLabel"); m.remove("displayTitle")
        m.map("recurrence")?.remove("isNone")
        return when (kind) {
            "event" -> EventItem(m)
            "todo" -> TodoItem(m)
            "memo" -> DayMemoItem(m)
            "highlight" -> HighlightItem(m)
            "annotation" -> AnnotationItem(m)
            "note" -> NoteItem(m)
            "category" -> CategoryItem(m)
            else -> null
        }
    }

    fun fromJson(json: String): Item? = runCatching { fromMap(Json.obj(json)) }.getOrNull()
}

/** 형광펜·메모지·분류 색 (PC와 같은 이름·색) */
object Palette {
    data class Swatch(val key: String, val name: String, val hex: String)

    val highlighters = listOf(
        Swatch("yellow", "노랑", "#FFF176"), Swatch("green", "연두", "#C5F29B"), Swatch("sky", "하늘", "#A7DBFA"),
        Swatch("pink", "분홍", "#F9B4CF"), Swatch("orange", "주황", "#FFC680"), Swatch("purple", "보라", "#D3C2F2"),
    )
    val noteColors = listOf(
        Swatch("yellow", "노랑", "#FFF6B8"), Swatch("green", "연두", "#DFF5C9"), Swatch("sky", "하늘", "#D6ECFB"),
        Swatch("pink", "분홍", "#FBDDE8"), Swatch("purple", "보라", "#E7DDF8"), Swatch("white", "하양", "#FFFFFF"),
        Swatch("dark", "어둠", "#2B2F36"),
    )
    val categoryColors = listOf("#3B82F6", "#10B981", "#F59E0B", "#EF4444", "#8B5CF6", "#EC4899", "#14B8A6", "#64748B")

    fun highlighterHex(key: String?): String = highlighters.firstOrNull { it.key == key }?.hex ?: highlighters[0].hex
    fun noteHex(key: String?): String = noteColors.firstOrNull { it.key == key }?.hex ?: noteColors[0].hex
}
