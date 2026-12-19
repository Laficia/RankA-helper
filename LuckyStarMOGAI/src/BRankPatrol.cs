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
    void CollectHuntSightings(ReadOnlySpan<BRankMark> marks, List<BRankSighting> results);
    float HuntAttackRange { get; }
    Vector3? ResolveHuntPoint(Vector2 point, float playerHeight);
}

/// <summary>Local B-rank patrol and combat in a single world, territory and instance.</summary>
internal sealed class BRankPatrol(IBRankHost host)
{
    private const float ScanRange = 45;
    private const long ObserveMs = 300;
    private const long DeathConfirmationMs = 1500;
    private const float PatrolArrival = 8;
    private readonly FarmTravel travel = new(host);
    private readonly FarmNavigationRecovery navigation = new(host);
    private readonly CombatPositioning positioning = new(host);
    private readonly Dictionary<uint, int> kills = [];
    private readonly Dictionary<uint, int> goals = [];
    private readonly HashSet<int> pending = [];
    private readonly List<int> route = [];
    private readonly Dictionary<ulong, long> retryAfter = [];
    private readonly List<ulong> expiredRetries = [];
    private readonly List<BRankSighting> sightings = new(2);
    private BRankMark[] selected = [];
    private Vector2[] mapPoints = [];
    private Vector3?[] points = [];
    private int resolveIndex, waypoint = -1, covered, skipped, unresolved;
    private long? observeSince, unrelatedCombatSince, untargetableSince;
    private long nextLap, targetStartedAt, targetProgressAt, nextPathAt;
    private ulong targetId;
    private BRankMark targetMark;
    private uint lastHp;
    private Vector3 chasedPosition;
    private bool engaged, combatOn, onFoot, landing;

    private bool moving, observedPath;
    private Vector3 goal, lastPosition;
    private long moveStarted, movedAt;
    private enum RouteStatus { Moving, Arrived, Failed, Cancelled }

    public bool Running { get; private set; }
    public string State { get; private set; } = "未运行";
    public FarmScope Scope { get; private set; }
    public int Laps { get; private set; }
    public int KillGoal { get; private set; }
    public int GoalFor(uint nameId) => goals.GetValueOrDefault(nameId, KillGoal);
    public IReadOnlyDictionary<uint, int> GoalMap => goals;
    public int CoveredCount => covered;
    public int PendingCount => pending.Count;
    public int TotalPointCount => mapPoints.Length;
    public int SkippedCount => skipped;
    public IReadOnlyDictionary<uint, int> Kills => kills;
    public IReadOnlyList<BRankMark> Selected => selected;
    public object Diagnostics => new { Laps, Covered = covered, Skipped = skipped, Unresolved = unresolved, Pending = pending.Count,
        Moving = moving || positioning.Moving, Target = targetId, Goal = new { goal.X, goal.Y, goal.Z },
        Navigation = navigation.Diagnostics, Positioning = positioning.State };

    public bool Start(BRankMap map, IReadOnlyCollection<uint> names, int killGoal)
    {
        if (killGoal <= 0) return Reject("请输入大于 0 的击杀次数");
        var mapGoals = new Dictionary<uint, int>(names.Count);
        foreach (var id in names) mapGoals[id] = killGoal;
        return Start(map, mapGoals);
    }

    public bool Start(BRankMap map, IReadOnlyDictionary<uint, int> markGoals, IReadOnlyDictionary<uint, int>? restoredKills = null)
    {
        if (Running) return false;
        if (markGoals.Count == 0 || markGoals.Values.Any(v => v <= 0)) return Reject("请输入大于 0 的击杀次数");
        var context = host.Context;
        var marks = map.Marks.Where(mark => markGoals.ContainsKey(mark.NameId)).ToArray();
        if (marks.Length == 0 || marks.Length != markGoals.Count || map.Points.Length == 0)
            return Reject("请勾选当前地图的 B 怪");
        if (!context.Ready || !context.LoggedIn || context.Loading || context.Dead || context.Busy ||
            context.Scope.World == 0 || context.Scope.Territory != map.Territory || !FarmSession.Finite(context.Position))
            return Reject("请在目标地图内、角色存活且加载完成后开始");
        if (!host.NavigationReady || !host.MovementAllowed || host.NavigationBusy)
            return Reject($"请等待 {host.NavigationEngineName} 网格就绪，并结束其他导航任务");

        Scope = context.Scope;
        selected = marks;
        goals.Clear();
        foreach (var mark in marks) goals[mark.NameId] = markGoals[mark.NameId];
        KillGoal = goals.Values.Max();
        mapPoints = map.Points;
        points = new Vector3?[mapPoints.Length];
        kills.Clear();
        if (restoredKills != null)
        {
            foreach (var mark in marks)
                if (restoredKills.TryGetValue(mark.NameId, out var count) && count > 0)
                    kills[mark.NameId] = Math.Min(count, goals[mark.NameId]);
        }
        pending.Clear();
        route.Clear();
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

        if ((moving || positioning.Moving) && Vector3.DistanceSquared(context.Position, lastPosition) >= 1)
        {
            lastPosition = context.Position;
            movedAt = now;
            if (targetId != 0 && !engaged) targetProgressAt = now;
        }
        sightings.Clear();
        host.CollectHuntSightings(selected, sightings);
        if (targetId != 0)
        {
            var current = TrackedSighting();
            var expired = untargetableSince is { } since && now - since >= DeathConfirmationMs;
            if (current.Mob.Id != 0 && current.Mob.Hp == 0 && engaged && !expired)
            {
                kills[targetMark.NameId] = kills.GetValueOrDefault(targetMark.NameId) + 1;
                EndFight(now);
                if (selected.All(mark => GoalReached(mark.NameId)))
                {
                    Stop($"B 级狩猎完成：{string.Join("、", selected.Select(mark => $"{mark.Label} {GoalFor(mark.NameId)} 次"))}");
                    return;
                }
            }
            else if (Live(current))
            {
                untargetableSince = null;
                Fight(current.Mob, context, now);
                return;
            }
            else if (current.Mob.Id != 0 && engaged && !current.Targetable && !expired)
            {
                // A dying mark can lose targetability before its HP reaches zero.
                // Retain only its identity while waiting, never a missing object.
                untargetableSince ??= now;
                ReleaseRoute(now);
                positioning.Reset();
                Combat(false);
                State = $"确认 {targetMark.Label} 状态";
                return;
            }
            else EndFight(now);
        }

        expiredRetries.Clear();
        foreach (var entry in retryAfter)
            if (entry.Value <= now) expiredRetries.Add(entry.Key);
        foreach (var key in expiredRetries)
            retryAfter.Remove(key);
        var next = NearestTarget(context.Position, out var mark);
        if (next.Id != 0)
        {
            if (!InterruptPatrol(context, now)) return;
            targetId = next.Id;
            targetMark = mark;
            targetStartedAt = targetProgressAt = now;
            lastHp = next.Hp;
            unrelatedCombatSince = null;
            Fight(next, context, now);
            return;
        }

        if (context.Combat)
        {
            if (!InterruptPatrol(context, now)) return;
            unrelatedCombatSince ??= now;
            State = "等待脱离其他战斗";
            if (now - unrelatedCombatSince >= 12000) Stop("未能脱战，B 级狩猎已停止");
            return;
        }
        unrelatedCombatSince = null;
        Patrol(context, now);
    }

    private bool GoalReached(uint nameId) => kills.GetValueOrDefault(nameId) >= GoalFor(nameId);
    private static bool IsMark(BRankSighting s, BRankMark mark) => s.Mob.NameId == mark.NameId && s.BaseId == mark.BaseId;
    private static bool Live(BRankSighting s) => s.Mob.Id != 0 && s.Mob.Hp > 0 && s.Targetable && FarmSession.Finite(s.Mob.Position);

    private BRankSighting TrackedSighting()
    {
        foreach (var sighting in sightings)
            if (sighting.Mob.Id == targetId && IsMark(sighting, targetMark)) return sighting;
        return default;
    }

    private FarmMob NearestTarget(Vector3 player, out BRankMark mark)
    {
        mark = default;
        FarmMob next = default;
        var closest = float.PositiveInfinity;
        foreach (var sighting in sightings)
        {
            var mob = sighting.Mob;
            if (!Live(sighting) || GoalReached(mob.NameId) || retryAfter.ContainsKey(mob.Id)) continue;
            var distance = Vector3.DistanceSquared(mob.Position, player);
            if (distance >= closest) continue;
            foreach (var candidate in selected)
            {
                if (!IsMark(sighting, candidate)) continue;
                closest = distance;
                mark = candidate;
                next = mob;
                break;
            }
        }
        return next;
    }

    private void Fight(FarmMob mob, FarmContext c, long now)
    {
        var distance = Vector3.Distance(c.Position, mob.Position);
        var hitbox = float.IsFinite(mob.HitboxRadius) ? Math.Max(0, mob.HitboxRadius) : 0;
        var attackRange = host.HuntAttackRange + hitbox;
        // After engagement, even an extended reposition must not hide a lack of damage.
        if (engaged && mob.Hp < lastHp) targetProgressAt = now;
        lastHp = mob.Hp;
        if (now - targetProgressAt >= 30000 || !engaged && now - targetStartedAt >= 120000)
        {
            if (engaged) Stop($"{targetMark.Label} 长时间未掉血，请检查循环配置或攻击距离");
            else AvoidTarget(now);
            return;
        }

        var grounded = !c.Flying && !c.Mounted;
        var reach = grounded ? host.ProbeAttack(mob) : AttackReach.Unknown;
        var canAttack = grounded && CombatPositioning.CanAttack(reach, distance, attackRange);
        var blockedNearby = reach == AttackReach.Blocked && distance <= attackRange + 2;
        if (moving)
        {
            var landHere = c.Flying && Vector2.DistanceSquared(Horizontal(c.Position), Horizontal(goal)) <= 2.5f * 2.5f &&
                Math.Abs(c.Position.Y - goal.Y) <= 1.8f && distance <= attackRange + 4;
            var nearby = canAttack || blockedNearby || !c.Flying && c.Mounted && distance <= attackRange + 2;
            if (landHere || nearby)
            {
                ReleaseRoute(now);
                landing = c.Mounted || c.Flying;
            }
            else
            {
                if (Vector3.DistanceSquared(chasedPosition, mob.Position) > 8 * 8 && now - moveStarted >= 1600 &&
                    (!observedPath || host.PathRunning))
                {
                    ReleaseRoute(now);
                    return;
                }
                var status = CheckRoute(c, c.Flying ? 1.5f : 2, now);
                if (status == RouteStatus.Failed)
                {
                    AvoidTarget(now);
                    return;
                }
                if (status == RouteStatus.Moving && !navigation.Adjusting) State = $"接近 {targetMark.Label}";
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
        if (grounded && (canAttack || blockedNearby || distance <= attackRange || positioning.Moving || engaged))
        {
            if (!positioning.Moving)
            {
                if (!canAttack && !CanMove(now)) return;
                lastPosition = c.Position;
            }
            var step = positioning.Tick(c, mob, attackRange, now, reach);
            if (step != CombatStep.Ready)
            {
                Combat(false);
                State = positioning.State;
                if (step == CombatStep.Failed) Stop(State);
                return;
            }
            if (!NavigationIdle(now)) return;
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
        untargetableSince = null;
        engaged = onFoot = landing = false;
        travel.Reset();
        positioning.Reset();
        try { Combat(false); }
        finally { host.ClearTarget(); }
    }

    private void Patrol(FarmContext c, long now)
    {
        if (resolveIndex < mapPoints.Length)
        {
            for (var count = 0; count < 4 && resolveIndex < mapPoints.Length; resolveIndex++)
            {
                if (points[resolveIndex].HasValue) continue;
                count++;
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
                Stop($"没有可到达的 B 怪巡航点，请检查飞行解锁和 {host.NavigationEngineName}");
                return;
            }
            if (nextLap == 0)
            {
                Laps++;
                nextLap = now + 2000;
            }
            State = $"已巡查 {Laps} 轮，继续搜索剩余目标";
            if (now < nextLap) return;
            route.Clear();
            for (var index = 0; index < points.Length; index++)
                if (points[index].HasValue) pending.Add(index);
            nextLap = 0;
            covered = skipped = 0;
            if (unresolved > 0)
            {
                resolveIndex = unresolved = 0;
                return;
            }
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
            if (CheckRoute(c, PatrolArrival, now) == RouteStatus.Failed) SkipPoint();
            return;
        }
        if (!CanMove(now) || !PrepareFlight(now)) return;
        if (!BeginRoute(position, true, c.Position, now)) SkipPoint();
    }

    private int PickPoint(Vector3 player)
    {
        // Only the live observation / failed-route handlers remove pending points.
        // A single observation can cover more than one planned stop.
        while (route.Count > 0 && !pending.Contains(route[0])) route.RemoveAt(0);
        if (route.Count > 0) return route[0];

        route.AddRange(pending);
        OrderRoute(player);
        return route[0];
    }

    private void OrderRoute(Vector3 player)
    {
        Vector3 Point(int index) => points[route[index]]!.Value;

        var from = player;
        for (var i = 0; i < route.Count - 1; i++)
        {
            var nearest = i;
            var best = Vector3.DistanceSquared(from, Point(i));
            for (var j = i + 1; j < route.Count; j++)
            {
                var distance = Vector3.DistanceSquared(from, Point(j));
                if (distance >= best) continue;
                nearest = j;
                best = distance;
            }
            (route[i], route[nearest]) = (route[nearest], route[i]);
            from = Point(i);
            // Group adjacent stops for planning only. If the actual observation
            // misses one, it stays pending and gets its own approach this lap.
            for (var j = route.Count - 1; j > i; j--)
                if (Vector3.DistanceSquared(from, Point(j)) <= ScanRange * ScanRange) route.RemoveAt(j);
        }

        if (route.Count < 2) return;
        // Bounded 2-opt on an open route. Keep an immediately observable first
        // stop and never charge a return trip to the player's original position.
        var firstMovable = Vector3.DistanceSquared(player, Point(0)) <= PatrolArrival * PatrolArrival ? 1 : 0;
        for (var pass = 0; pass < 6; pass++)
        {
            var changed = false;
            for (var first = firstMovable; first < route.Count - 1; first++)
            {
                var before = first == 0 ? player : Point(first - 1);
                for (var last = first + 1; last < route.Count; last++)
                {
                    var current = Vector3.Distance(before, Point(first));
                    var reversed = Vector3.Distance(before, Point(last));
                    if (last + 1 < route.Count)
                    {
                        var after = Point(last + 1);
                        current += Vector3.Distance(Point(last), after);
                        reversed += Vector3.Distance(Point(first), after);
                    }
                    if (reversed + 0.01f >= current) continue;
                    route.Reverse(first, last - first + 1);
                    changed = true;
                }
            }
            // Move an isolated final stop earlier if this avoids a long return leg.
            var tail = Point(route.Count - 1);
            var tailCost = Vector3.Distance(tail, Point(route.Count - 2));
            for (var i = firstMovable; i < route.Count - 1; i++)
            {
                var before = i == 0 ? player : Point(i - 1);
                var detour = Vector3.Distance(before, tail) + Vector3.Distance(tail, Point(i)) - Vector3.Distance(before, Point(i));
                if (detour + 0.01f >= tailCost) continue;
                var tailIndex = route[^1];
                route.RemoveAt(route.Count - 1);
                route.Insert(i, tailIndex);
                changed = true;
                break;
            }
            if (!changed) break;
        }
    }

    private void SkipPoint()
    {
        pending.Remove(waypoint);
        route.Clear();
        skipped++;
        waypoint = -1;
        observeSince = null;
    }

    private bool InterruptPatrol(FarmContext c, long now)
    {
        // A sighting on the same frame as an external cancellation must not
        // start a new chase or stop a replacement path.
        if (moving && observedPath && !navigation.Adjusting && !host.PathRunning &&
            CheckRoute(c, PatrolArrival, now) == RouteStatus.Cancelled) return false;
        ReleaseRoute(now);
        route.Clear();
        waypoint = -1;
        observeSince = null;
        return true;
    }

    private bool PrepareFlight(long now)
    {
        if (travel.Prepare(now, true)) return true;
        State = travel.State;
        if (travel.Failed) Stop(travel.State);
        return false;
    }

    private bool CanMove(long now) => now >= nextPathAt && NavigationIdle(now);

    private bool NavigationIdle(long now)
    {
        if (!host.NavigationBusy) return true;
        if (now >= nextPathAt) Stop("检测到其他导航任务，B 级狩猎已停止");
        return false;
    }

    private bool BeginRoute(Vector3 destination, bool fly, Vector3 player, long now)
    {
        moving = host.Move(destination, fly);
        if (!moving) return false;
        goal = destination;
        moveStarted = movedAt = now;
        lastPosition = player;
        observedPath = false;
        navigation.Begin(player, destination, fly, now);
        return true;
    }

    private RouteStatus CheckRoute(FarmContext c, float arrival, long now)
    {
        if (Vector3.DistanceSquared(c.Position, goal) <= arrival * arrival)
        {
            ReleaseRoute(now);
            return RouteStatus.Arrived;
        }
        if (c.Casting) movedAt = now;
        if (!observedPath) observedPath = host.PathRunning;
        var expired = now - moveStarted >= 120000 || now - movedAt >= 15000;
        // Never submit a new detour after the original B-route deadline.
        var step = expired && host.PathRunning ? NavigationStep.Failed : navigation.Tick(c, now);
        if (step == NavigationStep.Cancelled)
        {
            // A path that never started can still be skipped. Losing an active
            // path means the user or another navigator took over.
            moving = false;
            if (observedPath || host.NavigationBusy)
            {
                Stop(navigation.State);
                return RouteStatus.Cancelled;
            }
            navigation.Reset();
            nextPathAt = now + 350;
            return RouteStatus.Failed;
        }
        if (step == NavigationStep.Failed || expired)
        {
            ReleaseRoute(now);
            return RouteStatus.Failed;
        }
        if (step == NavigationStep.Recovering) State = navigation.State;
        return RouteStatus.Moving;
    }

    private void ReleaseRoute(long? now = null)
    {
        navigation.Reset();
        if (!moving) return;
        if (host.NavigationBusy) host.StopMovement();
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
