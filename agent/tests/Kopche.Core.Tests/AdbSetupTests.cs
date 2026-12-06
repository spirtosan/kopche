using System.IO.Compression;
using Kopche.Core.Config;
using Kopche.Core.Network;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kopche.Core.Tests;

/// <summary>M22: USB without installing adb: Google's adb is downloaded only when asked, checked, and kept apart.</summary>
[Collection("AdbSetup")] // AdbSetup.Folder is shared
public sealed class AdbSetupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kopche-adb-" + Guid.NewGuid().ToString("N"));
    private readonly string _oldFolder = AdbSetup.Folder;

    public AdbSetupTests() => AdbSetup.Folder = Path.Combine(_dir, "platform-tools");

    public void Dispose()
    {
        AdbSetup.Folder = _oldFolder;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static byte[] Zip(params string[] names)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var n in names)
            {
                using var w = new StreamWriter(z.CreateEntry("platform-tools/" + n).Open());
                w.Write(n == "source.properties" ? "Pkg.Revision=36.1.0\n" : "x");
            }
        return ms.ToArray();
    }

    private static readonly string[] Google = ["adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll", "fastboot.exe", "sqlite3.exe", "NOTICE.txt", "source.properties"];

    [Fact]
    public void Only_adb_and_Googles_notice_are_kept()
    {
        var adb = AdbSetup.Install(Zip(Google), _ => true);
        Assert.Equal(AdbSetup.OwnAdb, adb);
        Assert.Equal(["AdbWinApi.dll", "AdbWinUsbApi.dll", "NOTICE.txt", "adb.exe", "source.properties"],
            Directory.GetFiles(AdbSetup.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("36.1.0", AdbSetup.Version());
    }

    [Fact]
    public void A_file_not_signed_by_Google_means_nothing_is_kept()
    {
        var e = Assert.Throws<AdbSetupException>(() => AdbSetup.Install(Zip(Google), f => !f.EndsWith("AdbWinApi.dll")));
        Assert.Equal("adb.unsigned", e.Code);
        Assert.False(Directory.Exists(AdbSetup.Folder));
        Assert.Throws<AdbSetupException>(() => AdbSetup.Install([1, 2, 3], _ => true)); // not a zip
        Assert.Equal("adb.broken", Assert.Throws<AdbSetupException>(() => AdbSetup.Install(Zip("NOTICE.txt"), _ => true)).Code);
    }

    [Fact]
    public void A_file_without_Googles_signature_is_not_trusted()
    {
        Directory.CreateDirectory(_dir);
        var fake = Path.Combine(_dir, "adb.exe");
        File.WriteAllText(fake, "MZ not really");
        Assert.False(AdbSetup.IsGoogleSigned(fake));
        // Signed, but by Microsoft, not Google.
        Assert.False(AdbSetup.IsGoogleSigned(Path.Combine(Environment.SystemDirectory, "notepad.exe")));
        // Kopche's own copy is used only when it checks out.
        AdbSetup.Install(Zip(Google), _ => true);
        Assert.Null(AdbSetup.Installed());
    }

    /// <summary>Google's real adb.exe passes (set KOPCHE_REAL_ADB to its path; skipped otherwise, e.g. on build machines).</summary>
    [Fact]
    public void Googles_real_adb_passes_the_check()
    {
        if (Environment.GetEnvironmentVariable("KOPCHE_REAL_ADB") is not { Length: > 0 } real || !File.Exists(real)) return;
        Assert.True(AdbSetup.IsGoogleSigned(real));
    }

    [Fact]
    public async Task The_helper_downloads_only_when_asked_and_then_runs_the_cable_route()
    {
        var options = new AgentOptions { ConfigDir = _dir, AdbPath = Path.Combine(_dir, "nowhere", "adb.exe") };
        using var usb = new UsbHelper(options, NullLogger<UsbHelper>.Instance);
        var asked = 0;
        var fakeAdb = Path.Combine(_dir, "fake-adb.exe");
        usb.Download = _ => { asked++; Directory.CreateDirectory(_dir); File.WriteAllText(fakeAdb, ""); return Task.FromResult(fakeAdb); };
        usb.Find = _ => null; // a fresh PC: no adb anywhere
        usb.Start(48200);
        Assert.Equal("missing", usb.Status);
        Assert.Equal(0, asked);
        await usb.SetUpAsync();
        Assert.Equal(1, asked);
        Assert.Equal(fakeAdb, usb.AdbPath);
        Assert.Equal("installed", usb.Status); // not in Kopche's own folder
        await usb.SetUpAsync(); // already working: no second download
        Assert.Equal(1, asked);

        options.AutoAdbReverse = false;
        Assert.Equal("off", usb.Status);
        Assert.Equal("adb.off", (await Assert.ThrowsAsync<AdbSetupException>(() => usb.SetUpAsync())).Code);
    }
}
