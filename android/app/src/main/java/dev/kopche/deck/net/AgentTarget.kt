package dev.kopche.deck.net

import java.net.URI
import java.net.URLDecoder

/** Where to find one agent: from the pairing QR, the pairing store and mDNS. */
data class AgentTarget(
    val agentId: String,
    val agentName: String,
    val hosts: List<String>,
    val port: Int,
    /** Only set while pairing (from the QR code). */
    val pairingSecret: String? = null,
)

/** Parses `kopche://pair?v=1&a=<id>&n=<name>&h=<ip,ip>&p=<port>&s=<secret>` (docs/protocol.md §6). */
object QrPayload {
    fun parse(text: String): AgentTarget? = runCatching {
        val uri = URI(text.trim())
        if (uri.scheme != "kopche" || uri.host != "pair") return null
        val q = (uri.rawQuery ?: return null).split('&').mapNotNull {
            val i = it.indexOf('=')
            if (i <= 0) null else it.substring(0, i) to URLDecoder.decode(it.substring(i + 1), "UTF-8")
        }.toMap()
        if (q["v"] != "1") return null
        val secret = q["s"]?.takeIf { Regex("^[A-Za-z0-9_-]{16,64}$").matches(it) } ?: return null
        AgentTarget(
            agentId = q["a"]?.takeIf { it.isNotBlank() } ?: return null,
            agentName = q["n"].orEmpty().ifBlank { "PC" },
            hosts = q["h"].orEmpty().split(',').map { it.trim() }.filter { it.isNotEmpty() },
            port = q["p"]?.toIntOrNull()?.takeIf { it in 1..65535 } ?: return null,
            pairingSecret = secret,
        )
    }.getOrNull()
}
