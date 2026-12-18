using System.Numerics;
using HuntHelper;
using HuntHelper.Utilities;
using Newtonsoft.Json;

internal static class MapPaletteChecks
{
    internal static (string Name, Action Run)[] Tests =>
    [
        ("five-tier mob visual classification distinguishes B, A, S, SS and SS minions across expansions", ClassifyFiveTiers),
        ("default map configuration enables five-tier colors (B blue, A green, S yellow, SS purple, SS minion light purple)", DefaultRankColorsAndPersistence),
        ("map overlay clamping keeps top priority card below title bar and formats single-percent HP", OverlayClampAndHpFormat),
    ];

    private static void ClassifyFiveTiers()
    {
        Expect(HuntMobMarkerPalette.Classify(2919, HuntRank.B) == HuntMobVisualKind.B, "B rank mismatch");
        Expect(HuntMobMarkerPalette.Classify(8891, HuntRank.A) == HuntMobVisualKind.A, "A rank mismatch");
        Expect(HuntMobMarkerPalette.Classify(8910, HuntRank.S) == HuntMobVisualKind.S, "S rank mismatch");

        foreach (var ssId in new uint[] { 8915, 10615, 13406 })
        {
            Expect(HuntMobMarkerPalette.Classify(ssId, HuntRank.S) == HuntMobVisualKind.SS, $"SS {ssId} should classify as SS even from S rank");
            Expect(HuntMobMarkerPalette.Classify(ssId, HuntRank.SS) == HuntMobVisualKind.SS, $"SS {ssId} should classify as SS");
            Expect(HuntMobMarkerPalette.IsSSOrMinion(ssId), $"SS {ssId} should be excluded from normal spawn recording");
        }

        foreach (var minionId in new uint[] { 8916, 10616, 13407 })
        {
            Expect(HuntMobMarkerPalette.Classify(minionId, HuntRank.S) == HuntMobVisualKind.SSMinion, $"SS minion {minionId} should classify as SSMinion");
            Expect(HuntMobMarkerPalette.Classify(minionId, HuntRank.SS) == HuntMobVisualKind.SSMinion, $"SS minion {minionId} should classify as SSMinion");
            Expect(HuntMobMarkerPalette.IsSSOrMinion(minionId), $"SS minion {minionId} should be excluded from normal spawn recording");
        }
    }

    private static void DefaultRankColorsAndPersistence()
    {
        var fresh = new Configuration();
        Expect(fresh.UseRankMobColours, "UseRankMobColours must default to true");
        Expect(fresh.BMobColour.Z > fresh.BMobColour.X && fresh.BMobColour.Z > fresh.BMobColour.Y, "B rank default must be blue");
        Expect(fresh.AMobColour.Y > fresh.AMobColour.X && fresh.AMobColour.Y > fresh.AMobColour.Z, "A rank default must be green");
        Expect(fresh.SMobColour.X > 0.9f && fresh.SMobColour.Y > 0.75f && fresh.SMobColour.Z < 0.3f, "S rank default must be yellow");
        Expect(fresh.SSMobColour.Z > fresh.SSMobColour.Y && fresh.SSMobColour.X > 0.5f, "SS rank default must be purple");
        Expect(fresh.SSMinionMobColour.Z >= fresh.SSMobColour.Z && fresh.SSMinionMobColour.Y > fresh.SSMobColour.Y + 0.3f,
            "SS minion default must be lighter purple than SS");

        // Legacy config JSON lacking the new fields must default to five-tier rank colors.
        var migrated = JsonConvert.DeserializeObject<Configuration>("{\"CurrentWindowSize\":512,\"MobColour\":{\"X\":0.4,\"Y\":1.0,\"Z\":0.567,\"W\":1.0}}")!;
        Expect(migrated.UseRankMobColours, "Legacy config without UseRankMobColours must default to true");
        Expect(migrated.SMobColour == HuntMobMarkerPalette.DefaultSMobColour, "Legacy config should inherit default S yellow");

        // Explicitly disabling rank colors must survive save/reload.
        migrated.UseRankMobColours = false;
        var json = JsonConvert.SerializeObject(migrated);
        var reloaded = JsonConvert.DeserializeObject<Configuration>(json)!;
        Expect(!reloaded.UseRankMobColours, "Explicitly disabled UseRankMobColours must persist across reload");

        var legacyResolved = HuntMobMarkerPalette.ResolveColour(
            HuntMobVisualKind.S, false, reloaded.MobColour,
            reloaded.BMobColour, reloaded.AMobColour, reloaded.SMobColour, reloaded.SSMobColour, reloaded.SSMinionMobColour);
        Expect(legacyResolved == reloaded.MobColour, "Disabled rank coloring must fall back to legacy MobColour");
    }

    private static void OverlayClampAndHpFormat()
    {
        var clamped = HuntMobMarkerPalette.ClampOverlayPosition(
            new Vector2(512, 512), contentTop: 24f, percentX: 35f, percentY: 2.5f, boxSize: new Vector2(180, 42), margin: 8f);
        Expect(clamped.Y >= 32f, $"Priority card at Y=2.5% must clamp below title bar, got {clamped.Y}");
        Expect(clamped.X >= 8f && clamped.X + 180f <= 504f, $"Priority card must stay horizontally inside map, got {clamped.X}");

        var hpWhole = HuntMobMarkerPalette.FormatHpPercent(100, twoDecimals: false);
        var hpPrecise = HuntMobMarkerPalette.FormatHpPercent(99.5, twoDecimals: true);
        Expect(hpWhole == "100%" && !hpWhole.Contains("%%"), $"Unexpected HP text: {hpWhole}");
        Expect(hpPrecise == "99.50%" && !hpPrecise.Contains("%%"), $"Unexpected precise HP text: {hpPrecise}");
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
