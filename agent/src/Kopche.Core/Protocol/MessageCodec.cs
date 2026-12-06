using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kopche.Core.Protocol;

public sealed class ProtocolException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Encodes and decodes protocol messages (JSON text, camelCase, nulls omitted).</summary>
public static class MessageCodec
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null, // key ids and state names are sent as-is
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
        RespectRequiredConstructorParameters = false,
    };

    private static readonly Dictionary<string, Type> Types = new()
    {
        ["hello"] = typeof(HelloMessage),
        ["auth"] = typeof(AuthMessage),
        ["auth-ok"] = typeof(AuthOkMessage),
        ["auth-error"] = typeof(AuthErrorMessage),
        ["pair-request"] = typeof(PairRequestMessage),
        ["pair-ok"] = typeof(PairOkMessage),
        ["layout"] = typeof(LayoutMessage),
        ["navigate"] = typeof(NavigateMessage),
        ["state-snapshot"] = typeof(StateSnapshotMessage),
        ["state-update"] = typeof(StateUpdateMessage),
        ["resync"] = typeof(ResyncMessage),
        ["press"] = typeof(PressMessage),
        ["action-status"] = typeof(ActionStatusMessage),
        ["ping"] = typeof(PingMessage),
        ["pong"] = typeof(PongMessage),
        ["device-settings"] = typeof(DeviceSettingsMessage),
        ["device-status"] = typeof(DeviceStatusMessage),
        ["editor"] = typeof(EditorMessage),
        ["editor-result"] = typeof(EditorResultMessage),
        ["error"] = typeof(ErrorMessage),
        ["notice"] = typeof(NoticeMessage),
        ["chat"] = typeof(ChatMessage),
    };

    public static IReadOnlyCollection<string> KnownTypes => Types.Keys;

    public static string Encode(Message message) =>
        JsonSerializer.Serialize(message, message.GetType(), Options);

    /// <summary>Decodes one message. Unknown types become <see cref="UnknownMessage"/>.</summary>
    /// <exception cref="ProtocolException">malformed JSON, missing type, wrong version or invalid fields</exception>
    public static Message Decode(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException e) { throw new ProtocolException("malformed", "Not valid JSON: " + e.Message); }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ProtocolException("malformed", "Message must be a JSON object");
            if (!root.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
                throw new ProtocolException("malformed", "Missing 'type'");
            if (!root.TryGetProperty("v", out var vEl) || vEl.ValueKind != JsonValueKind.Number || vEl.GetInt32() != ProtocolInfo.Version)
                throw new ProtocolException("malformed", "Missing or unsupported 'v'");

            var type = typeEl.GetString()!;
            if (!Types.TryGetValue(type, out var clr))
                return new UnknownMessage(type);

            try
            {
                return (Message)(root.Deserialize(clr, Options)
                    ?? throw new ProtocolException("malformed", $"Empty '{type}'"));
            }
            catch (JsonException e)
            {
                throw new ProtocolException("malformed", $"Invalid '{type}': {e.Message}");
            }
        }
    }
}
