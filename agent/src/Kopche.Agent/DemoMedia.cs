using Kopche.Core.Platform;

namespace Kopche.Agent;

/// <summary>--demo: a fixed song instead of what really plays on this PC (guide screenshots stay free of personal data).</summary>
internal sealed class DemoMedia : IMediaService
{
    public event Action? Changed { add { } remove { } }
    public NowPlaying? Current { get; } = new(true, "Demo song", "Kopche", "Music");
    public Task SendAsync(MediaCommand command, CancellationToken ct) => Task.CompletedTask;
    public void Dispose() { }
}
