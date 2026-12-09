using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Kopche.Core.Config;
using Kopche.Core.Platform;
using Kopche.Core.State;
using Kopche.Core.Twitch;
using Kopche.Plugins.Builtin;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kopche.Core.Tests;

/// <summary>M29: Twitch login (device code), stream info changes and the key's state — against a fake Twitch.</summary>
public sealed class TwitchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kopche-tw-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeTwitch _fake = new();
    private readonly AgentOptions _options;

    public TwitchTests()
    {
        Directory.CreateDirectory(_dir);
        _options = new AgentOptions { ConfigDir = _dir };
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static readonly Kopche.Core.Actions.StepContext Ctx = new() { DeviceId = "d", KeyId = "k", Log = NullLogger.Instance };

    private TwitchService New() => new(_options, NullLogger<TwitchService>.Instance, new HttpClient(_fake), authBase: "http://auth", apiBase: "http://api");

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) await Task.Delay(50);
        Assert.True(done());
    }

    private async Task<TwitchService> LoggedIn()
    {
        var tw = New();
        tw.SetClientId("abcdefghij0123456789");
        var code = await tw.StartLoginAsync(CancellationToken.None);
        Assert.Equal("ABCD-EFGH", code.UserCode);
        _fake.Authorized = true;
        await Until(() => tw.LoggedIn && tw.Info != null);
        return tw;
    }

    [Fact]
    public async Task The_category_list_searches_twitch_as_you_type_and_starts_with_your_own_category()
    {
        var before = New();
        Assert.Empty(await new TwitchCategoriesOptions(before).GetAsync(CancellationToken.None)); // not logged in: nothing
        before.Dispose();
        using var tw = await LoggedIn();
        Kopche.Core.Actions.IOptionsSource list = new TwitchCategoriesOptions(tw);
        var top = (await list.GetAsync("en", CancellationToken.None)).Select(o => o.Value).ToList();
        Assert.Equal(["Just Chatting", "League of Legends"], top);                  // own category first, not twice
        var found = (await list.SearchAsync("en", "fort", CancellationToken.None)).Select(o => o.Value).ToList();
        Assert.Equal(["Fortnite", "Fortnite Festival"], found);
        Assert.Empty(await list.SearchAsync("en", "zzzz", CancellationToken.None));
    }

    [Fact]
    public async Task Login_with_a_code_then_the_channel_info_is_read_and_the_tokens_are_not_kept_in_plain_text()
    {
        using var tw = await LoggedIn();
        Assert.Equal("someone", tw.Login);
        Assert.Equal("Just Chatting", tw.Info!.GameName);
        var file = File.ReadAllText(Path.Combine(_dir, "twitch.json"));
        Assert.DoesNotContain("ACCESS1", file);
        Assert.DoesNotContain("REFRESH1", file);
        using var again = New(); // a restart: still logged in
        Assert.True(again.LoggedIn);
        Assert.Equal("someone", again.Login);
    }

    [Fact]
    public async Task Changing_category_title_language_and_tags_sends_one_patch_and_the_state_follows_twitch()
    {
        using var tw = await LoggedIn();
        var state = new TwitchStateProvider(tw);
        Assert.Equal(false, state.Read(new StateRef("twitch.playing", "League of Legends")));
        var plugin = new TwitchStreamPlugin(tw);
        var step = new JsonObject { ["do"] = "twitch.stream", ["category"] = "league of legends", ["title"] = "Ranked", ["language"] = "en", ["tags"] = "English, Bulgarian, Russian" };
        await plugin.ExecuteAsync(Ctx, step, CancellationToken.None);
        var sent = Assert.Single(_fake.Patches);
        Assert.Equal("21779", sent["game_id"]!.GetValue<string>());
        Assert.Equal("Ranked", sent["title"]!.GetValue<string>());
        Assert.Equal("en", sent["broadcaster_language"]!.GetValue<string>());
        Assert.Equal(["English", "Bulgarian", "Russian"], sent["tags"]!.AsArray().Select(t => t!.GetValue<string>()));
        Assert.Equal(true, state.Read(new StateRef("twitch.playing", "League of Legends")));
        Assert.Equal("Ranked", state.Read(new StateRef("twitch.title")));
    }

    [Fact]
    public async Task Only_the_title_changes_when_only_the_title_is_filled_in()
    {
        using var tw = await LoggedIn();
        await new TwitchStreamPlugin(tw).ExecuteAsync(Ctx, new JsonObject { ["do"] = "twitch.stream", ["title"] = "Just the title" }, CancellationToken.None);
        var sent = Assert.Single(_fake.Patches);
        Assert.Equal(["title"], sent.Select(p => p.Key));
    }

    [Fact]
    public async Task An_unknown_category_and_bad_tags_are_refused_before_anything_changes()
    {
        using var tw = await LoggedIn();
        var e = await Assert.ThrowsAsync<ActionException>(() => tw.SetInfoAsync(null, "No Such Game", null, null, CancellationToken.None));
        Assert.Equal("twitch.category-not-found", e.Code);
        await Assert.ThrowsAsync<ActionException>(() => tw.SetInfoAsync(null, null, null, ["has space"], CancellationToken.None));
        Assert.Empty(_fake.Patches);
    }

    [Fact]
    public async Task An_expired_token_is_refreshed_once_and_the_new_refresh_token_kept()
    {
        using var tw = await LoggedIn();
        _fake.ExpireAccess = true;
        await tw.SetInfoAsync("After refresh", null, null, null, CancellationToken.None);
        Assert.Single(_fake.Patches);
        Assert.Equal(1, _fake.Refreshes);
        using var again = New();
        Assert.True(again.LoggedIn);
    }

    [Fact]
    public async Task Without_login_the_key_says_so_and_the_state_is_unavailable()
    {
        using var tw = New();
        var e = await Assert.ThrowsAsync<ActionException>(() => new TwitchStreamPlugin(tw).ExecuteAsync(Ctx,
            new JsonObject { ["do"] = "twitch.stream", ["title"] = "x" }, CancellationToken.None));
        Assert.Equal("twitch.not-logged-in", e.Code);
        Assert.Same(Unavailable.Value, new TwitchStateProvider(tw).Read(new StateRef("twitch.category")));
        Assert.Throws<ActionException>(() => tw.SetClientId("not valid!"));
    }

    [Fact]
    public void Twitch_json_is_never_in_backups()
    {
        Assert.DoesNotContain("twitch.json", Kopche.Core.Backup.SettingsFiles.TopFiles);
    }

    /// <summary>Just enough of id.twitch.tv and api.twitch.tv.</summary>
    private sealed class FakeTwitch : HttpMessageHandler
    {
        public volatile bool Authorized, ExpireAccess;
        public int Refreshes;
        public readonly List<JsonObject> Patches = [];
        private string _access = "ACCESS1";
        private JsonObject _channel = new() { ["game_id"] = "509658", ["game_name"] = "Just Chatting", ["title"] = "Hello", ["broadcaster_language"] = "en", ["tags"] = new JsonArray("English") };

        private static HttpResponseMessage J(HttpStatusCode s, string json) => new(s) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var url = req.RequestUri!.AbsoluteUri;
            var form = req.Content is FormUrlEncodedContent f ? System.Web.HttpUtility.ParseQueryString(await f.ReadAsStringAsync(ct)) : null;
            if (url == "http://auth/oauth2/device")
                return J(HttpStatusCode.OK, """{"device_code":"DEV","user_code":"ABCD-EFGH","verification_uri":"https://www.twitch.tv/activate?device-code=ABCD-EFGH","expires_in":1800,"interval":1}""");
            if (url == "http://auth/oauth2/token")
            {
                if (form!["grant_type"] == "refresh_token")
                {
                    if (form["refresh_token"] != "REFRESH1") return J(HttpStatusCode.BadRequest, """{"message":"Invalid refresh token"}""");
                    Refreshes++;
                    _access = "ACCESS2";
                    ExpireAccess = false;
                    return J(HttpStatusCode.OK, """{"access_token":"ACCESS2","refresh_token":"REFRESH1","expires_in":14000}""");
                }
                return Authorized
                    ? J(HttpStatusCode.OK, """{"access_token":"ACCESS1","refresh_token":"REFRESH1","expires_in":14000}""")
                    : J(HttpStatusCode.BadRequest, """{"status":400,"message":"authorization_pending"}""");
            }
            if (req.Headers.Authorization?.Parameter != _access || ExpireAccess) return J(HttpStatusCode.Unauthorized, """{"message":"Invalid OAuth token"}""");
            if (url == "http://api/helix/users") return J(HttpStatusCode.OK, """{"data":[{"id":"42","login":"someone"}]}""");
            if (url.StartsWith("http://api/helix/channels?broadcaster_id=42"))
            {
                if (req.Method == HttpMethod.Patch)
                {
                    var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                    lock (Patches) Patches.Add(body);
                    foreach (var (k, v) in body) _channel[k] = v?.DeepClone();
                    if (body["game_id"]?.GetValue<string>() == "21779") _channel["game_name"] = "League of Legends";
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                return J(HttpStatusCode.OK, new JsonObject { ["data"] = new JsonArray(_channel.DeepClone()) }.ToJsonString());
            }
            if (url.StartsWith("http://api/helix/games?name="))
                return J(HttpStatusCode.OK, url.EndsWith("league%20of%20legends", StringComparison.OrdinalIgnoreCase) ? """{"data":[{"id":"21779","name":"League of Legends"}]}""" : """{"data":[]}""");
            if (url.StartsWith("http://api/helix/search/categories"))
                return J(HttpStatusCode.OK, url.Contains("query=fort") ? """{"data":[{"id":"33214","name":"Fortnite"},{"id":"1","name":"Fortnite Festival"}]}""" : """{"data":[]}""");
            if (url.StartsWith("http://api/helix/games/top"))
                return J(HttpStatusCode.OK, """{"data":[{"id":"509658","name":"Just Chatting"},{"id":"21779","name":"League of Legends"}]}""");
            return J(HttpStatusCode.NotFound, "{}");
        }
    }
}
