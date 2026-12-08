package dev.kopche.deck.ui

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.draw.scale
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.kopche.deck.protocol.KeyState
import dev.kopche.deck.protocol.LayoutKey
import dev.kopche.deck.state.KeyError
import dev.kopche.deck.state.Pending

private val KeyShape = RoundedCornerShape(18.dp)

/**
 * One key. Look comes only from the agent's state (truth rule); pending/error/offline are overlays.
 * Content description "key:<id> look:<look> pending:<bool>" lets adb tests find keys and read their state.
 */
@Composable
fun KeyView(
    key: LayoutKey,
    state: KeyState?,
    pending: Pending?,
    error: KeyError?,
    live: Boolean,
    size: Dp,
    onTap: () -> Unit,
    onLong: () -> Unit,
    /** M16 hold keys (not in edit mode): called with true when touched, false when let go or cancelled. */
    onHold: ((Boolean) -> Unit)? = null,
) {
    val lookName = if (!live) "offline" else state?.look ?: "off"
    val look = key.looks?.get(lookName)
    val off = key.looks?.get("off")
    val tokenColor = when {
        !live -> null
        lookName == "unavailable" -> KColors.GreySurface
        else -> KColors.token(look?.color ?: off?.color)
    }
    val flashing = error != null
    val bg by animateColorAsState(
        when {
            flashing -> KColors.Red
            !live -> KColors.Surface.copy(alpha = 0.5f)
            tokenColor != null -> tokenColor.copy(alpha = 0.88f)
            else -> KColors.Surface
        },
        tween(120), label = "bg",
    )
    val content = when {
        !live -> KColors.Muted
        tokenColor != null || flashing -> Color.White
        else -> KColors.Content
    }
    // A live picture (album art) comes as a hash; the PC serves it like a custom picture.
    val icon = state?.image?.let { "img:$it" } ?: state?.icon ?: look?.icon ?: key.icon
    val value = state?.value
    val label = state?.label ?: look?.label ?: key.label

    // The gesture block below lives as long as the key; read the latest callbacks (edit mode swaps them).
    val tap by androidx.compose.runtime.rememberUpdatedState(onTap)
    val long by androidx.compose.runtime.rememberUpdatedState(onLong)
    val hold by androidx.compose.runtime.rememberUpdatedState(onHold)
    val holdKey = key.hold == true && onHold != null
    var pressed by remember { mutableStateOf(false) }
    val scale by animateFloatAsState(if (pressed) 0.94f else 1f, tween(70), label = "scale")
    val density = LocalDensity.current
    val progress = pending?.let { p -> if (p.step != null && p.steps != null && p.steps > 0) p.step to p.steps else null }
    val desc = "key:${key.id} look:$lookName pending:${pending != null}" +
        (progress?.let { " step:${it.first}/${it.second}" } ?: "") + (pending?.text?.let { " text:$it" } ?: "") +
        (value?.let { " value:$it" } ?: "") + (state?.image?.let { " image:${it.take(8)}" } ?: "") +
        (if (state?.pulse == true) " pulse:true" else "") + (state?.chips?.let { " chips:$it" } ?: "")
    val chips = state?.chips?.split(',')?.mapNotNull { c -> c.split(':').takeIf { it.size == 2 }?.let { it[0] to (it[1] == "1") } }.orEmpty()
    // Reminder: a gentle breathing of the key's colour while a private mode has been on for a while.
    val pulseAlpha = if (state?.pulse == true && live) {
        val t = rememberInfiniteTransition(label = "pulse")
        t.animateFloat(1f, 0.45f, infiniteRepeatable(tween(900), RepeatMode.Reverse), label = "pulseAlpha").value
    } else 1f

    Box(
        modifier = Modifier
            .fillMaxSize()
            .padding(5.dp)
            .scale(scale)
            .semantics { contentDescription = desc }
            .clip(KeyShape)
            .background(bg.copy(alpha = bg.alpha * pulseAlpha))
            .then(if (key.folder != null) Modifier.dashedBorder(KColors.Muted) else Modifier)
            .then(
                when {
                    progress != null -> Modifier.progressRing(progress.first, progress.second, if (tokenColor != null) Color.White else KColors.Content)
                    pending != null -> Modifier.pendingRing(if (pending.slow) KColors.Amber else KColors.Content)
                    else -> Modifier
                },
            )
            .pointerInput(key.id, holdKey) {
                if (holdKey) {
                    // Hold key: down at the touch, up at the release — also when the touch is cancelled or the key leaves.
                    detectTapGestures(onPress = {
                        pressed = true
                        hold?.invoke(true)
                        try { tryAwaitRelease() } finally { pressed = false; hold?.invoke(false) }
                    })
                } else detectTapGestures(
                    onPress = { pressed = true; tryAwaitRelease(); pressed = false },
                    onTap = { tap() },
                    onLongPress = { long() },
                )
            },
        contentAlignment = Alignment.Center,
    ) {
        if (value != null && progress == null) {
            // Live tile: a small icon on top, the value big in the middle, the name below (stacked, never overlapping).
            val valueBase = size * when { value.length <= 4 -> 0.27f; value.length <= 6 -> 0.21f; else -> 0.16f }
            // M33: a long name gets two lines; the value then gets smaller to make room.
            val iconH = iconHeightOf(icon)
            val fit = rememberKeyFit(label, size, labelSpFor(size, small = true), 2, listOf(1f, 0.85f, 0.7f), 0.dp, look = icon to value, topHeight = { s ->
                val vsp = with(density) { (valueBase * s).toSp() }
                iconH(size * 0.15f) + with(density) { (vsp * 1.1f).toPx() }
            })
            val valueSp = with(density) { (valueBase * fit.topScale).toSp() }
            Column(horizontalAlignment = Alignment.CenterHorizontally, modifier = Modifier.padding(6.dp)) {
                if (icon != null) KeyIcon(icon, size * 0.15f, content.copy(alpha = 0.8f))
                Text(
                    value, color = content, fontSize = valueSp, fontWeight = androidx.compose.ui.text.font.FontWeight.SemiBold,
                    maxLines = 1, overflow = TextOverflow.Clip, textAlign = TextAlign.Center, lineHeight = valueSp * 1.1f,
                )
                if (label != null) {
                    Text(
                        label, color = content.copy(alpha = 0.8f), fontSize = fit.labelSp, lineHeight = fit.lineHeight,
                        textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis,
                    )
                }
            }
            state?.badge?.let {
                Text(it, color = Color.White, fontSize = 11.sp, modifier = Modifier.align(Alignment.TopEnd).padding(8.dp))
            }
            return@Box
        }
        if (chips.isNotEmpty() && progress == null) {
            // "What the stream hears": a row of small icons, crossed out when not on the stream.
            Column(horizontalAlignment = Alignment.CenterHorizontally, modifier = Modifier.padding(6.dp)) {
                val chipBase = size * (if (chips.size <= 2) 0.26f else if (chips.size == 3) 0.2f else 0.16f)
                val chipH = iconHeightOf(chips.first().first)
                // M33: a long name gets two lines; the small icons get smaller to make room.
                val fit = rememberKeyFit(label, size, labelSpFor(size, small = true), 2, listOf(1f, 0.8f, 0.65f), 4.dp, look = chips.size, topHeight = { s -> chipH(chipBase * s) })
                androidx.compose.foundation.layout.Row(horizontalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(2.dp)) {
                    val chipSize = chipBase * fit.topScale
                    for ((name, on) in chips) ChipIcon(name, on, chipSize, content)
                }
                if (label != null) {
                    Spacer(Modifier.height(4.dp))
                    Text(label, color = content.copy(alpha = 0.8f), fontSize = fit.labelSp, lineHeight = fit.lineHeight, textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis)
                }
            }
            return@Box
        }
        // While a recipe runs, the step line needs room: smaller icon, one-line label.
        // M33: a name that needs two lines gets room from a smaller icon first, then smaller letters.
        val iconH = iconHeightOf(icon)
        val fit = rememberKeyFit(
            label, size, labelSpFor(size), if (progress != null) 1 else 2,
            if (progress != null) listOf(0.26f) else listOf(0.36f, 0.30f, 0.24f), 2.dp, look = icon, topHeight = { s -> iconH(size * s) },
        )
        val iconSize = size * fit.topScale
        Column(horizontalAlignment = Alignment.CenterHorizontally, modifier = Modifier.padding(6.dp)) {
            if (icon != null) KeyIcon(icon, iconSize, content)
            if (icon != null && label != null) Spacer(Modifier.height(2.dp))
            if (label != null) {
                Text(
                    label, color = content, fontSize = fit.labelSp,
                    textAlign = TextAlign.Center, maxLines = if (progress != null) 1 else 2, overflow = TextOverflow.Ellipsis, lineHeight = fit.lineHeight,
                    modifier = Modifier.semantics { contentDescription = "label:${key.id}:${if (fit.fits) "fits" else "cut"}" },
                )
            }
            val stepText = pending?.text
            if (progress != null) {
                Text(
                    if (stepText != null) "${progress.first}/${progress.second} · $stepText" else "${progress.first}/${progress.second}",
                    color = content.copy(alpha = 0.85f), fontSize = 10.sp, textAlign = TextAlign.Center,
                    maxLines = 1, overflow = TextOverflow.Ellipsis,
                )
            }
        }
        state?.badge?.let {
            Text(it, color = Color.White, fontSize = 11.sp, modifier = Modifier.align(Alignment.TopEnd).padding(8.dp))
        }
    }
}

private fun Modifier.dashedBorder(color: Color) = drawWithContent {
    drawContent()
    val stroke = 1.5.dp.toPx()
    drawRoundRect(
        color = color,
        topLeft = Offset(stroke / 2, stroke / 2),
        size = Size(size.width - stroke, size.height - stroke),
        cornerRadius = CornerRadius(18.dp.toPx()),
        style = Stroke(width = stroke, pathEffect = PathEffect.dashPathEffect(floatArrayOf(10f, 8f))),
    )
}

/** One chip of the stream tile: the icon, faded and crossed out with a red line when it is not on the stream. */
@Composable
private fun ChipIcon(name: String, on: Boolean, size: Dp, color: Color) {
    val red = KColors.Red
    Box(
        Modifier.semantics { contentDescription = "chip:$name:${if (on) 1 else 0}" }.drawWithContent {
            drawContent()
            if (!on) {
                val w = 2.5.dp.toPx()
                drawLine(red, Offset(w, w), Offset(this.size.width - w, this.size.height - w), strokeWidth = w, cap = StrokeCap.Round)
            }
        },
    ) { KeyIcon(name, size, if (on) color else color.copy(alpha = 0.45f)) }
}

/** Recipe progress: a faint full track plus an arc that fills step by step (step/steps). */
@Composable
private fun Modifier.progressRing(step: Int, steps: Int, color: Color): Modifier {
    val target = (step.coerceIn(0, steps) - 0.5f).coerceAtLeast(0.15f) / steps
    val sweep by animateFloatAsState(target * 360f, tween(250), label = "sweep")
    return drawWithContent {
        drawContent()
        val stroke = 4.dp.toPx()
        val inset = stroke
        val tl = Offset(inset, inset)
        val sz = Size(size.width - 2 * inset, size.height - 2 * inset)
        drawArc(color = color.copy(alpha = 0.2f), startAngle = -90f, sweepAngle = 360f, useCenter = false, topLeft = tl, size = sz, style = Stroke(width = stroke))
        drawArc(color = color, startAngle = -90f, sweepAngle = sweep, useCenter = false, topLeft = tl, size = sz, style = Stroke(width = stroke, cap = StrokeCap.Round))
    }
}

/** Thin rotating arc around the key while waiting for the agent ("sending" state). */
@Composable
private fun Modifier.pendingRing(color: Color): Modifier {
    val t = rememberInfiniteTransition(label = "ring")
    val angle by t.animateFloat(0f, 360f, infiniteRepeatable(tween(900, easing = LinearEasing), RepeatMode.Restart), label = "angle")
    return drawWithContent {
        drawContent()
        val stroke = 3.dp.toPx()
        val inset = stroke
        drawArc(
            color = color, startAngle = angle, sweepAngle = 100f, useCenter = false,
            topLeft = Offset(inset, inset), size = Size(size.width - 2 * inset, size.height - 2 * inset),
            style = Stroke(width = stroke),
        )
    }
}


/** A Material Symbols icon by name, or a custom picture ("img:<sha256>", loaded from the PC). */
@Composable
fun KeyIcon(icon: String, size: Dp, color: Color, modifier: Modifier = Modifier) {
    if (KeyImages.hashOf(icon) != null) {
        val image = rememberKeyImage(icon)
        if (image != null) {
            androidx.compose.foundation.Image(
                image, contentDescription = null,
                modifier = modifier.size(size * 1.25f).clip(RoundedCornerShape(8.dp)),
                contentScale = androidx.compose.ui.layout.ContentScale.Crop,
            )
        } else Spacer(modifier.size(size * 1.25f))
        return
    }
    val sp = with(LocalDensity.current) { size.toSp() }
    Text(icon, fontFamily = Symbols, fontSize = sp, color = color, maxLines = 1, modifier = modifier)
}
