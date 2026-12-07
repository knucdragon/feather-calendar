package kr.featherx.calendar.core

import java.io.File
import java.time.DayOfWeek
import java.time.Instant

/** 이 기기에만 해당하는 설정 (동기화하지 않음). 보기 범위·알림 규칙도 여기서 */
class AppSettings : ViewScope {
    var deviceId = ""
    var deviceName = "안드로이드"

    // 보기 범위
    val hiddenCategoryIds = LinkedHashSet<String>()
    var showUncategorized = true
    var defaultCategoryId = CategoryItem.PERSONAL
    /** 폰 캘린더 중 이 앱에서 숨긴 달력 (CalendarContract 아이디) */
    val hiddenCalendarIds = LinkedHashSet<Long>()
    /** 한 번이라도 본 달력 (새 달력의 기본 보이기를 한 번만 정하려고) */
    val seenCalendarIds = LinkedHashSet<Long>()
    var phoneCalendarOn = true
    /** 일정을 마지막으로 넣은 곳 ("cat:분류" 또는 "cal:달력아이디") */
    var lastEventTarget: String? = null

    // 화면
    override var showLunar = true
    var weekStartsMonday = false
    var showWeekNumbers = false
    var privacyOn = false
    /** 위젯 배경 진하기 0~100 */
    var widgetOpacity = 88
    /** auto · light · dark */
    var widgetTheme = "auto"

    // 알림
    var defaultEventReminder = 10
    override var deadlineSteps: List<Int> = listOf(7, 3, 1, 0)
    override var deadlineHour = 9
    override var phoneReminders = false
    var morningSummary = true
    var morningHour = 8
    var reminderSound = true

    override var workDays: Set<DayOfWeek> = WorkCalendar.defaultWorkDays

    // 동기화
    var syncEnabled = false
    var syncCodeProtected: String? = null
    var syncAuthProtected: String? = null
    var lastSyncUtc: Instant? = null
    var lastSyncError: String? = null

    var firstRunDone = false

    override fun isCategoryVisible(categoryId: String?): Boolean =
        if (categoryId == null) showUncategorized else categoryId !in hiddenCategoryIds

    fun toMap(): Map<String, Any?> = linkedMapOf(
        "deviceId" to deviceId, "deviceName" to deviceName,
        "hiddenCategoryIds" to hiddenCategoryIds.toList(), "showUncategorized" to showUncategorized, "defaultCategoryId" to defaultCategoryId,
        "hiddenCalendarIds" to hiddenCalendarIds.toList(), "seenCalendarIds" to seenCalendarIds.toList(), "phoneCalendarOn" to phoneCalendarOn, "lastEventTarget" to lastEventTarget,
        "showLunar" to showLunar, "weekStartsMonday" to weekStartsMonday, "showWeekNumbers" to showWeekNumbers, "privacyOn" to privacyOn,
        "widgetOpacity" to widgetOpacity, "widgetTheme" to widgetTheme,
        "defaultEventReminder" to defaultEventReminder, "deadlineSteps" to deadlineSteps, "deadlineHour" to deadlineHour,
        "phoneReminders" to phoneReminders, "morningSummary" to morningSummary, "morningHour" to morningHour, "reminderSound" to reminderSound,
        "workDays" to workDays.map { Dates.dowName(it) },
        "syncEnabled" to syncEnabled, "syncCodeProtected" to syncCodeProtected, "syncAuthProtected" to syncAuthProtected,
        "lastSyncUtc" to lastSyncUtc?.let(Dates::utcText), "lastSyncError" to lastSyncError, "firstRunDone" to firstRunDone,
    )

    fun save(dir: File) = SafeFile.write(File(dir, "settings.json"), Json.write(toMap()))

    companion object {
        fun load(dir: File): AppSettings {
            val s = AppSettings()
            SafeFile.read(File(dir, "settings.json")) { Json.obj(it) }?.let { m ->
                s.deviceId = m.str("deviceId") ?: ""
                s.deviceName = m.str("deviceName") ?: s.deviceName
                m.list("hiddenCategoryIds")?.forEach { (it as? String)?.let(s.hiddenCategoryIds::add) }
                s.showUncategorized = m.bool("showUncategorized", true)
                s.defaultCategoryId = m.str("defaultCategoryId") ?: CategoryItem.PERSONAL
                m.list("hiddenCalendarIds")?.forEach { (it as? Number)?.toLong()?.let(s.hiddenCalendarIds::add) }
                m.list("seenCalendarIds")?.forEach { (it as? Number)?.toLong()?.let(s.seenCalendarIds::add) }
                s.phoneCalendarOn = m.bool("phoneCalendarOn", true)
                s.lastEventTarget = m.str("lastEventTarget")
                s.showLunar = m.bool("showLunar", true)
                s.weekStartsMonday = m.bool("weekStartsMonday")
                s.showWeekNumbers = m.bool("showWeekNumbers")
                s.privacyOn = m.bool("privacyOn")
                s.widgetOpacity = m.int("widgetOpacity") ?: 88
                s.widgetTheme = m.str("widgetTheme") ?: "auto"
                s.defaultEventReminder = m.int("defaultEventReminder") ?: 10
                m.list("deadlineSteps")?.let { l -> s.deadlineSteps = l.mapNotNull { (it as? Number)?.toInt() } }
                s.deadlineHour = m.int("deadlineHour") ?: 9
                s.phoneReminders = m.bool("phoneReminders")
                s.morningSummary = m.bool("morningSummary", true)
                s.morningHour = m.int("morningHour") ?: 8
                s.reminderSound = m.bool("reminderSound", true)
                m.list("workDays")?.let { l -> s.workDays = l.mapNotNull { Dates.dow(it as? String) }.toSet() }
                s.syncEnabled = m.bool("syncEnabled")
                s.syncCodeProtected = m.str("syncCodeProtected")
                s.syncAuthProtected = m.str("syncAuthProtected")
                s.lastSyncUtc = Dates.utc(m.str("lastSyncUtc"))
                s.lastSyncError = m.str("lastSyncError")
                s.firstRunDone = m.bool("firstRunDone")
            }
            if (s.deviceId.isEmpty()) s.deviceId = "and-" + Ids.new().take(12)
            return s
        }
    }
}
