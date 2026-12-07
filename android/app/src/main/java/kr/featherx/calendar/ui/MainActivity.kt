@file:OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)

package kr.featherx.calendar.ui

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kr.featherx.calendar.core.*
import kr.featherx.calendar.data.Repo
import kr.featherx.calendar.work.Alarms
import kr.featherx.calendar.work.FeatherJobs
import kr.featherx.calendar.work.Notifier
import java.time.LocalDate

class MainActivity : ComponentActivity() {
    private var screen by mutableStateOf("calendar")

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Repo.init(applicationContext)
        enableEdgeToEdge()
        Notifier.channels(this)
        FeatherJobs.ensure(this)
        Alarms.schedule(this)
        screen = intent.getStringExtra(EXTRA_SCREEN) ?: "calendar"
        setContent {
            FeatherTheme {
                Surface(color = F.c.back, modifier = Modifier.fillMaxSize()) {
                    Box(Modifier.fillMaxSize().systemBarsPadding()) {
                        val s = screen
                        BackHandler(enabled = s != "calendar") { screen = "calendar" }
                        when {
                            s == "search" -> SearchScreen { screen = "calendar" }
                            s == "settings" -> SettingsScreen({ screen = it }) { screen = "calendar" }
                            s.startsWith("history") -> HistoryScreen(s.substringAfter(':', "").ifEmpty { null }) { screen = "calendar" }
                            else -> CalendarScreen { screen = it }
                        }
                    }
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        intent.getStringExtra(EXTRA_SCREEN)?.let { screen = it }
    }

    override fun onResume() {
        super.onResume()
        Repo.refreshAll()
        if (Repo.settings.syncEnabled) FeatherJobs.syncSoon(this, 500)
    }

    override fun onPause() {
        super.onPause()
        Repo.store.flush()
    }

    companion object {
        const val EXTRA_SCREEN = "screen"
        fun open(ctx: Context, screen: String) = ctx.startActivity(
            Intent(ctx, MainActivity::class.java).putExtra(EXTRA_SCREEN, screen).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
        )
    }
}

// ───────────────────────── 달력 ─────────────────────────

@Composable
fun CalendarScreen(go: (String) -> Unit) {
    val ctx = LocalContext.current
    val s = Repo.settings
    val today = LocalDate.now()
    var month by remember { mutableStateOf(today.withDayOfMonth(1)) }
    var selected by remember { mutableStateOf(today) }
    val version = rememberDataVersion()
    var perms by remember { mutableIntStateOf(0) }
    val askCal = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { perms++; Repo.refreshAll(); FeatherJobs.watchCalendar(ctx) }
    val askNotif = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { perms++ }

    val startDow = if (s.weekStartsMonday) 1 else 0
    val first = month.minusDays(((Dates.dowIndex(month.dayOfWeek) - startDow + 7) % 7).toLong())
    val weeks = (first.daysUntil(month.plusMonths(1).minusDays(1)) / 7 + 1).toInt()
    val data = remember(month, version, perms, s.weekStartsMonday) { Repo.view.build(first, first.plusDays(weeks * 7L - 1), today) }
    val deadlines = remember(version, perms) { Repo.view.upcomingDeadlines(today, 30).filter { it.daysLeft >= -1 }.take(6) }

    Box(Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 12.dp)) {
            // 머리줄
            Row(Modifier.fillMaxWidth().padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                Text("${month.year}년 ${month.monthValue}월", style = MaterialTheme.typography.headlineSmall,
                    modifier = Modifier.clickable { month = today.withDayOfMonth(1); selected = today })
                Spacer(Modifier.weight(1f))
                IconText("‹") { month = month.minusMonths(1) }
                Pill("오늘", false, { month = today.withDayOfMonth(1); selected = today })
                IconText("›") { month = month.plusMonths(1) }
                IconText("🔍") { go("search") }
                IconText("⚙") { go("settings") }
            }
            if (s.privacyOn) Chip("🔒 가림 모드 — 위젯에서 제목을 숨기고 있어요 (누르면 풀기)", F.c.accent, Modifier.padding(top = 4.dp)) {
                s.privacyOn = false; Repo.saveSettings(); Repo.refreshAll()
            }
            val info = buildString {
                append("근무일 ${WorkCalendar.workdaysInMonth(month.year, month.monthValue, s.workDays)}일")
                if (month.year == today.year && month.monthValue == today.monthValue) {
                    append(" · 남은 근무일 ${WorkCalendar.remainingWorkdays(today, s.workDays)}일")
                    WorkCalendar.monthWeek(today).let { append(" · 오늘 ${it.first}월 ${it.second}주차") }
                }
            }
            Hint(info, Modifier.padding(start = 2.dp, top = 2.dp))
            if (deadlines.isNotEmpty()) {
                Row(Modifier.horizontalScroll(rememberScrollState()).padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    for (d in deadlines) Chip("${d.label}  ${d.title}", if (d.daysLeft <= 1) F.c.holiday else if (d.daysLeft <= 3) F.c.warn else F.c.accent) {
                        DayActivity.open(ctx, d.date)
                    }
                }
            }

            // 안내 (권한·동기화)
            val calOk = Repo.phone.hasRead()
            val notifOk = Build.VERSION.SDK_INT < 33 || ctx.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED
            key(perms) {
                if (!calOk && s.phoneCalendarOn) Banner("📅 폰의 구글 캘린더도 함께 보기", "폰에 연결된 구글 계정 달력을 그대로 보여 주고, 여기서 넣은 일정도 구글에 올라가요") {
                    askCal.launch(arrayOf(Manifest.permission.READ_CALENDAR, Manifest.permission.WRITE_CALENDAR))
                }
                if (!notifOk) Banner("🔔 알림 받기", "일정 미리 알림·마감 D-7·D-3·D-1·아침 요약") { askNotif.launch(Manifest.permission.POST_NOTIFICATIONS) }
                if (!s.syncEnabled) Banner("☁ PC 깃털 캘린더와 맞추기", "PC의 설정 › 기기 동기화에서 코드를 보고 넣으면 일정·할 일·메모·형광펜이 똑같아져요") { go("settings") }
            }

            Spacer(Modifier.height(10.dp))
            MonthGrid(month, first, weeks, data, today, selected, startDow, onSelect = { d ->
                if (d == selected) DayActivity.open(ctx, d) else { selected = d; if (d.monthValue != month.monthValue) month = d.withDayOfMonth(1) }
            }, onSwipe = { month = month.plusMonths(it.toLong()) })
            Spacer(Modifier.height(14.dp))

            // 고른 날
            val day = data[selected] ?: remember(selected, version) { Repo.view.build(selected, selected, today)[selected] }
            Card {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text((if (selected == today) "오늘 · " else "") + dateLabel(selected), style = MaterialTheme.typography.titleMedium)
                        val sub = listOfNotNull(day?.holidayName, day?.lunarLabel?.takeIf { it.isNotEmpty() }?.let { "음 $it" }).joinToString(" · ")
                        if (sub.isNotEmpty()) Hint(sub)
                    }
                    TextButton(onClick = { DayActivity.open(ctx, selected) }) { Text("자세히") }
                }
                day?.memo?.let { m ->
                    Text(Markup.toPlain(m.text), fontSize = 13.5.sp, maxLines = 3, overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.fillMaxWidth().padding(vertical = 4.dp).clip(RoundedCornerShape(8.dp)).background(F.c.back).clickable { DayActivity.open(ctx, selected) }.padding(8.dp))
                }
                val evs = day?.events ?: emptyList()
                val tds = day?.todos ?: emptyList()
                if (evs.isEmpty() && tds.isEmpty() && day?.memo == null) Hint("일정이 없어요 · 날짜를 한 번 더 누르면 메모·형광펜", Modifier.padding(vertical = 6.dp))
                for (e in evs) EventRow(e) { EditActivity.openEntry(ctx, e) }
                for (t in tds) TodoRow(t, onToggle = { Repo.toggleTodo(t.item.id, t.shownOn) }) { EditActivity.openTodo(ctx, t.item.id) }
                QuickLine(selected)
            }
            Spacer(Modifier.height(90.dp))
        }
        // 빠른 입력
        Box(Modifier.align(Alignment.BottomEnd).padding(18.dp).size(58.dp).clip(CircleShape).background(F.c.accent)
            .clickable { ctx.startActivity(Intent(ctx, QuickAddActivity::class.java).putExtra(QuickAddActivity.EXTRA_DATE, selected.toString())) },
            contentAlignment = Alignment.Center) { Text("+", color = Color.White, fontSize = 30.sp) }
    }
}

@Composable
private fun IconText(text: String, onClick: () -> Unit) {
    Box(Modifier.size(38.dp).clip(CircleShape).clickable(onClick = onClick), contentAlignment = Alignment.Center) {
        Text(text, fontSize = if (text.length == 1 && text[0].code < 0x2000) 22.sp else 17.sp, color = F.c.sub)
    }
}

@Composable
private fun Banner(title: String, body: String, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().padding(top = 8.dp).clip(RoundedCornerShape(14.dp)).background(F.c.accentSoft).clickable(onClick = onClick).padding(12.dp),
        verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f).padding(end = 10.dp)) {
            Text(title, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
            Text(body, fontSize = 12.sp, color = F.c.sub)
        }
        Text("켜기 ›", color = F.c.accent, fontWeight = FontWeight.SemiBold, fontSize = 13.sp)
    }
}

@Composable
fun MonthGrid(
    month: LocalDate, first: LocalDate, weeks: Int, data: Map<LocalDate, DayData>, today: LocalDate, selected: LocalDate, startDow: Int,
    onSelect: (LocalDate) -> Unit, onSwipe: (Int) -> Unit,
) {
    val f = F.c
    var drag by remember { mutableFloatStateOf(0f) }
    Column(Modifier.fillMaxWidth().pointerInput(month) {
        detectHorizontalDragGestures(onDragStart = { drag = 0f }, onDragEnd = { if (drag > 120) onSwipe(-1) else if (drag < -120) onSwipe(1) }) { _, d -> drag += d }
    }) {
        Row(Modifier.fillMaxWidth()) {
            for (i in 0 until 7) {
                val dow = (i + startDow) % 7
                Text(Dates.KO_DOW[dow], textAlign = TextAlign.Center, fontSize = 12.sp, modifier = Modifier.weight(1f),
                    color = if (dow == 0) f.holiday else if (dow == 6) f.saturday else f.sub)
            }
        }
        Spacer(Modifier.height(4.dp))
        for (r in 0 until weeks) {
            Row(Modifier.fillMaxWidth().height(74.dp)) {
                for (c in 0 until 7) {
                    val d = first.plusDays((r * 7 + c).toLong())
                    val day = data[d]
                    val other = d.monthValue != month.monthValue
                    val hl = day?.highlight
                    val bg = when {
                        hl != null -> hexColor(Palette.highlighterHex(hl)).copy(alpha = if (f.dark) 0.85f else 0.9f)
                        d == selected -> f.accentSoft
                        else -> Color.Transparent
                    }
                    val ink = if (hl != null) LightF.ink else f.ink
                    Column(
                        Modifier.weight(1f).fillMaxHeight().padding(1.5.dp).clip(RoundedCornerShape(9.dp)).background(bg)
                            .then(if (d == selected && hl != null) Modifier.border(1.5.dp, f.accent, RoundedCornerShape(9.dp)) else Modifier)
                            .clickable { onSelect(d) }.padding(top = 3.dp, start = 2.dp, end = 2.dp),
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        val red = day?.isHoliday == true || d.dayOfWeek == java.time.DayOfWeek.SUNDAY
                        val numColor = (if (red) f.holiday else if (d.dayOfWeek == java.time.DayOfWeek.SATURDAY) f.saturday else ink).let { if (other) it.copy(alpha = 0.4f) else it }
                        Box(Modifier.size(22.dp).clip(CircleShape).background(if (d == today) f.accent else Color.Transparent), contentAlignment = Alignment.Center) {
                            Text("${d.dayOfMonth}", fontSize = 12.5.sp, fontWeight = if (d == today) FontWeight.Bold else FontWeight.Normal,
                                color = if (d == today) Color.White else numColor)
                        }
                        if (!other) {
                            val sub = day?.holidayName?.replace("대체공휴일", "대체") ?: day?.lunarLabel?.takeIf { it.endsWith(".1") || it.endsWith(".15") }?.let { "음$it" }
                            if (sub != null) Text(sub, fontSize = 8.5.sp, maxLines = 1, overflow = TextOverflow.Clip, color = if (day?.holidayName != null) f.holiday else f.sub)
                            val items = ArrayList<Pair<Color, String>>()
                            day?.events?.forEach { items.add(hexColor(it.color) to ((if (it.isDeadline) "⏰" else "") + it.title)) }
                            day?.todos?.filter { it.carriedDays >= 0 && !it.done }?.forEach { items.add(hexColor(it.color) to "☐" + it.item.title) }
                            for ((col, title) in items.take(if (sub != null) 2 else 3)) {
                                Text(title, fontSize = 9.sp, maxLines = 1, overflow = TextOverflow.Clip, color = ink, lineHeight = 11.sp,
                                    modifier = Modifier.fillMaxWidth().clip(RoundedCornerShape(3.dp)).background(col.copy(alpha = 0.16f)).padding(horizontal = 2.dp))
                                Spacer(Modifier.height(1.dp))
                            }
                            val more = items.size - (if (sub != null) 2 else 3)
                            if (more > 0) Text("+$more", fontSize = 8.5.sp, color = f.sub, lineHeight = 9.sp)
                        }
                    }
                }
            }
        }
    }
}

// ───────────────────────── 검색 ─────────────────────────

@Composable
fun SearchScreen(back: () -> Unit) {
    val ctx = LocalContext.current
    var q by remember { mutableStateOf("") }
    val hits = remember(q) { if (q.isBlank()) emptyList() else SearchEngine.search(q, Repo.store, Repo.phone, Repo.settings, LocalDate.now()) }
    Column(Modifier.fillMaxSize().padding(horizontal = 14.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 6.dp)) {
            TextButton(onClick = back) { Text("‹ 달력", color = F.c.sub) }
            Text("검색", style = MaterialTheme.typography.titleLarge)
        }
        val focus = remember { androidx.compose.ui.focus.FocusRequester() }
        OutlinedTextField(q, { q = it }, placeholder = { Text("검색어 (초성도 돼요: ㅈㄱㅂㄱ)") }, singleLine = true, shape = RoundedCornerShape(14.dp),
            modifier = Modifier.fillMaxWidth().focusRequester(focus))
        LaunchedEffect(Unit) { runCatching { focus.requestFocus() } }
        Hint(if (q.isBlank()) "일정·할 일·메모·폰 캘린더를 한 번에" else if (hits.isEmpty()) "찾지 못했어요" else "${hits.size}개 찾음", Modifier.padding(6.dp))
        Column(Modifier.verticalScroll(rememberScrollState())) {
            for (h in hits) {
                Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).clickable {
                    val it0 = Repo.store.getAny(h.ref)
                    when {
                        it0 is TodoItem -> EditActivity.openTodo(ctx, h.ref)
                        it0 is EventItem -> ctx.startActivity(Intent(ctx, EditActivity::class.java).putExtra(EditActivity.EXTRA_TYPE, "event").putExtra(EditActivity.EXTRA_REF, h.ref).putExtra(EditActivity.EXTRA_DATE, (h.date ?: LocalDate.now()).toString()))
                        h.isPhone -> ctx.startActivity(Intent(ctx, EditActivity::class.java).putExtra(EditActivity.EXTRA_TYPE, "phone").putExtra(EditActivity.EXTRA_REF, h.ref).putExtra(EditActivity.EXTRA_DATE, (h.date ?: LocalDate.now()).toString()))
                        h.date != null -> DayActivity.open(ctx, h.date)
                    }
                }.padding(vertical = 8.dp, horizontal = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                    Chip(h.kind, if (h.isPhone) Color(0xFF4285F4) else if (h.kind.contains("마감")) F.c.holiday else F.c.accent, Modifier.width(72.dp))
                    Spacer(Modifier.width(8.dp))
                    Column(Modifier.weight(1f)) {
                        Text(h.title, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        if (h.snippet.isNotBlank() && h.snippet != h.title) Text(h.snippet, fontSize = 12.sp, color = F.c.sub, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                    h.date?.let { Text("${it.year % 100}.${it.monthValue}.${it.dayOfMonth}", fontSize = 12.sp, color = F.c.sub) }
                }
            }
            Spacer(Modifier.height(40.dp))
        }
    }
}
