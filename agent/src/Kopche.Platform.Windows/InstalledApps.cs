using Kopche.Core.Actions;
using Microsoft.Extensions.Logging;

namespace Kopche.Platform.Windows;

/// <summary>
/// <c>apps.installed</c> on Windows: the Start menu's "All apps" list (shell:AppsFolder), so Store apps such as
/// Calculator are there too, not only shortcuts. Label = the app's name; value = <c>shell:AppsFolder\&lt;id&gt;</c>,
/// which app.launch opens with the shell (works for Store apps and normal programs alike).
/// Registered before the built-in Start-menu-shortcut list, so it wins (first registered id wins).
/// </summary>
public sealed class InstalledApps(ILogger<InstalledApps> log) : IOptionsSource
{
    public string Id => "apps.installed";

    public Task<IReadOnlyList<OptionItem>> GetAsync(CancellationToken ct)
    {
        var done = new TaskCompletionSource<IReadOnlyList<OptionItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Shell objects want a single-threaded apartment.
        var t = new Thread(() =>
        {
            try { done.SetResult(Read()); }
            catch (Exception e) { log.LogWarning("Reading the apps list failed: {Msg}", e.Message); done.SetResult([]); }
        }) { IsBackground = true, Name = "apps-list" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return done.Task.WaitAsync(ct);
    }

    private static List<OptionItem> Read()
    {
        var type = Type.GetTypeFromProgID("Shell.Application") ?? throw new InvalidOperationException("no Shell.Application");
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic folder = shell.NameSpace("shell:AppsFolder");
        var byName = new SortedDictionary<string, OptionItem>(StringComparer.CurrentCultureIgnoreCase);
        foreach (dynamic item in folder.Items())
        {
            string name = item.Name;
            string id = item.Path;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
            if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
            // Web links and help files listed in Start are not programs.
            if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase) || id.EndsWith(".url", StringComparison.OrdinalIgnoreCase)
                || id.EndsWith(".chm", StringComparison.OrdinalIgnoreCase) || id.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) continue;
            byName.TryAdd(name, new OptionItem(@"shell:AppsFolder\" + id, name));
        }
        return byName.Values.ToList();
    }
}
