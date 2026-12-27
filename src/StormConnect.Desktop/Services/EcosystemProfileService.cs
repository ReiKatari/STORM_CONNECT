using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StormConnect.Desktop.Services;

public sealed record EcosystemProfileData(
    string? Theme,
    string? Accent,
    string? Font,
    string? Language,
    string? Scale,
    bool? ReducedMotion
);

/// <summary>
/// Cross-application STORM Ecosystem Profile sync (%AppData%\STORM\ecosystem_profile.json).
/// Uses non-destructive JSON object merge and atomic file replacement so sibling STORM apps
/// (STORM ARCHIVATOR, STORM LIMITS, STORM READER, STORM TORRENT) keep their custom fields intact.
/// </summary>
public static class EcosystemProfileService
{
    private static readonly HashSet<string> ValidThemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "midnight", "night", "dark", "day", "fantasy", "cyberpunk", "warhammer", "warhammer 40k", "elemental", "storm"
    };

    public static string GetDefaultProfilePath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
            return Path.Combine(appData, "STORM", "ecosystem_profile.json");
        return Path.Combine(AppContext.BaseDirectory, "Data", "ecosystem_profile.json");
    }

    public static EcosystemProfileData? ReadProfile(string? pathOverride = null)
    {
        var path = string.IsNullOrWhiteSpace(pathOverride) ? GetDefaultProfilePath() : pathOverride;
        try
        {
            if (!File.Exists(path)) return null;
            var raw = File.ReadAllText(path, Encoding.UTF8);
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string? theme = root.TryGetProperty("theme", out var tp) && tp.ValueKind == JsonValueKind.String ? tp.GetString() : null;
            string? accent = root.TryGetProperty("accent", out var ap) && ap.ValueKind == JsonValueKind.String ? ap.GetString() : null;
            string? font = root.TryGetProperty("font", out var fp) && fp.ValueKind == JsonValueKind.String ? fp.GetString() : null;
            string? lang = root.TryGetProperty("language", out var lp) && lp.ValueKind == JsonValueKind.String ? lp.GetString() : null;
            string? scale = root.TryGetProperty("scale", out var sp) && sp.ValueKind == JsonValueKind.String ? sp.GetString() : null;
            bool? reduced = root.TryGetProperty("reduced_motion", out var rp) && (rp.ValueKind == JsonValueKind.True || rp.ValueKind == JsonValueKind.False)
                ? rp.GetBoolean()
                : null;

            return new EcosystemProfileData(theme, accent, font, lang, scale, reduced);
        }
        catch
        {
            return null;
        }
    }

    public static bool ApplyToSettings(AppSettings settings, EcosystemProfileData profile)
    {
        bool changed = false;

        if (!string.IsNullOrWhiteSpace(profile.Theme))
        {
            var t = profile.Theme.Trim();
            if (ValidThemes.Contains(t))
            {
                var canonical = string.Equals(t, "warhammer", StringComparison.OrdinalIgnoreCase)
                    ? "WARHAMMER 40K"
                    : t.ToUpperInvariant();
                if (!string.Equals(settings.Theme, canonical, StringComparison.OrdinalIgnoreCase))
                {
                    settings.Theme = canonical;
                    changed = true;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(profile.Accent))
        {
            var acc = profile.Accent.Trim();
            var matched = ThemeService.Accents.FirstOrDefault(a =>
                string.Equals(a.PrimaryHex, acc, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Name, acc, StringComparison.OrdinalIgnoreCase));
            if (matched is not null && !string.Equals(settings.Accent, matched.Name, StringComparison.OrdinalIgnoreCase))
            {
                settings.Accent = matched.Name;
                changed = true;
            }
        }

        if (!string.IsNullOrWhiteSpace(profile.Font))
        {
            var font = ThemeService.Fonts.FirstOrDefault(f =>
                string.Equals(f.DisplayName, profile.Font.Trim(), StringComparison.OrdinalIgnoreCase));
            if (font is not null && !string.Equals(settings.FontFamily, font.DisplayName, StringComparison.OrdinalIgnoreCase))
            {
                settings.FontFamily = font.DisplayName;
                changed = true;
            }
        }

        if (!string.IsNullOrWhiteSpace(profile.Language))
        {
            var lang = profile.Language.Trim();
            if (string.Equals(lang, "auto", StringComparison.OrdinalIgnoreCase) ||
                LocalizationService.Languages.Any(l => string.Equals(l.Code, lang, StringComparison.OrdinalIgnoreCase)))
            {
                if (!string.Equals(settings.Language, lang, StringComparison.OrdinalIgnoreCase))
                {
                    settings.Language = lang;
                    changed = true;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(profile.Scale))
        {
            var sc = profile.Scale.Trim().ToLowerInvariant().TrimEnd('%');
            if (sc == "auto")
            {
                if (!string.Equals(settings.UiScalePreset, "auto", StringComparison.OrdinalIgnoreCase) || Math.Abs(settings.UiScale - 1.0) > 0.001)
                {
                    settings.UiScalePreset = "auto";
                    settings.UiScale = 1.0;
                    changed = true;
                }
            }
            else if (int.TryParse(sc, out int pct) && pct is >= 75 and <= 200)
            {
                double dbl = Math.Round(pct / 100.0, 2);
                if (!string.Equals(settings.UiScalePreset, pct.ToString(), StringComparison.Ordinal) || Math.Abs(settings.UiScale - dbl) > 0.001)
                {
                    settings.UiScalePreset = pct.ToString();
                    settings.UiScale = dbl;
                    changed = true;
                }
            }
        }

        if (profile.ReducedMotion.HasValue && settings.ReducedMotion != profile.ReducedMotion.Value)
        {
            settings.ReducedMotion = profile.ReducedMotion.Value;
            changed = true;
        }

        return changed;
    }

    public static void WriteProfile(AppSettings settings, string? pathOverride = null)
    {
        var path = string.IsNullOrWhiteSpace(pathOverride) ? GetDefaultProfilePath() : pathOverride;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        JsonObject obj = new();
        try
        {
            if (File.Exists(path))
            {
                var existing = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
                if (existing is not null) obj = existing;
            }
        }
        catch
        {
            obj = new JsonObject();
        }

        var themeKey = string.Equals(settings.Theme, "WARHAMMER 40K", StringComparison.OrdinalIgnoreCase)
            ? "warhammer"
            : settings.Theme.Trim().ToLowerInvariant();
        var accentHex = ThemeService.Accents
            .FirstOrDefault(a => string.Equals(a.Name, settings.Accent, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(a.PrimaryHex, settings.Accent, StringComparison.OrdinalIgnoreCase))
            ?.PrimaryHex.ToUpperInvariant() ?? "#8B5CF6";
        var scaleStr = string.IsNullOrWhiteSpace(settings.UiScalePreset)
            ? (Math.Abs(settings.UiScale - 1.0) < 0.005 ? "auto" : ((int)Math.Round(settings.UiScale * 100)).ToString())
            : settings.UiScalePreset;

        obj["theme"] = themeKey;
        obj["accent"] = accentHex;
        obj["font"] = settings.FontFamily;
        obj["language"] = settings.Language;
        obj["scale"] = scaleStr;
        obj["reduced_motion"] = settings.ReducedMotion;
        obj["updated_by"] = "STORM CONNECT";
        obj["updated_at"] = DateTime.UtcNow.ToString("O");

        var json = obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        var tmp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, json, Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }
}
