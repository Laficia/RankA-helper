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

    public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight) =>
        navigation.ResolveHuntPoint(point, playerHeight);
}
