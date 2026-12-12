namespace EQLTracker.Core.UI;

/// <summary>
/// Framework-free color tokens for Dark and Light themes.
/// Window, card, row, and input alphas scale proportionally with BackgroundOpacity.
/// </summary>
public static class ThemePalettes
{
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

    public static IReadOnlyDictionary<string, string> GetPalette(string themeName, double backgroundOpacity = 0.88)
    {
        double opacity = Math.Clamp(double.IsFinite(backgroundOpacity) ? backgroundOpacity : 0.88, 0.35, 0.98);
        byte bgAlpha = (byte)Math.Clamp((int)Math.Round(opacity * 255), 89, 250);
        string bgAlphaHex = bgAlpha.ToString("X2");

        bool isLight = string.Equals(themeName, "Light", StringComparison.OrdinalIgnoreCase);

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
                ["RowTrackedBrush"] = "#242563EB",
                ["BorderBrush"] = "#261E293B",
                ["DividerBrush"] = "#181E293B",
                ["TextPrimaryBrush"] = "#FF0F172A",
                ["TextSecondaryBrush"] = "#FF475569",
                ["TextMutedBrush"] = "#FF64748B",
                ["AccentBrush"] = "#FF2563EB",
                ["AccentSoftBrush"] = "#1E2563EB",
                ["GoodBrush"] = "#FF16A34A",
                ["GoodSoftBrush"] = "#1E16A34A",
                ["InfoBrush"] = "#FF0284C7",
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
            ["RowTrackedBrush"] = "#2BF0B849",
            ["BorderBrush"] = "#2CFFFFFF",
            ["DividerBrush"] = "#18FFFFFF",
            ["TextPrimaryBrush"] = "#FFF3F6FA",
            ["TextSecondaryBrush"] = "#FF9AA6B8",
            ["TextMutedBrush"] = "#FF6E7B8F",
            ["AccentBrush"] = "#FFF0B849",
            ["AccentSoftBrush"] = "#28F0B849",
            ["GoodBrush"] = "#FF34D399",
            ["GoodSoftBrush"] = "#2234D399",
            ["InfoBrush"] = "#FF60A5FA",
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
