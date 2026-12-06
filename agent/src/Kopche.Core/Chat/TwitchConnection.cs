using System.Net.WebSockets;
using System.Text;

namespace Kopche.Core.Chat;

/// <summary>One connection to a chat service: lines in, until it drops (then it returns or throws).</summary>
public interface IChatConnection
{
    /// <param name="onLine">every raw line received</param>
    /// <param name="onJoined">the channel is joined (chat is live from now on)</param>
    Task RunAsync(string channel, Action<string> onLine, Action onJoined, CancellationToken ct);
}

/// <summary>
/// Twitch chat over its WebSocket (anonymous "justinfan" login: read only, no account). Answers Twitch's PING, and
/// gives up (so the caller connects again) on RECONNECT or when nothing at all arrives for 6 minutes (Twitch pings
/// about every 5).
/// </summary>
public sealed class TwitchConnection : IChatConnection
{
    public static readonly TimeSpan Silence = TimeSpan.FromMinutes(6);

    public async Task RunAsync(string channel, Action<string> onLine, Action onJoined, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        using var connect = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connect.CancelAfter(TimeSpan.FromSeconds(15));
        await ws.ConnectAsync(new Uri(TwitchIrc.Url), connect.Token);
        async Task SendAsync(string line) =>
            await ws.SendAsync(Encoding.UTF8.GetBytes(line + "\r\n"), WebSocketMessageType.Text, true, ct);
        foreach (var line in TwitchIrc.Hello(channel, Random.Shared.Next(10000, 99999))) await SendAsync(line);

        var buffer = new byte[64 * 1024];
        var text = new StringBuilder();
        while (!ct.IsCancellationRequested)
        {
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quiet.CancelAfter(Silence);
            WebSocketReceiveResult r;
            try { r = await ws.ReceiveAsync(buffer, quiet.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return; } // silent too long: connect again
            if (r.MessageType == WebSocketMessageType.Close) return;
            text.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
            if (!r.EndOfMessage) continue;
            foreach (var raw in text.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw.StartsWith("PING", StringComparison.Ordinal)) { await SendAsync("PONG" + raw[4..]); continue; }
                var line = TwitchIrc.Parse(raw);
                if (line == null) continue;
                if (line.Command == "RECONNECT") return;
                if (line.Command == "366" || line.Command == "ROOMSTATE") onJoined(); // end of the name list: joined
                onLine(raw);
            }
            text.Clear();
        }
    }
}
