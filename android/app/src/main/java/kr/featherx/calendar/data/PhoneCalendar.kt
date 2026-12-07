package kr.featherx.calendar.data

import android.Manifest
import android.content.ContentUris
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.provider.CalendarContract
import android.provider.CalendarContract.Calendars
import android.provider.CalendarContract.Events
import android.provider.CalendarContract.Instances
import android.provider.CalendarContract.Reminders
import kr.featherx.calendar.core.AppSettings
import kr.featherx.calendar.core.ExtEvent
import kr.featherx.calendar.core.ExternalSource
import kr.featherx.calendar.core.Recurrence
import kr.featherx.calendar.core.RepeatKind
import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter

/** 폰에 연결된 달력 (구글 계정 등) */
data class PhoneCal(
    val id: Long, val name: String, val account: String, val accountType: String, val owner: String,
    val color: Int, val writable: Boolean, val primary: Boolean,
) {
    val isHoliday get() = owner.contains("#holiday@group.v.calendar.google.com")
    val colorHex get() = "#%06X".format(color and 0xFFFFFF)
}

/**
 * 폰 캘린더(안드로이드 CalendarContract) — 구글 계정이 폰에 있으면 구글 캘린더가 그대로 보이고,
 * 여기서 만들고 고친 일정은 폰의 구글 동기화로 구글에 올라감 (따로 구글 로그인이 필요 없음)
 */
class PhoneCalendar(private val ctx: Context, private val settings: () -> AppSettings) : ExternalSource {
    private val cr get() = ctx.contentResolver
    private var calCache: Pair<Long, List<PhoneCal>>? = null
    private val evCache = HashMap<Pair<LocalDate, LocalDate>, Pair<Long, List<ExtEvent>>>()

    fun hasRead() = ctx.checkSelfPermission(Manifest.permission.READ_CALENDAR) == PackageManager.PERMISSION_GRANTED
    fun hasWrite() = ctx.checkSelfPermission(Manifest.permission.WRITE_CALENDAR) == PackageManager.PERMISSION_GRANTED

    @Synchronized fun invalidate() { calCache = null; evCache.clear() }

    @Synchronized
    fun calendars(): List<PhoneCal> {
        if (!hasRead()) return emptyList()
        calCache?.let { if (System.currentTimeMillis() - it.first < 30_000) return it.second }
        val list = ArrayList<PhoneCal>()
        runCatching {
            cr.query(
                Calendars.CONTENT_URI,
                arrayOf(Calendars._ID, Calendars.CALENDAR_DISPLAY_NAME, Calendars.ACCOUNT_NAME, Calendars.ACCOUNT_TYPE, Calendars.OWNER_ACCOUNT,
                    Calendars.CALENDAR_COLOR, Calendars.CALENDAR_ACCESS_LEVEL, Calendars.IS_PRIMARY),
                null, null, null,
            )?.use { c ->
                while (c.moveToNext()) {
                    list.add(PhoneCal(
                        c.getLong(0), c.getString(1) ?: "달력", c.getString(2) ?: "", c.getString(3) ?: "", c.getString(4) ?: "",
                        c.getInt(5), c.getInt(6) >= Calendars.CAL_ACCESS_CONTRIBUTOR, c.getInt(7) == 1,
                    ))
                }
            }
        }
        val sorted = list.sortedWith(compareBy<PhoneCal>({ !it.primary }, { it.account }, { it.name }))
        calCache = System.currentTimeMillis() to sorted
        return sorted
    }

    /** 이 앱에서 보이게 한 달력인지 (새 달력은 처음 볼 때 한 번 정함 — 공휴일 달력은 깃털 공휴일과 겹쳐 숨김) */
    fun isShown(cal: PhoneCal): Boolean {
        val s = settings()
        if (cal.id !in s.seenCalendarIds) {
            s.seenCalendarIds.add(cal.id)
            if (cal.isHoliday) s.hiddenCalendarIds.add(cal.id)
            Repo.saveSettingsSoon()
        }
        return cal.id !in s.hiddenCalendarIds
    }

    fun writableCalendars(): List<PhoneCal> = calendars().filter { it.writable && isShown(it) }

    override fun eventsBetween(from: LocalDate, to: LocalDate): List<ExtEvent> {
        if (!settings().phoneCalendarOn || !hasRead()) return emptyList()
        synchronized(this) {
            evCache[from to to]?.let { if (System.currentTimeMillis() - it.first < 15_000) return it.second }
        }
        val cals = calendars().filter { isShown(it) }.associateBy { it.id }
        if (cals.isEmpty()) return emptyList()
        val zone = ZoneId.systemDefault()
        // 종일 일정은 UTC 0시로 저장돼 있어 하루씩 넉넉히
        val begin = from.minusDays(1).atStartOfDay(zone).toInstant().toEpochMilli()
        val end = to.plusDays(2).atStartOfDay(zone).toInstant().toEpochMilli()
        val uri = Instances.CONTENT_URI.buildUpon().also { ContentUris.appendId(it, begin); ContentUris.appendId(it, end) }.build()
        class Row(val eventId: Long, val b: Long, val e: Long, val title: String, val allDay: Boolean, val loc: String?, val desc: String?, val calId: Long, val color: Int, val status: Int)
        val rows = ArrayList<Row>()
        runCatching {
            cr.query(uri, arrayOf(Instances.EVENT_ID, Instances.BEGIN, Instances.END, Instances.TITLE, Instances.ALL_DAY, Instances.EVENT_LOCATION,
                Instances.DESCRIPTION, Instances.CALENDAR_ID, Instances.DISPLAY_COLOR, Instances.STATUS), null, null, Instances.BEGIN)?.use { c ->
                while (c.moveToNext()) {
                    val calId = c.getLong(7)
                    if (calId !in cals) continue
                    rows.add(Row(c.getLong(0), c.getLong(1), c.getLong(2), c.getString(3) ?: "(제목 없음)", c.getInt(4) == 1,
                        c.getString(5)?.takeIf { it.isNotBlank() }, c.getString(6)?.takeIf { it.isNotBlank() }, calId, c.getInt(8), c.getInt(9)))
                }
            }
        }
        // 구글 일정 아이디 (PC 쪽 키와 맞추려고)
        class EvInfo(val syncId: String?, val originalSyncId: String?, val rrule: String?)
        val info = HashMap<Long, EvInfo>()
        val ids = rows.map { it.eventId }.distinct()
        for (chunk in ids.chunked(400)) runCatching {
            cr.query(Events.CONTENT_URI, arrayOf(Events._ID, Events._SYNC_ID, Events.ORIGINAL_SYNC_ID, Events.RRULE),
                "${Events._ID} IN (${chunk.joinToString(",")})", null, null)?.use { c ->
                while (c.moveToNext()) info[c.getLong(0)] = EvInfo(c.getString(1), c.getString(2), c.getString(3))
            }
        }
        val reminders = if (settings().phoneReminders) remindersOf(ids) else emptyMap()
        val out = ArrayList<ExtEvent>()
        for (r in rows) {
            if (r.status == Events.STATUS_CANCELED) continue
            val cal = cals[r.calId] ?: continue
            val (s, e) = if (r.allDay) {
                LocalDateTime.ofInstant(Instant.ofEpochMilli(r.b), ZoneOffset.UTC) to LocalDateTime.ofInstant(Instant.ofEpochMilli(r.e), ZoneOffset.UTC)
            } else {
                LocalDateTime.ofInstant(Instant.ofEpochMilli(r.b), zone) to LocalDateTime.ofInstant(Instant.ofEpochMilli(r.e), zone)
            }
            val ex = ExtEvent(
                key(cal, r.eventId, info[r.eventId]?.syncId, info[r.eventId]?.originalSyncId, info[r.eventId]?.rrule, r.b, r.allDay),
                r.title, s, if (e.isBefore(s)) s else e, r.allDay, "#%06X".format((if (r.color != 0) r.color else cal.color) and 0xFFFFFF),
                r.loc, r.desc, cal.name, cal.writable, info[r.eventId]?.rrule != null || info[r.eventId]?.originalSyncId != null,
                reminders[r.eventId] ?: emptyList(), r.eventId, r.calId, r.b,
            )
            if (!ex.lastDate.isBefore(from) && !ex.startDate.isAfter(to)) out.add(ex)
        }
        synchronized(this) {
            if (evCache.size > 12) evCache.clear()
            evCache[from to to] = System.currentTimeMillis() to out
        }
        return out
    }

    private fun remindersOf(ids: List<Long>): Map<Long, List<Int>> {
        val map = HashMap<Long, MutableList<Int>>()
        for (chunk in ids.chunked(400)) runCatching {
            cr.query(Reminders.CONTENT_URI, arrayOf(Reminders.EVENT_ID, Reminders.MINUTES), "${Reminders.EVENT_ID} IN (${chunk.joinToString(",")})", null, null)?.use { c ->
                while (c.moveToNext()) map.getOrPut(c.getLong(0)) { ArrayList() }.add(c.getInt(1).let { if (it < 0) 10 else it })
            }
        }
        return map
    }

    // ───────────── 쓰기 (폰의 구글 동기화가 구글로 올림) ─────────────

    data class Draft(
        val calendarId: Long, val title: String, val start: LocalDateTime, val end: LocalDateTime, val allDay: Boolean,
        val location: String?, val description: String?, val recurrence: Recurrence?, val reminders: List<Int>,
    )

    private fun values(d: Draft, forInsert: Boolean): ContentValues {
        val zone = ZoneId.systemDefault()
        val v = ContentValues()
        if (forInsert) v.put(Events.CALENDAR_ID, d.calendarId)
        v.put(Events.TITLE, d.title)
        v.put(Events.EVENT_LOCATION, d.location ?: "")
        v.put(Events.DESCRIPTION, d.description ?: "")
        val startMs: Long; val endMs: Long
        if (d.allDay) {
            val sd = d.start.toLocalDate()
            var ed = d.end.toLocalDate()
            if (!ed.isAfter(sd)) ed = sd.plusDays(1)
            startMs = sd.atStartOfDay(ZoneOffset.UTC).toInstant().toEpochMilli()
            endMs = ed.atStartOfDay(ZoneOffset.UTC).toInstant().toEpochMilli()
            v.put(Events.ALL_DAY, 1)
            v.put(Events.EVENT_TIMEZONE, "UTC")
        } else {
            startMs = d.start.atZone(zone).toInstant().toEpochMilli()
            endMs = (if (d.end.isAfter(d.start)) d.end else d.start.plusHours(1)).atZone(zone).toInstant().toEpochMilli()
            v.put(Events.ALL_DAY, 0)
            v.put(Events.EVENT_TIMEZONE, zone.id)
        }
        v.put(Events.DTSTART, startMs)
        val rule = rrule(d.recurrence, d.start.toLocalDate())
        if (rule != null) {
            v.put(Events.RRULE, rule)
            v.put(Events.DURATION, "P${(endMs - startMs) / 1000}S")
            v.putNull(Events.DTEND)
        } else {
            v.put(Events.DTEND, endMs)
            if (!forInsert) { v.putNull(Events.RRULE); v.putNull(Events.DURATION) }
        }
        v.put(Events.HAS_ALARM, if (d.reminders.isNotEmpty()) 1 else 0)
        return v
    }

    private fun writeReminders(eventId: Long, minutes: List<Int>) {
        cr.delete(Reminders.CONTENT_URI, "${Reminders.EVENT_ID}=?", arrayOf(eventId.toString()))
        for (m in minutes.distinct().take(5)) cr.insert(Reminders.CONTENT_URI, ContentValues().apply {
            put(Reminders.EVENT_ID, eventId); put(Reminders.MINUTES, m); put(Reminders.METHOD, Reminders.METHOD_ALERT)
        })
    }

    fun insert(d: Draft): Long? {
        if (!hasWrite()) return null
        val uri = cr.insert(Events.CONTENT_URI, values(d, true)) ?: return null
        val id = ContentUris.parseId(uri)
        writeReminders(id, d.reminders)
        invalidate()
        return id
    }

    /** 반복이 아닌 일정 고치기 (반복 일정은 폰 달력 앱에서 — 여러 경우가 있어 안전하게) */
    fun update(eventId: Long, d: Draft): Boolean {
        if (!hasWrite()) return false
        val n = cr.update(ContentUris.withAppendedId(Events.CONTENT_URI, eventId), values(d, false), null, null)
        if (n > 0) writeReminders(eventId, d.reminders)
        invalidate()
        return n > 0
    }

    fun delete(eventId: Long): Boolean {
        if (!hasWrite()) return false
        val n = cr.delete(ContentUris.withAppendedId(Events.CONTENT_URI, eventId), null, null)
        invalidate()
        return n > 0
    }

    /** 폰의 달력 앱에서 열기 (반복 일정 고치기 등) */
    fun openIntent(ev: ExtEvent): Intent = Intent(Intent.ACTION_VIEW, ContentUris.withAppendedId(Events.CONTENT_URI, ev.eventId))
        .putExtra(CalendarContract.EXTRA_EVENT_BEGIN_TIME, ev.beginMillis)
        .putExtra(CalendarContract.EXTRA_EVENT_END_TIME, ev.beginMillis + java.time.Duration.between(ev.start, ev.end).toMillis())
        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

    companion object {
        private val UTC_STAMP = DateTimeFormatter.ofPattern("yyyyMMdd'T'HHmmss'Z'").withZone(ZoneOffset.UTC)
        private val UTC_DAY = DateTimeFormatter.ofPattern("yyyyMMdd").withZone(ZoneOffset.UTC)

        /** "계정|달력|일정" — PC의 구글 일정 키와 같게 (반복 일정 한 번은 구글 방식 '아이디_시각') */
        fun key(cal: PhoneCal, eventId: Long, syncId: String?, originalSyncId: String?, rrule: String?, beginMs: Long, allDay: Boolean): String {
            val calKey = cal.owner.ifEmpty { cal.id.toString() }
            val stamp = (if (allDay) UTC_DAY else UTC_STAMP).format(Instant.ofEpochMilli(beginMs))
            val ev = when {
                syncId != null && rrule != null -> "${syncId}_$stamp"
                syncId != null -> syncId
                rrule != null -> "and-${eventId}_$stamp"
                else -> "and-$eventId"
            }
            return "${cal.account}|$calKey|$ev"
        }

        private val DOW = arrayOf("SU", "MO", "TU", "WE", "TH", "FR", "SA")

        /** 깃털 반복 → RRULE (음력 반복은 폰 달력이 지원하지 않아 null) */
        fun rrule(r: Recurrence?, start: LocalDate): String? {
            if (r == null || r.kind == RepeatKind.None || r.kind == RepeatKind.LunarYearly) return null
            val sb = StringBuilder()
            when (r.kind) {
                RepeatKind.Daily -> sb.append("FREQ=DAILY")
                RepeatKind.Weekdays -> sb.append("FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR")
                RepeatKind.Weekly -> sb.append("FREQ=WEEKLY;BYDAY=").append((r.days?.takeIf { it.isNotEmpty() } ?: listOf(start.dayOfWeek)).joinToString(",") { DOW[it.value % 7] })
                RepeatKind.Monthly -> {
                    sb.append("FREQ=MONTHLY")
                    val w = r.weekOfMonth
                    val md = r.monthDay
                    if (w != null && w != 0) sb.append(";BYDAY=").append(w).append(DOW[start.dayOfWeek.value % 7])
                    else if (md != null && md != 0) sb.append(";BYMONTHDAY=").append(md)
                }
                RepeatKind.Yearly -> sb.append("FREQ=YEARLY")
                else -> return null
            }
            if (r.interval > 1 && r.kind != RepeatKind.Weekdays) sb.append(";INTERVAL=").append(r.interval)
            val u = r.until
            val c = r.count
            if (u != null) sb.append(";UNTIL=").append("%04d%02d%02d".format(u.year, u.monthValue, u.dayOfMonth)).append("T235959Z")
            else if (c != null) sb.append(";COUNT=").append(c)
            return sb.toString()
        }
    }
}
