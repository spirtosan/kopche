package dev.kopche.deck.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Checkbox
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import dev.kopche.deck.DeckViewModel
import dev.kopche.deck.R
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

/** M16 source slot: a job (mic, Discord, camera…) and the OBS source chosen for it. */
private data class SourceSlot(val id: String, val name: String, val icon: String, val source: String?, val found: Boolean)

private data class Slot(val id: String, val name: String, val scene: String?, val builtIn: Boolean, val found: Boolean)

/**
 * M12 "OBS scenes" (Settings → OBS scenes): which OBS scene does each job (the same section as on the PC page).
 * Tap a slot → pick its scene; own slots can be renamed and deleted; + adds one.
 */
@Composable
fun ObsScenesDialog(vm: DeckViewModel, onClose: () -> Unit) {
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    var reload by remember { mutableIntStateOf(0) }
    var data by remember { mutableStateOf<JsonObject?>(null) }
    var picking by remember { mutableStateOf<Slot?>(null) }
    var naming by remember { mutableStateOf<Slot?>(null) } // Slot("", …) = a new one
    var deleting by remember { mutableStateOf<String?>(null) }
    var srcData by remember { mutableStateOf<JsonObject?>(null) }
    var pickingSource by remember { mutableStateOf<SourceSlot?>(null) }
    var showApps by remember { mutableStateOf(false) }
    LaunchedEffect(reload) {
        vm.section("obs.scenes").let { if (it.ok) data = it.data }
        vm.section("obs.sources").let { if (it.ok) srcData = it.data }
    }

    fun setSource(slot: String, source: String?) = scope.launch {
        val c = JsonObject(mapOf("action" to JsonPrimitive("set"), "slot" to JsonPrimitive(slot), "source" to (source?.let { JsonPrimitive(it) } ?: JsonNull)))
        val r = vm.sectionChange("obs.sources", c)
        if (!r.ok) android.widget.Toast.makeText(context, r.error?.message ?: "?", android.widget.Toast.LENGTH_LONG).show()
        reload++
    }
    val obsSources = srcData?.get("sources")?.jsonArray?.mapNotNull { it.jsonObject["name"]?.jsonPrimitive?.contentOrNull }.orEmpty()
    val sourceSlots = srcData?.get("slots")?.jsonArray?.map { it.jsonObject }?.map {
        SourceSlot(
            it["id"]!!.jsonPrimitive.content, it["name"]?.jsonPrimitive?.contentOrNull.orEmpty(), it["icon"]?.jsonPrimitive?.contentOrNull ?: "help",
            it["source"]?.jsonPrimitive?.contentOrNull, it["found"]?.jsonPrimitive?.booleanOrNull != false,
        )
    }.orEmpty()

    fun change(vararg fields: Pair<String, Any?>) = scope.launch {
        val c = JsonObject(fields.associate { (k, v) -> k to (if (v == null) JsonNull else JsonPrimitive(v.toString())) })
        val r = vm.sectionChange("obs.scenes", c)
        if (!r.ok) android.widget.Toast.makeText(context, r.error?.message ?: "?", android.widget.Toast.LENGTH_LONG).show()
        reload++
    }

    val d = data
    val scenes = d?.get("scenes")?.jsonArray?.mapNotNull { it.jsonPrimitive.contentOrNull }.orEmpty()
    val slots = d?.get("slots")?.jsonArray?.map { it.jsonObject }?.map {
        Slot(
            it["id"]!!.jsonPrimitive.content, it["name"]?.jsonPrimitive?.contentOrNull.orEmpty(), it["scene"]?.jsonPrimitive?.contentOrNull,
            it["builtIn"]?.jsonPrimitive?.boolean == true, it["found"]?.jsonPrimitive?.booleanOrNull != false,
        )
    }.orEmpty()
    val sceneKeys = d?.get("keys")?.jsonObject?.mapValues { (_, v) -> v.jsonArray.map { it.jsonPrimitive.content } }.orEmpty()
    val missing = d?.get("missing")?.jsonArray?.map { it.jsonObject }?.map { it["keyId"]!!.jsonPrimitive.content to it["scene"]!!.jsonPrimitive.content }.orEmpty()
    val tab = vm.openTab() // (tab id, tab name, page id): where a ticked scene's key goes

    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(
            Modifier.fillMaxSize().padding(16.dp).background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp)
                .semantics { contentDescription = "obs-scenes" },
        ) {
            Text(stringResource(R.string.obs_title), color = KColors.Content, fontSize = 20.sp)
            Box(Modifier.weight(1f)) {
                if (d == null) Text(stringResource(R.string.edit_loading), color = KColors.Muted)
                else LazyColumn {
                    // Intro and note scroll with the list: on a phone in landscape the slots need the room.
                    item {
                        Text(stringResource(R.string.obs_intro), color = KColors.Muted, fontSize = 13.sp)
                        if (d["connected"]?.jsonPrimitive?.booleanOrNull != true) {
                            Text(
                                stringResource(R.string.obs_closed), color = KColors.Content, fontSize = 13.sp,
                                modifier = Modifier.padding(top = 8.dp).fillMaxWidth().background(KColors.GreySurface, RoundedCornerShape(8.dp)).padding(8.dp),
                            )
                        }
                        Spacer(Modifier.height(8.dp))
                    }
                    items(slots, key = { it.id }) { s ->
                        Row(
                            Modifier.fillMaxWidth().clickable(enabled = scenes.isNotEmpty()) { picking = s }.padding(vertical = 8.dp)
                                .semantics { contentDescription = "slot:${s.id}=${s.scene ?: ""}" },
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(Modifier.weight(1f)) {
                                Text(s.name, color = KColors.Content, fontSize = 16.sp)
                                Text(
                                    when {
                                        s.scene == null -> stringResource(R.string.obs_none)
                                        !s.found -> stringResource(R.string.obs_missing, s.scene)
                                        else -> s.scene
                                    },
                                    color = when { s.scene == null -> KColors.Muted; !s.found -> KColors.Red; else -> KColors.Amber },
                                    fontSize = 14.sp,
                                )
                            }
                            if (!s.builtIn) {
                                IconButton(onClick = { naming = s }, modifier = Modifier.semantics { contentDescription = "slot:${s.id}:rename" }) {
                                    Text("edit", fontFamily = Symbols, fontSize = 22.sp, color = KColors.Muted)
                                }
                                IconButton(
                                    onClick = { if (deleting == s.id) { deleting = null; change("action" to "delete", "slot" to s.id) } else deleting = s.id },
                                    modifier = Modifier.semantics { contentDescription = "slot:${s.id}:delete" },
                                ) {
                                    Text("delete", fontFamily = Symbols, fontSize = 22.sp, color = if (deleting == s.id) KColors.Red else KColors.Muted)
                                }
                            }
                        }
                        if (deleting == s.id) Text(stringResource(R.string.edit_delete_confirm), color = KColors.Red, fontSize = 13.sp)
                        HorizontalDivider(color = KColors.GreySurface)
                    }
                    item {
                        TextButton(onClick = { naming = Slot("", "", null, false, true) }, modifier = Modifier.semantics { contentDescription = "obs:add" }) {
                            Text("add", fontFamily = Symbols, fontSize = 20.sp)
                            Text(" " + stringResource(R.string.obs_add))
                        }
                        // M12b: a tick per OBS scene = its key on the deck (next free square of the open tab).
                        Text(stringResource(R.string.obs_keys), color = KColors.Amber, fontSize = 16.sp, modifier = Modifier.padding(top = 12.dp))
                        Text(stringResource(R.string.obs_keys_note, tab?.second ?: ""), color = KColors.Muted, fontSize = 13.sp)
                    }
                    items(scenes, key = { "scene:$it" }) { name ->
                        val on = sceneKeys[name].orEmpty().isNotEmpty()
                        Row(
                            Modifier.fillMaxWidth().clickable(enabled = tab != null) {
                                if (on) change("action" to "key-off", "scene" to name)
                                else change("action" to "key-on", "scene" to name, "profileId" to tab!!.first, "pageId" to tab.third)
                            }.padding(vertical = 4.dp).semantics { contentDescription = "scene-key:$name=$on" },
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Checkbox(checked = on, onCheckedChange = null)
                            Text(name, color = KColors.Content, fontSize = 15.sp)
                        }
                    }
                    // M16 "Private from stream": which OBS source is the mic, the game, Discord, the camera…
                    if (sourceSlots.isNotEmpty()) item {
                        Text(stringResource(R.string.obs_sources), color = KColors.Amber, fontSize = 16.sp, modifier = Modifier.padding(top = 12.dp))
                        Text(stringResource(R.string.obs_sources_note), color = KColors.Muted, fontSize = 13.sp)
                    }
                    items(sourceSlots, key = { "src:${it.id}" }) { s ->
                        Row(
                            Modifier.fillMaxWidth().clickable(enabled = obsSources.isNotEmpty()) { pickingSource = s }.padding(vertical = 6.dp)
                                .semantics { contentDescription = "source-slot:${s.id}=${s.source ?: ""}" },
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(s.icon, fontFamily = Symbols, fontSize = 22.sp, color = KColors.Muted, modifier = Modifier.padding(end = 10.dp))
                            Column(Modifier.weight(1f)) {
                                Text(s.name, color = KColors.Content, fontSize = 16.sp)
                                Text(
                                    when {
                                        s.source == null -> stringResource(R.string.obs_none)
                                        !s.found -> stringResource(R.string.obs_source_missing, s.source)
                                        else -> s.source
                                    },
                                    color = when { s.source == null -> KColors.Muted; !s.found -> KColors.Red; else -> KColors.Amber },
                                    fontSize = 14.sp,
                                )
                            }
                        }
                    }
                    // M23: one OBS source per program, so "Mute on stream" keys can take a program off the stream.
                    item {
                        Text(stringResource(R.string.app_sounds_title), color = KColors.Amber, fontSize = 16.sp, modifier = Modifier.padding(top = 12.dp))
                        Text(stringResource(R.string.app_sounds_short), color = KColors.Muted, fontSize = 13.sp)
                        TextButton(onClick = { showApps = true }, modifier = Modifier.semantics { contentDescription = "app-sounds:open" }) {
                            Text("graphic_eq", fontFamily = Symbols, fontSize = 18.sp, color = KColors.Amber, modifier = Modifier.padding(end = 6.dp))
                            Text(stringResource(R.string.app_sounds_open), color = KColors.Amber)
                        }
                    }
                    if (missing.isNotEmpty()) item {
                        Text(stringResource(R.string.obs_gone), color = KColors.Red, fontSize = 16.sp, modifier = Modifier.padding(top = 12.dp))
                    }
                    items(missing, key = { "gone:${it.first}" }) { (keyId, scene) ->
                        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                            Text(scene, color = KColors.Red, fontSize = 15.sp, modifier = Modifier.weight(1f))
                            TextButton(
                                onClick = { change("action" to "remove-key", "keyId" to keyId) },
                                modifier = Modifier.semantics { contentDescription = "gone:$keyId:remove" },
                            ) { Text(stringResource(R.string.obs_remove)) }
                        }
                    }
                }
            }
            TextButton(onClick = onClose, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.settings_close)) }
        }
    }

    if (showApps) AppSoundsDialog(vm) { showApps = false; reload++ }

    picking?.let { s ->
        Dialog(onDismissRequest = { picking = null }) {
            Column(Modifier.background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp).semantics { contentDescription = "pick-scene:${s.id}" }) {
                Text(s.name, color = KColors.Content, fontSize = 18.sp)
                LazyColumn(Modifier.weight(1f, fill = false)) {
                    items(listOf<String?>(null) + scenes) { sc ->
                        Text(
                            sc ?: stringResource(R.string.obs_none),
                            color = if (sc == s.scene) KColors.Amber else if (sc == null) KColors.Muted else KColors.Content, fontSize = 16.sp,
                            modifier = Modifier.fillMaxWidth().clickable { picking = null; change("action" to "set", "slot" to s.id, "scene" to sc) }
                                .padding(vertical = 12.dp, horizontal = 4.dp).semantics { contentDescription = "scene:${sc ?: ""}" },
                        )
                    }
                }
                TextButton(onClick = { picking = null }, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.edit_cancel)) }
            }
        }
    }

    pickingSource?.let { s ->
        Dialog(onDismissRequest = { pickingSource = null }) {
            Column(Modifier.background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp).semantics { contentDescription = "pick-source:${s.id}" }) {
                Text(s.name, color = KColors.Content, fontSize = 18.sp)
                LazyColumn(Modifier.weight(1f, fill = false)) {
                    items(listOf<String?>(null) + obsSources) { src ->
                        Text(
                            src ?: stringResource(R.string.obs_none),
                            color = if (src == s.source) KColors.Amber else if (src == null) KColors.Muted else KColors.Content, fontSize = 16.sp,
                            modifier = Modifier.fillMaxWidth().clickable { pickingSource = null; setSource(s.id, src) }
                                .padding(vertical = 12.dp, horizontal = 4.dp).semantics { contentDescription = "source:${src ?: ""}" },
                        )
                    }
                }
                TextButton(onClick = { pickingSource = null }, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.edit_cancel)) }
            }
        }
    }

    naming?.let { s ->
        var text by remember(s.id) { mutableStateOf(s.name) }
        Dialog(onDismissRequest = { naming = null }) {
            Column(Modifier.background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp)) {
                Text(stringResource(if (s.id.isEmpty()) R.string.obs_new_slot else R.string.obs_rename), color = KColors.Content, fontSize = 18.sp)
                OutlinedTextField(
                    text, { if (it.length <= 40) text = it }, singleLine = true,
                    modifier = Modifier.fillMaxWidth().semantics { contentDescription = "slot-name" },
                )
                Row(Modifier.align(Alignment.End)) {
                    TextButton(onClick = { naming = null }) { Text(stringResource(R.string.edit_cancel)) }
                    TextButton(
                        enabled = text.isNotBlank(),
                        onClick = {
                            naming = null
                            if (s.id.isEmpty()) change("action" to "add", "name" to text.trim())
                            else change("action" to "rename", "slot" to s.id, "name" to text.trim())
                        },
                        modifier = Modifier.semantics { contentDescription = "slot-name:ok" },
                    ) { Text(stringResource(R.string.edit_save)) }
                }
            }
        }
    }
}
