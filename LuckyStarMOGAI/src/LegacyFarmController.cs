using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using ECommons.Automation;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace LuckyStar;

public unsafe class LegacyFarmController : IDisposable
{
    public string State { get; private set; } = "未运行";
    public bool IsRunning { get; private set; } = false;
    public int DataIndex { get; private set; } = 0;
    public double PosDistance { get; private set; } = 0;
    public bool WaitingFirst { get; private set; } = false;
    public bool NeedToTakeOff { get; private set; } = true;
    public bool ReadyToTheNextPos { get; private set; } = true;
    public List<(float X, float Y, float Z)> CurrentList { get; private set; } = [];

    private Action<bool>? rotationSwitch;
    private Action? targetReady;
    private readonly IFarmHost? host;
    private readonly Func<ulong>? currentTarget;
    private readonly FarmNavigationRecovery? navigation;
    private readonly CombatPositioning? positioning;
    private const float LandingHeightTolerance = 1.5f;
    private bool flyingToPoint, atCombatPoint;
    private HashSet<uint> targetNames = MobsData.Nameid;
    private long nextMountAt, nextTakeoffAt, nextDismountAt;
    private long? dismountStartedAt;
    private long throttleTime;

    public void SetRotationCallbacks(Action<bool>? control, Action? focus)
    {
        rotationSwitch = control;
        targetReady = focus;
    }

    internal object? NavigationDiagnostics => navigation?.Diagnostics;

    public LegacyFarmController(bool automaticUpdate = true, IFarmHost? host = null, Func<ulong>? currentTarget = null)
    {
        this.host = host;
        this.currentTarget = currentTarget;
        if (host != null)
        {
            navigation = new(host);
            positioning = new(host);
        }
        if (automaticUpdate) Svc.Framework.Update += OnUpdate;
    }

    internal void SuspendNavigation(long now)
    {
        navigation?.Suspend(now);
        if (dismountStartedAt.HasValue) dismountStartedAt = now;
        positioning?.Reset();
    }

    // The outer owner checks for an S spawn before each patrol update.
    public void Tick(IFramework framework)=>OnUpdate(framework);

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        Svc.Framework.Update -= OnUpdate;
    }

    public void Start(List<(float X, float Y, float Z)> points, uint[]? selectedNames = null)
    {
        if (points.Count == 0 || selectedNames is { Length: 0 })
            throw new InvalidOperationException("请至少勾选一种有巡航点位的小怪");
        if (Svc.Objects.LocalPlayer == null)
            throw new InvalidOperationException("请等待角色和地图加载完成");

        Reset();
        CurrentList = GetShortestPath(points);
        targetNames = selectedNames == null ? MobsData.Nameid : new HashSet<uint>(selectedNames);
        if (rotationSwitch != null) rotationSwitch(true); else TurnOnAE();
        State = "准备农怪";
        IsRunning = true;
    }

    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        try
        {
            if (host == null || flyingToPoint) StopNavigation();
        }
        finally
        {
            try { if (rotationSwitch != null) rotationSwitch(false); else TurnOffAE(); }
            finally { Reset(); }
        }
    }

    public void ForceSkipFirst()
    {
        positioning?.Reset();
        navigation?.Reset();
        atCombatPoint = false;
        DataIndex++;
        throttleTime = 0;
        WaitingFirst = false;
        NeedToTakeOff = true;
        ReadyToTheNextPos = true;
    }

    private void Reset()
    {
        navigation?.Reset();
        positioning?.Reset();
        flyingToPoint = atCombatPoint = false;
        CurrentList.Clear();
        WaitingFirst = false;
        throttleTime = 0;
        dismountStartedAt = null;
        nextMountAt = nextTakeoffAt = nextDismountAt = 0;
        PosDistance = 0;
        DataIndex = 0;
        NeedToTakeOff = true;
        ReadyToTheNextPos = true;
    }

    private void OnUpdate(IFramework framework) => Tick(Environment.TickCount64);

    internal void Tick(long now)
    {
        if (!IsRunning)
        {
            State = "未运行";
            return;
        }

        if (Svc.Objects.LocalPlayer is not { } player)
        {
            SuspendNavigation(now);
            State = "等待角色和地图加载完成";
            return;
        }

        if (NeedToTakeOff || ReadyToTheNextPos && !Svc.Condition[ConditionFlag.InFlight])
        {
            NeedToTakeOff = true;
            nextDismountAt = 0;
            if (!Svc.Condition[ConditionFlag.Mounted])
            {
                State = "上坐骑";
                nextTakeoffAt = 0;
                if (now >= nextMountAt)
                {
                    nextMountAt = now + 1000;
                    Mount();
                }
                return;
            }
            nextMountAt = 0;
            if (!Svc.Condition[ConditionFlag.InFlight])
            {
                State = "起飞";
                // A jump can be accepted before the game switches to flight.
                if (now >= nextTakeoffAt)
                {
                    nextTakeoffAt = now + 1500;
                    Takeoff();
                }
            }
            else
            {
                NeedToTakeOff = false;
                nextTakeoffAt = 0;
            }
            return; // 起飞流程未完成时不执行寻路
        }

        Run(player.Position, now);
    }

    private void Run(Vector3 playerPosition, long now)
    {
        if (DataIndex >= CurrentList.Count)
        {
            DataIndex = 0;
            WaitingFirst = true;
            return;
        }

        var target = CurrentList[DataIndex];

        if (Svc.Condition[ConditionFlag.InFlight] && ReadyToTheNextPos)
        {
            if (host != null && !flyingToPoint && host.NavigationBusy)
            {
                StopWithReason("检测到其他导航任务，农怪已停止");
                return;
            }
            State = $"寻路至下一只小怪 ({DataIndex + 1}/{CurrentList.Count})";
            ReadyToTheNextPos = false;
            StopNavigation();
            if (!Flyto(target.X, target.Y, target.Z))
            {
                StopWithReason($"无法提交飞行路线，请检查 {host?.NavigationEngineName ?? "vnavmesh"}");
                return;
            }
            flyingToPoint = true;
            navigation?.Begin(playerPosition, new(target.X, target.Y, target.Z), true, now);
            return;
        }

        // Keep the original horizontal search radius. The last segment can be a vertical descent.
        var xzDist = Math.Sqrt(
            Math.Pow(target.X - playerPosition.X, 2) +
            Math.Pow(target.Z - playerPosition.Z, 2));
        PosDistance = xzDist;

        if (ReadyToTheNextPos) return;
        if (dismountStartedAt.HasValue)
        {
            if (Svc.Condition[ConditionFlag.Mounted] || Svc.Condition[ConditionFlag.InFlight])
            {
                WaitForDismount(now);
                return;
            }
            dismountStartedAt = null;
            atCombatPoint = true;
        }
        if (xzDist >= 5 && !atCombatPoint)
        {
            CheckFlight(now);
            return;
        }

        var hasMob = HasNearbyMob(playerPosition);
        if (xzDist < 3 && (hasMob || WaitingFirst) && Svc.Condition[ConditionFlag.InFlight] &&
            Math.Abs(playerPosition.Y - target.Y) > LandingHeightTolerance)
        {
            State = $"正在下降至巡航点 ({DataIndex + 1}/{CurrentList.Count})";
            CheckFlight(now);
            return;
        }
        if (flyingToPoint && WaitingFirst && xzDist < 3 && host is { NavigationBusy: false })
        {
            flyingToPoint = false;
            navigation?.Reset();
        }
        if (!hasMob)
        {
            positioning?.Reset();
            atCombatPoint = false;
            navigation?.Suspend(now);
            HandleMobNotFound();
            return;
        }
        HandleMobFound(xzDist, now);
        if (xzDist >= 3 && !atCombatPoint && !WaitingFirst) CheckFlight(now);
    }

    private bool HasNearbyMob(Vector3 playerPosition)
    {
        if (host == null)
            return Svc.Objects.OfType<IBattleChara>().Any(b => targetNames.Contains(b.NameId)
                && !b.IsDead && Vector3.Distance(playerPosition, b.Position) <= 25);

        var mobs = host.Mobs;
        for (var i = 0; i < mobs.Count; i++)
        {
            var mob = mobs[i];
            if (mob.Hp > 0 && targetNames.Contains(mob.NameId) &&
                Vector3.DistanceSquared(playerPosition, mob.Position) <= 25 * 25)
                return true;
        }
        return false;
    }

    private void CheckFlight(long now)
    {
        if (!flyingToPoint || navigation == null || host == null) return;
        if (!Svc.Condition[ConditionFlag.InFlight])
        {
            navigation.Suspend(now);
            return;
        }
        var adjusting = navigation.Adjusting;
        var step = navigation.Tick(host.Context, now);
        if (step is NavigationStep.Cancelled or NavigationStep.Failed)
        {
            if (step == NavigationStep.Cancelled) flyingToPoint = false;
            StopWithReason(navigation.State);
            return;
        }
        if (step == NavigationStep.Recovering) State = navigation.State;
        else if (adjusting) State = $"寻路至下一只小怪 ({DataIndex + 1}/{CurrentList.Count})";
    }

    private void StopWithReason(string reason)
    {
        Stop();
        State = reason;
    }

    private void HandleMobFound(double xzDist, long now)
    {
        if (WaitingFirst && Plugin.Configuration.DelayEnable)
        {
            if (throttleTime == 0)
                throttleTime = now + Plugin.Configuration.DelayTime * 1000L;
            if (now < throttleTime)
            {
                navigation?.Suspend(now);
                State = $"第一只小怪已刷新，延迟剩余 {throttleTime - now}ms";
                return;
            }
        }
        throttleTime = 0;
        WaitingFirst = false;
        TryDismountIfClose(xzDist, now);
    }

    private void HandleMobNotFound()
    {
        if (DataIndex == 0 && WaitingFirst)
        {
            State = "等待第一只刷新";
            return;
        }

        if (DataIndex >= CurrentList.Count)
        {
            DataIndex = 0;
            WaitingFirst = true;
        }
        else
        {
            DataIndex++;
        }

        ReadyToTheNextPos = true;
        NeedToTakeOff = true;
    }

    private void TryDismountIfClose(double xzDist, long now)
    {
        if (Svc.Condition[ConditionFlag.Mounted] || Svc.Condition[ConditionFlag.InFlight])
        {
            positioning?.Reset();
            if (xzDist >= 3)
            {
                State = "正在接近巡航点";
                return;
            }
            if (host == null || flyingToPoint) StopNavigation();
            flyingToPoint = false;
            navigation?.Reset();
            dismountStartedAt = now;
            WaitForDismount(now);
            return;
        }
        State = "等待击杀当前小怪";
        targetReady?.Invoke();
        AdjustCombatPosition(now);
    }

    private void WaitForDismount(long now)
    {
        State = "正在落地并下坐骑";
        if (now - dismountStartedAt >= 15000)
        {
            const string reason = "下坐骑超时，农怪已停止，请检查落地点";
            host?.ReportNavigation($"{reason}，巡航点 {DataIndex + 1}");
            StopWithReason(reason);
            return;
        }
        if (!Svc.Condition[ConditionFlag.Mounted] || now < nextDismountAt) return;
        nextDismountAt = now + 500;
        Dismount();
    }

    private void AdjustCombatPosition(long now)
    {
        if (host == null || positioning == null || currentTarget == null) return;

        if (flyingToPoint)
        {
            flyingToPoint = false;
            navigation?.Reset();
        }
        var id = currentTarget();
        var mobs = host.Mobs;
        for (var i = 0; id != 0 && i < mobs.Count; i++)
        {
            var target = mobs[i];
            if (target.Id != id || target.Hp == 0 || !targetNames.Contains(target.NameId)) continue;
            var context = host.Context;
            if (!(Vector3.DistanceSquared(context.Position, target.Position) <= 25 * 25)) break;
            // A position adjustment may leave the arrival radius. Stay on this point
            // until the nearby mobs are gone, then continue the original route.
            atCombatPoint = true;
            var step = positioning.Tick(context, target, host.AttackDistance(target), now);
            if (step == CombatStep.Failed) StopWithReason(positioning.State);
            else if (step == CombatStep.Adjusting) State = positioning.State;
            return;
        }
        positioning.Reset();
    }

    // ---- 坐骑 / 寻路 / AE 控制 ----

    private void Mount()
    {
        ActionManager.Instance()->UseAction(ActionType.GeneralAction, 9);
    }

    private void Dismount()
    {
        ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23);
    }

    private void Takeoff()
    {
        ActionManager.Instance()->UseAction(ActionType.GeneralAction, 2);
    }

    private bool Flyto(float x, float y, float z)
    {
        if (!Svc.Condition[ConditionFlag.InFlight])
        {
            NeedToTakeOff = true;
            return true;
        }
        if (host is { PreferHostFlight: true })
            return host.Move(new(x, y, z), true);
        Chat.ExecuteCommand(string.Create(CultureInfo.InvariantCulture, $"/vnav flyto {x} {y} {z}"));
        return true;
    }

    private void StopNavigation()
    {
        if (host is { PreferHostFlight: true }) host.StopMovement();
        else VnavmeshStop();
    }

    public static void VnavmeshStop()
    {
        Chat.ExecuteCommand("/vnav stop");
    }

    public static void TurnOnAE()
    {
        Chat.ExecuteCommand("/aeTargetSelector on");
        Chat.ExecuteCommand("/aeTargetSelector mode7");
        Chat.ExecuteCommand("/aepull on");
    }

    public static void TurnOffAE()
    {
        Chat.ExecuteCommand("/aeTargetSelector off");
        Chat.ExecuteCommand("/aepull off");
    }

    // ---- 路径规划 ----

    /// <summary>
    /// 贪心最近邻算法计算路径顺序，从玩家当前位置出发。
    /// 使用三维距离排序以避免垂直距离差异导致路径跳跃（与 XZ 距离判断接近不同，
    /// 此处是为了保证整体路径连续性）。
    /// </summary>
    public static List<(float X, float Y, float Z)> GetShortestPath(List<(float X, float Y, float Z)> points)
    {
        if (points.Count <= 1)
            return [.. points];

        // 拷贝，避免修改调用方传入的原始列表
        var remaining = new List<(float X, float Y, float Z)>(points);
        var path = new List<(float X, float Y, float Z)>(remaining.Count);

        var playerPos = Svc.Objects.LocalPlayer!.Position;
        var current = remaining.OrderBy(p => Distance((playerPos.X, playerPos.Y, playerPos.Z), p)).First();
        path.Add(current);
        remaining.Remove(current);

        while (remaining.Count > 0)
        {
            var nearest = remaining.OrderBy(p => Distance(current, p)).First();
            path.Add(nearest);
            current = nearest;
            remaining.Remove(current);
        }

        return path;
    }

    /// <summary>三维欧几里得距离</summary>
    public static double Distance((float X, float Y, float Z) p1, (float X, float Y, float Z) p2)
    {
        var dx = p1.X - p2.X;
        var dy = p1.Y - p2.Y;
        var dz = p1.Z - p2.Z;
        return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
    }
}
