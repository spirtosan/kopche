using System.Globalization;
using System.Resources;

namespace Kopche.Agent;

/// <summary>Localized UI strings (Resources/Strings*.resx). Follows the Windows UI language.</summary>
internal static class Strings
{
    private static readonly ResourceManager Rm = new("Kopche.Agent.Resources.Strings", typeof(Strings).Assembly);

    public static string Get(string name, params object[] args)
    {
        var s = Rm.GetString(name, CultureInfo.CurrentUICulture) ?? name;
        return args.Length > 0 ? string.Format(s, args) : s;
    }
}
