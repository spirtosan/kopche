using Kopche.Core.Actions;
using Kopche.Core.Platform;
using Kopche.Core.State;
using Kopche.Plugins.Builtin;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kopche.Core.Tests;

/// <summary>M32 "Game push-to-talk": the key is held only while a game of the group is in front and Talk is off.</summary>
public sealed class GamePttTests
{
    private const string Game = "FortniteClient-Win64-Shipping.exe";

    private sealed class Groups : IAudioGroups
    {
        public event Action? Changed;
        public HashSet<string> Games = new(StringComparer.OrdinalIgnoreCase) { Game, "LeagueClient.exe" };
        public bool? IsMuted(string group) => group == "games" ? false : null;
        public bool SetGroupMute(string group, bool? value, bool sticky) => false;
        public bool? HasApp(string group, string app) => group == "games" ? Games.Contains(app) : null;
        public void Edit(Action<HashSet<string>> change) { change(Games); Changed?.Invoke(); }
    }

    private readonly FakeHeldKeys _keys = new();
    private readonly FakeForeground _front = new();
    private readonly Groups _groups = new();
    private readonly GamePushToTalk _ptt;
    private readonly GameStateProvider _state;

    public GamePttTests()
    {
        _ptt = new GamePushToTalk(_keys, _front, _groups, NullLogger<GamePushToTalk>.Instance);
        _state = new GameStateProvider(_ptt, _groups);
    }

    private object? Read(string name, string arg = "games|Pause") => _state.Read(new StateRef(name, arg));

    [Fact]
    public void Held_only_while_the_game_is_in_front_and_let_go_when_turned_off()
    {
        _front.Set("chrome.exe");
        _ptt.Set("games", "Pause", null);
        Assert.Empty(_keys.Held); // never sent to another window
        Assert.Equal(true, Read("game.ptt"));
        Assert.Equal("paused", Read("game.ptt.look"));
        Assert.Equal("⏸", Read("game.ptt.badge"));

        _front.Set(Game);
        Assert.Equal(["pause"], _keys.Held);
        Assert.Null(Read("game.ptt.look"));
        Assert.Null(Read("game.ptt.badge"));

        _front.Set("Discord.exe"); // Alt+Tab
        Assert.Empty(_keys.Held);
        Assert.Equal("paused", Read("game.ptt.look"));
        _front.Set(Game); // back: pressed again
        Assert.Equal(["pause"], _keys.Held);

        _ptt.Set("games", "Pause", null);
        Assert.Empty(_keys.Held);
        Assert.Equal(false, Read("game.ptt"));
        Assert.Null(Read("game.ptt.look"));
        Assert.Equal(["down:pause", "up:pause", "down:pause", "up:pause"], _keys.Log);
    }

    [Fact]
    public void Talk_pauses_and_resumes_it()
    {
        _front.Set(Game);
        _ptt.Set("games", "Pause", true);
        _ptt.SetPaused("talk", true);
        Assert.Empty(_keys.Held);
        Assert.Equal("paused", Read("game.ptt.look"));
        _front.Set("LeagueClient.exe"); // another game of the group comes in front: still paused
        Assert.Empty(_keys.Held);
        _ptt.SetPaused("talk", false);
        Assert.Equal(["pause"], _keys.Held);
        Assert.Null(Read("game.ptt.look"));
    }

    [Fact]
    public void A_hand_release_of_the_same_key_is_pressed_again()
    {
        _front.Set(Game);
        _ptt.Set("games", "Pause", true);
        _keys.HandRelease("pause");
        Assert.Equal(["pause"], _keys.Held); // the mic stays open
        _ptt.Set("games", "Pause", false);
        _keys.HandRelease("pause"); // now nothing is held: a hand press is the person's own
        Assert.Empty(_keys.Held);
        Assert.Equal(["down:pause", "hand-up:pause", "down:pause", "up:pause", "hand-up:pause"], _keys.Log);
    }

    [Fact]
    public void The_group_list_changing_takes_effect_at_once()
    {
        _front.Set("NewGame.exe");
        _ptt.Set("games", "Pause", true);
        Assert.Empty(_keys.Held);
        _groups.Edit(g => g.Add("NewGame.exe"));
        Assert.Equal(["pause"], _keys.Held);
    }

    [Fact]
    public void Unknown_group_a_combination_or_a_blocked_key_is_an_error_and_stays_off()
    {
        Assert.Equal("audio.group-not-found", Assert.Throws<ActionException>(() => _ptt.Set("nope", "Pause", true)).Code);
        Assert.Equal("params.invalid", Assert.Throws<ActionException>(() => _ptt.Set("games", "Ctrl+M", true)).Code);
        Assert.Equal(Unavailable.Value, Read("game.ptt", "nope|Pause")); // grey key: no such group

        _front.Set(Game);
        _keys.Block = true; // e.g. the game runs as administrator
        Assert.Throws<ActionException>(() => _ptt.Set("games", "Pause", true));
        Assert.Equal(false, Read("game.ptt"));
        Assert.Empty(_keys.Held);
    }

    [Fact]
    public void The_state_argument_is_checked_and_key_names_match_in_any_case()
    {
        Assert.Null(_state.Check(new StateRef("game.ptt", "games|Pause")));
        Assert.NotNull(_state.Check(new StateRef("game.ptt", "games")));
        Assert.NotNull(_state.Check(new StateRef("game.ptt", null)));
        Assert.NotNull(_state.Check(new StateRef("game.other", "games|Pause")));
        _ptt.Set("games", "pause", true);
        Assert.Equal(true, Read("game.ptt", "games|PAUSE"));
    }

    [Fact]
    public void Kopche_closing_lets_go_of_every_key()
    {
        _front.Set(Game);
        _ptt.Set("games", "F7", true);
        _ptt.Dispose();
        Assert.Empty(_keys.Held);
    }
}
