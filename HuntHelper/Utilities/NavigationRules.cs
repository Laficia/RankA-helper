using System;
using System.Collections.Generic;
using System.Numerics;

namespace HuntHelper.Utilities;

public static class NavigationRules
{
    public static string GetLocationMismatch(uint worldId, uint territoryId, uint mapId, uint instance,
        uint currentWorldId, uint currentTerritoryId, uint currentMapId, uint currentInstance)
    {
        if (worldId == 0) return "记录尚未标注区服，请先重新扫描或导入带区服的记录";
        if (worldId != currentWorldId) return "只能移动到当前区服的 怪物";
        if (territoryId != currentTerritoryId || mapId != currentMapId) return "只有在同一张地图时才能移动";
        if (instance != currentInstance) return "请先切换到该 怪物所在分线";
        return string.Empty;
    }

    // Inverts HuntHelper's stored map-coordinate formula. The second map coordinate is world Z.
    public static Vector3 FromHuntMapCoordinates(Vector2 position, float sizeFactor)
    {
        if (sizeFactor <= 0 || !float.IsFinite(sizeFactor) || !float.IsFinite(position.X) || !float.IsFinite(position.Y))
            throw new ArgumentOutOfRangeException(nameof(position), "地图坐标无效");
        return new Vector3((position.X - 2048f / sizeFactor - 1f) * 50f, 1024f,
            (position.Y - 2048f / sizeFactor - 1f) * 50f);
    }

    // Map conversion can put a probe just outside a walkable polygon (e.g. 680.99994
    // in Lakeland). Keep the original hit whenever possible and never guess a height.
    public static IEnumerable<Vector3> PresetFloorProbes(Vector3 origin)
    {
        if (!IsFinite(origin)) yield break;
        yield return origin;
        var center = new Vector3(MathF.Round(origin.X, 2), origin.Y, MathF.Round(origin.Z, 2));
        if (center != origin) yield return center;

        foreach (var radius in new[] { .1f, .5f })
        {
            var diagonal = radius / MathF.Sqrt(2);
            yield return center + new Vector3(radius, 0, 0);
            yield return center - new Vector3(radius, 0, 0);
            yield return center + new Vector3(0, 0, radius);
            yield return center - new Vector3(0, 0, radius);
            yield return center + new Vector3(diagonal, 0, diagonal);
            yield return center - new Vector3(diagonal, 0, diagonal);
            yield return center + new Vector3(diagonal, 0, -diagonal);
            yield return center - new Vector3(diagonal, 0, -diagonal);
        }
    }

    public static bool IsFinite(Vector3 position) =>
        float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z);
}
