using Kopche.Core.Actions;
using Kopche.Core.State;

namespace Kopche.Core.Devices;

/// <summary>The battery each connected deck reports (device-status, M11). Forgotten when the deck disconnects.</summary>
public sealed class DeckBatteries
{
    public sealed record Status(int Battery, bool Charging);

    private readonly Dictionary<string, Status> _now = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    public event Action? Changed;

    public Status? Get(string deviceId)
    {
        lock (_gate) return _now.GetValueOrDefault(deviceId);
    }

    public void Set(string deviceId, int? battery, bool? charging)
    {
        lock (_gate)
        {
            var old = _now.GetValueOrDefault(deviceId);
            if (battery is not { } b) return;
            var s = new Status(Math.Clamp(b, 0, 100), charging ?? old?.Charging ?? false);
            if (s == old) return;
            _now[deviceId] = s;
        }
        Changed?.Invoke();
    }

    public void Forget(string deviceId)
    {
        bool removed;
        lock (_gate) removed = _now.Remove(deviceId);
        if (removed) Changed?.Invoke();
    }
}

/// <summary>
/// phone.* state, the argument is the deck's id (the editor offers paired decks by name):
/// phone.battery (0–100), phone.charging, phone.show ("87%"), phone.low (≤ 20 % and not charging).
/// Unavailable (grey) while that deck is not connected.
/// </summary>
public sealed class PhoneStateProvider : IStateProvider
{
    public const int LowAt = 20;
    private static readonly HashSet<string> Known = ["phone.battery", "phone.charging", "phone.show", "phone.low"];
    private readonly DeckBatteries _batteries;

    public PhoneStateProvider(DeckBatteries batteries)
    {
        _batteries = batteries;
        batteries.Changed += () => Changed?.Invoke();
    }

    public string Root => "phone";
    public event Action? Changed;

    public string? Check(StateRef r) =>
        !Known.Contains(r.Name) ? $"unknown state key '{r.Name}'" : string.IsNullOrEmpty(r.Arg) ? $"'{r.Name}' needs the deck's id" : null;

    public object? Read(StateRef r)
    {
        if (r.Arg == null || _batteries.Get(r.Arg) is not { } s) return Unavailable.Value;
        return r.Name switch
        {
            "phone.battery" => (double)s.Battery,
            "phone.charging" => s.Charging,
            "phone.show" => $"{s.Battery}%",
            "phone.low" => s.Battery <= LowAt && !s.Charging,
            _ => null,
        };
    }
}

/// <summary>Paired decks for the battery tile's "Phone" field: id → name.</summary>
public sealed class DecksOptions(DeviceRegistry registry) : IOptionsSource
{
    public string Id => "devices.paired";

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<OptionItem>>(registry.All.Where(d => !d.Revoked).Select(d => new OptionItem(d.DeviceId, d.Name)).ToList());
}
