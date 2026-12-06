using System.Text.Json.Nodes;
using Kopche.Core.Layout;
using Kopche.Core.Protocol;

namespace Kopche.Core.Tests;

public class LayoutTests
{
    private static readonly string ExamplesDir = Path.Combine(Schemas.RepoRoot, "config-examples");

    private static LayoutConfig Example() => LayoutConfig.Load(ExamplesDir);

    [Fact]
    public void Up_to_six_tabs_may_be_shown_in_layout_order()
    {
        var profiles = new JsonArray(Enumerable.Range(1, 8).Select(i => (JsonNode)new JsonObject
        {
            ["id"] = $"t{i}", ["name"] = $"Tab {i}", ["pages"] = new JsonArray(new JsonObject { ["id"] = "p1", ["keys"] = new JsonArray() }),
        }).ToArray());
        var cfg = LayoutConfig.FromJson(new JsonObject { ["profiles"] = profiles, ["keys"] = new JsonObject() }, new Dictionary<string, JsonObject>());
        var msg = LayoutBuilder.Build(cfg, new Grid(5, 3), "landscape", "en", 1, profilesShown: ["t8", "t2", "t3", "t4", "t5", "t6", "t7", "t1"]);
        Assert.Equal(["t2", "t3", "t4", "t5", "t6", "t8"], msg.ProfilesShown); // the first 6 asked for, in the layout's order
        Assert.Equal("t2", msg.Active.ProfileId);
        Schemas.AssertValidMessage(MessageCodec.Encode(msg));
    }

    [Theory]
    [InlineData(3, 5)]
    [InlineData(4, 6)]
    [InlineData(5, 3)]
    [InlineData(2, 2)]
    public void Example_layout_builds_a_schema_valid_message_on_any_grid(int cols, int rows)
    {
        var msg = LayoutBuilder.Build(Example(), new Grid(cols, rows), "portrait", "bg", rev: 1);
        Schemas.AssertValidMessage(MessageCodec.Encode(msg));

        foreach (var page in msg.Profiles.SelectMany(p => p.Pages))
        {
            Assert.All(page.Keys, k => Assert.True(k.Pos.Col < cols && k.Pos.Row < rows, $"{k.Id} outside grid"));
            Assert.Equal(page.Keys.Count, page.Keys.Select(k => (k.Pos.Col, k.Pos.Row)).Distinct().Count());
        }
    }

    [Fact]
    public void Keys_flow_left_to_right_then_top_to_bottom_and_overflow_to_extra_pages()
    {
        var msg = LayoutBuilder.Build(Example(), new Grid(2, 2), "portrait", "en", 1);
        var work = msg.Profiles.Single(p => p.Id == "work");
        // 10 keys on a 2x2 grid -> 3 pages: p1, p1.2, p1.3
        Assert.Equal(["p1", "p1.2", "p1.3"], work.Pages.Select(p => p.Id));
        var first = work.Pages[0].Keys;
        Assert.Equal(["mic", "speakers", "mute_both", "work_mode"], first.Select(k => k.Id));
        Assert.Equal(new Pos(1, 0), first[1].Pos);
        Assert.Equal(new Pos(0, 1), first[2].Pos);
    }

    [Fact]
    public void Templates_are_merged_and_localized()
    {
        var bg = LayoutBuilder.Build(Example(), new Grid(3, 5), "portrait", "bg", 1);
        var mic = bg.Profiles[0].Pages[0].Keys.Single(k => k.Id == "mic");
        Assert.Equal("Микрофон", mic.Label);
        Assert.Equal("mic", mic.Icon);
        Assert.Equal("red", mic.Looks!["on"].Color);
        Assert.Equal("mic_off", mic.Looks["on"].Icon);
        Assert.Equal("Без микрофон", mic.Looks["on"].Label);

        var en = LayoutBuilder.Build(Example(), new Grid(3, 5), "portrait", "fr", 1);
        Assert.Equal("Mic", en.Profiles[0].Pages[0].Keys.Single(k => k.Id == "mic").Label);
    }

    [Fact]
    public void Params_are_substituted_into_templates()
    {
        var cfg = Example();
        var music = cfg.Keys["music_mute"];
        Assert.Equal("audio.group.muted('music')", music.State);
        Assert.Equal("music", music.On![0]!["group"]!.GetValue<string>());
        // A recipe variable that is not a param stays untouched.
        Assert.Contains("$prev", cfg.Keys["brb"].Off!.ToJsonString());
    }

    [Fact]
    public void Folder_has_back_key_at_back_position()
    {
        var msg = LayoutBuilder.Build(Example(), new Grid(3, 5), "portrait", "en", 1);
        var apps = msg.Profiles.Single(p => p.Id == "work").Folders!.Single(f => f.Id == "apps");
        var back = apps.Keys.Single(k => k.IsBack == true);
        Assert.Equal(new Pos(0, 0), back.Pos);
        Assert.DoesNotContain(apps.Keys, k => k.IsBack != true && k.Pos == new Pos(0, 0));
    }

    [Fact]
    public void Pinned_keys_keep_their_position()
    {
        var layout = JsonNode.Parse("""
            { "name": "t", "profiles": [ { "id": "w", "name": "W", "pages": [ { "id": "p1",
              "keys": ["a", { "key": "b", "pos": [0, 0] }, "c"] } ] } ],
              "keys": { "a": { "label": "A" }, "b": { "label": "B" }, "c": { "label": "C" } } }
            """)!.AsObject();
        var cfg = LayoutConfig.FromJson(layout, new Dictionary<string, JsonObject>());
        var keys = LayoutBuilder.Build(cfg, new Grid(3, 3), "portrait", "en", 1).Profiles[0].Pages[0].Keys;
        Assert.Equal(new Pos(0, 0), keys.Single(k => k.Id == "b").Pos);
        Assert.Equal(new Pos(1, 0), keys.Single(k => k.Id == "a").Pos);
        Assert.Equal(new Pos(2, 0), keys.Single(k => k.Id == "c").Pos);
    }

    [Theory]
    [InlineData("audio.mic.muted", "red")]
    [InlineData("obs.recording", "red")]
    [InlineData("app.running('x.exe')", "green")]
    [InlineData("obs.scene == 'BRB'", "amber")]
    public void Default_on_colour_follows_the_state(string state, string color) =>
        Assert.Equal(color, LayoutBuilder.DefaultOnColor(state));
}
