using System.Text.Json.Nodes;
using Kopche.Core.Protocol;

namespace Kopche.Core.Tests;

public class ProtocolTests
{
    public static TheoryData<string> ExampleFiles()
    {
        var data = new TheoryData<string>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Schemas.SchemaDir, "examples"), "*.json").Order())
            data.Add(Path.GetFileName(f));
        return data;
    }

    public static TheoryData<string> InvalidMessageFiles()
    {
        var data = new TheoryData<string>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Schemas.SchemaDir, "invalid"), "*.json").Order())
            if (!Path.GetFileName(f).StartsWith("config.")) data.Add(Path.GetFileName(f));
        return data;
    }

    [Theory]
    [MemberData(nameof(ExampleFiles))]
    public void Example_is_valid_and_survives_a_decode_encode_round_trip(string file)
    {
        var json = File.ReadAllText(Path.Combine(Schemas.SchemaDir, "examples", file));
        Schemas.AssertValidMessage(json);

        var msg = MessageCodec.Decode(json);
        Assert.IsNotType<UnknownMessage>(msg);
        // "editor--folder-add.json" = another example of "editor"
        Assert.Equal(Path.GetFileNameWithoutExtension(file).Split("--")[0], msg.Type);

        var reencoded = MessageCodec.Encode(msg);
        Schemas.AssertValidMessage(reencoded);
        Assert.True(JsonNode.DeepEquals(StripNulls(JsonNode.Parse(json)), JsonNode.Parse(reencoded)),
            $"round trip changed the message:\n{json}\n{reencoded}");
    }

    // Null object fields are omitted on the wire (except state-update entries, which mean "removed").
    private static JsonNode? StripNulls(JsonNode? n)
    {
        if (n is JsonObject o)
            foreach (var (k, v) in o.ToList())
                if (v == null) o.Remove(k); else StripNulls(v);
        else if (n is JsonArray a)
            foreach (var v in a) StripNulls(v);
        return n;
    }

    [Theory]
    [MemberData(nameof(InvalidMessageFiles))]
    public void Invalid_fixture_is_rejected_by_the_schema(string file)
    {
        var json = File.ReadAllText(Path.Combine(Schemas.SchemaDir, "invalid", file));
        var schema = file.Split("--")[0] + ".schema.json";
        Assert.NotNull(Schemas.Validate(json, schema));
    }

    [Fact]
    public void Every_known_message_type_has_a_schema_and_an_example()
    {
        foreach (var type in MessageCodec.KnownTypes)
        {
            Assert.True(File.Exists(Path.Combine(Schemas.SchemaDir, $"{type}.schema.json")), $"no schema for {type}");
            Assert.True(File.Exists(Path.Combine(Schemas.SchemaDir, "examples", $"{type}.json")), $"no example for {type}");
        }
    }

    [Fact]
    public void Unknown_type_is_tolerated()
    {
        var msg = MessageCodec.Decode("""{"type":"teleport","v":1,"where":"mars"}""");
        Assert.Equal("teleport", Assert.IsType<UnknownMessage>(msg).RawType);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"v":1}""")]
    [InlineData("""{"type":"press","v":2}""")]
    [InlineData("""{"type":"press","v":1,"id":"p1"}""")]
    public void Malformed_messages_throw_protocol_exception(string json)
    {
        var e = Assert.Throws<ProtocolException>(() => MessageCodec.Decode(json));
        Assert.Equal("malformed", e.Code);
    }

    [Fact]
    public void State_update_keeps_null_entries_for_removed_keys()
    {
        var json = MessageCodec.Encode(new StateUpdateMessage(5, new Dictionary<string, KeyState?> { ["gone"] = null, ["mic"] = new KeyState { Look = "on" } }));
        Schemas.AssertValidMessage(json);
        Assert.Contains("\"gone\":null", json);
        Assert.Contains("\"mic\":{\"look\":\"on\"}", json);
    }
}
