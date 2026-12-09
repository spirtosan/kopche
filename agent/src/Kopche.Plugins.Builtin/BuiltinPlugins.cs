using Microsoft.Extensions.DependencyInjection.Extensions;
using Kopche.Core.Actions;
using Kopche.Core.Platform;
using Kopche.Core.State;
using Microsoft.Extensions.DependencyInjection;

namespace Kopche.Plugins.Builtin;

/// <summary>Registers the built-in state providers and actions. Platform services are registered by the caller.</summary>
public static class BuiltinPlugins
{
    public static IServiceCollection AddBuiltinPlugins(this IServiceCollection s)
    {
        s.AddSingleton<AudioGroups>();
        s.AddSingleton<IAudioGroups>(sp => sp.GetRequiredService<AudioGroups>());
        s.AddSingleton<IStateProvider, AudioStateProvider>();
        s.AddSingleton<IStateProvider, MediaStateProvider>();
        s.AddSingleton<IStateProvider, AppStateProvider>();
        s.AddSingleton<IStateProvider, ObsPlaceholderProvider>();
        s.AddSingleton<IStateProvider, ClockStateProvider>();
        s.AddSingleton<TileTimers>();
        s.AddSingleton<IStateProvider, TimerStateProvider>();
        s.AddSingleton<IStateProvider, StopwatchStateProvider>();
        s.AddSingleton<IStateProvider, CounterStateProvider>();
        s.TryAddSingleton<Kopche.Core.Platform.ISystemStats, Kopche.Core.Platform.NullPlatform.NoStats>(); // the platform's own one wins
        s.TryAddSingleton<Kopche.Core.Platform.ISensorSetup, Kopche.Core.Platform.NullPlatform.NoSensorSetup>();
        s.AddSingleton<IStateProvider, PcStatsProvider>();
        s.TryAddSingleton<ICameraPrivacy, NullPlatform.NoCamera>();
        s.AddSingleton<IStateProvider, SystemStateProvider>();
        s.AddSingleton<GamePushToTalk>();
        s.AddSingleton<IGamePushToTalk>(sp => sp.GetRequiredService<GamePushToTalk>());
        s.AddSingleton<IStateProvider, GameStateProvider>();
        s.TryAddSingleton<Kopche.Core.Twitch.TwitchService>();
        s.AddSingleton<IStateProvider, TwitchStateProvider>();
        s.AddSingleton<IOptionsSource, AudioDevicesOptions>();
        s.AddSingleton<IOptionsSource, AudioAppsOptions>();
        s.AddSingleton<IOptionsSource, AudioGroupsOptions>();
        s.AddSingleton<IOptionsSource, InstalledAppsOptions>();
        s.AddSingleton<IOptionsSource, RunningAppsOptions>();
        s.AddSingleton<IOptionsSource, TwitchCategoriesOptions>();

        s.AddSingleton<IActionPlugin, AudioMutePlugin>();
        s.AddSingleton<IActionPlugin, AudioVolumePlugin>();
        s.AddSingleton<IActionPlugin, AudioDeviceSwitchPlugin>();
        s.AddSingleton<IActionPlugin, AudioAppMutePlugin>();
        s.AddSingleton<IActionPlugin, AudioAppVolumePlugin>();
        s.AddSingleton<IActionPlugin, AudioGroupMutePlugin>();
        s.AddSingleton<IActionPlugin, AudioGroupMuteExceptPlugin>();
        s.AddSingleton<IActionPlugin>(p => new MediaPlugin("media.playpause", MediaCommand.PlayPause, p.GetRequiredService<IMediaService>()));
        s.AddSingleton<IActionPlugin>(p => new MediaPlugin("media.next", MediaCommand.Next, p.GetRequiredService<IMediaService>()));
        s.AddSingleton<IActionPlugin>(p => new MediaPlugin("media.previous", MediaCommand.Previous, p.GetRequiredService<IMediaService>()));
        s.AddSingleton<IActionPlugin>(p => new MediaPlugin("media.stop", MediaCommand.Stop, p.GetRequiredService<IMediaService>()));
        s.AddSingleton<IActionPlugin, AppLaunchPlugin>();
        s.AddSingleton<IActionPlugin, AppClosePlugin>();
        s.AddSingleton<IActionPlugin, UrlOpenPlugin>();
        s.AddSingleton<IActionPlugin, FileOpenPlugin>();
        s.AddSingleton<IActionPlugin, SystemLockPlugin>();
        s.AddSingleton<IActionPlugin, RunPlugin>();
        s.AddSingleton<IActionPlugin, HttpRequestPlugin>();
        s.AddSingleton<IActionPlugin, KeysSendPlugin>();
        s.AddSingleton<IActionPlugin, TextTypePlugin>();
        s.AddSingleton<IActionPlugin, ClipboardSetPlugin>();
        s.AddSingleton<IActionPlugin, ScreenshotPlugin>();
        s.AddSingleton<IActionPlugin, CameraPlugin>();
        s.AddSingleton<IActionPlugin, GamePttPlugin>();
        s.AddSingleton<IActionPlugin, TwitchStreamPlugin>();
        s.AddSingleton<IActionPlugin>(_ => new TileShowPlugin("tile.clock"));
        s.AddSingleton<IActionPlugin, TimerPlugin>();
        s.AddSingleton<IActionPlugin, StopwatchPlugin>();
        s.AddSingleton<IActionPlugin, CounterPlugin>();
        s.AddSingleton<IActionPlugin>(_ => new TileShowPlugin("tile.pc"));
        s.AddSingleton<IActionPlugin>(_ => new TileShowPlugin("tile.battery"));
        foreach (var power in new[] { "sleep", "shutdown", "restart" })
            s.AddSingleton<IActionPlugin>(sp => new PowerPlugin(power, sp.GetRequiredService<ISystemService>()));
        return s;
    }
}
