package dev.kopche.deck.net

import android.os.SystemClock
import dev.kopche.deck.log.KLog
import dev.kopche.deck.protocol.Auth
import dev.kopche.deck.protocol.AuthError
import dev.kopche.deck.protocol.AuthOk
import dev.kopche.deck.protocol.Codec
import dev.kopche.deck.protocol.Hello
import dev.kopche.deck.protocol.Message
import dev.kopche.deck.protocol.PROTOCOL_VERSION
import dev.kopche.deck.protocol.PairOk
import dev.kopche.deck.protocol.PairRequest
import dev.kopche.deck.protocol.Ping
import dev.kopche.deck.protocol.Pong
import dev.kopche.deck.protocol.ProtocolException
import dev.kopche.deck.protocol.Unknown
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicLong
import kotlin.coroutines.coroutineContext

/** What the connection reports to the app. Called on the connection's coroutine (main thread). */
interface DeckConnectionListener {
    fun onConnecting(host: String, transport: String)
    fun onConnected(hello: Hello, ok: AuthOk, host: String, transport: String)
    /** [rejected] is set when retrying makes no sense (unpaired, revoked, replaced, wrong protocol). */
    fun onDisconnected(rejected: String?)
    /** Pairing succeeded: store the credentials. Return the Auth to send next. */
    fun onPaired(hello: Hello, ok: PairOk, host: String): Auth
    fun onMessage(m: Message)
    fun onRtt(ms: Long)
}

/**
 * The deck's link to its agent (docs/protocol.md §1, §4).
 *
 * Each attempt picks a host: USB (127.0.0.1 via adb reverse) first, then known Wi-Fi addresses and
 * mDNS results, by probing GET /info in parallel and taking the best one that is really our agent.
 * While on Wi-Fi it re-probes USB every 10 s and switches when the cable appears.
 *
 * Liveness: app ping every intervalMs (3 s), dead if no pong within timeoutMs (2 s): we cancel the socket
 * ourselves (hard fallback). Reconnect with backoff 0.5/1/2/4/5 s; [kick] skips the wait (network change).
 * Each session is a single event loop, so callbacks never race.
 */
class DeckConnection(
    private val scope: CoroutineScope,
    private val listener: DeckConnectionListener,
    private val authFactory: (transport: String) -> Auth?,
    private val pairRequestFactory: (secret: String) -> PairRequest,
    private val stateSeq: () -> Long,
    private val extraHosts: () -> List<String> = { emptyList() },
    private val clock: () -> Long = { SystemClock.elapsedRealtime() },
    client: OkHttpClient? = null,
) {
    private val client = client ?: OkHttpClient.Builder()
        .connectTimeout(5, TimeUnit.SECONDS)
        .writeTimeout(5, TimeUnit.SECONDS)
        .readTimeout(0, TimeUnit.MILLISECONDS)
        .pingInterval(20, TimeUnit.SECONDS) // transport-level second layer
        .build()
    private val probeClient = this.client.newBuilder()
        .connectTimeout(PROBE_TIMEOUT_MS, TimeUnit.MILLISECONDS)
        .readTimeout(PROBE_TIMEOUT_MS, TimeUnit.MILLISECONDS)
        .callTimeout(PROBE_TIMEOUT_MS, TimeUnit.MILLISECONDS)
        .pingInterval(0, TimeUnit.SECONDS)
        .build()

    private var job: Job? = null
    @Volatile private var socket: WebSocket? = null
    @Volatile private var authed = false
    private val pingIds = AtomicLong()
    private val kicks = Channel<Unit>(Channel.CONFLATED)

    val isLive: Boolean get() = authed && socket != null

    fun start(target: AgentTarget) {
        stop()
        job = scope.launch { loop(target) }
    }

    fun stop() {
        job?.cancel()
        job = null
        socket?.close(1000, "bye")
        socket = null
        authed = false
    }

    /** Network changed: retry now instead of waiting for the backoff. */
    fun kick() { kicks.trySend(Unit) }

    fun send(m: Message): Boolean {
        val ws = socket ?: return false
        if (!authed) return false
        return ws.send(Codec.encode(m))
    }

    private suspend fun loop(initial: AgentTarget) {
        var target = initial
        var attempt = 0
        while (coroutineContext.isActive) {
            val host = pickHost(target)
            val end = if (host == null) {
                listener.onConnecting(target.hosts.firstOrNull() ?: target.agentName, "wifi")
                SessionEnd("no reachable address", wasAuthed = false)
            } else {
                val transport = transportOf(host)
                listener.onConnecting(host, transport)
                KLog.i("CONN", "state" to "connecting", "host" to host, "port" to target.port, "transport" to transport, "attempt" to attempt)
                runSession(host, target, transport)
            }
            listener.onDisconnected(if (end.retry) null else end.rejected)
            KLog.i("CONN", "state" to "disconnected", "reason" to end.reason)
            if (!end.retry) return
            if (end.paired) target = target.copy(pairingSecret = null) // secret is single-use
            if (end.wasAuthed) attempt = 0
            if (end.switchNow) continue
            withTimeoutOrNull(BACKOFF_MS[attempt.coerceAtMost(BACKOFF_MS.size - 1)]) { kicks.receive() }
            attempt++
        }
    }

    // ---------- host choice ----------

    private fun transportOf(host: String) = if (host == USB_HOST || host == "localhost") "usb" else "wifi"

    /** Probes all candidates in parallel; returns the highest-priority one that answers as our agent. */
    private suspend fun pickHost(target: AgentTarget): String? = coroutineScope {
        val candidates = (listOf(USB_HOST) + target.hosts + extraHosts()).distinct()
        val probes = candidates.map { h -> h to async(Dispatchers.IO) { probe(h, target.port, target.agentId) } }
        for ((h, p) in probes) if (p.await()) {
            probes.forEach { it.second.cancel() }
            return@coroutineScope h
        }
        KLog.d("CONN", "probe" to "none", "tried" to candidates.joinToString(","))
        null
    }

    private suspend fun probe(host: String, port: Int, agentId: String): Boolean = withContext(Dispatchers.IO) {
        runCatching {
            probeClient.newCall(Request.Builder().url("http://$host:$port/info").build()).execute().use { r ->
                r.isSuccessful && r.body?.string()?.let { Codec.json.parseToJsonElement(it) }
                    ?.let { (it as? kotlinx.serialization.json.JsonObject)?.get("agentId")?.toString()?.trim('"') } == agentId
            }
        }.getOrDefault(false)
    }

    // ---------- one session ----------

    private data class SessionEnd(
        val reason: String,
        val wasAuthed: Boolean,
        val rejected: String? = null,
        val retry: Boolean = true,
        val paired: Boolean = false,
        val switchNow: Boolean = false,
    )

    private sealed interface Ev {
        data object Open : Ev
        data class Text(val text: String) : Ev
        data class Closed(val code: Int, val reason: String) : Ev
        data class Failed(val error: String) : Ev
        data object UsbAvailable : Ev
    }

    private suspend fun runSession(host: String, target: AgentTarget, transport: String): SessionEnd {
        val events = Channel<Ev>(Channel.UNLIMITED)
        val request = Request.Builder().url("ws://$host:${target.port}/deck").build()
        val ws = client.newWebSocket(request, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) { events.trySend(Ev.Open) }
            override fun onMessage(webSocket: WebSocket, text: String) { events.trySend(Ev.Text(text)) }
            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                webSocket.close(1000, null)
                events.trySend(Ev.Closed(code, reason))
            }
            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) { events.trySend(Ev.Closed(code, reason)) }
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) { events.trySend(Ev.Failed(t.message ?: t.javaClass.simpleName)) }
        })
        socket = ws
        authed = false

        var hello: Hello? = null
        var paired = false
        var intervalMs = 3_000L
        var timeoutMs = 2_000L
        val handshakeDeadline = clock() + HANDSHAKE_MS
        var nextPingAt = Long.MAX_VALUE
        var pongDeadline = Long.MAX_VALUE
        var nextUsbProbeAt = if (transport == "wifi") clock() + USB_REPROBE_MS else Long.MAX_VALUE
        var outstandingPing: String? = null
        var usbProbe: Job? = null

        fun end(reason: String, rejected: String? = null, retry: Boolean = true, switchNow: Boolean = false): SessionEnd {
            ws.cancel()
            if (socket === ws) socket = null
            val was = authed
            authed = false
            return SessionEnd(reason, was, rejected, retry, paired, switchNow)
        }

        try {
            while (true) {
                val now = clock()
                if (!authed && now >= handshakeDeadline) return end("handshake-timeout")
                if (authed && now >= pongDeadline) {
                    KLog.w("CONN", "event" to "pong-timeout", "ping" to outstandingPing)
                    return end("pong-timeout")
                }
                if (authed && outstandingPing == null && now >= nextPingAt) {
                    val id = "h-" + pingIds.incrementAndGet()
                    ws.send(Codec.encode(Ping(id, System.currentTimeMillis(), stateSeq())))
                    outstandingPing = id
                    pongDeadline = now + timeoutMs
                    nextPingAt = now + intervalMs
                }
                if (authed && now >= nextUsbProbeAt && usbProbe?.isActive != true) {
                    nextUsbProbeAt = now + USB_REPROBE_MS
                    usbProbe = scope.launch { if (probe(USB_HOST, target.port, target.agentId)) events.trySend(Ev.UsbAvailable) }
                }
                val wakeAt = if (authed) minOf(pongDeadline, nextPingAt, nextUsbProbeAt) else handshakeDeadline
                val ev = withTimeoutOrNull((wakeAt - clock()).coerceAtLeast(1)) { events.receive() } ?: continue

                when (ev) {
                    Ev.Open -> Unit
                    Ev.UsbAvailable -> {
                        KLog.i("CONN", "event" to "usb-available", "action" to "switching")
                        return end("switch to USB", switchNow = true)
                    }
                    is Ev.Failed -> return end("failure: ${ev.error}")
                    is Ev.Closed -> return when (ev.code) {
                        4401 -> end("rejected ${ev.reason}", rejected = ev.reason.ifBlank { "auth" }, retry = false)
                        4426 -> end("unsupported protocol", rejected = "unsupported-protocol", retry = false)
                        4409 -> end("replaced by another session", rejected = "replaced", retry = false)
                        else -> end("closed ${ev.code} ${ev.reason}")
                    }
                    is Ev.Text -> {
                        val m = try {
                            Codec.decode(ev.text)
                        } catch (e: ProtocolException) {
                            KLog.w("PROTO", "error" to e.message)
                            continue
                        }
                        when {
                            m is Hello -> {
                                hello = m
                                if (PROTOCOL_VERSION !in m.protocols) return end("unsupported protocol", "unsupported-protocol", retry = false)
                                if (m.agentId != target.agentId) return end("different PC at $host (${m.agentName})")
                                val secret = target.pairingSecret
                                val auth = if (secret == null) authFactory(transport) else null
                                when {
                                    auth != null -> ws.send(Codec.encode(auth))
                                    secret != null -> {
                                        KLog.i("PAIR", "state" to "requesting", "agent" to m.agentName)
                                        ws.send(Codec.encode(pairRequestFactory(secret)))
                                    }
                                    else -> return end("not paired", rejected = "unknown-device", retry = false)
                                }
                            }
                            m is PairOk -> {
                                paired = true
                                KLog.i("PAIR", "state" to "paired", "device" to m.deviceId, "name" to m.deviceName)
                                ws.send(Codec.encode(listener.onPaired(hello!!, m, host).copy(transport = transport)))
                            }
                            m is AuthOk -> {
                                authed = true
                                intervalMs = m.heartbeat.intervalMs.toLong()
                                timeoutMs = m.heartbeat.timeoutMs.toLong()
                                nextPingAt = clock() + intervalMs
                                KLog.i("CONN", "state" to "connected", "transport" to transport, "host" to host, "agent" to hello?.agentName, "version" to hello?.agentVersion)
                                listener.onConnected(hello!!, m, host, transport)
                            }
                            m is AuthError -> {
                                KLog.w("CONN", "event" to "auth-error", "code" to m.code)
                                return end("auth-error ${m.code}", rejected = m.code, retry = m.code == "handshake-timeout")
                            }
                            m is Pong -> {
                                if (m.id == outstandingPing) {
                                    outstandingPing = null
                                    pongDeadline = Long.MAX_VALUE
                                    listener.onRtt(System.currentTimeMillis() - m.ts)
                                }
                            }
                            m is Unknown -> KLog.d("PROTO", "ignored" to m.type)
                            authed -> listener.onMessage(m)
                        }
                    }
                }
            }
        } finally {
            usbProbe?.cancel()
            if (socket === ws) {
                ws.cancel()
                socket = null
                authed = false
            }
        }
    }

    companion object {
        const val USB_HOST = "127.0.0.1"
        val BACKOFF_MS = longArrayOf(500, 1_000, 2_000, 4_000, 5_000)
        const val HANDSHAKE_MS = 10_000L
        const val PROBE_TIMEOUT_MS = 800L
        const val USB_REPROBE_MS = 10_000L
    }
}
