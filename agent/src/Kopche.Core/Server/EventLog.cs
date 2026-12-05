using System.Text.Json.Nodes;

namespace Kopche.Core.Server;

/// <summary>One structured agent event, exposed on the test endpoint (docs/testing.md §5).</summary>
/// <param name="ElapsedMs">High-resolution ms since agent start (for latency checks).</param>
public sealed record AgentEvent(long N, DateTimeOffset Time, double ElapsedMs, string Kind, JsonObject Data);

/// <summary>In-memory ring buffer of recent events for tests and diagnostics.</summary>
public sealed class EventLog(int capacity = 2000)
{
    private readonly Lock _gate = new();
    private readonly LinkedList<AgentEvent> _events = new();
    private long _n;
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    public AgentEvent Add(string kind, JsonObject data)
    {
        lock (_gate)
        {
            var e = new AgentEvent(++_n, DateTimeOffset.Now, Clock.Elapsed.TotalMilliseconds, kind, data);
            _events.AddLast(e);
            while (_events.Count > capacity) _events.RemoveFirst();
            return e;
        }
    }

    public IReadOnlyList<AgentEvent> Since(long n)
    {
        lock (_gate) return _events.Where(e => e.N > n).ToList();
    }

    public long Last { get { lock (_gate) return _n; } }

    public void Clear()
    {
        lock (_gate) _events.Clear();
    }
}
