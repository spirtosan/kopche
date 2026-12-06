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
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import dev.kopche.deck.DeckViewModel
import dev.kopche.deck.R
import dev.kopche.deck.protocol.Layout
import kotlinx.coroutines.launch

/** A name window: a new or existing tab (with an icon) or page. */
private data class Naming(val tab: Boolean, val profileId: String?, val pageId: String?, val name: String, val icon: String?)

/**
 * M13 "Tabs and pages" (edit mode → Tabs): every tab of the layout with its pages; add, rename, reorder and delete
 * them. Same requests as the PC editor (protocol §5.4 M9); the list follows the layout the PC sends back.
 */
@Composable
fun TabsPagesDialog(vm: DeckViewModel, layout: Layout?, onClose: () -> Unit) {
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    var open by remember { mutableStateOf<String?>(null) }      // tab whose pages are shown
    var deleting by remember { mutableStateOf<String?>(null) }  // "tab:<id>" or "page:<tab>/<page>" waiting for a second tap
    var naming by remember { mutableStateOf<Naming?>(null) }
    var pickIcon by remember { mutableStateOf(false) }

    fun run(op: String, profileId: String? = null, pageId: String? = null, name: String? = null, icon: String? = null, index: Int? = null) = scope.launch {
        deleting = null
        val r = vm.layoutChange(op, profileId, pageId, name, icon, index)
        if (!r.ok) android.widget.Toast.makeText(context, r.error?.message ?: "?", android.widget.Toast.LENGTH_LONG).show()
    }

    val profiles = layout?.profiles.orEmpty()
    val maxTabs = dev.kopche.deck.state.TabLimit.max(androidx.compose.ui.platform.LocalConfiguration.current.screenWidthDp)
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Column(
            Modifier.fillMaxSize().padding(16.dp).background(KColors.Surface, RoundedCornerShape(20.dp)).padding(16.dp)
                .semantics { contentDescription = "tabs" },
        ) {
            Text(stringResource(R.string.tabs_title), color = KColors.Content, fontSize = 20.sp)
            Box(Modifier.weight(1f)) {
                LazyColumn {
                    item {
                        Text(stringResource(R.string.tabs_note), color = KColors.Muted, fontSize = 13.sp)
                        Spacer(Modifier.height(8.dp))
                    }
                    profiles.forEachIndexed { i, p ->
                        item(key = "tab:${p.id}") {
                            val confirm = deleting == "tab:${p.id}"
                            Row(
                                Modifier.fillMaxWidth().padding(vertical = 2.dp).clip(RoundedCornerShape(10.dp))
                                    .background(if (open == p.id) KColors.GreySurface else KColors.Background)
                                    .clickable { open = if (open == p.id) null else p.id }.padding(start = 10.dp)
                                    .semantics { contentDescription = "tabs:tab:${p.id}" },
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(p.icon ?: "tab", fontFamily = Symbols, fontSize = 22.sp, color = KColors.Content)
                                Spacer(Modifier.width(10.dp))
                                Text(
                                    if (confirm) stringResource(R.string.tabs_delete_again) else p.name,
                                    color = if (confirm) KColors.Red else KColors.Content, fontSize = 16.sp, maxLines = 1,
                                    overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f),
                                )
                                RowButtons(
                                    tag = "tabs:tab:${p.id}", first = i == 0, last = i == profiles.lastIndex, only = profiles.size == 1, confirm = confirm,
                                    onUp = { run("profile-update", p.id, index = i - 1) },
                                    onDown = { run("profile-update", p.id, index = i + 1) },
                                    onRename = { naming = Naming(true, p.id, null, p.name, p.icon) },
                                    onDelete = { if (confirm) run("profile-delete", p.id) else deleting = "tab:${p.id}" },
                                )
                            }
                        }
                        if (open == p.id && !p.isChat) {
                            // An overflow page ("p1.2", keys that did not fit this screen) is the same page in the file.
                            val pages = p.pages.map { it.id.substringBefore('.') }.distinct()
                            pages.forEachIndexed { j, base ->
                                item(key = "page:${p.id}/$base") {
                                    val name = p.pages.firstOrNull { it.id == base }?.name
                                    val confirm = deleting == "page:${p.id}/$base"
                                    Row(
                                        Modifier.fillMaxWidth().padding(start = 28.dp).semantics { contentDescription = "tabs:page:${p.id}/$base" },
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Text(
                                            if (confirm) stringResource(R.string.tabs_delete_again) else name ?: stringResource(R.string.tabs_page, j + 1),
                                            color = if (confirm) KColors.Red else KColors.Content, fontSize = 15.sp, maxLines = 1,
                                            overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f),
                                        )
                                        RowButtons(
                                            tag = "tabs:page:${p.id}/$base", first = j == 0, last = j == pages.lastIndex, only = pages.size == 1, confirm = confirm,
                                            onUp = { run("page-update", p.id, base, index = j - 1) },
                                            onDown = { run("page-update", p.id, base, index = j + 1) },
                                            onRename = { naming = Naming(false, p.id, base, name.orEmpty(), null) },
                                            onDelete = { if (confirm) run("page-delete", p.id, base) else deleting = "page:${p.id}/$base" },
                                        )
                                    }
                                }
                            }
                            item(key = "page-add:${p.id}") {
                                TextButton(onClick = { naming = Naming(false, p.id, null, "", null) },
                                    modifier = Modifier.padding(start = 20.dp).semantics { contentDescription = "tabs:page-add:${p.id}" }) {
                                    Text("+ " + stringResource(R.string.tabs_add_page))
                                }
                            }
                        }
                    }
                    item { Row {
                        TextButton(onClick = { naming = Naming(true, null, null, "", null) }, modifier = Modifier.semantics { contentDescription = "tabs:add" }) {
                            Text("+ " + stringResource(R.string.tabs_add))
                        }
                    // M27: one chat tab (the PC refuses a second one). Next to "Add tab", so it is seen without scrolling.
                    if (profiles.none { it.isChat }) {
                        TextButton(onClick = {
                            scope.launch {
                                val r = vm.addChatTab()
                                // Tabs picked by hand on this phone: show the chat tab at the top too, if there is room.
                                val id = (r.data?.get("profileId") as? kotlinx.serialization.json.JsonPrimitive)?.content
                                val shown = layout?.profilesShown
                                if (r.ok && id != null && shown != null && shown.size < maxTabs) vm.setDeviceSettings(profilesShown = shown + id)
                                if (!r.ok) android.widget.Toast.makeText(context, r.error?.message ?: "?", android.widget.Toast.LENGTH_LONG).show()
                            }
                        }, modifier = Modifier.semantics { contentDescription = "tabs:add-chat" }) {
                            Text("+ " + stringResource(R.string.tabs_add_chat))
                        }
                    }
                    } }
                }
            }
            Row(Modifier.fillMaxWidth()) {
                Spacer(Modifier.weight(1f))
                Button(onClick = onClose, modifier = Modifier.semantics { contentDescription = "tabs:close" }) { Text(stringResource(R.string.edit_done)) }
            }
        }
    }

    naming?.let { n ->
        var text by remember(n) { mutableStateOf(n.name) }
        var icon by remember(n) { mutableStateOf(n.icon) }
        fun save() {
            if (n.tab && text.isBlank()) return
            val name = text.trim()
            when {
                n.tab && n.profileId == null -> run("profile-add", name = name, icon = icon)
                n.tab -> run("profile-update", n.profileId, name = name, icon = icon ?: "")
                n.pageId == null -> run("page-add", n.profileId, name = name.ifEmpty { null })
                else -> run("page-update", n.profileId, n.pageId, name = name)
            }
            naming = null
        }
        Dialog(onDismissRequest = { naming = null }) {
            Column(Modifier.background(KColors.Surface, RoundedCornerShape(16.dp)).padding(16.dp).semantics { contentDescription = "tabs:naming" }) {
                OutlinedTextField(
                    value = text, onValueChange = { text = it.take(40) }, singleLine = true,
                    label = { Text(stringResource(if (n.tab) R.string.tabs_name else R.string.tabs_page_name)) },
                    // The keyboard can cover Save (a phone in landscape): its Done key saves too.
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
                    keyboardActions = KeyboardActions(onDone = { save() }),
                    modifier = Modifier.fillMaxWidth().semantics { contentDescription = "tabs:name" },
                )
                if (n.tab) Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(R.string.edit_icon), color = KColors.Muted, fontSize = 14.sp, modifier = Modifier.width(90.dp))
                    icon?.let { KeyIcon(it, 28.dp, KColors.Content) }
                    TextButton(onClick = { pickIcon = true }, modifier = Modifier.semantics { contentDescription = "tabs:icon" }) { Text(stringResource(R.string.edit_choose_icon)) }
                }
                Row(Modifier.fillMaxWidth()) {
                    Spacer(Modifier.weight(1f))
                    TextButton(onClick = { naming = null }) { Text(stringResource(R.string.edit_cancel)) }
                    Button(
                        enabled = !n.tab || text.isNotBlank(),
                        onClick = { save() },
                        modifier = Modifier.semantics { contentDescription = "tabs:save" },
                    ) { Text(stringResource(R.string.edit_save)) }
                }
            }
        }
        if (pickIcon) {
            IconPickerDialog(vm, onClose = { pickIcon = false }) { chosen -> icon = chosen; pickIcon = false }
        }
    }
}

@Composable
private fun RowButtons(
    tag: String, first: Boolean, last: Boolean, only: Boolean, confirm: Boolean,
    onUp: () -> Unit, onDown: () -> Unit, onRename: () -> Unit, onDelete: () -> Unit,
) {
    IconButton(onClick = onUp, enabled = !first, modifier = Modifier.semantics { contentDescription = "$tag:up" }) {
        Text("arrow_upward", fontFamily = Symbols, fontSize = 20.sp, color = if (first) KColors.GreySurface else KColors.Content)
    }
    IconButton(onClick = onDown, enabled = !last, modifier = Modifier.semantics { contentDescription = "$tag:down" }) {
        Text("arrow_downward", fontFamily = Symbols, fontSize = 20.sp, color = if (last) KColors.GreySurface else KColors.Content)
    }
    IconButton(onClick = onRename, modifier = Modifier.semantics { contentDescription = "$tag:rename" }) {
        Text("edit", fontFamily = Symbols, fontSize = 20.sp, color = KColors.Content)
    }
    IconButton(onClick = onDelete, enabled = !only, modifier = Modifier.semantics { contentDescription = "$tag:delete" }) {
        Text(if (confirm) "delete_forever" else "delete", fontFamily = Symbols, fontSize = 20.sp, color = if (only) KColors.GreySurface else KColors.Red)
    }
}
