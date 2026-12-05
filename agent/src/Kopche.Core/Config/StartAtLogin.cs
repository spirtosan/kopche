using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Kopche.Core.Config;

/// <summary>Where Windows keeps "start this program when I sign in" (the per-user Run key on Windows).</summary>
public interface IStartupEntry
{
    /// <summary>The saved command line, or null when there is no entry.</summary>
    string? Read();
    /// <summary>Saves the command line and makes sure Windows does not keep it switched off.</summary>
    void Write(string command);
    void Delete();
    /// <summary>True when the person switched the entry off in Windows (Task Manager → Startup apps).</summary>
    bool DisabledByWindows { get; }
}

/// <summary>
/// settings.json <c>startAtLogin</c> kept in step with the startup entry. On by default: a missing setting is a
/// first run and turns it on. Once the person turns it off (tray tick, settings.json or Windows' own Startup apps
/// list) it stays off: nothing here turns it back on by itself.
/// </summary>
public sealed class StartAtLogin
{
    public const string Flag = "--autostart";

    private readonly string _settingsFile;
    private readonly IStartupEntry _entry;
    private readonly string _command;
    private readonly object _gate = new();

    /// <param name="command">The full command Windows should run: the agent's path in quotes plus <see cref="Flag"/>.</param>
    public StartAtLogin(string configDir, IStartupEntry entry, string command)
    {
        _settingsFile = Path.Combine(configDir, "settings.json");
        _entry = entry;
        _command = command;
    }

    /// <summary>The command line for an agent at <paramref name="exePath"/> (plus its config folder when not the default one).</summary>
    public static string CommandFor(string exePath, string? configDir = null) =>
        $"\"{exePath}\" {Flag}" + (configDir != null ? $" --config \"{configDir.TrimEnd('\\', '/')}\"" : "");

    /// <summary>Whether it is on now (the setting; Windows' own off switch counts as off).</summary>
    public bool IsOn
    {
        get { lock (_gate) return ReadSetting() == true && !_entry.DisabledByWindows; }
    }

    /// <summary>At start-up: first run → on; follow the person's choice; fix the saved path when the folder moved.</summary>
    public bool Apply()
    {
        lock (_gate)
        {
            var on = ReadSetting();
            if (on == null) { on = true; WriteSetting(true); }
            else if (on == true && _entry.Read() != null && _entry.DisabledByWindows) { on = false; WriteSetting(false); }

            if (on == true) { if (_entry.Read() != _command) _entry.Write(_command); }
            else if (_entry.Read() != null) _entry.Delete();
            return on.Value;
        }
    }

    /// <summary>The tray tick.</summary>
    public void Set(bool on)
    {
        lock (_gate)
        {
            WriteSetting(on);
            if (on) _entry.Write(_command);
            else _entry.Delete();
        }
    }

    private bool? ReadSetting()
    {
        if (!File.Exists(_settingsFile)) return null;
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(_settingsFile), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return node?["startAtLogin"] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
        }
        catch (JsonException) { return null; }
    }

    private static readonly Regex Existing = new("(\"startAtLogin\"\\s*:\\s*)(true|false)", RegexOptions.Compiled);

    /// <summary>Changes only this one value, so the rest of the person's file (layout, comments) stays as it was.</summary>
    private void WriteSetting(bool on)
    {
        var value = on ? "true" : "false";
        var text = File.Exists(_settingsFile) ? File.ReadAllText(_settingsFile) : "";
        if (Existing.Matches(text).Count == 1)
        {
            text = Existing.Replace(text, m => m.Groups[1].Value + value);
        }
        else
        {
            JsonObject o;
            try
            {
                o = (text.Length > 0 ? JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject : null) ?? [];
            }
            catch (JsonException) { return; } // a broken file is the person's to fix; don't overwrite it
            o["startAtLogin"] = on;
            text = o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile)!);
        File.WriteAllText(_settingsFile, text);
    }
}
