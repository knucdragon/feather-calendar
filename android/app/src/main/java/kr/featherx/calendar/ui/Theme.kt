package kr.featherx.calendar.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp
import kr.featherx.calendar.R

/** 우리 스타일: 제목 페이퍼로지, 본문 프리텐다드 */
val Pretendard = FontFamily(
    Font(R.font.pretendard_regular, FontWeight.Normal),
    Font(R.font.pretendard_semibold, FontWeight.SemiBold),
    Font(R.font.pretendard_semibold, FontWeight.Bold),
)
val Paperlogy = FontFamily(Font(R.font.paperlogy_extrabold, FontWeight.ExtraBold))

@Immutable
data class FColors(
    val accent: Color, val accentSoft: Color, val ink: Color, val sub: Color, val line: Color,
    val back: Color, val surface: Color, val holiday: Color, val saturday: Color, val warn: Color, val ok: Color, val dark: Boolean,
)

val LightF = FColors(
    Color(0xFF4F6BED), Color(0xFFE8EDFF), Color(0xFF1E2228), Color(0xFF6B7280), Color(0xFFE5E7EB),
    Color(0xFFF6F7F9), Color(0xFFFFFFFF), Color(0xFFE5484D), Color(0xFF3B6FE0), Color(0xFFF59E0B), Color(0xFF10B981), false,
)
val DarkF = FColors(
    Color(0xFF7088FF), Color(0xFF2A3150), Color(0xFFECEEF2), Color(0xFF9AA1AD), Color(0xFF2E323A),
    Color(0xFF15171B), Color(0xFF1F2228), Color(0xFFFF6B6F), Color(0xFF8FB0FF), Color(0xFFF5B03A), Color(0xFF34D399), true,
)

val LocalF = staticCompositionLocalOf { LightF }

object F {
    val c: FColors @Composable get() = LocalF.current
}

@Composable
fun FeatherTheme(content: @Composable () -> Unit) {
    val dark = isSystemInDarkTheme()
    val f = if (dark) DarkF else LightF
    val scheme = if (dark) darkColorScheme(
        primary = f.accent, onPrimary = Color.White, background = f.back, surface = f.surface, onSurface = f.ink, onBackground = f.ink,
        surfaceVariant = f.surface, outline = f.line, secondaryContainer = f.accentSoft,
    ) else lightColorScheme(
        primary = f.accent, onPrimary = Color.White, background = f.back, surface = f.surface, onSurface = f.ink, onBackground = f.ink,
        surfaceVariant = Color(0xFFF1F3F6), outline = f.line, secondaryContainer = f.accentSoft,
    )
    val base = TextStyle(fontFamily = Pretendard, color = f.ink)
    val typo = Typography(
        headlineSmall = base.copy(fontFamily = Paperlogy, fontWeight = FontWeight.ExtraBold, fontSize = 24.sp),
        titleLarge = base.copy(fontFamily = Paperlogy, fontWeight = FontWeight.ExtraBold, fontSize = 20.sp),
        titleMedium = base.copy(fontWeight = FontWeight.SemiBold, fontSize = 16.sp),
        titleSmall = base.copy(fontWeight = FontWeight.SemiBold, fontSize = 14.sp),
        bodyLarge = base.copy(fontSize = 16.sp),
        bodyMedium = base.copy(fontSize = 14.sp),
        bodySmall = base.copy(fontSize = 12.5.sp, color = f.sub),
        labelLarge = base.copy(fontWeight = FontWeight.SemiBold, fontSize = 14.sp),
        labelMedium = base.copy(fontSize = 12.sp),
        labelSmall = base.copy(fontSize = 11.sp),
    )
    androidx.compose.runtime.CompositionLocalProvider(LocalF provides f) {
        MaterialTheme(colorScheme = scheme, typography = typo, content = content)
    }
}

fun hexColor(hex: String?, fallback: Color = Color(0xFF4F6BED)): Color =
    runCatching { Color(android.graphics.Color.parseColor(hex)) }.getOrDefault(fallback)
