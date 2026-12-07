// PC(C#) 쪽 tests/CrossCheck 와 같은 출력을 내서 비교 (이 PC에서 kotlinc로 실행)
import kr.featherx.calendar.core.*
import java.io.File
import java.time.DayOfWeek
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.LocalTime

fun main(args: Array<String>) {
    val dir = File(args.getOrElse(0) { "." })
    when (args.getOrNull(1)) {
        "encrypt" -> { print(SyncCrypto(args[2]).encrypt(args[3], args[4])); return }
        "decrypt" -> { print(SyncCrypto(args[2]).decrypt(args[3], args[4]) ?: "(실패)"); return }
        "space" -> { print(SyncCrypto(args[2]).spaceId); return }
    }
    // 음력
    val sb = StringBuilder()
    var d = LocalDate.of(1900, 2, 1)
    while (!d.isAfter(LocalDate.of(2050, 12, 31))) {
        val l = Lunar.toLunar(d)
        sb.append(d).append(' ').append(l.year).append(' ').append(l.month).append(' ').append(l.day).append(' ').append(if (l.leap) 1 else 0).append('\n')
        d = d.plusDays(1)
    }
    File(dir, "lunar-kt.txt").writeText(sb.toString())
    // 음력 → 양력 왕복
    var bad = 0
    d = LocalDate.of(1900, 2, 1)
    while (!d.isAfter(LocalDate.of(2050, 12, 31))) {
        val l = Lunar.toLunar(d)
        if (Lunar.toSolar(l.year, l.month, l.day, l.leap) != d) bad++
        d = d.plusDays(1)
    }
    println("음력 왕복 틀린 날: $bad")

    sb.setLength(0)
    for (y in 2000..2050) for (h in KoreanHolidays.forYear(y)) sb.append(h.date).append(' ').append(h.name).append('\n')
    File(dir, "holidays-kt.txt").writeText(sb.toString())

    val today = LocalDate.of(2026, 12, 7)
    sb.setLength(0)
    for (line in File(dir, "parser-input.txt").readLines()) {
        if (line.isEmpty()) continue
        val r = QuickParser.parse(line, today)
        sb.append(line).append(" => ").append(r.kind).append(" | ").append(r.title).append(" | ").append(r.date)
            .append(" | ").append(r.start?.let { "%02d:%02d".format(it.hour, it.minute) } ?: "-")
            .append(" | ").append(r.end?.let { "%02d:%02d".format(it.hour, it.minute) } ?: "-")
            .append(" | ").append(r.recurrence?.describe(r.date) ?: "-").append(" | ").append(r.category ?: "-")
            .append(" | ").append(if (r.isDeadline) "마감" else "-").append('\n')
    }
    File(dir, "parser-kt.txt").writeText(sb.toString())

    fun rec(k: RepeatKind, f: Recurrence.() -> Unit = {}) = Recurrence().also { it.kind = k; it.f() }
    val rules = listOf(
        Triple("weekly-mon-wed", rec(RepeatKind.Weekly) { days = listOf(DayOfWeek.MONDAY, DayOfWeek.WEDNESDAY) }, LocalDate.of(2026, 12, 7)),
        Triple("biweekly-fri", rec(RepeatKind.Weekly) { interval = 2; days = listOf(DayOfWeek.FRIDAY) }, LocalDate.of(2026, 12, 11)),
        Triple("monthly-31", rec(RepeatKind.Monthly), LocalDate.of(2026, 1, 31)),
        Triple("monthly-last", rec(RepeatKind.Monthly) { monthDay = -1 }, LocalDate.of(2026, 1, 31)),
        Triple("monthly-2nd-mon", rec(RepeatKind.Monthly) { weekOfMonth = 2 }, LocalDate.of(2026, 12, 14)),
        Triple("monthly-last-fri", rec(RepeatKind.Monthly) { weekOfMonth = -1 }, LocalDate.of(2026, 12, 25)),
        Triple("bimonthly", rec(RepeatKind.Monthly) { interval = 2 }, LocalDate.of(2026, 12, 15)),
        Triple("yearly-feb29", rec(RepeatKind.Yearly), LocalDate.of(2024, 2, 29)),
        Triple("lunar-chuseok", rec(RepeatKind.LunarYearly), LocalDate.of(2025, 10, 6)),
        Triple("lunar-30", rec(RepeatKind.LunarYearly), LocalDate.of(2026, 2, 16)),
        Triple("daily-count", rec(RepeatKind.Daily) { count = 5; exceptions = listOf(LocalDate.of(2026, 12, 9)) }, LocalDate.of(2026, 12, 7)),
        Triple("weekdays-until", rec(RepeatKind.Weekdays) { until = LocalDate.of(2027, 1, 15) }, LocalDate.of(2026, 12, 24)),
    )
    sb.setLength(0)
    for ((name, r, start) in rules) {
        val occ = r.occurrences(start, LocalDate.of(2026, 1, 1), LocalDate.of(2030, 12, 31))
        sb.append(name).append(" | ").append(r.describe(start)).append(" | ").append(occ.joinToString(",")).append('\n')
    }
    File(dir, "recurrence-kt.txt").writeText(sb.toString())

    // PC가 쓴 항목 JSON 읽기 → 다시 쓰기 (PC가 다시 읽어 같은지 확인)
    val pc = File(dir, "items-pc.json").readText()
    @Suppress("UNCHECKED_CAST")
    val items = Json.arr(pc).mapNotNull { Items.fromMap(it as MutableMap<String, Any?>) }
    println("PC 항목 읽음: ${items.size}개 — " + items.joinToString(", ") { "${it.kind}:${it.displayTitle}" })
    val ev = items.first { it is EventItem } as EventItem
    println("일정: ${ev.title} ${ev.start} ~ ${ev.end} 알림 ${ev.reminders} 반복 ${ev.recurrence?.describe(ev.start.toLocalDate())} 빠진 날 ${ev.recurrence?.exceptions} 수정 ${ev.modifiedUtc}")
    val td = items.first { it is TodoItem } as TodoItem
    println("할 일: ${td.title} ${td.date} ${td.time} 완료한 날 ${td.doneDates} 순서 ${td.order} 마감 ${td.isDeadline} 이월 ${td.carryOver}")
    // 안드로이드에서 새로 만든 항목도 함께
    val newEv = EventItem().apply { id = "and-ev"; title = "안드로이드 일정"; start = LocalDateTime.of(2026, 12, 9, 14, 0); end = start.plusHours(2); categoryId = "cat-personal"
        recurrence = RecurrencePresets.build("monthly-nth", start.toLocalDate(), null, null, LocalDate.of(2027, 6, 30)); reminders = listOf(15) }
    val newTd = TodoItem().apply { id = "and-td"; title = "안드로이드 할 일"; date = LocalDate.of(2026, 12, 10); time = LocalTime.of(18, 0); order = 1.5 }
    val out = (items + newEv + newTd).map { Json.obj(it.toJson()) }
    File(dir, "items-kt.json").writeText(Json.write(out))
    // 같은 내용 비교
    println("같은 내용 비교: " + (items[0].sameContent(Items.fromJson(items[0].toJson())!!)))
}
