package kr.featherx.calendar.ui

import android.app.DatePickerDialog
import android.app.TimePickerDialog
import android.content.Context
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kr.featherx.calendar.core.Dates
import kr.featherx.calendar.core.Palette
import java.time.LocalDate
import java.time.LocalTime

fun dateLabel(d: LocalDate) = "${d.monthValue}월 ${d.dayOfMonth}일 (${Dates.ko(d.dayOfWeek)})"
fun timeLabel(t: LocalTime) = "%02d:%02d".format(t.hour, t.minute)

fun pickDate(ctx: Context, initial: LocalDate, onPick: (LocalDate) -> Unit) {
    DatePickerDialog(ctx, { _, y, m, d -> onPick(LocalDate.of(y, m + 1, d)) }, initial.year, initial.monthValue - 1, initial.dayOfMonth).show()
}

fun pickTime(ctx: Context, initial: LocalTime, onPick: (LocalTime) -> Unit) {
    TimePickerDialog(ctx, { _, h, m -> onPick(LocalTime.of(h, m)) }, initial.hour, initial.minute, false).show()
}

@Composable
fun Card(modifier: Modifier = Modifier, pad: Dp = 14.dp, content: @Composable ColumnScope.() -> Unit) {
    Column(
        modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(F.c.surface).border(1.dp, F.c.line, RoundedCornerShape(16.dp)).padding(pad),
        content = content,
    )
}

@Composable
fun SectionTitle(text: String, modifier: Modifier = Modifier, trailing: (@Composable () -> Unit)? = null) {
    Row(modifier.fillMaxWidth().padding(bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(text, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
        trailing?.invoke()
    }
}

@Composable
fun Hint(text: String, modifier: Modifier = Modifier) = Text(text, style = MaterialTheme.typography.bodySmall, modifier = modifier)

@Composable
fun Chip(text: String, color: Color, modifier: Modifier = Modifier, onClick: (() -> Unit)? = null) {
    Text(
        text, color = color, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis,
        modifier = modifier.clip(RoundedCornerShape(8.dp)).background(color.copy(alpha = 0.13f))
            .then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier).padding(horizontal = 8.dp, vertical = 3.dp),
    )
}

@Composable
fun Pill(text: String, selected: Boolean, onClick: () -> Unit, modifier: Modifier = Modifier) {
    Text(
        text, fontSize = 13.sp, fontWeight = if (selected) FontWeight.SemiBold else FontWeight.Normal,
        color = if (selected) F.c.accent else F.c.ink, maxLines = 1,
        modifier = modifier.clip(RoundedCornerShape(10.dp))
            .background(if (selected) F.c.accentSoft else F.c.surface)
            .border(1.dp, if (selected) F.c.accent.copy(alpha = 0.5f) else F.c.line, RoundedCornerShape(10.dp))
            .clickable(onClick = onClick).padding(horizontal = 11.dp, vertical = 7.dp),
    )
}

/** 형광펜 색 고르기 (같은 색을 다시 누르면 지움) */
@Composable
fun HighlightRow(selected: String?, size: Dp = 30.dp, onPick: (String?) -> Unit) {
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
        for (h in Palette.highlighters) {
            val on = selected == h.key
            Box(
                Modifier.size(size).clip(CircleShape).background(hexColor(h.hex))
                    .border(if (on) 2.5.dp else 1.dp, if (on) F.c.ink else Color.Black.copy(alpha = 0.08f), CircleShape)
                    .clickable { onPick(if (on) null else h.key) },
            )
        }
        if (selected != null) TextButton(onClick = { onPick(null) }) { Text("지우기", color = F.c.sub, fontSize = 13.sp) }
    }
}

@Composable
fun <T> Dropdown(label: String, items: List<Pair<T, String>>, value: T, onChange: (T) -> Unit, modifier: Modifier = Modifier) {
    var open by remember { mutableStateOf(false) }
    Box(modifier) {
        Row(
            Modifier.clip(RoundedCornerShape(10.dp)).background(F.c.surface).border(1.dp, F.c.line, RoundedCornerShape(10.dp))
                .clickable { open = true }.padding(horizontal = 12.dp, vertical = 9.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (label.isNotEmpty()) Text("$label  ", color = F.c.sub, fontSize = 13.sp)
            Text(items.firstOrNull { it.first == value }?.second ?: "", fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
            Text("  ▾", color = F.c.sub, fontSize = 12.sp)
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            for ((v, l) in items) DropdownMenuItem(text = { Text(l) }, onClick = { open = false; onChange(v) })
        }
    }
}

@Composable
fun FieldRow(label: String, content: @Composable RowScope.() -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 5.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(label, color = F.c.sub, fontSize = 13.sp, modifier = Modifier.width(64.dp))
        content()
    }
}

@Composable
fun SwitchRow(text: String, checked: Boolean, hint: String? = null, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().clickable { onChange(!checked) }.padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(text, fontSize = 14.5.sp)
            if (hint != null) Hint(hint)
        }
        Switch(checked = checked, onCheckedChange = onChange)
    }
}

@Composable
fun Sheet(onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    // 바탕화면 위에 뜨는 시트 (빈 곳을 누르면 닫힘)
    Box(Modifier.fillMaxSize().clickable(interactionSource = remember { androidx.compose.foundation.interaction.MutableInteractionSource() }, indication = null, onClick = onDismiss)) {
        Column(
            Modifier.align(Alignment.BottomCenter).fillMaxWidth().imePadding().navigationBarsPadding()
                .clip(RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp)).background(F.c.back)
                .clickable(interactionSource = remember { androidx.compose.foundation.interaction.MutableInteractionSource() }, indication = null) { }
                .padding(start = 18.dp, end = 18.dp, top = 10.dp, bottom = 14.dp),
        ) {
            Box(Modifier.align(Alignment.CenterHorizontally).size(width = 38.dp, height = 4.dp).clip(CircleShape).background(F.c.line))
            Spacer(Modifier.height(10.dp))
            content()
        }
    }
}
