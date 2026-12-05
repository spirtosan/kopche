package dev.kopche.deck.net

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import dev.kopche.deck.log.KLog
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.net.Inet4Address
import java.util.concurrent.ConcurrentLinkedQueue

/** A PC found on the network via mDNS (_kopche._tcp). */
data class FoundAgent(val agentId: String, val name: String, val host: String, val port: Int)

/**
 * Android NSD discovery of agents. Results are used to find the paired PC after its Wi-Fi address
 * changed, and shown on the pairing screen. Resolves one service at a time (NSD limitation on older Android).
 */
@Suppress("DEPRECATION") // resolveService: the replacement needs API 34; this works on 26+.
class Discovery(context: Context) {
    private val nsd = context.getSystemService(NsdManager::class.java)
    private val main = Handler(Looper.getMainLooper())
    private val _found = MutableStateFlow<Map<String, FoundAgent>>(emptyMap())
    val found: StateFlow<Map<String, FoundAgent>> = _found.asStateFlow()

    private var listener: NsdManager.DiscoveryListener? = null
    private val queue = ConcurrentLinkedQueue<NsdServiceInfo>()
    @Volatile private var resolving = false

    fun start() {
        if (listener != null || nsd == null) return
        val l = object : NsdManager.DiscoveryListener {
            override fun onDiscoveryStarted(serviceType: String) = KLog.d("NSD", "state" to "started")
            override fun onDiscoveryStopped(serviceType: String) = KLog.d("NSD", "state" to "stopped")
            override fun onStartDiscoveryFailed(serviceType: String, errorCode: Int) = KLog.w("NSD", "error" to "start-failed", "code" to errorCode)
            override fun onStopDiscoveryFailed(serviceType: String, errorCode: Int) = Unit
            override fun onServiceFound(info: NsdServiceInfo) {
                queue.add(info)
                resolveNext()
            }
            override fun onServiceLost(info: NsdServiceInfo) {
                _found.value = _found.value.filterValues { it.name != info.serviceName && it.host != info.host?.hostAddress }
            }
        }
        listener = l
        runCatching { nsd.discoverServices(SERVICE_TYPE, NsdManager.PROTOCOL_DNS_SD, l) }
            .onFailure { KLog.w("NSD", "error" to it.message); listener = null }
    }

    fun stop() {
        val l = listener ?: return
        listener = null
        runCatching { nsd?.stopServiceDiscovery(l) }
    }

    private fun resolveNext() {
        if (resolving) return
        val info = queue.poll() ?: return
        resolving = true
        nsd?.resolveService(info, object : NsdManager.ResolveListener {
            override fun onResolveFailed(serviceInfo: NsdServiceInfo, errorCode: Int) {
                resolving = false
                main.postDelayed({ resolveNext() }, 200)
            }

            override fun onServiceResolved(s: NsdServiceInfo) {
                resolving = false
                val host = (s.host as? Inet4Address)?.hostAddress
                val id = s.attributes["id"]?.toString(Charsets.UTF_8)
                val name = s.attributes["name"]?.toString(Charsets.UTF_8) ?: s.serviceName
                if (host != null && id != null) {
                    _found.value = _found.value + (id to FoundAgent(id, name, host, s.port))
                    KLog.i("NSD", "found" to id, "name" to name, "host" to host, "port" to s.port)
                }
                main.post { resolveNext() }
            }
        })
    }

    companion object {
        const val SERVICE_TYPE = "_kopche._tcp."
    }
}

/**
 * Calls [onChange] when the default network changes (Wi-Fi drop/rejoin). The callback fired right
 * after registration is ignored (first 3 s), and repeats for the same network are de-duplicated.
 */
class NetworkWatcher(context: Context, private val onChange: (String) -> Unit) {
    private val cm = context.getSystemService(ConnectivityManager::class.java)
    private var registeredAt = 0L
    private var last: Network? = null
    private val cb = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) = changed("available", network)
        override fun onLost(network: Network) = changed("lost", network)
    }

    private fun changed(what: String, network: Network) {
        if (SystemClock.elapsedRealtime() - registeredAt < 3_000) { last = network; return }
        if (what == "available" && network == last) return
        last = if (what == "available") network else null
        KLog.i("NET", "event" to what)
        onChange(what)
    }

    fun start() {
        registeredAt = SystemClock.elapsedRealtime()
        runCatching { cm?.registerDefaultNetworkCallback(cb) }
    }

    fun stop() {
        runCatching { cm?.unregisterNetworkCallback(cb) }
    }
}
