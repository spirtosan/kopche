package dev.kopche.deck.ui

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import dev.kopche.deck.R

/** Colour tokens from docs/ux.md §2. */
object KColors {
    val Background = Color(0xFF0E0F12)
    val Surface = Color(0xFF1C1E24)
    val Content = Color(0xFFE6E8EE)
    val Muted = Color(0xFF7C808A)
    val GreySurface = Color(0xFF3A3D45)
    val Red = Color(0xFFE5484D)
    val Green = Color(0xFF30A46C)
    val Amber = Color(0xFFF5A524)
    val Blue = Color(0xFF3E63DD)
    val Purple = Color(0xFF8E4EC6)

    /** Maps a protocol colour token or #RRGGBB to a colour. null = neutral surface. */
    fun token(name: String?): Color? = when (name) {
        null, "neutral" -> null
        "red" -> Red
        "green" -> Green
        "amber" -> Amber
        "blue" -> Blue
        "purple" -> Purple
        "grey" -> GreySurface
        else -> if (name.length == 7 && name.startsWith("#")) runCatching { Color(android.graphics.Color.parseColor(name)) }.getOrNull() else null
    }
}

/** Material Symbols (Apache 2.0), rendered by ligature: Text("mic", fontFamily = Symbols). */
val Symbols = FontFamily(Font(R.font.material_symbols_outlined))

@Composable
fun KopcheTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = darkColorScheme(
            background = KColors.Background,
            surface = KColors.Surface,
            onSurface = KColors.Content,
            onBackground = KColors.Content,
            primary = KColors.Blue,
            onPrimary = Color.White,
            error = KColors.Red,
        ),
        content = content,
    )
}
