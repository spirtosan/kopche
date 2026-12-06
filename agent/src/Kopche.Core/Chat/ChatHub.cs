using Kopche.Core.Config;
using Kopche.Core.Protocol;
using Microsoft.Extensions.Logging;

namespace Kopche.Core.Chat;

/// <summary>
/// The chat tab's source (M27): reads the Twitch channel set on the PC's Settings page, but only while the layout has a
/// chat tab (no tab = no connection to Twitch at all). Keeps the last <see cref="Keep"/> lines for decks that connect
/// later, and sends new lines in small batches (a busy chat sends many per second).
/// </summary>
public sealed class ChatHub : IDisposable
{
    public const int Keep = 100;
    public static readonly TimeSpan BatchDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan[] Retry = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)];

    private readonly AgentOptions _options;
    private readonly ILogger _log;
    private readonly IChatConnection _connection;
    private readonly object _gate = new();
    private readonly List<(ChatLine Line, string Login)> _lines = [];
    private readonly List<ChatLine> _newLines = [];
    private readonly List<string> _removed = [];
    private bool _replace;
    private Timer? _batch;
    private CancellationTokenSource? _run;
    private string? _running; // the channel being read now
    private bool _tab;
    private bool _fake;
    private string _status = "off";

    /// <summary>Something changed: a batch for every deck (lines, removals, status).</summary>
    public event Action<ChatMessage>? Updated;

    public ChatHub(AgentOptions options, ILogger<ChatHub> log, IChatConnection? connection = null)
    {
        _options = options;
        _log = log;
        _connection = connection ?? new TwitchConnection();
        _options.ChatSettingsChanged += Apply;
    }

    public string Status { get { lock (_gate) return _status; } }
    public string? Channel => string.IsNullOrEmpty(_options.TwitchChannel) ? null : _options.TwitchChannel;

    /// <summary>The layout has (or no longer has) a chat tab.</summary>
    public void SetTabPresent(bool present)
    {
        lock (_gate) { if (_tab == present) return; _tab = present; }
        Apply();
    }

    /// <summary>Tests and guide pictures: no real connection; lines come only from <see cref="Receive"/>.</summary>
    public void UseFake()
    {
        lock (_gate) _fake = true;
        Apply();
    }

    /// <summary>What a deck gets when it connects: the status and the last lines.</summary>
    public ChatMessage Snapshot()
    {
        lock (_gate) return new ChatMessage(_status, Channel, _lines.Select(l => l.Line).ToList(), Replace: true);
    }

    /// <summary>Starts, stops or switches the reading to match the settings and the layout.</summary>
    private void Apply()
    {
        var channel = Channel;
        lock (_gate)
        {
            var want = _tab && channel != null && !_fake ? channel : null;
            var changed = want != _running;
            if (changed)
            {
                _run?.Cancel();
                _run = null;
                if (_running != null || want != null) ClearLocked(); // another channel: its old lines go
                _running = want;
                if (want != null)
                {
                    _run = new CancellationTokenSource();
                    var ct = _run.Token;
                    _ = Task.Run(() => LoopAsync(want, ct), CancellationToken.None);
                }
            }
            SetStatusLocked(!_tab ? "off" : channel == null ? "no-channel" : _fake ? "live" : !changed && _status is "live" or "error" ? _status : "connecting");
        }
    }

    private async Task LoopAsync(string channel, CancellationToken ct)
    {
        var attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            Exception? failure = null;
            var joined = false;
            try
            {
                await _connection.RunAsync(channel, raw => Receive(raw), () =>
                {
                    joined = true;
                    lock (_gate) if (!ct.IsCancellationRequested) SetStatusLocked("live");
                }, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e) { failure = e; }
            if (ct.IsCancellationRequested) return;
            if (joined) attempt = 0;
            var wait = Retry[Math.Min(attempt++, Retry.Length - 1)];
            _log.LogInformation("Twitch chat #{Channel}: {What}; trying again in {Wait} s", channel, failure?.Message ?? "connection closed", wait.TotalSeconds);
            lock (_gate) if (!ct.IsCancellationRequested) SetStatusLocked(failure != null || !joined ? "error" : "connecting");
            try { await Task.Delay(wait, ct); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One raw Twitch line (from the connection, or from the test endpoint).</summary>
    public void Receive(string raw)
    {
        if (TwitchIrc.Parse(raw) is { } line && TwitchIrc.ToEvent(line) is { } e) Apply(e);
    }

    public void Apply(ChatEvent e)
    {
        lock (_gate)
        {
            switch (e)
            {
                case ChatAdd add:
                    _lines.Add((add.Line, add.Login));
                    if (_lines.Count > Keep) _lines.RemoveRange(0, _lines.Count - Keep);
                    _newLines.Add(add.Line);
                    if (_newLines.Count > Keep) _newLines.RemoveRange(0, _newLines.Count - Keep);
                    break;
                case ChatRemove r:
                    RemoveLocked(l => l.Line.Id == r.Id);
                    break;
                case ChatRemoveUser u:
                    RemoveLocked(l => string.Equals(l.Login, u.Login, StringComparison.OrdinalIgnoreCase));
                    break;
                case ChatClearAll:
                    ClearLocked();
                    break;
            }
            _batch ??= new Timer(_ => Flush(), null, BatchDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void RemoveLocked(Func<(ChatLine Line, string Login), bool> which)
    {
        foreach (var l in _lines.Where(which).ToList())
        {
            _lines.Remove(l);
            if (!_newLines.Remove(l.Line)) _removed.Add(l.Line.Id); // not sent yet: simply never sent
        }
    }

    private void ClearLocked()
    {
        _lines.Clear();
        _newLines.Clear();
        _removed.Clear();
        _replace = true;
    }

    private void SetStatusLocked(string status)
    {
        if (_status == status && !_replace) return;
        _status = status;
        _batch?.Dispose();
        _batch = null;
        ThreadPool.QueueUserWorkItem(_ => Flush()); // a status change goes out at once
    }

    /// <summary>Sends what piled up since the last batch.</summary>
    public void Flush()
    {
        ChatMessage m;
        lock (_gate)
        {
            _batch?.Dispose();
            _batch = null;
            m = _replace
                ? new ChatMessage(_status, Channel, _lines.Select(l => l.Line).ToList(), Replace: true)
                : new ChatMessage(_status, Channel, _newLines.Count > 0 ? _newLines.ToList() : null, Remove: _removed.Count > 0 ? _removed.ToList() : null);
            _replace = false;
            _newLines.Clear();
            _removed.Clear();
        }
        Updated?.Invoke(m);
    }

    public void Dispose()
    {
        _options.ChatSettingsChanged -= Apply;
        lock (_gate)
        {
            _run?.Cancel();
            _batch?.Dispose();
        }
    }
}
