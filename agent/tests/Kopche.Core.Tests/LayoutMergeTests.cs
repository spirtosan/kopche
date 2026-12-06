using System.Text.Json.Nodes;
using Kopche.Core.Backup;

namespace Kopche.Core.Tests;

/// <summary>M21: Import → "Add to mine" (tick tabs and keys from a settings file).</summary>
public sealed class LayoutMergeTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    private static readonly JsonObject Mine = J("""
    { "name": "default", "profiles": [
        { "id": "work", "name": { "en": "Work", "bg": "Работа" }, "icon": "work", "pages": [ { "id": "p1", "keys": ["mic", "lock"] } ] } ],
      "keys": { "mic": { "template": "mic-toggle" }, "lock": { "label": "Lock", "actions": [ { "do": "system.lock" } ] } },
      "placements": {} }
    """);

    private static readonly Dictionary<string, JsonObject> MyRecipes = new()
    {
        ["mic-toggle"] = J("""{ "label": "Mic", "state": "audio.mic.muted", "on": [], "off": [] }"""),
        ["say"] = J("""{ "label": "Say", "actions": [ { "do": "text.type", "text": "mine" } ] }"""),
    };

    private static readonly JsonObject Theirs = J("""
    { "name": "default", "profiles": [
        { "id": "work", "name": { "en": "Work", "bg": "Работа" }, "icon": "work", "autoSwitch": { "processes": ["Teams.exe"] },
          "pages": [ { "id": "p1", "keys": ["mic", "hello", { "key": "apps", "pos": [4, 1] }, { "generate": "obs.scenes" }] } ],
          "folders": [ { "id": "apps", "name": "Apps", "keys": ["calc"] } ] },
        { "id": "game", "name": "Gaming", "pages": [ { "id": "p1", "keys": ["boom"] } ] } ],
      "keys": {
        "mic": { "template": "mic-toggle" },
        "hello": { "template": "say", "label": "Hello" },
        "apps": { "label": "Apps", "icon": "apps", "folder": "apps" },
        "calc": { "label": "Calc", "actions": [ { "do": "recipe", "name": "open-calc" } ] },
        "boom": { "label": "Boom", "icon": "bolt", "actions": [] } } }
    """);

    private static readonly Dictionary<string, JsonObject> TheirRecipes = new()
    {
        ["mic-toggle"] = J("""{ "label": "Mic", "state": "audio.mic.muted", "on": [], "off": [] }"""),       // the same as mine
        ["say"] = J("""{ "label": "Say", "actions": [ { "do": "text.type", "text": "theirs" } ] }"""),      // same name, other steps
        ["open-calc"] = J("""{ "actions": [ { "do": "app.launch", "path": "calc.exe" } ] }"""),            // new
    };

    private static LayoutMerge.Selection Pick(params (string tab, string[] keys)[] tabs) =>
        new(tabs.ToDictionary(t => t.tab, t => (IReadOnlyCollection<string>)t.keys));

    [Fact]
    public void Offer_lists_tabs_and_their_keys_in_the_readers_language()
    {
        var tabs = LayoutMerge.Offer(Theirs, TheirRecipes, "bg");
        Assert.Equal(["Работа", "Gaming"], tabs.Select(t => t.Name));
        Assert.Equal(["mic", "hello", "apps"], tabs[0].Keys.Select(k => k.Id)); // OBS scene keys are not offered
        Assert.Equal("Mic", tabs[0].Keys[0].Label); // from its template
        Assert.Equal(1, tabs[0].Keys[2].FolderKeys);
    }

    [Fact]
    public void A_tab_with_a_name_I_have_comes_in_as_Name_2_and_nothing_of_mine_changes()
    {
        var r = LayoutMerge.Merge(Mine, MyRecipes, Theirs, TheirRecipes, Pick(("work", ["mic", "hello", "apps"])), "en");
        var profiles = r.Layout["profiles"]!.AsArray();
        Assert.Equal(2, profiles.Count);
        Assert.True(JsonNode.DeepEquals(Mine["profiles"]![0], profiles[0])); // mine as it was
        var added = profiles[1]!.AsObject();
        Assert.Equal(("work-2", "Work (2)", "Работа (2)"), (added["id"]!.GetValue<string>(), added["name"]!["en"]!.GetValue<string>(), added["name"]!["bg"]!.GetValue<string>()));
        Assert.Null(added["autoSwitch"]); // would fight with my own tabs
        Assert.Equal(["Work (2)"], r.AddedTabs);
        // Key ids I have get new ones; positions given in the file are kept; OBS scene keys are left out.
        var refs = added["pages"]![0]!["keys"]!.AsArray();
        Assert.Equal("mic-2", refs[0]!.GetValue<string>());
        Assert.Equal("hello", refs[1]!.GetValue<string>());
        Assert.Equal(("apps", 4), (refs[2]!["key"]!.GetValue<string>(), refs[2]!["pos"]![0]!.GetValue<int>()));
        Assert.Equal(3, refs.Count);
        // The folder key brings its folder and its keys.
        Assert.Equal("calc", added["folders"]![0]!["keys"]![0]!.GetValue<string>());
        Assert.Equal(4, r.AddedKeys); // mic, hello, apps, calc
        Assert.True(JsonNode.DeepEquals(Mine["keys"]!["mic"], r.Layout["keys"]!["mic"]));
    }

    [Fact]
    public void Recipes_come_along_and_a_same_named_different_one_is_renamed()
    {
        var r = LayoutMerge.Merge(Mine, MyRecipes, Theirs, TheirRecipes, Pick(("work", ["mic", "hello", "apps"])), "en");
        var recipes = r.NewRecipes!["recipes"]!.AsObject();
        Assert.False(recipes.ContainsKey("mic-toggle")); // I have the same one
        Assert.Equal("theirs", recipes["say-2"]!["actions"]![0]!["text"]!.GetValue<string>());
        Assert.True(recipes.ContainsKey("open-calc"));
        Assert.Equal("say-2", r.Layout["keys"]!["hello"]!["template"]!.GetValue<string>());
        Assert.Equal("open-calc", r.Layout["keys"]!["calc"]!["actions"]![0]!["name"]!.GetValue<string>());
    }

    [Fact]
    public void Only_ticked_keys_come_and_an_unticked_folder_brings_nothing()
    {
        var r = LayoutMerge.Merge(Mine, MyRecipes, Theirs, TheirRecipes, Pick(("work", ["hello"]), ("game", [])), "en");
        var work2 = r.Layout["profiles"]![1]!;
        Assert.Equal(["hello"], work2["pages"]![0]!["keys"]!.AsArray().Select(k => k!.GetValue<string>()));
        Assert.Null(work2["folders"]);
        var game = r.Layout["profiles"]![2]!;
        Assert.Equal("Gaming", game["name"]!.GetValue<string>()); // a new name stays as it is
        Assert.Empty(game["pages"]![0]!["keys"]!.AsArray());
        Assert.Equal(1, r.AddedKeys);
        Assert.False(r.Layout["keys"]!.AsObject().ContainsKey("calc"));
    }

    [Fact]
    public void The_same_file_added_twice_gives_Name_3()
    {
        var once = LayoutMerge.Merge(Mine, MyRecipes, Theirs, TheirRecipes, Pick(("game", ["boom"])), "en");
        var twice = LayoutMerge.Merge(once.Layout, MyRecipes, Theirs, TheirRecipes, Pick(("game", ["boom"])), "en");
        Assert.Equal(["Work", "Gaming", "Gaming (2)"], twice.Layout["profiles"]!.AsArray().Select(p => p!["name"] is JsonObject o ? o["en"]!.GetValue<string>() : p["name"]!.GetValue<string>()));
        Assert.Equal("boom-2", twice.Layout["profiles"]![2]!["pages"]![0]!["keys"]![0]!.GetValue<string>());
    }
}
