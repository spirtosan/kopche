namespace Kopche.Core.Config;

/// <summary>
/// Tray → "Restart Kopche": a fresh copy from the same .exe with the same start options, then this one quits cleanly.
/// The new copy gets <see cref="Flag"/> &lt;old pid&gt;, so the "a second copy quits quietly" rule lets it wait for its turn
/// (the old copy's single-instance lock) instead of quitting. The PC editor's port and secret are handed over in an
/// environment variable (read once and cleared, so programs Kopche starts never see it): an open editor page simply
/// keeps working after the restart.
/// </summary>
public static class Restart
{
    public const string Flag = "--restarted-from";
    public const string HandoverVariable = "KOPCHE_RESTART_EDITOR";

    /// <summary>How long a restarted copy waits for the old one to finish quitting.</summary>
    public static readonly TimeSpan WaitForOld = TimeSpan.FromSeconds(30);

    /// <summary>Start options that only made sense once: the pairing window, "started by Windows", an older handover.</summary>
    private static readonly string[] OneTime = ["--pair", StartAtLogin.Flag];

    /// <summary>The new copy's arguments: the same options (a relative --config made absolute), plus <see cref="Flag"/> pid.</summary>
    public static List<string> ArgsFor(IReadOnlyList<string> original, int pid, string? currentDir = null)
    {
        var args = new List<string>();
        for (var i = 0; i < original.Count; i++)
        {
            var a = original[i];
            if (a == Flag) { i++; continue; }
            if (OneTime.Contains(a)) continue;
            args.Add(a);
            if (a is "--config" or "--port" && i + 1 < original.Count)
            {
                var v = original[++i];
                args.Add(a == "--config" ? Path.GetFullPath(v, currentDir ?? Environment.CurrentDirectory) : v);
            }
        }
        args.Add(Flag);
        args.Add(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return args;
    }

    /// <summary>The value for <see cref="HandoverVariable"/>.</summary>
    public static string Handover(int editorPort, string editorSecret) => $"{editorPort}:{editorSecret}";

    /// <summary>Reads the handover (if any) and removes it from this process's environment.</summary>
    public static (int Port, string Secret)? TakeHandover()
    {
        var v = Environment.GetEnvironmentVariable(HandoverVariable);
        Environment.SetEnvironmentVariable(HandoverVariable, null);
        return Parse(v);
    }

    public static (int Port, string Secret)? Parse(string? value)
    {
        var parts = value?.Split(':', 2);
        return parts is [var p, var s] && int.TryParse(p, out var port) && port is > 0 and < 65536 &&
               s.Length is >= 16 and <= 128 && s.All(char.IsAsciiLetterOrDigit)
            ? (port, s) : null;
    }

    /// <summary>
    /// The restarted copy waits until the old one has let go of the single-instance lock. True = its turn now
    /// (an old copy that ended without letting go counts too: Windows hands the lock over as "abandoned").
    /// </summary>
    public static bool WaitForTurn(Mutex mutex, TimeSpan timeout)
    {
        try { return mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; }
    }
}
