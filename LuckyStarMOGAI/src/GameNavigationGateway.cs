// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Plugin.Ipc;
using ECommons.DalamudServices;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace LuckyStar;

/// <summary>Cached Navex 0.9.x IPC adapter with zero per-tick subscriber allocation.</summary>
internal sealed class NavexNavigationProvider : INavigationProvider
{
    // Navex.Core.Navigation.Enums.NavigationPlanMode
    private const int ModeHybrid = 0;
    private const int ModeGround = 1;
    private const int ModeFlight = 2;

    // Navex.Runtime.NavigationPlanState
    private const int PlanStatePlanning = 1;
    private const int PlanStateMoving = 3;
    private const int PlanStatePaused = 4;

    private readonly ICallGateSubscriber<bool> navIsReady;
    private readonly ICallGateSubscriber<bool> navIsGroundReady;
    private readonly ICallGateSubscriber<bool> navIsFlightReady;
    private readonly ICallGateSubscriber<Vector3, int, float, ulong> moveTo;
    private readonly ICallGateSubscriber<ulong> currentPlanId;
    private readonly ICallGateSubscriber<ulong, (int, int, int, int, int, Vector3?, List<Vector3>)> planGetInfo;
    private readonly ICallGateSubscriber<object> moveStop;
    private readonly ICallGateSubscriber<Vector3, Vector3, Vector3?> queryGroundNearest;
    private readonly ICallGateSubscriber<Vector3, Vector3, bool> queryGroundConnected;
    private readonly ICallGateSubscriber<Vector3, Vector3, Vector3?> queryFlightNearest;
    private readonly ICallGateSubscriber<Vector2, Vector3?> queryResolveWorldXz;

    public NavexNavigationProvider()
    {
        var pi = Svc.PluginInterface;
        navIsReady = pi.GetIpcSubscriber<bool>("Navex.Nav.IsReady");
        navIsGroundReady = pi.GetIpcSubscriber<bool>("Navex.Nav.IsGroundReady");
        navIsFlightReady = pi.GetIpcSubscriber<bool>("Navex.Nav.IsFlightReady");
        moveTo = pi.GetIpcSubscriber<Vector3, int, float, ulong>("Navex.Move.To");
        currentPlanId = pi.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID");
        planGetInfo = pi.GetIpcSubscriber<ulong, (int, int, int, int, int, Vector3?, List<Vector3>)>("Navex.Plan.GetInfo");
        moveStop = pi.GetIpcSubscriber<object>("Navex.Move.Stop");
        queryGroundNearest = pi.GetIpcSubscriber<Vector3, Vector3, Vector3?>("Navex.Query.Ground.NearestPoint");
        queryGroundConnected = pi.GetIpcSubscriber<Vector3, Vector3, bool>("Navex.Query.Ground.IsConnected");
        queryFlightNearest = pi.GetIpcSubscriber<Vector3, Vector3, Vector3?>("Navex.Query.Flight.NearestPoint");
        queryResolveWorldXz = pi.GetIpcSubscriber<Vector2, Vector3?>("Navex.Query.ResolveWorldXZ");
    }

    public NavigationBackend Kind => NavigationBackend.Navex;

    public bool IsLoaded =>
        navIsReady.HasFunction && moveTo.HasFunction && currentPlanId.HasFunction &&
        planGetInfo.HasFunction && moveStop.HasAction;

    public bool IsReady
    {
        get
        {
            if (!IsLoaded) return false;
            try { return navIsReady.InvokeFunc(); }
            catch { return false; }
        }
    }

    public bool IsPathRunning => ActivePlanState() is PlanStateMoving or PlanStatePaused;

    public bool IsBusy => ActivePlanState() is PlanStatePlanning or PlanStateMoving or PlanStatePaused;

    public bool IsMovementAllowed => ActivePlanState() != PlanStatePaused;

    public bool Move(Vector3 destination, bool fly)
    {
        if (!IsLoaded || !FarmSession.Finite(destination)) return false;
        try
        {
            if (!fly)
                return moveTo.InvokeFunc(destination, ModeGround, 0f) != 0;

            // Hybrid handles flight, underwater diving and ground landing transitions seamlessly.
            var plan = moveTo.InvokeFunc(destination, ModeHybrid, 0f);
            if (plan != 0) return true;
            return moveTo.InvokeFunc(destination, ModeFlight, 0f) != 0;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI Navex Move.To 调用失败");
            return false;
        }
    }

    public bool MoveDirect(Vector3 destination, bool fly)
    {
        if (!IsLoaded || !FarmSession.Finite(destination)) return false;
        try
        {
            var mode = fly ? ModeHybrid : ModeGround;
            var plan = moveTo.InvokeFunc(destination, mode, 0.25f);
            if (plan != 0) return true;
            if (fly) return moveTo.InvokeFunc(destination, ModeFlight, 0.25f) != 0;
            return false;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI Navex MoveDirect 调用失败");
            return false;
        }
    }

    public void Stop()
    {
        try
        {
            if (moveStop.HasAction) moveStop.InvokeAction();
            else Svc.Commands.ProcessCommand("/nx move stop");
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI Navex Move.Stop 调用失败，尝试命令停止");
            Svc.Commands.ProcessCommand("/nx move stop");
        }
    }

    public Vector3? GroundPoint(Vector3 position)
    {
        if (!queryGroundNearest.HasFunction) return null;
        try
        {
            var near = queryGroundNearest.InvokeFunc(position + new Vector3(0, 1.5f, 0), new Vector3(1.5f, 6f, 1.5f));
            if (near is { } ok && FarmSession.Finite(ok)) return ok;
            var wide = queryGroundNearest.InvokeFunc(position + new Vector3(0, 3f, 0), new Vector3(2.5f, 10f, 2.5f));
            return wide is { } fallback && FarmSession.Finite(fallback) ? fallback : null;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI Navex GroundPoint 查询失败");
            return null;
        }
    }

    public Vector3? NavigationPoint(Vector3 candidate, bool fly)
    {
        try
        {
            if (fly)
            {
                if (!queryFlightNearest.HasFunction) return null;
                return queryFlightNearest.InvokeFunc(candidate, new Vector3(1.5f, 1.5f, 1.5f));
            }
            if (!queryGroundNearest.HasFunction) return null;
            var point = queryGroundNearest.InvokeFunc(candidate, new Vector3(1.5f, 1.5f, 1.5f));
            if (point is not { } resolved || !FarmSession.Finite(resolved)) return null;
            if (queryGroundConnected.HasFunction && Svc.Objects.LocalPlayer is { } player &&
                !queryGroundConnected.InvokeFunc(player.Position, resolved))
                return null;
            return resolved;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI Navex 无法确认微调点，跳过本次调整");
            return null;
        }
    }

    public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight)
    {
        if (!queryFlightNearest.HasFunction && !queryResolveWorldXz.HasFunction)
            throw new InvalidOperationException("当前 Navex 版本缺少导航空间查询接口");
        try
        {
            Vector3? ground = null;
            if (queryResolveWorldXz.HasFunction)
                ground = queryResolveWorldXz.InvokeFunc(point);
            if (!ground.HasValue && queryGroundNearest.HasFunction && navIsGroundReady.HasFunction && navIsGroundReady.InvokeFunc())
                ground = queryGroundNearest.InvokeFunc(new Vector3(point.X, playerHeight, point.Y), new Vector3(10f, 512f, 10f));

            var flightReady = navIsFlightReady.HasFunction && navIsFlightReady.InvokeFunc();
            if (flightReady && queryFlightNearest.HasFunction)
            {
                var candidate = ground is { } resolved ? resolved + new Vector3(0, 5f, 0) : new Vector3(point.X, playerHeight, point.Y);
                var halfExtents = ground.HasValue ? new Vector3(12f, 15f, 12f) : new Vector3(12f, 1024f, 12f);
                var flight = queryFlightNearest.InvokeFunc(candidate, halfExtents);
                if (flight is { } result && FarmSession.Finite(result) &&
                    Vector2.DistanceSquared(point, new(result.X, result.Z)) <= 20 * 20)
                    return result;
            }
            return ground is { } g && FarmSession.Finite(g) &&
                Vector2.DistanceSquared(point, new(g.X, g.Z)) <= 20 * 20 ? g : null;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI Navex ResolveHuntPoint 查询失败");
            return null;
        }
    }

    private int ActivePlanState()
    {
        if (!IsLoaded) return 0;
        try
        {
            var id = currentPlanId.InvokeFunc();
            if (id == 0) return 0;
            return planGetInfo.InvokeFunc(id).Item1;
        }
        catch
        {
            return 0;
        }
    }
}

/// <summary>Cached vnavmesh CN fallback IPC adapter.</summary>
internal sealed class VnavmeshNavigationProvider : INavigationProvider
{
    private readonly ICallGateSubscriber<bool> navIsReady;
    private readonly ICallGateSubscriber<bool> pathIsRunning;
    private readonly ICallGateSubscriber<bool> pathfindInProgress;
    private readonly ICallGateSubscriber<bool> movementAllowed;
    private readonly ICallGateSubscriber<Vector3, bool, bool> simpleMove;
    private readonly ICallGateSubscriber<List<Vector3>, bool, object> pathMoveTo;
    private readonly ICallGateSubscriber<object> pathStop;
    private readonly ICallGateSubscriber<Vector3, bool, float, Vector3?> pointOnFloor;
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> nearestMeshReachable;
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> nearestVoxel;

    public VnavmeshNavigationProvider()
    {
        var pi = Svc.PluginInterface;
        navIsReady = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
        pathIsRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        pathfindInProgress = pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
        movementAllowed = pi.GetIpcSubscriber<bool>("vnavmesh.Path.GetMovementAllowed");
        simpleMove = pi.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
        pathMoveTo = pi.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
        pathStop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
        pointOnFloor = pi.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
        nearestMeshReachable = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable");
        nearestVoxel = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Voxel.NearestPoint");
    }

    public NavigationBackend Kind => NavigationBackend.Vnavmesh;

    public bool IsLoaded => navIsReady.HasFunction && simpleMove.HasFunction && pathIsRunning.HasFunction;

    public bool IsReady
    {
        get
        {
            if (!navIsReady.HasFunction) return false;
            try { return navIsReady.InvokeFunc(); }
            catch { return false; }
        }
    }

    public bool IsPathRunning
    {
        get
        {
            if (!pathIsRunning.HasFunction) return false;
            try { return pathIsRunning.InvokeFunc(); }
            catch { return false; }
        }
    }

    public bool IsBusy
    {
        get
        {
            try
            {
                var finding = pathfindInProgress.HasFunction && pathfindInProgress.InvokeFunc();
                return finding || IsPathRunning;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool IsMovementAllowed
    {
        get
        {
            if (!movementAllowed.HasFunction) return false;
            try { return movementAllowed.InvokeFunc(); }
            catch { return false; }
        }
    }

    public bool Move(Vector3 destination, bool fly)
    {
        if (!simpleMove.HasFunction || !FarmSession.Finite(destination)) return false;
        try { return simpleMove.InvokeFunc(destination, fly); }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI vnavmesh Move 调用失败");
            return false;
        }
    }

    public bool MoveDirect(Vector3 destination, bool fly)
    {
        if (!pathMoveTo.HasAction || !FarmSession.Finite(destination)) return false;
        try
        {
            pathMoveTo.InvokeAction([destination], fly);
            return true;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI vnavmesh MoveDirect 调用失败");
            return false;
        }
    }

    public void Stop()
    {
        if (!Svc.Commands.ProcessCommand("/vnav stop") && pathStop.HasAction)
        {
            try { pathStop.InvokeAction(); }
            catch (Exception ex) { Svc.Log.Warning(ex, "LuckyStarMOGAI vnavmesh Path.Stop 调用失败"); }
        }
    }

    public Vector3? GroundPoint(Vector3 position)
    {
        if (!pointOnFloor.HasFunction) return null;
        try { return pointOnFloor.InvokeFunc(position + new Vector3(0, 3, 0), false, 1); }
        catch { return null; }
    }

    public Vector3? NavigationPoint(Vector3 candidate, bool fly)
    {
        var gate = fly ? nearestVoxel : nearestMeshReachable;
        try
        {
            return gate.HasFunction ? gate.InvokeFunc(candidate, 1.5f, 1.5f) : null;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI vnavmesh 无法确认微调点，跳过本次调整");
            return null;
        }
    }

    public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight)
    {
        if (!pointOnFloor.HasFunction || !nearestVoxel.HasFunction)
            throw new InvalidOperationException("需要支持地面和飞行网格查询的国服 vnavmesh");
        var location = new Vector3(point.X, 1024, point.Y);
        var ground = pointOnFloor.InvokeFunc(location, false, 10);
        var candidate = ground is { } resolved ? resolved + new Vector3(0, 5, 0) : location with { Y = playerHeight };
        var flight = nearestVoxel.InvokeFunc(candidate, 12, ground.HasValue ? 15 : 1024);
        return flight is { } result && FarmSession.Finite(result) &&
            Vector2.DistanceSquared(point, new(result.X, result.Z)) <= 20 * 20 ? result : null;
    }
}
