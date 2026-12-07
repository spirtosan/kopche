using System.Text.Json.Nodes;
using Kopche.Core.Actions;
using Kopche.Core.Platform;
using Kopche.Core.State;
using Kopche.Core.Twitch;

namespace Kopche.Plugins.Builtin;

/// <summary>
/// twitch.stream (M29) — changes the Twitch stream info: category (a game's name), title, language, tags. Only what
/// is filled in changes. Tags: written with commas ("English, Bulgarian, Russian"); they replace all the tags.
/// </summary>
public sealed class TwitchStreamPlugin(TwitchService twitch) : IActionPlugin
{
    public PluginInfo Info { get; } = new("twitch.stream", "twitch", DefaultTimeoutMs: 20000);

    public async Task<StepResult> ExecuteAsync(StepContext ctx, JsonObject step, CancellationToken ct)
    {
        var category = Param.OptString(step, "category");
        var title = Param.OptString(step, "title");
        var language = Param.OptString(step, "language");
        var tagText = Param.OptString(step, "tags");
        IReadOnlyList<string>? tags = string.IsNullOrWhiteSpace(tagText) ? null
            : tagText.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => t.Replace(" ", "")).Where(t => t.Length > 0).ToList();
        if (string.IsNullOrWhiteSpace(category) && string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(language) && tags == null)
            throw Param.Invalid("category", "fill in at least the category or the title");
        if (language is { Length: > 0 } && (language.Trim().Length != 2 || !language.Trim().All(char.IsAsciiLetter)))
            throw Param.Invalid("language", "two letters, like en, bg or ru");
        await twitch.SetInfoAsync(title, category, language, tags, ct);
        return StepResult.Success;
    }
}

/// <summary>
/// twitch.* state, read from Twitch (every minute and right after a change): <c>twitch.category</c> and
/// <c>twitch.title</c> (text), <c>twitch.playing('League of Legends')</c> = that is the category now. Unavailable
/// while not logged in or not read yet.
/// </summary>
public sealed class TwitchStateProvider : IStateProvider
{
    private readonly TwitchService _twitch;

    public TwitchStateProvider(TwitchService twitch)
    {
        _twitch = twitch;
        twitch.Changed += () => Changed?.Invoke();
        twitch.Start();
    }

    public string Root => "twitch";
    public event Action? Changed;

    public string? Check(StateRef r) => r.Name switch
    {
        "twitch.category" or "twitch.title" => r.Arg != null ? $"'{r.Name}' takes no argument" : null,
        "twitch.playing" => string.IsNullOrWhiteSpace(r.Arg) ? "'twitch.playing' needs the category's name, e.g. twitch.playing('Fortnite')" : null,
        _ => $"unknown state key '{r.Name}'",
    };

    public object? Read(StateRef r)
    {
        if (!_twitch.LoggedIn || _twitch.Info is not { } info) return Unavailable.Value;
        return r.Name switch
        {
            "twitch.category" => info.GameName ?? "",
            "twitch.title" => info.Title ?? "",
            "twitch.playing" => string.Equals(info.GameName?.Trim(), r.Arg?.Trim(), StringComparison.OrdinalIgnoreCase),
            _ => Unavailable.Value,
        };
    }
}
