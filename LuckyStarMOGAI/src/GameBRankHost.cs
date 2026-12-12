using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.DalamudServices;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace LuckyStar;

internal sealed partial class GameFarmHost
{
    public void CollectHuntSightings(ReadOnlySpan<BRankMark> marks, List<BRankSighting> results)
    {
        foreach (var obj in Svc.Objects)
        {
            if (obj is not IBattleChara b || b.ObjectKind != ObjectKind.BattleNpc || b.EntityId == 0xE0000000) continue;
            var nameId = b.NameId;
            foreach (var mark in marks)
            {
                if (nameId != mark.NameId || b.BaseId != mark.BaseId || b.MaxHp == 0) continue;
                var mob = new FarmMob(b.GameObjectId, nameId, b.Position, b.CurrentHp, b.MaxHp, b.HitboxRadius);
                results.Add(new(mob, mark.BaseId, b.IsTargetable));
                break;
            }
        }
    }

    public float HuntAttackRange => Svc.Objects.LocalPlayer?.ClassJob.Value.Role is 3 or 4 ? 24 : 2.8f;

    public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight)
    {
        var floor = Svc.PluginInterface.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
        var voxel = Svc.PluginInterface.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Voxel.NearestPoint");
        if (!floor.HasFunction || !voxel.HasFunction)
            throw new System.InvalidOperationException("需要支持地面和飞行网格查询的国服 vnavmesh");
        var location = new Vector3(point.X, 1024, point.Y);
        var ground = floor.InvokeFunc(location, false, 10);
        var candidate = ground is { } resolved ? resolved + new Vector3(0, 5, 0) : location with { Y = playerHeight };
        var flight = voxel.InvokeFunc(candidate, 12, ground.HasValue ? 15 : 1024);
        return flight is { } result && FarmSession.Finite(result) &&
            Vector2.DistanceSquared(point, new(result.X, result.Z)) <= 20 * 20 ? result : null;
    }
}
