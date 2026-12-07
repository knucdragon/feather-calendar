@file:OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)

package kr.featherx.calendar.ui

import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import kr.featherx.calendar.core.*
import kr.featherx.calendar.data.Repo
import java.time.LocalDate

/** 하루 보기 — 위젯에서 날짜를 누르면 바탕화면 위에 바로 뜸 (형광펜·일정·할 일·메모를 한 곳에서) */
class DayActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Repo.init(applicationContext)
        enableEdgeToEdge()
        val date = intent.getStringExtra(EXTRA_DATE)?.let { runCatching { LocalDate.parse(it) }.getOrNull() } ?: LocalDate.now()
        setContent { FeatherTheme { Sheet(onDismiss = { finish() }) { DayPanel(date, sheet = true) } } }
    }

    override fun onPause() {
        super.onPause()
        Repo.store.flush()
    }

    companion object {
        const val EXTRA_DATE = "date"
        fun open(ctx: android.content.Context, d: LocalDate) =
            ctx.startActivity(Intent(ctx, DayActivity::class.java).putExtra(EXTRA_DATE, d.toString()))
    }
}

/** 자료가 바뀌면 다시 그리게 하는 작은 신호 */
@Composable
fun rememberDataVersion(): Int {
    var v by remember { mutableIntStateOf(0) }
    DisposableEffect(Unit) {
        val l: () -> Unit = { v++ }
        Repo.listen(l)
        onDispose { Repo.unlisten(l) }
    }
    return v
}

@Composable
fun DayPanel(initial: LocalDate, sheet: Boolean) {
    val ctx = LocalContext.current
    var date by remember { mutableStateOf(initial) }
    val version = rememberDataVersion()
    val today = LocalDate.now()
    val day = remember(date, version) { Repo.view.build(date, date, today)[date] }
    val maxH = (LocalConfiguration.current.screenHeightDp * 0.86f).dp

    Column(Modifier.heightIn(max = if (sheet) maxH else 4000.dp).verticalScroll(rememberScrollState())) {
        // 머리줄
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("${date.monthValue}월 ${date.dayOfMonth}일 ${Dates.ko(date.dayOfWeek)}요일", style = MaterialTheme.typography.headlineSmall,
                    color = if (day?.isHoliday == true || date.dayOfWeek == java.time.DayOfWeek.SUNDAY) F.c.holiday else F.c.ink)
                val info = ArrayList<String>()
                info.add(if (date == today) "오늘" else if (date.isAfter(today)) "${today.daysUntil(date)}일 뒤" else "${date.daysUntil(today)}일 전")
                if (Lunar.inRange(date)) Lunar.toLunar(date).let { info.add("음력 ${if (it.leap) "윤" else ""}${it.month}월 ${it.day}일") }
                day?.holidayName?.let { info.add(it) }
                info.add(if (day?.isWorkday == true) "근무일" else "쉬는 날")
                WorkCalendar.monthWeek(date).let { info.add("${it.first}월 ${it.second}주차") }
                Hint(info.joinToString(" · "))
            }
            TextButton(onClick = { date = date.minusDays(1) }) { Text("‹", fontSize = 22.sp, color = F.c.sub) }
            TextButton(onClick = { date = date.plusDays(1) }) { Text("›", fontSize = 22.sp, color = F.c.sub) }
        }
        Spacer(Modifier.height(10.dp))
        HighlightRow(day?.highlight, 28.dp) { Repo.setHighlight(date, it) }
        Spacer(Modifier.height(14.dp))

        // 일정
        SectionTitle("일정") {
            TextButton(onClick = { EditActivity.newEvent(ctx, date) }) { Text("＋ 일정") }
        }
        val events = day?.events ?: emptyList()
        if (events.isEmpty()) Hint("일정이 없어요", Modifier.padding(bottom = 6.dp))
        for (e in events) EventRow(e) { EditActivity.openEntry(ctx, e) }
        Spacer(Modifier.height(10.dp))

        // 할 일
        SectionTitle("할 일") {
            TextButton(onClick = { EditActivity.newTodo(ctx, date) }) { Text("＋ 자세히") }
        }
        val todos = day?.todos ?: emptyList()
        if (todos.isEmpty()) Hint("할 일이 없어요", Modifier.padding(bottom = 4.dp))
        for (t in todos) TodoRow(t, onToggle = { Repo.toggleTodo(t.item.id, t.shownOn) }) { EditActivity.openTodo(ctx, t.item.id) }
        QuickLine(date)
        Spacer(Modifier.height(14.dp))

        // 메모 (쓰는 대로 저장)
        SectionTitle("메모")
        // 쓰던 메모는 0.6초 쉬면 저장, 날짜를 넘기거나 닫을 때도 바로 저장 (잃지 않게)
        val pending = remember { arrayOfNulls<Pair<LocalDate, String>>(1) }
        fun flushMemo() { pending[0]?.let { Repo.setDayMemo(it.first, it.second) }; pending[0] = null }
        DisposableEffect(date) { onDispose { flushMemo() } }
        var tick by remember { mutableIntStateOf(0) }
        LaunchedEffect(tick) { if (tick > 0) { delay(600); flushMemo() } }
        key(date) {
            MarkupField(day?.memo?.text ?: "", 120.dp, "글자를 고르고 색을 누르면 형광펜 · ☑ 체크 상자 줄") { pending[0] = date to it; tick++ }
        }
        Spacer(Modifier.height(12.dp))
    }
}

@Composable
fun EventRow(e: EventEntry, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).clickable(onClick = onClick).padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.width(4.dp).height(34.dp).clip(RoundedCornerShape(2.dp)).background(hexColor(e.color)))
        Spacer(Modifier.width(10.dp))
        Column(Modifier.weight(1f)) {
            val title = buildString {
                if (e.overlaps) append("⚠ ")
                if (e.isDeadline) append("⏰ ")
                append(e.title)
            }
            Text(title, fontSize = 15.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = if (e.highlight != null) Modifier.clip(RoundedCornerShape(4.dp)).background(hexColor(Palette.highlighterHex(e.highlight))).padding(horizontal = 4.dp) else Modifier,
                color = if (e.highlight != null) LightF.ink else F.c.ink)
            val sub = buildString {
                append(if (e.allDay) "종일" else "${timeLabel(e.start.toLocalTime())}~${timeLabel(e.end.toLocalTime())}")
                e.location?.let { append(" · $it") }
                e.calendarName?.let { append(" · $it") }
                if (e.recurring) append(" · 🔁")
                if (e.hasNote) append(" · ✎")
            }
            Text(sub, fontSize = 12.sp, color = if (e.overlaps) F.c.warn else F.c.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

@Composable
fun TodoRow(t: TodoEntry, onToggle: () -> Unit, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).clickable(onClick = onClick).padding(vertical = 2.dp), verticalAlignment = Alignment.CenterVertically) {
        Checkbox(checked = t.done, onCheckedChange = { onToggle() })
        Column(Modifier.weight(1f)) {
            Text((if (t.item.isDeadline) "⏰ " else "") + t.item.title, fontSize = 15.sp, maxLines = 2, overflow = TextOverflow.Ellipsis,
                color = if (t.done) F.c.sub else F.c.ink, textDecoration = if (t.done) TextDecoration.LineThrough else null)
            val sub = ArrayList<String>()
            if (t.carriedDays > 0) sub.add("↪ ${t.carriedDays}일째 넘어온 할 일")
            if (t.carriedDays < 0) sub.add("오늘로 넘어감")
            t.item.time?.let { sub.add(timeLabel(it)) }
            if (t.item.isRecurring) sub.add("🔁 " + t.item.recurrence!!.describe(t.item.date!!))
            if (sub.isNotEmpty()) Text(sub.joinToString(" · "), fontSize = 12.sp, color = if (t.carriedDays > 0) F.c.warn else F.c.sub)
        }
    }
}

/** 한 줄로 바로 넣기 ("3시 회의", "보고서 마감") — 이 날짜 기준 */
@Composable
fun QuickLine(date: LocalDate) {
    var text by remember { mutableStateOf("") }
    val parsed = remember(text, date) { if (text.isBlank()) null else QuickParser.parse(text, date) }
    fun commit() {
        val r = QuickParser.parse(text.trim(), date)
        if (text.isBlank()) return
        if (!r.dateGiven && r.recurrence == null) r.date = date
        // 이 날에서 쓴 할 일은 이 날짜로
        if (r.kind == QuickKind.Todo && !r.dateGiven) { r.dateGiven = true; r.date = date }
        Repo.commitQuick(r, "cat:" + Repo.settings.defaultCategoryId)
        text = ""
    }
    OutlinedTextField(
        text, { text = it }, placeholder = { Text("한 줄로 넣기: 할 일 · 3시 회의 · 매주 월 9시 주간회의", fontSize = 13.sp) },
        singleLine = true, shape = RoundedCornerShape(12.dp), modifier = Modifier.fillMaxWidth().padding(top = 4.dp),
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done), keyboardActions = KeyboardActions(onDone = { commit() }),
        trailingIcon = { if (text.isNotBlank()) TextButton(onClick = { commit() }) { Text("넣기") } },
    )
    parsed?.let { Text("→ '${it.title}' ${it.describe()}", color = F.c.accent, fontSize = 12.sp, modifier = Modifier.padding(start = 4.dp, top = 2.dp)) }
}
