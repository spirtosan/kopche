package dev.kopche.deck.ui

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.InlineTextContent
import androidx.compose.foundation.text.appendInlineContent
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.Placeholder
import androidx.compose.ui.text.PlaceholderVerticalAlign
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.kopche.deck.R
import dev.kopche.deck.protocol.ChatLine
import dev.kopche.deck.state.ChatState

/**
 * M27: the chat tab. Read only: the newest line is at the bottom; while the person has scrolled up, the list stays
 * put and a "New messages" button brings them back down. Emotes are pictures from the PC (their name while loading).
 */
@Composable
fun ChatView(chat: ChatState, editing: Boolean) {
    Column(Modifier.fillMaxSize().semantics { contentDescription = "chat status:${chat.status} lines:${chat.lines.size}" }) {
        if (editing) Note(stringResource(R.string.chat_edit_note), KColors.Blue)
        when (chat.status) {
            "no-channel" -> Note(stringResource(R.string.chat_no_channel), KColors.Amber)
            "error" -> Note(stringResource(R.string.chat_error), KColors.Red)
            "live" -> if (chat.lines.isEmpty()) Note(stringResource(R.string.chat_empty, chat.channel ?: ""), KColors.GreySurface)
            else -> Note(stringResource(R.string.chat_connecting, chat.channel ?: ""), KColors.GreySurface)
        }
        Box(Modifier.weight(1f).fillMaxWidth()) {
            val list = rememberLazyListState()
            // Follow the newest line until the person scrolls up; back at the bottom, follow again.
            var follow by remember { mutableStateOf(true) }
            var unseen by remember { mutableIntStateOf(0) }
            LaunchedEffect(list) {
                snapshotFlow { list.isScrollInProgress to list.canScrollForward }.collect { (scrolling, more) ->
                    if (!more) { follow = true; unseen = 0 } else if (scrolling) follow = false
                }
            }
            val last = chat.lines.lastOrNull()?.id
            LaunchedEffect(last) {
                if (last == null) return@LaunchedEffect
                if (follow) list.scrollToItem(chat.lines.lastIndex) else unseen++
            }
            LaunchedEffect(follow) { if (follow && chat.lines.isNotEmpty()) list.scrollToItem(chat.lines.lastIndex) }
            LazyColumn(Modifier.fillMaxSize().padding(horizontal = 12.dp), state = list) {
                itemsIndexed(chat.lines, key = { _, l -> l.id }) { _, l -> ChatRow(l) }
            }
            if (!follow) {
                Row(
                    Modifier.align(Alignment.BottomCenter).padding(10.dp).clip(RoundedCornerShape(18.dp)).background(KColors.Amber)
                        .clickable { follow = true; unseen = 0 }
                        .semantics { contentDescription = "chat:newest" }
                        .padding(horizontal = 14.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text("arrow_downward", fontFamily = Symbols, fontSize = 18.sp, color = KColors.Background)
                    Spacer(Modifier.width(6.dp))
                    Text(stringResource(if (unseen > 0) R.string.chat_new else R.string.chat_newest), color = KColors.Background, fontSize = 14.sp)
                }
            }
        }
    }
}

@Composable
private fun Note(text: String, color: Color) {
    Text(
        text, color = KColors.Content, fontSize = 14.sp,
        modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 4.dp).clip(RoundedCornerShape(10.dp))
            .background(color.copy(alpha = 0.25f)).padding(horizontal = 12.dp, vertical = 8.dp),
    )
}

@Composable
private fun ChatRow(l: ChatLine) {
    val name = nameColor(l.user, l.color)
    val emotes = l.parts.mapNotNull { it.emote }.distinct()
    val text = buildAnnotatedString {
        if (l.kind != "event") {
            withStyle(SpanStyle(color = name, fontWeight = FontWeight.Bold)) { append(l.user) }
            withStyle(SpanStyle(color = KColors.Muted)) { append(if (l.kind == "me") " " else ": ") }
        }
        val style = when (l.kind) {
            "me" -> SpanStyle(color = name, fontStyle = FontStyle.Italic)
            "event" -> SpanStyle(color = KColors.Amber)
            else -> SpanStyle(color = KColors.Content)
        }
        withStyle(style) {
            for (p in l.parts) if (p.emote != null) appendInlineContent("e:${p.emote}", p.text) else append(p.text)
        }
    }
    val inline = emotes.associate { id ->
        "e:$id" to InlineTextContent(Placeholder(26.sp, 26.sp, PlaceholderVerticalAlign.TextCenter)) { alt ->
            val img = rememberEmote(id)
            if (img != null) Image(img, alt, Modifier.fillMaxSize())
            else Text(alt, color = KColors.Muted, fontSize = 9.sp, maxLines = 1)
        }
    }
    Text(
        text, inlineContent = inline, fontSize = 17.sp, lineHeight = 24.sp,
        modifier = Modifier.fillMaxWidth().padding(vertical = 3.dp).then(
            if (l.kind == "event") Modifier.clip(RoundedCornerShape(8.dp)).background(KColors.Amber.copy(alpha = 0.12f)).padding(horizontal = 8.dp, vertical = 4.dp)
            else Modifier,
        ).semantics { contentDescription = "chat:line:${l.id}" },
    )
}

private val Fallback = listOf(0xFFFF7F50, 0xFF1E90FF, 0xFF00FF7F, 0xFFDAA520, 0xFFFF69B4, 0xFF9ACD32, 0xFF5F9EA0, 0xFFB22222).map { Color(it) }

/** The name's colour, lightened so a dark one reads on the dark background; no colour = one picked from the name. */
internal fun nameColor(user: String, hex: String?): Color {
    val c = KColors.token(hex) ?: Fallback[Math.floorMod(user.lowercase().hashCode(), Fallback.size)]
    return if (c.luminance() < 0.25f) lerp(c, Color.White, 0.45f) else c
}
