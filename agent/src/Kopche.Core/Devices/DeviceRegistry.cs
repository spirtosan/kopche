using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kopche.Core.Protocol;

namespace Kopche.Core.Devices;

/// <summary>A paired deck. Only the SHA-256 hash of its token is stored, never the token.</summary>
public sealed record PairedDevice
{
    public required string DeviceId { get; init; }
    public required string Name { get; init; }
    public required string TokenHash { get; init; }
    public string? Model { get; init; }
    public DateTimeOffset PairedAt { get; init; }
    public DateTimeOffset? LastSeen { get; init; }
    public Grid? Grid { get; init; }
    public string? Orientation { get; init; }
    /// <summary>Profiles shown as tabs on this deck (max 3, config order); null = the first 3.</summary>
    public IReadOnlyList<string>? ProfilesShown { get; init; }
    /// <summary>Follow the app in front (profile autoSwitch); null = off (the default since 0.7.0).</summary>
    public bool? AutoProfile { get; init; }
    /// <summary>When the app leaves the front: true = back to the first tab, false = stay; null = as the profile says (autoSwitch.revert).</summary>
    public bool? AutoProfileBack { get; init; }
    public bool Revoked { get; init; }
}

/// <summary>
/// devices.json: paired decks (agent-owned file). Thread-safe; every change is written atomically.
/// </summary>
public sealed class DeviceRegistry
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _file;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PairedDevice> _devices = new();

    public event Action? Changed;

    public DeviceRegistry(string configDir)
    {
        _file = Path.Combine(configDir, "devices.json");
        if (File.Exists(_file))
        {
            var doc = JsonSerializer.Deserialize<DevicesFile>(File.ReadAllText(_file), Json);
            foreach (var d in doc?.Devices ?? []) _devices[d.DeviceId] = d;
        }
    }

    public IReadOnlyList<PairedDevice> All
    {
        get { lock (_gate) return _devices.Values.OrderBy(d => d.PairedAt).ToList(); }
    }

    public PairedDevice? Get(string deviceId)
    {
        lock (_gate) return _devices.GetValueOrDefault(deviceId);
    }

    /// <summary>Creates a new device and returns it with its raw token (shown to the deck once, in pair-ok).</summary>
    public (PairedDevice device, string token) Add(string name, string? model)
    {
        var token = RandomToken(32);
        var device = new PairedDevice
        {
            DeviceId = "d-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant(),
            Name = UniqueName(name),
            TokenHash = Hash(token),
            Model = model,
            PairedAt = DateTimeOffset.Now,
        };
        Update(device);
        return (device, token);
    }

    public enum Check { Ok, Unknown, Revoked, BadToken }

    public Check Verify(string deviceId, string token)
    {
        var d = Get(deviceId);
        if (d == null) return Check.Unknown;
        if (d.Revoked) return Check.Revoked;
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(d.TokenHash), Encoding.ASCII.GetBytes(Hash(token)));
        return ok ? Check.Ok : Check.BadToken;
    }

    /// <summary>Revoked devices are removed from the file; their tokens stop working at once.</summary>
    public bool Remove(string deviceId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _devices.Remove(deviceId);
            if (removed) Save();
        }
        if (removed) Changed?.Invoke();
        return removed;
    }

    public void Update(PairedDevice device)
    {
        lock (_gate)
        {
            _devices[device.DeviceId] = device;
            Save();
        }
        Changed?.Invoke();
    }

    public void Touch(string deviceId)
    {
        lock (_gate)
        {
            if (!_devices.TryGetValue(deviceId, out var d)) return;
            _devices[deviceId] = d with { LastSeen = DateTimeOffset.Now };
            Save();
        }
    }

    private string UniqueName(string name)
    {
        name = string.IsNullOrWhiteSpace(name) ? "Deck" : name.Trim();
        lock (_gate)
        {
            var taken = _devices.Values.Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!taken.Contains(name)) return name;
            for (var i = 2; ; i++) if (!taken.Contains($"{name} {i}")) return $"{name} {i}";
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var tmp = _file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new DevicesFile(_devices.Values.OrderBy(d => d.PairedAt).ToList()), Json));
        File.Move(tmp, _file, overwrite: true);
    }

    internal static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    internal static string RandomToken(int bytes) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record DevicesFile(List<PairedDevice> Devices);
}
