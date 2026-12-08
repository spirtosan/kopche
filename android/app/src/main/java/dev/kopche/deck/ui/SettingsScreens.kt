package dev.kopche.deck.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import kotlin.math.roundToInt
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import dev.kopche.deck.BuildConfig
import dev.kopche.deck.R
import dev.kopche.deck.DeckViewModel
import dev.kopche.deck.feedback.FeedbackSettings
import dev.kopche.deck.feedback.Strength
import dev.kopche.deck.log.KLog
import dev.kopche.deck.net.FoundAgent
import dev.kopche.deck.protocol.Grid
import dev.kopche.deck.protocol.Layout
import dev.kopche.deck.state.DeckState
import dev.kopche.deck.state.TabLimit
import kotlinx.coroutines.delay

@OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class)
@Composable
fun SettingsDialog(
    settings: FeedbackSettings,
    screen: ScreenSettings,
    onScreen: (ScreenSettings) -> Unit,
    dedicated: DeckViewModel.Dedicated,
    onDedicated: (DeckViewModel.Dedicated) -> Unit,
    onReliable: () -> Unit,
    onEdit: () -> Unit,
    onObsScenes: (() -> Unit)?,
    onRestorePoint: (() -> Unit)? = null,
    obsDot: Boolean = false,
    layout: Layout?,
    autoProfile: Boolean?,
    autoProfileBack: Boolean?,
    onDeviceSettings: (Grid?, String?, List<String>?, Boolean?, Boolean?) -> Unit,
    agentInfo: String,
    onChange: (FeedbackSettings) -> Unit,
    onDiagnostics: () -> Unit,
    onForgetPc: () -> Unit,
    onClose: () -> Unit,
) {
    Dialog(onDismissRequest = onClose) {
        Column(
            Modifier.background(KColors.Surface, RoundedCornerShape(20.dp)).verticalScroll(rememberScrollState()).padding(20.dp)
                .semantics { contentDescription = "settings" },
        ) {
            Text(stringResource(R.string.settings_title), color = KColors.Content, fontSize = 20.sp)
            Spacer(Modifier.height(4.dp))
            Text(agentInfo, color = KColors.Muted, fontSize = 12.sp)
            if (layout != null) {
                Button(onClick = onEdit, modifier = Modifier.fillMaxWidth().padding(top = 8.dp).semantics { contentDescription = "settings:edit" }) {
                    Text("edit", fontFamily = Symbols, fontSize = 18.sp)
                    Spacer(Modifier.width(8.dp))
                    Text(stringResource(R.string.settings_edit))
                }
            }
            if (onObsScenes != null) {
                TextButton(onClick = onObsScenes, modifier = Modifier.fillMaxWidth().semantics { contentDescription = "settings:obs" }) {
                    Text("videocam", fontFamily = Symbols, fontSize = 18.sp)
                    Spacer(Modifier.width(8.dp))
                    Text(stringResource(R.string.obs_title))
                    if (obsDot) {
                        Spacer(Modifier.width(8.dp))
                        Box(Modifier.size(9.dp).background(KColors.Amber, CircleShape).semantics { contentDescription = "obs:needs-setup" })
                    }
                }
            }
            if (layout != null && onRestorePoint != null) {
                TextButton(onClick = onRestorePoint, modifier = Modifier.fillMaxWidth().semantics { contentDescription = "settings:restore-point" }) {
                    Text("history", fontFamily = Symbols, fontSize = 18.sp)
                    Spacer(Modifier.width(8.dp))
                    Text(stringResource(R.string.restore_save))
                }
            }
            Spacer(Modifier.height(12.dp))
            ToggleRow(stringResource(R.string.settings_haptics), settings.haptics) { onChange(settings.copy(haptics = it)) }
            if (settings.haptics) {
                Text(stringResource(R.string.settings_strength), color = KColors.Muted, fontSize = 13.sp)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf(Strength.LOW to R.string.strength_low, Strength.MEDIUM to R.string.strength_medium, Strength.HIGH to R.string.strength_high)
                        .forEach { (s, label) ->
                            FilterChip(selected = settings.strength == s, onClick = { onChange(settings.copy(strength = s)) }, label = { Text(stringResource(label)) })
                        }
                }
            }
            ToggleRow(stringResource(R.string.settings_sounds), settings.sounds) { onChange(settings.copy(sounds = it)) }
            // Always shown (greyed while Sounds is off) so it can't be missed; a round handle + percent make it read as a slider.
            var volume by remember(settings.soundVolume) { mutableFloatStateOf(settings.soundVolume) }
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                Text(stringResource(R.string.settings_volume), color = KColors.Muted, fontSize = 13.sp, modifier = Modifier.weight(1f))
                Text("${(volume * 100).roundToInt()} %", color = if (settings.sounds) KColors.Content else KColors.Muted, fontSize = 13.sp)
            }
            Slider(
                value = volume, onValueChange = { volume = it }, valueRange = 0.1f..1f, enabled = settings.sounds,
                onValueChangeFinished = { onChange(settings.copy(soundVolume = volume)) },
                thumb = {
                    Box(Modifier.size(22.dp).background(if (settings.sounds) KColors.Content else KColors.Muted, CircleShape))
                },
                modifier = Modifier.semantics { contentDescription = "volume:${if (settings.sounds) "on" else "off"}" },
            )
            ToggleRow(stringResource(R.string.settings_silent_mode), settings.silentInSilentMode) { onChange(settings.copy(silentInSilentMode = it)) }
            if (layout != null) ScreenSection(layout, autoProfile, autoProfileBack, onDeviceSettings)
            if (layout != null && layout.profiles.size > 1)
                ToggleRow(stringResource(R.string.settings_swipe_tabs), screen.swipeTabs, "swipe-tabs") { onScreen(screen.copy(swipeTabs = it)) }
            IdleSection(screen, onScreen)
            HorizontalDivider(Modifier.padding(vertical = 8.dp), color = KColors.GreySurface)
            Text(stringResource(R.string.settings_dedicated), color = KColors.Content, fontSize = 16.sp)
            ToggleRow(stringResource(R.string.settings_start_on_boot), dedicated.startOnBoot, "dedicated-boot") { onDedicated(dedicated.copy(startOnBoot = it)) }
            ToggleRow(stringResource(R.string.settings_full_screen), dedicated.fullScreen, "dedicated-full") { onDedicated(dedicated.copy(fullScreen = it)) }
            ToggleRow(stringResource(R.string.settings_full_screen_swipe), dedicated.fullScreenSwipe, "full-swipe") { onDedicated(dedicated.copy(fullScreenSwipe = it)) }
            ToggleRow(stringResource(R.string.settings_full_screen_button), dedicated.fullScreenButton, "full-button") { onDedicated(dedicated.copy(fullScreenButton = it)) }
            TextButton(onClick = onReliable, modifier = Modifier.semantics { contentDescription = "settings:reliable" }) { Text(stringResource(R.string.settings_reliable)) }
            HorizontalDivider(Modifier.padding(vertical = 8.dp), color = KColors.GreySurface)
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                TextButton(onClick = onDiagnostics, modifier = Modifier.semantics { contentDescription = "settings:diagnostics" }) { Text(stringResource(R.string.settings_diagnostics)) }
                TextButton(onClick = onForgetPc) { Text(stringResource(R.string.settings_forget), color = KColors.Red) }
            }
            TextButton(onClick = onClose, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.settings_close)) }
        }
    }
}

/** Fake screen-off when idle, wake rules, burn-in care (kept on the phone). */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun IdleSection(s: ScreenSettings, set: (ScreenSettings) -> Unit) {
    HorizontalDivider(Modifier.padding(vertical = 8.dp), color = KColors.GreySurface)
    Text(stringResource(R.string.settings_idle), color = KColors.Content, fontSize = 16.sp)
    Text(stringResource(R.string.settings_idle_hint), color = KColors.Muted, fontSize = 12.sp)
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        ScreenSettings.MINUTES.forEach { m ->
            FilterChip(
                selected = s.offMinutes == m, onClick = { set(s.copy(offMinutes = m)) },
                label = { Text(if (m == 0) stringResource(R.string.idle_never) else stringResource(R.string.idle_minutes, m)) },
                modifier = Modifier.semantics { contentDescription = "idle:$m" },
            )
        }
    }
    if (s.offMinutes > 0) {
        ToggleRow(stringResource(R.string.settings_idle_clock), s.clock) { set(s.copy(clock = it)) }
        ToggleRow(stringResource(R.string.settings_wake_red), s.wakeOnRed) { set(s.copy(wakeOnRed = it)) }
        ToggleRow(stringResource(R.string.settings_wake_error), s.wakeOnError) { set(s.copy(wakeOnError = it)) }
    }
    ToggleRow(stringResource(R.string.settings_burn_in), s.burnIn) { set(s.copy(burnIn = it)) }
}

/** Grid, orientation and tabs for this screen: each change goes to the PC, which answers with the new layout. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ScreenSection(layout: Layout, autoProfile: Boolean?, autoProfileBack: Boolean?, send: (Grid?, String?, List<String>?, Boolean?, Boolean?) -> Unit) {
    HorizontalDivider(Modifier.padding(vertical = 8.dp), color = KColors.GreySurface)
    Text(stringResource(R.string.settings_screen), color = KColors.Content, fontSize = 16.sp)
    val g = layout.grid
    Stepper(stringResource(R.string.settings_columns), "cols", g.cols) { send(Grid(it, g.rows), null, null, null, null) }
    Stepper(stringResource(R.string.settings_rows), "rows", g.rows) { send(Grid(g.cols, it), null, null, null, null) }
    Text(stringResource(R.string.settings_orientation), color = KColors.Muted, fontSize = 13.sp)
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        listOf("auto" to R.string.orientation_auto, "portrait" to R.string.orientation_portrait, "landscape" to R.string.orientation_landscape)
            .forEach { (o, label) ->
                FilterChip(
                    selected = layout.orientation == o, onClick = { if (layout.orientation != o) send(null, o, null, null, null) },
                    label = { Text(stringResource(label)) }, modifier = Modifier.semantics { contentDescription = "orientation:$o" },
                )
            }
    }
    if (layout.profiles.size > 1) {
        // M27: as many as fit this screen's width (3 on an upright phone, up to 6 sideways or on a tablet).
        val maxTabs = TabLimit.max(LocalConfiguration.current.screenWidthDp)
        val shown = TabLimit.chosen(layout.profiles, layout.profilesShown, maxTabs)
        Text(stringResource(R.string.settings_profiles, maxTabs), color = KColors.Muted, fontSize = 13.sp)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) { // wraps instead of cutting off a chip
            layout.profiles.forEach { p ->
                val on = p.id in shown
                FilterChip(
                    selected = on,
                    onClick = {
                        when {
                            on && shown.size > 1 -> send(null, null, shown - p.id, null, null)
                            !on && shown.size < maxTabs -> send(null, null, shown + p.id, null, null)
                        }
                    },
                    // Green with a check = shown at the top; grey = hidden. Always tappable-looking: a tap that is not
                    // allowed (last tab, or already as many as fit) simply does nothing.
                    leadingIcon = { Text(if (on) "check" else "visibility_off", fontFamily = Symbols, fontSize = 18.sp) },
                    colors = FilterChipDefaults.filterChipColors(
                        containerColor = KColors.GreySurface, labelColor = KColors.Muted, iconColor = KColors.Muted,
                        selectedContainerColor = KColors.Green, selectedLabelColor = Color.White, selectedLeadingIconColor = Color.White,
                    ),
                    border = null,
                    label = { Text(p.name) }, modifier = Modifier.semantics { contentDescription = "tab:${p.id}:${if (on) "shown" else "hidden"}" },
                )
            }
        }
    }
    if (autoProfile != null) {
        // Three ways: don't follow; follow and stay; follow and go back to the first tab when the app leaves the front.
        Text(stringResource(R.string.settings_auto_profile), color = KColors.Content, fontSize = 15.sp, modifier = Modifier.padding(top = 4.dp))
        Text(stringResource(R.string.settings_auto_profile_hint), color = KColors.Muted, fontSize = 12.sp)
        val current = when { !autoProfile -> "off"; autoProfileBack == true -> "back"; else -> "stay" }
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.semantics { contentDescription = "auto-profile:$current" }) {
            listOf("off" to R.string.auto_profile_off, "stay" to R.string.auto_profile_stay, "back" to R.string.auto_profile_back).forEach { (mode, label) ->
                FilterChip(
                    selected = current == mode,
                    onClick = {
                        if (current != mode) when (mode) {
                            "off" -> send(null, null, null, false, null)
                            "stay" -> send(null, null, null, true, false)
                            else -> send(null, null, null, true, true)
                        }
                    },
                    label = { Text(stringResource(label)) }, modifier = Modifier.semantics { contentDescription = "auto-mode:$mode" },
                )
            }
        }
    }
}

@Composable
private fun Stepper(label: String, tag: String, value: Int, onChange: (Int) -> Unit) = Row(verticalAlignment = Alignment.CenterVertically) {
    Text(label, color = KColors.Muted, fontSize = 14.sp, modifier = Modifier.width(110.dp))
    TextButton(onClick = { if (value > 1) onChange(value - 1) }, enabled = value > 1, modifier = Modifier.semantics { contentDescription = "$tag:minus" }) { Text("−", fontSize = 20.sp) }
    Text(value.toString(), color = KColors.Content, fontSize = 18.sp, modifier = Modifier.semantics { contentDescription = "$tag:$value" })
    TextButton(onClick = { if (value < 10) onChange(value + 1) }, enabled = value < 10, modifier = Modifier.semantics { contentDescription = "$tag:plus" }) { Text("+", fontSize = 20.sp) }
}

@Composable
private fun ToggleRow(label: String, value: Boolean, tag: String? = null, onChange: (Boolean) -> Unit) {
    Row(
        Modifier.fillMaxWidth().toggleable(value = value, onValueChange = onChange).padding(vertical = 4.dp)
            .semantics { if (tag != null) contentDescription = "$tag:$value" },
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(label, color = KColors.Content, fontSize = 15.sp, modifier = Modifier.weight(1f))
        Switch(checked = value, onCheckedChange = null) // the whole row toggles
    }
}

/** Connection details for troubleshooting (docs/ux.md §1). Refreshes every second. */
@Composable
fun DiagnosticsDialog(state: DeckState, deviceId: String?, found: List<FoundAgent>, onClose: () -> Unit) {
    var events by remember { mutableStateOf(KLog.recentEvents()) }
    LaunchedEffect(Unit) { while (true) { delay(1000); events = KLog.recentEvents() } }
    val none = stringResource(R.string.diag_none)
    val c = state.connection
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(
            Modifier.fillMaxSize().padding(16.dp).background(KColors.Surface, RoundedCornerShape(20.dp)).padding(20.dp)
                .verticalScroll(rememberScrollState()).semantics { contentDescription = "diagnostics" },
        ) {
            Text(stringResource(R.string.diag_title), color = KColors.Content, fontSize = 20.sp)
            Spacer(Modifier.height(12.dp))
            Line(stringResource(R.string.diag_connection), c.state.name.lowercase())
            Line(stringResource(R.string.diag_transport), if (c.state.name == "CONNECTED") c.transport.uppercase() else none)
            Line(stringResource(R.string.diag_host), c.host.ifBlank { none })
            Line(stringResource(R.string.diag_rtt), c.rttMs?.let { "$it ms" } ?: none)
            Line(stringResource(R.string.diag_agent), listOfNotNull(c.agentName, c.agentVersion?.let { "v$it" }).joinToString(" ").ifBlank { none })
            Line(stringResource(R.string.diag_device), "${deviceId ?: none} · app ${BuildConfig.VERSION_NAME}")
            Line(stringResource(R.string.diag_seq), if (state.seq >= 0) state.seq.toString() else none)
            Line(stringResource(R.string.diag_found), found.joinToString { "${it.name} ${it.host}" }.ifBlank { none })
            Spacer(Modifier.height(12.dp))
            Text(stringResource(R.string.diag_events), color = KColors.Muted, fontSize = 13.sp)
            events.asReversed().forEach { Text(it, color = KColors.Content, fontSize = 11.sp, fontFamily = FontFamily.Monospace) }
            Spacer(Modifier.height(12.dp))
            TextButton(onClick = onClose, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.diag_close)) }
        }
    }
}

@Composable
private fun Line(label: String, value: String) {
    Row(Modifier.fillMaxWidth().padding(vertical = 3.dp)) {
        Text(label, color = KColors.Muted, fontSize = 14.sp, modifier = Modifier.width(140.dp))
        Text(value, color = KColors.Content, fontSize = 14.sp)
    }
}

/** Settings → Save restore point: an optional name; the PC keeps the point (list and restore: PC → Edit keys → Restore points). */
@Composable
fun RestorePointDialog(onSave: (String) -> Unit, onClose: () -> Unit) {
    var name by remember { mutableStateOf("") }
    Dialog(onDismissRequest = onClose) {
        Column(
            Modifier.background(KColors.Surface, RoundedCornerShape(20.dp)).verticalScroll(rememberScrollState()).padding(20.dp).semantics { contentDescription = "restore-point" },
        ) {
            Text(stringResource(R.string.restore_save), color = KColors.Content, fontSize = 20.sp)
            Spacer(Modifier.height(8.dp))
            Text(stringResource(R.string.restore_hint), color = KColors.Muted, fontSize = 13.sp)
            Spacer(Modifier.height(8.dp))
            androidx.compose.material3.OutlinedTextField(
                value = name, onValueChange = { name = it.take(40) }, singleLine = true,
                label = { Text(stringResource(R.string.restore_name)) },
                // The keyboard's ✓ saves too (in landscape the keyboard covers the Save button).
                keyboardOptions = androidx.compose.foundation.text.KeyboardOptions(imeAction = androidx.compose.ui.text.input.ImeAction.Done),
                keyboardActions = androidx.compose.foundation.text.KeyboardActions(onDone = { onSave(name) }),
                modifier = Modifier.fillMaxWidth().semantics { contentDescription = "restore-point:name" },
            )
            Row(Modifier.fillMaxWidth().padding(top = 8.dp), horizontalArrangement = Arrangement.End) {
                TextButton(onClick = onClose) { Text(stringResource(R.string.settings_close)) }
                Button(onClick = { onSave(name) }, modifier = Modifier.semantics { contentDescription = "restore-point:save" }) { Text(stringResource(R.string.restore_save_button)) }
            }
        }
    }
}
