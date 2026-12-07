package kr.featherx.calendar.core

import java.time.DayOfWeek
import java.time.LocalDate
import java.time.temporal.IsoFields
import java.util.concurrent.ConcurrentHashMap

enum class HolidayType { NewYear, Seollal, Chuseok, NationalDay, Children, Buddha, Memorial, Christmas, Labor, Constitution, Special, Substitute }

data class Holiday(val date: LocalDate, val name: String, val type: HolidayType)

/**
 * 대한민국 관공서 공휴일 (대체공휴일 포함) — PC판과 같은 규칙.
 * 설·추석(2014~), 어린이날(2014~), 3·1절·광복절·개천절·한글날(2021.8.4~), 부처님오신날·성탄절(2023.5.4~),
 * 노동절·제헌절(2026~) 대체공휴일. 선거일·임시공휴일은 알려진 날만.
 */
object KoreanHolidays {
    private val cache = ConcurrentHashMap<Int, List<Holiday>>()

    private val specialDays = listOf(
        LocalDate.of(2020, 4, 15) to "국회의원 선거일", LocalDate.of(2020, 8, 17) to "임시공휴일",
        LocalDate.of(2022, 3, 9) to "대통령 선거일", LocalDate.of(2022, 6, 1) to "지방선거일",
        LocalDate.of(2023, 10, 2) to "임시공휴일", LocalDate.of(2024, 4, 10) to "국회의원 선거일",
        LocalDate.of(2024, 10, 1) to "국군의 날(임시공휴일)", LocalDate.of(2025, 1, 27) to "임시공휴일",
        LocalDate.of(2025, 6, 3) to "대통령 선거일", LocalDate.of(2026, 6, 3) to "지방선거일",
        LocalDate.of(2028, 4, 12) to "국회의원 선거일", LocalDate.of(2030, 6, 12) to "지방선거일",
    )

    fun forYear(year: Int): List<Holiday> = cache.getOrPut(year) { compute(year) }
    fun on(d: LocalDate): List<Holiday> = forYear(d.year).filter { it.date == d }
    fun isHoliday(d: LocalDate): Boolean = forYear(d.year).any { it.date == d }
    fun nameOf(d: LocalDate): String? = on(d).map { it.name }.distinct().takeIf { it.isNotEmpty() }?.joinToString("·")

    private fun weekend(d: LocalDate) = d.dayOfWeek == DayOfWeek.SATURDAY || d.dayOfWeek == DayOfWeek.SUNDAY

    private fun compute(year: Int): List<Holiday> {
        val list = ArrayList<Holiday>()
        fun add(d: LocalDate, n: String, t: HolidayType) = list.add(Holiday(d, n, t))

        add(LocalDate.of(year, 1, 1), "신정", HolidayType.NewYear)
        add(LocalDate.of(year, 3, 1), "3·1절", HolidayType.NationalDay)
        if (year >= 2026) add(LocalDate.of(year, 5, 1), "노동절", HolidayType.Labor)
        add(LocalDate.of(year, 5, 5), "어린이날", HolidayType.Children)
        add(LocalDate.of(year, 6, 6), "현충일", HolidayType.Memorial)
        if (year >= 2026 || year < 2008) add(LocalDate.of(year, 7, 17), "제헌절", HolidayType.Constitution)
        add(LocalDate.of(year, 8, 15), "광복절", HolidayType.NationalDay)
        add(LocalDate.of(year, 10, 3), "개천절", HolidayType.NationalDay)
        if (year >= 2013 || year < 1991) add(LocalDate.of(year, 10, 9), "한글날", HolidayType.NationalDay)
        add(LocalDate.of(year, 12, 25), "성탄절", HolidayType.Christmas)

        var seolStart: LocalDate? = null
        var chuseokStart: LocalDate? = null
        Lunar.toSolar(year, 1, 1)?.let { s ->
            seolStart = s.minusDays(1)
            add(s.minusDays(1), "설날 연휴", HolidayType.Seollal)
            add(s, "설날", HolidayType.Seollal)
            add(s.plusDays(1), "설날 연휴", HolidayType.Seollal)
        }
        Lunar.toSolar(year, 4, 8)?.let { add(it, "부처님오신날", HolidayType.Buddha) }
        Lunar.toSolar(year, 8, 15)?.let { c ->
            chuseokStart = c.minusDays(1)
            add(c.minusDays(1), "추석 연휴", HolidayType.Chuseok)
            add(c, "추석", HolidayType.Chuseok)
            add(c.plusDays(1), "추석 연휴", HolidayType.Chuseok)
        }
        for ((d, n) in specialDays) if (d.year == year) add(d, n, HolidayType.Special)

        // 대체공휴일
        val taken = list.map { it.date }.toHashSet()
        val triggers = ArrayList<Pair<LocalDate, Int>>()
        fun overlaps(d: LocalDate, self: HolidayType) = list.any { it.date == d && it.type != self }
        fun block(start: LocalDate?, t: HolidayType, fromYear: Int) {
            if (start == null || year < fromYear) return
            var n = 0
            for (i in 0..2) {
                val d = start.plusDays(i.toLong())
                if (d.dayOfWeek == DayOfWeek.SUNDAY || overlaps(d, t)) n++
            }
            if (n > 0) triggers.add(start.plusDays(2) to n)
        }
        block(seolStart, HolidayType.Seollal, 2014)
        block(chuseokStart, HolidayType.Chuseok, 2014)

        val substitutable = list.filter { h ->
            when (h.type) {
                HolidayType.Children -> !h.date.isBefore(LocalDate.of(2014, 1, 1))
                HolidayType.NationalDay -> !h.date.isBefore(LocalDate.of(2021, 8, 4))
                HolidayType.Buddha, HolidayType.Christmas -> !h.date.isBefore(LocalDate.of(2023, 5, 4))
                HolidayType.Labor, HolidayType.Constitution -> h.date.year >= 2026
                else -> false
            }
        }
        for ((d, group) in substitutable.groupBy { it.date }) {
            val wk = weekend(d)
            val overlapOther = list.any { it.date == d && it !in group && it.type != HolidayType.Seollal && it.type != HolidayType.Chuseok }
            var lost = group.size - 1 + (if (wk) 1 else 0)
            if (!wk && overlapOther) lost = maxOf(lost, 1)
            if (lost > 0) triggers.add(d to lost)
        }
        for ((after, count) in triggers.sortedBy { it.first }) {
            var d = after
            repeat(count) {
                do { d = d.plusDays(1) } while (weekend(d) || d in taken)
                taken.add(d)
                list.add(Holiday(d, "대체공휴일", HolidayType.Substitute))
            }
        }
        list.sortBy { it.date }
        return list
    }
}

/** 근무일·주차 */
object WorkCalendar {
    val defaultWorkDays = setOf(DayOfWeek.MONDAY, DayOfWeek.TUESDAY, DayOfWeek.WEDNESDAY, DayOfWeek.THURSDAY, DayOfWeek.FRIDAY)

    fun isWorkday(d: LocalDate, workDays: Set<DayOfWeek> = defaultWorkDays) = d.dayOfWeek in workDays && !KoreanHolidays.isHoliday(d)

    fun workdaysInMonth(year: Int, month: Int, workDays: Set<DayOfWeek> = defaultWorkDays): Int {
        val first = LocalDate.of(year, month, 1)
        return (0 until first.lengthOfMonth()).count { isWorkday(first.plusDays(it.toLong()), workDays) }
    }

    fun remainingWorkdays(today: LocalDate, workDays: Set<DayOfWeek> = defaultWorkDays): Int =
        (today.dayOfMonth..today.lengthOfMonth()).count { isWorkday(today.withDayOfMonth(it), workDays) }

    fun isoWeek(d: LocalDate): Int = d.get(IsoFields.WEEK_OF_WEEK_BASED_YEAR)

    /** "12월 2주차" (그 주 목요일이 속한 달 기준) */
    fun monthWeek(d: LocalDate): Pair<Int, Int> {
        val offset = d.dayOfWeek.value - 1
        val thursday = d.plusDays((3 - offset).toLong())
        val first = thursday.withDayOfMonth(1)
        val firstOffset = first.dayOfWeek.value - 1
        val firstThursday = first.plusDays(((3 - firstOffset + 7) % 7).toLong())
        val week = (firstThursday.daysUntil(thursday) / 7 + 1).toInt()
        return thursday.monthValue to week
    }
}
