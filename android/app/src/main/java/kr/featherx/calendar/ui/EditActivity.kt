@file:OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)

package kr.featherx.calendar.ui

import android.app.AlertDialog
import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kr.featherx.calendar.core.*
import kr.featherx.calendar.data.PhoneCalendar
import kr.featherx.calendar.data.Repo
import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.LocalTime

/** 일정·할 일 만들기·고치기 (내 일정 · 폰 캘린더 일정 · 할 일) */
class EditActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Repo.init(applicationContext)
        enableEdgeToEdge()
        val type = intent.getStringExtra(EXTRA_TYPE) ?: "event"
        val ref = intent.getStringExtra(EXTRA_REF)
        val date = intent.getStringExtra(EXTRA_DATE)?.let { runCatching { LocalDate.parse(it) }.getOrNull() } ?: LocalDate.now()
        val title = intent.getStringExtra(EXTRA_TITLE)
        val deadline = intent.getBooleanExtra(EXTRA_DEADLINE, false)
        val time = intent.getStringExtra(EXTRA_TIME)?.let { runCatching { LocalTime.parse(it) }.getOrNull() }
        setContent {
            FeatherTheme {
                Surface(color = F.c.back, modifier = Modifier.fillMaxSize()) {
                    Box(Modifier.fillMaxSize().systemBarsPadding().imePadding()) {
                        when (type) {
                            "todo" -> TodoEditor(ref, date, title, deadline) { finish() }
                            else -> EventEditor(type == "phone", ref, date, time, title, deadline) { finish() }
                        }
                    }
                }
            }
        }
    }

    companion object {
        const val EXTRA_TYPE = "type"
        const val EXTRA_REF = "ref"
        const val EXTRA_DATE = "date"
        const val EXTRA_TITLE = "title"
        const val EXTRA_DEADLINE = "deadline"
        const val EXTRA_TIME = "time"

        fun newEvent(ctx: Context, date: LocalDate, time: LocalTime? = null, title: String? = null, deadline: Boolean = false) =
            ctx.startActivity(Intent(ctx, EditActivity::class.java).putExtra(EXTRA_TYPE, "event").putExtra(EXTRA_DATE, date.toString())
                .putExtra(EXTRA_TIME, time?.toString()).putExtra(EXTRA_TITLE, title).putExtra(EXTRA_DEADLINE, deadline))

        fun newTodo(ctx: Context, date: LocalDate?, title: String? = null, deadline: Boolean = false) =
            ctx.startActivity(Intent(ctx, EditActivity::class.java).putExtra(EXTRA_TYPE, "todo").putExtra(EXTRA_DATE, date?.toString())
                .putExtra(EXTRA_TITLE, title).putExtra(EXTRA_DEADLINE, deadline))

        /** 일정 열기 — 내 일정은 이 앱에서, 폰 캘린더의 반복 일정은 폰 달력 앱에서 */
        fun openEntry(ctx: Context, e: EventEntry) {
            if (e.source == EntrySource.Phone) {
                val ext = e.ext ?: return
                ctx.startActivity(Intent(ctx, EditActivity::class.java).putExtra(EXTRA_TYPE, "phone").putExtra(EXTRA_REF, ext.key)
                    .putExtra(EXTRA_DATE, ext.startDate.toString()))
            } else ctx.startActivity(Intent(ctx, EditActivity::class.java).putExtra(EXTRA_TYPE, "event").putExtra(EXTRA_REF, e.ref)
                .putExtra(EXTRA_DATE, e.occurrenceDate.toString()))
        }

        fun openTodo(ctx: Context, id: String) =
            ctx.startActivity(Intent(ctx, EditActivity::class.java).putExtra(EXTRA_TYPE, "todo").putExtra(EXTRA_REF, id))
    }
}

private val REMINDERS = listOf(-1 to "알림 없음", 0 to "정각에", 5 to "5분 전", 10 to "10분 전", 15 to "15분 전", 30 to "30분 전", 60 to "1시간 전",
    120 to "2시간 전", 1440 to "하루 전", 2880 to "이틀 전", 10080 to "일주일 전")

private fun reminderLabel(m: Int) = if (m < 0) "알림 없음" else if (m == 0) "정각에" else if (m % 1440 == 0) "${m / 1440}일 전" else if (m % 60 == 0) "${m / 60}시간 전" else "${m}분 전"

@Composable
private fun EditorFrame(title: String, onClose: () -> Unit, actions: @Composable RowScope.() -> Unit, content: @Composable ColumnScope.() -> Unit) {
    Column(Modifier.fillMaxSize()) {
        Row(Modifier.fillMaxWidth().padding(start = 6.dp, end = 12.dp, top = 6.dp, bottom = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            TextButton(onClick = onClose) { Text("닫기", color = F.c.sub) }
            Text(title, style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
            actions()
        }
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 6.dp), content = content)
    }
}

@Composable
private fun DateTimeRow(label: String, date: LocalDate, time: LocalTime?, onDate: (LocalDate) -> Unit, onTime: ((LocalTime) -> Unit)?) {
    val ctx = LocalContext.current
    FieldRow(label) {
        Pill(dateLabel(date), false, { pickDate(ctx, date, onDate) })
        if (time != null && onTime != null) {
            Spacer(Modifier.width(8.dp))
            Pill(timeLabel(time), false, { pickTime(ctx, time, onTime) })
        }
    }
}

@Composable
fun EventEditor(isPhone: Boolean, ref: String?, date: LocalDate, time: LocalTime?, initialTitle: String?, initialDeadline: Boolean, close: () -> Unit) {
    val ctx = LocalContext.current
    val s = Repo.settings
    // 고칠 대상
    val local: EventItem? = if (!isPhone && ref != null) Repo.store.get(ref) else null
    val ext: ExtEvent? = remember { if (isPhone && ref != null) Repo.phone.eventsBetween(date.minusDays(1), date.plusDays(1)).firstOrNull { it.key == ref } else null }
    val ann = remember { ext?.let { Repo.annotationFor(it.key) } }
    val occurrence: LocalDate? = if (local?.recurrence?.isNone == false) date else null
    val isNew = local == null && ext == null
    if (isPhone && ext == null) { LaunchedEffect(Unit) { Toast.makeText(ctx, "폰 캘린더에서 일정을 찾지 못했어요", Toast.LENGTH_SHORT).show(); close() }; return }

    var title by remember { mutableStateOf(local?.title ?: ext?.title ?: initialTitle ?: "") }
    var allDay by remember { mutableStateOf(local?.allDay ?: ext?.allDay ?: (time == null)) }
    val startInit = when {
        local != null -> (occurrence ?: local.start.toLocalDate()).atTime(local.start.toLocalTime())
        ext != null -> ext.start
        else -> date.atTime(time ?: LocalTime.of(9, 0))
    }
    val durInit = local?.duration ?: ext?.let { java.time.Duration.between(it.start, it.end) } ?: if (time == null) java.time.Duration.ofDays(1) else java.time.Duration.ofHours(1)
    var start by remember { mutableStateOf(startInit) }
    var end by remember { mutableStateOf(startInit.plus(durInit).let { if (allDay && it.toLocalTime() == LocalTime.MIDNIGHT && it.isAfter(startInit)) it.minusDays(1) else it }) }
    var repeatKey by remember { mutableStateOf(RecurrencePresets.keyOf(local?.recurrence)) }
    var until by remember { mutableStateOf(local?.recurrence?.until) }
    val initialRem = local?.reminders ?: ext?.reminders ?: emptyList()
    val remInit = if (isNew) s.defaultEventReminder else initialRem.minOrNull() ?: -1
    var reminder by remember { mutableStateOf(remInit) }
    var location by remember { mutableStateOf(local?.location ?: ext?.location ?: "") }
    var deadline by remember { mutableStateOf(local?.isDeadline ?: ann?.isDeadline ?: initialDeadline) }
    var highlight by remember { mutableStateOf(local?.highlight ?: ann?.highlight) }
    var note by remember { mutableStateOf(local?.note ?: ann?.note ?: "") }
    val writable = remember { Repo.phone.writableCalendars() }
    var target by remember {
        mutableStateOf(
            when {
                local != null -> "cat:" + (local.categoryId ?: CategoryItem.PERSONAL)
                ext != null -> "cal:" + ext.calendarId
                else -> s.lastEventTarget?.takeIf { t -> t.startsWith("cat:") || writable.any { "cal:${it.id}" == t } } ?: "cat:" + s.defaultCategoryId
            },
        )
    }
    val readOnlyPhone = ext != null && (!ext.editable || ext.recurring)

    fun rec(): Recurrence? = RecurrencePresets.build(repeatKey, start.toLocalDate(), local?.recurrence, local?.start?.toLocalDate(), until)
    fun times(): Pair<LocalDateTime, LocalDateTime> =
        if (allDay) start.toLocalDate().atStartOfDay() to end.toLocalDate().plusDays(1).atStartOfDay()
        else start to (if (end.isAfter(start)) end else start.plusHours(1))
    fun reminders(): List<Int> = if (reminder == remInit && !isNew) initialRem else if (reminder < 0) emptyList() else listOf(reminder)

    val overlaps = remember(start, end, allDay) {
        if (allDay) emptyList() else runCatching { times().let { Repo.view.findOverlaps(it.first, it.second, local?.id ?: ext?.key) } }.getOrDefault(emptyList())
    }

    fun saveAnnotation(key: String, t: String, d: LocalDate) {
        val id = AnnotationItem.idFor(key)
        val want = highlight != null || note.isNotBlank() || deadline
        val existing = Repo.store.get<AnnotationItem>(id)
        if (!want) { if (existing != null) Repo.store.delete(id); return }
        val a = existing?.copyAs<AnnotationItem>() ?: AnnotationItem().also { it.id = id; it.googleKey = key }
        a.highlight = highlight; a.note = note.ifBlank { null }; a.isDeadline = deadline; a.cachedTitle = t; a.cachedDate = d
        Repo.store.save(a)
    }

    fun fill(e: EventItem, t: String, st: LocalDateTime, en: LocalDateTime, r: Recurrence?, cat: String) {
        e.title = t; e.start = st; e.end = en; e.allDay = allDay; e.recurrence = r; e.location = location.ifBlank { null }
        e.note = note.ifBlank { null }; e.reminders = reminders(); e.isDeadline = deadline; e.highlight = highlight; e.categoryId = cat
    }

    fun save() {
        val t = title.trim().ifEmpty { "새 일정" }
        val (st, en) = times()
        if (ext != null) {
            saveAnnotation(ext.key, t, st.toLocalDate())
            if (!readOnlyPhone) Repo.phone.update(ext.eventId, PhoneCalendar.Draft(ext.calendarId, t, st, en, allDay, location.ifBlank { null }, ext.description, null, reminders()))
            Repo.refreshAll(); close(); return
        }
        if (target.startsWith("cal:")) {
            val calId = target.substring(4).toLong()
            val r = rec()
            if (r?.kind == RepeatKind.LunarYearly) { Toast.makeText(ctx, "음력 반복은 '내 일정'에만 넣을 수 있어요", Toast.LENGTH_LONG).show(); return }
            val id = Repo.phone.insert(PhoneCalendar.Draft(calId, t, st, en, allDay, location.ifBlank { null }, null, r, reminders()))
            if (id == null) { Toast.makeText(ctx, "폰 캘린더에 쓰지 못했어요 (권한 확인)", Toast.LENGTH_LONG).show(); return }
            s.lastEventTarget = target; Repo.saveSettingsSoon()
            if (highlight != null || note.isNotBlank() || deadline) {
                // 새로 만든 폰 일정에 형광펜·메모 붙이기 (키를 찾아서)
                Repo.phone.eventsBetween(st.toLocalDate(), st.toLocalDate()).firstOrNull { it.eventId == id }?.let { saveAnnotation(it.key, t, st.toLocalDate()) }
            }
            Repo.refreshAll(); close(); return
        }
        val cat = target.removePrefix("cat:")
        s.lastEventTarget = target; Repo.saveSettingsSoon()
        if (local != null && occurrence != null) {
            AlertDialog.Builder(ctx).setTitle("반복 일정이에요").setMessage("어디까지 바꿀까요?")
                .setPositiveButton("이 날만") { _, _ ->
                    val series = local.copyAs<EventItem>()
                    series.recurrence = series.recurrence!!.copy().also { it.exceptions = (it.exceptions ?: emptyList()) + occurrence }
                    Repo.store.save(series)
                    Repo.store.save(EventItem().also { fill(it, t, st, en, null, cat) })
                    close()
                }
                .setNegativeButton("반복 전체") { _, _ ->
                    val shift = occurrence.daysUntil(st.toLocalDate())
                    val ns = local.start.toLocalDate().plusDays(shift).atTime(st.toLocalTime())
                    val r = RecurrencePresets.build(repeatKey, ns.toLocalDate(), local.recurrence, local.start.toLocalDate(), until)
                    Repo.store.save(local.copyAs<EventItem>().also { fill(it, t, ns, ns.plus(java.time.Duration.between(st, en)), r, cat) })
                    close()
                }
                .setNeutralButton("취소", null).show()
            return
        }
        val e = local?.copyAs<EventItem>() ?: EventItem()
        fill(e, t, st, en, rec(), cat)
        Repo.store.save(e)
        close()
    }

    fun delete() {
        if (ext != null) {
            if (readOnlyPhone) { ctx.startActivity(Repo.phone.openIntent(ext)); return }
            AlertDialog.Builder(ctx).setMessage("폰 캘린더(구글)에서 '${ext.title}' 일정을 지울까요?")
                .setPositiveButton("지우기") { _, _ ->
                    Repo.phone.delete(ext.eventId)
                    Repo.store.get<AnnotationItem>(AnnotationItem.idFor(ext.key))?.let { Repo.store.delete(it.id) }
                    Repo.refreshAll(); close()
                }.setNegativeButton("취소", null).show()
            return
        }
        val l = local ?: return
        if (occurrence != null) {
            AlertDialog.Builder(ctx).setTitle("반복 일정이에요").setMessage("어디까지 지울까요?")
                .setPositiveButton("이 날만") { _, _ ->
                    val series = l.copyAs<EventItem>()
                    series.recurrence = series.recurrence!!.copy().also { it.exceptions = (it.exceptions ?: emptyList()) + occurrence }
                    Repo.store.save(series); close()
                }
                .setNegativeButton("반복 전체") { _, _ -> Repo.store.delete(l.id); undoToast(ctx, l.id, l.title); close() }
                .setNeutralButton("취소", null).show()
            return
        }
        Repo.store.delete(l.id); undoToast(ctx, l.id, l.title); close()
    }

    EditorFrame(if (isNew) "새 일정" else "일정", close, {
        if (!isNew) TextButton(onClick = { delete() }) { Text(if (readOnlyPhone) "폰 달력에서" else "지우기", color = F.c.holiday) }
        Button(onClick = { save() }, shape = RoundedCornerShape(12.dp)) { Text("저장") }
    }) {
        val focus = remember { FocusRequester() }
        OutlinedTextField(title, { title = it }, placeholder = { Text("제목") }, singleLine = true, enabled = !readOnlyPhone,
            textStyle = MaterialTheme.typography.bodyLarge.copy(fontSize = 18.sp), modifier = Modifier.fillMaxWidth().focusRequester(focus), shape = RoundedCornerShape(12.dp))
        if (isNew) LaunchedEffect(Unit) { focus.requestFocus() }
        if (readOnlyPhone) Hint(if (ext?.recurring == true) "폰 캘린더의 반복 일정이라 시간·제목은 폰 달력 앱에서 고쳐요. 형광펜·메모·마감 표시는 여기서 돼요." else "읽기만 할 수 있는 달력이에요. 형광펜·메모·마감 표시만 바꿀 수 있어요.", Modifier.padding(top = 6.dp))
        Spacer(Modifier.height(10.dp))

        // 저장할 곳
        if (ext == null) {
            Text("저장할 곳", color = F.c.sub, fontSize = 13.sp)
            Spacer(Modifier.height(4.dp))
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                for (c in Repo.categories()) Pill("내 일정 · ${c.name}", target == "cat:${c.id}", { target = "cat:${c.id}" })
                if (local == null) for (c in writable) Pill("📅 ${c.name}", target == "cal:${c.id}", { target = "cal:${c.id}" })
            }
            if (isNew) Hint(if (target.startsWith("cal:")) "폰 캘린더(구글)에 저장돼요 — PC 깃털 캘린더의 구글 연결에도 보여요" else "'내 일정'은 깃털 동기화로 PC와 맞춰져요", Modifier.padding(top = 4.dp))
            Spacer(Modifier.height(8.dp))
        } else Hint("📅 ${ext.calendarName ?: "폰 캘린더"}", Modifier.padding(bottom = 6.dp))

        if (!readOnlyPhone) {
            SwitchRow("종일", allDay) { allDay = it; if (it && end.toLocalDate().isBefore(start.toLocalDate())) end = start }
            DateTimeRow("시작", start.toLocalDate(), if (allDay) null else start.toLocalTime(), { d ->
                val dd = start.toLocalDate().daysUntil(d); start = start.plusDays(dd); end = end.plusDays(dd)
            }, { t -> val dur = java.time.Duration.between(start, end); start = start.toLocalDate().atTime(t); end = start.plus(if (dur.isNegative) java.time.Duration.ofHours(1) else dur) })
            DateTimeRow("끝", end.toLocalDate(), if (allDay) null else end.toLocalTime(), { d -> end = d.atTime(end.toLocalTime()); if (end.isBefore(start)) end = start }, { t -> end = end.toLocalDate().atTime(t) })
            if (overlaps.isNotEmpty()) Text("⚠ 시간이 겹쳐요: " + overlaps.take(3).joinToString(", "), color = F.c.warn, fontSize = 13.sp, modifier = Modifier.padding(start = 64.dp, bottom = 4.dp))

            if (ext == null) {
                FieldRow("반복") {
                    Dropdown("", RecurrencePresets.all.filter { target.startsWith("cat:") || it.first != "lunar" }, repeatKey, { repeatKey = it })
                }
                rec()?.let { r ->
                    Text("→ " + r.describe(start.toLocalDate()), color = F.c.accent, fontSize = 13.sp, modifier = Modifier.padding(start = 64.dp))
                    Row(Modifier.padding(start = 56.dp), verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(until != null, { until = if (it) start.toLocalDate().plusMonths(3) else null })
                        Text("끝나는 날", fontSize = 13.sp)
                        until?.let { u -> Spacer(Modifier.width(6.dp)); Pill(dateLabel(u), false, { pickDate(ctx, u) { until = it } }) }
                    }
                    if (occurrence != null) Hint("저장할 때 이 날만 바꿀지, 반복 전체를 바꿀지 물어봐요", Modifier.padding(start = 64.dp))
                }
            }
            FieldRow("알림") {
                val items = REMINDERS.toMutableList()
                if (items.none { it.first == reminder }) items.add(1, reminder to reminderLabel(reminder))
                Dropdown("", items, reminder, { reminder = it })
            }
            if (initialRem.size > 1) Hint("알림 ${initialRem.size}개 (${initialRem.sortedDescending().joinToString(", ") { reminderLabel(it) }}) — 바꾸지 않으면 그대로 둬요", Modifier.padding(start = 64.dp))
            FieldRow("장소") {
                OutlinedTextField(location, { location = it }, placeholder = { Text("장소 (선택)") }, singleLine = true, modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp))
            }
        }
        SwitchRow("마감 일정", deadline, "D-day 표시와 D-7·D-3·D-1·당일 알림") { deadline = it }
        Spacer(Modifier.height(4.dp))
        Text("형광펜", color = F.c.sub, fontSize = 13.sp)
        Spacer(Modifier.height(6.dp))
        HighlightRow(highlight) { highlight = it }
        Spacer(Modifier.height(12.dp))
        Text("메모" + if (ext != null || target.startsWith("cal:")) " (깃털에만 저장, 구글에는 안 올라감)" else "", color = F.c.sub, fontSize = 13.sp)
        Spacer(Modifier.height(6.dp))
        MarkupField(note, 110.dp) { note = it }
        if (local != null) {
            Spacer(Modifier.height(10.dp))
            TextButton(onClick = { MainActivity.open(ctx, "history:${local.id}") }) { Text("변경 이력 (이전 내용으로 되돌리기)", color = F.c.sub) }
        }
        if (ext != null) TextButton(onClick = { ctx.startActivity(Repo.phone.openIntent(ext)) }) { Text("폰 달력 앱에서 열기", color = F.c.sub) }
        Spacer(Modifier.height(40.dp))
    }
}

fun undoToast(ctx: Context, id: String, title: String) {
    Toast.makeText(ctx, "'$title' — 휴지통으로 옮겼어요 (설정 › 변경 이력에서 되살리기)", Toast.LENGTH_LONG).show()
}

@Composable
fun TodoEditor(ref: String?, date: LocalDate, initialTitle: String?, initialDeadline: Boolean, close: () -> Unit) {
    val ctx = LocalContext.current
    val item: TodoItem? = ref?.let { Repo.store.get(it) }
    val isNew = item == null
    var title by remember { mutableStateOf(item?.title ?: initialTitle ?: "") }
    var hasDate by remember { mutableStateOf(item?.date != null || (isNew && ctx is EditActivity && (ctx.intent.getStringExtra(EditActivity.EXTRA_DATE) != null))) }
    var d by remember { mutableStateOf(item?.date ?: date) }
    var hasTime by remember { mutableStateOf(item?.time != null) }
    var t by remember { mutableStateOf(item?.time ?: LocalTime.of(9, 0)) }
    var repeatKey by remember { mutableStateOf(RecurrencePresets.keyOf(item?.recurrence)) }
    var carry by remember { mutableStateOf(item?.carryOver ?: true) }
    var deadline by remember { mutableStateOf(item?.isDeadline ?: initialDeadline) }
    var cat by remember { mutableStateOf(item?.let { it.categoryId ?: "" } ?: Repo.settings.defaultCategoryId) }
    var note by remember { mutableStateOf(item?.note ?: "") }

    fun rec() = RecurrencePresets.build(repeatKey, d, item?.recurrence, item?.date, item?.recurrence?.until)

    fun save() {
        val x = item?.copyAs<TodoItem>() ?: TodoItem().also { it.order = System.currentTimeMillis() / 1000.0 }
        x.title = title.trim().ifEmpty { "할 일" }
        val r = rec()
        x.date = if (hasDate || r != null) d else null
        x.time = if (hasTime) t else null
        x.recurrence = r
        x.carryOver = carry; x.isDeadline = deadline
        x.categoryId = cat.ifEmpty { null }
        x.note = note.ifBlank { null }
        Repo.store.save(x)
        close()
    }

    EditorFrame(if (isNew) "새 할 일" else "할 일", close, {
        if (!isNew) TextButton(onClick = { Repo.store.delete(item!!.id); undoToast(ctx, item.id, item.title); close() }) { Text("지우기", color = F.c.holiday) }
        Button(onClick = { save() }, shape = RoundedCornerShape(12.dp)) { Text("저장") }
    }) {
        val focus = remember { FocusRequester() }
        OutlinedTextField(title, { title = it }, placeholder = { Text("할 일") }, singleLine = true,
            textStyle = MaterialTheme.typography.bodyLarge.copy(fontSize = 18.sp), modifier = Modifier.fillMaxWidth().focusRequester(focus), shape = RoundedCornerShape(12.dp))
        if (isNew) LaunchedEffect(Unit) { focus.requestFocus() }
        Spacer(Modifier.height(8.dp))
        SwitchRow("날짜 정하기", hasDate, "안 정하면 '오늘 할 일'에 계속 보여요") { hasDate = it }
        if (hasDate || repeatKey != "none") FieldRow("날짜") { Pill(dateLabel(d), false, { pickDate(ctx, d) { d = it } }) }
        SwitchRow("이 시각에 알림", hasTime) { hasTime = it }
        if (hasTime) FieldRow("시각") { Pill(timeLabel(t), false, { pickTime(ctx, t) { t = it } }) }
        FieldRow("반복") { Dropdown("", RecurrencePresets.all, repeatKey, { repeatKey = it }) }
        rec()?.let { Text("→ " + it.describe(d) + " · 날마다 따로 완료", color = F.c.accent, fontSize = 13.sp, modifier = Modifier.padding(start = 64.dp)) }
        SwitchRow("못 끝내면 다음 날로 넘기기", carry, "오늘 칸에 '↪ N일째'로 보여요") { carry = it }
        SwitchRow("마감", deadline, "D-day 표시와 단계 알림") { deadline = it }
        Spacer(Modifier.height(6.dp))
        Text("분류", color = F.c.sub, fontSize = 13.sp)
        Spacer(Modifier.height(4.dp))
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            for (c in Repo.categories()) Pill(c.name, cat == c.id, { cat = c.id })
            Pill("분류 없음", cat.isEmpty(), { cat = "" })
        }
        Spacer(Modifier.height(12.dp))
        Text("메모", color = F.c.sub, fontSize = 13.sp)
        Spacer(Modifier.height(6.dp))
        MarkupField(note, 100.dp) { note = it }
        item?.filePath?.let { Hint("📎 PC 파일: $it", Modifier.padding(top = 8.dp)) }
        if (item != null) TextButton(onClick = { MainActivity.open(ctx, "history:${item.id}") }) { Text("변경 이력 (이전 내용으로 되돌리기)", color = F.c.sub) }
        Spacer(Modifier.height(40.dp))
    }
}
