package dev.kopche.deck.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Checkbox
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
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
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

private data class AppItem(val exe: String, val name: String, val icon: String, val running: Boolean, val ready: Boolean, val source: String?)

/**
 * M23 "Create OBS audio sources for me" (OBS setup → Program sounds for the stream): tick programs (running now,
 * often used, or a typed name — the PC's files can't be browsed from the phone), confirm "I will add these sources and
 * mute Desktop Audio", and Undo. The same section (obs.appaudio) as the PC editor.
 */
@Composable
fun AppSoundsDialog(vm: DeckViewModel, onClose: () -> Unit) {
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    var reload by remember { mutableIntStateOf(0) }
    var data by remember { mutableStateOf<JsonObject?>(null) }
    val picked = remember { mutableStateListOf<String>() }
    val typed = remember { mutableStateListOf<AppItem>() }
    var own by remember { mutableStateOf("") }
    var confirming by remember { mutableStateOf<List<AppItem>?>(null) }
    LaunchedEffect(reload) { vm.section("obs.appaudio").let { if (it.ok) data = it.data } }

    fun toast(text: String) = android.widget.Toast.makeText(context, text, android.widget.Toast.LENGTH_LONG).show()
    val d = data
    val apps = d?.get("apps")?.jsonArray?.map { it.jsonObject }?.map {
        AppItem(
            it["exe"]!!.jsonPrimitive.content, it["name"]?.jsonPrimitive?.contentOrNull ?: "", it["icon"]?.jsonPrimitive?.contentOrNull ?: "apps",
            it["running"]?.jsonPrimitive?.booleanOrNull == true, it["ready"]?.jsonPrimitive?.booleanOrNull == true, it["source"]?.jsonPrimitive?.contentOrNull,
        )
    }.orEmpty() + typed.filter { t -> d?.get("apps")?.jsonArray?.none { it.jsonObject["exe"]?.jsonPrimitive?.content.equals(t.exe, true) } != false }
    val connected = d?.get("connected")?.jsonPrimitive?.booleanOrNull == true
    val undo = d?.get("undo")?.jsonObject?.get("sources")?.jsonArray?.mapNotNull { it.jsonPrimitive.contentOrNull }
    val doneText = stringResource(R.string.app_sounds_done)
    val undoneText = stringResource(R.string.app_sounds_undone)

    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(
            Modifier.fillMaxSize().padding(16.dp).background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp)
                .semantics { contentDescription = "app-sounds" },
        ) {
            Text(stringResource(R.string.app_sounds_title), color = KColors.Content, fontSize = 20.sp)
            Box(Modifier.weight(1f)) {
                if (d == null) Text(stringResource(R.string.edit_loading), color = KColors.Muted)
                else LazyColumn {
                    item { Text(stringResource(R.string.app_sounds_note), color = KColors.Muted, fontSize = 13.sp) }
                    if (!connected) item { Text(stringResource(R.string.app_sounds_closed), color = KColors.Red, fontSize = 14.sp) }
                    if (undo != null) item {
                        TextButton(
                            onClick = {
                                scope.launch {
                                    val r = vm.sectionChange("obs.appaudio", JsonObject(mapOf("action" to JsonPrimitive("undo"))))
                                    toast(if (r.ok) undoneText else r.error?.message ?: "?")
                                    reload++
                                }
                            },
                            modifier = Modifier.semantics { contentDescription = "app-sounds:undo" },
                        ) { Text(stringResource(R.string.app_sounds_undo, undo.joinToString(", ")), color = KColors.Amber) }
                    }
                    for ((title, list) in listOf(
                        R.string.app_sounds_running to apps.filter { it.running },
                        R.string.app_sounds_ready to apps.filter { !it.running && it.ready },
                        R.string.app_sounds_other to apps.filter { !it.running && !it.ready },
                    )) {
                        if (list.isEmpty()) continue
                        item { Text(stringResource(title), color = KColors.Amber, fontSize = 15.sp, modifier = Modifier.padding(top = 10.dp)) }
                        items(list, key = { "app:${it.exe.lowercase()}" }) { a ->
                            val on = a.source != null || a.exe.lowercase() in picked
                            Row(
                                Modifier.fillMaxWidth().clickable(enabled = a.source == null) {
                                    if (on) picked.remove(a.exe.lowercase()) else picked.add(a.exe.lowercase())
                                }.padding(vertical = 2.dp).semantics { contentDescription = "app:${a.exe}" },
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Checkbox(checked = on, onCheckedChange = null, enabled = a.source == null)
                                Text(a.icon, fontFamily = Symbols, fontSize = 18.sp, color = KColors.Muted, modifier = Modifier.padding(end = 8.dp))
                                Text(
                                    if (a.source != null) "${a.name} · " + stringResource(R.string.app_sounds_has) else a.name,
                                    color = if (a.source != null) KColors.Muted else KColors.Content, fontSize = 15.sp,
                                )
                            }
                        }
                    }
                    item {
                        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 8.dp)) {
                            OutlinedTextField(
                                own, { if (it.length <= 60) own = it }, singleLine = true,
                                placeholder = { Text(stringResource(R.string.app_sounds_type)) },
                                modifier = Modifier.weight(1f).semantics { contentDescription = "app-sounds:own" },
                            )
                            TextButton(onClick = {
                                val name = own.trim().substringAfterLast('\\').substringAfterLast('/')
                                if (name.isNotEmpty()) {
                                    val exe = if (name.endsWith(".exe", true)) name else "$name.exe"
                                    if (apps.none { it.exe.equals(exe, true) }) typed.add(AppItem(exe, exe.dropLast(4), "apps", false, false, null))
                                    if (exe.lowercase() !in picked) picked.add(exe.lowercase())
                                    own = ""
                                }
                            }) { Text(stringResource(R.string.app_sounds_add)) }
                        }
                    }
                }
            }
            Row(Modifier.align(Alignment.End)) {
                TextButton(onClick = onClose) { Text(stringResource(R.string.settings_close)) }
                TextButton(
                    enabled = connected && picked.isNotEmpty(),
                    onClick = { confirming = apps.filter { it.source == null && it.exe.lowercase() in picked } },
                    modifier = Modifier.semantics { contentDescription = "app-sounds:create" },
                ) { Text(stringResource(R.string.app_sounds_create)) }
            }
        }
    }

    confirming?.let { list ->
        AlertDialog(
            onDismissRequest = { confirming = null },
            title = { Text(stringResource(R.string.app_sounds_confirm_title)) },
            text = { Text(stringResource(R.string.app_sounds_confirm, list.joinToString("\n") { "• ${it.name} (${it.exe})" })) },
            confirmButton = {
                TextButton(onClick = {
                    confirming = null
                    scope.launch {
                        val change = JsonObject(mapOf(
                            "action" to JsonPrimitive("create"),
                            "apps" to JsonArray(list.map { JsonPrimitive(it.exe) }),
                            "muteDesktop" to JsonPrimitive(true),
                        ))
                        val r = vm.sectionChange("obs.appaudio", change)
                        val created = r.data?.get("created")?.jsonArray?.mapNotNull { it.jsonPrimitive.contentOrNull }.orEmpty()
                        toast(if (r.ok) doneText.format(created.joinToString(", ")) else r.error?.message ?: "?")
                        picked.clear(); typed.clear()
                        reload++
                    }
                }, modifier = Modifier.semantics { contentDescription = "app-sounds:ok" }) { Text("OK") }
            },
            dismissButton = { TextButton(onClick = { confirming = null }) { Text(stringResource(R.string.edit_cancel)) } },
        )
    }
}
