package dev.kopche.deck.state

import dev.kopche.deck.protocol.Chat
import dev.kopche.deck.protocol.ChatLine

/** M27: what the chat tab shows. [status] as the PC says it (live / connecting / error / no-channel / off). */
data class ChatState(
    val status: String = "off",
    val channel: String? = null,
    val lines: List<ChatLine> = emptyList(),
) {
    companion object {
        /** The phone keeps a bit more than the PC sends at the start, so scrolling up shows a little history. */
        const val KEEP = 200

        fun apply(s: ChatState, m: Chat): ChatState {
            var lines = if (m.replace == true) m.lines.orEmpty() else s.lines + m.lines.orEmpty()
            m.remove?.takeIf { it.isNotEmpty() }?.toSet()?.let { gone -> lines = lines.filterNot { it.id in gone } }
            if (lines.size > KEEP) lines = lines.takeLast(KEEP)
            // A new channel starts fresh (the PC sends replace then anyway).
            return ChatState(m.status, m.channel, lines)
        }
    }
}
