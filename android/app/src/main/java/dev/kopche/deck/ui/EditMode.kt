package dev.kopche.deck.ui

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.PressInteraction
import androidx.compose.foundation.relocation.bringIntoViewRequester
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import dev.kopche.deck.DeckViewModel
import dev.kopche.deck.R
import dev.kopche.deck.protocol.Catalog
import dev.kopche.deck.protocol.CatalogAction
import dev.kopche.deck.protocol.EditKey
import dev.kopche.deck.protocol.KeyDetail
import dev.kopche.deck.protocol.OptionItem
import dev.kopche.deck.protocol.ParamField
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull

/** The banner under the tabs while editing (docs/ux.md §1 Edit mode). */
@Composable
fun EditBanner(moving: Boolean, onAdd: (() -> Unit)?, onCancelMove: () -> Unit, onDone: () -> Unit,
    copied: String? = null, onPaste: () -> Unit = {}, onCancelCopy: () -> Unit = {}, onTabs: () -> Unit = {}) {
    Row(
        Modifier.fillMaxWidth().background(KColors.Blue.copy(alpha = 0.25f)).padding(horizontal = 12.dp, vertical = 2.dp)
            .semantics { contentDescription = if (moving) "edit:moving" else if (copied != null) "edit:copied" else "edit:banner" },
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(
            when { moving -> stringResource(R.string.edit_moving); copied != null -> stringResource(R.string.edit_copied, copied); else -> stringResource(R.string.edit_banner) }, color = KColors.Content, fontSize = 13.sp,
            modifier = Modifier.weight(1f), maxLines = 2, overflow = TextOverflow.Ellipsis,
        )
        if (moving) {
            TextButton(onClick = onCancelMove, modifier = Modifier.semantics { contentDescription = "edit:cancel-move" }) { Text(stringResource(R.string.edit_cancel)) }
        } else if (copied != null) {
            TextButton(onClick = onCancelCopy, modifier = Modifier.semantics { contentDescription = "edit:cancel-copy" }) { Text(stringResource(R.string.edit_cancel)) }
            Button(onClick = onPaste, modifier = Modifier.semantics { contentDescription = "edit:paste" }) { Text(stringResource(R.string.edit_paste)) }
        } else {
            if (onAdd != null) TextButton(onClick = onAdd, modifier = Modifier.semantics { contentDescription = "edit:add" }) { Text(stringResource(R.string.edit_add)) }
            TextButton(onClick = onTabs, modifier = Modifier.semantics { contentDescription = "edit:tabs" }) { Text(stringResource(R.string.edit_tabs)) }
            Button(onClick = onDone, modifier = Modifier.semantics { contentDescription = "edit:done" }) { Text(stringResource(R.string.edit_done)) }
        }
    }
}

/** An empty cell in edit mode: tap to add a key (or to drop the key being moved). */
@Composable
fun AddCell(col: Int, row: Int, onTap: () -> Unit) {
    Box(
        Modifier.fillMaxSize().padding(5.dp).clip(RoundedCornerShape(18.dp))
            .border(1.5.dp, KColors.GreySurface, RoundedCornerShape(18.dp))
            .clickable(onClick = onTap)
            .semantics { contentDescription = "add:$col,$row" },
        contentAlignment = Alignment.Center,
    ) { Text("add", fontFamily = Symbols, fontSize = 28.sp, color = KColors.Muted) }
}

private val Colors = listOf(
    "neutral" to R.string.color_neutral, "red" to R.string.color_red, "green" to R.string.color_green,
    "amber" to R.string.color_amber, "blue" to R.string.color_blue, "purple" to R.string.color_purple,
)

/**
 * The key form: name, icon, colour(s) and what the key does. [keyId] null = a new key on the current page.
 * Everything is asked from / saved on the PC; the deck changes only when the PC sends the new layout.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun KeyEditorDialog(vm: DeckViewModel, keyId: String?, onClose: () -> Unit, onMove: (String) -> Unit, onOpenFolder: (String) -> Unit,
    onCopy: (String, String) -> Unit = { _, _ -> }) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var catalog by remember { mutableStateOf<Catalog?>(null) }
    var detail by remember { mutableStateOf<KeyDetail?>(null) }
    var loaded by remember { mutableStateOf(false) }
    var label by remember { mutableStateOf("") }
    var shortLabel by remember { mutableStateOf("") }
    var icon by remember { mutableStateOf<String?>(null) }
    var color by remember { mutableStateOf("neutral") }
    var onColor by remember { mutableStateOf("red") }
    var actionId by remember { mutableStateOf<String?>(null) }
    val params = remember { mutableStateMapOf<String, JsonElement>() }
    var error by remember { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }
    var confirmDelete by remember { mutableStateOf(false) }
    var pickAction by remember { mutableStateOf(false) }
    var pickIcon by remember { mutableStateOf(false) }
    // M13: the step list of a multi-step key (stepsMode), or a ready-made key with one action shown as a plain key (viaSteps).
    val steps = remember { mutableStateListOf<JsonObject>() }
    var stepsMode by remember { mutableStateOf(false) }
    var viaSteps by remember { mutableStateOf(false) }
    var stepSel by remember { mutableStateOf<Int?>(null) }
    var pickStep by remember { mutableStateOf(false) }

    // The PC turned a risky action on or off: the action list follows without reconnecting.
    val catalogRev by vm.catalogRev.collectAsState()
    LaunchedEffect(catalogRev) { if (catalogRev > 0) vm.catalog()?.let { catalog = it } }
    LaunchedEffect(keyId) {
        catalog = vm.catalog()
        if (keyId != null) {
            val d = vm.keyDetail(keyId)
            detail = d
            if (d != null) {
                label = d.label.orEmpty()
                shortLabel = d.shortLabel.orEmpty()
                icon = d.icon
                color = d.color ?: "neutral"
                onColor = d.onColor ?: "red"
                d.action?.let { a ->
                    actionId = (a["do"] as? JsonPrimitive)?.contentOrNull
                    a.forEach { (k, v) -> if (k != "do") params[k] = v }
                }
                val ds = d.steps?.mapNotNull { it as? JsonObject }
                if (ds != null && d.kind != "simple") {
                    val one = ds.singleOrNull()?.takeIf { s -> catalog?.actions?.any { it.id == s.doId() } == true }
                    if (one != null) {
                        viaSteps = true
                        actionId = one.doId()
                        one.forEach { (k, v) -> if (k != "do") params[k] = v }
                    } else {
                        stepsMode = true
                        steps.addAll(ds)
                    }
                }
            } else error = context.getString(R.string.edit_timeout)
        }
        loaded = true
    }

    val kind = if (viaSteps) "simple" else detail?.kind ?: "simple"
    val action = catalog?.actions?.find { it.id == actionId }
    val stateful = if (kind == "simple") action?.stateful == true else detail?.stateful == true

    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(
            Modifier.fillMaxSize().padding(12.dp).background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp)
                .semantics { contentDescription = "editor" },
        ) {
            Column(Modifier.weight(1f).verticalScroll(rememberScrollState())) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                KeyPreview(shortLabel.ifBlank { label }, icon, color)
                Spacer(Modifier.width(16.dp))
                Text(stringResource(if (keyId == null) R.string.edit_new_title else R.string.edit_title), color = KColors.Content, fontSize = 20.sp, modifier = Modifier.weight(1f))
            }
                Spacer(Modifier.height(8.dp))
                if (!loaded) {
                    Text(stringResource(R.string.edit_loading), color = KColors.Muted)
                } else if (kind == "generated") {
                    Text(stringResource(R.string.edit_generated), color = KColors.Muted, fontSize = 14.sp)
                } else {
                    OutlinedTextField(
                        value = label, onValueChange = { label = it.take(40) }, singleLine = true,
                        label = { Text(stringResource(R.string.edit_label)) },
                        modifier = Modifier.fillMaxWidth().semantics { contentDescription = "edit:label" },
                    )
                    val shown = shortLabel.ifBlank { label }.trim()
                    if (shown.isNotEmpty()) {
                        val iconH = iconHeightOf(icon)
                        val size = DeckMetrics.keySize
                        val fit = rememberKeyFit(shown, size, labelSpFor(size), 2, listOf(0.36f, 0.30f, 0.24f), 2.dp, look = icon, topHeight = { s -> iconH(size * s) })
                        if (!fit.fits) Text(
                            stringResource(if (shortLabel.isBlank()) R.string.edit_name_cut else R.string.edit_short_cut), color = KColors.Amber, fontSize = 13.sp,
                            modifier = Modifier.padding(top = 4.dp).semantics { contentDescription = "edit:name-cut" },
                        )
                    }
                    // M33: a short name for the key itself; the full name above stays (and is what you see here first).
                    OutlinedTextField(
                        value = shortLabel, onValueChange = { shortLabel = it.take(40) }, singleLine = true,
                        label = { Text(stringResource(R.string.edit_short_label)) },
                        supportingText = { Text(stringResource(R.string.edit_short_label_note), fontSize = 12.sp) },
                        modifier = Modifier.fillMaxWidth().semantics { contentDescription = "edit:short-label" },
                    )
                    Spacer(Modifier.height(8.dp))
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(stringResource(R.string.edit_icon), color = KColors.Muted, fontSize = 14.sp, modifier = Modifier.width(90.dp))
                        if (icon != null) KeyIcon(icon!!, 32.dp, KColors.Content)
                        TextButton(onClick = { pickIcon = true }, modifier = Modifier.semantics { contentDescription = "edit:icon" }) { Text(stringResource(R.string.edit_choose_icon)) }
                    }
                    ColorRow(stringResource(R.string.edit_color), "color", color) { color = it }
                    if (stateful) ColorRow(stringResource(R.string.edit_on_color), "oncolor", onColor) { onColor = it }
                    HorizontalDivider(Modifier.padding(vertical = 8.dp), color = KColors.GreySurface)
                    Text(stringResource(if (stepsMode) R.string.edit_steps else R.string.edit_action), color = KColors.Content, fontSize = 16.sp)
                    if (stepsMode) StepList(vm, catalog, steps, stepSel, onSelect = { stepSel = it },
                        onAddStep = { pickStep = true },
                        onAddWait = { steps.add(JsonObject(mapOf("do" to JsonPrimitive("wait"), "ms" to JsonPrimitive(1000)))); stepSel = steps.lastIndex })
                    else when (kind) {
                        "template" -> Text(stringResource(R.string.edit_locked_template, detail?.template.orEmpty()), color = KColors.Muted, fontSize = 14.sp)
                        "recipe" -> Text(stringResource(R.string.edit_locked_recipe), color = KColors.Muted, fontSize = 14.sp)
                        "folder" -> {
                            Text(stringResource(R.string.edit_locked_folder), color = KColors.Muted, fontSize = 14.sp)
                            TextButton(onClick = { detail?.folder?.let(onOpenFolder) }, modifier = Modifier.semantics { contentDescription = "edit:open-folder" }) {
                                Text(stringResource(R.string.edit_open_folder))
                            }
                        }
                        else -> {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                if (action != null) {
                                    action.icon?.let { Text(it, fontFamily = Symbols, fontSize = 22.sp, color = KColors.Content) }
                                    Spacer(Modifier.width(8.dp))
                                    Text(action.name, color = KColors.Content, fontSize = 15.sp, modifier = Modifier.weight(1f).semantics { contentDescription = "edit:action-name:${action.id}" })
                                } else {
                                    Text(stringResource(R.string.edit_no_action), color = KColors.Muted, fontSize = 15.sp, modifier = Modifier.weight(1f).semantics { contentDescription = "edit:no-action" })
                                }
                                TextButton(onClick = { pickAction = true }, modifier = Modifier.semantics { contentDescription = "edit:action" }) {
                                    Text(stringResource(if (action == null) R.string.edit_choose_action else R.string.edit_change_action))
                                }
                            }
                            action?.description?.let { Text(it, color = KColors.Muted, fontSize = 12.sp) }
                            action?.params?.forEach { f -> ParamInput(vm, f, params[f.name]) { v -> if (v == null) params.remove(f.name) else params[f.name] = v } }
                            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                // A one-action key (or a new one) can grow more steps; an OBS Go live / BRB key has its own settings instead.
                                if (keyId == null || detail?.steps != null) {
                                    TextButton(onClick = {
                                        steps.clear()
                                        actionId?.let { id -> steps.add(JsonObject(params.toMap() + ("do" to JsonPrimitive(id)))) }
                                        stepSel = null
                                        stepsMode = true
                                    }, modifier = Modifier.semantics { contentDescription = "edit:more-steps" }) { Text("+ " + stringResource(R.string.edit_more_steps)) }
                                }
                                if (action != null) {
                                    TextButton(onClick = { actionId = null; params.clear() }, modifier = Modifier.semantics { contentDescription = "edit:clear-action" }) {
                                        Text(stringResource(R.string.edit_clear_action), color = KColors.Muted)
                                    }
                                }
                            }
                        }
                    }
                }
                error?.let { Text(it, color = KColors.Red, fontSize = 14.sp, modifier = Modifier.padding(top = 8.dp).semantics { contentDescription = "edit:error" }) }
            }
            // Buttons
            FlowRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                if (keyId != null && kind != "generated") {
                    TextButton(
                        onClick = {
                            if (!confirmDelete) { confirmDelete = true; return@TextButton }
                            busy = true
                            scope.launch {
                                val r = vm.deleteKey(keyId)
                                busy = false
                                if (r.ok) onClose() else error = r.error?.message
                            }
                        },
                        enabled = !busy, modifier = Modifier.semantics { contentDescription = "edit:delete" },
                    ) { Text(stringResource(if (confirmDelete) R.string.edit_delete_confirm else R.string.edit_delete), color = KColors.Red) }
                    TextButton(onClick = { onMove(keyId) }, enabled = !busy, modifier = Modifier.semantics { contentDescription = "edit:move" }) { Text(stringResource(R.string.edit_move)) }
                    TextButton(onClick = { onCopy(keyId, label.ifBlank { keyId }) }, enabled = !busy, modifier = Modifier.semantics { contentDescription = "edit:copy" }) { Text(stringResource(R.string.edit_copy)) }
                }
                TextButton(onClick = onClose, modifier = Modifier.semantics { contentDescription = "edit:cancel" }) { Text(stringResource(R.string.edit_cancel)) }
                if (kind != "generated") {
                    Button(
                        enabled = loaded && !busy,
                        onClick = {
                            val d = detail
                            // M13: steps go only when they changed (a ready-made key then becomes the key's own; renaming it does not).
                            val actionObj = actionId?.let { id -> JsonObject(params.toMap() + ("do" to JsonPrimitive(id))) }
                            val newSteps: JsonArray? = when {
                                stepsMode -> JsonArray(steps.toList())
                                kind == "simple" && viaSteps && actionObj != null -> JsonArray(listOf(actionObj))
                                else -> null
                            }?.takeIf { it != d?.steps }
                            val clear = kind == "simple" && !stepsMode && actionObj == null && keyId != null && (d?.action != null || viaSteps)
                            val form = EditKey(
                                label = label.trim().takeIf { d == null || it != d.label.orEmpty() },
                                shortLabel = shortLabel.trim().takeIf { d == null && it.isNotEmpty() || d != null && it != d.shortLabel.orEmpty() },
                                icon = (icon ?: "").takeIf { d == null || it != d.icon.orEmpty() },
                                color = color.takeIf { d == null && it != "neutral" || d != null && it != (d.color ?: "neutral") },
                                onColor = onColor.takeIf { stateful && (d == null || it != d.onColor) },
                                action = actionObj?.takeIf { kind == "simple" && !stepsMode && !viaSteps }
                                    ?.takeIf { d == null || it != d.action },
                                clearAction = true.takeIf { clear },
                                steps = newSteps,
                            )
                            busy = true
                            error = null
                            scope.launch {
                                val r = vm.saveKey(keyId, form)
                                busy = false
                                if (r.ok) onClose() else error = r.error?.message
                            }
                        },
                        modifier = Modifier.semantics { contentDescription = "edit:save" },
                    ) { Text(stringResource(R.string.edit_save)) }
                }
            }
        }
    }

    if (pickAction) {
        ActionPickerDialog(catalog, onClose = { pickAction = false }) { a ->
            if (a.id != actionId) params.clear()
            actionId = a.id
            if (label.isBlank()) label = a.name.take(40)
            if (icon == null) icon = a.icon
            pickAction = false
        }
    }
    if (pickStep) {
        ActionPickerDialog(catalog, onClose = { pickStep = false }) { a ->
            steps.add(JsonObject(mapOf("do" to JsonPrimitive(a.id))))
            stepSel = steps.lastIndex
            pickStep = false
        }
    }
    if (pickIcon) {
        IconPickerDialog(vm, onClose = { pickIcon = false }) { chosen ->
            icon = chosen
            pickIcon = false
        }
    }
}

private fun JsonObject.doId(): String? = (this["do"] as? JsonPrimitive)?.contentOrNull

private fun secondsText(ms: Long): String = if (ms % 1000 == 0L) "${ms / 1000}" else String.format(java.util.Locale.ROOT, "%.1f", ms / 1000.0)

@Composable
private fun stepName(s: JsonObject, a: CatalogAction?): String {
    val id = s.doId().orEmpty()
    if (id == "wait") return stringResource(R.string.edit_wait_step, secondsText((s["ms"] as? JsonPrimitive)?.contentOrNull?.toDoubleOrNull()?.toLong() ?: 0))
    val name = (s["name"] as? JsonPrimitive)?.contentOrNull
    if (a == null) return if (name != null) "$id: $name" else id
    val detail = name ?: a.params.firstNotNullOfOrNull { f -> (s[f.name] as? JsonPrimitive)?.takeIf { it.isString }?.content?.takeIf { it.isNotBlank() } }
    return if (detail != null) "${a.name} — $detail" else a.name
}

/**
 * M13: the steps of a multi-step key, run one after another. Tap a step to change its settings; arrows move it,
 * × removes it. Built-in steps (if, remember…) can only be moved or removed.
 */
@Composable
private fun StepList(
    vm: DeckViewModel, catalog: Catalog?, steps: MutableList<JsonObject>, selected: Int?,
    onSelect: (Int?) -> Unit, onAddStep: () -> Unit, onAddWait: () -> Unit,
) {
    steps.forEachIndexed { i, s ->
        val a = catalog?.actions?.find { it.id == s.doId() }
        Row(
            Modifier.fillMaxWidth().padding(vertical = 2.dp).clip(RoundedCornerShape(10.dp))
                .background(if (selected == i) KColors.GreySurface else KColors.Background)
                .clickable { onSelect(if (selected == i) null else i) }
                .padding(start = 10.dp)
                .semantics { contentDescription = "step:$i:${s.doId()}" },
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text("${i + 1}.", color = KColors.Muted, fontSize = 14.sp, modifier = Modifier.width(26.dp))
            Text(stepName(s, a), color = KColors.Content, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
            IconButton(onClick = { steps.add(i - 1, steps.removeAt(i)); onSelect(if (selected == i) i - 1 else selected) }, enabled = i > 0) {
                Text("arrow_upward", fontFamily = Symbols, fontSize = 20.sp, color = if (i > 0) KColors.Content else KColors.GreySurface)
            }
            IconButton(onClick = { steps.add(i + 1, steps.removeAt(i)); onSelect(if (selected == i) i + 1 else selected) }, enabled = i < steps.lastIndex) {
                Text("arrow_downward", fontFamily = Symbols, fontSize = 20.sp, color = if (i < steps.lastIndex) KColors.Content else KColors.GreySurface)
            }
            IconButton(onClick = {
                steps.removeAt(i)
                onSelect(when { selected == i -> null; selected != null && selected > i -> selected - 1; else -> selected })
            }, modifier = Modifier.semantics { contentDescription = "step-remove:$i" }) {
                Text("close", fontFamily = Symbols, fontSize = 20.sp, color = KColors.Red)
            }
        }
        if (selected == i) Column(Modifier.padding(start = 12.dp, bottom = 6.dp)) {
            when {
                s.doId() == "wait" -> {
                    var text by remember(i) { mutableStateOf(secondsText((s["ms"] as? JsonPrimitive)?.contentOrNull?.toDoubleOrNull()?.toLong() ?: 0)) }
                    OutlinedTextField(
                        value = text, singleLine = true, label = { Text(stringResource(R.string.edit_seconds)) },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        onValueChange = { v ->
                            text = v.take(8)
                            val sec = v.replace(',', '.').toDoubleOrNull()
                            if (sec != null && sec >= 0 && sec <= 3600) steps[i] = JsonObject(steps[i] + ("ms" to JsonPrimitive(Math.round(sec * 1000))))
                        },
                        modifier = Modifier.fillMaxWidth().semantics { contentDescription = "step:seconds" },
                    )
                }
                a != null -> {
                    a.description?.let { Text(it, color = KColors.Muted, fontSize = 12.sp) }
                    a.params.forEach { f ->
                        ParamInput(vm, f, steps[i][f.name]) { v -> steps[i] = JsonObject(if (v == null) steps[i] - f.name else steps[i] + (f.name to v)) }
                    }
                }
                else -> Text(stringResource(R.string.edit_kept_step), color = KColors.Muted, fontSize = 13.sp)
            }
        }
    }
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        TextButton(onClick = onAddStep, modifier = Modifier.semantics { contentDescription = "edit:add-step" }) { Text("+ " + stringResource(R.string.edit_add_step)) }
        TextButton(onClick = onAddWait, modifier = Modifier.semantics { contentDescription = "edit:add-wait" }) { Text("+ " + stringResource(R.string.edit_add_wait)) }
    }
}

@Composable
private fun KeyPreview(label: String, icon: String?, color: String) {
    // M33: the same drawing and size as the key on the deck, so a name that will be cut shows cut here too.
    val key = dev.kopche.deck.protocol.LayoutKey(
        id = "preview", pos = dev.kopche.deck.protocol.Pos(0, 0), label = label.takeIf { it.isNotBlank() }, icon = icon,
        looks = mapOf("off" to dev.kopche.deck.protocol.Look(color = color.takeIf { it != "neutral" })),
    )
    Box(Modifier.size(DeckMetrics.keySize).clip(RoundedCornerShape(18.dp)).background(KColors.Background).semantics { contentDescription = "edit:preview" }) {
        KeyView(key = key, state = null, pending = null, error = null, live = true, size = DeckMetrics.keySize, onTap = {}, onLong = {})
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ColorRow(title: String, tag: String, value: String, onPick: (String) -> Unit) {
    Text(title, color = KColors.Muted, fontSize = 14.sp, modifier = Modifier.padding(top = 6.dp))
    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        Colors.forEach { (token, name) ->
            FilterChip(
                selected = value == token, onClick = { onPick(token) },
                leadingIcon = { Box(Modifier.size(14.dp).clip(CircleShape).background(KColors.token(token) ?: KColors.Background).border(1.dp, KColors.Muted, CircleShape)) },
                label = { Text(stringResource(name)) },
                modifier = Modifier.semantics { contentDescription = "$tag:$token" },
            )
        }
    }
}

/** One parameter of the chosen action, as the manifest describes it. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ParamInput(vm: DeckViewModel, f: ParamField, value: JsonElement?, set: (JsonElement?) -> Unit) {
    val current = value ?: f.default
    Spacer(Modifier.height(6.dp))
    when {
        f.choices != null -> {
            Text(f.title, color = KColors.Muted, fontSize = 14.sp)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                f.choices.forEach { c ->
                    FilterChip(
                        selected = current == c.value, onClick = { set(c.value) }, label = { Text(c.label) },
                        modifier = Modifier.semantics { contentDescription = "param:${f.name}:${(c.value as? JsonPrimitive)?.content}" },
                    )
                }
            }
        }
        f.kind == "boolean" -> {
            val on = (current as? JsonPrimitive)?.booleanOrNull == true
            Row(Modifier.fillMaxWidth().clickable { set(JsonPrimitive(!on)) }.semantics { contentDescription = "param:${f.name}:$on" }, verticalAlignment = Alignment.CenterVertically) {
                Text(f.title, color = KColors.Content, fontSize = 15.sp, modifier = Modifier.weight(1f))
                Switch(checked = on, onCheckedChange = null)
            }
        }
        else -> {
            var showOptions by remember { mutableStateOf(false) }
            // Lists from the PC show names ("Calculator"); the key keeps the value behind a name (an app id, a path).
            var options by remember { mutableStateOf<List<OptionItem>>(emptyList()) }
            val text = (value as? JsonPrimitive)?.contentOrNull.orEmpty()
            if (f.optionsFrom != null && !f.search) LaunchedEffect(f.optionsFrom) {
                options = runCatching { vm.options(f.optionsFrom) }.getOrDefault(emptyList())
            }
            // The name just picked from the suggestions: no new list for it until the person types again.
            var picked by remember { mutableStateOf<String?>(null) }
            // A list searched on the PC (Twitch categories): ask again a moment after the typing stops.
            if (f.optionsFrom != null && f.search) LaunchedEffect(f.optionsFrom, text) {
                if (text.length < 2 || text == picked) { options = emptyList(); return@LaunchedEffect }
                kotlinx.coroutines.delay(400)
                options = runCatching { vm.options(f.optionsFrom, text) }.getOrDefault(emptyList())
            }
            val name = options.firstOrNull { it.value == text && it.label != it.value }?.label
            val number = f.kind == "integer" || f.kind == "number"
            val label: @Composable () -> Unit = { Text(f.title + if (f.required) " *" else "") }
            val listButton: @Composable () -> Unit = {
                IconButton(onClick = { showOptions = true }, modifier = Modifier.semantics { contentDescription = "param:${f.name}:list" }) {
                    Text("list", fontFamily = Symbols, fontSize = 24.sp, color = KColors.Content)
                }
            }
            if (name != null) {
                // A picked entry: its name is shown and can't be typed over (that would turn it into plain text that
                // no longer opens anything). Tap = the list again; × = empty.
                val presses = remember { MutableInteractionSource() }
                LaunchedEffect(presses) { presses.interactions.collect { if (it is PressInteraction.Release) showOptions = true } }
                OutlinedTextField(
                    value = name, onValueChange = {}, readOnly = true, singleLine = true, label = label, interactionSource = presses,
                    trailingIcon = {
                        IconButton(onClick = { set(null) }, modifier = Modifier.semantics { contentDescription = "param:${f.name}:clear" }) {
                            Text("close", fontFamily = Symbols, fontSize = 22.sp, color = KColors.Muted)
                        }
                    },
                    modifier = Modifier.fillMaxWidth().semantics { contentDescription = "param:${f.name}=$name" },
                )
            } else {
                OutlinedTextField(
                    value = text,
                    onValueChange = { t ->
                        set(
                            when {
                                t.isEmpty() -> null
                                number -> t.toIntOrNull()?.let { JsonPrimitive(it) } ?: if (t == "-") JsonPrimitive(t) else return@OutlinedTextField
                                else -> JsonPrimitive(t)
                            },
                        )
                    },
                    label = label,
                    placeholder = (f.hint ?: (f.default as? JsonPrimitive)?.contentOrNull)?.let { { Text(it) } },
                    trailingIcon = if (f.optionsFrom != null) listButton else null,
                    singleLine = f.format != "multiline",
                    minLines = if (f.format == "multiline") 2 else 1,
                    keyboardOptions = KeyboardOptions(keyboardType = when { number -> KeyboardType.Number; f.format == "url" -> KeyboardType.Uri; else -> KeyboardType.Text }),
                    modifier = Modifier.fillMaxWidth().semantics { contentDescription = "param:${f.name}" },
                )
                // Games (e.g. Fortnite) switch full screen on F11 even with Ctrl/Shift held: say so under a keys box.
                if (f.format == "hotkey" && usesF11(text)) Text(
                    stringResource(R.string.edit_f11_note), color = KColors.Amber, fontSize = 13.sp,
                    modifier = Modifier.padding(top = 4.dp).semantics { contentDescription = "param:${f.name}:f11" },
                )
                // While typing: matching names from the list (like the PC page), tap one to pick it.
                val shown = if (text.length >= 2 && text != picked) options.filter { f.search || it.label.contains(text, true) }.filter { it.value != text }.take(4) else emptyList()
                // New suggestions sit under the box, often below the visible part of the form: scroll them into view.
                val bring = remember { androidx.compose.foundation.relocation.BringIntoViewRequester() }
                LaunchedEffect(shown) { if (shown.isNotEmpty()) { kotlinx.coroutines.delay(100); bring.bringIntoView() } }
                Column(Modifier.fillMaxWidth().bringIntoViewRequester(bring)) {
                    shown.forEach { o ->
                        Text(
                            o.label, color = KColors.Content, fontSize = 15.sp,
                            modifier = Modifier.fillMaxWidth().clickable { picked = o.value; set(JsonPrimitive(o.value)) }
                                .padding(vertical = 10.dp, horizontal = 12.dp).semantics { contentDescription = "suggest:${o.value}" },
                        )
                    }
                }
            }
            if (f.optionsFrom != null) {
                TextButton(onClick = { showOptions = true }, modifier = Modifier.semantics { contentDescription = "param:${f.name}:choose" }) { Text(stringResource(R.string.edit_choose)) }
                if (showOptions) OptionsDialog(vm, f.optionsFrom, f.title, f.search, onClose = { showOptions = false }) {
                    if (options.none { o -> o.value == it.value }) options = options + it
                    set(JsonPrimitive(it.value)); showOptions = false
                }
            }
        }
    }
}

/** A choice list from the PC (audio devices, apps, OBS scenes…). */
@Composable
private fun OptionsDialog(vm: DeckViewModel, source: String, title: String, search: Boolean, onClose: () -> Unit, onPick: (OptionItem) -> Unit) {
    var items by remember { mutableStateOf<List<OptionItem>?>(null) }
    var query by remember { mutableStateOf("") }
    if (!search) LaunchedEffect(source) { items = vm.options(source) }
    // Searched on the PC (Twitch categories): the list comes again for what is typed; empty = the PC's first list.
    else LaunchedEffect(source, query) {
        if (query.isNotBlank()) kotlinx.coroutines.delay(400)
        items = runCatching { vm.options(source, query) }.getOrDefault(emptyList())
    }
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(Modifier.fillMaxSize().padding(16.dp).background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp).semantics { contentDescription = "options:$source" }) {
            Text(title, color = KColors.Content, fontSize = 18.sp)
            val list = items
            if (search || (list != null && list.size > 8)) {
                OutlinedTextField(query, { query = it }, singleLine = true, label = { Text(stringResource(R.string.edit_search)) }, modifier = Modifier.fillMaxWidth().semantics { contentDescription = "options:search" })
            }
            Box(Modifier.weight(1f)) {
                when {
                    list == null -> Text(stringResource(R.string.edit_loading), color = KColors.Muted, modifier = Modifier.padding(8.dp))
                    list.isEmpty() -> Text(stringResource(R.string.edit_no_options), color = KColors.Muted, modifier = Modifier.padding(8.dp))
                    else -> LazyColumn {
                        items(list.filter { search || query.isBlank() || it.label.contains(query, true) || it.value.contains(query, true) }) { o ->
                            Text(
                                o.label, color = KColors.Content, fontSize = 15.sp,
                                modifier = Modifier.fillMaxWidth().clickable { onPick(o) }.padding(vertical = 12.dp, horizontal = 4.dp)
                                    .semantics { contentDescription = "option:${o.value}" },
                            )
                        }
                    }
                }
            }
            TextButton(onClick = onClose, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.edit_cancel)) }
        }
    }
}

/** All actions the PC offers, by category; ones turned off on the PC are shown but can't be picked. */
@Composable
private fun ActionPickerDialog(catalog: Catalog?, onClose: () -> Unit, onPick: (CatalogAction) -> Unit) {
    var query by remember { mutableStateOf("") }
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(Modifier.fillMaxSize().padding(16.dp).background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp).semantics { contentDescription = "actions" }) {
            Text(stringResource(R.string.edit_choose_action), color = KColors.Content, fontSize = 18.sp)
            OutlinedTextField(query, { query = it }, singleLine = true, label = { Text(stringResource(R.string.edit_search)) }, modifier = Modifier.fillMaxWidth().semantics { contentDescription = "actions:search" })
            Box(Modifier.weight(1f)) {
                if (catalog == null) Text(stringResource(R.string.edit_loading), color = KColors.Muted, modifier = Modifier.padding(8.dp))
                else {
                    val shown = catalog.actions.filter { query.isBlank() || it.name.contains(query, true) || it.id.contains(query, true) }
                    LazyColumn {
                        var lastCat: String? = null
                        shown.forEach { a ->
                            if (a.category != lastCat) {
                                lastCat = a.category
                                item(key = "cat-${a.category}") { Text(a.categoryName ?: a.category, color = KColors.Amber, fontSize = 13.sp, modifier = Modifier.padding(top = 10.dp, bottom = 2.dp)) }
                            }
                            item(key = a.id) {
                                Row(
                                    Modifier.fillMaxWidth().alpha(if (a.enabled) 1f else 0.45f)
                                        .then(if (a.enabled) Modifier.clickable { onPick(a) } else Modifier)
                                        .padding(vertical = 8.dp).semantics { contentDescription = "action:${a.id}" },
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Text(a.icon ?: "bolt", fontFamily = Symbols, fontSize = 24.sp, color = KColors.Content, modifier = Modifier.width(40.dp))
                                    Column(Modifier.weight(1f)) {
                                        Text(a.name, color = KColors.Content, fontSize = 15.sp)
                                        if (!a.enabled) Text(stringResource(R.string.edit_turned_off), color = KColors.Muted, fontSize = 12.sp)
                                    }
                                }
                            }
                        }
                    }
                }
            }
            TextButton(onClick = onClose, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.edit_cancel)) }
        }
    }
}

/** Icons shown before anything is typed: the common deck jobs. */
private val CommonIcons = listOf(
    "mic", "mic_off", "volume_up", "volume_off", "headphones", "speaker", "music_note", "music_off", "play_arrow", "pause",
    "play_pause", "skip_next", "skip_previous", "stop", "videocam", "videocam_off", "radio_button_checked", "sensors", "live_tv",
    "coffee", "replay", "screenshot_monitor", "lock", "power_settings_new", "bedtime", "restart_alt", "rocket_launch", "apps",
    "folder", "folder_open", "open_in_browser", "public", "mail", "chat", "call", "calendar_month", "work", "home", "sports_esports",
    "keyboard", "content_paste", "terminal", "lightbulb", "brightness_6", "notifications_off", "star", "favorite", "bolt",
    "settings", "timer", "alarm", "photo_camera", "image", "brush", "code", "cloud", "download", "upload", "wifi", "bluetooth",
)

/** Material Symbols search (names from assets/symbols.txt) or a picture from the phone. */
@Composable
internal fun IconPickerDialog(vm: DeckViewModel, onClose: () -> Unit, onPick: (String?) -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val all = remember { runCatching { context.assets.open("symbols.txt").bufferedReader().readLines() }.getOrDefault(emptyList()) }
    var query by remember { mutableStateOf("") }
    var uploading by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri ->
        if (uri == null) return@rememberLauncherForActivityResult
        uploading = true
        scope.launch {
            vm.uploadPicture(uri).onSuccess { onPick(it) }.onFailure { error = it.message }
            uploading = false
        }
    }
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(Modifier.fillMaxSize().padding(16.dp).background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp).semantics { contentDescription = "icons" }) {
            OutlinedTextField(
                query, { query = it.lowercase().trim() }, singleLine = true, label = { Text(stringResource(R.string.icon_search)) },
                modifier = Modifier.fillMaxWidth().semantics { contentDescription = "icon:search" },
            )
            Row {
                TextButton(
                    onClick = { picker.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) },
                    enabled = !uploading, modifier = Modifier.semantics { contentDescription = "icon:picture" },
                ) { Text(stringResource(if (uploading) R.string.edit_loading else R.string.icon_picture)) }
                TextButton(onClick = { onPick(null) }, modifier = Modifier.semantics { contentDescription = "icon:none" }) { Text(stringResource(R.string.icon_none)) }
            }
            error?.let { Text(it, color = KColors.Red, fontSize = 13.sp) }
            val shown = if (query.isBlank()) CommonIcons else {
                val q = query.replace(' ', '_')
                all.filter { it.startsWith(q) }.take(150) + all.filter { !it.startsWith(q) && it.contains(q) }.take(150)
            }
            LazyVerticalGrid(GridCells.Adaptive(64.dp), Modifier.weight(1f)) {
                items(shown.take(240), key = { it }) { name ->
                    Column(
                        Modifier.padding(4.dp).clip(RoundedCornerShape(10.dp)).clickable { onPick(name) }.padding(4.dp)
                            .semantics { contentDescription = "icon:$name" },
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        Text(name, fontFamily = Symbols, fontSize = 30.sp, color = KColors.Content, maxLines = 1)
                        Text(name.replace('_', ' '), color = KColors.Muted, fontSize = 9.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                }
            }
            TextButton(onClick = onClose, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.edit_cancel)) }
        }
    }
}

/** True when a key combination ("Ctrl+Shift+F11") uses F11, which games often take for full screen. */
internal fun usesF11(keys: String): Boolean = keys.split('+').any { it.trim().equals("F11", ignoreCase = true) }
