using System;
using System.Numerics;

namespace LuckyStar;

internal enum CombatStep { Ready, Adjusting, Failed }

/// <summary>Only owns on-foot movement toward the chosen live target.</summary>
internal sealed class CombatPositioning(IFarmHost host)
{
    private readonly FarmNavigationRecovery route = new(host);
    private ulong target;
    private Vector3 goal, sideOrigin;
    private long startedAt, nextTry;
    private int sideAttempts;
    private bool sidestepping;
    public bool Moving { get; private set; }
    public string State { get; private set; } = "";

    public static bool CanAttack(AttackReach reach, float distance, float range) =>
        reach == AttackReach.InRange || reach == AttackReach.Unknown && distance <= range;

    public void Reset()
    {
        target = 0;
        sideAttempts = 0;
        nextTry = 0;
        State = "";
        Release();
    }

    private void Release()
    {
        route.Reset();
        if (!Moving) return;
        Moving = false;
        if (host.NavigationBusy) host.StopMovement();
    }

    public CombatStep Tick(FarmContext c, FarmMob mob, float range, long now, AttackReach? sample = null)
    {
        if (target != mob.Id) { Reset(); target = mob.Id; }
        if (!c.Ready || c.Loading || c.Dead || c.Busy || c.Mounted || c.Flying ||
            !c.LoggedIn || mob.Id == 0 || mob.Hp == 0 || !FarmSession.Finite(mob.Position) ||
            !FarmSession.Finite(c.Position))
        {
            Reset();
            return Fail("角色、目标或导航不可用，停止调整站位");
        }
        var reach = sample ?? host.ProbeAttack(mob);
        var distance = Vector3.Distance(c.Position, mob.Position);
        if (CanAttack(reach, distance, range) ||
            reach == AttackReach.Unknown && c.Combat && !host.ManagesCombatMovement)
        {
            Reset();
            return CombatStep.Ready;
        }
        if (c.Casting)
        {
            Release();
            State = "等待读条结束";
            return CombatStep.Adjusting;
        }
        if (!host.MovementAllowed || !host.NavigationReady) return Fail("导航尚未就绪或已暂停，停止调整站位");

        var blocked = reach == AttackReach.Blocked;
        if (Moving)
        {
            // Stop short as soon as the action becomes usable. A moving mark
            // inside range never causes another path submission.
            if (Vector3.DistanceSquared(c.Position, goal) <= .8f * .8f ||
                !sidestepping && (blocked || Vector3.DistanceSquared(goal, mob.Position) > 64 && now - startedAt >= 1500))
            {
                Release();
                nextTry = now + 300;
            }
            else
            {
                // A visibility sidestep is already a detour. Never nest a second
                // navigation recovery inside it, even when the path bends around a wall.
                if (sidestepping && (Vector3.DistanceSquared(c.Position, sideOrigin) > 25 || now - startedAt >= 4500))
                    return Fail("绕行超出微调范围或超时，已停止调整站位");
                var result = route.Tick(c, now);
                if (result == NavigationStep.Cancelled) Moving = false;
                if (result is NavigationStep.Cancelled or NavigationStep.Failed) return Fail(route.State);
                if (now - startedAt >= 20000) return Fail("站位调整超时");
                if (route.Adjusting) State = route.State;
                return CombatStep.Adjusting;
            }
        }

        State = blocked ? "目标被遮挡，正在调整视线" : "靠近交战目标";
        if (blocked && nextTry == 0) nextTry = now + 300;
        if (now < nextTry) return CombatStep.Adjusting;
        if (host.NavigationBusy) return Fail("检测到其他导航任务，已停止调整站位");
        if (blocked)
        {
            sideOrigin = c.Position;
            if (!TrySidePoint(c.Position, mob.Position, out goal))
                return Fail("目标持续被遮挡，未找到可用站位");
        }
        else
        {
            if (distance < .8f) return Fail("目标高度或射程异常，无法继续靠近");
            goal = mob.Position;
        }
        if (!host.Move(goal, false)) return Fail("无法提交站位路线，请检查地面寻路");
        Moving = true;
        sidestepping = blocked;
        startedAt = now;
        nextTry = 0;
        route.Begin(c.Position, goal, false, now);
        return CombatStep.Adjusting;
    }

    private bool TrySidePoint(Vector3 player, Vector3 enemy, out Vector3 point)
    {
        var forward = enemy - player;
        forward.Y = 0;
        forward = forward.LengthSquared() < .01f ? Vector3.UnitZ : Vector3.Normalize(forward);
        var side = new Vector3(-forward.Z, 0, forward.X);
        Vector3? fallback = null;
        while (sideAttempts < 2)
        {
            var candidate = player + forward * .65f + side * (sideAttempts++ == 0 ? 2f : -2.8f);
            if (host.NavigationPoint(candidate, false) is not { } valid || !FarmSession.Finite(valid) ||
                Math.Abs(valid.Y - player.Y) > 1 || Vector3.Distance(valid, candidate) > 1.2f ||
                Vector3.Distance(valid, player) is < 1 or > 3.8f) continue;
            var los = host.HasGroundLineOfSight(valid, enemy);
            if (los == false)
            {
                fallback ??= valid;
                continue;
            }
            point = valid;
            return true;
        }
        if (fallback is { } backup)
        {
            point = backup;
            return true;
        }
        point = default;
        return false;
    }

    private CombatStep Fail(string message)
    {
        Release();
        State = message;
        host.ReportNavigation(message);
        return CombatStep.Failed;
    }
}
