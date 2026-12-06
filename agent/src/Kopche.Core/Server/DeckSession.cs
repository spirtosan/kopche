using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Kopche.Core.Protocol;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Server;

/// <summary>One connected deck: handshake, receive loop, ordered send queue, liveness.</summary>
public sealed class DeckSession
{
    private const int MaxMessageBytes = 1024 * 1024;

    private readonly DeckServer _server;
    private readonly WebSocket _socket;
    private readonly ILogger _log;
    private readonly Channel<Message> _outbox = Channel.CreateUnbounded<Message>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private long _snapshotSeq = -1; // updates with seq <= this are already in the last snapshot
    private long _lastPingTicks = Environment.TickCount64;
    private long _writtenSeq = -1;          // seq of the last snapshot/update written to the socket
    private long _writtenSeqAtLastPing = -1;

    public string SessionId { get; } = "s-" + Guid.NewGuid().ToString("N")[..8];
    public string Remote { get; }
    public string? DeviceId { get; private set; }
    public string? Transport { get; private set; }
    public bool Authenticated => DeviceId != null;
    public DateTimeOffset ConnectedAt { get; } = DateTimeOffset.Now;
    public DateTimeOffset? LastPing { get; private set; }

    internal DeckSession(DeckServer server, WebSocket socket, string remote, ILogger log)
    {
        _server = server;
        _socket = socket;
        Remote = remote;
        _log = log;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        var token = linked.Token;
        var writer = Task.Run(() => WriteLoopAsync(token), CancellationToken.None);
        var watchdog = Task.Run(() => WatchdogAsync(token), CancellationToken.None);
        try
        {
            Send(new HelloMessage(_server.AgentId, _server.Options.AgentName, DeckServer.AgentVersion, [ProtocolInfo.Version], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            await ReadLoopAsync(token);
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException e) { _log.LogDebug("Session {Id} socket error: {Msg}", SessionId, e.Message); }
        finally
        {
            _server.SessionEnded(this);
            _outbox.Writer.TryComplete();
            await _cts.CancelAsync();
            await Task.WhenAll(writer.ContinueWith(_ => { }), watchdog.ContinueWith(_ => { }));
            _log.LogInformation("Session {Id} ({Device}) closed", SessionId, DeviceId ?? "unauthenticated");
        }
    }

    // ---------- sending ----------

    internal void Send(Message m) => _outbox.Writer.TryWrite(m);

    internal void EnqueueStateUpdate(StateUpdateMessage update)
    {
        if (!Authenticated) return;
        Send(update);
    }

    internal void SendLayoutAndSnapshot()
    {
        if (DeviceId == null) return;
        Send(_server.BuildLayout(DeviceId));
        SendSnapshot();
        if (_server.ChatForDeck() is { } chat) Send(chat); // M27: the chat tab's status and last lines
    }

    internal void SendSnapshot()
    {
        var snap = _server.BuildSnapshot(DeviceId);
        Interlocked.Exchange(ref _snapshotSeq, snap.Seq);
        Send(snap);
    }

    private async Task WriteLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var m in _outbox.Reader.ReadAllAsync(ct))
            {
                // Updates already covered by a later snapshot are skipped; the deck would ignore them anyway.
                if (m is StateUpdateMessage u && u.Seq <= Interlocked.Read(ref _snapshotSeq)) continue;
                if (m is CloseRequest c)
                {
                    await _socket.CloseOutputAsync(c.Status, c.Reason, ct);
                    // Give the deck a moment to answer the close handshake, then drop the connection.
                    _cts.CancelAfter(TimeSpan.FromSeconds(2));
                    return;
                }
                var json = MessageCodec.Encode(m);
                await _socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);
                if (m is StateUpdateMessage su) Interlocked.Exchange(ref _writtenSeq, Math.Max(_writtenSeq, su.Seq));
                else if (m is StateSnapshotMessage ss) Interlocked.Exchange(ref _writtenSeq, Math.Max(_writtenSeq, ss.Seq));
                if (m is ActionStatusMessage s)
                    _server.Emit("status-sent", new JsonObject { ["pressId"] = s.PressId, ["keyId"] = s.KeyId, ["status"] = s.Status });
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { _cts.Cancel(); }
    }

    /// <summary>Sends a close frame after the queued messages (e.g. auth-error first, then close).</summary>
    internal void Close(WebSocketCloseStatus status, string reason)
    {
        if (!_outbox.Writer.TryWrite(new CloseRequest(status, reason))) _cts.Cancel();
    }

    private sealed record CloseRequest(WebSocketCloseStatus Status, string Reason) : Message
    {
        public override string Type => "_close";
    }

    // ---------- receiving ----------

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (!ct.IsCancellationRequested && _socket.State == WebSocketState.Open)
        {
            ms.SetLength(0);
            WebSocketReceiveResult r;
            do
            {
                r = await _socket.ReceiveAsync(buffer, ct);
                if (r.MessageType == WebSocketMessageType.Close) return;
                ms.Write(buffer, 0, r.Count);
                if (ms.Length > MaxMessageBytes) { Close(WebSocketCloseStatus.MessageTooBig, "too big"); return; }
            } while (!r.EndOfMessage);

            if (r.MessageType != WebSocketMessageType.Text) continue;
            var json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            Message msg;
            try { msg = MessageCodec.Decode(json); }
            catch (ProtocolException e)
            {
                _log.LogWarning("Session {Id}: bad message: {Msg}", SessionId, e.Message);
                if (!Authenticated) { Send(new AuthErrorMessage("not-authenticated", e.Message)); Close((WebSocketCloseStatus)4401, "bad handshake"); return; }
                Send(new ErrorMessage(e.Code, e.Message));
                continue;
            }
            Handle(msg);
        }
    }

    private void Handle(Message msg)
    {
        if (!Authenticated)
        {
            switch (msg)
            {
                case AuthMessage auth:
                    var reply = _server.Authenticate(this, auth);
                    Send(reply);
                    if (reply is AuthOkMessage)
                    {
                        DeviceId = auth.DeviceId;
                        Transport = auth.Transport;
                        _lastPingTicks = Environment.TickCount64;
                        SendLayoutAndSnapshot();
                    }
                    else Close((WebSocketCloseStatus)(reply is AuthErrorMessage { Code: "unsupported-protocol" } ? 4426 : 4401), "auth failed");
                    return;
                case PairRequestMessage pair:
                    // On success the deck stores the token and sends auth on this same socket.
                    var pairReply = _server.HandlePairRequest(pair);
                    Send(pairReply);
                    if (pairReply is not PairOkMessage) Close((WebSocketCloseStatus)4401, "pairing failed");
                    return;
                default:
                    Send(new AuthErrorMessage("not-authenticated", $"'{msg.Type}' before auth"));
                    Close((WebSocketCloseStatus)4401, "not authenticated");
                    return;
            }
        }

        switch (msg)
        {
            case PingMessage ping:
                _lastPingTicks = Environment.TickCount64;
                LastPing = DateTimeOffset.Now;
                var written = Interlocked.Read(ref _writtenSeq);
                Send(new PongMessage(ping.Id, ping.Ts, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), written));
                // By now the deck must have applied everything written before the previous ping.
                // If it is behind that (missed update) or ahead (impossible), send a fresh snapshot.
                if (ping.StateSeq < _writtenSeqAtLastPing || ping.StateSeq > written) SendSnapshot();
                _writtenSeqAtLastPing = written;
                break;
            case PressMessage press:
                _ = _server.HandlePress(DeviceId!, press, Send);
                break;
            case ResyncMessage:
                SendSnapshot();
                break;
            case EditorMessage em:
                _ = _server.HandleEditor(DeviceId!, em, Send);
                break;
            case DeviceStatusMessage st:
                _server.Batteries.Set(DeviceId!, st.Battery, st.Charging);
                break;
            case DeviceSettingsMessage ds:
                _server.ApplyDeviceSettings(DeviceId!, ds);
                SendLayoutAndSnapshot();
                break;
            case UnknownMessage u:
                _log.LogDebug("Ignoring unknown message type {Type}", u.RawType);
                break;
            case ErrorMessage err:
                _log.LogWarning("Deck {Device} reported error {Code}: {Msg}", DeviceId, err.Code, err.Message);
                break;
            default:
                Send(new ErrorMessage("unknown-type", $"'{msg.Type}' is not accepted from a deck"));
                break;
        }
    }

    // ---------- liveness ----------

    private async Task WatchdogAsync(CancellationToken ct)
    {
        var opts = _server.Options;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(ct))
        {
            var age = Environment.TickCount64 - _lastPingTicks;
            if (!Authenticated && DateTimeOffset.Now - ConnectedAt > opts.HandshakeTimeout)
            {
                Send(new AuthErrorMessage("handshake-timeout", "No auth within the handshake time"));
                Close((WebSocketCloseStatus)4408, "handshake timeout");
                return;
            }
            // A deck pings every intervalMs; three missed pings = dead socket.
            if (Authenticated && age > 3L * opts.HeartbeatIntervalMs + opts.HeartbeatTimeoutMs)
            {
                _log.LogInformation("Session {Id} ({Device}) missed pings for {Age} ms, closing", SessionId, DeviceId, age);
                _cts.Cancel();
                _socket.Abort();
                return;
            }
        }
    }
}
