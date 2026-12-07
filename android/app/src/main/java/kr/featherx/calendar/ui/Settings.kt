@file:OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)

package kr.featherx.calendar.ui

import android.Manifest
import android.app.AlarmManager
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings as AndroidSettings
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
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
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kr.featherx.calendar.BuildConfig
import kr.featherx.calendar.core.*
import kr.featherx.calendar.data.Repo
import kr.featherx.calendar.work.Alarms
import kr.featherx.calendar.work.SyncRunner
import java.time.ZoneId
import java.time.format.DateTimeFormatter

@Composable
fun SettingsScreen(go: (String) -> Unit, back: () -> Unit) {
    val ctx = LocalContext.current
    val s = Repo.settings
    var tick by remember { mutableIntStateOf(0) }
    fun changed(refresh: Boolean = true) { Repo.saveSettings(); if (refresh) Repo.refreshAll(); tick++ }
    val scope = rememberCoroutineScope()
    val askCal = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { Repo.refreshAll(); tick++ }

    key(tick) {
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 14.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 6.dp)) {
                TextButton(onClick = back) { Text("‹ 달력", color = F.c.sub) }
                Text("설정", style = MaterialTheme.typography.titleLarge)
            }

            // ── 동기화
            Spacer(Modifier.height(6.dp))
            Card {
                SectionTitle("☁ 기기 동기화 (PC 깃털 캘린더와)")
                if (s.syncEnabled) {
                    val last = s.lastSyncUtc?.atZone(ZoneId.systemDefault())?.format(DateTimeFormatter.ofPattern("M월 d일 HH:mm"))
                    Text("켜짐" + (last?.let { " · 마지막 동기화 $it" } ?: " · 처음 맞추는 중"), fontWeight = FontWeight.SemiBold)
                    s.lastSyncError?.let { Text("⚠ $it", color = F.c.warn, fontSize = 13.sp) }
                    Hint("올릴 항목 ${Repo.store.dirtyCount}개")
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 8.dp)) {
                        Button(onClick = {
                            scope.launch {
                                val r = withContext(Dispatchers.IO) { SyncRunner.run() }
                                Toast.makeText(ctx, if (r != null) "동기화했어요 · 받음 ${r.pulled} · 올림 ${r.pushed}" else (s.lastSyncError ?: "동기화하지 못했어요"), Toast.LENGTH_SHORT).show()
                                tick++
                            }
                        }, shape = RoundedCornerShape(12.dp)) { Text("지금 동기화") }
                        OutlinedButton(onClick = {
                            val code = SyncRunner.code() ?: ""
                            ctx.getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("동기화 코드", code))
                            Toast.makeText(ctx, "코드를 복사했어요: $code", Toast.LENGTH_LONG).show()
                        }, shape = RoundedCornerShape(12.dp)) { Text("코드 복사") }
                        TextButton(onClick = { SyncRunner.disable(); tick++ }) { Text("끄기", color = F.c.holiday) }
                    }
                    Hint("코드는 비밀번호처럼 다뤄 주세요. 내용은 이 폰에서 암호화한 뒤 올라가서 서버에서도 볼 수 없어요.", Modifier.padding(top = 6.dp))
                } else {
                    Hint("PC 깃털 캘린더의 설정 › 기기 동기화에서 코드를 보고 아래에 넣어 주세요. 이 폰의 자료도 합쳐져요 (지워지지 않아요).")
                    var code by remember { mutableStateOf("") }
                    OutlinedTextField(code, { v -> code = SyncCrypto.format(v).take(29) }, placeholder = { Text("K7Q2M-…  (25자)") }, singleLine = true,
                        textStyle = MaterialTheme.typography.bodyLarge.copy(fontFamily = FontFamily.Monospace), shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 8.dp)) {
                        Button(onClick = {
                            runCatching { SyncRunner.join(code) }.onSuccess { Toast.makeText(ctx, "동기화를 켰어요 — 자료를 합치는 중이에요", Toast.LENGTH_LONG).show(); tick++ }
                                .onFailure { Toast.makeText(ctx, it.message, Toast.LENGTH_LONG).show() }
                        }, enabled = SyncCrypto.isValid(SyncCrypto.normalize(code)), shape = RoundedCornerShape(12.dp)) { Text("이 코드로 이어 쓰기") }
                        OutlinedButton(onClick = {
                            val c = SyncRunner.create()
                            ctx.getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("동기화 코드", c))
                            Toast.makeText(ctx, "새 코드를 만들고 복사했어요: $c", Toast.LENGTH_LONG).show()
                            tick++
                        }, shape = RoundedCornerShape(12.dp)) { Text("이 폰에서 새로 시작") }
                    }
                }
            }

            // ── 폰 캘린더
            Spacer(Modifier.height(10.dp))
            Card {
                SectionTitle("📅 폰 캘린더 (구글 계정)")
                if (!Repo.phone.hasRead()) {
                    Hint("폰에 연결된 구글 계정 달력을 그대로 보여 주고, 여기서 만든 일정도 구글에 올라가요.")
                    Button(onClick = { askCal.launch(arrayOf(Manifest.permission.READ_CALENDAR, Manifest.permission.WRITE_CALENDAR)) }, shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.padding(top = 6.dp)) { Text("폰 캘린더 허용") }
                } else {
                    SwitchRow("폰 캘린더 일정 보이기", s.phoneCalendarOn) { s.phoneCalendarOn = it; changed() }
                    if (s.phoneCalendarOn) {
                        Hint("이 폰에서 보일 달력 (기기별 보기 범위)")
                        for (c in Repo.phone.calendars()) {
                            val shown = Repo.phone.isShown(c)
                            Row(Modifier.fillMaxWidth().clickable {
                                if (shown) s.hiddenCalendarIds.add(c.id) else s.hiddenCalendarIds.remove(c.id); changed()
                            }.padding(vertical = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                                Checkbox(shown, { if (it) s.hiddenCalendarIds.remove(c.id) else s.hiddenCalendarIds.add(c.id); changed() })
                                Box(Modifier.size(12.dp).clip(RoundedCornerShape(3.dp)).background(hexColor(c.colorHex)))
                                Spacer(Modifier.width(8.dp))
                                Column(Modifier.weight(1f)) {
                                    Text(c.name + if (c.primary) " (기본)" else "", fontSize = 14.sp)
                                    Text(c.account + (if (c.writable) "" else " · 읽기 전용") + (if (c.isHoliday) " · 공휴일은 깃털에 이미 나와요" else ""), fontSize = 11.5.sp, color = F.c.sub)
                                }
                            }
                        }
                        SwitchRow("폰 캘린더 일정도 알림 받기", s.phoneReminders, "구글 캘린더 앱에서도 알림이 오면 꺼 두세요 (두 번 울리지 않게)") { s.phoneReminders = it; changed() }
                    }
                }
            }

            // ── 보기 범위·분류
            Spacer(Modifier.height(10.dp))
            Card {
                SectionTitle("👁 이 폰에서 보일 것 (분류)")
                Hint("자료는 모든 기기에 똑같이 동기화되고, 보이는 범위만 기기마다 따로 정해요. 예: 회사 PC는 '업무'만, 폰은 전부.")
                for (c in Repo.categories()) {
                    val vis = s.isCategoryVisible(c.id)
                    Row(Modifier.fillMaxWidth().clickable { if (vis) s.hiddenCategoryIds.add(c.id) else s.hiddenCategoryIds.remove(c.id); changed() }, verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(vis, { if (it) s.hiddenCategoryIds.remove(c.id) else s.hiddenCategoryIds.add(c.id); changed() })
                        Box(Modifier.size(12.dp).clip(RoundedCornerShape(3.dp)).background(hexColor(c.color)))
                        Text("  " + c.name, fontSize = 14.5.sp, modifier = Modifier.weight(1f))
                        if (s.defaultCategoryId == c.id) Chip("새 항목 기본", F.c.accent) else TextButton(onClick = { s.defaultCategoryId = c.id; changed(false) }) { Text("기본으로", fontSize = 12.sp, color = F.c.sub) }
                    }
                }
                SwitchRow("분류 없는 항목 보이기", s.showUncategorized) { s.showUncategorized = it; changed() }
            }

            // ── 알림
            Spacer(Modifier.height(10.dp))
            Card {
                SectionTitle("🔔 알림·마감")
                FieldRow("새 일정") {
                    Dropdown("", listOf(-1 to "알림 없음", 0 to "정각", 5 to "5분 전", 10 to "10분 전", 15 to "15분 전", 30 to "30분 전", 60 to "1시간 전"), s.defaultEventReminder,
                        { s.defaultEventReminder = it; changed(false) })
                }
                Text("마감 단계 알림", fontSize = 14.sp, modifier = Modifier.padding(top = 6.dp))
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.padding(vertical = 6.dp)) {
                    for (d in listOf(30, 14, 7, 5, 3, 2, 1, 0)) {
                        val on = d in s.deadlineSteps
                        Pill(if (d == 0) "당일" else "D-$d", on, { s.deadlineSteps = if (on) s.deadlineSteps - d else (s.deadlineSteps + d).sortedDescending(); changed() })
                    }
                }
                FieldRow("알림 시각") { Dropdown("", (6..20).map { it to "${it}시" }, s.deadlineHour, { s.deadlineHour = it; changed() }) }
                SwitchRow("아침 요약", s.morningSummary, "오늘 일정·할 일·밀린 일·이번 주 마감") { s.morningSummary = it; changed() }
                if (s.morningSummary) FieldRow("요약 시각") { Dropdown("", (5..11).map { it to "${it}시" }, s.morningHour, { s.morningHour = it; changed() }) }
                SwitchRow("알림 소리", s.reminderSound) { s.reminderSound = it; changed(false) }
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S && !ctx.getSystemService(AlarmManager::class.java).canScheduleExactAlarms()) {
                    TextButton(onClick = {
                        ctx.startActivity(Intent(AndroidSettings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM, Uri.parse("package:${ctx.packageName}")))
                    }) { Text("⚠ 정확한 시각 알림 허용하기", color = F.c.warn) }
                }
            }

            // ── 화면·위젯
            Spacer(Modifier.height(10.dp))
            Card {
                SectionTitle("🖼 화면·위젯")
                SwitchRow("가림 모드", s.privacyOn, "위젯에 제목 대신 색 점만 (남에게 폰을 보여 줄 때)") { s.privacyOn = it; changed() }
                FieldRow("위젯 모양") {
                    Dropdown("", listOf("auto" to "자동 (폰 다크 모드·바탕화면 밝기)", "light" to "밝게", "dark" to "어둡게"), s.widgetTheme, { s.widgetTheme = it; changed() })
                }
                Text("위젯 배경 진하기 ${s.widgetOpacity}%", fontSize = 14.sp, modifier = Modifier.padding(top = 6.dp))
                var op by remember { mutableFloatStateOf(s.widgetOpacity.toFloat()) }
                Slider(op, { op = it }, valueRange = 0f..100f, steps = 19, onValueChangeFinished = { s.widgetOpacity = op.toInt(); changed() })
                Hint("0%에 가까우면 바탕화면이 비치고, 글자색은 바탕화면 밝기에 맞춰 바뀌어요")
                SwitchRow("월요일부터 시작", s.weekStartsMonday) { s.weekStartsMonday = it; changed() }
                SwitchRow("음력 보이기", s.showLunar) { s.showLunar = it; changed() }
                FieldRow("근무 요일") {
                    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                        for (i in listOf(1, 2, 3, 4, 5, 6, 0)) {
                            val dow = if (i == 0) java.time.DayOfWeek.SUNDAY else java.time.DayOfWeek.of(i)
                            val on = dow in s.workDays
                            Pill(Dates.KO_DOW[i], on, { s.workDays = if (on) s.workDays - dow else s.workDays + dow; changed() })
                        }
                    }
                }
            }

            // ── 자료
            Spacer(Modifier.height(10.dp))
            Card {
                SectionTitle("🗂 자료")
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = { go("history") }, shape = RoundedCornerShape(12.dp)) { Text("변경 이력·휴지통") }
                    OutlinedButton(onClick = {
                        Repo.store.dailyBackup()
                        Toast.makeText(ctx, "백업했어요 (하루 한 번 자동 백업, 14개 보관)", Toast.LENGTH_SHORT).show()
                    }, shape = RoundedCornerShape(12.dp)) { Text("지금 백업") }
                }
                Hint("고칠 때마다 이전 내용을 남기고, 지운 항목은 30일 동안 휴지통에 있어요.", Modifier.padding(top = 6.dp))
                Hint("깃털 캘린더 ${BuildConfig.VERSION_NAME} · 이 폰 ${s.deviceId} · 항목 ${Repo.store.count}개", Modifier.padding(top = 6.dp))
            }
            Spacer(Modifier.height(40.dp))
        }
    }
    LaunchedEffect(Unit) { Alarms.schedule(ctx) }
}

// ───────────────────────── 변경 이력·휴지통 ─────────────────────────

@Composable
fun HistoryScreen(itemId: String?, back: () -> Unit) {
    val ctx = LocalContext.current
    var tab by remember { mutableIntStateOf(0) }
    val version = rememberDataVersion()
    Column(Modifier.fillMaxSize().padding(horizontal = 14.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 6.dp)) {
            TextButton(onClick = back) { Text("‹ 달력", color = F.c.sub) }
            Text("변경 이력·휴지통", style = MaterialTheme.typography.titleLarge)
        }
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
            Pill(if (itemId != null) "이 항목 이력" else "변경 이력", tab == 0, { tab = 0 })
            Pill("휴지통 (30일)", tab == 1, { tab = 1 })
            Spacer(Modifier.weight(1f))
            TextButton(onClick = { Toast.makeText(ctx, Repo.store.undo() ?: "되돌릴 것이 없어요", Toast.LENGTH_SHORT).show() }) { Text("↶ 되돌리기", fontSize = 13.sp) }
        }
        Column(Modifier.verticalScroll(rememberScrollState()).padding(top = 8.dp)) {
            key(version, tab) {
                if (tab == 0) {
                    val entries = if (itemId != null) Repo.store.historyOf(itemId) else Repo.store.recentHistory(300)
                    if (entries.isEmpty()) Hint("아직 이력이 없어요. 항목을 고치거나 지우면 이전 내용이 여기에 남아요.")
                    for (e in entries) {
                        val item = e.toItem()
                        val when_ = e.atUtc.atZone(ZoneId.systemDefault()).format(DateTimeFormatter.ofPattern("M월 d일 HH:mm"))
                        val detail = when (item) {
                            is DayMemoItem -> "${item.date.monthValue}/${item.date.dayOfMonth} 메모: ${Markup.toPlain(item.text).replace('\n', ' ').take(80)}"
                            is NoteItem -> "메모지: " + Markup.toPlain(item.text).replace('\n', ' ').take(80)
                            is EventItem -> "${item.start.monthValue}/${item.start.dayOfMonth} ${timeLabel(item.start.toLocalTime())} ${item.title}"
                            is TodoItem -> (item.date?.let { "${it.monthValue}/${it.dayOfMonth} " } ?: "") + item.title + if (item.done) " (완료)" else ""
                            is HighlightItem -> "${item.date.monthValue}/${item.date.dayOfMonth} 형광펜 ${Palette.highlighters.firstOrNull { it.key == item.color }?.name ?: item.color}"
                            else -> e.summary
                        }
                        HistRow("${e.reasonLabel} · $when_", detail, "되돌리기") {
                            if (Repo.store.restoreVersion(e)) Toast.makeText(ctx, "되돌렸어요", Toast.LENGTH_SHORT).show()
                        }
                    }
                } else {
                    val items = Repo.store.trash()
                    if (items.isEmpty()) Hint("휴지통이 비어 있어요")
                    for (it in items) {
                        val when_ = (it.deletedUtc ?: it.modifiedUtc).atZone(ZoneId.systemDefault()).format(DateTimeFormatter.ofPattern("M월 d일 HH:mm"))
                        HistRow("${it.kindLabel} · ${when_}에 지움", it.displayTitle.ifBlank { "(제목 없음)" }, "되살리기") {
                            Repo.store.restore(it.id); Toast.makeText(ctx, "되살렸어요", Toast.LENGTH_SHORT).show()
                        }
                    }
                }
            }
            Spacer(Modifier.height(40.dp))
        }
    }
}

@Composable
private fun HistRow(head: String, detail: String, action: String, onAction: () -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp).clip(RoundedCornerShape(12.dp)).background(F.c.surface).padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(head, fontSize = 12.sp, color = F.c.sub)
            Text(detail, fontSize = 14.sp)
        }
        TextButton(onClick = onAction) { Text(action) }
    }
}
