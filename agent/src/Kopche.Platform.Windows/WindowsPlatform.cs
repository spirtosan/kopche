using Kopche.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kopche.Platform.Windows;

public static class WindowsPlatform
{
    /// <summary>
    /// Registers the Windows services. Core Audio objects are created on a thread-pool (MTA) thread so no call
    /// ever has to be marshalled to the tray's STA UI thread.
    /// </summary>
    public static IServiceCollection AddWindowsPlatform(this IServiceCollection s)
    {
        s.AddSingleton<IAudioService>(p => Mta(() => new CoreAudioService(p.GetRequiredService<Kopche.Core.Config.AgentOptions>(), p.GetRequiredService<ILogger<CoreAudioService>>())));
        s.AddSingleton<IMediaService>(p => Mta(() => MediaService.Create(p.GetRequiredService<ILogger<MediaService>>())));
        s.AddSingleton<IProcessService, ProcessService>();
        s.AddSingleton<ISystemService, SystemService>();
        s.AddSingleton<IInputService, InputService>();
        s.AddSingleton<IForegroundWatcher, ForegroundWatcher>();
        s.AddSingleton<IHeldKeys, HeldKeys>();
        s.AddSingleton<CpuSensor>();
        s.AddSingleton<ISensorSetup>(p => p.GetRequiredService<CpuSensor>());
        s.AddSingleton<ISystemStats, SystemStats>();
        s.AddSingleton<ICameraPrivacy, CameraPrivacy>();
        s.AddSingleton<Kopche.Core.Actions.IOptionsSource, InstalledApps>(); // before the built-in list: this one wins
        return s;
    }

    private static T Mta<T>(Func<T> create) =>
        Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA ? create() : Task.Run(create).GetAwaiter().GetResult();
}
