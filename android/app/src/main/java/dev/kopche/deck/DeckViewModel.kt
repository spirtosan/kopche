package dev.kopche.deck

import android.app.Application
import android.content.Context
import android.os.Build
import android.os.SystemClock
import android.view.View
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import dev.kopche.deck.feedback.Feedback
import dev.kopche.deck.feedback.FeedbackSettings
import dev.kopche.deck.feedback.Fx
import dev.kopche.deck.log.KLog
import dev.kopche.deck.net.DeckConnection
import dev.kopche.deck.net.DeckConnectionListener
import dev.kopche.deck.protocol.ActionStatus
import dev.kopche.deck.ui.ScreenSettings
import dev.kopche.deck.protocol.Auth
import dev.kopche.deck.protocol.AuthOk
import dev.kopche.deck.protocol.DeviceStatus
import dev.kopche.deck.protocol.DeviceInfo
import dev.kopche.deck.protocol.DeviceSettings
import dev.kopche.deck.protocol.Catalog
import dev.kopche.deck.protocol.EditKey
import dev.kopche.deck.protocol.Editor
import dev.kopche.deck.protocol.EditorError
import dev.kopche.deck.protocol.EditorResult
import dev.kopche.deck.protocol.KeyDetail
import dev.kopche.deck.protocol.OptionItem
import dev.kopche.deck.protocol.OptionList
import dev.kopche.deck.protocol.Grid
import dev.kopche.deck.protocol.Hello
import dev.kopche.deck.protocol.Layout
import dev.kopche.deck.protocol.LayoutKey
import dev.kopche.deck.protocol.Message
import dev.kopche.deck.protocol.Navigate
import dev.kopche.deck.protocol.PROTOCOL_VERSION
import dev.kopche.deck.protocol.Press
import dev.kopche.deck.protocol.Resync
import dev.kopche.deck.protocol.ScreenInfo
import dev.kopche.deck.protocol.StateSnapshot
import dev.kopche.deck.protocol.StateUpdate
import dev.kopche.deck.state.Conn
import dev.kopche.deck.state.DeckReducer
import dev.kopche.deck.state.DeckState
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.util.Locale
import dev.kopche.deck.net.AgentTarget
import dev.kopche.deck.net.Discovery
import dev.kopche.deck.net.NetworkWatcher
import dev.kopche.deck.net.QrPayload
import dev.kopche.deck.protocol.PairOk
import dev.kopche.deck.protocol.PairRequest
import dev.kopche.deck.store.Pairing
import dev.kopche.deck.store.PairingStore

class DeckViewModel(app: Application) : AndroidViewModel(app), DeckConnectionListener {
    private val prefs = app.getSharedPreferences("kopche", Context.MODE_PRIVATE)
    /** "Hold for Settings" next to the gear until Settings opens once on this phone. */
    val settingsHint = dev.kopche.deck.store.SettingsHint.of(prefs)
    val usbNote = dev.kopche.deck.store.UsbNote.of(prefs)
    private val pairingStore = PairingStore(app)
    private val feedback = Feedback(app)
    /** Battery tiles (M11): report this phone's battery to the PC on connect and on every change. */
    private val battery = BatteryWatcher(app) { s -> connection.send(DeviceStatus(s.percent, s.charging)) }
    val discovery = Discovery(app)
    private val network = NetworkWatcher(app) { connection.kick() }
    private val _state = MutableStateFlow(DeckState())
    val state: StateFlow<DeckState> = _state.asStateFlow()

    private val _feedbackSettings = MutableStateFlow(loadFeedbackSettings())
    val feedbackSettings: StateFlow<FeedbackSettings> = _feedbackSettings.asStateFlow()

    private var pairing: Pairing? = pairingStore.load()
    private val _paired = MutableStateFlow(pairing != null)
    /** False: show the pairing screen. */
    val paired: StateFlow<Boolean> = _paired.asStateFlow()

    /** Why the last pairing/connection was refused (shown on the pairing screen), e.g. "revoked". */
    private val _pairError = MutableStateFlow<String?>(null)
    val pairError: StateFlow<String?> = _pairError.asStateFlow()

    val deviceId: String? get() = pairing?.deviceId
    val agentName: String? get() = pairing?.agentName

    private var pressCounter = 0L
    private var visible = false
    private var pendingTarget: AgentTarget? = null
    private val connection = DeckConnection(
        scope = viewModelScope,
        listener = this,
        authFactory = ::buildAuth,
        pairRequestFactory = ::buildPairRequest,
        stateSeq = { _state.value.seq },
        extraHosts = { pairing?.let { p -> discovery.found.value[p.agentId]?.host }?.let { listOf(it) }.orEmpty() },
    )

    init {
        dev.kopche.deck.ui.KeyImages.init(app, ::imageSource)
        battery.start()
        feedback.settings = _feedbackSettings.value
        viewModelScope.launch {
            while (isActive) {
                delay(250)
                _state.update { DeckReducer.tick(it, now()) }
                if (_state.value.needsResync && connection.isLive) {
                    connection.send(Resync(_state.value.seq))
                    _state.update { it.copy(needsResync = false) }
                }
            }
        }
        // A PC found by mDNS while we are disconnected: try now instead of waiting for the backoff.
        viewModelScope.launch {
            discovery.found.collect { found ->
                val p = pairing ?: return@collect
                if (found.containsKey(p.agentId) && _state.value.connection.state != Conn.CONNECTED) connection.kick()
            }
        }
    }

    // ---------- user actions ----------

    /** A QR code was scanned (or a kopche:// link opened). Returns false if it is not a Kopche code. */
    fun pairWith(qr: String): Boolean {
        val target = QrPayload.parse(qr) ?: run {
            KLog.w("PAIR", "error" to "not-a-kopche-code")
            _pairError.value = "invalid-code"
            return false
        }
        KLog.i("PAIR", "state" to "starting", "agent" to target.agentName, "hosts" to target.hosts.joinToString(","))
        pendingTarget = target
        _pairError.value = null
        connection.stop()
        _state.value = DeckState()
        connection.start(target)
        return true
    }

    /** Activity visible: reconnect to the paired PC and look for it on the network. */
    fun resume() {
        visible = true
        discovery.start()
        network.start()
        val p = pairing ?: return
        if (_state.value.connection.state in setOf(Conn.IDLE, Conn.DISCONNECTED, Conn.REJECTED)) connection.start(p.target())
    }

    /** Activity hidden: disconnect cleanly (docs/architecture.md §4). */
    fun pause() {
        visible = false
        discovery.stop()
        network.stop()
        connection.stop()
        _state.update { DeckReducer.disconnected(it).copy(connection = it.connection.copy(state = Conn.IDLE)) }
    }

    fun forgetPc(reason: String? = null) {
        connection.stop()
        pairingStore.clear()
        pairing = null
        _paired.value = false
        _pairError.value = reason
        _state.value = DeckState()
        KLog.i("PAIR", "state" to "unpaired", "reason" to reason)
    }

    fun press(key: LayoutKey, long: Boolean, view: View?) {
        val s = _state.value
        if (key.isBack == true) { feedback.play(Fx.PRESS); _state.update(DeckReducer::closeFolder); return }
        if (key.folder != null) { feedback.play(Fx.PRESS); _state.update { DeckReducer.openFolder(it, key.folder) }; return }
        if (!s.live) {
            feedback.play(Fx.BUSY)
            KLog.i("PRESS", "key" to key.id, "result" to "offline")
            return
        }
        if (s.keys[key.id]?.running == true && !long) {
            feedback.play(Fx.BUSY)
            return
        }
        val loc = s.location ?: return
        val profile = s.profile ?: return
        val pageId = profile.pages.getOrNull(loc.pageIndex)?.id ?: return
        val id = "p-${(deviceId ?: "x").takeLast(4)}-${++pressCounter}"
        val kind = if (long) "long" else "tap"
        feedback.play(if (long) Fx.LONG_PRESS else Fx.PRESS)
        val sent = connection.send(Press(id, key.id, profile.id, pageId, kind, System.currentTimeMillis(), loc.folderId))
        KLog.i("PRESS", "id" to id, "key" to key.id, "kind" to kind, "sent" to sent)
        if (sent) _state.update { DeckReducer.pressSent(it, key.id, id, now()) } else feedback.play(Fx.ERROR)
    }

    /** Hold keys whose "up" could not be sent (no connection): sent as soon as the PC is back, so nothing stays muted. */
    private val upsOwed = mutableSetOf<String>()
    private val upsOwedPress = mutableMapOf<String, Press>()

    /** A hold key ("Hold to mute"): down when the finger touches it, up when it lets go (or the touch is cancelled). */
    fun hold(key: LayoutKey, down: Boolean) {
        val s = _state.value
        val loc = s.location ?: return
        val profile = s.profile ?: return
        val pageId = profile.pages.getOrNull(loc.pageIndex)?.id ?: return
        val id = "p-${(deviceId ?: "x").takeLast(4)}-${++pressCounter}"
        val kind = if (down) "down" else "up"
        val press = Press(id, key.id, profile.id, pageId, kind, System.currentTimeMillis(), loc.folderId)
        if (!s.live) {
            if (down) feedback.play(Fx.BUSY) else { upsOwed += key.id; upsOwedPress[key.id] = press }
            KLog.i("PRESS", "key" to key.id, "kind" to kind, "result" to "offline")
            return
        }
        if (down) { upsOwed -= key.id; upsOwedPress -= key.id }
        feedback.play(if (down) Fx.PRESS else Fx.TOGGLE_OFF)
        val sent = connection.send(press)
        KLog.i("PRESS", "id" to id, "key" to key.id, "kind" to kind, "sent" to sent)
        if (!sent && !down) { upsOwed += key.id; upsOwedPress[key.id] = press }
    }

    private fun sendOwedUps() {
        if (upsOwed.isEmpty()) return
        for (k in upsOwed.toList()) {
            val p = upsOwedPress[k] ?: continue
            if (connection.send(p.copy(ts = System.currentTimeMillis()))) { upsOwed -= k; upsOwedPress -= k; KLog.i("PRESS", "key" to k, "kind" to "up", "owed" to true) }
        }
    }

    fun selectProfile(id: String) = _state.update { DeckReducer.selectProfile(it, id) }
    fun selectPage(index: Int) = _state.update { DeckReducer.selectPage(it, index) }

    /** M28: a swipe opened another tab (on [page]: the first page going forward, the last one going back). */
    fun swipeToTab(id: String, page: Int) {
        _state.update { DeckReducer.selectPage(DeckReducer.selectProfile(it, id), page) }
        feedback.play(Fx.TAB)
        KLog.i("NAV", "swipe-tab" to id, "page" to page)
    }
    fun openFolder(id: String) = _state.update { DeckReducer.openFolder(it, id) }

    /** Grid / orientation / tabs for this screen. The PC stores them and answers with a new layout (nothing changes here first). */
    fun setDeviceSettings(grid: Grid? = null, orientation: String? = null, profilesShown: List<String>? = null, autoProfile: Boolean? = null, autoProfileBack: Boolean? = null) {
        KLog.i("SETTINGS", "event" to "device-settings", "grid" to grid?.let { "${it.cols}x${it.rows}" }, "orientation" to orientation, "profiles" to profilesShown?.joinToString(","), "autoProfile" to autoProfile, "autoProfileBack" to autoProfileBack)
        connection.send(DeviceSettings(grid, orientation, profilesShown, autoProfile, autoProfileBack))
    }

    private var rotationAsked: Grid? = null

    /** Orientation "auto": after a rotation, ask for the grid the other way round (more columns in landscape). */
    fun screenRotated(landscape: Boolean) {
        val s = _state.value
        val l = s.layout ?: return
        // A fixed orientation (or no connection) ends any earlier ask: a note left from then would block the next one.
        if (l.orientation != "auto" || !s.live) { rotationAsked = null; return }
        val g = l.grid
        if ((landscape && g.cols < g.rows) || (!landscape && g.cols > g.rows)) {
            val want = Grid(g.rows, g.cols)
            if (rotationAsked == want) return // already asked, the layout is on its way
            rotationAsked = want
            KLog.i("SETTINGS", "event" to "rotated", "landscape" to landscape, "ask" to "${want.cols}x${want.rows}")
            setDeviceSettings(grid = want)
        } else rotationAsked = null
    }

    private val _screenSettings = MutableStateFlow(loadScreenSettings())
    val screenSettings: StateFlow<ScreenSettings> = _screenSettings

    /** Debug builds: `kopche://screen-off` darkens the deck at once (e2e test). Each change = one request. */
    private val _dimRequests = MutableStateFlow(0)
    val dimRequests: StateFlow<Int> = _dimRequests
    fun dimNow() = _dimRequests.update { it + 1 }

    /** Dedicated-deck mode (docs/ux.md §8): open on boot (read by [BootReceiver]), full screen. */
    data class Dedicated(
        val startOnBoot: Boolean = false,
        val fullScreen: Boolean = false,
        /** M31: swipe up / down on the keys turns full screen on / off. */
        val fullScreenSwipe: Boolean = true,
        /** M31: the small full-screen button next to the gear. */
        val fullScreenButton: Boolean = true,
    )

    private val _dedicated = MutableStateFlow(Dedicated(
        prefs.getBoolean(BootReceiver.PREF_START_ON_BOOT, false), prefs.getBoolean("fullScreen", false),
        prefs.getBoolean("fullScreenSwipe", true), prefs.getBoolean("fullScreenButton", true),
    ))
    val dedicated: StateFlow<Dedicated> = _dedicated

    fun setDedicated(d: Dedicated) {
        _dedicated.value = d
        prefs.edit().putBoolean(BootReceiver.PREF_START_ON_BOOT, d.startOnBoot).putBoolean("fullScreen", d.fullScreen)
            .putBoolean("fullScreenSwipe", d.fullScreenSwipe).putBoolean("fullScreenButton", d.fullScreenButton).apply()
        KLog.i("SETTINGS", "event" to "dedicated", "boot" to d.startOnBoot, "fullScreen" to d.fullScreen,
            "swipe" to d.fullScreenSwipe, "button" to d.fullScreenButton)
    }

    /**
     * M31: full screen on / off in one move ([by] = "swipe" or "button"). Returns true when this is the first use of
     * the button while the swipe is on: the caller then shows the tip that the swipe does the same.
     */
    fun setFullScreen(on: Boolean, by: String): Boolean {
        val d = _dedicated.value
        if (d.fullScreen == on) return false
        _dedicated.value = d.copy(fullScreen = on)
        prefs.edit().putBoolean("fullScreen", on).apply()
        KLog.i("SETTINGS", "event" to "full-screen", "on" to on, "by" to by)
        if (by != "button" || !d.fullScreenSwipe || prefs.getBoolean("fullScreenTipShown", false)) return false
        prefs.edit().putBoolean("fullScreenTipShown", true).apply()
        return true
    }

    fun setScreen(s: ScreenSettings) {
        _screenSettings.value = s
        prefs.edit().putInt("screenOffMin", s.offMinutes).putBoolean("dimClock", s.clock).putBoolean("wakeOnRed", s.wakeOnRed)
            .putBoolean("wakeOnError", s.wakeOnError).putBoolean("burnIn", s.burnIn).putBoolean("swipeTabs", s.swipeTabs).apply()
    }

    private fun loadScreenSettings() = ScreenSettings(
        offMinutes = prefs.getInt("screenOffMin", 5), clock = prefs.getBoolean("dimClock", true),
        wakeOnRed = prefs.getBoolean("wakeOnRed", true), wakeOnError = prefs.getBoolean("wakeOnError", true),
        burnIn = prefs.getBoolean("burnIn", true), swipeTabs = prefs.getBoolean("swipeTabs", true),
    )

    fun setFeedback(f: FeedbackSettings) {
        val strengthChanged = f.strength != _feedbackSettings.value.strength
        val volumeChanged = f.soundVolume != _feedbackSettings.value.soundVolume
        _feedbackSettings.value = f
        feedback.settings = f
        prefs.edit().putBoolean("haptics", f.haptics).putBoolean("sounds", f.sounds)
            .putBoolean("quietWhenSilent", f.silentInSilentMode).putString("strength", f.strength.name).putFloat("soundVolume", f.soundVolume).apply()
        if (strengthChanged) feedback.play(Fx.PRESS) // let the user feel the new strength
        if (volumeChanged) feedback.play(Fx.PRESS) // and hear the new volume
    }

    // ---------- connection callbacks (connection coroutine, main dispatcher) ----------

    override fun onConnecting(host: String, transport: String) =
        _state.update { DeckReducer.connecting(it, host, transport) }

    override fun onConnected(hello: Hello, ok: AuthOk, host: String, transport: String) {
        if (transport == "wifi") pairingStore.rememberHost(host)
        pairing = pairingStore.load()
        _state.update { DeckReducer.connected(it, hello.agentName, hello.agentVersion) }
        catalogCache = null // the PC may have new actions or settings
        battery.current?.let { connection.send(DeviceStatus(it.percent, it.charging)) }
    }

    override fun onPaired(hello: Hello, ok: PairOk, host: String): Auth {
        val qr = pendingTarget
        val p = Pairing(
            agentId = hello.agentId,
            agentName = hello.agentName,
            hosts = (listOfNotNull(host.takeIf { it != DeckConnection.USB_HOST }) + qr?.hosts.orEmpty()).distinct(),
            port = qr?.port ?: DEFAULT_PORT,
            deviceId = ok.deviceId,
            token = ok.token,
        )
        pairingStore.save(p)
        pairing = p
        _paired.value = true
        _pairError.value = null
        pendingTarget = null
        return buildAuth("usb")!!
    }

    override fun onDisconnected(rejected: String?) {
        rotationAsked = null
        _state.update { DeckReducer.disconnected(it, rejected) }
        KLog.i("RENDER", "keys" to "grey")
        // The PC no longer knows us (revoked / removed / token lost): go back to pairing.
        if (rejected in setOf("revoked", "unknown-device", "bad-token")) forgetPc(rejected)
        if (rejected in setOf("pairing-invalid", "pairing-expired")) { _pairError.value = rejected; _state.value = DeckState() }
    }

    override fun onRtt(ms: Long) = _state.update { it.copy(connection = it.connection.copy(rttMs = ms)) }

    override fun onMessage(m: Message) {
        val before = _state.value
        when (m) {
            is Layout -> {
                _state.update { DeckReducer.layout(it, m) }
                KLog.i("LAYOUT", "rev" to m.rev, "grid" to "${m.grid.cols}x${m.grid.rows}", "profiles" to m.profiles.size)
            }
            is StateSnapshot -> {
                _state.update { DeckReducer.snapshot(it, m) }
                sendOwedUps()
                KLog.i("STATE", "seq" to m.seq, "snapshot" to true, "keys" to m.keys.size)
                logRender(before, _state.value)
            }
            is StateUpdate -> {
                _state.update { DeckReducer.update(it, m) }
                val after = _state.value
                KLog.i("STATE", "seq" to m.seq, "keys" to m.keys?.entries?.joinToString(",") { "${it.key}:${it.value?.look}" }, "applied" to (after.seq == m.seq))
                confirmToggles(before, after)
                logRender(before, after)
            }
            is EditorResult -> editorWaits[m.id]?.complete(m)
            is ActionStatus -> {
                _state.update { DeckReducer.status(it, m, now()) }
                KLog.i("STATUS", "press" to m.pressId, "key" to m.keyId, "status" to m.status, "error" to m.error?.code)
                when (m.status) {
                    "error" -> feedback.play(Fx.ERROR)
                    "done" -> if ((m.steps ?: 1) >= 2) feedback.play(Fx.DONE)
                }
            }
            is Navigate -> _state.update { DeckReducer.navigate(it, m) }
            is dev.kopche.deck.protocol.Chat -> {
                _chat.update { dev.kopche.deck.state.ChatState.apply(it, m) }
                if (m.replace == true || m.status != _chatStatusLogged) {
                    _chatStatusLogged = m.status
                    KLog.i("CHAT", "status" to m.status, "lines" to _chat.value.lines.size, "replace" to m.replace)
                }
            }
            is dev.kopche.deck.protocol.Notice -> {
                KLog.i("NOTICE", "code" to m.code)
                // Settings were restored on the PC: a half-made edit would be about keys that changed; leave edit mode cleanly.
                if (m.code == "settings-restored") setEditMode(false)
                // Risky actions turned on/off on the PC (Settings page, or a restore): ask for the action list again.
                if (m.code == "settings-restored" || m.code == "actions-changed") {
                    catalogCache = null
                    _catalogRev.value++
                }
                _notices.tryEmit(m)
            }
            else -> KLog.d("PROTO", "unhandled" to m.javaClass.simpleName)
        }
    }

    /** Toggle feedback fires when the agent confirms a change the user asked for (truth rule). */
    private fun confirmToggles(before: DeckState, after: DeckState) {
        for ((id, st) in after.keys) {
            val old = before.keys[id]?.look
            if (old == st.look) continue
            val mine = before.pending.containsKey(id)
            if (!mine) continue
            when (st.look) {
                "on" -> feedback.play(Fx.TOGGLE_ON)
                "off" -> feedback.play(Fx.TOGGLE_OFF)
            }
        }
    }

    private fun logRender(before: DeckState, after: DeckState) {
        for (k in after.visibleKeys) {
            val look = after.lookOf(k.id)
            if (before.seq < 0 || before.lookOf(k.id) != look) KLog.i("RENDER", "key" to k.id, "look" to look)
        }
    }

    private fun deviceInfo() = DeviceInfo(Build.MANUFACTURER, Build.MODEL, Build.VERSION.SDK_INT, Build.VERSION.RELEASE)

    private fun screenInfo(): ScreenInfo {
        val dm = getApplication<Application>().resources.displayMetrics
        return ScreenInfo(dm.widthPixels, dm.heightPixels, dm.densityDpi, if (dm.widthPixels > dm.heightPixels) "landscape" else "portrait")
    }

    /** Null when not paired (the connection then pairs or stops). */
    private fun buildAuth(transport: String): Auth? {
        val p = pairing ?: return null
        return Auth(
            deviceId = p.deviceId,
            token = p.token,
            appVersion = BuildConfig.VERSION_NAME,
            protocol = PROTOCOL_VERSION,
            device = deviceInfo(),
            screen = screenInfo(),
            transport = transport,
            locale = Locale.getDefault().language.takeIf { it.length == 2 },
        )
    }

    /** The name the user gave the phone ("Redmi Note 15 5G"), not the model code ("25080RABDG"). */
    private fun phoneName(): String =
        runCatching { android.provider.Settings.Global.getString(getApplication<Application>().contentResolver, "device_name") }.getOrNull()
            ?.takeIf { it.isNotBlank() } ?: "${Build.MANUFACTURER} ${Build.MODEL}"

    private fun buildPairRequest(secret: String) = PairRequest(
        pairingSecret = secret,
        appVersion = BuildConfig.VERSION_NAME,
        protocol = PROTOCOL_VERSION,
        device = deviceInfo(),
        screen = screenInfo(),
        suggestedName = phoneName(),
    )

    // ---------- M27: chat tab ----------

    private val _chat = MutableStateFlow(dev.kopche.deck.state.ChatState())
    /** The chat tab's status and lines (from the PC's `chat` messages). */
    val chat: StateFlow<dev.kopche.deck.state.ChatState> = _chat.asStateFlow()
    private var _chatStatusLogged: String? = null

    /** Tabs and pages → "Add chat tab": the PC names it "Chat" in every language. */
    suspend fun addChatTab(): EditorResult = editor(Editor("", "profile-add", name = "", kind = "chat"))

    // ---------- M7: editor (docs/protocol.md §5.4) ----------

    private val _notices = kotlinx.coroutines.flow.MutableSharedFlow<dev.kopche.deck.protocol.Notice>(extraBufferCapacity = 4)
    /** Notices from the PC ("Settings were restored"), shown as a toast. */
    val notices: kotlinx.coroutines.flow.SharedFlow<dev.kopche.deck.protocol.Notice> = _notices

    /** Settings → Save restore point (a point of all settings on the PC; name optional). */
    suspend fun saveRestorePoint(name: String?): EditorResult = editor(Editor("", "restore-point", name = name?.trim()?.takeIf { it.isNotEmpty() }))

    private val _editMode = MutableStateFlow(false)
    /** Edit mode: taps open the key form instead of pressing keys. */
    val editMode: StateFlow<Boolean> = _editMode.asStateFlow()
    fun setEditMode(on: Boolean) {
        _editMode.value = on
        KLog.i("EDIT", "mode" to on)
    }

    private val editorWaits = java.util.concurrent.ConcurrentHashMap<String, kotlinx.coroutines.CompletableDeferred<EditorResult>>()
    private var editorCounter = 0L
    private var catalogCache: Catalog? = null
    private val _catalogRev = MutableStateFlow(0)
    /** Goes up when the PC's action list changed (an open key form loads it again: greyed actions follow the PC). */
    val catalogRev: StateFlow<Int> = _catalogRev.asStateFlow()

    /** One request to the PC's editor; never throws (offline/timeout come back as an error result). */
    suspend fun editor(req: Editor): EditorResult {
        val id = "e-${(deviceId ?: "x").takeLast(4)}-${++editorCounter}"
        val wait = kotlinx.coroutines.CompletableDeferred<EditorResult>()
        editorWaits[id] = wait
        val app = getApplication<Application>()
        if (!connection.send(req.copy(id = id))) {
            editorWaits.remove(id)
            return EditorResult(id, false, error = EditorError("offline", app.getString(R.string.edit_offline)))
        }
        val r = kotlinx.coroutines.withTimeoutOrNull(15_000) { wait.await() }
            ?: EditorResult(id, false, error = EditorError("timeout", app.getString(R.string.edit_timeout)))
        editorWaits.remove(id)
        KLog.i("EDIT", "op" to req.op, "key" to (req.keyId ?: r.data?.get("keyId")), "query" to req.query, "ok" to r.ok, "error" to r.error?.code)
        return r
    }

    suspend fun catalog(): Catalog? = catalogCache ?: editor(Editor("", "catalog")).data
        ?.let { runCatching { dev.kopche.deck.protocol.Codec.json.decodeFromJsonElement(Catalog.serializer(), it) }.getOrNull() }
        ?.also { catalogCache = it }

    suspend fun options(source: String, query: String? = null): List<OptionItem> = editor(Editor("", "options", source = source, query = query?.takeIf { it.isNotBlank() })).data
        ?.let { runCatching { dev.kopche.deck.protocol.Codec.json.decodeFromJsonElement(OptionList.serializer(), it).options }.getOrNull() }
        .orEmpty()

    /** M12 settings sections a PC plugin offers (obs.scenes). */
    suspend fun section(source: String): EditorResult = editor(Editor("", "section", source = source))

    suspend fun sectionChange(source: String, change: kotlinx.serialization.json.JsonObject): EditorResult =
        editor(Editor("", "section-change", source = source, change = change))

    suspend fun keyDetail(keyId: String): KeyDetail? = editor(Editor("", "key", keyId = keyId)).data
        ?.let { runCatching { dev.kopche.deck.protocol.Codec.json.decodeFromJsonElement(KeyDetail.serializer(), it) }.getOrNull() }

    /** Where the editor works now: this tab and page, or the open folder. */
    /** M12b: the tab on screen (id, name) and its page id: where a scene key ticked in "OBS scenes" goes. */
    fun openTab(): Triple<String, String, String?>? {
        val s = _state.value
        val profile = s.profile ?: return null
        return Triple(profile.id, profile.name, profile.pages.getOrNull(s.location?.pageIndex ?: 0)?.id)
    }

    private fun where(): Triple<String, String?, String?>? {
        val s = _state.value
        val profile = s.profile ?: return null
        val loc = s.location ?: return null
        return Triple(profile.id, if (loc.folderId == null) profile.pages.getOrNull(loc.pageIndex)?.id else null, loc.folderId)
    }

    suspend fun saveKey(keyId: String?, form: EditKey): EditorResult {
        if (keyId != null) return editor(Editor("", "update", keyId = keyId, key = form))
        val (p, page, folder) = where() ?: return EditorResult("", false, error = EditorError("offline", getApplication<Application>().getString(R.string.edit_offline)))
        return editor(Editor("", "add", profileId = p, pageId = page, folderId = folder, key = form))
    }

    suspend fun deleteKey(keyId: String): EditorResult {
        val (p, page, folder) = where() ?: return EditorResult("", false)
        return editor(Editor("", "delete", keyId = keyId, profileId = p, pageId = page, folderId = folder))
    }

    /** M13: tabs and pages from the phone (profile-add/-update/-delete, page-add/-update/-delete; protocol §5.4 M9). */
    suspend fun layoutChange(op: String, profileId: String? = null, pageId: String? = null, name: String? = null, icon: String? = null, index: Int? = null): EditorResult =
        editor(Editor("", op, profileId = profileId, pageId = pageId, name = name, icon = icon, index = index))

    /** M13: a copy of [keyId] (any tab) at the end of the page or folder on screen. */
    suspend fun pasteKey(keyId: String): EditorResult {
        val (p, page, folder) = where() ?: return EditorResult("", false)
        return editor(Editor("", "paste", keyId = keyId, profileId = p, pageId = page, folderId = folder))
    }

    suspend fun moveKey(keyId: String, toKeyId: String?): EditorResult {
        val (p, page, folder) = where() ?: return EditorResult("", false)
        return editor(Editor("", "move", keyId = keyId, toKeyId = toKeyId, profileId = p, pageId = page, folderId = folder))
    }

    /** A picture from the phone: shrunk to 256 px, sent to the PC; returns the new icon ("img:<sha256>") or the error. */
    suspend fun uploadPicture(uri: android.net.Uri): Result<String> {
        val app = getApplication<Application>()
        val bytes = kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) { dev.kopche.deck.ui.KeyImages.shrink(app, uri) }
            ?: return Result.failure(Exception(app.getString(R.string.edit_picture_failed)))
        val r = editor(Editor("", "image", data = android.util.Base64.encodeToString(bytes, android.util.Base64.NO_WRAP)))
        val icon = (r.data?.get("icon") as? kotlinx.serialization.json.JsonPrimitive)?.content
        return if (r.ok && icon != null) Result.success(icon) else Result.failure(Exception(r.error?.message ?: app.getString(R.string.edit_picture_failed)))
    }

    /** Address + credentials for key pictures (GET /img/<sha256>). */
    private fun imageSource(): dev.kopche.deck.ui.KeyImages.Source? {
        val p = pairing ?: return null
        val c = _state.value.connection
        if (c.state != Conn.CONNECTED) return null
        return dev.kopche.deck.ui.KeyImages.Source("http://${c.host}:${p.port}", "Kopche ${p.deviceId} ${p.token}")
    }

    private fun loadFeedbackSettings() = FeedbackSettings(
        haptics = prefs.getBoolean("haptics", true),
        sounds = prefs.getBoolean("sounds", true),
        silentInSilentMode = prefs.getBoolean("quietWhenSilent", false),
        soundVolume = prefs.getFloat("soundVolume", 0.6f),
        strength = runCatching { dev.kopche.deck.feedback.Strength.valueOf(prefs.getString("strength", null) ?: "HIGH") }.getOrDefault(dev.kopche.deck.feedback.Strength.HIGH),
    )

    private fun now() = SystemClock.elapsedRealtime()

    override fun onCleared() {
        connection.stop()
        battery.stop()
        feedback.release()
    }

    companion object {
        const val DEFAULT_PORT = 48200
    }
}
