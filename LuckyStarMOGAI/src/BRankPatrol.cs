using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace LuckyStar;

internal sealed record BRankMap(uint Territory, string Label, BRankMark[] Marks, Vector2[] Points);
internal readonly record struct BRankMark(uint NameId, uint BaseId, string Label);
internal readonly record struct BRankSighting(FarmMob Mob, uint BaseId, bool Targetable);

internal interface IBRankHost : IFarmHost
{
    IEnumerable<BRankSighting> HuntSightings { get; }
    float HuntAttackRange { get; }
    Vector3? ResolveHuntPoint(Vector2 point, float playerHeight);
}

/// <summary>Local B-rank patrol and combat in a single world, territory and instance.</summary>
internal sealed class BRankPatrol(IBRankHost host)
{
    private const float ScanRange = 45;
    private const long ObserveMs = 300;
    private const float PatrolArrival = 8;
    private readonly FarmTravel travel = new(host);
    private readonly Dictionary<uint, int> kills = [];
    private readonly HashSet<int> pending = [];
    private readonly Dictionary<ulong, long> retryAfter = [];
    private BRankMark[] selected = [];
    private Vector2[] mapPoints = [];
    private Vector3?[] points = [];
    private int resolveIndex, waypoint = -1, covered, skipped, unresolved;
    private long? observeSince, unrelatedCombatSince;
    private long nextLap, targetProgressAt, nextPathAt;
    private ulong targetId;
    private BRankMark targetMark;
    private uint lastHp;
    private Vector3 chasedPosition;
    private bool engaged, combatOn, onFoot, landing;

    private bool moving;
    private Vector3 goal, lastPosition;
    private long moveStarted, movedAt;
    private enum RouteStatus { Moving, Arrived, Failed }

    public bool Running { get; private set; }
    public string State { get; private set; } = "未运行";
    public FarmScope Scope { get; private set; }
    public int Laps { get; private set; }
    public int KillGoal { get; private set; }
    public IReadOnlyDictionary<uint, int> Kills => kills;
    public IReadOnlyList<BRankMark> Selected => selected;
    public object Diagnostics => new { Laps, Covered = covered, Skipped = skipped, Unresolved = unresolved, Pending = pending.Count,
        Moving = moving, Target = targetId, Goal = new { goal.X, goal.Y, goal.Z } };

    public bool Start(BRankMap map, IReadOnlyCollection<uint> names, int killGoal)
    {
        if (Running) return false;
        if (killGoal <= 0) return Reject("请输入大于 0 的击杀次数");
        var context = host.Context;
        var marks = map.Marks.Where(mark => names.Contains(mark.NameId)).ToArray();
        if (marks.Length == 0 || marks.Length != names.Count || map.Points.Length == 0)
            return Reject("请勾选当前地图的 B 怪");
        if (!context.Ready || !context.LoggedIn || context.Loading || context.Dead || context.Busy ||
            context.Scope.World == 0 || context.Scope.Territory != map.Territory || !FarmSession.Finite(context.Position))
            return Reject("请在目标地图内、角色存活且加载完成后开始");
        if (!host.NavigationReady || !host.MovementAllowed || host.NavigationBusy)
            return Reject("请等待 vnavmesh 网格就绪，并结束其他导航任务");

        Scope = context.Scope;
        selected = marks;
        KillGoal = killGoal;
        mapPoints = map.Points;
        points = new Vector3?[mapPoints.Length];
        kills.Clear();
        pending.Clear();
        retryAfter.Clear();
        resolveIndex = Laps = covered = skipped = unresolved = 0;
        waypoint = -1;
        unrelatedCombatSince = observeSince = null;
        nextPathAt = nextLap = 0;
        travel.Reset();
        Running = true;
        State = "正在搜索当前地图的 B 怪";
        return true;
    }

    private bool Reject(string reason)
    {
        State = reason;
        return false;
    }

    public void Stop(string reason)
    {
        Running = false;
        State = reason;
        try { ReleaseRoute(); }
        finally { ClearFight(); }
    }

    public void Tick(long now)
    {
        if (!Running) return;
        var context = host.Context;
        if (!context.LoggedIn || context.Loading || !context.Ready || context.Scope != Scope)
        {
            Stop("地图、服务器或分线已变化，B 级狩猎已停止");
            return;
        }
        if (context.Dead || context.Busy || !FarmSession.Finite(context.Position) ||
            !host.NavigationReady || !host.MovementAllowed)
        {
            Stop(context.Dead ? "角色已死亡，B 级狩猎已停止" : "角色或导航暂不可用，B 级狩猎已停止");
            return;
        }

        var sightings = host.HuntSightings.Where(s => selected.Any(mark => IsMark(s, mark))).ToArray();
        if (targetId != 0)
        {
            var current = sightings.FirstOrDefault(s => s.Mob.Id == targetId && IsMark(s, targetMark));
            if (current.Mob.Id != 0 && current.Mob.Hp == 0 && engaged)
            {
                kills[targetMark.NameId] = kills.GetValueOrDefault(targetMark.NameId) + 1;
                EndFight(now);
                if (selected.All(mark => GoalReached(mark.NameId)))
                {
                    Stop($"B 级狩猎完成：{string.Join("、", selected.Select(mark => $"{mark.Label} {KillGoal} 次"))}");
                    return;
                }
            }
            else if (Live(current))
            {
                Fight(current.Mob, context, now);
                return;
            }
            else EndFight(now);
        }

        foreach (var id in retryAfter.Where(entry => entry.Value <= now).Select(entry => entry.Key).ToArray())
            retryAfter.Remove(id);
        var next = sightings.Where(s => Live(s) && !GoalReached(s.Mob.NameId) && !retryAfter.ContainsKey(s.Mob.Id))
            .OrderBy(s => Vector3.DistanceSquared(s.Mob.Position, context.Position)).FirstOrDefault();
        if (Live(next))
        {
            InterruptPatrol(now);
            targetId = next.Mob.Id;
            targetMark = selected.First(mark => IsMark(next, mark));
            targetProgressAt = now;
            lastHp = next.Mob.Hp;
            unrelatedCombatSince = null;
            Fight(next.Mob, context, now);
            return;
        }

        if (context.Combat)
        {
            InterruptPatrol(now);
            unrelatedCombatSince ??= now;
            State = "等待脱离其他战斗";
            if (now - unrelatedCombatSince >= 12000) Stop("未能脱战，B 级狩猎已停止");
            return;
        }
        unrelatedCombatSince = null;
        Patrol(context, now);
    }

    private bool GoalReached(uint nameId) => kills.GetValueOrDefault(nameId) >= KillGoal;
    private static bool IsMark(BRankSighting s, BRankMark mark) => s.Mob.NameId == mark.NameId && s.BaseId == mark.BaseId;
    private static bool Live(BRankSighting s) => s.Mob.Id != 0 && s.Mob.Hp > 0 && s.Targetable && FarmSession.Finite(s.Mob.Position);

    private void Fight(FarmMob mob, FarmContext c, long now)
    {
        var distance = Vector3.Distance(c.Position, mob.Position);
        var hitbox = float.IsFinite(mob.HitboxRadius) ? Math.Max(0, mob.HitboxRadius) : 0;
        var attackRange = host.HuntAttackRange + hitbox;
        if (mob.Hp < lastHp) targetProgressAt = now;
        lastHp = mob.Hp;
        if (now - targetProgressAt >= 30000)
        {
            if (engaged) Stop($"{targetMark.Label} 长时间未掉血，请检查循环配置或攻击距离");
            else AvoidTarget(now);
            return;
        }

        if (moving)
        {
            var landHere = c.Flying && Vector2.DistanceSquared(Horizontal(c.Position), Horizontal(goal)) <= 2.5f * 2.5f &&
                Math.Abs(c.Position.Y - goal.Y) <= 1.8f && distance <= attackRange + 4;
            var nearby = !c.Flying && distance <= attackRange + (c.Mounted ? 2 : 0);
            if (landHere || nearby)
            {
                ReleaseRoute(now);
                landing = c.Mounted || c.Flying;
            }
            else
            {
                if (Vector3.DistanceSquared(chasedPosition, mob.Position) > 8 * 8 && now - moveStarted >= 1600)
                {
                    ReleaseRoute(now);
                    return;
                }
                var status = CheckRoute(c.Position, c.Flying ? 1.5f : 2, now);
                if (status == RouteStatus.Failed)
                {
                    AvoidTarget(now);
                    return;
                }
                if (status == RouteStatus.Arrived) return;
                State = $"接近 {targetMark.Label}";
                return;
            }
        }

        if (landing || !c.Flying && c.Mounted && distance <= attackRange + 2)
        {
            landing = true;
            if (!travel.Dismount(now))
            {
                State = travel.State;
                if (travel.Failed) Stop(travel.State);
                return;
            }
            landing = false;
            onFoot = true;
        }
        if (!c.Mounted && !c.Flying && distance <= attackRange)
        {
            if (!CanMove(now)) return;
            onFoot = true;
            host.Focus(mob.Id);
            Combat(true);
            if (!engaged) targetProgressAt = now;
            engaged = true;
            State = $"正在击杀 {targetMark.Label}";
            return;
        }

        if (!CanMove(now) || c.Casting) return;
        var fly = c.Flying || c.Diving && c.Mounted || !onFoot && !c.Combat && (c.Mounted || distance > attackRange + 10);
        if (fly && !c.Flying && !(c.Diving && c.Mounted) && !PrepareFlight(now)) return;
        var destination = fly ? FindLanding(c.Position, mob, attackRange) : mob.Position;
        if (destination is not { } pathGoal || !BeginRoute(pathGoal, fly, c.Position, now))
        {
            AvoidTarget(now);
            return;
        }
        chasedPosition = mob.Position;
        State = $"接近 {targetMark.Label}";
    }

    private Vector3? FindLanding(Vector3 player, FarmMob mob, float range)
    {
        var direction = Horizontal(player - mob.Position);
        direction = direction.LengthSquared() < 0.01f ? Vector2.UnitX : Vector2.Normalize(direction);
        var perpendicular = new Vector2(-direction.Y, direction.X);
        var offset = Math.Clamp(range * .6f, 1.5f, 6);
        foreach (var side in new[] { direction, perpendicular, -perpendicular, -direction, Vector2.Zero })
        {
            var candidate = mob.Position + new Vector3(side.X, 0, side.Y) * offset;
            if (host.GroundPoint(candidate) is { } floor && FarmSession.Finite(floor) &&
                Math.Abs(floor.Y - mob.Position.Y) < 5 && Vector3.Distance(floor, mob.Position) < range + 2)
                return floor + Vector3.UnitY * .8f;
        }
        return null;
    }

    private void AvoidTarget(long now)
    {
        retryAfter[targetId] = now + 15000;
        State = $"暂时无法接近 {targetMark.Label}，继续巡航";
        EndFight(now);
    }

    private void EndFight(long now)
    {
        try { ReleaseRoute(now); }
        finally { ClearFight(); }
    }

    private void ClearFight()
    {
        if (targetId == 0 && !combatOn) return;
        targetId = 0;
        engaged = onFoot = landing = false;
        travel.Reset();
        try { Combat(false); }
        finally { host.ClearTarget(); }
    }

    private void Patrol(FarmContext c, long now)
    {
        if (resolveIndex < mapPoints.Length)
        {
            for (var count = 0; count < 4 && resolveIndex < mapPoints.Length; count++, resolveIndex++)
            {
                points[resolveIndex] = host.ResolveHuntPoint(mapPoints[resolveIndex], c.Position.Y);
                if (points[resolveIndex].HasValue) pending.Add(resolveIndex);
                else unresolved++;
            }
            State = $"读取巡航点 {resolveIndex}/{mapPoints.Length}";
            return;
        }
        if (pending.Count == 0)
        {
            if (covered == 0)
            {
                Stop("没有可到达的 B 怪巡航点，请检查飞行解锁和 vnavmesh");
                return;
            }
            if (nextLap == 0)
            {
                Laps++;
                nextLap = now + 2000;
            }
            State = $"已巡查 {Laps} 轮，继续搜索剩余目标";
            if (now < nextLap) return;
            for (var index = 0; index < points.Length; index++)
                if (points[index].HasValue) pending.Add(index);
            nextLap = 0;
            covered = skipped = 0;
        }
        if (waypoint < 0) waypoint = PickPoint(c.Position);
        var position = points[waypoint]!.Value;
        State = $"B 怪巡航 · 本轮已查 {covered} 点，剩余 {pending.Count} 点";
        if (Vector3.DistanceSquared(c.Position, position) <= PatrolArrival * PatrolArrival)
        {
            ReleaseRoute(now);
            observeSince ??= now;
            if (now - observeSince >= ObserveMs)
            {
                covered += pending.RemoveWhere(i => Vector3.DistanceSquared(c.Position, points[i]!.Value) <= ScanRange * ScanRange);
                waypoint = -1;
                observeSince = null;
            }
            return;
        }
        observeSince = null;
        if (moving)
        {
            if (CheckRoute(c.Position, PatrolArrival, now) == RouteStatus.Failed) SkipPoint();
            return;
        }
        if (!CanMove(now) || !PrepareFlight(now)) return;
        if (!BeginRoute(position, true, c.Position, now)) SkipPoint();
    }

    // DR's coverage-per-travel approach, with a smaller 3D observation radius for B ranks.
    private int PickPoint(Vector3 player) => pending.MinBy(i =>
    {
        var candidate = points[i]!.Value;
        var nearby = pending.Count(other => Vector3.DistanceSquared(candidate, points[other]!.Value) <=
            (ScanRange - PatrolArrival) * (ScanRange - PatrolArrival));
        return (Vector3.Distance(player, candidate) + 10) / nearby;
    });

    private void SkipPoint()
    {
        pending.Remove(waypoint);
        skipped++;
        waypoint = -1;
        observeSince = null;
    }

    private void InterruptPatrol(long now)
    {
        ReleaseRoute(now);
        waypoint = -1;
        observeSince = null;
    }

    private bool PrepareFlight(long now)
    {
        if (travel.Prepare(now, true)) return true;
        State = travel.State;
        if (travel.Failed) Stop(travel.State);
        return false;
    }

    private bool CanMove(long now)
    {
        if (now < nextPathAt) return false;
        if (!host.NavigationBusy) return true;
        Stop("检测到其他导航任务，B 级狩猎已停止");
        return false;
    }

    private bool BeginRoute(Vector3 destination, bool fly, Vector3 player, long now)
    {
        moving = host.Move(destination, fly);
        if (!moving) return false;
        goal = destination;
        moveStarted = movedAt = now;
        lastPosition = player;
        return true;
    }

    private RouteStatus CheckRoute(Vector3 position, float arrival, long now)
    {
        if (Vector3.DistanceSquared(position, goal) <= arrival * arrival)
        {
            ReleaseRoute(now);
            return RouteStatus.Arrived;
        }
        if (Vector3.DistanceSquared(position, lastPosition) >= 1)
        {
            lastPosition = position;
            movedAt = now;
        }
        if (now - moveStarted >= 120000 || now - movedAt >= 15000 ||
            now - moveStarted >= 1400 && !host.NavigationBusy)
        {
            ReleaseRoute(now);
            return RouteStatus.Failed;
        }
        return RouteStatus.Moving;
    }

    private void ReleaseRoute(long? now = null)
    {
        if (!moving) return;
        host.StopMovement();
        moving = false;
        if (now is { } time) nextPathAt = time + 350;
    }

    private void Combat(bool enabled)
    {
        if (combatOn == enabled) return;
        host.SetCombat(enabled);
        combatOn = enabled;
    }

    private static Vector2 Horizontal(Vector3 position) => new(position.X, position.Z);
}
