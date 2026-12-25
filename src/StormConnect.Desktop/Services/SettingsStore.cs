using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StormConnect.Protocol;

namespace StormConnect.Desktop.Services;

public sealed class AddressBookEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string StormId { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string HostOrIp { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public bool IsFavorite { get; set; }
    public string Notes { get; set; } = string.Empty;
    public DateTime? LastConnectedUtc { get; set; }
    public string? SavedPasswordProtectedBase64 { get; set; }
    public bool AutoLoginWithPassword { get; set; } = true;
}

public sealed class AuditLogEntry
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Peer { get; set; } = string.Empty;
    public string Mode { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
}

public sealed class AppSettings
{
    public string StormId { get; set; } = string.Empty;
    public string RelayOwnerToken { get; set; } = string.Empty;
    public string Language { get; set; } = "auto";
    public string Theme { get; set; } = "MIDNIGHT";
    public string Accent { get; set; } = "Violet";
    public string FontFamily { get; set; } = "Century Gothic";
    public double UiScale { get; set; } = 1.0;
    public bool SidebarCollapsed { get; set; }

    public bool AllowIncoming { get; set; } = true;
    public bool EnableUnattendedPassword { get; set; } = true;
    public bool DefaultAllowControl { get; set; } = true;
    public bool DefaultAllowClipboard { get; set; } = true;
    public bool DefaultAllowFileTransfer { get; set; } = true;
    public bool DefaultAllowAudio { get; set; } = true;
    public bool DefaultAllowSystemActions { get; set; } = true;

    public int DirectPort { get; set; } = ProtocolConstants.DefaultDirectPort;
    public string RelayUrl { get; set; } = ProtocolConstants.DefaultRelayUrl;
    public bool EnableRelay { get; set; } = true;
    public bool EnableLocalRelayHost { get; set; }
    public int ConnectionMethodIndex { get; set; } = 0;
    public int JpegQuality { get; set; } = 75;
    public bool StartMinimizedToTray { get; set; }

    public string? UnattendedPasswordHash { get; set; }
    public string? UnattendedSaltBase64 { get; set; }
    public string? UnattendedProtectedRawBase64 { get; set; }

    public List<AddressBookEntry> AddressBook { get; set; } = [];
    public List<AuditLogEntry> AuditLogs { get; set; } = [];
}

public sealed class SettingsStore
{
    private readonly string _dataDir;
    private readonly string _settingsPath;

    public AppSettings Current { get; private set; } = new();
    public string DataDirectory => _dataDir;
    public bool IsPortable { get; }

    public SettingsStore()
    {
        var baseDir = AppContext.BaseDirectory;
        IsPortable = File.Exists(Path.Combine(baseDir, "portable.marker")) ||
                     File.Exists(Path.Combine(baseDir, "STORM_PORTABLE.txt"));

        _dataDir = IsPortable
            ? Path.Combine(baseDir, "Data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "STORM CONNECT");

        Directory.CreateDirectory(_dataDir);
        _settingsPath = Path.Combine(_dataDir, "settings.json");
        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath, Encoding.UTF8);
                Current = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch
        {
            Current = new AppSettings();
        }

        bool dirty = false;
        if (string.Equals(Current.RelayUrl, "wss://stormgamesworld.ru/connect-relay", StringComparison.OrdinalIgnoreCase))
        {
            Current.RelayUrl = "";
            dirty = true;
        }
        if (DeviceIdentity.NormalizeId(Current.StormId).Length != 9)
        {
            Current.StormId = GenerateStormId();
            dirty = true;
        }
        else
        {
            Current.StormId = DeviceIdentity.NormalizeId(Current.StormId);
        }

        if (string.IsNullOrWhiteSpace(Current.RelayOwnerToken))
        {
            Current.RelayOwnerToken = GenerateOwnerToken();
            dirty = true;
        }

        if (string.Equals(Current.Language, "pt", StringComparison.OrdinalIgnoreCase))
        {
            Current.Language = "pt-BR";
            dirty = true;
        }
        else if (string.Equals(Current.Language, "ko", StringComparison.OrdinalIgnoreCase))
        {
            Current.Language = "auto";
            dirty = true;
        }

        if (!ThemeService.Fonts.Any(f => string.Equals(f.DisplayName, Current.FontFamily, StringComparison.OrdinalIgnoreCase)))
        {
            Current.FontFamily = ThemeService.Fonts[0].DisplayName;
            dirty = true;
        }

        if (dirty) Save();
    }

    private static string GenerateOwnerToken()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public bool HasUnattendedPassword =>
        !string.IsNullOrWhiteSpace(Current.UnattendedPasswordHash) &&
        !string.IsNullOrWhiteSpace(Current.UnattendedSaltBase64);

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsPath, json, Encoding.UTF8);
        }
        catch { }
    }

    public void SetUnattendedPassword(string? plainPassword)
    {
        if (string.IsNullOrWhiteSpace(plainPassword))
        {
            Current.UnattendedPasswordHash = null;
            Current.UnattendedSaltBase64 = null;
            Current.UnattendedProtectedRawBase64 = null;
            Current.EnableUnattendedPassword = false;
        }
        else
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            Current.UnattendedSaltBase64 = Convert.ToBase64String(salt);
            Current.UnattendedPasswordHash = CryptoSession.HashPassword(plainPassword, salt);
            Current.EnableUnattendedPassword = true;
            Current.UnattendedProtectedRawBase64 = ProtectSecret(plainPassword);
        }
        Save();
    }

    public (string? Hash, byte[]? Salt) GetUnattendedCredentials()
    {
        if (!Current.EnableUnattendedPassword || !HasUnattendedPassword)
            return (null, null);
        try
        {
            return (Current.UnattendedPasswordHash, Convert.FromBase64String(Current.UnattendedSaltBase64!));
        }
        catch
        {
            return (null, null);
        }
    }

    public static string? ProtectSecret(string? plain)
    {
        if (string.IsNullOrWhiteSpace(plain)) return null;
        try
        {
            var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(protectedBytes);
        }
        catch
        {
            return null;
        }
    }

    public static string? UnprotectSecret(string? protectedBase64)
    {
        if (string.IsNullOrWhiteSpace(protectedBase64)) return null;
        try
        {
            var raw = ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(raw);
        }
        catch
        {
            return null;
        }
    }

    public AddressBookEntry? FindAddressBookEntry(string target)
    {
        string trimmed = target.Trim();
        string norm = DeviceIdentity.NormalizeId(trimmed);
        return Current.AddressBook.FirstOrDefault(x =>
            (norm.Length == 9 && DeviceIdentity.NormalizeId(x.StormId) == norm) ||
            (!string.IsNullOrWhiteSpace(x.HostOrIp) && string.Equals(x.HostOrIp.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)));
    }

    public void UpsertSavedConnection(string target, string? alias, string? plainPassword, string? stormIdOverride = null)
    {
        string norm = DeviceIdentity.NormalizeId(stormIdOverride ?? target);
        string hostOrIp = norm.Length == 9 ? string.Empty : target.Trim();
        var existing = FindAddressBookEntry(norm.Length == 9 ? norm : target);
        if (existing is null)
        {
            existing = new AddressBookEntry
            {
                StormId = norm.Length == 9 ? norm : string.Empty,
                HostOrIp = hostOrIp,
                Alias = string.IsNullOrWhiteSpace(alias)
                    ? (norm.Length == 9 ? DeviceIdentity.FormatId(norm) : target.Trim())
                    : alias.Trim(),
                Group = string.Empty
            };
            Current.AddressBook.Insert(0, existing);
        }
        else
        {
            if (norm.Length == 9) existing.StormId = norm;
            if (!string.IsNullOrWhiteSpace(alias)) existing.Alias = alias.Trim();
        }

        if (!string.IsNullOrWhiteSpace(plainPassword))
        {
            existing.SavedPasswordProtectedBase64 = ProtectSecret(plainPassword);
            existing.AutoLoginWithPassword = true;
        }
        existing.LastConnectedUtc = DateTime.UtcNow;
        Save();
    }

    public void AddAudit(string peer, string mode, string action)
    {
        Current.AuditLogs.Insert(0, new AuditLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Peer = peer,
            Mode = mode,
            Action = action
        });
        if (Current.AuditLogs.Count > 200)
            Current.AuditLogs.RemoveRange(200, Current.AuditLogs.Count - 200);
        Save();
    }

    private static string GenerateStormId()
    {
        // Deterministic-length 9-digit STORM ID starting from 100..999
        int first = RandomNumberGenerator.GetInt32(100, 1000);
        int mid = RandomNumberGenerator.GetInt32(100, 1000);
        int last = RandomNumberGenerator.GetInt32(100, 1000);
        return $"{first:D3}{mid:D3}{last:D3}";
    }
}
