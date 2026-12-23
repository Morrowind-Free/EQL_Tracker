namespace EQLTracker.Core.UI;

/// <summary>
/// Framework-free color tokens for Dark and Light themes with customizable accent presets.
/// Window, card, row, and input alphas scale proportionally with BackgroundOpacity.
/// </summary>
public static class ThemePalettes
{
    public sealed record AccentPreset(string Id, string DarkHex, string LightHex);

    public static readonly IReadOnlyList<AccentPreset> AccentPresets =
    [
        new("Default", "F0B849", "2563EB"),
        new("Gold",    "F0B849", "D97706"),
        new("Sky",     "38BDF8", "0284C7"),
        new("Emerald", "34D399", "059669"),
        new("Violet",  "A78BFA", "7C3AED"),
        new("Crimson", "F87171", "DC2626"),
        new("Amber",   "FB923C", "EA580C"),
        new("Teal",    "2DD4BF", "0D9488"),
    ];

    public static string NormalizeAccentName(string? accentColor)
    {
        if (string.IsNullOrWhiteSpace(accentColor))
            return "Default";

        string trimmed = accentColor.Trim();
        foreach (var preset in AccentPresets)
        {
            if (string.Equals(preset.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                return preset.Id;
        }

        if (TryParseHexRgb(trimmed, out string rgb))
            return $"#{rgb}";

        return "Default";
    }

    public static string ResolveAccentRgb(string? accentColor, bool isLight)
    {
        string normalized = NormalizeAccentName(accentColor);
        foreach (var preset in AccentPresets)
        {
            if (string.Equals(preset.Id, normalized, StringComparison.OrdinalIgnoreCase))
                return isLight ? preset.LightHex : preset.DarkHex;
        }

        if (TryParseHexRgb(normalized, out string rgb))
            return rgb;

        return isLight ? "2563EB" : "F0B849";
    }

    private static bool TryParseHexRgb(string raw, out string rgb)
    {
        rgb = string.Empty;
        string s = raw.StartsWith('#') ? raw[1..] : raw;
        if (s.Length != 6) return false;
        foreach (char c in s)
        {
            if (!Uri.IsHexDigit(c)) return false;
        }
        rgb = s.ToUpperInvariant();
        return true;
    }

    public static readonly string[] RequiredKeys =
    [
        "WindowBgBrush",
        "CardBgBrush",
        "CardElevatedBrush",
        "RowBgBrush",
        "RowHoverBrush",
        "RowTrackedBrush",
        "BorderBrush",
        "DividerBrush",
        "TextPrimaryBrush",
        "TextSecondaryBrush",
        "TextMutedBrush",
        "AccentBrush",
        "AccentSoftBrush",
        "GoodBrush",
        "GoodSoftBrush",
        "InfoBrush",
        "InfoSoftBrush",
        "WarnBrush",
        "WarnSoftBrush",
        "DangerBrush",
        "DangerSoftBrush",
        "InputBgBrush",
        "ScrollThumbBrush",
        "ScrollThumbHoverBrush",
        "MobDotBrush",
        "PlayerDotBrush",
        "PetDotBrush",
    ];

    public static IReadOnlyDictionary<string, string> GetPalette(
        string themeName,
        double backgroundOpacity = 0.88,
        string? accentColor = null)
    {
        double opacity = Math.Clamp(double.IsFinite(backgroundOpacity) ? backgroundOpacity : 0.88, 0.35, 0.98);
        byte bgAlpha = (byte)Math.Clamp((int)Math.Round(opacity * 255), 89, 250);
        string bgAlphaHex = bgAlpha.ToString("X2");

        bool isLight = string.Equals(themeName, "Light", StringComparison.OrdinalIgnoreCase);
        string accentRgb = ResolveAccentRgb(accentColor, isLight);

        if (isLight)
        {
            string cardAlpha = ((byte)Math.Clamp((int)Math.Round(bgAlpha * 0.42), 22, 168)).ToString("X2");
            string rowAlpha = ((byte)Math.Clamp((int)Math.Round(bgAlpha * 0.24), 14, 108)).ToString("X2");
            string inputAlpha = ((byte)Math.Clamp((int)Math.Round(bgAlpha * 0.65), 42, 224)).ToString("X2");

            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["WindowBgBrush"] = $"#{bgAlphaHex}F5F7FA",
                ["CardBgBrush"] = $"#{cardAlpha}FFFFFF",
                ["CardElevatedBrush"] = "#F2FFFFFF",
                ["RowBgBrush"] = $"#{rowAlpha}FFFFFF",
                ["RowHoverBrush"] = "#160F172A",
                ["RowTrackedBrush"] = $"#24{accentRgb}",
                ["BorderBrush"] = "#261E293B",
                ["DividerBrush"] = "#181E293B",
                ["TextPrimaryBrush"] = "#FF0F172A",
                ["TextSecondaryBrush"] = "#FF475569",
                ["TextMutedBrush"] = "#FF64748B",
                ["AccentBrush"] = $"#FF{accentRgb}",
                ["AccentSoftBrush"] = $"#1E{accentRgb}",
                ["GoodBrush"] = "#FF16A34A",
                ["GoodSoftBrush"] = "#1E16A34A",
                ["InfoBrush"] = "#FF0284C7",
                ["InfoSoftBrush"] = "#1E0284C7",
                ["WarnBrush"] = "#FFD97706",
                ["WarnSoftBrush"] = "#22D97706",
                ["DangerBrush"] = "#FFDC2626",
                ["DangerSoftBrush"] = "#1EDC2626",
                ["InputBgBrush"] = $"#{inputAlpha}FFFFFF",
                ["ScrollThumbBrush"] = "#380F172A",
                ["ScrollThumbHoverBrush"] = "#600F172A",
                ["MobDotBrush"] = "#FFDC2626",
                ["PlayerDotBrush"] = "#FF2563EB",
                ["PetDotBrush"] = "#FF16A34A",
            };
        }

        string darkCardAlpha = ((byte)Math.Clamp((int)Math.Round(bgAlpha * 0.14), 12, 34)).ToString("X2");
        string darkRowAlpha = ((byte)Math.Clamp((int)Math.Round(bgAlpha * 0.08), 8, 20)).ToString("X2");
        string darkInputAlpha = ((byte)Math.Clamp((int)Math.Round(bgAlpha * 0.78), 52, 208)).ToString("X2");

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WindowBgBrush"] = $"#{bgAlphaHex}131720",
            ["CardBgBrush"] = $"#{darkCardAlpha}FFFFFF",
            ["CardElevatedBrush"] = "#E61B212E",
            ["RowBgBrush"] = $"#{darkRowAlpha}FFFFFF",
            ["RowHoverBrush"] = "#24FFFFFF",
            ["RowTrackedBrush"] = $"#2B{accentRgb}",
            ["BorderBrush"] = "#2CFFFFFF",
            ["DividerBrush"] = "#18FFFFFF",
            ["TextPrimaryBrush"] = "#FFF3F6FA",
            ["TextSecondaryBrush"] = "#FF9AA6B8",
            ["TextMutedBrush"] = "#FF6E7B8F",
            ["AccentBrush"] = $"#FF{accentRgb}",
            ["AccentSoftBrush"] = $"#28{accentRgb}",
            ["GoodBrush"] = "#FF34D399",
            ["GoodSoftBrush"] = "#2234D399",
            ["InfoBrush"] = "#FF60A5FA",
            ["InfoSoftBrush"] = "#2460A5FA",
            ["WarnBrush"] = "#FFFBBF24",
            ["WarnSoftBrush"] = "#24FBBF24",
            ["DangerBrush"] = "#FFF87171",
            ["DangerSoftBrush"] = "#24F87171",
            ["InputBgBrush"] = $"#{darkInputAlpha}0D1017",
            ["ScrollThumbBrush"] = "#40FFFFFF",
            ["ScrollThumbHoverBrush"] = "#70FFFFFF",
            ["MobDotBrush"] = "#FFF87171",
            ["PlayerDotBrush"] = "#FF60A5FA",
            ["PetDotBrush"] = "#FF34D399",
        };
    }
}
