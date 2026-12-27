using System.Windows;
using System.Windows.Media;

namespace StormConnect.Desktop.Services;

public sealed record StormThemePalette(
    string Name,
    string CssKey,
    bool IsLight,
    string BgPrimary,
    string BgSecondary,
    string HeaderBg,
    string CardBg,
    string Surface2,
    string HoverBg,
    string CardBorder,
    string InputBg,
    string TextPrimary,
    string LabelText,
    string TextSecondary,
    string FacetTop,
    string FacetLeft,
    string FacetRight,
    string FacetBottom,
    string FacetOuter,
    string Success,
    string Warning,
    string Error,
    bool HasAuroraFx
)
{
    public override string ToString() => Name;
}

public sealed record StormAccentOption(
    string Name,
    string PrimaryHex,
    string BtnTopHex,
    string BtnBotHex,
    string LegacyAlias = ""
)
{
    public string SecondaryHex => BtnBotHex;
    public override string ToString() => Name;
}

public sealed record StormFontOption(string DisplayName, string WpfFamily)
{
    public override string ToString() => DisplayName;
}

public static class ThemeService
{
    // Exact STORM HYPER VELVET 2.0.0 canonical 9 themes (F:\STORM TEAM\standards\design_system_manifest.json)
    public static readonly IReadOnlyList<StormThemePalette> Themes =
    [
        new("MIDNIGHT", "midnight", false,
            "#0D0B18", "#141026", "#141026", "#191330", "#261E46", "#2E2652", "#342A5E", "#100D1E",
            "#F8FAFC", "#E9E4FA", "#B5A9D8",
            "#4DDACEFF", "#38DACEFF", "#B805030E", "#D604020C", "#1FB4A6F5",
            "#34D399", "#FBBF24", "#FB7185", false),
        new("NIGHT", "night", false,
            "#040508", "#0A0D14", "#0A0D14", "#101520", "#1A2132", "#1E283E", "#26314A", "#07090F",
            "#EEF2FA", "#DCE4F6", "#9AA7C2",
            "#47B0C6F0", "#33B0C6F0", "#B805030E", "#D604020C", "#1F9AB2E0",
            "#34D399", "#FBBF24", "#F87171", false),
        new("DARK", "dark", false,
            "#111318", "#191C22", "#191C22", "#1D2028", "#262A34", "#2B303C", "#353B49", "#13161C",
            "#F4F4F6", "#E2E5EC", "#A1A7B3",
            "#42DAE0EC", "#30DAE0EC", "#B805030E", "#D604020C", "#1CC8D0E0",
            "#34D399", "#FBBF24", "#F87171", false),
        new("DAY", "day", true,
            "#F4F6FB", "#E9EEF7", "#E9EEF7", "#FFFFFF", "#F4F7FD", "#E3E9F5", "#CBD5E1", "#FFFFFF",
            "#0F172A", "#1E293B", "#334155",
            "#FFFFFFFF", "#FFF8FAFC", "#47334155", "#5C1E293B", "#240F172A",
            "#047857", "#B45309", "#DC2626", false),
        new("FANTASY", "fantasy", false,
            "#0E1324", "#1A1530", "#1A1530", "#1C1836", "#2D244E", "#35295C", "#493A73", "#120F24",
            "#FEF9C3", "#F6EBB0", "#CBB8DE",
            "#57EBC65C", "#3DEBC65C", "#B805030E", "#D604020C", "#24D4AF37",
            "#4ADE80", "#FBBF24", "#F87171", false),
        new("CYBERPUNK", "cyberpunk", false,
            "#0B0A10", "#151026", "#151026", "#180F2C", "#24143E", "#2A1847", "#3D2266", "#0D0919",
            "#F8FAFC", "#E0F2FE", "#7DD3FC",
            "#5C00F0FF", "#3D00F0FF", "#B805030E", "#D604020C", "#24FCEE09",
            "#22D3EE", "#FACC15", "#F43F5E", false),
        new("WARHAMMER 40K", "warhammer", false,
            "#0C0A08", "#191410", "#191410", "#211A16", "#302720", "#382C24", "#544332", "#110D0A",
            "#FEF3C7", "#F5E2AC", "#BDA98C",
            "#57DAA53A", "#38DAA53A", "#B805030E", "#D604020C", "#24CA8A04",
            "#4ADE80", "#EAB308", "#EF4444", false),
        new("ELEMENTAL", "elemental", false,
            "#091318", "#102028", "#102028", "#11242D", "#19313C", "#1B3846", "#264F60", "#0A171E",
            "#EFFAFD", "#D4F3FA", "#8FC1CF",
            "#5738BDF8", "#3D2DD4BF", "#B805030E", "#D604020C", "#240EA5E9",
            "#34D399", "#F59E0B", "#FB7185", false),
        new("STORM", "storm", false,
            "#070B1A", "#101936", "#101936", "#111E40", "#1A2A52", "#1D3162", "#2C488C", "#091024",
            "#F1F5FF", "#DCE8FF", "#9EB4E4",
            "#575EEAFF", "#47A78BFA", "#B805030E", "#D604020C", "#2622D3EE",
            "#34D399", "#FBBF24", "#FB7185", true)
    ];

    // Exact 13 canonical accents + WCAG AA (>=4.5:1) harmonized jewel button gradients (#FFFFFF text)
    public static readonly IReadOnlyList<StormAccentOption> Accents =
    [
        new("Violet",   "#8B5CF6", "#7C3AED", "#6D28D9", "Violet"),
        new("Cyan",     "#06B6D4", "#0E7490", "#155E75", "Cyan"),
        new("Blue",     "#3B82F6", "#2563EB", "#1D4ED8", "Electric Blue"),
        new("Indigo",   "#6366F1", "#4F46E5", "#4338CA", "Royal Indigo"),
        new("Teal",     "#14B8A6", "#0F766E", "#115E59", "Teal Mint"),
        new("Emerald",  "#10B981", "#047857", "#065F46", "Emerald Green"),
        new("Lime",     "#84CC16", "#4D7C0F", "#3F6212", "Neon Lime"),
        new("Amber",    "#F59E0B", "#B45309", "#92400E", "Amber Gold"),
        new("Orange",   "#F97316", "#C2410C", "#9A3412", "Solar Orange"),
        new("Crimson",  "#EF4444", "#DC2626", "#B91C1C", "Crimson Red"),
        new("Rose",     "#F43F5E", "#E11D48", "#BE123C", "Rose Pink"),
        new("Pink",     "#EC4899", "#DB2777", "#BE185D", "Magenta Fuchsia"),
        new("Platinum", "#E2E8F0", "#475569", "#334155", "Platinum Silver")
    ];

    // Exact 11 canonical fonts (Century Gothic default, Orbitron & Fira Code per manifest v2.0.0)
    public static readonly IReadOnlyList<StormFontOption> Fonts =
    [
        new("Century Gothic",    "Century Gothic, Segoe UI"),
        new("Inter Variable",    "pack://application:,,,/Fonts/#Inter, Inter, Century Gothic, Segoe UI"),
        new("Plus Jakarta Sans", "Plus Jakarta Sans, pack://application:,,,/Fonts/#Inter, Segoe UI"),
        new("Geist Sans",        "pack://application:,,,/Fonts/#Geist, Geist, Segoe UI"),
        new("Manrope",           "pack://application:,,,/Fonts/#Manrope, Manrope, Segoe UI"),
        new("Outfit",            "Outfit, pack://application:,,,/Fonts/#Manrope, Segoe UI"),
        new("Montserrat",        "pack://application:,,,/Fonts/#Montserrat, Montserrat, Segoe UI"),
        new("Rubik",             "pack://application:,,,/Fonts/#Rubik, Rubik, Segoe UI"),
        new("Orbitron",          "Orbitron, Rajdhani, Bahnschrift, Segoe UI"),
        new("JetBrains Mono",    "pack://application:,,,/Fonts/#JetBrains Mono, JetBrains Mono, Consolas"),
        new("Fira Code",         "Fira Code, Cascadia Code, pack://application:,,,/Fonts/#JetBrains Mono, Consolas")
    ];

    // Exact 11 Law-61 semantic multi-color icon tokens (Dark vs DAY WCAG AA >= 4.5:1)
    public static readonly IReadOnlyDictionary<string, string> IconPaletteDark = new Dictionary<string, string>
    {
        ["IcoViolet"]  = "#C084FC",
        ["IcoIndigo"]  = "#818CF8",
        ["IcoSky"]     = "#38BDF8",
        ["IcoCyan"]    = "#22D3EE",
        ["IcoTeal"]    = "#2DD4BF",
        ["IcoEmerald"] = "#34D399",
        ["IcoLime"]    = "#A3E635",
        ["IcoAmber"]   = "#FBBF24",
        ["IcoOrange"]  = "#FB923C",
        ["IcoRose"]    = "#FB7185",
        ["IcoPink"]    = "#F472B6"
    };

    public static readonly IReadOnlyDictionary<string, string> IconPaletteDay = new Dictionary<string, string>
    {
        ["IcoViolet"]  = "#6D28D9",
        ["IcoIndigo"]  = "#4338CA",
        ["IcoSky"]     = "#0369A1",
        ["IcoCyan"]    = "#0E7490",
        ["IcoTeal"]    = "#0F766E",
        ["IcoEmerald"] = "#047857",
        ["IcoLime"]    = "#3F6212",
        ["IcoAmber"]   = "#B45309",
        ["IcoOrange"]  = "#C2410C",
        ["IcoRose"]    = "#BE123C",
        ["IcoPink"]    = "#BE185D"
    };

    public static StormThemePalette CurrentTheme { get; private set; } = Themes[0];
    public static StormAccentOption CurrentAccent { get; private set; } = Accents[0];
    public static StormFontOption CurrentFont { get; private set; } = Fonts[0];
    public static bool ReducedMotion { get; private set; }
    public static bool IsReducedMotionEffective => ReducedMotion || !SystemParameters.ClientAreaAnimation;

    public static event Action? ThemeChanged;

    public static StormAccentOption ResolveAccent(string? nameOrHex)
    {
        if (string.IsNullOrWhiteSpace(nameOrHex)) return Accents[0];
        var v = nameOrHex.Trim();
        return Accents.FirstOrDefault(a =>
                   string.Equals(a.Name, v, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(a.LegacyAlias, v, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(a.PrimaryHex, v, StringComparison.OrdinalIgnoreCase))
               ?? Accents[0];
    }

    public static void Apply(string themeName, string accentName, string fontName, bool reducedMotion = false)
    {
        var theme = Themes.FirstOrDefault(t =>
                        string.Equals(t.Name, themeName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t.CssKey, themeName, StringComparison.OrdinalIgnoreCase))
                    ?? Themes[0];
        var accent = ResolveAccent(accentName);
        var font = Fonts.FirstOrDefault(f => string.Equals(f.DisplayName, fontName, StringComparison.OrdinalIgnoreCase)) ?? Fonts[0];

        CurrentTheme = theme;
        CurrentAccent = accent;
        CurrentFont = font;
        ReducedMotion = reducedMotion;

        var app = System.Windows.Application.Current;
        if (app is null) return;

        var res = app.Resources;
        SetBrush(res, "ThemeBgPrimary", theme.BgPrimary);
        SetBrush(res, "ThemeBgSecondary", theme.BgSecondary);
        SetBrush(res, "ThemeHeaderBg", theme.HeaderBg);
        SetBrush(res, "ThemeCardBg", theme.CardBg);
        SetBrush(res, "ThemeSurface2", theme.Surface2);
        SetBrush(res, "ThemeHoverBg", theme.HoverBg);
        SetBrush(res, "ThemeCardBorder", theme.CardBorder);
        SetBrush(res, "ThemeInputBg", theme.InputBg);
        SetBrush(res, "ThemeTextPrimary", theme.TextPrimary);
        SetBrush(res, "ThemeLabelText", theme.LabelText);
        SetBrush(res, "ThemeTextSecondary", theme.TextSecondary);
        SetBrush(res, "ThemeSuccess", theme.Success);
        SetBrush(res, "ThemeWarning", theme.Warning);
        SetBrush(res, "ThemeError", theme.Error);

        // Thin 1px faceted bevel tokens (--f-top, --f-left, --f-right, --f-bot, --f-outer)
        SetBrush(res, "ThemeFacetTop", theme.FacetTop);
        SetBrush(res, "ThemeFacetLeft", theme.FacetLeft);
        SetBrush(res, "ThemeFacetRight", theme.FacetRight);
        SetBrush(res, "ThemeFacetBottom", theme.FacetBottom);
        SetBrush(res, "ThemeFacetOuter", theme.FacetOuter);

        // Dual-light velvet card gradient (no glare overlays)
        var cardBgCol = ParseColor(theme.CardBg);
        var bg2Col = ParseColor(theme.BgSecondary);
        var surf2Col = ParseColor(theme.Surface2);
        res["ThemeFacetSurfaceBrush"] = theme.IsLight
            ? new LinearGradientBrush(ParseColor("#FFFFFF"), ParseColor("#F5F8FD"), 70.0)
            : new LinearGradientBrush(cardBgCol, bg2Col, 70.0);
        res["ThemeVelvetBtnBrush"] = new LinearGradientBrush(surf2Col, bg2Col, 65.0);

        // Accent & Harmonized WCAG AA >= 4.5:1 Primary Button Gradient (#FFFFFF text)
        var accentCol = ParseColor(accent.PrimaryHex);
        var btnTopCol = ParseColor(accent.BtnTopHex);
        var btnBotCol = ParseColor(accent.BtnBotHex);
        res["ThemeAccentColor"] = accentCol;
        res["ThemeAccent"] = new SolidColorBrush(theme.IsLight && accent.Name == "Platinum" ? btnTopCol : accentCol);
        res["ThemeAccentSecondary"] = new SolidColorBrush(btnBotCol);
        res["ThemeAccentSoft"] = new SolidColorBrush(System.Windows.Media.Color.FromArgb(theme.IsLight ? (byte)32 : (byte)46, accentCol.R, accentCol.G, accentCol.B));
        res["ThemeAccentHover"] = new SolidColorBrush(System.Windows.Media.Color.FromArgb(theme.IsLight ? (byte)56 : (byte)80, accentCol.R, accentCol.G, accentCol.B));
        res["ThemeAccentGradient"] = new LinearGradientBrush(btnTopCol, btnBotCol, 55.0);

        // Law 61 semantic multi-color icon palette (Dark vs DAY high-contrast) + 22% fill tints
        var icoPal = theme.IsLight ? IconPaletteDay : IconPaletteDark;
        byte tintAlpha = theme.IsLight ? (byte)44 : (byte)56;
        foreach (var kv in icoPal)
        {
            var ic = ParseColor(kv.Value);
            res[kv.Key] = new SolidColorBrush(ic);
            res[kv.Key + "Tint"] = new SolidColorBrush(System.Windows.Media.Color.FromArgb(tintAlpha, ic.R, ic.G, ic.B));
        }

        var fontFamily = new System.Windows.Media.FontFamily(font.WpfFamily);
        res["ThemeFontFamily"] = fontFamily;
        res["ThemeScrollThumb"] = new SolidColorBrush(theme.IsLight
            ? System.Windows.Media.Color.FromArgb(115, 71, 85, 105)
            : System.Windows.Media.Color.FromArgb(95, 255, 255, 255));

        foreach (System.Windows.Window win in app.Windows)
        {
            win.FontFamily = fontFamily;
            System.Windows.Documents.TextElement.SetFontFamily(win, fontFamily);
        }

        ThemeChanged?.Invoke();
    }

    public static double ComputeContrastRatio(string hex1, string hex2)
    {
        static double Lum(string hx)
        {
            var c = ParseColor(hx);
            static double Lin(byte ch)
            {
                double s = ch / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        }
        double l1 = Lum(hex1);
        double l2 = Lum(hex2);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var c = ParseColor(hex);
        res[key + "Color"] = c;
        res[key] = new SolidColorBrush(c);
    }

    public static System.Windows.Media.Color ParseColor(string hex)
    {
        return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
    }
}
