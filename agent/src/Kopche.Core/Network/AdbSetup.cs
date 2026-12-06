using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Kopche.Core.Network;

/// <summary>
/// M22 "USB without installing adb". Kopche does not ship adb.exe: Google's ready-made platform-tools come under the
/// Android SDK License Agreement (use, not passing on). Instead, when the user agrees, Kopche downloads Google's own
/// package from dl.google.com, keeps only adb (adb.exe + its two DLLs + Google's NOTICE.txt) in
/// %LOCALAPPDATA%\Kopche\platform-tools (this PC only, never in backups), and uses it only when no adb is installed.
/// Every file must carry a valid Windows signature from Google LLC, or nothing is kept.
/// </summary>
public static class AdbSetup
{
    public const string DownloadUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";
    public const string TermsUrl = "https://developer.android.com/studio/releases/platform-tools";
    private static readonly string[] Keep = ["adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll", "NOTICE.txt", "source.properties"];
    private static readonly string[] MustBeSigned = ["adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll"];
    private const long MaxZip = 64L * 1024 * 1024;

    /// <summary>Where Kopche keeps its own copy (overridable for tests).</summary>
    public static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kopche", "platform-tools");

    public static string OwnAdb => Path.Combine(Folder, "adb.exe");

    /// <summary>Kopche's own copy, if it is there and still signed by Google.</summary>
    public static string? Installed() => File.Exists(OwnAdb) && IsGoogleSigned(OwnAdb) ? OwnAdb : null;

    /// <summary>The version in Google's source.properties ("Pkg.Revision=36.0.0"), or null.</summary>
    public static string? Version()
    {
        var p = Path.Combine(Folder, "source.properties");
        if (!File.Exists(p)) return null;
        return File.ReadLines(p).Select(l => l.Split('=', 2)).FirstOrDefault(kv => kv.Length == 2 && kv[0].Trim() == "Pkg.Revision")?[1].Trim();
    }

    /// <summary>Downloads and unpacks; throws <see cref="AdbSetupException"/> with a plain reason.</summary>
    public static async Task<string> DownloadAsync(HttpClient http, CancellationToken ct = default)
    {
        byte[] zip;
        try
        {
            using var r = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            r.EnsureSuccessStatusCode();
            if (r.Content.Headers.ContentLength > MaxZip) throw new AdbSetupException("adb.download", "The download is too big.");
            zip = await r.Content.ReadAsByteArrayAsync(ct);
        }
        catch (HttpRequestException e) { throw new AdbSetupException("adb.download", $"Could not download it ({e.Message})."); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AdbSetupException("adb.download", "The download took too long."); }
        return Install(zip);
    }

    /// <summary>Unpacks Google's zip: only the adb files, each checked for Google's signature, then moved in place.</summary>
    public static string Install(byte[] zip, Func<string, bool>? isSigned = null)
    {
        isSigned ??= IsGoogleSigned;
        var temp = Folder + ".new";
        try
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            Directory.CreateDirectory(temp);
            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                foreach (var name in Keep)
                {
                    var entry = archive.GetEntry("platform-tools/" + name);
                    if (entry == null)
                    {
                        if (MustBeSigned.Contains(name)) throw new AdbSetupException("adb.broken", $"Google's package has no {name}.");
                        continue;
                    }
                    entry.ExtractToFile(Path.Combine(temp, name), overwrite: true);
                }
            }
            foreach (var name in MustBeSigned)
                if (!isSigned(Path.Combine(temp, name))) throw new AdbSetupException("adb.unsigned", $"{name} is not signed by Google, so it was not kept.");
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            Directory.Move(temp, Folder);
            return OwnAdb;
        }
        catch (InvalidDataException) { throw new AdbSetupException("adb.broken", "The download was broken."); }
        catch (IOException e) { throw new AdbSetupException("adb.write", $"Could not save it ({e.Message}). Is an adb from Kopche still running?"); }
        catch (UnauthorizedAccessException e) { throw new AdbSetupException("adb.write", $"Could not save it ({e.Message})."); }
        finally { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (IOException) { } }
    }

    /// <summary>A valid Authenticode signature (WinVerifyTrust) whose signer is Google LLC.</summary>
    public static bool IsGoogleSigned(string path)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return false;
        try
        {
#pragma warning disable SYSLIB0057 // the signer of a signed file; the signature itself is checked by WinVerifyTrust below
            using var cert = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            if (!cert.Subject.Contains("O=Google LLC", StringComparison.Ordinal)) return false;
        }
        catch (System.Security.Cryptography.CryptographicException) { return false; }
        return WinTrust.Verify(path);
    }

    private static class WinTrust
    {
        private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileInfo
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Data
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData, pSIPClientData;
            public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData, pwszURLReference;
            public uint dwProvFlags, dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [In] ref Guid action, [In] ref Data data);

        public static bool Verify(string path)
        {
            var file = new FileInfo { cbStruct = (uint)Marshal.SizeOf<FileInfo>(), pcwszFilePath = path };
            var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
            try
            {
                Marshal.StructureToPtr(file, pFile, false);
                var data = new Data
                {
                    cbStruct = (uint)Marshal.SizeOf<Data>(),
                    dwUIChoice = 2,          // WTD_UI_NONE
                    fdwRevocationChecks = 0, // WTD_REVOKE_NONE (works offline)
                    dwUnionChoice = 1,       // WTD_CHOICE_FILE
                    pFile = pFile,
                    dwStateAction = 0,
                    dwProvFlags = 0x40,      // WTD_CACHE_ONLY_URL_RETRIEVAL
                };
                var action = GenericVerifyV2;
                return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
            }
            finally
            {
                Marshal.DestroyStructure<FileInfo>(pFile);
                Marshal.FreeHGlobal(pFile);
            }
        }
    }
}

public sealed class AdbSetupException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
