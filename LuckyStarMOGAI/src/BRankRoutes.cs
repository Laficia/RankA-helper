using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace LuckyStar;

internal sealed record BRankRouteData(uint[] NameIds, float[][] Points)
{
    public Vector2[] WorldPoints(ushort mapScale)
    {
        // HuntHelper's map coordinates use X/Z, with the origin at 1 + 2048 / scale.
        var origin = 1 + 2048f / mapScale;
        return Points.Select(p => (new Vector2(p[0], p[1]) - new Vector2(origin)) * 50).ToArray();
    }
}

internal static class BRankRoutes
{
    private static readonly Lazy<IReadOnlyDictionary<uint, BRankRouteData>> Data = new(() =>
    {
        using var resource = typeof(BRankRoutes).Assembly.GetManifestResourceStream("LuckyStar.BRankRoutes.json")
            ?? throw new InvalidDataException("缺少 B 怪巡航点位");
        return Read(resource);
    });

    public static IReadOnlyDictionary<uint, BRankRouteData> All => Data.Value;

    public static BRankRouteData? ForTerritory(uint territory) => Data.Value.GetValueOrDefault(territory);

    internal static IReadOnlyDictionary<uint, BRankRouteData> Read(Stream stream)
    {
        var data = JsonSerializer.Deserialize<Dictionary<uint, BRankRouteData>>(stream);
        if (data == null || data.Count == 0 || data.Any(entry => entry.Key == 0 ||
            entry.Value is not { NameIds.Length: >= 1 and <= 2, Points.Length: > 0 } route ||
            route.NameIds.Contains(0u) || route.NameIds.Distinct().Count() != route.NameIds.Length ||
            route.Points.Any(p => p is not { Length: 2 } || p.Any(c => !float.IsFinite(c) || c <= 0 || c > 50))))
            throw new InvalidDataException("B 怪巡航点位或名单格式错误");
        return data;
    }
}
