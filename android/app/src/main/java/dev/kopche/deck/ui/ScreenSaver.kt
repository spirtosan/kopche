package dev.kopche.deck.ui

import android.view.WindowManager
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.activity.compose.LocalActivity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.kopche.deck.state.DeckState
import kotlinx.coroutines.delay
import java.text.DateFormat
import java.util.Date
import kotlin.random.Random

/** Idle screen settings (kept on the phone, like vibration and sounds). docs/ux.md §7. */
data class ScreenSettings(
    /** Minutes without a touch before the deck goes dark; 0 = never. */
    val offMinutes: Int = 5,
    /** A dim clock on the dark screen (moves every minute, burn-in care). */
    val clock: Boolean = true,
    /** Wake by itself when a key turns red (REC, LIVE, mic muted …). */
    val wakeOnRed: Boolean = true,
    /** Wake by itself when an action fails. */
    val wakeOnError: Boolean = true,
    /** Shift the keys by up to 2 px every 3 minutes (OLED burn-in care). */
    val burnIn: Boolean = true,
    /** M28: swipe left/right past a tab's pages to open the next / previous tab at the top. */
    val swipeTabs: Boolean = true,
) {
    companion object { val MINUTES = listOf(0, 1, 2, 5, 10, 30) }
}

/** Keys whose current look is red (from the PC's state; the deck never decides this itself). */
fun DeckState.redKeys(): Set<String> {
    val l = layout ?: return emptySet()
    val defs = l.profiles.flatMap { p -> p.pages.flatMap { it.keys } + p.folders.orEmpty().flatMap { it.keys } }.associateBy { it.id }
    return keys.filter { (id, st) -> st.look != null && defs[id]?.looks?.get(st.look)?.color == "red" }.keys
}

/**
 * Fake screen-off around the deck: after [ScreenSettings.offMinutes] without a touch the screen goes black at minimum
 * brightness (a real screen-off would stop touch). The first touch only wakes — it never reaches a key.
 * [dimRequests] changes = go dark now (debug builds: `kopche://screen-off`, for the e2e test).
 */
@Composable
fun ScreenSaver(settings: ScreenSettings, state: DeckState, dimRequests: Int, fullScreen: Boolean = false, content: @Composable () -> Unit) {
    var lastTouch by remember { mutableLongStateOf(System.currentTimeMillis()) }
    var dark by remember { mutableStateOf(false) }
    val wake = { dark = false; lastTouch = System.currentTimeMillis() }

    // Go dark after the idle time (restarts on every touch).
    LaunchedEffect(lastTouch, settings.offMinutes, dark) {
        if (dark || settings.offMinutes <= 0) return@LaunchedEffect
        delay(settings.offMinutes * 60_000L - (System.currentTimeMillis() - lastTouch).coerceAtLeast(0))
        dark = true
    }
    LaunchedEffect(dimRequests) { if (dimRequests > 0) dark = true }

    // Wake on events: a key that turns red, a new error.
    val red = state.redKeys()
    var seenRed by remember { mutableStateOf(red) }
    LaunchedEffect(red) {
        if (settings.wakeOnRed && dark && (red - seenRed).isNotEmpty()) wake()
        seenRed = red
    }
    val errors = state.errors.keys
    var seenErrors by remember { mutableStateOf(errors) }
    LaunchedEffect(errors) {
        if (settings.wakeOnError && dark && (errors - seenErrors).isNotEmpty()) wake()
        seenErrors = errors
    }

    // Minimum brightness while dark (only this window; the phone's own setting is untouched).
    val activity = LocalActivity.current
    LaunchedEffect(dark, fullScreen) {
        val w = activity?.window ?: return@LaunchedEffect
        w.attributes = w.attributes.apply {
            screenBrightness = if (dark) 0.01f else WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE
        }
        // The bright status bar would stay on a dark screen (burn-in): hide the bars while dark.
        val bars = WindowCompat.getInsetsController(w, w.decorView)
        if (dark || fullScreen) { // full screen (dedicated deck) keeps them hidden when awake too
            bars.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            bars.hide(WindowInsetsCompat.Type.systemBars())
        } else bars.show(WindowInsetsCompat.Type.systemBars())
    }

    // Burn-in care: the whole deck moves by up to 2 px every 3 minutes.
    var shift by remember { mutableStateOf(IntOffset.Zero) }
    LaunchedEffect(settings.burnIn) {
        if (!settings.burnIn) { shift = IntOffset.Zero; return@LaunchedEffect }
        while (true) { delay(3 * 60_000L); shift = IntOffset(Random.nextInt(-2, 3), Random.nextInt(-2, 3)) }
    }

    Box(
        Modifier.fillMaxSize().pointerInput(Unit) {
            // Every touch restarts the idle time; it is only watched here, the keys still get it.
            awaitPointerEventScope { while (true) { awaitPointerEvent(PointerEventPass.Initial); lastTouch = System.currentTimeMillis() } }
        },
    ) {
        Box(Modifier.fillMaxSize().offset { shift }) { content() }
        if (dark) DarkOverlay(settings.clock, onWake = wake)
    }
}

@Composable
private fun DarkOverlay(clock: Boolean, onWake: () -> Unit) {
    BoxWithConstraints(
        Modifier.fillMaxSize().background(Color.Black)
            .semantics { contentDescription = "screen-off" }
            .pointerInput(Unit) {
                // Swallow the whole touch; wake when the finger lifts, so nothing underneath gets the tap.
                awaitPointerEventScope {
                    while (true) {
                        val e = awaitPointerEvent()
                        e.changes.forEach { it.consume() }
                        if (e.changes.none { it.pressed }) onWake()
                    }
                }
            },
    ) {
        if (!clock) return@BoxWithConstraints
        var now by remember { mutableStateOf(Date()) }
        var spot by remember { mutableStateOf(Random.nextFloat() to Random.nextFloat()) }
        LaunchedEffect(Unit) {
            while (true) { delay(60_000L - System.currentTimeMillis() % 60_000L); now = Date(); spot = Random.nextFloat() to Random.nextFloat() }
        }
        Text(
            DateFormat.getTimeInstance(DateFormat.SHORT).format(now),
            color = Color(0x40FFFFFF), fontSize = 40.sp,
            modifier = Modifier.offset(x = (maxWidth - 140.dp) * spot.first, y = (maxHeight - 60.dp) * spot.second),
        )
    }
}
