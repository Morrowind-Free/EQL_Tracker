using System.Globalization;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Memory;
using EQLTracker.Core.Tracking;
using EQLTracker.Core.UI;
using Xunit;

namespace EQLTracker.Tests;

public sealed class ThemePaletteTests
{
    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Palette_ContainsAllRequiredKeysAndPassesContrastFloor(string theme)
    {
        var palette = ThemePalettes.GetPalette(theme, 0.88);
        foreach (string key in ThemePalettes.RequiredKeys)
        {
            Assert.True(palette.ContainsKey(key), $"Missing key {key} in {theme}");
            Assert.Matches("^#[0-9A-Fa-f]{8}$", palette[key]);
        }

        double contrast = ContrastRatio(palette["TextPrimaryBrush"], palette["WindowBgBrush"]);
        Assert.True(contrast >= 7.0, $"Theme {theme} primary contrast {contrast:F2} is too low.");
    }

    [Fact]
    public void Palette_NonFiniteOpacityFallsBackToDefault()
    {
        var def = ThemePalettes.GetPalette("Dark", 0.88);
        var nan = ThemePalettes.GetPalette("Dark", double.NaN);
        var inf = ThemePalettes.GetPalette("Dark", double.PositiveInfinity);
        Assert.Equal(def["WindowBgBrush"], nan["WindowBgBrush"]);
        Assert.Equal(def["WindowBgBrush"], inf["WindowBgBrush"]);
    }

    [Fact]
    public void LightTheme_ScalesCardAndRowAlphaWithBackgroundOpacity()
    {
        var low = ThemePalettes.GetPalette("Light", 0.35);
        var high = ThemePalettes.GetPalette("Light", 0.95);

        byte lowCard = AlphaOf(low["CardBgBrush"]);
        byte highCard = AlphaOf(high["CardBgBrush"]);
        byte lowRow = AlphaOf(low["RowBgBrush"]);
        byte highRow = AlphaOf(high["RowBgBrush"]);

        Assert.True(lowCard < highCard, $"Expected Light CardBg alpha at 0.35 ({lowCard}) < 0.95 ({highCard})");
        Assert.True(lowRow < highRow, $"Expected Light RowBg alpha at 0.35 ({lowRow}) < 0.95 ({highRow})");
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public void Localization_AllKeysAndDirectionsResolveNonEmpty(string lang)
    {
        string[] keys =
        [
            "WaitingForGameTitle", "WaitingForGameBody", "AccessDeniedTitle", "AccessDeniedBody",
            "RelaunchAdmin", "LocatingTitle", "LocatingBody", "WaitingForWorldTitle", "WaitingForWorldBody",
            "LocateFailedTitle", "LocateFailedBody", "RetryLocate", "PublicZone", "InstanceZone",
            "TrackedHeader", "ClearTracked", "WaitingSpawn", "SearchPlaceholder", "DisplayName",
            "InternalName", "KindMob", "KindPlayer", "KindPet", "OnlyTracked", "SortDist", "SortLevel",
            "SortName", "PinnedTop", "ColLevel", "ColDir", "ColDist", "ColName", "ColCoords",
            "ResetFilters", "LevelRange", "DistRange", "ExcludeLabel", "EmptyList", "Copied",
            "DegradedNotice", "Opacity", "TrayShow", "TrayTheme", "TrayRelocate", "TrayResetPos",
            "TrayExit", "TipSound", "TipPin", "TipCollapse",
            "TipClose", "TipCopyLoc", "TipCopyHitLoc", "TipUntrack", "TipAdvFilter", "TipSortDir",
            "TipPinnedTop", "TipRelocate", "TipResize", "TipClearSearch", "TipMiniMap", "MiniMapTitle",
            "MiniMapAutoCenter", "MiniMapLabels", "MiniMapAllSpawns", "MiniMapNoMap", "MiniMapHint",
            "TipMiniMapCenter", "TipMiniMapLabels", "TipMiniMapAll", "TipMiniMapPack", "TrayMiniMap",
            "TipCloseMiniMap", "PausedBadge", "CollapsedPaused",
            "TrackAddBtn", "TipTrackAddBtn", "TrackAddPlaceholder", "TrackMatchExact",
            "TrackMatchContains", "TipTrackMatchExact", "TipTrackMatchContains", "TrackAddConfirm",
            "QuickTrackFmt", "TipSearchQuickTrack", "WaitingCollapsedFmt", "FooterCountFmt",
            "RaidZone", "BtnEpic", "BtnRace", "BtnBis", "TipGuideEpic", "TipGuideRace", "TipGuideBis",
            "TipSettings", "TipDonate", "TipCloseWindow",
            "DonateTitle", "DonateDesc", "DonateChannelWeChat", "DonateChannelAlipay", "DonateChannelAfdian", "DonateScanWeChat", "DonateScanAlipay", "DonateScanAfdian", "DonateLocalQrMissing", "BtnOpenAfdian", "BtnCopySponsorUrl", "BtnCloseText",
            "SettingsTitle", "SecAppearance", "LblTheme", "ThemeDark", "ThemeLight", "LblLang",
            "LblAccent", "LblCustomHex", "BtnApply", "ChkShowDonate", "LblMapLabelMode",
            "MapModeSmart", "MapModeNearest", "MapModeCompact", "LblMapFontSize", "ChkPauseCollapsed",
            "ChkAdaptiveRefresh", "MemoryConnectedFmt", "SecCache", "ChkBackgroundCache",
            "CacheStatsFmt", "BtnSyncAll", "BtnSyncZone", "BtnSyncEpic", "BtnSyncRace", "BtnSyncBis",
            "BtnSyncWiki", "BtnCancel", "BtnClearCache", "SyncStarting", "SyncFetchingEpic",
            "SyncFetchingRaces", "SyncFetchingZone", "SyncFetchingBis", "SyncFetchingWiki",
            "SyncDone", "SyncCancelled", "SyncError", "SyncNeedZone", "SyncCacheCleared",
            "GuideTitle", "BtnSyncZoneShort", "BtnClearTab", "InstanceAll", "InstanceNormal",
            "InstanceRaid", "ChkAllZones", "GuideFilterPlaceholder", "BisGroupByMob", "BisListByItem",
            "BisEraKunark55", "BisEraClassic50", "BisOnlyGlobalTop",
            "LblClassFilter", "BtnSelectAll", "BtnSelectNone", "LblRaceFilter", "LblSlotFilter",
            "GuideNoZone", "GuideFooterCountFmt", "GuideCacheEmptyEpic", "GuideCacheEmptyBis",
            "GuideEmptyFiltered", "TagRace", "BisDropsFromPrefix", "QuestKindKill",
            "QuestKindTalk", "QuestKindGather", "QuestKindCombine", "WikiOpenBtn",
            "HoverDropsFrom", "HoverNotableDrops", "HoverNotCached", "HoverFetchNow",
            "HoverTypeIdFmt", "HoverHpFmt", "HoverCoordsFmt",
            "TipGuideHasDataFmt", "TipGuideHasDataTrackedFmt", "TipGuideNoDataFmt", "TipGuideSyncingFmt",
            "Accent_Default", "Accent_Gold", "Accent_Sky", "Accent_Emerald",
            "Accent_Violet", "Accent_Crimson", "Accent_Amber", "Accent_Teal",
            "SecConnectionPerf", "EpicStepTitleFmt", "EpicNoteOnlyBadge", "BtnEpicAtlas", "TipEpicAtlas",
            "MenuRowWiki", "MenuRowTrack", "MenuRowCopyWay", "MenuRowCopyName",
            "BtnSyncingShort", "SyncAlreadyRunning", "HoverRespawnFmt", "HoverPhLabel", "TipTrackPhFmt"
        ];

        foreach (string key in keys)
        {
            string val = Strings.Get(key, lang);
            Assert.False(string.IsNullOrWhiteSpace(val), $"Empty localization for {key} ({lang})");
            if (key is not ("Opacity" or "BtnEpic" or "BtnBis") || !Strings.IsEnglish(lang))
                Assert.NotEqual(key, val);
            if (key == "FooterCountFmt")
                Assert.False(string.IsNullOrWhiteSpace(string.Format(val, 1, 2)));
            else if (key == "EpicStepTitleFmt")
                Assert.False(string.IsNullOrWhiteSpace(string.Format(val, 1, "Kill")));
            else if (key == "TipGuideHasDataFmt" || key == "HoverTypeIdFmt")
                Assert.False(string.IsNullOrWhiteSpace(string.Format(val, "EPIC", 5)));
            else if (key == "TipGuideHasDataTrackedFmt")
                Assert.False(string.IsNullOrWhiteSpace(string.Format(val, "BiS", 5, 1)));
            else if (key == "MemoryConnectedFmt")
                Assert.False(string.IsNullOrWhiteSpace(string.Format(val, 123, "abc", "sig")));
            else if (key == "CacheStatsFmt")
                Assert.False(string.IsNullOrWhiteSpace(string.Format(val, 1, 2, 3, 4, 5, 6, "1 MB", "12:00")));
            else if (key.EndsWith("Fmt", StringComparison.Ordinal))
                Assert.False(string.IsNullOrWhiteSpace(string.Format(val, "sample")));
        }

        foreach (TrackerConnectionState state in Enum.GetValues<TrackerConnectionState>())
        {
            var (title, body) = Strings.StatusText(state, lang);
            Assert.False(string.IsNullOrWhiteSpace(title));
            Assert.False(string.IsNullOrWhiteSpace(body));
        }

        foreach (DirectionSlice slice in Enum.GetValues<DirectionSlice>())
        {
            foreach (VerticalPitch pitch in Enum.GetValues<VerticalPitch>())
            {
                string phrase = Strings.DirectionPhrase(new RelativeDirection(slice, pitch, 10, 10), lang);
                Assert.False(string.IsNullOrWhiteSpace(phrase));
            }
        }
    }

    [Fact]
    public void AccentPresets_AndCustomHex_ResolveValidPalettes()
    {
        foreach (var preset in ThemePalettes.AccentPresets)
        {
            var dark = ThemePalettes.GetPalette("Dark", 0.88, preset.Id);
            var light = ThemePalettes.GetPalette("Light", 0.88, preset.Id);
            Assert.Matches("^#[0-9A-Fa-f]{8}$", dark["AccentBrush"]);
            Assert.Matches("^#[0-9A-Fa-f]{8}$", light["AccentBrush"]);
        }

        var custom = ThemePalettes.GetPalette("Dark", 0.88, "#112233");
        Assert.Equal("#FF112233", custom["AccentBrush"]);
        Assert.Equal("#28112233", custom["AccentSoftBrush"]);
    }

    private static byte AlphaOf(string hex) =>
        byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber);

    private static double ContrastRatio(string fgHex, string bgHex)
    {
        double l1 = RelativeLuminance(fgHex);
        double l2 = RelativeLuminance(bgHex);
        double hi = Math.Max(l1, l2);
        double lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static double RelativeLuminance(string hex)
    {
        int r = int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber);
        int g = int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber);
        int b = int.Parse(hex.AsSpan(7, 2), NumberStyles.HexNumber);
        return 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
    }

    private static double Linear(int channel)
    {
        double c = channel / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
