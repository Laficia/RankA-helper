using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.DalamudServices;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace LuckyStar;

internal sealed partial class GameFarmHost
{
    public IEnumerable<BRankSighting> HuntSightings => Svc.Objects.OfType<IBattleChara>()
        .Where(b => b.ObjectKind == ObjectKind.BattleNpc && b.EntityId != 0xE0000000 && b.NameId != 0 && b.BaseId != 0 && b.MaxHp != 0)
        .Select(b => new BRankSighting(new(b.GameObjectId, b.NameId, b.Position, b.CurrentHp, b.MaxHp, b.HitboxRadius),
            b.BaseId, b.IsTargetable));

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
