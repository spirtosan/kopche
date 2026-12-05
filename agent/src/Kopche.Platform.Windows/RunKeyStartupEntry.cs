using Kopche.Core.Config;
using Microsoft.Win32;

namespace Kopche.Platform.Windows;

/// <summary>
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run, value "Kopche" (per user, no admin rights). Windows' own
/// on/off switch for it (Task Manager → Startup apps) lives in Explorer\StartupApproved\Run: an odd first byte = off.
/// </summary>
public sealed class RunKeyStartupEntry(string valueName = "Kopche") : IStartupEntry
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public string? Read()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(valueName) as string;
    }

    public void Write(string command)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue(valueName, command, RegistryValueKind.String);
        // Turning it on in Kopche also clears an old "off" made in Task Manager, or Windows would still skip it.
        using var a = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
        if (a?.GetValue(valueName) != null) a.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public void Delete()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)) k?.DeleteValue(valueName, throwOnMissingValue: false);
        using var a = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
        a?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public bool DisabledByWindows
    {
        get
        {
            using var a = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return a?.GetValue(valueName) is byte[] { Length: > 0 } b && (b[0] & 1) == 1;
        }
    }
}
