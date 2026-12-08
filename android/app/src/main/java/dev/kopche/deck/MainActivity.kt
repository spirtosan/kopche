package dev.kopche.deck

import android.content.pm.ActivityInfo
import android.content.res.Configuration
import android.content.Intent
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalConfiguration
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import dev.kopche.deck.log.KLog
import dev.kopche.deck.protocol.LayoutKey
import dev.kopche.deck.protocol.Pos
import dev.kopche.deck.ui.DeckScreen
import dev.kopche.deck.ui.EditCallbacks
import dev.kopche.deck.ui.KeyEditorDialog
import dev.kopche.deck.ui.ObsScenesDialog
import dev.kopche.deck.ui.TabsPagesDialog
import kotlinx.coroutines.launch
import dev.kopche.deck.ui.DiagnosticsDialog
import dev.kopche.deck.ui.KopcheTheme
import dev.kopche.deck.ui.PairScreen
import dev.kopche.deck.ui.ScreenSaver
import dev.kopche.deck.ui.ReliabilityDialog
import dev.kopche.deck.ui.SettingsDialog
import dev.kopche.deck.ui.RestorePointDialog

class MainActivity : ComponentActivity() {
    private val vm: DeckViewModel by viewModels()

    /** ZXing scanner (works without Google Play Services, e.g. on the Huawei P20 Pro). */
    private val scanner = registerForActivityResult(ScanContract()) { result ->
        val text = result.contents ?: return@registerForActivityResult
        KLog.i("PAIR", "event" to "qr-scanned")
        vm.pairWith(text)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // The deck is a visible foreground screen: keep it on (docs/ux.md §7).
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        if (savedInstanceState == null) handleIntent(intent)

        setContent {
            KopcheTheme {
                val state by vm.state.collectAsStateWithLifecycle()
                val fb by vm.feedbackSettings.collectAsStateWithLifecycle()
                val paired by vm.paired.collectAsStateWithLifecycle()
                val pairError by vm.pairError.collectAsStateWithLifecycle()
                val found by vm.discovery.found.collectAsStateWithLifecycle()
                val screen by vm.screenSettings.collectAsStateWithLifecycle()
                val dimRequests by vm.dimRequests.collectAsStateWithLifecycle()
                val dedicated by vm.dedicated.collectAsStateWithLifecycle()
                val settingsHint by vm.settingsHint.visible.collectAsStateWithLifecycle()
                val chat by vm.chat.collectAsStateWithLifecycle()
                val usbNoteOpen by vm.usbNote.visible.collectAsStateWithLifecycle()
                var showReliable by remember { mutableStateOf(false) }
                var showSettings by remember { mutableStateOf(false) }
                var showObs by remember { mutableStateOf(false) }
                // The "OBS scenes" button shows only when the PC offers that section (OBS plugin there).
                var obsOffered by remember { mutableStateOf(false) }
                var obsSetup by remember { mutableStateOf(false) } // M12b: OBS connected, nothing chosen yet → a dot
                LaunchedEffect(showSettings) {
                    if (showSettings) vm.section("obs.scenes").let { r ->
                        obsOffered = r.ok
                        obsSetup = r.data?.get("needsSetup")?.let { (it as? kotlinx.serialization.json.JsonPrimitive)?.content == "true" } == true
                    }
                }
                var showDiagnostics by remember { mutableStateOf(false) }
                val editMode by vm.editMode.collectAsStateWithLifecycle()
                // Key form open: Pair(keyId or null for a new key). Moving: the key waiting for its new place.
                var editing by remember { mutableStateOf<Pair<String?, Unit>?>(null) }
                var moving by remember { mutableStateOf<String?>(null) }
                var copied by remember { mutableStateOf<Pair<String, String>?>(null) } // M13: (keyId, name) to paste
                var showTabs by remember { mutableStateOf(false) } // M13: tabs and pages from the phone
                LaunchedEffect(editMode) { if (!editMode) copied = null }
                val scope = androidx.compose.runtime.rememberCoroutineScope()
                var showRestorePoint by remember { mutableStateOf(false) }
                // "Settings were restored" (PC): close any open edit window, then say so.
                LaunchedEffect(Unit) {
                    vm.notices.collect { n ->
                        if (n.code == "settings-restored") { editing = null; moving = null; copied = null; showTabs = false; showObs = false }
                        android.widget.Toast.makeText(this@MainActivity, n.text, android.widget.Toast.LENGTH_LONG).show()
                    }
                }

                // Orientation chosen for this screen (comes from the PC with the layout).
                val orientation = state.layout?.orientation
                LaunchedEffect(orientation) {
                    requestedOrientation = when (orientation) {
                        "portrait" -> ActivityInfo.SCREEN_ORIENTATION_SENSOR_PORTRAIT
                        "landscape" -> ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
                        else -> ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
                    }
                }
                val landscape = LocalConfiguration.current.orientation == Configuration.ORIENTATION_LANDSCAPE
                LaunchedEffect(landscape, state.layout?.grid, orientation, state.live) { vm.screenRotated(landscape) }

                if (!paired) {
                    PairScreen(pairError, state.connection, found.values.toList(), onScan = ::scan)
                } else {
                    BackHandler(enabled = state.location?.folderId != null) { vm.press(closeFolderKey, false, window.decorView) }
                    BackHandler(enabled = editMode && state.location?.folderId == null) { if (moving != null) moving = null else if (copied != null) copied = null else vm.setEditMode(false) }
                    ScreenSaver(screen, state, dimRequests, dedicated.fullScreen) {
                        DeckScreen(
                            state = state,
                            onPress = vm::press,
                            onHold = vm::hold,
                            onSelectProfile = vm::selectProfile,
                            onSelectPage = vm::selectPage,
                            onOpenSettings = { vm.settingsHint.settingsOpened(); showSettings = true },
                            settingsHint = settingsHint && !editMode,
                            chat = chat,
                            swipeTabs = screen.swipeTabs,
                            onSwipeTab = vm::swipeToTab,
                            fullScreen = dedicated.fullScreen,
                            fullScreenSwipe = dedicated.fullScreenSwipe && !editMode,
                            fullScreenButton = dedicated.fullScreenButton,
                            onFullScreen = { on, by ->
                                if (on != dedicated.fullScreen && fb.haptics)
                                    window.decorView.performHapticFeedback(android.view.HapticFeedbackConstants.CONTEXT_CLICK)
                                if (vm.setFullScreen(on, by)) android.widget.Toast.makeText(this@MainActivity,
                                    getString(R.string.full_screen_tip), android.widget.Toast.LENGTH_LONG).show()
                            },
                            usbNote = if (usbNoteOpen && !settingsHint && state.connection.state == dev.kopche.deck.state.Conn.CONNECTED &&
                                state.connection.transport == "wifi" && state.layout != null) dev.kopche.deck.ui.UsbNoteCallbacks(
                                onHow = {
                                    vm.usbNote.closeForNow()
                                    runCatching { startActivity(android.content.Intent(android.content.Intent.ACTION_VIEW,
                                        android.net.Uri.parse(dev.kopche.deck.store.UsbNote.guideUrl(java.util.Locale.getDefault().language)))) }
                                },
                                onNever = vm.usbNote::dontShowAgain,
                                onClose = vm.usbNote::closeForNow,
                            ) else null,
                            edit = if (!editMode) null else EditCallbacks(
                                moving = moving,
                                onEdit = { k -> editing = k.id to Unit },
                                onAdd = { editing = null to Unit },
                                onStartMove = { k -> moving = k.id },
                                onMoveTo = { to ->
                                    val from = moving
                                    moving = null
                                    if (from != null && from != to) scope.launch {
                                        val r = vm.moveKey(from, to)
                                        if (!r.ok) android.widget.Toast.makeText(this@MainActivity, r.error?.message ?: "?", android.widget.Toast.LENGTH_LONG).show()
                                    }
                                },
                                onCancelMove = { moving = null },
                                onDone = { moving = null; copied = null; vm.setEditMode(false) },
                                copied = copied?.second,
                                onPaste = {
                                    copied?.first?.let { id ->
                                        scope.launch {
                                            val r = vm.pasteKey(id)
                                            android.widget.Toast.makeText(this@MainActivity, if (r.ok) getString(R.string.edit_pasted) else r.error?.message ?: "?", android.widget.Toast.LENGTH_SHORT).show()
                                        }
                                    }
                                },
                                onCancelCopy = { copied = null },
                                onTabs = { moving = null; showTabs = true },
                            ),
                        )
                    }
                    if (showTabs && editMode) TabsPagesDialog(vm, state.layout, onClose = { showTabs = false })
                    editing?.let { (keyId, _) ->
                        KeyEditorDialog(
                            vm, keyId,
                            onClose = { editing = null },
                            onMove = { id -> editing = null; moving = id },
                            onOpenFolder = { folder -> editing = null; vm.openFolder(folder) },
                            onCopy = { id, name -> editing = null; moving = null; copied = id to name },
                        )
                    }
                    if (showSettings) {
                        val c = state.connection
                        SettingsDialog(
                            settings = fb,
                            screen = screen,
                            onScreen = vm::setScreen,
                            dedicated = dedicated,
                            onDedicated = vm::setDedicated,
                            onReliable = { showSettings = false; showReliable = true },
                            onEdit = { showSettings = false; vm.setEditMode(true) },
                            onObsScenes = if (obsOffered) ({ showSettings = false; showObs = true }) else null,
                            onRestorePoint = { showSettings = false; showRestorePoint = true },
                            obsDot = obsSetup,
                            layout = state.layout,
                            autoProfile = state.autoProfile,
                            autoProfileBack = state.autoProfileBack,
                            onDeviceSettings = vm::setDeviceSettings,
                            agentInfo = listOfNotNull(
                                c.agentName ?: vm.agentName,
                                c.agentVersion?.let { "v$it" },
                                c.transport.uppercase().takeIf { c.agentVersion != null },
                                c.rttMs?.let { "$it ms" },
                            ).joinToString(" · "),
                            onChange = vm::setFeedback,
                            onDiagnostics = { showSettings = false; showDiagnostics = true },
                            onForgetPc = { showSettings = false; vm.forgetPc() },
                            onClose = { showSettings = false },
                        )
                    }
                }
                if (showReliable) ReliabilityDialog { showReliable = false }
                if (showRestorePoint) RestorePointDialog(
                    onSave = { name ->
                        scope.launch {
                            val r = vm.saveRestorePoint(name)
                            android.widget.Toast.makeText(this@MainActivity,
                                if (r.ok) getString(R.string.restore_saved) else r.error?.message ?: "?", android.widget.Toast.LENGTH_LONG).show()
                        }
                        showRestorePoint = false
                    },
                    onClose = { showRestorePoint = false },
                )
                if (showObs) ObsScenesDialog(vm) { showObs = false }
                if (showDiagnostics) DiagnosticsDialog(state, vm.deviceId, found.values.toList()) { showDiagnostics = false }
            }
        }
    }

    private fun scan() {
        scanner.launch(
            ScanOptions()
                .setDesiredBarcodeFormats(ScanOptions.QR_CODE)
                .setPrompt(getString(R.string.pair_scan_prompt))
                .setBeepEnabled(false)
                .setOrientationLocked(false),
        )
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIntent(intent)
    }

    /**
     * kopche://pair?… links: from a QR scanned with the phone's own camera app, or from tests
     * (`am start -a android.intent.action.VIEW -d "kopche://pair?…"`).
     */
    private fun handleIntent(intent: Intent?) {
        val data = intent?.data ?: return
        if (data.scheme != "kopche") return
        if (data.host == "screen-off") { if (BuildConfig.DEBUG) vm.dimNow(); return }
        KLog.i("PAIR", "event" to "link-opened")
        vm.pairWith(data.toString())
    }

    override fun onStart() {
        super.onStart()
        vm.resume()
    }

    override fun onStop() {
        super.onStop()
        vm.pause()
    }

    private val closeFolderKey = LayoutKey(id = "back", pos = Pos(0, 0), isBack = true)
}
