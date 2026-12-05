using Kopche.Core.State;

namespace Kopche.Core.Tests;

public class ExprTests
{
    private static readonly Dictionary<string, object?> Values = new()
    {
        ["audio.mic.muted"] = true,
        ["audio.speakers.muted"] = false,
        ["audio.volume.speakers"] = 55.0,
        ["obs.scene"] = "BRB",
        ["app.running('obs64.exe')"] = true,
        ["obs.streaming"] = Unavailable.Value,
    };

    private static object? Eval(string text, Func<string, object?>? vars = null) =>
        Expr.Parse(text).Evaluate(r => Values.TryGetValue(r.ToString(), out var v) ? v : Unavailable.Value, vars);

    [Theory]
    [InlineData("audio.mic.muted", true)]
    [InlineData("!audio.mic.muted", false)]
    [InlineData("audio.mic.muted && audio.speakers.muted", false)]
    [InlineData("audio.mic.muted || audio.speakers.muted", true)]
    [InlineData("!audio.speakers.muted && audio.mic.muted", true)]
    [InlineData("obs.scene == 'BRB'", true)]
    [InlineData("obs.scene != 'BRB'", false)]
    [InlineData("audio.volume.speakers >= 50", true)]
    [InlineData("audio.volume.speakers < 50", false)]
    [InlineData("app.running('obs64.exe')", true)]
    [InlineData("(audio.mic.muted || false) && !(audio.speakers.muted)", true)]
    [InlineData("true || false && false", true)] // && binds tighter than ||
    [InlineData("-1 < 0", true)]
    public void Evaluates(string text, bool expected) => Assert.Equal(expected, Expr.Truthy(Eval(text)));

    [Fact]
    public void Unavailable_input_makes_the_whole_expression_unavailable()
    {
        Assert.Same(Unavailable.Value, Eval("obs.streaming"));
        Assert.Same(Unavailable.Value, Eval("audio.mic.muted || obs.streaming")); // no short-circuit hiding it
    }

    [Fact]
    public void Truthiness_and_variables()
    {
        Assert.True(Expr.Truthy("x"));
        Assert.False(Expr.Truthy(""));
        Assert.False(Expr.Truthy(0.0));
        Assert.False(Expr.Truthy(null));
        Assert.True(Expr.Truthy(Eval("$prev != null", n => n == "prev" ? "Main" : null)));
        Assert.False(Expr.Truthy(Eval("$prev != null", _ => null)));
    }

    [Fact]
    public void Collects_refs_with_arguments()
    {
        var refs = Expr.Parse("audio.group.muted('work') && app.running('x.exe') || audio.mic.muted && audio.mic.muted").Refs().ToList();
        Assert.Contains(new StateRef("audio.group.muted", "work"), refs);
        Assert.Contains(new StateRef("audio.mic.muted"), refs);
        Assert.Equal(3, refs.Count);
    }

    [Theory]
    [InlineData("audio.mic.muted &&", "ends too early")]
    [InlineData("audio.mic.muted )", "unexpected ')'")]
    [InlineData("muted", "not a state key")]
    [InlineData("app.running(obs)", "quoted string")]
    [InlineData("obs.scene == 'BRB", "not closed")]
    public void Syntax_errors_say_where(string text, string message)
    {
        var e = Assert.Throws<ExprException>(() => Expr.Parse(text));
        Assert.Contains(message, e.Message);
        Assert.Matches(@"\(at \d+\)", e.Message);
    }
}

public class KeyLooksTests
{
    [Fact]
    public void Bad_or_unknown_state_refs_show_the_error_look_with_a_config_badge()
    {
        var layout = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""
            { "profiles": [ { "id": "w", "pages": [ { "id": "p1", "keys": ["a", "b", "c"] } ] } ],
              "keys": { "a": { "state": "audio.mic.mutd" }, "b": { "state": "audio.mic.muted &&" }, "c": { "state": "media.playing" } } }
            """)!;
        var cfg = Kopche.Core.Layout.LayoutConfig.FromJson(layout, new Dictionary<string, System.Text.Json.Nodes.JsonObject>());
        var store = new StateStore();
        var audio = new FakeAudioService();
        var hub = new StateHub([new Kopche.Plugins.Builtin.AudioStateProvider(audio, new Kopche.Plugins.Builtin.AudioGroups(audio, new Kopche.Core.Config.AgentOptions { ConfigDir = Path.Combine(Path.GetTempPath(), "kopche-none-" + Guid.NewGuid().ToString("N")) }, Microsoft.Extensions.Logging.Abstractions.NullLogger<Kopche.Plugins.Builtin.AudioGroups>.Instance)), new Kopche.Plugins.Builtin.MediaStateProvider(new Kopche.Core.Platform.NullPlatform.Media())]);
        var looks = new KeyLooks(store, hub, Microsoft.Extensions.Logging.Abstractions.NullLogger<KeyLooks>.Instance);
        looks.Load(cfg);
        Assert.Equal(("error", "config"), (store.Get("a")!.Look, store.Get("a")!.Badge));
        Assert.Equal("error", store.Get("b")!.Look);
        Assert.Equal("off", store.Get("c")!.Look);
        Assert.Contains("unknown state key", looks.ConfigErrors["a"]);
    }
}
