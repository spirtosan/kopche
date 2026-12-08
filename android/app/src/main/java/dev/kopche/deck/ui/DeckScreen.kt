package dev.kopche.deck.ui

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.compositeOver
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.ui.composed
import dev.kopche.deck.state.FullScreenSwipe
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.min
import androidx.compose.ui.unit.sp
import dev.kopche.deck.R
import dev.kopche.deck.protocol.Grid
import dev.kopche.deck.protocol.LayoutKey
import dev.kopche.deck.state.Conn
import dev.kopche.deck.state.DeckState
import dev.kopche.deck.state.SwipeTabs
import dev.kopche.deck.state.TabLimit
import kotlinx.coroutines.launch

@OptIn(ExperimentalFoundationApi::class)
@Composable
fun DeckScreen(
    state: DeckState,
    onPress: (LayoutKey, Boolean, android.view.View?) -> Unit,
    onHold: (LayoutKey, Boolean) -> Unit = { _, _ -> },
    onSelectProfile: (String) -> Unit,
    onSelectPage: (Int) -> Unit,
    onOpenSettings: () -> Unit,
    /** Show "Hold for Settings" next to the gear (until Settings opens once on this phone). */
    settingsHint: Boolean = false,
    edit: EditCallbacks? = null,
    /** M22: "Connected over Wi-Fi…" note (null = not shown). */
    usbNote: UsbNoteCallbacks? = null,
    /** M27: what the chat tab shows. */
    chat: dev.kopche.deck.state.ChatState = dev.kopche.deck.state.ChatState(),
    /** M28: swiping past a tab's first/last page opens the previous/next tab at the top (phone setting). */
    swipeTabs: Boolean = true,
    onSwipeTab: (String, Int) -> Unit = { id, page -> onSelectProfile(id); onSelectPage(page) },
    /** M31: full screen is on now. */
    fullScreen: Boolean = false,
    /** M31: swipe up / down on the keys switches full screen (never on the chat tab: it scrolls up and down). */
    fullScreenSwipe: Boolean = false,
    /** M31: the small full-screen button next to the gear. */
    fullScreenButton: Boolean = false,
    /** M31: (wanted state, "swipe" / "button"). */
    onFullScreen: (Boolean, String) -> Unit = { _, _ -> },
) {
    val view = LocalView.current
    Column(Modifier.fillMaxSize().background(KColors.Background).systemBarsPadding()) {
        TopBar(state, onSelectProfile, onOpenSettings, settingsHint,
            fullScreenButton = if (fullScreenButton) ({ onFullScreen(!fullScreen, "button") }) else null, fullScreen = fullScreen)
        if (usbNote != null && edit == null) UsbNoteBar(usbNote)
        val chatTab = state.profile?.isChat == true
        // A chat tab has no keys: "Add" is not offered there.
        if (edit != null) EditBanner(edit.moving != null, if (chatTab) null else edit.onAdd, edit.onCancelMove, edit.onDone, edit.copied, edit.onPaste, edit.onCancelCopy, edit.onTabs)

        val layout = state.layout
        val profile = state.profile
        Box(
            Modifier.weight(1f).fillMaxWidth()
                .fullScreenSwipe(fullScreenSwipe && !chatTab && layout != null) { on -> onFullScreen(on, "swipe") },
            contentAlignment = Alignment.Center,
        ) {
            when {
                layout == null || profile == null -> Text(stringResource(R.string.waiting_layout), color = KColors.Muted)
                state.location?.folderId != null && !profile.isChat -> KeyGrid(state.visibleKeys, layout.grid, state, view, onPress, onHold, edit)
                else -> {
                    // M28: one row of pages through the tabs at the top (or only this tab's pages when swiping
                    // between tabs is off). Moving to a page of another tab opens that tab once the swipe settles.
                    val maxTabs = TabLimit.max(LocalConfiguration.current.screenWidthDp)
                    val tabs = if (swipeTabs) TabLimit.visible(layout.profiles, layout.profilesShown, profile, maxTabs) else listOf(profile)
                    val slots = remember(tabs) { SwipeTabs.slots(tabs) }
                    val target = SwipeTabs.indexOf(slots, profile.id, state.location?.pageIndex ?: 0)
                    val pager = rememberPagerState(initialPage = target) { slots.size }
                    val nowSlots by rememberUpdatedState(slots)
                    val nowProfile by rememberUpdatedState(profile.id)
                    LaunchedEffect(target, slots) { if (pager.currentPage != target) pager.scrollToPage(target) }
                    LaunchedEffect(pager) {
                        snapshotFlow { pager.settledPage }.collect { i ->
                            val s = nowSlots.getOrNull(i) ?: return@collect
                            if (s.profile.id != nowProfile) onSwipeTab(s.profile.id, s.page) else onSelectPage(s.page)
                        }
                    }
                    HorizontalPager(pager, Modifier.fillMaxSize().semantics { contentDescription = "pager:${slots.getOrNull(pager.settledPage)?.key}" },
                        key = { slots[it].key }) { i ->
                        val s = slots[i]
                        if (s.profile.isChat) ChatView(chat, editing = edit != null)
                        else KeyGrid(s.profile.pages[s.page].keys, layout.grid, state, view, onPress, onHold, edit)
                    }
                }
            }
            ErrorToast(state, Modifier.align(Alignment.BottomCenter))
        }

        val pages = state.profile?.pages?.size ?: 0
        if (pages > 1 && state.location?.folderId == null && !chatTab) PageDots(pages, state.location?.pageIndex ?: 0)
    }
}

@Composable
private fun KeyGrid(
    keys: List<LayoutKey>,
    grid: Grid,
    state: DeckState,
    view: android.view.View,
    onPress: (LayoutKey, Boolean, android.view.View?) -> Unit,
    onHold: (LayoutKey, Boolean) -> Unit = { _, _ -> },
    edit: EditCallbacks? = null,
) {
    BoxWithConstraints(Modifier.fillMaxSize().padding(8.dp), contentAlignment = Alignment.Center) {
        val cell = min(maxWidth / grid.cols, maxHeight / grid.rows)
        androidx.compose.runtime.SideEffect { DeckMetrics.keySize = cell } // M33: the key form's preview uses this size
        Box(Modifier.size(cell * grid.cols, cell * grid.rows)) {
            if (edit != null) {
                // Empty cells: add a key here (or drop the key being moved).
                val used = keys.map { it.pos.col to it.pos.row }.toSet()
                for (row in 0 until grid.rows) for (col in 0 until grid.cols) if ((col to row) !in used) {
                    Box(Modifier.offset(cell * col, cell * row).size(cell)) {
                        AddCell(col, row) { if (edit.moving != null) edit.onMoveTo(null) else edit.onAdd() }
                    }
                }
            }
            for (k in keys) {
                Box(Modifier.offset(cell * k.pos.col, cell * k.pos.row).size(cell).then(
                    if (edit?.moving == k.id) Modifier.border(3.dp, KColors.Amber, RoundedCornerShape(20.dp)) else Modifier,
                )) {
                    KeyView(
                        key = k,
                        state = state.keys[k.id],
                        pending = state.pending[k.id],
                        error = state.errors[k.id],
                        live = state.live || k.isBack == true || k.folder != null,
                        size = cell,
                        onTap = {
                            when {
                                edit == null || k.isBack == true -> onPress(k, false, view)
                                edit.moving != null -> edit.onMoveTo(k.id)
                                else -> edit.onEdit(k)
                            }
                        },
                        onLong = { if (edit == null) onPress(k, true, view) else if (k.isBack != true) edit.onStartMove(k) },
                        onHold = if (edit == null && k.hold == true) { down -> onHold(k, down) } else null,
                    )
                }
            }
        }
    }
}

/** M22: what the "Connected over Wi-Fi" note can do. */
class UsbNoteCallbacks(val onHow: () -> Unit, val onNever: () -> Unit, val onClose: () -> Unit)

@Composable
private fun UsbNoteBar(note: UsbNoteCallbacks) {
    // Wi-Fi is fine: the note goes away by itself after a while.
    LaunchedEffect(Unit) { kotlinx.coroutines.delay(20_000); note.onClose() }
    Row(
        Modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 2.dp)
            .clip(RoundedCornerShape(10.dp))
            .background(KColors.Surface)
            .semantics { contentDescription = "note:usb" }
            .padding(start = 12.dp, end = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text("usb", fontFamily = Symbols, fontSize = 16.sp, color = KColors.Muted)
        Spacer(Modifier.width(8.dp))
        Text(stringResource(R.string.usb_note), color = KColors.Content, fontSize = 12.sp, maxLines = 2, modifier = Modifier.weight(1f))
        androidx.compose.material3.TextButton(onClick = note.onHow, modifier = Modifier.semantics { contentDescription = "note:usb:how" }) {
            Text(stringResource(R.string.usb_note_how), color = KColors.Amber, fontSize = 12.sp)
        }
        androidx.compose.material3.TextButton(onClick = note.onNever, modifier = Modifier.semantics { contentDescription = "note:usb:never" }) {
            Text(stringResource(R.string.usb_note_never), color = KColors.Muted, fontSize = 12.sp)
        }
    }
}

@Composable
private fun SettingsHintPill(flashes: Int) {
    val shake = remember { Animatable(0f) }
    val glow = remember { Animatable(0f) }
    LaunchedEffect(flashes) {
        if (flashes == 0) return@LaunchedEffect
        launch { glow.snapTo(1f); glow.animateTo(0f, tween(700)) }
        for (x in listOf(-6f, 6f, -4f, 4f, -2f, 0f)) shake.animateTo(x, tween(45))
    }
    Row(
        Modifier
            .padding(end = 4.dp)
            .offset { IntOffset(shake.value.dp.roundToPx(), 0) }
            .clip(RoundedCornerShape(10.dp))
            .background(lerp(KColors.Surface, KColors.Amber.copy(alpha = 0.45f).compositeOver(KColors.Surface), glow.value))
            .semantics { contentDescription = "hint:settings flashes:$flashes" }
            .padding(horizontal = 8.dp, vertical = 3.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text("touch_app", fontFamily = Symbols, fontSize = 15.sp, color = KColors.Amber)
        Spacer(Modifier.width(4.dp))
        Text(stringResource(R.string.hint_hold_settings), color = KColors.Content, fontSize = 12.sp, maxLines = 1)
    }
}

@Composable
private fun TopBar(
    state: DeckState, onSelectProfile: (String) -> Unit, onOpenSettings: () -> Unit, settingsHint: Boolean,
    fullScreenButton: (() -> Unit)? = null, fullScreen: Boolean = false,
) {
    val c = state.connection
    val (dot, text) = when (c.state) {
        Conn.CONNECTED -> KColors.Green to stringResource(R.string.status_connected, c.agentName ?: c.host)
        Conn.CONNECTING -> KColors.Amber to stringResource(R.string.status_connecting, c.host)
        Conn.REJECTED -> KColors.Red to stringResource(R.string.status_rejected, c.rejectReason ?: "")
        else -> KColors.Red to stringResource(R.string.status_disconnected)
    }
    Row(
        Modifier.fillMaxWidth().height(44.dp).padding(horizontal = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        val all = state.layout?.profiles.orEmpty()
        // Tabs chosen for this screen, as many as fit this width (M27: 3 on an upright phone, up to 6 when wide); a
        // hidden profile opened by a recipe shows as an extra tab.
        val maxTabs = TabLimit.max(LocalConfiguration.current.screenWidthDp)
        val profiles = TabLimit.visible(all, state.layout?.profilesShown, state.profile, maxTabs)
        if (profiles.size > 1 && state.live) {
            Row(Modifier.weight(1f), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                profiles.forEach { p ->
                    val selected = p.id == state.profile?.id
                    Box(
                        Modifier
                            .clip(RoundedCornerShape(10.dp))
                            .background(if (selected) KColors.Surface else Color.Transparent)
                            .pointerInput(p.id) { detectTapGestures(onTap = { onSelectProfile(p.id) }) }
                            .semantics { contentDescription = "profile:${p.id}" }
                            .padding(horizontal = 12.dp, vertical = 6.dp),
                    ) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            p.icon?.let { Text(it, fontFamily = Symbols, fontSize = 18.sp, color = if (selected) KColors.Amber else KColors.Muted) }
                            Spacer(Modifier.width(6.dp))
                            Text(p.name, color = if (selected) KColors.Content else KColors.Muted, fontSize = 14.sp)
                        }
                    }
                }
            }
        } else if (c.state == Conn.CONNECTED) {
            Text(text, color = KColors.Muted, fontSize = 13.sp, maxLines = 1, modifier = Modifier.weight(1f))
        } else {
            Spacer(Modifier.weight(1f)) // the banner below shows the status text
        }
        val transport = if (c.transport == "usb") stringResource(R.string.transport_usb) else stringResource(R.string.transport_wifi)
        // "Hold for Settings" (until Settings opens once on this phone): in the bar, so it never covers a key. It
        // takes the USB / Wi-Fi label's place while it shows. A quick tap on the gear shakes it.
        var flashes by remember { mutableIntStateOf(0) }
        if (settingsHint) SettingsHintPill(flashes)
        else if (c.state == Conn.CONNECTED) Text(transport, color = KColors.Muted, fontSize = 12.sp, modifier = Modifier.padding(end = 8.dp))
        // M31: full screen on / off in one tap. Kopche's own bar stays in full screen, so this is always in reach.
        val nowFsButton by rememberUpdatedState(fullScreenButton)
        if (fullScreenButton != null) Box(
            Modifier
                .size(36.dp)
                .clip(CircleShape)
                .semantics { contentDescription = "fullscreen:${if (fullScreen) "on" else "off"}" }
                .pointerInput(Unit) { detectTapGestures(onTap = { nowFsButton?.invoke() }) },
            contentAlignment = Alignment.Center,
        ) {
            Text(if (fullScreen) "fullscreen_exit" else "fullscreen", fontFamily = Symbols, fontSize = 24.sp, color = KColors.Muted)
        }
        // Settings gear with the connection dot as its hole (green / amber / red). Long-press opens settings (a stray
        // tap never leaves the deck). One button only: a second dot nearby was easy to mistake for it.
        val hintNow by rememberUpdatedState(settingsHint)
        Box(
            Modifier
                .size(40.dp)
                .semantics { contentDescription = "status:${c.state.name.lowercase()}" }
                .pointerInput(Unit) { detectTapGestures(onTap = { if (hintNow) flashes++ }, onLongPress = { onOpenSettings() }) },
            contentAlignment = Alignment.Center,
        ) {
            Text("settings", fontFamily = Symbols, fontSize = 30.sp, color = KColors.Muted)
            Box(Modifier.size(9.dp).clip(CircleShape).background(dot))
        }
    }
    if (c.state != Conn.CONNECTED || state.layout == null) {
        Text(
            text, color = KColors.Content, fontSize = 13.sp,
            modifier = Modifier.fillMaxWidth().background(KColors.GreySurface).padding(horizontal = 16.dp, vertical = 6.dp),
        )
    }
}

@Composable
private fun PageDots(count: Int, current: Int) {
    Row(Modifier.fillMaxWidth().height(24.dp), horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically) {
        repeat(count) { i ->
            Box(Modifier.padding(4.dp).size(if (i == current) 8.dp else 6.dp).clip(CircleShape)
                .background(if (i == current) KColors.Content else KColors.Muted))
        }
    }
}

@Composable
private fun ErrorToast(state: DeckState, modifier: Modifier) {
    val err = state.errors.values.maxByOrNull { it.until } ?: return
    val text = err.error.step?.let { stringResource(R.string.error_step, it, err.error.message) } ?: err.error.message
    Text(
        text, color = Color.White, fontSize = 14.sp,
        modifier = modifier.padding(16.dp).clip(RoundedCornerShape(12.dp)).background(KColors.Red).padding(horizontal = 16.dp, vertical = 10.dp),
    )
}

/** Edit mode hooks (M7). [moving] = the key being moved; the next tapped cell is where it goes. */
class EditCallbacks(
    val moving: String?,
    val onEdit: (LayoutKey) -> Unit,
    val onAdd: () -> Unit,
    val onStartMove: (LayoutKey) -> Unit,
    val onMoveTo: (String?) -> Unit,
    val onCancelMove: () -> Unit,
    val onDone: () -> Unit,
    /** M13: the name of the copied key (null = nothing copied); Paste puts a copy on the page on screen. */
    val copied: String? = null,
    val onPaste: () -> Unit = {},
    val onCancelCopy: () -> Unit = {},
    /** M13: open "Tabs and pages". */
    val onTabs: () -> Unit = {},
)

/**
 * M31: swipe up / down on the keys = full screen on / off ([FullScreenSwipe] has the rules). Watches the touch before
 * the keys and the pager do; once the move is clearly up or down it takes the touch, so the key under the finger is not
 * pressed (a hold key is let go) and the pages don't move. Switches at most once per touch.
 */
private fun Modifier.fullScreenSwipe(enabled: Boolean, onSwipe: (Boolean) -> Unit): Modifier = composed {
    val nowEnabled by rememberUpdatedState(enabled)
    val nowOnSwipe by rememberUpdatedState(onSwipe)
    pointerInput(Unit) {
        awaitEachGesture {
            val down = awaitFirstDown(requireUnconsumed = false, pass = PointerEventPass.Initial)
            if (!nowEnabled || !FullScreenSwipe.startsInMiddle(down.position.y, size.height.toFloat())) return@awaitEachGesture
            val slop = viewConfiguration.touchSlop
            val distance = 64.dp.toPx()
            var claimed = false
            var switched = false
            while (true) {
                val e = awaitPointerEvent(PointerEventPass.Initial)
                if (e.changes.size > 1) break // two fingers: not this gesture
                val c = e.changes.firstOrNull { it.id == down.id } ?: break
                if (!c.pressed) break
                val d = c.position - down.position
                if (!claimed) when (FullScreenSwipe.claim(d.x, d.y, slop)) {
                    FullScreenSwipe.Claim.VERTICAL -> claimed = true
                    FullScreenSwipe.Claim.NOT_MINE -> break
                    FullScreenSwipe.Claim.UNDECIDED -> {}
                }
                if (claimed) {
                    c.consume()
                    if (!switched) FullScreenSwipe.result(d.y, distance)?.let { switched = true; nowOnSwipe(it) }
                }
            }
        }
    }
}
