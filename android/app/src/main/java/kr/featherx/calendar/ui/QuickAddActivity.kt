@file:OptIn(androidx.compose.foundation.layout.ExperimentalLayoutApi::class)

package kr.featherx.calendar.ui

import android.content.Intent
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kr.featherx.calendar.core.*
import kr.featherx.calendar.data.Repo
import java.time.LocalDate

/**
 * 빠른 입력 — 한 줄로 "내일 오후 3시 주간회의", "할일 보고서 마감 12/15", "매주 월요일 9시 팀회의 #업무".
 * 위젯 +, 앱 바로가기, 카카오톡 등에서 '공유 → 깃털 캘린더'로 보낸 글도 바로 일정으로
 */
class QuickAddActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        Repo.init(applicationContext)
        enableEdgeToEdge()
        val base = intent.getStringExtra(EXTRA_DATE)?.let { runCatching { LocalDate.parse(it) }.getOrNull() } ?: LocalDate.now()
        val shared = if (intent.action == Intent.ACTION_SEND) intent.getStringExtra(Intent.EXTRA_TEXT)?.trim() else null
        setContent { FeatherTheme { Sheet(onDismiss = { finish() }) { QuickAdd(base, shared) { finish() } } } }
    }

    override fun onPause() {
        super.onPause()
        Repo.store.flush()
    }

    companion object {
        const val EXTRA_DATE = "date"
    }
}

@Composable
fun QuickAdd(base: LocalDate, shared: String?, close: () -> Unit) {
    val ctx = LocalContext.current
    // 공유로 받은 긴 글은 한 줄로 (첫 줄들을 이어 붙임)
    val initial = shared?.lines()?.map { it.trim() }?.filter { it.isNotEmpty() }?.joinToString(" ")?.take(200) ?: ""
    var tf by remember { mutableStateOf(TextFieldValue(initial, TextRange(initial.length))) }
    val writable = remember { Repo.phone.writableCalendars() }
    var target by remember {
        mutableStateOf(Repo.settings.lastEventTarget?.takeIf { t -> t.startsWith("cat:") || writable.any { "cal:${it.id}" == t } } ?: "cat:" + Repo.settings.defaultCategoryId)
    }
    val r = remember(tf.text, base) { if (tf.text.isBlank()) null else QuickParser.parse(tf.text, base) }
    val overlaps = remember(r) {
        val x = r ?: return@remember emptyList<String>()
        val st = x.start ?: return@remember emptyList<String>()
        Repo.view.findOverlaps(x.date.atTime(st), x.end?.let { x.date.atTime(it) } ?: x.date.atTime(st).plusHours(1), null)
    }

    fun commit() {
        val res = r ?: return
        val where = Repo.commitQuick(res, target)
        Toast.makeText(ctx, "'${res.title}' 넣었어요 · ${res.describe()} · $where", Toast.LENGTH_SHORT).show()
        close()
    }

    Text("🪶 빠른 입력", color = F.c.sub, fontSize = 13.sp)
    Spacer(Modifier.height(6.dp))
    val focus = remember { FocusRequester() }
    OutlinedTextField(
        tf, { tf = it }, placeholder = { Text("내일 오후 3시 주간회의 · 할일 보고서 12/15 마감", fontSize = 14.sp) },
        textStyle = MaterialTheme.typography.bodyLarge.copy(fontSize = 18.sp), shape = RoundedCornerShape(14.dp),
        modifier = Modifier.fillMaxWidth().focusRequester(focus), maxLines = 3,
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done), keyboardActions = KeyboardActions(onDone = { commit() }),
    )
    LaunchedEffect(Unit) { focus.requestFocus() }
    Spacer(Modifier.height(8.dp))
    if (r != null) {
        val catName = Repo.categoryIdByName(r.category)?.let { id -> Repo.store.get<CategoryItem>(id)?.name }
        val where = when (r.kind) {
            QuickKind.Todo -> "할 일"
            QuickKind.Memo -> "날짜 칸 메모"
            else -> if (catName != null) "내 일정 · $catName" else if (target.startsWith("cal:")) "📅 " + (writable.firstOrNull { "cal:${it.id}" == target }?.name ?: "") else "내 일정"
        }
        Text("→ '${r.title}'  ${r.describe()}  ($where)", color = F.c.accent, fontSize = 14.sp)
        if (overlaps.isNotEmpty()) Text("⚠ 겹치는 일정: " + overlaps.take(2).joinToString(", "), color = F.c.warn, fontSize = 13.sp)
    } else Hint("날짜·시각·반복(매주 월요일)·분류(#업무)·마감을 알아서 읽어요")
    Spacer(Modifier.height(10.dp))
    if (r == null || r.kind == QuickKind.Event) {
        // 글에 #분류가 있으면 그 분류로 (단추도 같이 바뀜)
        val tagged = r?.category?.let { Repo.categoryIdByName(it) }?.let { "cat:$it" }
        val shown = tagged ?: target
        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            for (c in Repo.categories()) Pill("내 일정 · ${c.name}", shown == "cat:${c.id}", { target = "cat:${c.id}" })
            for (c in writable) Pill("📅 ${c.name}", shown == "cal:${c.id}", { target = "cal:${c.id}" })
        }
        Spacer(Modifier.height(10.dp))
    }
    Row(verticalAlignment = Alignment.CenterVertically) {
        TextButton(onClick = {
            val x = r
            close()
            if (x?.kind == QuickKind.Todo) EditActivity.newTodo(ctx, if (x.dateGiven) x.date else null, x.title, x.isDeadline)
            else EditActivity.newEvent(ctx, x?.date ?: base, x?.start, x?.title, x?.isDeadline ?: false)
        }) { Text("자세히 쓰기", color = F.c.sub) }
        Spacer(Modifier.weight(1f))
        Button(onClick = { commit() }, enabled = r != null, shape = RoundedCornerShape(12.dp)) { Text("넣기") }
    }
}
