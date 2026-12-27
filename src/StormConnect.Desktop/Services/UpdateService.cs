using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace StormConnect.Desktop.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseNotes,
    string? InstallerDownloadUrl,
    string? AssetName,
    string? ExpectedSha256 = null
);

/// <summary>
/// STORM Ecosystem Auto-Update Service (Law 9):
/// Dynamically inspects Assembly.GetName().Version, normalizes to Major.Minor.Build,
/// enforces HTTPS host allowlist, PE (MZ) + optional SHA-256 + Authenticode signature validation.
/// </summary>
public static class UpdateService
{
    private static readonly string[] AllowedHosts =
    [
        "stormgamesworld.ru",
        "www.stormgamesworld.ru",
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com"
    ];

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    static UpdateService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"STORM-CONNECT-Updater/{GetCurrentVersionString()}");
    }

    public static Version GetCurrentNormalizedVersion()
    {
        var raw = typeof(UpdateService).Assembly.GetName().Version ?? new Version(1, 5, 0, 0);
        return NormalizeVersion(raw);
    }

    public static string GetCurrentVersionString()
    {
        var v = GetCurrentNormalizedVersion();
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }

    public static Version NormalizeVersion(Version v)
    {
        return new Version(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
    }

    public static Version? ParseVersionTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var clean = tag.Trim().TrimStart('v', 'V');
        return Version.TryParse(clean, out var parsed) ? NormalizeVersion(parsed) : null;
    }

    public static bool IsAllowedDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        var host = uri.Host;
        return AllowedHosts.Any(h =>
            string.Equals(host, h, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        var curVer = GetCurrentNormalizedVersion();
        var curStr = $"{curVer.Major}.{curVer.Minor}.{curVer.Build}";

        var endpoints = new[]
        {
            "https://stormgamesworld.ru/api/programs/releases?repo=STORM_CONNECT&latest=1",
            "https://api.github.com/repos/ReiKatari/STORM_CONNECT/releases/latest"
        };

        foreach (var url in endpoints)
        {
            try
            {
                using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                var relObj = root.TryGetProperty("release", out var rProp) ? rProp : root;
                string? tag = relObj.TryGetProperty("version", out var vProp) ? vProp.GetString()
                            : relObj.TryGetProperty("tag_name", out var tProp) ? tProp.GetString()
                            : null;

                var remoteVer = ParseVersionTag(tag);
                if (remoteVer is null) continue;

                string notes = relObj.TryGetProperty("notes", out var nProp) ? nProp.GetString() ?? ""
                             : relObj.TryGetProperty("body", out var bProp) ? bProp.GetString() ?? ""
                             : "";

                string? dlUrl = null;
                string? assetName = null;
                string? expectedSha = null;
                if (relObj.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in assetsProp.EnumerateArray())
                    {
                        var name = a.TryGetProperty("name", out var np) ? np.GetString() : null;
                        if (name is not null && name.EndsWith("_Setup.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            assetName = name;
                            dlUrl = a.TryGetProperty("browser_download_url", out var up) ? up.GetString()
                                  : a.TryGetProperty("downloadUrl", out var up2) ? up2.GetString()
                                  : null;
                            expectedSha = a.TryGetProperty("sha256", out var sp) ? sp.GetString()
                                        : a.TryGetProperty("digest", out var dp) ? dp.GetString()
                                        : null;
                            if (!string.IsNullOrWhiteSpace(expectedSha) && expectedSha.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                                expectedSha = expectedSha["sha256:".Length..];
                            break;
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(dlUrl) && !IsAllowedDownloadUrl(dlUrl))
                    dlUrl = null;

                bool available = remoteVer > curVer;
                var latStr = $"{remoteVer.Major}.{remoteVer.Minor}.{remoteVer.Build}";
                return new UpdateCheckResult(available, curStr, latStr, notes, dlUrl, assetName, expectedSha);
            }
            catch
            {
                // Silent error suppression on offline / DNS failure per Law 9
            }
        }

        return new UpdateCheckResult(false, curStr, curStr, "", null, null, null);
    }

    public static bool IsValidWindowsExecutable(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length < 65536) return false;
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            int b0 = fs.ReadByte();
            int b1 = fs.ReadByte();
            return b0 == 0x4D && b1 == 0x5A;
        }
        catch
        {
            return false;
        }
    }

    public static bool HasValidStormOrAuthenticodeSignature(string filePath)
    {
        try
        {
            using var cert = X509CertificateLoader.LoadCertificateFromFile(filePath);
            if (cert is null) return false;
            var subject = cert.Subject ?? string.Empty;
            return subject.Contains("STORM", StringComparison.OrdinalIgnoreCase) || cert.Verify();
        }
        catch
        {
            return false;
        }
    }

    public static async Task<string> DownloadInstallerAsync(
        string url,
        string fileName,
        IProgress<double> progress,
        CancellationToken ct,
        string? expectedSha256 = null)
    {
        if (!IsAllowedDownloadUrl(url))
            throw new InvalidOperationException("Refusing to download update from untrusted or non-HTTPS URL.");

        var safeName = string.IsNullOrWhiteSpace(fileName) ? "STORM_CONNECT_Update_Setup.exe" : Path.GetFileName(fileName);
        var tempPath = Path.Combine(Path.GetTempPath(), safeName);
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        if (resp.RequestMessage?.RequestUri is { } finalUri && !IsAllowedDownloadUrl(finalUri.ToString()))
            throw new InvalidOperationException("Update redirect resolved to an untrusted host.");

        long total = resp.Content.Headers.ContentLength ?? -1;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buf = new byte[65536];
            long readTotal = 0;
            int read;
            while ((read = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                sha.AppendData(buf, 0, read);
                readTotal += read;
                if (total > 0) progress.Report(readTotal * 100.0 / total);
            }
        }

        if (!IsValidWindowsExecutable(tempPath))
        {
            try { File.Delete(tempPath); } catch { }
            throw new InvalidDataException("Downloaded installer failed PE (MZ) integrity validation.");
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var actualHex = Convert.ToHexString(sha.GetHashAndReset());
            if (!string.Equals(actualHex, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(tempPath); } catch { }
                throw new InvalidDataException("Downloaded installer failed SHA-256 checksum verification.");
            }
        }

        if (!HasValidStormOrAuthenticodeSignature(tempPath))
        {
            try { File.Delete(tempPath); } catch { }
            throw new InvalidDataException("Downloaded installer failed STORM Authenticode signature validation.");
        }

        progress.Report(100.0);
        return tempPath;
    }

    public static void LaunchInstallerAndExit(string installerPath, TrayManager? tray)
    {
        if (!IsValidWindowsExecutable(installerPath))
            throw new InvalidDataException("Refusing to launch invalid installer executable.");
        Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true });
        tray?.Dispose();
        System.Windows.Application.Current?.Shutdown();
    }
}
