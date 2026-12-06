package dev.kopche.deck

import dev.kopche.deck.protocol.Chat
import dev.kopche.deck.protocol.ChatLine
import dev.kopche.deck.protocol.ChatPart
import dev.kopche.deck.protocol.Codec
import dev.kopche.deck.state.ChatState
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class ChatStateTest {
    private fun line(id: String) = ChatLine(id, 1, "twitch", "U", null, listOf(ChatPart("hi")))

    @Test fun replace_add_remove_and_keep() {
        var s = ChatState.apply(ChatState(), Chat("live", "chan", listOf(line("a"), line("b")), replace = true))
        s = ChatState.apply(s, Chat("live", "chan", listOf(line("c"))))
        assertEquals(listOf("a", "b", "c"), s.lines.map { it.id })
        s = ChatState.apply(s, Chat("live", "chan", remove = listOf("b")))
        assertEquals(listOf("a", "c"), s.lines.map { it.id })
        s = ChatState.apply(s, Chat("live", "chan", (1..300).map { line("n$it") }))
        assertEquals(ChatState.KEEP, s.lines.size)
        assertEquals("n300", s.lines.last().id)
        s = ChatState.apply(s, Chat("no-channel", replace = true))
        assertTrue(s.lines.isEmpty())
        assertEquals("no-channel", s.status)
    }

    @Test fun the_protocol_example_decodes() {
        val text = java.io.File(dev.kopche.deck.protocol.Schemas.dir, "examples/chat.json").readText()
        val m = Codec.decode(text) as Chat
        assertEquals("live", m.status)
        assertEquals("25", m.lines!![0].parts[1].emote)
        assertEquals("event", m.lines!![1].kind)
        dev.kopche.deck.protocol.Schemas.assertValidMessage(Codec.encode(m))
    }
}
