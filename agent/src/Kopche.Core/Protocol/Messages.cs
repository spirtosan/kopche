using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kopche.Core.Protocol;

// Protocol v1 message types. See docs/protocol.md and docs/schemas/.
// Any new type or field must also be added to the docs and the schemas.

public static class ProtocolInfo
{
    public const int Version = 1;
}

public abstract record Message
{
    [JsonPropertyOrder(-2)] public abstract string Type { get; }
    [JsonPropertyOrder(-1)] public int V { get; init; } = ProtocolInfo.Version;
}

// ---------- shared objects ----------

public sealed record DeviceInfo(string Manufacturer, string Model, int Sdk, string? Release = null);

public sealed record ScreenInfo(int WidthPx, int HeightPx, int DensityDpi, string Orientation);

public sealed record Grid(int Cols, int Rows);

public sealed record Pos(int Col, int Row);

public sealed record Look(string? Color = null, string? Icon = null, string? Label = null);

public sealed record LayoutKey
{
    public required string Id { get; init; }
    public required Pos Pos { get; init; }
    public string? Label { get; init; }
    public string? Icon { get; init; }
    public Dictionary<string, Look>? Looks { get; init; }
    public bool? HasLongPress { get; init; }
    /// <summary>(Private from stream) the key works while held: the deck sends press down / up instead of a tap.</summary>
    public bool? Hold { get; init; }
    public string? Folder { get; init; }
    public bool? IsBack { get; init; }
}

public sealed record LayoutPage(string Id, IReadOnlyList<LayoutKey> Keys, string? Name = null);

public sealed record LayoutFolder(string Id, IReadOnlyList<LayoutKey> Keys, string? Name = null);

public sealed record LayoutProfile(
    string Id,
    string Name,
    IReadOnlyList<LayoutPage> Pages,
    IReadOnlyList<LayoutFolder>? Folders = null,
    string? Icon = null,
    /// <summary>M27: "chat" = a chat tab (no keys; the deck shows the <c>chat</c> messages). null = a normal tab.</summary>
    string? Kind = null);

public sealed record ActiveLocation(string ProfileId, string PageId);

/// <summary>Key state sent in snapshots/updates. Null fields are omitted on the wire.</summary>
public sealed record KeyState
{
    public string? Look { get; init; }
    public string? Label { get; init; }
    public string? Icon { get; init; }
    public string? Image { get; init; }
    public string? Badge { get; init; }
    /// <summary>Live tile value ("14:05", "62°", "4:59"), drawn big; null = a normal key.</summary>
    public string? Value { get; init; }
    public bool? Running { get; init; }
    /// <summary>(M16) The key pulses gently: a reminder that a private mode has been on for a while.</summary>
    public bool? Pulse { get; init; }
    /// <summary>(M16) Small icons on the key, "icon:1" = on the stream, "icon:0" = crossed out; comma-separated.</summary>
    public string? Chips { get; init; }
}

public sealed record Heartbeat(int IntervalMs, int TimeoutMs);

public sealed record ActionError(string Code, string Message, int? Step = null, string? Action = null);

// ---------- messages ----------

public sealed record HelloMessage(string AgentId, string AgentName, string AgentVersion, int[] Protocols, long ServerTime) : Message
{
    public override string Type => "hello";
}

public sealed record AuthMessage : Message
{
    public override string Type => "auth";
    public required string DeviceId { get; init; }
    public required string Token { get; init; }
    public required string AppVersion { get; init; }
    public required int Protocol { get; init; }
    public required DeviceInfo Device { get; init; }
    public required ScreenInfo Screen { get; init; }
    public required string Transport { get; init; }
    public string? Locale { get; init; }
}

public sealed record AuthOkMessage(string DeviceName, string SessionId, Heartbeat Heartbeat, bool? DryRun = null) : Message
{
    public override string Type => "auth-ok";
}

public sealed record AuthErrorMessage(string Code, string? Message = null) : Message
{
    public override string Type => "auth-error";
}

public sealed record PairRequestMessage : Message
{
    public override string Type => "pair-request";
    public required string PairingSecret { get; init; }
    public required string AppVersion { get; init; }
    public required int Protocol { get; init; }
    public required DeviceInfo Device { get; init; }
    public required ScreenInfo Screen { get; init; }
    public string? SuggestedName { get; init; }
}

public sealed record PairOkMessage(string DeviceId, string Token, string DeviceName) : Message
{
    public override string Type => "pair-ok";
}

public sealed record LayoutMessage : Message
{
    public override string Type => "layout";
    public required int Rev { get; init; }
    public required Grid Grid { get; init; }
    public required string Orientation { get; init; }
    public required IReadOnlyList<LayoutProfile> Profiles { get; init; }
    /// <summary>Profile ids this deck shows as tabs, up to 6 (it draws as many as fit; others stay reachable by navigation). Absent = the first ones that fit.</summary>
    public IReadOnlyList<string>? ProfilesShown { get; init; }
    public required ActiveLocation Active { get; init; }
    public Pos? BackPos { get; init; }
}

public sealed record NavigateMessage(string ProfileId, string? PageId = null, string? FolderId = null, string? Reason = null) : Message
{
    public override string Type => "navigate";
}

public sealed record AgentStatus(bool? DryRun = null, string? Obs = null, bool? ProfileAuto = null, bool? ProfileAutoBack = null);

public sealed record StateSnapshotMessage(
    long Seq,
    IReadOnlyDictionary<string, KeyState> Keys,
    IReadOnlyDictionary<string, JsonElement?> Vars,
    AgentStatus? Agent = null) : Message
{
    public override string Type => "state-snapshot";
}

public sealed record StateUpdateMessage(
    long Seq,
    IReadOnlyDictionary<string, KeyState?>? Keys = null,
    IReadOnlyDictionary<string, JsonElement?>? Vars = null) : Message
{
    public override string Type => "state-update";
}

public sealed record ResyncMessage(long HaveSeq) : Message
{
    public override string Type => "resync";
}

public sealed record PressMessage : Message
{
    public override string Type => "press";
    public required string Id { get; init; }
    public required string KeyId { get; init; }
    public required string ProfileId { get; init; }
    public required string PageId { get; init; }
    public string? FolderId { get; init; }
    public required string Kind { get; init; }
    public required long Ts { get; init; }
}

public sealed record ActionStatusMessage(
    string PressId,
    string KeyId,
    string Status,
    int? Step = null,
    int? Steps = null,
    string? Text = null,
    ActionError? Error = null) : Message
{
    public override string Type => "action-status";
}

public sealed record PingMessage(string Id, long Ts, long StateSeq) : Message
{
    public override string Type => "ping";
}

public sealed record PongMessage(string Id, long Ts, long ServerTime, long StateSeq) : Message
{
    public override string Type => "pong";
}

/// <summary>D→A (M11): the deck's own battery, for battery tiles.</summary>
public sealed record DeviceStatusMessage(int? Battery = null, bool? Charging = null) : Message
{
    public override string Type => "device-status";
}

public sealed record DeviceSettingsMessage(Grid? Grid = null, string? Orientation = null, IReadOnlyList<string>? ProfilesShown = null, bool? AutoProfile = null, bool? AutoProfileBack = null) : Message
{
    public override string Type => "device-settings";
}

public sealed record ErrorMessage(string Code, string Message, string? RefId = null) : Message
{
    public override string Type => "error";
}

/// <summary>A message whose type this agent does not know. Ignored by the session (forward compatibility).</summary>
public sealed record UnknownMessage(string RawType) : Message
{
    public override string Type => RawType;
}

// ---------- M7: editor (docs/protocol.md §5.4) ----------

/// <summary>A key as the editor form sends it. Null fields are left as they are. M13: ClearAction = a label-only key; Steps = the whole step list.</summary>
public sealed record EditKey(string? Label = null, string? Icon = null, string? Color = null, string? OnColor = null,
    System.Text.Json.Nodes.JsonObject? Action = null, bool? ClearAction = null, System.Text.Json.Nodes.JsonArray? Steps = null,
    /// <summary>M33: shown on the key instead of the label; "" clears it.</summary>
    string? ShortLabel = null);

/// <summary>
/// D→A. One editor request; the agent answers with <see cref="EditorResultMessage"/> carrying the same id.
/// ops: catalog · options (source, query?: what the person typed, for optionsSearch lists) · key (keyId) · add (profileId, pageId|folderId, key) · update (keyId, key) ·
/// delete (profileId, pageId|folderId, keyId) · move (profileId, pageId|folderId, keyId, toKeyId? | toProfileId+toPageId|toFolderId) · image (data) ·
/// M9: profile-add (name, icon?) · profile-update (profileId, name?, icon?, index?) · profile-delete (profileId) ·
/// M27: profile-add kind "chat" = the chat tab ·
/// page-add (profileId, name?) · page-update (profileId, pageId, name?, index?) · page-delete (profileId, pageId) ·
/// folder-add (profileId, pageId|folderId, name, icon?).
/// </summary>
public sealed record EditorMessage(string Id, string Op, string? Source = null, string? KeyId = null, string? ToKeyId = null,
    string? ProfileId = null, string? PageId = null, string? FolderId = null, EditKey? Key = null, string? Data = null,
    string? Name = null, string? Icon = null, int? Index = null, string? ToProfileId = null, string? ToPageId = null, string? ToFolderId = null,
    System.Text.Json.Nodes.JsonObject? Change = null, string? Kind = null, string? Query = null) : Message
{
    public override string Type => "editor";
}

public sealed record EditorError(string Code, string Message);

/// <summary>A→D. Answer to one <see cref="EditorMessage"/>. <c>data</c> depends on the op.</summary>
public sealed record EditorResultMessage(string Id, bool Ok, System.Text.Json.Nodes.JsonObject? Data = null, EditorError? Error = null) : Message
{
    public override string Type => "editor-result";
}

/// <summary>
/// A→D (backups): something happened that the person should see on the deck. <c>code</c> is stable
/// (<c>settings-restored</c>: a restore point or an import was put back — a deck in edit mode leaves it and reloads);
/// <c>text</c> is in the deck's language.
/// </summary>
public sealed record NoticeMessage(string Code, string Text) : Message
{
    public override string Type => "notice";
}

// ---------- M27: chat (docs/protocol.md §5.6) ----------

/// <summary>One piece of a chat line: plain text, or an emote (its id; <c>Text</c> = the emote's name, shown when the picture can't load).</summary>
public sealed record ChatPart(string Text, string? Emote = null);

/// <summary>
/// One line in the chat tab. <c>Kind</c>: null = a message, <c>me</c> = "/me" (drawn in the name's colour),
/// <c>event</c> = a sub, raid, gift… (Twitch's own words). <c>Color</c> = the name's colour (#RRGGBB) or null.
/// </summary>
public sealed record ChatLine(string Id, long Ts, string Platform, string User, string? Color, IReadOnlyList<ChatPart> Parts, string? Kind = null);

/// <summary>
/// A→D (M27). The chat tab's content. <c>status</c>: <c>live</c> (reading the channel), <c>connecting</c>,
/// <c>error</c> (the PC can't reach Twitch; it keeps trying), <c>no-channel</c> (none set on the PC's Settings page),
/// <c>off</c> (no chat tab). <c>replace</c> = these lines are the whole list (sent first and after "clear chat");
/// otherwise they come after the ones the deck has. <c>remove</c> = ids of deleted messages (a moderator, a timeout).
/// </summary>
public sealed record ChatMessage(string Status, string? Channel = null, IReadOnlyList<ChatLine>? Lines = null, bool? Replace = null,
    IReadOnlyList<string>? Remove = null) : Message
{
    public override string Type => "chat";
}
