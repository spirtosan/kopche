package dev.kopche.deck.protocol

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonElement

// Protocol v1. See docs/protocol.md and docs/schemas/ (the single source of truth).
// The "type" field is added/read by Codec; each class maps to exactly one type string.

const val PROTOCOL_VERSION = 1

sealed interface Message {
    val v: Int
}

// ---------- shared objects ----------

@Serializable
data class DeviceInfo(val manufacturer: String, val model: String, val sdk: Int, val release: String? = null)

@Serializable
data class ScreenInfo(val widthPx: Int, val heightPx: Int, val densityDpi: Int, val orientation: String)

@Serializable
data class Grid(val cols: Int, val rows: Int)

@Serializable
data class Pos(val col: Int, val row: Int)

@Serializable
data class Look(val color: String? = null, val icon: String? = null, val label: String? = null)

@Serializable
data class LayoutKey(
    val id: String,
    val pos: Pos,
    val label: String? = null,
    val icon: String? = null,
    val looks: Map<String, Look>? = null,
    val hasLongPress: Boolean? = null,
    /** M16: works while held ("Hold to mute"): press down when touched, up when let go. */
    val hold: Boolean? = null,
    val folder: String? = null,
    val isBack: Boolean? = null,
)

@Serializable
data class LayoutPage(val id: String, val keys: List<LayoutKey>, val name: String? = null)

@Serializable
data class LayoutFolder(val id: String, val keys: List<LayoutKey>, val name: String? = null)

@Serializable
data class LayoutProfile(
    val id: String,
    val name: String,
    val pages: List<LayoutPage>,
    val folders: List<LayoutFolder>? = null,
    val icon: String? = null,
    /** M27: "chat" = the chat tab (no keys; shows [Chat] messages). null = a normal tab. */
    val kind: String? = null,
) {
    val isChat: Boolean get() = kind == "chat"
}

@Serializable
data class ActiveLocation(val profileId: String, val pageId: String)

@Serializable
data class KeyState(
    val look: String? = null,
    val label: String? = null,
    val icon: String? = null,
    val image: String? = null,
    val badge: String? = null,
    /** Live tile value ("14:05", "62°"), drawn big (M11). */
    val value: String? = null,
    val running: Boolean? = null,
    /** M16: pulse gently (a private mode has been on for a while). */
    val pulse: Boolean? = null,
    /** M16: small icons, "mic:0,videocam:1" (0 = crossed out: not on the stream). */
    val chips: String? = null,
)

@Serializable
data class Heartbeat(val intervalMs: Int, val timeoutMs: Int)

@Serializable
data class ActionError(val code: String, val message: String, val step: Int? = null, val action: String? = null)

@Serializable
data class AgentStatus(val dryRun: Boolean? = null, val obs: String? = null, val profileAuto: Boolean? = null, val profileAutoBack: Boolean? = null)

// ---------- messages ----------

@Serializable
data class Hello(
    val agentId: String,
    val agentName: String,
    val agentVersion: String,
    val protocols: List<Int>,
    val serverTime: Long,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class Auth(
    val deviceId: String,
    val token: String,
    val appVersion: String,
    val protocol: Int,
    val device: DeviceInfo,
    val screen: ScreenInfo,
    val transport: String,
    val locale: String? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class AuthOk(
    val deviceName: String,
    val sessionId: String,
    val heartbeat: Heartbeat,
    val dryRun: Boolean? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class AuthError(val code: String, val message: String? = null, override val v: Int = PROTOCOL_VERSION) : Message

@Serializable
data class PairRequest(
    val pairingSecret: String,
    val appVersion: String,
    val protocol: Int,
    val device: DeviceInfo,
    val screen: ScreenInfo,
    val suggestedName: String? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class PairOk(val deviceId: String, val token: String, val deviceName: String, override val v: Int = PROTOCOL_VERSION) : Message

@Serializable
data class Layout(
    val rev: Int,
    val grid: Grid,
    val orientation: String,
    val profiles: List<LayoutProfile>,
    /** Profile ids shown as tabs on this deck; null = the first 3. */
    val profilesShown: List<String>? = null,
    val active: ActiveLocation,
    val backPos: Pos? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class Navigate(
    val profileId: String,
    val pageId: String? = null,
    val folderId: String? = null,
    val reason: String? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class StateSnapshot(
    val seq: Long,
    val keys: Map<String, KeyState>,
    val vars: Map<String, JsonElement>,
    val agent: AgentStatus? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class StateUpdate(
    val seq: Long,
    val keys: Map<String, KeyState?>? = null,
    val vars: Map<String, JsonElement>? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class Resync(val haveSeq: Long, override val v: Int = PROTOCOL_VERSION) : Message

@Serializable
data class Press(
    val id: String,
    val keyId: String,
    val profileId: String,
    val pageId: String,
    val kind: String,
    val ts: Long,
    val folderId: String? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class ActionStatus(
    val pressId: String,
    val keyId: String,
    val status: String,
    val step: Int? = null,
    val steps: Int? = null,
    val text: String? = null,
    val error: ActionError? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class Ping(val id: String, val ts: Long, val stateSeq: Long, override val v: Int = PROTOCOL_VERSION) : Message

@Serializable
data class Pong(val id: String, val ts: Long, val serverTime: Long, val stateSeq: Long, override val v: Int = PROTOCOL_VERSION) : Message

@Serializable
data class DeviceSettings(
    val grid: Grid? = null,
    val orientation: String? = null,
    val profilesShown: List<String>? = null,
    val autoProfile: Boolean? = null,
    val autoProfileBack: Boolean? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class ErrorMsg(val code: String, val message: String, val refId: String? = null, override val v: Int = PROTOCOL_VERSION) : Message

/** A type this app does not know; ignored (forward compatibility). */
data class Unknown(val type: String, override val v: Int = PROTOCOL_VERSION) : Message

// ---------- M7: editor (docs/protocol.md §5.4) ----------

/** The key form. Null = leave as it is; "" clears label/icon; "neutral" clears a colour. */
@Serializable
data class EditKey(
    val label: String? = null,
    /** M33: shown on the key instead of the name; "" clears it. */
    val shortLabel: String? = null,
    val icon: String? = null,
    val color: String? = null,
    val onColor: String? = null,
    /** One step: "do" = action id, other fields = its params. */
    val action: kotlinx.serialization.json.JsonObject? = null,
    /** M13: true = take the action(s) away (a label-only key). */
    val clearAction: Boolean? = null,
    /** M13: the whole step list (actions, {do: wait, ms}, the key's own other steps unchanged). */
    val steps: kotlinx.serialization.json.JsonArray? = null,
)

@Serializable
data class Editor(
    val id: String,
    val op: String,
    val source: String? = null,
    val keyId: String? = null,
    val toKeyId: String? = null,
    val profileId: String? = null,
    val pageId: String? = null,
    val folderId: String? = null,
    val key: EditKey? = null,
    val data: String? = null,
    /** M9 (tabs, pages, folders; used by the PC editor): name, icon, new place, and the target of a move. */
    val name: String? = null,
    val icon: String? = null,
    val index: Int? = null,
    val toProfileId: String? = null,
    val toPageId: String? = null,
    val toFolderId: String? = null,
    /** M12 op=section-change: what to change in a settings section (obs.scenes: action, slot, scene, name). */
    val change: kotlinx.serialization.json.JsonObject? = null,
    /** M27 op=profile-add: "chat" = the chat tab. */
    val kind: String? = null,
    /** op=options: what the person typed, for lists searched on the PC (ParamField.search). */
    val query: String? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

@Serializable
data class EditorError(val code: String, val message: String)

@Serializable
data class EditorResult(
    val id: String,
    val ok: Boolean,
    val data: kotlinx.serialization.json.JsonObject? = null,
    val error: EditorError? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

// What editor-result data holds, per op.

@Serializable
data class Choice(val value: JsonElement, val label: String)

@Serializable
data class ParamField(
    val name: String,
    val title: String,
    val kind: String,
    val required: Boolean = false,
    val default: JsonElement? = null,
    val optionsFrom: String? = null,
    /** The optionsFrom list is searched on the PC as you type (Twitch categories): ask with `query`. */
    val search: Boolean = false,
    val format: String? = null,
    val min: Double? = null,
    val max: Double? = null,
    val hint: String? = null,
    val choices: List<Choice>? = null,
)

@Serializable
data class CatalogAction(
    val id: String,
    val name: String,
    val description: String? = null,
    val icon: String? = null,
    val category: String,
    val categoryName: String? = null,
    val enabled: Boolean = true,
    val safety: String? = null,
    val stateful: Boolean = false,
    val params: List<ParamField> = emptyList(),
)

@Serializable
data class Catalog(val actions: List<CatalogAction>)

@Serializable
data class OptionItem(val value: String, val label: String)

@Serializable
data class OptionList(val source: String, val options: List<OptionItem>)

@Serializable
data class KeyDetail(
    val keyId: String,
    val kind: String,
    val label: String? = null,
    /** M33: the short name on the key (null = the key shows [label]). */
    val shortLabel: String? = null,
    val icon: String? = null,
    val color: String? = null,
    val onColor: String? = null,
    val stateful: Boolean = false,
    val action: kotlinx.serialization.json.JsonObject? = null,
    val template: String? = null,
    val folder: String? = null,
    /** M13: the key's step list when a form may change it. */
    val steps: kotlinx.serialization.json.JsonArray? = null,
)

/** D→A (M11): this phone's battery, for battery tiles on any deck. */
@Serializable
data class DeviceStatus(
    val battery: Int? = null,
    val charging: Boolean? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

/** A→D (backups): something to show on the deck. code settings-restored: settings were restored on the PC (leave edit mode). */
@Serializable
data class Notice(
    val code: String,
    val text: String,
    override val v: Int = PROTOCOL_VERSION,
) : Message

// ---------- M27: chat tab (docs/protocol.md §5.6) ----------

/** Plain text, or a Twitch emote ([emote] = its id; [text] = its name, shown when the picture can't load). */
@Serializable
data class ChatPart(val text: String, val emote: String? = null)

/** One chat line. kind: null = a message, "me" = /me text, "event" = a sub / raid / gift. */
@Serializable
data class ChatLine(
    val id: String,
    val ts: Long,
    val platform: String,
    val user: String,
    val color: String? = null,
    val parts: List<ChatPart>,
    val kind: String? = null,
)

/**
 * A→D: the chat tab's status (live / connecting / error / no-channel / off) and lines. [replace] = the whole list;
 * otherwise new lines after the ones shown. [remove] = deleted messages.
 */
@Serializable
data class Chat(
    val status: String,
    val channel: String? = null,
    val lines: List<ChatLine>? = null,
    val replace: Boolean? = null,
    val remove: List<String>? = null,
    override val v: Int = PROTOCOL_VERSION,
) : Message

