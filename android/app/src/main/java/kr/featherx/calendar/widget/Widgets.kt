package kr.featherx.calendar.widget

import android.app.PendingIntent
import android.app.WallpaperColors
import android.app.WallpaperManager
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.res.Configuration
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.os.Build
import android.os.Bundle
import android.text.SpannableStringBuilder
import android.text.Spanned
import android.text.TextUtils
import android.text.style.BackgroundColorSpan
import android.text.style.ForegroundColorSpan
import android.text.style.StrikethroughSpan
import android.text.style.StyleSpan
import android.util.TypedValue
import android.view.View
import android.widget.RemoteViews
import kr.featherx.calendar.R
import kr.featherx.calendar.core.*
import kr.featherx.calendar.data.Repo
import kr.featherx.calendar.ui.DayActivity
import kr.featherx.calendar.ui.MainActivity
import kr.featherx.calendar.ui.QuickAddActivity
import kr.featherx.calendar.work.Alarms
import kr.featherx.calendar.work.Notifier
import java.time.LocalDate

/** 위젯 색 (밝은·어두운 모양, 배경을 비우면 바탕화면 밝기에 맞춘 글자색) */
class WTheme(val dark: Boolean, val bg: Int, val bgAlpha: Int, val ink: Int, val sub: Int, val cell: Int, val cellAlpha: Int) {
    val holiday = Color.parseColor("#E5484D")
    val saturday = if (dark) Color.parseColor("#8FB0FF") else Color.parseColor("#3B6FE0")
    val accent = Color.parseColor("#4F6BED")
    val warn = Color.parseColor("#F59E0B")
}

object Widgets {
    fun theme(ctx: Context): WTheme {
        val s = Repo.settings
        val night = (ctx.resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES
        val op = s.widgetOpacity.coerceIn(0, 100)
        var dark = when (s.widgetTheme) { "dark" -> true; "light" -> false; else -> night }
        if (s.widgetTheme == "auto" && op < 35 && Build.VERSION.SDK_INT >= 27) {
            // 배경을 거의 비우면 바탕화면 그림 밝기에 맞춰 글자색을 정함
            runCatching {
                val wc = WallpaperManager.getInstance(ctx).getWallpaperColors(WallpaperManager.FLAG_SYSTEM)
                if (wc != null) dark = (wc.colorHints and WallpaperColors.HINT_SUPPORTS_DARK_TEXT) == 0
            }
        }
        return if (dark) WTheme(true, Color.parseColor("#1F2228"), op * 255 / 100, Color.parseColor("#ECEEF2"), Color.parseColor("#9AA1AD"), Color.WHITE, 16)
        else WTheme(false, Color.WHITE, op * 255 / 100, Color.parseColor("#1E2228"), Color.parseColor("#6B7280"), Color.BLACK, 9)
    }

    fun updateAll(ctx: Context) {
        val mgr = AppWidgetManager.getInstance(ctx)
        for ((cls, fn) in listOf<Pair<Class<*>, (Context, AppWidgetManager, Int) -> Unit>>(
            MonthWidget::class.java to MonthWidget::update, TodayWidget::class.java to TodayWidget::update, DdayWidget::class.java to DdayWidget::update,
        )) {
            for (id in mgr.getAppWidgetIds(ComponentName(ctx, cls))) runCatching { fn(ctx, mgr, id) }
        }
    }

    fun dp(ctx: Context, v: Float) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v, ctx.resources.displayMetrics)
    fun sp(ctx: Context, v: Float) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, v, ctx.resources.displayMetrics)

    /** 글자 폭을 재서 한 줄에 맞게 자름 (위젯 글은 줄바꿈 대신 … 로) */
    fun fit(text: String, paint: Paint, maxPx: Float): String =
        if (paint.measureText(text) <= maxPx) text else TextUtils.ellipsize(text, android.text.TextPaint(paint), maxPx, TextUtils.TruncateAt.END).toString()

    fun dayPi(ctx: Context, date: LocalDate, code: Int): PendingIntent = PendingIntent.getActivity(
        ctx, code, Intent(ctx, DayActivity::class.java).putExtra(DayActivity.EXTRA_DATE, date.toString())
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    fun addPi(ctx: Context, date: LocalDate?, code: Int): PendingIntent = PendingIntent.getActivity(
        ctx, code, Intent(ctx, QuickAddActivity::class.java).also { i -> date?.let { i.putExtra(QuickAddActivity.EXTRA_DATE, it.toString()) } }
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    fun appPi(ctx: Context, code: Int): PendingIntent = PendingIntent.getActivity(
        ctx, code, Intent(ctx, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    fun actionPi(ctx: Context, action: String, widgetId: Int, code: Int, extras: Bundle? = null): PendingIntent = PendingIntent.getBroadcast(
        ctx, code, Intent(ctx, WidgetActions::class.java).setAction(action).putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widgetId).also { i -> extras?.let { i.putExtras(it) } },
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )

    fun background(v: RemoteViews, t: WTheme) {
        v.setInt(R.id.bg, "setColorFilter", t.bg)
        v.setInt(R.id.bg, "setImageAlpha", t.bgAlpha)
    }

    fun privacyButton(ctx: Context, v: RemoteViews, widgetId: Int, code: Int) {
        v.setTextViewText(R.id.btn_lock, if (Repo.settings.privacyOn) "🔒" else "🔓")
        v.setOnClickPendingIntent(R.id.btn_lock, actionPi(ctx, WidgetActions.ACTION_PRIVACY, widgetId, code))
    }

    fun colorInt(hex: String?, fallback: Int): Int = runCatching { Color.parseColor(hex) }.getOrDefault(fallback)

    fun withAlpha(c: Int, a: Int) = Color.argb(a, Color.red(c), Color.green(c), Color.blue(c))

    fun span(sb: SpannableStringBuilder, text: String, vararg spans: Any) {
        val s = sb.length
        sb.append(text)
        for (x in spans) sb.setSpan(x, s, sb.length, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
    }

    val BOLD get() = StyleSpan(Typeface.BOLD)
    fun fg(c: Int) = ForegroundColorSpan(c)
    fun bgSpan(c: Int) = BackgroundColorSpan(c)
    val STRIKE get() = StrikethroughSpan()
}

// ───────────────────────── 한 달 달력 위젯 ─────────────────────────

class MonthWidget : AppWidgetProvider() {
    override fun onUpdate(ctx: Context, mgr: AppWidgetManager, ids: IntArray) {
        Repo.init(ctx.applicationContext)
        for (id in ids) runCatching { update(ctx, mgr, id) }
    }

    override fun onAppWidgetOptionsChanged(ctx: Context, mgr: AppWidgetManager, id: Int, newOptions: Bundle) {
        Repo.init(ctx.applicationContext)
        runCatching { update(ctx, mgr, id) }
    }

    override fun onDeleted(ctx: Context, ids: IntArray) {
        val p = ctx.getSharedPreferences("widgets", Context.MODE_PRIVATE).edit()
        for (id in ids) p.remove("m$id")
        p.apply()
    }

    companion object {
        fun offset(ctx: Context, id: Int) = ctx.getSharedPreferences("widgets", Context.MODE_PRIVATE).getInt("m$id", 0)
        fun setOffset(ctx: Context, id: Int, v: Int) = ctx.getSharedPreferences("widgets", Context.MODE_PRIVATE).edit().putInt("m$id", v).apply()

        fun update(ctx: Context, mgr: AppWidgetManager, id: Int) {
            Repo.init(ctx.applicationContext)
            mgr.updateAppWidget(id, build(ctx, id, mgr.getAppWidgetOptions(id)))
        }

        fun build(ctx: Context, id: Int, opts: Bundle?): RemoteViews {
            val s = Repo.settings
            val t = Widgets.theme(ctx)
            val today = LocalDate.now()
            val month = today.withDayOfMonth(1).plusMonths(offset(ctx, id).toLong())
            val startDow = if (s.weekStartsMonday) 1 else 0
            val first = month.minusDays(((Dates.dowIndex(month.dayOfWeek) - startDow + 7) % 7).toLong())
            val last = month.plusMonths(1).minusDays(1)
            val weeks = (first.daysUntil(last) / 7 + 1).toInt()
            val data = Repo.view.build(first, first.plusDays(weeks * 7L - 1), today)
            val v = RemoteViews(ctx.packageName, R.layout.widget_month)
            Widgets.background(v, t)

            // 크기에 맞춰 칸에 보일 줄 수
            val wDp = (opts?.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH) ?: 0).takeIf { it > 0 } ?: 300
            val hDp = (opts?.getInt(AppWidgetManager.OPTION_APPWIDGET_MAX_HEIGHT) ?: 0).takeIf { it > 0 } ?: 300
            val deadlines = if (s.privacyOn) emptyList() else Repo.view.upcomingDeadlines(today, 30).filter { it.daysLeft >= 0 }.take(3)
            val used = 14 + 34 + 18 + (if (deadlines.isNotEmpty()) 16 else 0)
            val rowDp = (hDp - used).toFloat() / weeks
            val lines = ((rowDp - 27) / 12.5f).toInt().coerceIn(0, 5)
            // 글꼴 대체·자간 차이를 감안해 15% 여유 (한 줄에 한 건씩 보이게)
            val cellPx = Widgets.dp(ctx, (wDp - 16).toFloat() / 7f - 4f) * 0.85f

            // 머리줄
            v.setTextViewText(R.id.title, "${month.monthValue}월")
            v.setTextColor(R.id.title, t.ink)
            val info = StringBuilder("${month.year}")
            if (!s.privacyOn) {
                if (month.year == today.year && month.monthValue == today.monthValue) info.append(" · 남은 근무일 ${WorkCalendar.remainingWorkdays(today, s.workDays)}")
                else info.append(" · 근무일 ${WorkCalendar.workdaysInMonth(month.year, month.monthValue, s.workDays)}")
            }
            v.setTextViewText(R.id.subtitle, info)
            v.setTextColor(R.id.subtitle, t.sub)
            for (b in listOf(R.id.btn_prev, R.id.btn_next)) v.setTextColor(b, t.sub)
            v.setTextColor(R.id.btn_today, t.ink)
            v.setInt(R.id.btn_today, "setBackgroundResource", if (t.dark) R.drawable.w_pill_dark else R.drawable.w_pill)
            v.setOnClickPendingIntent(R.id.btn_prev, Widgets.actionPi(ctx, WidgetActions.ACTION_PREV, id, id * 10 + 1))
            v.setOnClickPendingIntent(R.id.btn_next, Widgets.actionPi(ctx, WidgetActions.ACTION_NEXT, id, id * 10 + 2))
            v.setOnClickPendingIntent(R.id.btn_today, Widgets.actionPi(ctx, WidgetActions.ACTION_TODAY, id, id * 10 + 3))
            v.setOnClickPendingIntent(R.id.title, Widgets.appPi(ctx, id * 10 + 4))
            v.setOnClickPendingIntent(R.id.btn_add, Widgets.addPi(ctx, if (offset(ctx, id) == 0) today else month, id * 10 + 5))
            Widgets.privacyButton(ctx, v, id, id * 10 + 6)

            if (deadlines.isNotEmpty()) {
                val sb = SpannableStringBuilder()
                for (d in deadlines) {
                    if (sb.isNotEmpty()) sb.append("   ")
                    val c = if (d.daysLeft <= 1) t.holiday else if (d.daysLeft <= 3) t.warn else t.accent
                    Widgets.span(sb, d.label, Widgets.fg(c), Widgets.BOLD)
                    Widgets.span(sb, " " + d.title, Widgets.fg(t.ink))
                }
                v.setTextViewText(R.id.deadlines, sb)
                v.setViewVisibility(R.id.deadlines, View.VISIBLE)
            } else v.setViewVisibility(R.id.deadlines, View.GONE)

            // 요일 줄
            v.removeAllViews(R.id.dow_row)
            for (i in 0 until 7) {
                val dow = (i + startDow) % 7
                val dv = RemoteViews(ctx.packageName, R.layout.widget_dow)
                dv.setTextViewText(R.id.dow, Dates.KO_DOW[dow])
                dv.setTextColor(R.id.dow, if (dow == 0) t.holiday else if (dow == 6) t.saturday else t.sub)
                v.addView(R.id.dow_row, dv)
            }

            // 날짜 칸
            val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { textSize = Widgets.sp(ctx, 9.5f) }
            v.removeAllViews(R.id.grid)
            for (r in 0 until weeks) {
                val row = RemoteViews(ctx.packageName, R.layout.widget_month_row)
                for (c in 0 until 7) {
                    val d = first.plusDays((r * 7 + c).toLong())
                    row.addView(R.id.row, cell(ctx, t, d, data[d], d.monthValue != month.monthValue, d == today, lines, paint, cellPx, id * 100 + r * 7 + c))
                }
                v.addView(R.id.grid, row)
            }
            return v
        }

        private fun cell(ctx: Context, t: WTheme, d: LocalDate, day: DayData?, other: Boolean, isToday: Boolean, lines: Int, paint: Paint, cellPx: Float, code: Int): RemoteViews {
            val s = Repo.settings
            val cv = RemoteViews(ctx.packageName, R.layout.widget_month_cell)
            val hl = day?.highlight?.takeIf { !s.privacyOn }
            val ink = if (hl != null) Color.parseColor("#1E2228") else t.ink
            val sub = if (hl != null) Color.parseColor("#4B5563") else t.sub
            if (hl != null) {
                cv.setInt(R.id.cell_bg, "setColorFilter", Widgets.colorInt(Palette.highlighterHex(hl), Color.YELLOW))
                cv.setInt(R.id.cell_bg, "setImageAlpha", if (t.dark) 215 else 235)
            } else {
                cv.setInt(R.id.cell_bg, "setColorFilter", t.cell)
                cv.setInt(R.id.cell_bg, "setImageAlpha", if (other) 0 else t.cellAlpha)
            }
            val red = day?.isHoliday == true || d.dayOfWeek == java.time.DayOfWeek.SUNDAY
            var numColor = if (red) t.holiday else if (d.dayOfWeek == java.time.DayOfWeek.SATURDAY) t.saturday else ink
            if (other) numColor = Widgets.withAlpha(numColor, 100)
            cv.setTextViewText(R.id.num, d.dayOfMonth.toString())
            if (isToday) {
                cv.setInt(R.id.num, "setBackgroundResource", R.drawable.w_today)
                cv.setTextColor(R.id.num, Color.WHITE)
            } else cv.setTextColor(R.id.num, numColor)

            // 공휴일 이름 · 음력 (1일·15일)
            val subText = day?.holidayName?.let { it.replace("대체공휴일", "대체") }
                ?: day?.lunarLabel?.takeIf { lines >= 1 && (it.endsWith(".1") || it.endsWith(".15")) }?.let { "음 $it" }
            if (subText != null && !other) {
                cv.setTextViewText(R.id.sub, subText)
                cv.setTextColor(R.id.sub, if (day?.holidayName != null) t.holiday else sub)
                cv.setViewVisibility(R.id.sub, View.VISIBLE)
            } else cv.setViewVisibility(R.id.sub, View.GONE)

            // 일정·할 일 (공휴일·음력 줄이 있으면 그만큼 한 줄 덜)
            val lines = if (subText != null && !other && lines >= 2) lines - 1 else lines
            val sb = SpannableStringBuilder()
            if (day != null && !other) {
                val entries = ArrayList<(SpannableStringBuilder) -> Unit>()
                val dots = ArrayList<Int>()
                for (e in day.events) {
                    val color = Widgets.colorInt(e.color, t.accent)
                    dots.add(if (e.isDeadline) t.holiday else color)
                    entries.add { b ->
                        Widgets.span(b, "▍", Widgets.fg(color))
                        val title = (if (e.isDeadline) "⏰" else "") + e.title
                        val txt = Widgets.fit(title, paint, cellPx - paint.measureText("▍"))
                        if (e.highlight != null) Widgets.span(b, txt, Widgets.fg(Color.parseColor("#1E2228")), Widgets.bgSpan(Widgets.colorInt(Palette.highlighterHex(e.highlight), Color.YELLOW)))
                        else Widgets.span(b, txt, Widgets.fg(ink))
                    }
                }
                for (td in day.todos) {
                    if (td.carriedDays < 0) continue
                    if (!td.done) dots.add(Widgets.colorInt(td.color, t.accent))
                    entries.add { b ->
                        val box = if (td.done) "☑" else if (td.carriedDays > 0) "↪" else "☐"
                        Widgets.span(b, box, Widgets.fg(if (td.carriedDays > 0) t.warn else sub))
                        val txt = Widgets.fit(td.item.title, paint, cellPx - paint.measureText(box))
                        if (td.done) Widgets.span(b, txt, Widgets.fg(sub), Widgets.STRIKE) else Widgets.span(b, txt, Widgets.fg(ink))
                    }
                }
                if (day.memo != null) entries.add { b -> Widgets.span(b, "✎" + Widgets.fit(Markup.firstLine(day.memo!!.text), paint, cellPx - paint.measureText("✎")), Widgets.fg(sub)) }
                if (s.privacyOn || lines == 0) {
                    // 가림 모드·작은 칸: 색 점만
                    for (c in dots.take(4)) Widgets.span(sb, "•", Widgets.fg(c))
                } else if (entries.size <= lines) {
                    entries.forEachIndexed { i, f -> if (i > 0) sb.append('\n'); f(sb) }
                } else {
                    val shown = (lines - 1).coerceAtLeast(0)
                    entries.take(shown).forEachIndexed { i, f -> if (i > 0) sb.append('\n'); f(sb) }
                    if (shown > 0) sb.append('\n')
                    Widgets.span(sb, "+${entries.size - shown}", Widgets.fg(sub))
                }
            }
            cv.setTextViewText(R.id.lines, sb)
            cv.setInt(R.id.lines, "setMaxLines", maxOf(1, lines))
            cv.setInt(R.id.lines, "setGravity", if (s.privacyOn || lines == 0) android.view.Gravity.CENTER_HORIZONTAL else android.view.Gravity.START)
            cv.setOnClickPendingIntent(R.id.cell, Widgets.dayPi(ctx, d, code))
            return cv
        }
    }
}

// ───────────────────────── 오늘 위젯 ─────────────────────────

class TodayWidget : AppWidgetProvider() {
    override fun onUpdate(ctx: Context, mgr: AppWidgetManager, ids: IntArray) {
        Repo.init(ctx.applicationContext)
        for (id in ids) runCatching { update(ctx, mgr, id) }
    }

    override fun onAppWidgetOptionsChanged(ctx: Context, mgr: AppWidgetManager, id: Int, newOptions: Bundle) {
        Repo.init(ctx.applicationContext)
        runCatching { update(ctx, mgr, id) }
    }

    companion object {
        fun update(ctx: Context, mgr: AppWidgetManager, id: Int) {
            Repo.init(ctx.applicationContext)
            mgr.updateAppWidget(id, build(ctx, id, mgr.getAppWidgetOptions(id)))
        }

        fun build(ctx: Context, id: Int, opts: Bundle?): RemoteViews {
            val s = Repo.settings
            val t = Widgets.theme(ctx)
            val today = LocalDate.now()
            val v = RemoteViews(ctx.packageName, R.layout.widget_today)
            Widgets.background(v, t)
            val hDp = (opts?.getInt(AppWidgetManager.OPTION_APPWIDGET_MAX_HEIGHT) ?: 0).takeIf { it > 0 } ?: 170
            val wDp = (opts?.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH) ?: 0).takeIf { it > 0 } ?: 280
            val maxRows = ((hDp - 66) / 25).coerceIn(1, 14)
            val data = Repo.view.build(today, today.plusDays(1), today)
            val td = data[today]

            v.setTextViewText(R.id.day, today.dayOfMonth.toString())
            v.setTextColor(R.id.day, if (td?.isHoliday == true || today.dayOfWeek == java.time.DayOfWeek.SUNDAY) t.holiday else t.ink)
            v.setTextViewText(R.id.date, "${today.monthValue}월 ${today.dayOfMonth}일 ${Dates.ko(today.dayOfWeek)}요일")
            v.setTextColor(R.id.date, t.ink)
            val info = ArrayList<String>()
            td?.holidayName?.let { info.add(it) }
            if (s.showLunar && Lunar.inRange(today)) Lunar.toLunar(today).let { info.add("음 ${if (it.leap) "윤" else ""}${it.month}.${it.day}") }
            if (td?.isWorkday == true) info.add("남은 근무일 ${WorkCalendar.remainingWorkdays(today, s.workDays)}일") else info.add("쉬는 날")
            v.setTextViewText(R.id.info, info.joinToString(" · "))
            v.setTextColor(R.id.info, if (td?.isHoliday == true) t.holiday else t.sub)
            v.setOnClickPendingIntent(R.id.head, Widgets.dayPi(ctx, today, id * 10 + 1))
            v.setOnClickPendingIntent(R.id.btn_add, Widgets.addPi(ctx, today, id * 10 + 2))
            Widgets.privacyButton(ctx, v, id, id * 10 + 3)

            val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { textSize = Widgets.sp(ctx, 13.5f) }
            val textPx = Widgets.dp(ctx, (wDp - 24 - 44).toFloat())
            v.removeAllViews(R.id.rows)
            var count = 0
            var code = id * 100

            fun addRow(lead: CharSequence, leadColor: Int, text: CharSequence, click: PendingIntent?, leadClick: PendingIntent? = null) {
                val r = RemoteViews(ctx.packageName, R.layout.widget_today_row)
                r.setTextViewText(R.id.lead, lead)
                r.setTextColor(R.id.lead, leadColor)
                r.setTextViewText(R.id.text, text)
                r.setTextColor(R.id.text, t.ink)
                click?.let { r.setOnClickPendingIntent(R.id.row, it) }
                leadClick?.let { r.setOnClickPendingIntent(R.id.lead, it) }
                v.addView(R.id.rows, r)
                count++
            }

            fun section(label: String, day: DayData?, date: LocalDate) {
                if (day == null) return
                val evs = day.events
                val tds = day.todos.filter { it.carriedDays >= 0 && (date == today || !it.done) }
                if (evs.isEmpty() && tds.isEmpty()) return
                if (date != today) {
                    if (count >= maxRows) return
                    val sb = SpannableStringBuilder()
                    Widgets.span(sb, label, Widgets.fg(t.sub), Widgets.BOLD)
                    addRow("", t.sub, sb, Widgets.dayPi(ctx, date, ++code))
                }
                // 줄이 모자라면 마지막 줄은 '+N개 더 보기'로 남겨 둠
                val rows = ArrayList<() -> Unit>()
                for (e in evs) rows.add {
                    val sb = SpannableStringBuilder()
                    Widgets.span(sb, "▍", Widgets.fg(Widgets.colorInt(e.color, t.accent)))
                    val title = if (s.privacyOn) "일정" else (if (e.overlaps) "⚠ " else "") + (if (e.isDeadline) "⏰ " else "") + e.title
                    val txt = Widgets.fit(title, paint, textPx - paint.measureText("▍"))
                    if (!s.privacyOn && e.highlight != null) Widgets.span(sb, txt, Widgets.fg(Color.parseColor("#1E2228")), Widgets.bgSpan(Widgets.colorInt(Palette.highlighterHex(e.highlight), Color.YELLOW)))
                    else Widgets.span(sb, txt)
                    addRow(e.timeLabel, if (e.overlaps) t.warn else t.sub, sb, Widgets.dayPi(ctx, date, ++code))
                }
                for (x in tds) rows.add {
                    val sb = SpannableStringBuilder()
                    val title = if (s.privacyOn) "할 일" else (if (x.item.isDeadline) "⏰ " else "") + x.item.title
                    val txt = Widgets.fit(title + (if (x.carriedDays > 0) "  ${x.carriedDays}일째" else ""), paint, textPx)
                    if (x.done) Widgets.span(sb, txt, Widgets.fg(t.sub), Widgets.STRIKE) else Widgets.span(sb, txt)
                    val toggle = Widgets.actionPi(ctx, WidgetActions.ACTION_TOGGLE_TODO, id, ++code,
                        Bundle().apply { putString("id", x.item.id); putString("date", x.shownOn.toString()) })
                    addRow(if (x.done) "☑" else if (x.carriedDays > 0) "↪" else "☐", if (x.carriedDays > 0) t.warn else Widgets.colorInt(x.color, t.accent), sb,
                        Widgets.dayPi(ctx, date, ++code), toggle)
                }
                var shown = 0
                for ((i, add) in rows.withIndex()) {
                    val left = rows.size - i - 1
                    if (count >= maxRows || (left > 0 && count >= maxRows - 1)) break
                    add()
                    shown++
                }
                if (shown < rows.size) {
                    val sb = SpannableStringBuilder()
                    Widgets.span(sb, "+${rows.size - shown}개 더 보기", Widgets.fg(t.sub))
                    addRow("", t.sub, sb, Widgets.dayPi(ctx, date, ++code))
                }
            }
            section("오늘", td, today)
            if (count < maxRows) section("내일", data[today.plusDays(1)], today.plusDays(1))
            if (count == 0) {
                val sb = SpannableStringBuilder()
                Widgets.span(sb, "오늘은 일정이 없어요 · ", Widgets.fg(t.sub))
                Widgets.span(sb, "+ 로 바로 넣기", Widgets.fg(t.accent))
                addRow("", t.sub, sb, Widgets.addPi(ctx, today, ++code))
            }
            return v
        }
    }
}

// ───────────────────────── D-day 위젯 ─────────────────────────

class DdayWidget : AppWidgetProvider() {
    override fun onUpdate(ctx: Context, mgr: AppWidgetManager, ids: IntArray) {
        Repo.init(ctx.applicationContext)
        for (id in ids) runCatching { update(ctx, mgr, id) }
    }

    companion object {
        fun update(ctx: Context, mgr: AppWidgetManager, id: Int) {
            Repo.init(ctx.applicationContext)
            val t = Widgets.theme(ctx)
            val today = LocalDate.now()
            val v = RemoteViews(ctx.packageName, R.layout.widget_dday)
            Widgets.background(v, t)
            val dl = Repo.view.upcomingDeadlines(today, 120).firstOrNull { it.daysLeft >= 0 }
            if (dl == null) {
                v.setTextViewText(R.id.dday, "🪶")
                v.setTextViewText(R.id.what, "다가오는 마감이 없어요")
                v.setTextViewText(R.id.`when`, "")
                v.setOnClickPendingIntent(R.id.root, Widgets.addPi(ctx, today, id * 10 + 1))
            } else {
                v.setTextViewText(R.id.dday, dl.label)
                v.setTextColor(R.id.dday, if (dl.daysLeft <= 1) t.holiday else if (dl.daysLeft <= 3) t.warn else t.accent)
                v.setTextViewText(R.id.what, if (Repo.settings.privacyOn) "마감" else dl.title)
                v.setTextViewText(R.id.`when`, "${dl.date.monthValue}월 ${dl.date.dayOfMonth}일 (${Dates.ko(dl.date.dayOfWeek)})")
                v.setOnClickPendingIntent(R.id.root, Widgets.dayPi(ctx, dl.date, id * 10 + 2))
            }
            v.setTextColor(R.id.what, t.ink)
            v.setTextColor(R.id.`when`, t.sub)
            mgr.updateAppWidget(id, v)
        }
    }
}

// ───────────────────────── 위젯·알림 단추 ─────────────────────────

class WidgetActions : BroadcastReceiver() {
    override fun onReceive(ctx: Context, intent: Intent) {
        Repo.init(ctx.applicationContext)
        // 위젯을 다시 그리는 동안 앱이 꺼지지 않게 (화면 스레드 밖에서)
        val pending = goAsync()
        Repo.io.execute {
            try { handle(ctx, intent) } catch (_: Exception) { } finally { pending.finish() }
        }
    }

    private fun handle(ctx: Context, intent: Intent) {
        val id = intent.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, -1)
        val mgr = AppWidgetManager.getInstance(ctx)
        when (intent.action) {
            ACTION_PREV, ACTION_NEXT, ACTION_TODAY -> if (id >= 0) {
                val off = when (intent.action) { ACTION_PREV -> MonthWidget.offset(ctx, id) - 1; ACTION_NEXT -> MonthWidget.offset(ctx, id) + 1; else -> 0 }
                MonthWidget.setOffset(ctx, id, off)
                MonthWidget.update(ctx, mgr, id)
            }
            ACTION_PRIVACY -> {
                Repo.settings.privacyOn = !Repo.settings.privacyOn
                Repo.saveSettings()
                Widgets.updateAll(ctx)
            }
            ACTION_TOGGLE_TODO -> {
                val tid = intent.getStringExtra("id") ?: return
                val date = intent.getStringExtra("date")?.let { runCatching { LocalDate.parse(it) }.getOrNull() } ?: LocalDate.now()
                Repo.toggleTodo(tid, date)
                Repo.store.flush()
                Widgets.updateAll(ctx)
                val n = intent.getIntExtra("notif", 0)
                if (n != 0) Notifier.cancel(ctx, n)
            }
            ACTION_SNOOZE -> {
                Alarms.snooze(ctx, intent.getStringExtra("title") ?: "", intent.getStringExtra("body") ?: "", intent.getStringExtra("ref") ?: "",
                    intent.getStringExtra("date") ?: LocalDate.now().toString())
                val n = intent.getIntExtra("notif", 0)
                if (n != 0) Notifier.cancel(ctx, n)
            }
        }
    }

    companion object {
        const val ACTION_PREV = "kr.featherx.calendar.W_PREV"
        const val ACTION_NEXT = "kr.featherx.calendar.W_NEXT"
        const val ACTION_TODAY = "kr.featherx.calendar.W_TODAY"
        const val ACTION_PRIVACY = "kr.featherx.calendar.W_PRIVACY"
        const val ACTION_TOGGLE_TODO = "kr.featherx.calendar.TOGGLE_TODO"
        const val ACTION_SNOOZE = "kr.featherx.calendar.SNOOZE_NOTIF"
    }
}
