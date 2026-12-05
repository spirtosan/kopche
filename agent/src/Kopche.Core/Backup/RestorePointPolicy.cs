namespace Kopche.Core.Backup;

/// <summary>
/// When automatic restore points are made (pure; the clock is passed in, so tests can use a fake one):
/// <list type="bullet">
/// <item>the first change after a quiet time (30 min without changes) → a point of the state <b>before</b> it;</item>
/// <item>a long editing session → at most one more point every 20 minutes (the state before that change);</item>
/// <item>30 minutes after the last change → one point of the finished state; the session ends.</item>
/// </list>
/// </summary>
public sealed class RestorePointPolicy
{
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(20);

    public enum Act { None, SaveBefore, SaveDuring, SaveFinished }

    private DateTimeOffset? _lastChange;
    private DateTimeOffset _lastPoint;

    /// <summary>An editing session is open (changes seen, the finished point not made yet).</summary>
    public bool InSession => _lastChange != null;

    /// <summary>When <see cref="OnTick"/> should next run (null = no session).</summary>
    public DateTimeOffset? Due => _lastChange + Quiet;

    public Act OnChange(DateTimeOffset now)
    {
        if (_lastChange is not { } last || now - last >= Quiet)
        {
            // A session left open (the PC slept through the timer): its finished state is exactly "before this change".
            _lastChange = now;
            _lastPoint = now;
            return Act.SaveBefore;
        }
        _lastChange = now;
        if (now - _lastPoint >= Every)
        {
            _lastPoint = now;
            return Act.SaveDuring;
        }
        return Act.None;
    }

    public Act OnTick(DateTimeOffset now)
    {
        if (_lastChange is not { } last || now - last < Quiet) return Act.None;
        _lastChange = null;
        return Act.SaveFinished;
    }

    /// <summary>A restore or import starts afresh (its own points were made).</summary>
    public void Reset() => _lastChange = null;
}
