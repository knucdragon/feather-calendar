package kr.featherx.calendar.data

import android.content.Context
import android.os.Handler
import android.os.Looper
import kr.featherx.calendar.core.*
import kr.featherx.calendar.widget.Widgets
import kr.featherx.calendar.work.Alarms
import kr.featherx.calendar.work.FeatherJobs
import java.io.File
import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.util.concurrent.Executors

/** 앱 전체가 함께 쓰는 자료 (저장소·설정·폰 캘린더·동기화) */
object Repo {
    lateinit var app: Context; private set
    lateinit var store: DataStore; private set
    lateinit var settings: AppSettings; private set
    lateinit var phone: PhoneCalendar; private set
    lateinit var view: CalendarView; private set
    private lateinit var dataDir: File
    private val main = Handler(Looper.getMainLooper())
    val io = Executors.newSingleThreadExecutor { r -> Thread(r, "feather-io").apply { isDaemon = true } }
    private val uiListeners = java.util.concurrent.CopyOnWriteArrayList<() -> Unit>()
    @Volatile private var inited = false

    @Synchronized
    fun init(ctx: Context) {
        if (inited) return
        app = ctx.applicationContext
        dataDir = File(app.filesDir, "feather")
        settings = AppSettings.load(dataDir)
        if (!settings.firstRunDone) { settings.firstRunDone = true; settings.save(dataDir) }
        store = DataStore(dataDir, settings.deviceId)
        store.load()
        store.ensureDefaults()
        phone = PhoneCalendar(app) { settings }
        view = CalendarView(store, phone, settings)
        store.onChanged { _, src -> onDataChanged(src != ChangeSource.Remote) }
        inited = true
    }

    /** 화면(앱)이 자료 바뀜을 듣기 */
    fun listen(l: () -> Unit) { uiListeners.add(l) }
    fun unlisten(l: () -> Unit) { uiListeners.remove(l) }

    private val refresh = Runnable {
        uiListeners.forEach { runCatching { it() } }
        // 위젯 그리기·알림 계산은 폰 캘린더를 읽으므로 화면 스레드 밖에서
        io.execute { runCatching { Widgets.updateAll(app) } }
        Alarms.schedule(app)
    }

    /** 자료가 바뀌면: 위젯·알림을 몰아서 한 번 새로 고침, 이 기기에서 고친 것이면 곧 동기화 */
    fun onDataChanged(local: Boolean) {
        main.removeCallbacks(refresh)
        main.postDelayed(refresh, 250)
        if (local && settings.syncEnabled) FeatherJobs.syncSoon(app, 4000)
    }

    /** 폰 캘린더·설정이 바뀜 */
    fun refreshAll() {
        phone.invalidate()
        main.removeCallbacks(refresh)
        main.post(refresh)
    }

    private val saveSettingsTask = Runnable { runCatching { settings.save(dataDir) } }
    fun saveSettings() { main.removeCallbacks(saveSettingsTask); runCatching { settings.save(dataDir) } }
    fun saveSettingsSoon() { main.removeCallbacks(saveSettingsTask); main.postDelayed(saveSettingsTask, 500) }

    fun today(): LocalDate = LocalDate.now()

    // ───────────── 자주 쓰는 고치기 ─────────────

    fun toggleTodo(id: String, on: LocalDate) {
        val cur = store.get<TodoItem>(id) ?: return
        val c = cur.copyAs<TodoItem>()
        if (c.isRecurring) {
            val dd = c.doneDates.toMutableList()
            if (on in dd) dd.remove(on) else dd.add(on)
            val cutoff = today().minusYears(1)
            c.doneDates = dd.filter { !it.isBefore(cutoff) }
        } else {
            c.done = !c.done
            c.doneUtc = if (c.done) Instant.now() else null
        }
        store.save(c)
    }

    fun setHighlight(d: LocalDate, color: String?) {
        val id = HighlightItem.idFor(d)
        val cur = store.getAny(id) as? HighlightItem
        if (color == null) { if (cur != null && !cur.deleted) store.delete(id); return }
        val h = cur?.copyAs<HighlightItem>() ?: HighlightItem().also { it.id = id; it.date = d }
        h.color = color; h.deleted = false; h.deletedUtc = null
        store.save(h)
    }

    fun setDayMemo(d: LocalDate, markup: String) {
        val id = DayMemoItem.idFor(d)
        val cur = store.getAny(id) as? DayMemoItem
        if (Markup.toPlain(markup).isBlank()) { if (cur != null && !cur.deleted) store.delete(id); return }
        if (cur != null && !cur.deleted && cur.text == markup) return
        val m = cur?.copyAs<DayMemoItem>() ?: DayMemoItem().also { it.id = id; it.date = d; it.categoryId = settings.defaultCategoryId }
        m.text = markup; m.deleted = false; m.deletedUtc = null
        store.save(m)
    }

    fun categoryIdByName(name: String?): String? {
        if (name.isNullOrBlank()) return null
        return store.live<CategoryItem>().firstOrNull { it.name.equals(name.trim(), true) }?.id
    }

    fun categories(): List<CategoryItem> = store.live<CategoryItem>().sortedBy { it.order }

    fun annotationFor(key: String): AnnotationItem? = store.get(AnnotationItem.idFor(key))

    /** 빠른 입력 결과를 저장. 저장한 곳 설명을 돌려줌 */
    fun commitQuick(r: QuickResult, target: String): String {
        val catId = categoryIdByName(r.category)
        val catTarget = if (target.startsWith("cat:")) target.substring(4) else settings.defaultCategoryId
        when (r.kind) {
            QuickKind.Todo -> {
                store.save(TodoItem().apply {
                    title = r.title; date = if (r.dateGiven || r.recurrence != null) r.date else null; time = r.start
                    recurrence = r.recurrence; isDeadline = r.isDeadline; categoryId = catId ?: catTarget
                    order = System.currentTimeMillis() / 1000.0
                })
                return "할 일"
            }
            QuickKind.Memo -> {
                val existing = store.get<DayMemoItem>(DayMemoItem.idFor(r.date))?.text ?: ""
                setDayMemo(r.date, if (existing.isNotEmpty()) existing + "\n" + Markup.fromPlain(r.title) else Markup.fromPlain(r.title))
                return "날짜 메모"
            }
            QuickKind.Event -> {
                val start = r.start?.let { r.date.atTime(it) } ?: r.date.atStartOfDay()
                val end = if (r.start == null) start.plusDays(1) else r.end?.let { r.date.atTime(it) } ?: start.plusHours(1)
                val calId = if (target.startsWith("cal:")) target.substring(4).toLongOrNull() else null
                if (calId != null && r.recurrence?.kind != RepeatKind.LunarYearly && catId == null) {
                    val reminders = if (r.start == null || settings.defaultEventReminder < 0) emptyList() else listOf(settings.defaultEventReminder)
                    val id = phone.insert(PhoneCalendar.Draft(calId, r.title, start, end, r.start == null, null, null, r.recurrence, reminders))
                    if (id != null) {
                        settings.lastEventTarget = target; saveSettingsSoon()
                        refreshAll()
                        return phone.calendars().firstOrNull { it.id == calId }?.name ?: "폰 캘린더"
                    }
                }
                store.save(EventItem().apply {
                    title = r.title; this.start = start; this.end = end; allDay = r.start == null; recurrence = r.recurrence
                    isDeadline = r.isDeadline; categoryId = catId ?: catTarget
                    reminders = if (r.start == null || settings.defaultEventReminder < 0) emptyList() else listOf(settings.defaultEventReminder)
                })
                settings.lastEventTarget = target; saveSettingsSoon()
                return "내 일정 · " + (store.get<CategoryItem>(catId ?: catTarget)?.name ?: "")
            }
        }
    }

    fun dueBetween(from: LocalDateTime, to: LocalDateTime) = view.dueReminders(from, to)
}
