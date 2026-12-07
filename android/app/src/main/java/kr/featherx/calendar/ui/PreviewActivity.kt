package kr.featherx.calendar.ui

import android.app.Activity
import android.appwidget.AppWidgetManager
import android.graphics.Color
import android.os.Bundle
import android.util.TypedValue
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.RemoteViews
import kr.featherx.calendar.core.*
import kr.featherx.calendar.data.Repo
import kr.featherx.calendar.widget.DdayWidget
import kr.featherx.calendar.widget.MonthWidget
import kr.featherx.calendar.widget.TodayWidget
import java.time.LocalDate
import java.time.LocalTime

/**
 * 자동 점검용 (설치 파일에 들어 있지만 밖에서 열 수 없음): 시험 자료를 넣고 위젯 세 가지를 실제 위젯 그리기 방식으로 그려 보임.
 * 홈 화면에 올리지 않고도 위젯 모양·오류를 확인
 */
class PreviewActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Repo.init(applicationContext)
        if (intent.getBooleanExtra("seed", false) && Repo.store.live<EventItem>().isEmpty()) seed()
        intent.getStringExtra("theme")?.let { Repo.settings.widgetTheme = it }
        if (intent.hasExtra("privacy")) Repo.settings.privacyOn = intent.getBooleanExtra("privacy", false)
        val dp = { v: Int -> TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v.toFloat(), resources.displayMetrics).toInt() }
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(12), dp(12), dp(12), dp(12)) }
        col.setBackgroundColor(Color.parseColor("#5B7FA3"))
        fun add(title: String, w: Int, h: Int, build: (Bundle) -> RemoteViews) {
            col.addView(TextView(this).apply { text = title; setTextColor(Color.WHITE); textSize = 12f })
            val box = FrameLayout(this)
            try {
                val opts = Bundle().apply { putInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH, w); putInt(AppWidgetManager.OPTION_APPWIDGET_MAX_HEIGHT, h) }
                box.addView(build(opts).apply(this, box))
            } catch (e: Throwable) {
                box.addView(TextView(this).apply { text = "위젯 그리기 오류: $e"; setTextColor(Color.RED) })
                android.util.Log.e("FeatherPreview", "widget", e)
            }
            col.addView(box, LinearLayout.LayoutParams(dp(w), dp(h)).apply { bottomMargin = dp(10) })
        }
        add("달력 위젯", 340, 400) { MonthWidget.build(this, 9001, it) }
        add("오늘 위젯", 340, 210) { TodayWidget.build(this, 9002, it) }
        add("D-day 위젯", 150, 100) { o -> DdayWidgetPreview.build(this, o) }
        setContentView(ScrollView(this).apply { addView(col) })
    }

    private fun seed() {
        val s = Repo.store
        val today = LocalDate.now()
        fun at(add: Int, h: Int, m: Int = 0) = today.plusDays(add.toLong()).atTime(h, m)
        s.save(EventItem().apply { title = "주간 업무 회의"; start = at(0, 10); end = at(0, 11); categoryId = CategoryItem.WORK
            recurrence = Recurrence().also { it.kind = RepeatKind.Weekly; it.days = listOf(today.dayOfWeek, today.plusDays(2).dayOfWeek) }; reminders = listOf(30, 10) })
        s.save(EventItem().apply { title = "고결 투자 검토"; start = at(0, 10, 30); end = at(0, 12); categoryId = CategoryItem.WORK; location = "3층 회의실" })
        s.save(EventItem().apply { title = "창업도약패키지 신청 마감"; start = today.plusDays(3).atStartOfDay(); end = today.plusDays(4).atStartOfDay(); allDay = true; isDeadline = true; categoryId = CategoryItem.WORK })
        s.save(EventItem().apply { title = "가족 저녁"; start = at(2, 19); end = at(2, 21); categoryId = CategoryItem.FAMILY; highlight = "pink" })
        s.save(EventItem().apply { title = "어머니 생신"; start = today.plusDays(9).atStartOfDay(); end = today.plusDays(10).atStartOfDay(); allDay = true; categoryId = CategoryItem.FAMILY
            recurrence = Recurrence().also { it.kind = RepeatKind.LunarYearly } })
        s.save(TodoItem().apply { title = "사업계획서 초안"; date = today.minusDays(2); categoryId = CategoryItem.WORK })
        s.save(TodoItem().apply { title = "주간보고 작성"; date = today; time = LocalTime.of(17, 0); categoryId = CategoryItem.WORK; recurrence = Recurrence().also { it.kind = RepeatKind.Weekly } })
        s.save(TodoItem().apply { title = "우유 사기"; date = today; categoryId = CategoryItem.PERSONAL; done = true })
        s.save(TodoItem().apply { title = "논문 계획서 수정"; date = today.plusDays(5); categoryId = CategoryItem.PERSONAL; isDeadline = true })
        s.save(DayMemoItem().apply { id = DayMemoItem.idFor(today); date = today; text = "{h:yellow}오후 2시{/h} 도약 사업 회의 자료 {b}꼭{/b} 챙기기\n[ ] 참석자 명단\n[x] 회의실 예약" })
        s.save(HighlightItem().apply { id = HighlightItem.idFor(today.plusDays(3)); date = today.plusDays(3); color = "orange" })
        s.save(HighlightItem().apply { id = HighlightItem.idFor(today.plusDays(6)); date = today.plusDays(6); color = "sky" })
        s.flush()
    }
}

/** D-day 위젯은 AppWidgetManager에 바로 쓰므로 미리 보기용으로 같은 내용을 만들어 줌 */
object DdayWidgetPreview {
    fun build(ctx: android.content.Context, opts: Bundle): RemoteViews {
        val t = kr.featherx.calendar.widget.Widgets.theme(ctx)
        val v = RemoteViews(ctx.packageName, kr.featherx.calendar.R.layout.widget_dday)
        kr.featherx.calendar.widget.Widgets.background(v, t)
        val dl = Repo.view.upcomingDeadlines(LocalDate.now(), 120).firstOrNull { it.daysLeft >= 0 }
        v.setTextViewText(kr.featherx.calendar.R.id.dday, dl?.label ?: "🪶")
        v.setTextViewText(kr.featherx.calendar.R.id.what, dl?.title ?: "다가오는 마감이 없어요")
        v.setTextViewText(kr.featherx.calendar.R.id.`when`, dl?.let { "${it.date.monthValue}월 ${it.date.dayOfMonth}일 (${Dates.ko(it.date.dayOfWeek)})" } ?: "")
        v.setTextColor(kr.featherx.calendar.R.id.what, t.ink)
        v.setTextColor(kr.featherx.calendar.R.id.`when`, t.sub)
        return v
    }
}
