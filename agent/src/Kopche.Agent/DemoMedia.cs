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

/// <summary>--demo: Game push-to-talk "holds" keys without sending anything to the PC.</summary>
internal sealed class DemoHeldKeys : IHeldKeys
{
    public void Check(string key) { }
    public void Down(string key) { }
    public void Up(string key) { }
    public event Action<string>? ReleasedByHand { add { } remove { } }
}

/// <summary>--demo: for Game push-to-talk only, Fortnite is always in front (auto profile still sees the real PC).</summary>
internal sealed class DemoFront : IForegroundWatcher
{
    public string? Current => "FortniteClient-Win64-Shipping.exe";
    public event Action? Changed { add { } remove { } }
}
