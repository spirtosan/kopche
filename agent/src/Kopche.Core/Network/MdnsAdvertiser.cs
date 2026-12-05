using Makaretu.Dns;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Network;

/// <summary>Advertises the agent as _kopche._tcp.local with TXT id/v/name (docs/protocol.md §1).</summary>
public sealed class MdnsAdvertiser : IDisposable
{
    public const string ServiceType = "_kopche._tcp";

    private readonly MulticastService _mdns;
    private readonly ServiceDiscovery _sd;

    public MdnsAdvertiser(string agentId, string agentName, int port, ILogger log)
    {
        _mdns = new MulticastService();
        _sd = new ServiceDiscovery(_mdns);
        var instance = new string(agentName.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-').ToArray());
        var profile = new ServiceProfile(instance, ServiceType, (ushort)port);
        profile.AddProperty("id", agentId);
        profile.AddProperty("v", "1");
        profile.AddProperty("name", agentName);
        _sd.Advertise(profile);
        _mdns.Start();
        _sd.Announce(profile);
        log.LogInformation("mDNS: advertising {Instance}.{Type}.local on port {Port}", instance, ServiceType, port);
    }

    public void Dispose()
    {
        try { _sd.Unadvertise(); } catch { /* best effort on shutdown */ }
        _sd.Dispose();
        _mdns.Stop();
        _mdns.Dispose();
    }
}
