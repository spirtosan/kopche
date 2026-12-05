using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kopche.Core.Network;

public static class NetworkInfo
{
    /// <summary>
    /// Private IPv4 addresses of interfaces that are up and have a gateway (skips Hyper-V/WSL/VPN-less virtual adapters).
    /// These go into the pairing QR so the deck can reach the PC over Wi-Fi.
    /// </summary>
    public static IReadOnlyList<string> LanAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                        && n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a))
            .Select(a => a.ToString())
            .Distinct()
            .ToList();

    public static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }
}

/// <summary>Persistent agent identity (agent.json). The id survives restarts so decks recognise this PC.</summary>
public static class AgentIdentity
{
    public static string LoadOrCreate(string configDir)
    {
        var file = Path.Combine(configDir, "agent.json");
        if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?["agentId"]?.GetValue<string>() is { Length: > 0 } id)
            return id;
        id = Guid.NewGuid().ToString();
        Directory.CreateDirectory(configDir);
        File.WriteAllText(file, new JsonObject { ["agentId"] = id }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return id;
    }
}
