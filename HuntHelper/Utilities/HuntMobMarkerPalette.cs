using System;
using System.Numerics;

namespace HuntHelper.Utilities;

public enum HuntMobVisualKind
{
    B,
    A,
    S,
    SS,
    SSMinion,
}

public static class HuntMobMarkerPalette
{
    // ShB / EW / DT SS & SS minion BNpcName IDs.
    public const uint SSForgivenRebellionId = 8915;
    public const uint SSForgivenGossipId = 8916;
    public const uint SSKerId = 10615;
    public const uint SSKerShroudId = 10616;
    public const uint SSArchAethereaterId = 13406;
    public const uint SSCrystalIncarnationId = 13407;

    // B: blue, A: green, S: yellow, SS: purple, SS minion: light purple.
    public static readonly Vector4 DefaultBMobColour = new(0.22f, 0.58f, 1.00f, 1.00f);
    public static readonly Vector4 DefaultAMobColour = new(0.24f, 0.88f, 0.46f, 1.00f);
    public static readonly Vector4 DefaultSMobColour = new(1.00f, 0.84f, 0.14f, 1.00f);
    public static readonly Vector4 DefaultSSMobColour = new(0.64f, 0.24f, 0.96f, 1.00f);
    public static readonly Vector4 DefaultSSMinionMobColour = new(0.84f, 0.66f, 1.00f, 1.00f);

    public static bool IsSSMain(uint nameId) => nameId is
        SSForgivenRebellionId or
        SSKerId or
        SSArchAethereaterId;

    public static bool IsSSMinion(uint nameId) => nameId is
        SSForgivenGossipId or
        SSKerShroudId or
        SSCrystalIncarnationId;

    public static bool IsSSOrMinion(uint nameId) => IsSSMain(nameId) || IsSSMinion(nameId);

    public static HuntMobVisualKind Classify(uint nameId, HuntRank rank)
    {
        if (IsSSMinion(nameId)) return HuntMobVisualKind.SSMinion;
        if (IsSSMain(nameId) || rank == HuntRank.SS) return HuntMobVisualKind.SS;
        return rank switch
        {
            HuntRank.S => HuntMobVisualKind.S,
            HuntRank.A => HuntMobVisualKind.A,
            _ => HuntMobVisualKind.B,
        };
    }

    public static Vector4 ResolveColour(
        HuntMobVisualKind kind,
        bool useRankColours,
        Vector4 legacyColour,
        Vector4 bColour,
        Vector4 aColour,
        Vector4 sColour,
        Vector4 ssColour,
        Vector4 ssMinionColour)
    {
        if (!useRankColours) return legacyColour;
        return kind switch
        {
            HuntMobVisualKind.B => bColour,
            HuntMobVisualKind.A => aColour,
            HuntMobVisualKind.S => sColour,
            HuntMobVisualKind.SS => ssColour,
            HuntMobVisualKind.SSMinion => ssMinionColour,
            _ => legacyColour,
        };
    }

    public static string ShortLabel(HuntMobVisualKind kind, bool chinese) => kind switch
    {
        HuntMobVisualKind.SSMinion => chinese ? "SS前置" : "SS-M",
        HuntMobVisualKind.SS => "SS",
        HuntMobVisualKind.S => "S",
        HuntMobVisualKind.A => "A",
        _ => "B",
    };

    /// <summary>
    /// Computes a safe window-local top-left position for an overlay box inside the map window,
    /// keeping it below the title bar and within visible bounds.
    /// </summary>
    public static Vector2 ClampOverlayPosition(
        Vector2 windowSize,
        float contentTop,
        float percentX,
        float percentY,
        Vector2 boxSize,
        float margin)
    {
        var usableTop = MathF.Max(margin, contentTop + margin);
        var maxX = MathF.Max(margin, windowSize.X - boxSize.X - margin);
        var maxY = MathF.Max(usableTop, windowSize.Y - boxSize.Y - margin);
        var rawX = windowSize.X * (percentX / 100f);
        var rawY = windowSize.Y * (percentY / 100f) - boxSize.Y * 0.5f;
        return new Vector2(
            Math.Clamp(rawX, margin, maxX),
            Math.Clamp(rawY, usableTop, maxY));
    }

    /// <summary>
    /// Formats HP percentage with a single percent sign (never legacy ImGui printf double-percent).
    /// </summary>
    public static string FormatHpPercent(double hpPercent, bool twoDecimals = false) =>
        twoDecimals ? $"{hpPercent:0.00}%" : $"{hpPercent:0}%";
}
