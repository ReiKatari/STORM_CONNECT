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
    public string UiScalePreset { get; set; } = "auto";
    public bool SidebarCollapsed { get; set; }
    public bool ReducedMotion { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool SyncEcosystemProfile { get; set; } = true;
    public int AutoCheckUpdateHours { get; set; } = 24;

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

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
    // Legacy property kept nullable for migration cleanup; host never persists plaintext/DPAPI raw password
    public string? UnattendedProtectedRawBase64 { get; set; }

    public List<AddressBookEntry> AddressBook { get; set; } = [];
    public List<AuditLogEntry> AuditLogs { get; set; } = [];
}

public sealed class SettingsBackupBundle
{
    public string Schema { get; set; } = "storm.connect.backup/1";
    public DateTime ExportedUtc { get; set; } = DateTime.UtcNow;
    public AppSettings Settings { get; set; } = new();
}

public sealed class SettingsStore
{
    private readonly string _dataDir;
    private readonly string _settingsPath;
    private readonly string? _ecosystemProfilePathOverride;

    public AppSettings Current { get; private set; } = new();
    public string DataDirectory => _dataDir;
    public bool IsPortable { get; }

    public SettingsStore(string? dataDirOverride = null, string? ecosystemProfilePathOverride = null)
    {
        _ecosystemProfilePathOverride = ecosystemProfilePathOverride;
        if (!string.IsNullOrWhiteSpace(dataDirOverride))
        {
            IsPortable = false;
            _dataDir = dataDirOverride;
        }
        else
        {
            var baseDir = AppContext.BaseDirectory;
            IsPortable = File.Exists(Path.Combine(baseDir, "portable.marker")) ||
                         File.Exists(Path.Combine(baseDir, "STORM_PORTABLE.txt"));

            _dataDir = IsPortable
                ? Path.Combine(baseDir, "Data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "STORM CONNECT");
        }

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

        // Security cleanup: never retain reversible DPAPI raw host unattended password on disk
        if (!string.IsNullOrEmpty(Current.UnattendedProtectedRawBase64))
        {
            Current.UnattendedProtectedRawBase64 = null;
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

        // Normalize legacy font names to STORM HYPER VELVET 2.0.0 canonical catalog
        if (string.Equals(Current.FontFamily, "Rajdhani", StringComparison.OrdinalIgnoreCase))
        {
            Current.FontFamily = "Orbitron";
            dirty = true;
        }
        else if (string.Equals(Current.FontFamily, "Cascadia Code", StringComparison.OrdinalIgnoreCase))
        {
            Current.FontFamily = "Fira Code";
            dirty = true;
        }

        if (!ThemeService.Fonts.Any(f => string.Equals(f.DisplayName, Current.FontFamily, StringComparison.OrdinalIgnoreCase)))
        {
            Current.FontFamily = ThemeService.Fonts[0].DisplayName;
            dirty = true;
        }

        if (string.IsNullOrWhiteSpace(Current.UiScalePreset))
        {
            Current.UiScalePreset = Math.Abs(Current.UiScale - 1.0) < 0.005 ? "auto" : ((int)Math.Round(Current.UiScale * 100)).ToString();
            dirty = true;
        }

        if (Current.SyncEcosystemProfile)
        {
            var eco = EcosystemProfileService.ReadProfile(_ecosystemProfilePathOverride);
            if (eco is not null && EcosystemProfileService.ApplyToSettings(Current, eco))
                dirty = true;
        }

        if (dirty) Save(syncEcosystem: false);
    }

    private static string GenerateOwnerToken()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public bool HasUnattendedPassword =>
        !string.IsNullOrWhiteSpace(Current.UnattendedPasswordHash) &&
        !string.IsNullOrWhiteSpace(Current.UnattendedSaltBase64);

    public void Save(bool syncEcosystem = true)
    {
        try
        {
            Current.UnattendedProtectedRawBase64 = null;
            var json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
            var tmp = $"{_settingsPath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmp, json, Encoding.UTF8);
            File.Move(tmp, _settingsPath, overwrite: true);

            if (syncEcosystem && Current.SyncEcosystemProfile)
            {
                try { EcosystemProfileService.WriteProfile(Current, _ecosystemProfilePathOverride); } catch { }
            }
        }
        catch { }
    }

    public string ExportBackupJson(bool includeAddressBook = true, bool includeAuditLogs = false)
    {
        var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(Current)) ?? new AppSettings();
        // Scrub machine-bound DPAPI secrets & private host auth hashes so exported JSON is portable & safe
        copy.RelayOwnerToken = string.Empty;
        copy.UnattendedPasswordHash = null;
        copy.UnattendedSaltBase64 = null;
        copy.UnattendedProtectedRawBase64 = null;
        if (!includeAddressBook)
        {
            copy.AddressBook = [];
        }
        else
        {
            foreach (var entry in copy.AddressBook)
                entry.SavedPasswordProtectedBase64 = null;
        }
        if (!includeAuditLogs)
            copy.AuditLogs = [];

        var bundle = new SettingsBackupBundle
        {
            Schema = "storm.connect.backup/1",
            ExportedUtc = DateTime.UtcNow,
            Settings = copy
        };
        return JsonSerializer.Serialize(bundle, new JsonSerializerOptions { WriteIndented = true });
    }

    public bool ImportBackupJson(string json, bool importAddressBook = true, bool importAuditLogs = false)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        AppSettings? imported = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("Settings", out var sProp) && sProp.ValueKind == JsonValueKind.Object)
                imported = JsonSerializer.Deserialize<AppSettings>(sProp.GetRawText());
            else
                imported = JsonSerializer.Deserialize<AppSettings>(json);
        }
        catch
        {
            return false;
        }
        if (imported is null) return false;

        // Preserve local device identity, owner token, and unattended credentials
        Current.Language = string.IsNullOrWhiteSpace(imported.Language) ? Current.Language : imported.Language;
        Current.Theme = string.IsNullOrWhiteSpace(imported.Theme) ? Current.Theme : imported.Theme;
        Current.Accent = string.IsNullOrWhiteSpace(imported.Accent) ? Current.Accent : imported.Accent;
        Current.FontFamily = string.IsNullOrWhiteSpace(imported.FontFamily) ? Current.FontFamily : imported.FontFamily;
        Current.UiScale = Math.Clamp(imported.UiScale, 0.75, 2.0);
        Current.UiScalePreset = string.IsNullOrWhiteSpace(imported.UiScalePreset) ? "auto" : imported.UiScalePreset;
        Current.SidebarCollapsed = imported.SidebarCollapsed;
        Current.ReducedMotion = imported.ReducedMotion;
        Current.CloseToTray = imported.CloseToTray;
        Current.SyncEcosystemProfile = imported.SyncEcosystemProfile;
        Current.AutoCheckUpdateHours = Math.Clamp(imported.AutoCheckUpdateHours, 1, 720);
        Current.AllowIncoming = imported.AllowIncoming;
        Current.DefaultAllowControl = imported.DefaultAllowControl;
        Current.DefaultAllowClipboard = imported.DefaultAllowClipboard;
        Current.DefaultAllowFileTransfer = imported.DefaultAllowFileTransfer;
        Current.DefaultAllowAudio = imported.DefaultAllowAudio;
        Current.DefaultAllowSystemActions = imported.DefaultAllowSystemActions;
        Current.DirectPort = imported.DirectPort is > 0 and <= 65535 ? imported.DirectPort : Current.DirectPort;
        Current.RelayUrl = imported.RelayUrl ?? string.Empty;
        Current.EnableRelay = imported.EnableRelay;
        Current.EnableLocalRelayHost = imported.EnableLocalRelayHost;
        Current.ConnectionMethodIndex = Math.Clamp(imported.ConnectionMethodIndex, 0, 2);
        Current.JpegQuality = Math.Clamp(imported.JpegQuality, 25, 95);
        Current.StartMinimizedToTray = imported.StartMinimizedToTray;

        if (importAddressBook && imported.AddressBook is not null)
        {
            foreach (var entry in imported.AddressBook)
            {
                entry.SavedPasswordProtectedBase64 = null;
                var existing = FindAddressBookEntry(string.IsNullOrWhiteSpace(entry.StormId) ? entry.HostOrIp : entry.StormId);
                if (existing is null)
                    Current.AddressBook.Add(entry);
                else
                {
                    existing.Alias = entry.Alias;
                    existing.HostOrIp = entry.HostOrIp;
                    existing.MacAddress = entry.MacAddress;
                    existing.Group = entry.Group;
                    existing.Notes = entry.Notes;
                    existing.IsFavorite = entry.IsFavorite;
                }
            }
        }

        if (importAuditLogs && imported.AuditLogs is not null)
        {
            Current.AuditLogs = imported.AuditLogs.Take(200).ToList();
        }

        Save(syncEcosystem: true);
        return true;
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
            Current.UnattendedProtectedRawBase64 = null;
        }
        Save(syncEcosystem: false);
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
        Save(syncEcosystem: false);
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
        Save(syncEcosystem: false);
    }

    private static string GenerateStormId()
    {
        int first = RandomNumberGenerator.GetInt32(100, 1000);
        int mid = RandomNumberGenerator.GetInt32(100, 1000);
        int last = RandomNumberGenerator.GetInt32(100, 1000);
        return $"{first:D3}{mid:D3}{last:D3}";
    }
}
