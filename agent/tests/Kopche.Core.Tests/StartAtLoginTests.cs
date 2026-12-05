using Kopche.Core.Config;

namespace Kopche.Core.Tests;

/// <summary>"Start with Windows": on by default, the person's "off" is kept, a moved folder gets its new path.</summary>
public sealed class StartAtLoginTests : IDisposable
{
    private sealed class FakeEntry : IStartupEntry
    {
        public string? Command;
        public bool DisabledByWindows { get; set; }
        public int Writes;
        public string? Read() => Command;
        public void Write(string command) { Command = command; DisabledByWindows = false; Writes++; }
        public void Delete() { Command = null; DisabledByWindows = false; }
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kopche-autostart-" + Guid.NewGuid().ToString("N"));
    private readonly FakeEntry _entry = new();
    private const string Cmd = "\"C:\\Kopche\\Kopche.Agent.exe\" --autostart";

    public StartAtLoginTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Settings => Path.Combine(_dir, "settings.json");
    private StartAtLogin Make(string command = Cmd) => new(_dir, _entry, command);

    [Fact]
    public void First_run_without_a_setting_turns_it_on()
    {
        File.WriteAllText(Settings, "{\n  \"port\": 48200\n}");
        Assert.True(Make().Apply());
        Assert.Equal(Cmd, _entry.Command);
        Assert.Contains("\"startAtLogin\": true", File.ReadAllText(Settings));
        Assert.Contains("\"port\": 48200", File.ReadAllText(Settings));
    }

    [Fact]
    public void First_run_without_a_settings_file_turns_it_on()
    {
        Assert.True(Make().Apply());
        Assert.Equal(Cmd, _entry.Command);
        Assert.True(Make().IsOn);
    }

    [Fact]
    public void The_persons_off_is_kept_on_every_start()
    {
        File.WriteAllText(Settings, "{ \"startAtLogin\": true }");
        var a = Make();
        a.Apply();
        a.Set(false);
        Assert.Null(_entry.Command);
        for (var i = 0; i < 3; i++) Assert.False(Make().Apply());
        Assert.Null(_entry.Command);
        Assert.Contains("\"startAtLogin\": false", File.ReadAllText(Settings));
    }

    [Fact]
    public void Off_in_Windows_Startup_apps_counts_as_the_persons_off()
    {
        File.WriteAllText(Settings, "{ \"startAtLogin\": true }");
        Make().Apply();
        _entry.DisabledByWindows = true; // Task Manager → Startup apps → Disabled
        Assert.False(Make().IsOn);
        Assert.False(Make().Apply());
        Assert.False(Make().Apply());
        Assert.Contains("\"startAtLogin\": false", File.ReadAllText(Settings));
    }

    [Fact]
    public void The_tick_turns_it_on_again()
    {
        File.WriteAllText(Settings, "{ \"startAtLogin\": false }");
        var a = Make();
        Assert.False(a.Apply());
        a.Set(true);
        Assert.Equal(Cmd, _entry.Command);
        Assert.True(a.IsOn);
    }

    [Fact]
    public void A_moved_folder_updates_the_saved_path()
    {
        File.WriteAllText(Settings, "{ \"startAtLogin\": true }");
        Make().Apply();
        var moved = StartAtLogin.CommandFor(@"D:\Tools\Kopche\Kopche.Agent.exe");
        Make(moved).Apply();
        Assert.Equal("\"D:\\Tools\\Kopche\\Kopche.Agent.exe\" --autostart", _entry.Command);
        var writes = _entry.Writes;
        Make(moved).Apply(); // same path: nothing to write
        Assert.Equal(writes, _entry.Writes);
    }

    [Fact]
    public void Only_the_one_value_changes_in_the_file()
    {
        const string text = "{\n  // my notes\n  \"port\": 48200,\n  \"startAtLogin\":true,\n  \"language\": \"bg\"\n}";
        File.WriteAllText(Settings, text);
        Make().Set(false);
        Assert.Equal(text.Replace("\"startAtLogin\":true", "\"startAtLogin\":false"), File.ReadAllText(Settings));
    }

    [Fact]
    public void Command_line_quotes_the_path_and_adds_a_custom_config_folder()
    {
        Assert.Equal("\"C:\\My Apps\\Kopche.Agent.exe\" --autostart", StartAtLogin.CommandFor(@"C:\My Apps\Kopche.Agent.exe"));
        Assert.Equal("\"C:\\K\\Kopche.Agent.exe\" --autostart --config \"D:\\cfg\"", StartAtLogin.CommandFor(@"C:\K\Kopche.Agent.exe", @"D:\cfg\"));
    }
}
