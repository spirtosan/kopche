using System.Text;
using Kopche.Core.Config;
using Kopche.Core.Layout;

namespace Kopche.Core.Tests;

/// <summary>M18: a broken settings.json, layout or recipe file never stops Kopche.</summary>
public sealed class ConfigRescueTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kopche-rescue-" + Guid.NewGuid().ToString("N"));
    private readonly string _defaults;
    private static readonly DateTime Now = new(2026, 12, 6, 14, 30, 0);

    public ConfigRescueTests()
    {
        Directory.CreateDirectory(_dir);
        _defaults = Path.Combine(_dir, "_defaults");
        Directory.CreateDirectory(Path.Combine(_defaults, "layouts"));
        File.WriteAllText(Path.Combine(_defaults, "settings.json"), """{ "language": "auto" }""");
        File.WriteAllText(Path.Combine(_defaults, "layouts", "default.json"), Layout("Built-in"));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Cfg => Path.Combine(_dir, "cfg");
    private string P(string rel) => Path.Combine(Cfg, rel);

    private static string Layout(string label) =>
        $$"""{ "profiles": [ { "id": "main", "pages": [ { "keys": ["k1"] } ] } ], "keys": { "k1": { "label": "{{label}}" } } }""";

    private void Write(string rel, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(P(rel))!);
        File.WriteAllText(P(rel), text);
    }

    private ConfigRescue.Rescued? RescueSettings() =>
        ConfigRescue.RescueSettings(Cfg, _defaults, f => new AgentOptions { ConfigDir = Cfg }.LoadSettingsFile(f), Now);

    private IReadOnlyList<ConfigRescue.Rescued> RescueLayout() =>
        ConfigRescue.RescueLayout(Cfg, _defaults, () => LayoutConfig.Load(Cfg), Now);

    [Fact]
    public void A_good_settings_file_is_kept_and_quietly_copied()
    {
        Write("settings.json", """{ "language": "bg" }""");
        Assert.Null(RescueSettings());
        Assert.Equal("""{ "language": "bg" }""", File.ReadAllText(P("last-good/settings.json")));
    }

    [Fact]
    public void A_broken_settings_file_is_moved_aside_and_the_last_good_copy_used()
    {
        Write("settings.json", """{ "language": "bg" }""");
        Assert.Null(RescueSettings()); // remembered
        Write("settings.json", "{\n  \"language\": \"ru\"\n  \"port\": 48200\n}"); // missing comma: line 3
        var r = RescueSettings();
        Assert.NotNull(r);
        Assert.Equal(3, r.Line);
        Assert.Equal("last-good", r.From);
        Assert.Equal("settings.broken-2026-12-06-1430.json", r.MovedTo);
        Assert.Equal("""{ "language": "bg" }""", File.ReadAllText(P("settings.json")));
        Assert.Contains("\"ru\"", File.ReadAllText(P(r.MovedTo))); // nothing deleted
        var o = new AgentOptions { ConfigDir = Cfg };
        o.LoadSettingsFile();
        Assert.Equal("bg", o.Language);
    }

    [Fact]
    public void Without_a_last_good_copy_the_built_in_settings_are_used()
    {
        Write("settings.json", "{ oops");
        var r = RescueSettings();
        Assert.Equal("defaults", r!.From);
        Assert.Equal("""{ "language": "auto" }""", File.ReadAllText(P("settings.json")));
    }

    [Fact]
    public void A_wrong_type_counts_as_broken_and_has_no_line()
    {
        Write("settings.json", """{ "port": "abc" }""");
        var r = RescueSettings();
        Assert.NotNull(r);
        Assert.Null(r.Line);
        Assert.Equal("defaults", r.From);
    }

    [Fact]
    public void A_second_broken_file_in_the_same_minute_gets_its_own_name()
    {
        Write("settings.json", "{ oops");
        RescueSettings();
        Write("settings.json", "{ oops again");
        var r = RescueSettings();
        Assert.Equal("settings.broken-2026-12-06-1430-2.json", r!.MovedTo);
        Assert.True(File.Exists(P("settings.broken-2026-12-06-1430.json")));
    }

    [Fact]
    public void A_broken_layout_comes_back_from_the_last_good_copy()
    {
        Write("layouts/default.json", Layout("Mine"));
        Assert.Empty(RescueLayout());
        Assert.True(File.Exists(P("last-good/layouts/default.json")));
        Write("layouts/default.json", "{ \"profiles\": [ }");
        var r = Assert.Single(RescueLayout());
        Assert.Equal("layouts/default.json", r.File);
        Assert.Equal("last-good", r.From);
        Assert.Equal("layouts/default.broken-2026-12-06-1430.json", r.MovedTo);
        Assert.Equal("Mine", LayoutConfig.Load(Cfg).Keys["k1"].Label!.GetValue<string>());
    }

    [Fact]
    public void A_layout_that_reads_but_cannot_be_used_is_replaced_too()
    {
        Write("layouts/default.json", """{ "keys": {} }"""); // no profiles
        var r = Assert.Single(RescueLayout());
        Assert.Null(r.Line);
        Assert.Equal("defaults", r.From);
        Assert.Equal("Built-in", LayoutConfig.Load(Cfg).Keys["k1"].Label!.GetValue<string>());
    }

    [Fact]
    public void A_broken_recipe_file_is_moved_aside_and_no_longer_read()
    {
        Write("layouts/default.json", Layout("Mine"));
        Write("recipes/mine.json", "{ \"recipes\": { ");
        var r = Assert.Single(RescueLayout());
        Assert.Equal("recipes/mine.json", r.File);
        Assert.Equal("none", r.From);
        Assert.False(File.Exists(P("recipes/mine.json")));
        Assert.True(File.Exists(P("recipes/mine.broken-2026-12-06-1430.json")));
        LayoutConfig.Load(Cfg); // the moved-aside file is skipped
        Assert.False(Kopche.Core.Backup.SettingsFiles.IsSettingsPath("recipes/mine.broken-2026-12-06-1430.json"));
    }

    [Fact]
    public void The_message_says_the_file_the_line_and_what_was_used_in_three_languages()
    {
        var r = new ConfigRescue.Rescued("settings.json", "settings.broken-2026-12-06-1430.json", 12, "x", "last-good");
        Assert.Equal("settings.json has a mistake on line 12, so Kopche started with your last good copy. The broken file is kept as settings.broken-2026-12-06-1430.json. Nothing was deleted.",
            ConfigRescue.Text(r, "en"));
        Assert.Contains("ред 12", ConfigRescue.Text(r, "bg"));
        Assert.Contains("строке 12", ConfigRescue.Text(r, "ru"));
    }
}
