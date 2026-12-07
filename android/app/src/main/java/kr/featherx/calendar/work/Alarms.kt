package kr.featherx.calendar.work

import android.Manifest
import android.app.AlarmManager
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import kr.featherx.calendar.R
import kr.featherx.calendar.core.Json
import kr.featherx.calendar.core.ReminderDue
import kr.featherx.calendar.data.Repo
import kr.featherx.calendar.ui.DayActivity
import kr.featherx.calendar.ui.MainActivity
import kr.featherx.calendar.widget.WidgetActions
import kr.featherx.calendar.widget.Widgets
import java.io.File
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneId

/**
 * 알림 예약: 다음에 울릴 것 하나만 정확한 시각에 걸어 두고, 울리면 다음 것을 다시 검.
 * (일정 미리 알림 · 할 일 시각 · 마감 D-7·D-3·D-1·당일 · 아침 요약 · 자정에 위젯 날짜 바꾸기)
 */
object Alarms {
    private const val ACTION_TICK = "kr.featherx.calendar.TICK"
    const val ACTION_SNOOZE = "kr.featherx.calendar.SNOOZE"

    private fun pi(ctx: Context) = PendingIntent.getBroadcast(
        ctx, 1, Intent(ctx, AlarmReceiver::class.java).setAction(ACTION_TICK), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    fun schedule(ctx: Context) {
        Repo.io.execute { runCatching { scheduleNow(ctx) } }
    }

    private fun scheduleNow(ctx: Context) {
        val now = LocalDateTime.now()
        val s = Repo.settings
        val candidates = ArrayList<LocalDateTime>()
        Repo.dueBetween(now, now.plusDays(2)).firstOrNull()?.let { candidates.add(it.at) }
        if (s.morningSummary) {
            val m = now.toLocalDate().atTime(s.morningHour.coerceIn(5, 11), 0)
            candidates.add(if (m.isAfter(now)) m else m.plusDays(1))
        }
        candidates.add(now.toLocalDate().plusDays(1).atStartOfDay().plusSeconds(5)) // 자정: 위젯 날짜
        val next = candidates.minOrNull() ?: return
        val at = next.atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()
        val am = ctx.getSystemService(AlarmManager::class.java)
        val exact = Build.VERSION.SDK_INT < Build.VERSION_CODES.S || am.canScheduleExactAlarms()
        if (exact) am.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, pi(ctx))
        else am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, pi(ctx))
    }

    fun snooze(ctx: Context, title: String, body: String, ref: String, date: String, minutes: Long = 5) {
        val i = Intent(ctx, AlarmReceiver::class.java).setAction(ACTION_SNOOZE)
            .putExtra("title", title).putExtra("body", body).putExtra("ref", ref).putExtra("date", date)
        val p = PendingIntent.getBroadcast(ctx, (ref + date).hashCode(), i, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val am = ctx.getSystemService(AlarmManager::class.java)
        val at = System.currentTimeMillis() + minutes * 60_000
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.S || am.canScheduleExactAlarms()) am.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, p)
        else am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, p)
    }

    /** 울릴 때: 지난번 확인 뒤로 생긴 알림을 모두 보여 주고 다음 것을 검 */
    internal fun fire(ctx: Context) {
        val state = FiredState.load(ctx)
        val now = LocalDateTime.now()
        val from = state.lastCheck?.takeIf { it.isAfter(now.minusMinutes(30)) } ?: now.minusMinutes(30)
        for (r in Repo.dueBetween(from, now)) {
            if (state.fired.containsKey(r.key)) continue
            state.fired[r.key] = now
            Notifier.reminder(ctx, r)
        }
        // 아침 요약
        val s = Repo.settings
        val today = now.toLocalDate()
        if (s.morningSummary && now.hour >= s.morningHour && now.hour < 12) {
            val key = "morning|$today"
            if (!state.fired.containsKey(key)) {
                state.fired[key] = now
                Notifier.morning(ctx, today)
            }
        }
        if (state.lastDay != today) { state.lastDay = today; Widgets.updateAll(ctx) }
        state.lastCheck = now
        state.save(ctx)
        scheduleNow(ctx)
    }
}

/** 이미 울린 알림 기록 (다시 켜도 두 번 울리지 않게, 3일치만) */
internal class FiredState(val fired: HashMap<String, LocalDateTime>, var lastCheck: LocalDateTime?, var lastDay: LocalDate?) {
    fun save(ctx: Context) {
        val cutoff = LocalDateTime.now().minusDays(3)
        fired.entries.removeIf { it.value.isBefore(cutoff) }
        runCatching {
            kr.featherx.calendar.core.SafeFile.write(file(ctx), Json.write(linkedMapOf(
                "fired" to fired.mapValues { it.value.toString() }, "lastCheck" to lastCheck?.toString(), "lastDay" to lastDay?.toString(),
            )))
        }
    }

    companion object {
        private fun file(ctx: Context) = File(File(ctx.filesDir, "feather"), "reminders-fired.json")
        fun load(ctx: Context): FiredState {
            val m = kr.featherx.calendar.core.SafeFile.read(file(ctx)) { Json.obj(it) }
            val fired = HashMap<String, LocalDateTime>()
            @Suppress("UNCHECKED_CAST")
            (m?.get("fired") as? Map<String, Any?>)?.forEach { (k, v) -> runCatching { fired[k] = LocalDateTime.parse(v as String) } }
            return FiredState(fired, (m?.get("lastCheck") as? String)?.let { runCatching { LocalDateTime.parse(it) }.getOrNull() },
                (m?.get("lastDay") as? String)?.let { runCatching { LocalDate.parse(it) }.getOrNull() })
        }
    }
}

class AlarmReceiver : BroadcastReceiver() {
    override fun onReceive(ctx: Context, intent: Intent) {
        Repo.init(ctx.applicationContext)
        val pending = goAsync()
        Repo.io.execute {
            try {
                if (intent.action == Alarms.ACTION_SNOOZE) {
                    Notifier.show(ctx, "🔔 " + (intent.getStringExtra("title") ?: ""), intent.getStringExtra("body") ?: "",
                        intent.getStringExtra("ref") ?: "", intent.getStringExtra("date") ?: LocalDate.now().toString(), "snooze")
                } else Alarms.fire(ctx)
            } catch (_: Exception) {
            } finally {
                pending.finish()
            }
        }
    }
}

/** 폰을 켜거나 시각·시간대가 바뀌면 알림·위젯·작업을 다시 맞춤 */
class SystemReceiver : BroadcastReceiver() {
    override fun onReceive(ctx: Context, intent: Intent) {
        Repo.init(ctx.applicationContext)
        Alarms.schedule(ctx)
        FeatherJobs.ensure(ctx)
        Widgets.updateAll(ctx)
    }
}

object Notifier {
    private const val CH_REMIND = "remind"
    private const val CH_DAILY = "daily"
    private const val CH_SYNC = "sync"

    fun channels(ctx: Context) {
        val nm = ctx.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel(CH_REMIND, "일정·할 일·마감 알림", NotificationManager.IMPORTANCE_HIGH))
        nm.createNotificationChannel(NotificationChannel(CH_DAILY, "아침 요약", NotificationManager.IMPORTANCE_DEFAULT))
        nm.createNotificationChannel(NotificationChannel(CH_SYNC, "동기화 안내", NotificationManager.IMPORTANCE_LOW))
    }

    private fun can(ctx: Context) = Build.VERSION.SDK_INT < 33 ||
        ctx.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED

    private fun dayIntent(ctx: Context, date: String, code: Int): PendingIntent = PendingIntent.getActivity(
        ctx, code, Intent(ctx, DayActivity::class.java).putExtra(DayActivity.EXTRA_DATE, date).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    fun reminder(ctx: Context, r: ReminderDue) {
        val icon = when (r.kind) { "deadline" -> "⏰ "; "todo" -> "☑ "; else -> "🔔 " }
        show(ctx, icon + r.title, r.body, r.ref, r.date.toString(), r.kind)
    }

    fun show(ctx: Context, title: String, body: String, ref: String, date: String, kind: String) {
        if (!can(ctx)) return
        channels(ctx)
        val id = (ref + date + kind).hashCode()
        val b = NotificationCompat.Builder(ctx, CH_REMIND)
            .setSmallIcon(R.mipmap.ic_launcher)
            .setContentTitle(title)
            .setContentText(body)
            .setAutoCancel(true)
            .setCategory(if (kind == "deadline") NotificationCompat.CATEGORY_REMINDER else NotificationCompat.CATEGORY_EVENT)
            .setContentIntent(dayIntent(ctx, date, id))
            // 잠금 화면에는 내용을 숨김
            .setVisibility(NotificationCompat.VISIBILITY_PRIVATE)
            .setPublicVersion(NotificationCompat.Builder(ctx, CH_REMIND).setSmallIcon(R.mipmap.ic_launcher).setContentTitle("깃털 캘린더 알림").build())
        if (!Repo.settings.reminderSound) b.setSilent(true)
        if (kind == "todo") {
            b.addAction(0, "완료", PendingIntent.getBroadcast(ctx, id + 1,
                Intent(ctx, WidgetActions::class.java).setAction(WidgetActions.ACTION_TOGGLE_TODO).putExtra("id", ref).putExtra("date", date).putExtra("notif", id),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
        }
        if (kind == "event" || kind == "todo" || kind == "phone" || kind == "snooze") {
            b.addAction(0, "5분 뒤 다시", PendingIntent.getBroadcast(ctx, id + 2,
                Intent(ctx, WidgetActions::class.java).setAction(WidgetActions.ACTION_SNOOZE)
                    .putExtra("title", title.removePrefix("🔔 ").removePrefix("☑ ")).putExtra("body", body).putExtra("ref", ref).putExtra("date", date).putExtra("notif", id),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
        }
        runCatching { ctx.getSystemService(NotificationManager::class.java).notify(id, b.build()) }
    }

    fun morning(ctx: Context, today: LocalDate) {
        if (!can(ctx)) return
        val day = Repo.view.build(today, today, today)[today] ?: return
        val events = day.events.size
        val todos = day.todos.count { !it.done && it.carriedDays == 0 }
        val carried = day.todos.count { it.carriedDays > 0 }
        val dl = Repo.view.upcomingDeadlines(today, 7).filter { it.daysLeft >= 0 }
        if (events + todos + carried + dl.size == 0) return
        val parts = ArrayList<String>()
        if (events > 0) parts.add("일정 ${events}개")
        if (todos > 0) parts.add("할 일 ${todos}개")
        if (carried > 0) parts.add("밀린 할 일 ${carried}개")
        if (dl.isNotEmpty()) parts.add("이번 주 마감 ${dl.size}개 (${dl[0].label} ${dl[0].title})")
        val first = day.events.firstOrNull()?.let { "${it.timeLabel} ${it.title}" }
        channels(ctx)
        val b = NotificationCompat.Builder(ctx, CH_DAILY)
            .setSmallIcon(R.mipmap.ic_launcher)
            .setContentTitle("좋은 아침이에요 ☀")
            .setContentText(parts.joinToString(" · "))
            .setStyle(NotificationCompat.BigTextStyle().bigText(parts.joinToString(" · ") + (first?.let { "\n첫 일정: $it" } ?: "")))
            .setAutoCancel(true)
            .setVisibility(NotificationCompat.VISIBILITY_PRIVATE)
            .setContentIntent(dayIntent(ctx, today.toString(), 77))
        runCatching { ctx.getSystemService(NotificationManager::class.java).notify(77, b.build()) }
    }

    fun conflicts(ctx: Context, items: List<String>) {
        if (!can(ctx)) return
        channels(ctx)
        val b = NotificationCompat.Builder(ctx, CH_SYNC)
            .setSmallIcon(R.mipmap.ic_launcher)
            .setContentTitle("다른 기기와 동시에 고쳤어요")
            .setContentText(items.take(3).joinToString(", ") + " — 나중에 고친 내용을 남기고, 이전 내용은 '변경 이력'에 보관했어요")
            .setAutoCancel(true)
            .setContentIntent(PendingIntent.getActivity(ctx, 78, Intent(ctx, MainActivity::class.java).putExtra(MainActivity.EXTRA_SCREEN, "history"),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
        runCatching { ctx.getSystemService(NotificationManager::class.java).notify(78, b.build()) }
    }

    fun cancel(ctx: Context, id: Int) = runCatching { ctx.getSystemService(NotificationManager::class.java).cancel(id) }
}
