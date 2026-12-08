package dev.kopche.deck.ui

import androidx.compose.material3.LocalTextStyle
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/**
 * M33: how a key's name fits. A name that needs two lines first gets room from a smaller top part (icon, chips,
 * value); if it still does not fit, the letters get one step smaller (never below [minSp]). Short names keep the
 * first (normal) choice, so they look as before. [fits] = false: even the smallest choice cuts the name.
 */
data class KeyFit(val topScale: Float, val labelSp: TextUnit, val lineHeight: TextUnit, val fits: Boolean)

/** The key size on the deck right now: the key form shows its preview at this size (M33). */
object DeckMetrics {
    var keySize: Dp = 88.dp
}

/** Space inside a key: the cell minus the key's outer padding (5 dp each side) and the content padding (6 dp each side). */
internal fun innerOf(size: Dp): Dp = size - 22.dp

/** Normal name size for a key: 14 sp on bigger keys, 12 sp on phone-sized ones (as before M33). */
internal fun labelSpFor(size: Dp, small: Boolean = false): TextUnit =
    if (small) (if (size < 90.dp) 11.sp else 12.sp) else (if (size < 90.dp) 12.sp else 14.sp)

/**
 * Picks the top-part scale and the name size. [topHeight] gives the top part's height in px for a scale;
 * [scales] go from normal to smallest; [gap] is the space between top part and name.
 */
@Composable
fun rememberKeyFit(
    label: String?,
    size: Dp,
    baseSp: TextUnit,
    maxLines: Int,
    scales: List<Float>,
    gap: Dp,
    /** What the top part shows (icon, value…): the choice is made again when it changes. */
    look: Any?,
    topHeight: (Float) -> Float,
    minSp: TextUnit = 10.sp,
): KeyFit {
    val measurer = rememberTextMeasurer()
    val density = LocalDensity.current
    val base = LocalTextStyle.current
    return remember(label, size, baseSp, maxLines, scales, look, base) {
        val tops = scales.map { topHeight(it) }
        val lineOf = { sp: TextUnit -> (sp.value + 1f).sp }
        if (label.isNullOrEmpty()) return@remember KeyFit(scales.first(), baseSp, lineOf(baseSp), true)
        val inner = with(density) { innerOf(size).roundToPx() }.coerceAtLeast(1)
        // A little less room than the key really has: the real drawing can round a pixel narrower, and a name that
        // only just fits on one line would then wrap with no room for its second line ("Twitch: L…").
        val roomW = (inner - with(density) { 3.dp.roundToPx() }).coerceAtLeast(1)
        val roomH = inner - with(density) { 1.dp.toPx() }
        val gapPx = if (tops.first() > 0f) with(density) { gap.toPx() } else 0f
        val sizes = generateSequence(baseSp.value) { it - 1f }.takeWhile { it >= minSp.value && it >= baseSp.value - 2f }.map { it.sp }.toList()
        for (sp in sizes) for ((i, scale) in scales.withIndex()) {
            val r = measurer.measure(
                label,
                base.merge(TextStyle(fontSize = sp, lineHeight = lineOf(sp), textAlign = TextAlign.Center)),
                overflow = TextOverflow.Clip, softWrap = true, maxLines = maxLines,
                constraints = Constraints(maxWidth = roomW),
            )
            // A break inside a word ("Discor|d") counts as not fitting: a smaller size may keep the word whole.
            val wordCut = (0 until r.lineCount - 1).any { line ->
                val end = r.getLineEnd(line)
                end in 1 until label.length && !label[end - 1].isWhitespace() && !label[end].isWhitespace() && label[end - 1] != '-'
            }
            val tall = tops[i] + (if (tops[i] > 0f) gapPx else 0f) + r.size.height
            if (!r.hasVisualOverflow && !wordCut && tall <= roomH) return@remember KeyFit(scale, sp, lineOf(sp), true)
        }
        val last = sizes.last()
        KeyFit(scales.last(), last, lineOf(last), false)
    }
}

/** Height in px of a key icon drawn at [iconSize] (Material Symbols text, or a picture 1.25× as big). */
@Composable
fun iconHeightOf(icon: String?): (Dp) -> Float {
    val measurer = rememberTextMeasurer()
    val density = LocalDensity.current
    val base = LocalTextStyle.current
    return remember(icon, base) {
        { iconSize: Dp ->
            when {
                icon == null -> 0f
                KeyImages.hashOf(icon) != null -> with(density) { (iconSize * 1.25f).toPx() }
                else -> measurer.measure(icon, base.merge(TextStyle(fontFamily = Symbols, fontSize = with(density) { iconSize.toSp() })), maxLines = 1).size.height.toFloat()
            }
        }
    }
}
