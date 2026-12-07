package kr.featherx.calendar.core

import java.time.LocalDate

/** 음력 날짜 (윤달 여부 포함) */
data class LunarDate(val year: Int, val month: Int, val day: Int, val leap: Boolean)

/**
 * 양력 ↔ 음력 (1900~2050년). 표는 PC판이 쓰는 윈도 내장 한국 음력 달력(KoreanLunisolarCalendar)에서 그대로 뽑아
 * PC·안드로이드가 같은 날을 같은 음력으로 봄
 */
object Lunar {
    private const val FIRST_YEAR = 1900
    private val EPOCH: LocalDate = LocalDate.of(1900, 1, 1)

    /** 음력 설날 = 1900-01-01부터 며칠째 */
    private val NEW_YEAR = intArrayOf(
        30, 414, 768, 1123, 1506, 1860, 2215, 2599, 2953, 3308, 3692, 4046, 4430, 4784, 5138, 5522,
        5877, 6231, 6615, 6970, 7354, 7708, 8062, 8446, 8800, 9154, 9539, 9893, 10248, 10632, 10986, 11369,
        11723, 12078, 12462, 12817, 13171, 13555, 13909, 14293, 14647, 15001, 15385, 15740, 16095, 16479, 16833, 17187,
        17571, 17925, 18309, 18663, 19018, 19402, 19757, 20111, 20495, 20849, 21233, 21587, 21941, 22325, 22680, 23034,
        23418, 23773, 24127, 24510, 24865, 25249, 25603, 25958, 26342, 26696, 27050, 27434, 27788, 28172, 28526, 28881,
        29265, 29620, 29974, 30358, 30712, 31096, 31450, 31804, 32189, 32543, 32898, 33282, 33636, 33990, 34373, 34728,
        35112, 35467, 35821, 36205, 36559, 36913, 37297, 37651, 38006, 38390, 38744, 39129, 39483, 39837, 40221, 40575,
        40929, 41313, 41668, 42052, 42406, 42761, 43145, 43499, 43853, 44237, 44591, 44946, 45330, 45684, 46068, 46423,
        46777, 47160, 47515, 47869, 48253, 48608, 48992, 49346, 49700, 50084, 50438, 50792, 51176, 51531, 51886, 52270,
        52624, 53008, 53362, 53716, 54100, 54454, 54809,
    )

    /** 아래 13비트: 달마다 30일이면 1 (윤달 포함 순번), 그 위: 윤달 순번 (0 = 없음) */
    private val INFO = intArrayOf(
        79570, 1874, 3749, 54858, 1611, 2715, 46422, 1386, 2905, 30546, 1874, 64293, 2853, 2635, 53915, 2733,
        1386, 27497, 2985, 72530, 3474, 3365, 55885, 2390, 693, 46509, 1748, 3497, 32146, 3730, 60710, 1319,
        2647, 53942, 2778, 1748, 36521, 1865, 71315, 2707, 1323, 59995, 2413, 2922, 47956, 2980, 2889, 31379,
        2709, 70955, 1325, 2733, 54634, 3506, 3492, 40265, 3402, 80533, 2710, 1366, 60085, 2773, 1746, 44709,
        3749, 3658, 35990, 2715, 70998, 1386, 2905, 55122, 1874, 1829, 46667, 2635, 78507, 685, 1387, 60265,
        3497, 3474, 47909, 3365, 96845, 2646, 694, 62893, 1748, 3497, 56722, 3730, 3366, 35414, 2647, 78518,
        2906, 1748, 52937, 1865, 1683, 46375, 1323, 2651, 30042, 874, 72533, 2980, 2889, 55955, 2709, 1325,
        35421, 2733, 87466, 1490, 3493, 56650, 3402, 2709, 46381, 1366, 2741, 30122, 1746, 61093, 3749, 3658,
        52374, 3227, 1370, 35541, 2921, 104274, 1874, 2853, 63051, 2635, 1195, 50523, 1389, 2921, 31570, 3474,
        72997, 3365, 2637, 54445, 694, 1461, 36265,
    )

    private val LAST_YEAR = FIRST_YEAR + NEW_YEAR.size - 1

    private fun leapIndex(y: Int) = INFO[y - FIRST_YEAR] ushr 13
    private fun monthCount(y: Int) = if (leapIndex(y) > 0) 13 else 12
    private fun daysOfIndex(y: Int, idx: Int) = if ((INFO[y - FIRST_YEAR] shr (idx - 1)) and 1 == 1) 30 else 29
    private fun newYear(y: Int): LocalDate = EPOCH.plusDays(NEW_YEAR[y - FIRST_YEAR].toLong())
    private fun yearLength(y: Int) = (1..monthCount(y)).sumOf { daysOfIndex(y, it) }

    private val MIN: LocalDate = newYear(FIRST_YEAR)
    private val MAX: LocalDate = newYear(LAST_YEAR).plusDays(yearLength(LAST_YEAR) - 1L)

    fun inRange(d: LocalDate) = !d.isBefore(MIN) && !d.isAfter(MAX)

    fun toLunar(solar: LocalDate): LunarDate {
        require(inRange(solar)) { "음력 범위 밖: $solar" }
        var y = LAST_YEAR
        while (newYear(y).isAfter(solar)) y--
        var off = newYear(y).daysUntil(solar).toInt()
        var idx = 1
        while (true) {
            val n = daysOfIndex(y, idx)
            if (off < n) break
            off -= n
            idx++
        }
        val lp = leapIndex(y)
        val isLeap = lp > 0 && idx == lp
        val month = if (lp > 0 && idx >= lp) idx - 1 else idx
        return LunarDate(y, month, off + 1, isLeap)
    }

    /** 음력 달의 실제 순번 (윤달이 끼면 뒤 달이 하나씩 밀림). 없으면 -1 */
    private fun monthIndex(year: Int, month: Int, leap: Boolean): Int {
        val lm = leapIndex(year)
        if (leap) return if (lm == 0 || lm != month + 1) -1 else lm
        return if (lm > 0 && month >= lm) month + 1 else month
    }

    fun daysInMonth(year: Int, month: Int, leap: Boolean = false): Int {
        if (year < FIRST_YEAR || year > LAST_YEAR || month < 1 || month > 12) return 0
        val idx = monthIndex(year, month, leap)
        return if (idx < 1) 0 else daysOfIndex(year, idx)
    }

    /** 음력 → 양력. 없는 날이면 null */
    fun toSolar(year: Int, month: Int, day: Int, leap: Boolean = false): LocalDate? {
        if (year < FIRST_YEAR || year > LAST_YEAR || month < 1 || month > 12) return null
        val idx = monthIndex(year, month, leap)
        if (idx < 1 || day < 1 || day > daysOfIndex(year, idx)) return null
        var off = 0
        for (i in 1 until idx) off += daysOfIndex(year, i)
        return newYear(year).plusDays((off + day - 1).toLong())
    }

    /** 음력 → 양력. 30일이 없는 달이면 그 달 마지막 날로 */
    fun toSolarClamped(year: Int, month: Int, day: Int, leap: Boolean = false): LocalDate? {
        toSolar(year, month, day, leap)?.let { return it }
        var lp = leap
        var days = daysInMonth(year, month, lp)
        if (days <= 0 && lp) { lp = false; days = daysInMonth(year, month, false) }
        if (days <= 0) return null
        return toSolar(year, month, minOf(day, days), lp)
    }

    /** 칸에 쓰는 짧은 표기 "3.1", 윤달은 "윤3.1" */
    fun shortLabel(d: LocalDate): String {
        if (!inRange(d)) return ""
        val l = toLunar(d)
        return (if (l.leap) "윤" else "") + "${l.month}.${l.day}"
    }
}
