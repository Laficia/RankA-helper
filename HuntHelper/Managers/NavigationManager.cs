using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using Action = System.Action;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;

namespace HuntHelper.Managers;

using NavexPlanInfoTuple = ValueTuple<int, int, int, int, int, Vector3?, List<Vector3>>;

/// <summary>
/// Requests navigation for a hunt in the player's current world, map and instance.
/// Automatically prefers Navex when installed and enabled, and falls back seamlessly to vnavmesh.
/// </summary>
public sealed class NavigationManager : IDisposable
{
    private enum NavEngine { None, Navex, Vnav }

    // Navex.Core.Navigation.Enums.NavigationPlanMode
    private const int NavexModeHybrid = 0;
    private const int NavexModeGround = 1;
    private const int NavexModeFlight = 2;

    // Navex.Runtime.NavigationPlanState
    private const int NavexStateInvalid = 0;
    private const int NavexStatePlanning = 1;
    private const int NavexStateReady = 2;
    private const int NavexStateMoving = 3;
    private const int NavexStatePaused = 4;
    private const int NavexStateArrived = 5;
    private const int NavexStateUserCanceled = 7;

    private readonly object _requestLock = new();
    private readonly IClientState _clientState;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objectTable;
    private readonly IDataManager _dataManager;
    private readonly IFramework _framework;

    // ── Navex IPC subscribers (preferred automatically when loaded) ──
    private readonly ICallGateSubscriber<bool> _nxReady;
    private readonly ICallGateSubscriber<bool> _nxFlightReady;
    private readonly ICallGateSubscriber<Vector2, Vector3?> _nxResolveWorldXZ;
    private readonly ICallGateSubscriber<Vector3, Vector3, Vector3?> _nxGroundNearest;
    private readonly ICallGateSubscriber<Vector3, Vector3, Vector3?> _nxFlightNearest;
    private readonly ICallGateSubscriber<Vector3, Vector3, int, float, ulong> _nxPlanCreate;
    private readonly ICallGateSubscriber<ulong, bool> _nxPlanCancel;
    private readonly ICallGateSubscriber<ulong, object> _nxPlanRelease;
    private readonly ICallGateSubscriber<ulong, NavexPlanInfoTuple> _nxPlanGetInfo;
    private readonly ICallGateSubscriber<ulong, bool> _nxMoveExecute;
    private readonly ICallGateSubscriber<Vector3, int, float, ulong> _nxMoveTo;
    private readonly ICallGateSubscriber<ulong> _nxCurrentPlanId;
    private readonly ICallGateSubscriber<object> _nxMoveStop;

    // ── vnavmesh IPC subscribers (automatic fallback) ──
    private readonly ICallGateSubscriber<bool> _ready;
    private readonly ICallGateSubscriber<bool> _pathfinding;
    private readonly ICallGateSubscriber<bool> _running;
    private readonly ICallGateSubscriber<List<Vector3>> _remainingPath;
    private readonly ICallGateSubscriber<bool> _movementAllowed;
    private readonly ICallGateSubscriber<Vector3, bool, bool> _move;
    private readonly ICallGateSubscriber<Vector3, bool, float, Vector3?> _pointOnFloor;
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> _nearestReachable;
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> _nearestFlightPoint;
    private readonly ICallGateSubscriber<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>> _drFind;
    private readonly ICallGateSubscriber<List<Vector3>, bool, object> _drFollow;
    private readonly ICallGateSubscriber<float, object> _drTolerance;
    private readonly ICallGateSubscriber<object> _stop;

    private Task<List<Vector3>>? _drTask;
    private CancellationTokenSource? _drCancellation;
    private NavEngine _activeEngine;
    private ulong _nxMovePlanId;
    private ulong _nxDrPlanId;
    private ulong _nxReadyDrPlanId;
    private Vector3 _nxReadyDrEndpoint;
    private readonly Func<bool> _isFlying;
    private readonly Func<Action?>? _pendingStopResolver;
    private readonly Func<bool> _flightUnlocked;
    private readonly Func<bool> _canTakeOff;
    private readonly Action? _requestMount;
    private HuntTrainMob? _mountTarget;
    private long _mountDeadline, _nextMountRequest;
    private Action? _pendingStop;
    private bool _requestFly;
    private Vector3 _destination;
    public bool Interrupted { get; private set; }
    private string _availability = string.Empty;
    private long _lastStatusCheck;
    private HuntTrainMob? _movingTo;
    private bool _disposed;

    public string LastMessage { get; private set; } = string.Empty;
    public bool OwnsMovement => _movingTo != null || _mountTarget != null;

    private bool HasNavex =>
        _nxReady.HasFunction && _nxMoveTo.HasFunction && _nxMoveStop.HasAction &&
        _nxCurrentPlanId.HasFunction && _nxPlanGetInfo.HasFunction;

    private bool HasVnav =>
        _ready.HasFunction && _move.HasFunction && _stop.HasAction &&
        _running.HasFunction && _pathfinding.HasFunction;

    private NavEngine PreferredEngine => HasNavex ? NavEngine.Navex : HasVnav ? NavEngine.Vnav : NavEngine.None;

    public string ActiveEngineName => PreferredEngine switch
    {
        NavEngine.Navex => "Navex",
        NavEngine.Vnav => "vnavmesh",
        _ => "未安装"
    };

    public bool IsMovingTo(HuntTrainMob mob)
    {
        lock (_requestLock) return ReferenceEquals(_movingTo, mob) || ReferenceEquals(_mountTarget, mob);
    }

    public NavigationManager(IDalamudPluginInterface pluginInterface, IClientState clientState,
        IPlayerState playerState, IObjectTable objectTable, IDataManager dataManager, IFramework framework,
        Func<bool>? isFlying = null, Func<Action?>? pendingStopResolver = null, Func<bool>? flightUnlocked = null,
        Func<bool>? canTakeOff = null, Action? requestMount = null)
    {
        _clientState = clientState;
        _playerState = playerState;
        _objectTable = objectTable;
        _dataManager = dataManager;
        _framework = framework;
        _isFlying = isFlying ?? (() => false);
        _pendingStopResolver = pendingStopResolver;
        _flightUnlocked = flightUnlocked ?? (() => false);
        _canTakeOff = canTakeOff ?? (() => false);
        _requestMount = requestMount;

        // Navex IPC endpoints
        _nxReady = pluginInterface.GetIpcSubscriber<bool>("Navex.Nav.IsReady");
        _nxFlightReady = pluginInterface.GetIpcSubscriber<bool>("Navex.Nav.IsFlightReady");
        _nxResolveWorldXZ = pluginInterface.GetIpcSubscriber<Vector2, Vector3?>("Navex.Query.ResolveWorldXZ");
        _nxGroundNearest = pluginInterface.GetIpcSubscriber<Vector3, Vector3, Vector3?>("Navex.Query.Ground.NearestPoint");
        _nxFlightNearest = pluginInterface.GetIpcSubscriber<Vector3, Vector3, Vector3?>("Navex.Query.Flight.NearestPoint");
        _nxPlanCreate = pluginInterface.GetIpcSubscriber<Vector3, Vector3, int, float, ulong>("Navex.Plan.Create");
        _nxPlanCancel = pluginInterface.GetIpcSubscriber<ulong, bool>("Navex.Plan.Cancel");
        _nxPlanRelease = pluginInterface.GetIpcSubscriber<ulong, object>("Navex.Plan.Release");
        _nxPlanGetInfo = pluginInterface.GetIpcSubscriber<ulong, NavexPlanInfoTuple>("Navex.Plan.GetInfo");
        _nxMoveExecute = pluginInterface.GetIpcSubscriber<ulong, bool>("Navex.Move.Execute");
        _nxMoveTo = pluginInterface.GetIpcSubscriber<Vector3, int, float, ulong>("Navex.Move.To");
        _nxCurrentPlanId = pluginInterface.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID");
        _nxMoveStop = pluginInterface.GetIpcSubscriber<object>("Navex.Move.Stop");

        // vnavmesh IPC endpoints
        _nearestReachable = pluginInterface.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable");
        _nearestFlightPoint = pluginInterface.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Voxel.NearestPoint");
        _drFind = pluginInterface.GetIpcSubscriber<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>("vnavmesh.Nav.PathfindCancelable");
        _drFollow = pluginInterface.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
        _drTolerance = pluginInterface.GetIpcSubscriber<float, object>("vnavmesh.Path.SetTolerance");
        _ready = pluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
        _pathfinding = pluginInterface.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
        _running = pluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        _remainingPath = pluginInterface.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints");
        _movementAllowed = pluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.GetMovementAllowed");
        _move = pluginInterface.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
        _pointOnFloor = pluginInterface.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
        _stop = pluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop");

        _framework.Update += OnFrameworkUpdate;
    }

    public string GetDisabledReason(HuntTrainMob mob, bool refresh = false)
    {
        lock (_requestLock)
        {
            var contextReason = GetContextReason(mob);
            if (contextReason.Length != 0) return contextReason;
            RefreshAvailability(refresh);
            return _availability;
        }
    }

    /// <summary>Reads the active navigation executor's remaining nodes without calculating or changing a route.</summary>
    public IReadOnlyList<Vector3> GetOwnedPath(out string status)
    {
        lock (_requestLock)
        {
            status = "当前没有本插件正在执行的路线";
            if (_disposed || _movingTo == null || Interrupted) return Array.Empty<Vector3>();
            var request = _movingTo;
            var engine = _activeEngine;
            try
            {
                var mismatch = GetContextReason(_movingTo);
                if (mismatch.Length != 0)
                { status = $"暂不显示路线：{mismatch}"; return Array.Empty<Vector3>(); }

                if (engine == NavEngine.Navex)
                    return GetOwnedNavexPath(request, out status);

                if (!_pathfinding.HasFunction || !_running.HasFunction)
                { status = "vnavmesh 当前不可用，暂不显示路线"; return Array.Empty<Vector3>(); }
                // Check pending work first: the global executor can still contain
                // another request's old nodes while native SimpleMove is calculating.
                if (_pathfinding.InvokeFunc())
                { status = "vnavmesh 正在寻路，等待执行路径"; return Array.Empty<Vector3>(); }
                if (!_running.InvokeFunc())
                { status = "当前没有正在执行的 vnavmesh 路线"; return Array.Empty<Vector3>(); }
                if (!_remainingPath.HasFunction)
                { status = "当前 vnavmesh 不支持读取执行路径"; return Array.Empty<Vector3>(); }
                var nodes = _remainingPath.InvokeFunc();
                if (nodes == null || nodes.Count == 0)
                { status = "vnavmesh 执行路径为空"; return Array.Empty<Vector3>(); }
                if (nodes.Count > 4096)
                { status = "vnavmesh 路径节点过多，暂不显示路线"; return Array.Empty<Vector3>(); }
                var snapshot = nodes.ToArray();
                foreach (var node in snapshot)
                    if (!NavigationRules.IsFinite(node))
                    { status = "vnavmesh 返回无效路径节点，暂不显示路线"; return Array.Empty<Vector3>(); }
                var endpointDistance = Vector3.Distance(snapshot[^1], _destination);
                if (_disposed || !ReferenceEquals(_movingTo, request) || Interrupted || GetContextReason(request).Length != 0)
                { status = "当前路线或所在地区已改变，暂不显示路线"; return Array.Empty<Vector3>(); }
                status = endpointDistance > 10
                    ? $"vnav 当前路径（终点距本次目标 {endpointDistance:0.0} 米）"
                    : "vnav 当前执行路径";
                return snapshot;
            }
            catch (Exception)
            {
                status = engine == NavEngine.Navex ? "暂时无法读取 Navex 执行路径" : "暂时无法读取 vnavmesh 执行路径";
                return Array.Empty<Vector3>();
            }
        }
    }

    private IReadOnlyList<Vector3> GetOwnedNavexPath(HuntTrainMob request, out string status)
    {
        if (!_nxPlanGetInfo.HasFunction || _nxMovePlanId == 0)
        { status = "Navex 当前没有可读取的执行路径"; return Array.Empty<Vector3>(); }
        var info = _nxPlanGetInfo.InvokeFunc(_nxMovePlanId);
        if (info.Item1 == NavexStatePlanning)
        { status = "Navex 正在寻路，等待执行路径"; return Array.Empty<Vector3>(); }
        if (info.Item1 is not (NavexStateMoving or NavexStatePaused or NavexStateReady))
        { status = "当前没有正在执行的 Navex 路线"; return Array.Empty<Vector3>(); }
        var nodes = info.Item7;
        if (nodes == null || nodes.Count == 0)
        { status = "Navex 执行路径为空"; return Array.Empty<Vector3>(); }
        if (nodes.Count > 4096)
        { status = "Navex 路径节点过多，暂不显示路线"; return Array.Empty<Vector3>(); }
        var snapshot = nodes.ToArray();
        foreach (var node in snapshot)
            if (!NavigationRules.IsFinite(node))
            { status = "Navex 返回无效路径节点，暂不显示路线"; return Array.Empty<Vector3>(); }
        var endpointDistance = Vector3.Distance(snapshot[^1], _destination);
        if (_disposed || !ReferenceEquals(_movingTo, request) || Interrupted || GetContextReason(request).Length != 0)
        { status = "当前路线或所在地区已改变，暂不显示路线"; return Array.Empty<Vector3>(); }
        status = endpointDistance > 10
            ? $"Navex 当前路径（终点距本次目标 {endpointDistance:0.0} 米）"
            : "Navex 当前执行路径";
        return snapshot;
    }

    private string GetContextReason(HuntTrainMob mob)
    {
        if (_disposed || !_clientState.IsLoggedIn || !_playerState.IsLoaded || _objectTable.LocalPlayer == null ||
            _clientState.TerritoryType == 0 || _clientState.MapId == 0)
            return "请先登录并等待地图加载完成";
        if (mob.Dead) return "该 怪物已标记死亡";
        return NavigationRules.GetLocationMismatch(mob.WorldID, mob.TerritoryID, mob.MapID, mob.Instance,
            _playerState.CurrentWorld.RowId, _clientState.TerritoryType, _clientState.MapId, MapHelpers.CurrentInstance);
    }

    private void RefreshAvailability(bool force)
    {
        if (!force && Environment.TickCount64 - _lastStatusCheck < 500) return;
        _lastStatusCheck = Environment.TickCount64;
        var engine = PreferredEngine;
        try
        {
            if (engine == NavEngine.None)
                _availability = "请先安装并启用 Navex 或支持导航接口的 vnavmesh";
            else if (OwnsMovement)
                _availability = "本插件正在准备坐骑、寻路或移动，请先停止当前路线";
            else if (engine == NavEngine.Navex)
            {
                if (!_nxReady.InvokeFunc()) _availability = "Navex 地图网格尚未就绪";
                else if (_nxCurrentPlanId.InvokeFunc() != 0) _availability = "Navex 正在寻路或移动，请先停止当前路线";
                else _availability = string.Empty;
            }
            else
            {
                if (!_ready.InvokeFunc()) _availability = "vnavmesh 地图网格尚未就绪";
                else if (_running.InvokeFunc() || _pathfinding.InvokeFunc()) _availability = "vnavmesh 正在寻路或移动，请先停止当前路线";
                else if (_movementAllowed.HasFunction && !_movementAllowed.InvokeFunc()) _availability = "vnavmesh 移动已暂停，请先在其设置中恢复";
                else _availability = string.Empty;
            }
        }
        catch (Exception)
        {
            _availability = engine == NavEngine.Navex
                ? "Navex 当前不可用，请确认插件已启用"
                : "vnavmesh 当前不可用，请确认插件已启用";
        }
    }

    public bool TryMoveToHunt(HuntTrainMob mob)
    {
        lock (_requestLock)
        {
            RefreshAvailability(true);
            var reason = GetDisabledReason(mob);
            if (reason.Length != 0)
            {
                LastMessage = reason;
                return false;
            }
            if (_isFlying() || _canTakeOff()) return TryMoveTo(mob, fly: true);
            if (!_flightUnlocked() || _requestMount == null) return TryMoveTo(mob, fly: false);

            _mountTarget = mob;
            _mountDeadline = Environment.TickCount64 + 20000;
            _nextMountRequest = 0;
            _lastStatusCheck = 0;
            Interrupted = false;
            LastMessage = "正在准备坐骑，骑乘后开始飞行";
            return true;
        }
    }

    public bool TryMoveTo(HuntTrainMob mob, bool? fly = null)
    {
        lock (_requestLock)
        {
            RefreshAvailability(true);
            var reason = GetDisabledReason(mob);
            if (reason.Length != 0)
            {
                LastMessage = reason;
                return false;
            }

            var engine = PreferredEngine;
            try
            {
                Vector3 destination;
                if (mob.WorldPosition is { } position && NavigationRules.IsFinite(position))
                {
                    destination = position;
                }
                else
                {
                    var map = _dataManager.GetExcelSheet<Map>().GetRowOrDefault(mob.MapID);
                    if (map == null || map.Value.SizeFactor == 0) throw new InvalidOperationException("无法读取目标地图的坐标比例");
                    var mapPosition = NavigationRules.FromHuntMapCoordinates(mob.Position, map.Value.SizeFactor);
                    if (!NavigationRules.IsFinite(mapPosition)) throw new InvalidOperationException("地图坐标超出有效范围");

                    Vector3? floor;
                    if (engine == NavEngine.Navex)
                    {
                        floor = ResolveNavexFloor(mapPosition, 5f);
                    }
                    else
                    {
                        if (!_pointOnFloor.HasFunction) throw new InvalidOperationException("此记录没有高度，需要启用 vnavmesh 的地面查询接口或重新扫描");
                        floor = _pointOnFloor.InvokeFunc(mapPosition, false, 5f);
                    }
                    if (floor == null || !NavigationRules.IsFinite(floor.Value))
                        throw new InvalidOperationException("无法找到该坐标的可行走地面，请重新扫描这个 怪物");
                    destination = floor.Value;
                }

                reason = GetContextReason(mob);
                if (reason.Length != 0) throw new InvalidOperationException(reason);
                var player = _objectTable.LocalPlayer ?? throw new InvalidOperationException("无法读取玩家位置");
                _requestFly = fly ?? _isFlying();
                _destination = destination;
                var from = player.Position;

                if (engine == NavEngine.Navex)
                {
                    if (!_requestFly && _nxGroundNearest.HasFunction)
                    {
                        from = _nxGroundNearest.InvokeFunc(from, new Vector3(5f, 10f, 5f)) ?? from;
                        destination = _nxGroundNearest.InvokeFunc(destination, new Vector3(5f, 10f, 5f)) ?? destination;
                    }
                    if (!NavigationRules.IsFinite(from) || !NavigationRules.IsFinite(destination))
                        throw new InvalidOperationException("Navex 返回了无效的网格坐标，请等待网格加载完成后重试");

                    var mode = _requestFly ? NavexModeHybrid : NavexModeGround;
                    var planId = _nxMoveTo.InvokeFunc(destination, mode, 1.5f);
                    if (planId == 0)
                        throw new InvalidOperationException("Navex 未接受移动请求，请检查其状态和设置");

                    _activeEngine = NavEngine.Navex;
                    _nxMovePlanId = planId;
                    _destination = destination;
                    _movingTo = mob;
                    Interrupted = false;
                    _lastStatusCheck = 0;
                    LastMessage = $"正在寻路（Navex）：{mob.Name}（{mob.WorldName}）";
                    return true;
                }

                // Fallback: vnavmesh
                if (!_requestFly && _nearestReachable.HasFunction)
                {
                    from = _nearestReachable.InvokeFunc(from, 5f, 10f) ?? from;
                    destination = _nearestReachable.InvokeFunc(destination, 5f, 10f) ?? destination;
                }
                if (!NavigationRules.IsFinite(from) || !NavigationRules.IsFinite(destination))
                    throw new InvalidOperationException("vnavmesh 返回了无效的网格坐标，请等待网格加载完成后重试");
                _pendingStop = _pendingStopResolver?.Invoke();
                if (_pendingStopResolver != null && _pendingStop == null)
                    throw new InvalidOperationException("无法确认当前 vnavmesh 的完整停止接口，请更新国服 vnavmesh 后重试");
                if (!_move.InvokeFunc(destination, _requestFly))
                    throw new InvalidOperationException("vnavmesh 未接受移动请求，请检查其状态和设置");
                _activeEngine = NavEngine.Vnav;
                _destination = destination;
                _movingTo = mob;
                Interrupted = false;
                _lastStatusCheck = 0;
                LastMessage = $"正在寻路：{mob.Name}（{mob.WorldName}）";
                return true;
            }
            catch (Exception ex)
            {
                LastMessage = $"无法移动：{ex.Message}";
                PluginLog.Warning(ex, $"Could not request {engine} pathfinding");
                return false;
            }
        }
    }

    private Vector3? ResolveNavexFloor(Vector3 probe, float horizontalHalfExtent)
    {
        if (_nxResolveWorldXZ.HasFunction)
        {
            var resolved = _nxResolveWorldXZ.InvokeFunc(new Vector2(probe.X, probe.Z));
            if (resolved is { } ok && NavigationRules.IsFinite(ok)) return ok;
        }
        if (_nxGroundNearest.HasFunction)
        {
            var refY = _objectTable.LocalPlayer is { } lp && NavigationRules.IsFinite(lp.Position) ? lp.Position.Y : probe.Y;
            var near = _nxGroundNearest.InvokeFunc(new Vector3(probe.X, refY, probe.Z), new Vector3(horizontalHalfExtent, 512f, horizontalHalfExtent));
            if (near is { } ok && NavigationRules.IsFinite(ok)) return ok;
        }
        return null;
    }

    public bool TryResolvePatrolPoint(uint mapId, Vector2 coordinates, out Vector3 destination, out string error)
    {
        destination = default; error = string.Empty;
        try
        {
            var map = _dataManager.GetExcelSheet<Map>().GetRowOrDefault(mapId);
            if (map == null || map.Value.SizeFactor == 0)
                throw new InvalidOperationException("需要地图数据及导航地面查询接口");
            var origin = NavigationRules.FromHuntMapCoordinates(coordinates, map.Value.SizeFactor);

            if (HasNavex)
            {
                if (!_nxReady.InvokeFunc())
                    throw new InvalidOperationException("Navex 地图网格尚未就绪");
                if (ResolveNavexFloor(origin, 10f) is { } direct)
                {
                    destination = direct;
                    return true;
                }
                foreach (var probe in NavigationRules.PresetFloorProbes(origin))
                {
                    if (ResolveNavexFloor(probe, 10f) is not { } resolved) continue;
                    destination = resolved;
                    return true;
                }
                error = "预设点无法确定高度，请等待 Navex 网格加载后重试";
                return false;
            }

            if (!_pointOnFloor.HasFunction)
                throw new InvalidOperationException("需要地图数据及国服 vnavmesh 地面查询接口");
            if (!_ready.HasFunction || !_ready.InvokeFunc())
                throw new InvalidOperationException("vnavmesh 地图网格尚未就绪");
            foreach (var probe in NavigationRules.PresetFloorProbes(origin))
            {
                var point = _pointOnFloor.InvokeFunc(probe, false, 10f);
                if (point is not { } resolved || !NavigationRules.IsFinite(resolved)) continue;
                destination = resolved;
                return true;
            }
            error = "预设点无法确定高度，请等待网格加载或更新 vnavmesh 后重试";
            return false;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    /// <summary>
    /// Resolves a 2D preset patrol point by first running strict local floor probes,
    /// then widening the search radius and finally falling back to flight queries
    /// when a 2D map coordinate rounds onto a cliff, rock, tree or water edge.
    /// </summary>
    public bool TryResolvePatrolPointWithFallback(uint mapId, Vector2 coordinates, bool preferFlight,
        out Vector3 destination, out string error)
    {
        if (TryResolvePatrolPoint(mapId, coordinates, out destination, out error))
            return true;
        if (error.Contains("网格尚未就绪") || error.Contains("需要地图数据"))
            return false;

        try
        {
            var map = _dataManager.GetExcelSheet<Map>().GetRowOrDefault(mapId);
            if (map == null || map.Value.SizeFactor == 0)
                return false;
            var origin = NavigationRules.FromHuntMapCoordinates(coordinates, map.Value.SizeFactor);
            if (!NavigationRules.IsFinite(origin)) return false;

            if (HasNavex)
            {
                if (!_nxReady.InvokeFunc()) return false;
                foreach (var (radius, halfExtent) in new (float Radius, float HalfExtent)[]
                {
                    (2f, 12f),
                    (6f, 15f),
                    (12f, 18f),
                    (18f, 22f),
                })
                {
                    foreach (var offset in WiderRing(radius))
                    {
                        if (ResolveNavexFloor(origin + offset, halfExtent) is not { } resolved) continue;
                        destination = resolved;
                        error = string.Empty;
                        return true;
                    }
                }
                if (preferFlight && _nxFlightNearest.HasFunction)
                {
                    var refY = _objectTable.LocalPlayer is { } lp && NavigationRules.IsFinite(lp.Position) ? lp.Position.Y : 0f;
                    var voxel = _nxFlightNearest.InvokeFunc(new Vector3(origin.X, refY, origin.Z), new Vector3(40f, 512f, 40f));
                    if (voxel is { } resolved && NavigationRules.IsFinite(resolved))
                    {
                        destination = resolved;
                        error = string.Empty;
                        return true;
                    }
                }
                return false;
            }

            if (!_ready.HasFunction || !_ready.InvokeFunc())
                return false;

            if (_pointOnFloor.HasFunction)
            {
                foreach (var (radius, allowUnlandable, halfExtent) in new (float Radius, bool AllowUnlandable, float HalfExtent)[]
                {
                    (2f, false, 12f),
                    (6f, false, 15f),
                    (12f, false, 18f),
                    (18f, true, 22f),
                })
                {
                    foreach (var offset in WiderRing(radius))
                    {
                        var point = _pointOnFloor.InvokeFunc(origin + offset, allowUnlandable, halfExtent);
                        if (point is not { } resolved || !NavigationRules.IsFinite(resolved)) continue;
                        destination = resolved;
                        error = string.Empty;
                        return true;
                    }
                }
            }

            if (preferFlight && _nearestFlightPoint.HasFunction)
            {
                var refY = _objectTable.LocalPlayer is { } lp && NavigationRules.IsFinite(lp.Position) ? lp.Position.Y : 0f;
                var voxelProbe = new Vector3(origin.X, refY, origin.Z);
                var voxel = _nearestFlightPoint.InvokeFunc(voxelProbe, 40f, 512f);
                if (voxel is { } resolved && NavigationRules.IsFinite(resolved))
                {
                    destination = resolved;
                    error = string.Empty;
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        return false;
    }

    private static IEnumerable<Vector3> WiderRing(float radius)
    {
        var diag = radius / MathF.Sqrt(2f);
        yield return Vector3.Zero;
        yield return new Vector3(radius, 0, 0);
        yield return new Vector3(-radius, 0, 0);
        yield return new Vector3(0, 0, radius);
        yield return new Vector3(0, 0, -radius);
        yield return new Vector3(diag, 0, diag);
        yield return new Vector3(-diag, 0, diag);
        yield return new Vector3(diag, 0, -diag);
        yield return new Vector3(-diag, 0, -diag);
    }

    private bool HasNavexCoverage =>
        HasNavex && _nxFlightNearest.HasFunction && _nxPlanCreate.HasFunction &&
        _nxMoveExecute.HasFunction && _nxPlanCancel.HasFunction;

    private bool HasVnavCoverage =>
        HasVnav && _nearestFlightPoint.HasFunction && _drFind.HasFunction &&
        _drFollow.HasAction && _drTolerance.HasAction;

    public string GetCoverageDisabledReason()
    {
        lock (_requestLock)
        {
            if (_disposed) return "导航管理器已释放";
            if (HasNavexCoverage || HasVnavCoverage) return string.Empty;
            return "DR 巡航需要安装并启用 Navex 或支持飞行查询与路径执行接口的国服 vnavmesh";
        }
    }

    /// <summary>Queries the flight space using DR's original horizontal (80m) and vertical (2048m) extents.</summary>
    public bool TryResolveCoveragePoint(Vector3 candidate, out Vector3 destination)
    {
        lock (_requestLock)
        {
            destination = default;
            try
            {
                if (GetCoverageDisabledReason().Length != 0 || !NavigationRules.IsFinite(candidate)) return false;

                if (HasNavexCoverage)
                {
                    if (!_nxReady.InvokeFunc()) return false;
                    if (_nxFlightReady.HasFunction && !_nxFlightReady.InvokeFunc()) return false;
                    var point = _nxFlightNearest.InvokeFunc(candidate, new Vector3(80f, 2048f, 80f));
                    if (point is not { } resolved || !NavigationRules.IsFinite(resolved)) return false;
                    destination = resolved;
                    return true;
                }

                if (!_ready.HasFunction || !_ready.InvokeFunc()) return false;
                var vPoint = _nearestFlightPoint.InvokeFunc(candidate, 80f, 2048f);
                if (vPoint is not { } vResolved || !NavigationRules.IsFinite(vResolved)) return false;
                destination = vResolved;
                return true;
            }
            catch (Exception ex)
            {
                LastMessage = $"无法查询飞行扫描点：{ex.Message}";
                return false;
            }
        }
    }

    public void NotifyStopCommand()
    {
        lock (_requestLock) { if (!OwnsMovement) return; Interrupted = true; StopCurrentRequest(); }
    }

    public bool CoveragePathPending
    {
        get
        {
            lock (_requestLock)
            {
                if (_activeEngine == NavEngine.Navex && _nxDrPlanId != 0)
                {
                    try { return _nxPlanGetInfo.HasFunction && _nxPlanGetInfo.InvokeFunc(_nxDrPlanId).Item1 == NavexStatePlanning; }
                    catch { return false; }
                }
                return _drTask is { IsCompleted: false };
            }
        }
    }

    public string GetIdleProblem()
    {
        lock (_requestLock)
        {
            RefreshAvailability(true);
            return _availability;
        }
    }

    public bool CoverageNavigationReady
    {
        get
        {
            lock (_requestLock)
            {
                try
                {
                    if (GetCoverageDisabledReason().Length != 0) return false;
                    if (HasNavexCoverage)
                        return _nxReady.InvokeFunc() && (!_nxFlightReady.HasFunction || _nxFlightReady.InvokeFunc());
                    return _ready.HasFunction && _ready.InvokeFunc();
                }
                catch { return false; }
            }
        }
    }

    public bool BeginCoveragePath(HuntTrainMob target)
    {
        lock (_requestLock)
        {
            var reason = GetDisabledReason(target);
            if (reason.Length != 0 || GetCoverageDisabledReason().Length != 0 || target.WorldPosition is not { } destination ||
                !NavigationRules.IsFinite(destination))
            { LastMessage = reason.Length > 0 ? reason : "DR 寻路接口或目标不可用"; return false; }

            var from = _objectTable.LocalPlayer!.Position + new Vector3(0, 2, 0);

            if (HasNavexCoverage)
            {
                try
                {
                    ReleaseReadyDrPlanLocked();
                    var planId = _nxPlanCreate.InvokeFunc(from, destination, NavexModeFlight, 2f);
                    if (planId == 0) throw new InvalidOperationException("Navex 未接受飞行规划请求");
                    _activeEngine = NavEngine.Navex;
                    _nxDrPlanId = planId;
                    _movingTo = target; _destination = destination; _requestFly = true; Interrupted = false;
                    _lastStatusCheck = 0;
                    return true;
                }
                catch (Exception ex) { LastMessage = "DR 寻路失败：" + ex.Message; return false; }
            }

            var cancellation = new CancellationTokenSource();
            try
            {
                var task = _drFind.InvokeFunc(from, destination, true, cancellation.Token)
                    ?? throw new InvalidOperationException("vnavmesh 没有返回寻路任务");
                _activeEngine = NavEngine.Vnav;
                _drTask = task;
                _drCancellation = cancellation;
                _pendingStop = () => { cancellation.Cancel(); cancellation.Dispose(); };
                _movingTo = target; _destination = destination; _requestFly = true; Interrupted = false;
                _lastStatusCheck = 0;
                return true;
            }
            catch (Exception ex) { cancellation.Cancel(); cancellation.Dispose(); LastMessage = "DR 寻路失败：" + ex.Message; return false; }
        }
    }

    public List<Vector3>? TakeCoveragePath()
    {
        lock (_requestLock)
        {
            if (_activeEngine == NavEngine.Navex && _nxDrPlanId != 0)
            {
                var planId = _nxDrPlanId;
                try
                {
                    var info = _nxPlanGetInfo.InvokeFunc(planId);
                    if (info.Item1 == NavexStatePlanning) return null;
                    List<Vector3>? result = null;
                    if (info.Item1 == NavexStateReady && info.Item7 is { Count: > 0 } wps)
                    {
                        result = wps.ToList();
                        _nxReadyDrPlanId = planId;
                        _nxReadyDrEndpoint = result[^1];
                    }
                    else
                    {
                        ReleaseNavexPlan(planId);
                    }
                    ClearCurrentRequest();
                    return result;
                }
                catch
                {
                    ReleaseNavexPlan(planId);
                    ClearCurrentRequest();
                    return null;
                }
            }

            if (_drTask is not { IsCompleted: true } task) return null;
            var vResult = task.IsCompletedSuccessfully ? task.Result?.ToList() : null;
            if (task.IsFaulted) _ = task.Exception;
            _drCancellation?.Dispose();
            ClearCurrentRequest();
            return vResult;
        }
    }

    public bool FollowCoveragePath(HuntTrainMob target, List<Vector3> path)
    {
        lock (_requestLock)
        {
            if (GetDisabledReason(target).Length != 0 || path.Count == 0 || path.Any(p => !NavigationRules.IsFinite(p))) return false;

            if (HasNavexCoverage)
            {
                try
                {
                    ulong planId = 0;
                    if (_nxReadyDrPlanId != 0 && Vector3.DistanceSquared(_nxReadyDrEndpoint, path[^1]) <= 1f)
                    {
                        var candidateId = _nxReadyDrPlanId;
                        _nxReadyDrPlanId = 0;
                        if (_nxMoveExecute.InvokeFunc(candidateId))
                            planId = candidateId;
                        else
                            ReleaseNavexPlan(candidateId);
                    }
                    else
                    {
                        ReleaseReadyDrPlanLocked();
                    }

                    if (planId == 0)
                    {
                        planId = _nxMoveTo.InvokeFunc(path[^1], NavexModeFlight, 2f);
                        if (planId == 0) throw new InvalidOperationException("Navex 未能启动飞行路线");
                    }

                    _activeEngine = NavEngine.Navex;
                    _nxMovePlanId = planId;
                    _movingTo = target; _destination = path[^1]; _requestFly = true; Interrupted = false;
                    _lastStatusCheck = 0;
                    return true;
                }
                catch (Exception ex) { StopCurrentRequest(); LastMessage = "DR 路径执行失败：" + ex.Message; return false; }
            }

            try
            {
                _activeEngine = NavEngine.Vnav;
                _drTolerance.InvokeAction(2f);
                _movingTo = target; _destination = path[^1]; _requestFly = true; Interrupted = false;
                _lastStatusCheck = 0;
                _drFollow.InvokeAction(path.ToList(), true);
                return true;
            }
            catch (Exception ex) { StopCurrentRequest(); LastMessage = "DR 路径执行失败：" + ex.Message; return false; }
        }
    }

    /// <summary>Adjusts a flight goal before pathfinding, never individual nodes of a computed route.</summary>
    public Vector3 LiftFlightPoint(Vector3 point, float minClearance)
    {
        lock (_requestLock)
        {
            if (!CanLiftFlightLocked(minClearance)) return point;
            return LiftFlightPointLocked(point, minClearance);
        }
    }

    private bool CanLiftFlightLocked(float minClearance)
    {
        if (_disposed || minClearance <= 0) return false;
        try
        {
            if (HasNavex)
                return _nxFlightNearest.HasFunction && _nxReady.InvokeFunc();
            return _pointOnFloor.HasFunction && _nearestFlightPoint.HasFunction &&
                   _ready.HasFunction && _ready.InvokeFunc();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private Vector3 LiftFlightPointLocked(Vector3 point, float minClearance)
    {
        if (!NavigationRules.IsFinite(point)) return point;
        try
        {
            var useNavex = HasNavex;
            Vector3? floor = useNavex
                ? ResolveNavexFloor(point, 12f)
                : _pointOnFloor.InvokeFunc(point, false, 12f);
            if (floor is not { } ground || !NavigationRules.IsFinite(ground)) return point;

            var desiredY = ground.Y + minClearance;
            if (point.Y >= desiredY) return point;

            Vector3? TryOpenSky(float targetY, float verticalTolerance)
            {
                var probe = new Vector3(point.X, targetY, point.Z);
                var resolved = useNavex
                    ? _nxFlightNearest.InvokeFunc(probe, new Vector3(2.5f, verticalTolerance, 2.5f))
                    : _nearestFlightPoint.InvokeFunc(probe, 2.5f, verticalTolerance);
                if (resolved is not { } safe || !NavigationRules.IsFinite(safe)) return null;
                var dx = safe.X - point.X;
                var dz = safe.Z - point.Z;
                if (dx * dx + dz * dz > 6.25f || MathF.Abs(safe.Y - targetY) > verticalTolerance) return null;
                return safe;
            }

            // Probe the midpoint first so an overhang, bridge or cave roof never lifts a waypoint through solid geometry.
            var midpointY = (point.Y + desiredY) * 0.5f;
            Vector3? midpoint = null;
            if (desiredY - point.Y > 6f)
            {
                midpoint = TryOpenSky(midpointY, 2.5f);
                if (midpoint == null) return point;
            }
            if (TryOpenSky(desiredY, 3f) is { } lifted && lifted.Y > point.Y) return lifted;
            return midpoint is { } partial && partial.Y > point.Y ? partial : point;
        }
        catch (Exception)
        {
            return point;
        }
    }

    public void Stop()
    {
        lock (_requestLock) StopCurrentRequest();
    }

    private void ReleaseNavexPlan(ulong planId)
    {
        if (planId == 0 || !_nxPlanRelease.HasAction) return;
        try { _nxPlanRelease.InvokeAction(planId); } catch { }
    }

    private void ReleaseReadyDrPlanLocked()
    {
        if (_nxReadyDrPlanId == 0) return;
        var id = _nxReadyDrPlanId;
        _nxReadyDrPlanId = 0;
        ReleaseNavexPlan(id);
    }

    private void StopCurrentRequest()
    {
        ReleaseReadyDrPlanLocked();
        if (!OwnsMovement) return;
        var engine = _activeEngine;
        var nxDrId = _nxDrPlanId;
        var nxMoveId = _nxMovePlanId;
        var stopExecutor = _movingTo != null && _drTask == null && nxDrId == 0;
        var cancelPending = _pendingStop;
        ClearCurrentRequest();
        try
        {
            if (engine == NavEngine.Navex)
            {
                if (nxDrId != 0)
                {
                    if (_nxPlanCancel.HasFunction) _nxPlanCancel.InvokeFunc(nxDrId);
                    ReleaseNavexPlan(nxDrId);
                }
                if (stopExecutor || nxMoveId != 0)
                {
                    if (!_nxMoveStop.HasAction) throw new InvalidOperationException("Navex 停止接口不可用");
                    _nxMoveStop.InvokeAction();
                    ReleaseNavexPlan(nxMoveId);
                }
                LastMessage = "已停止本插件发起的寻路和移动";
                return;
            }

            cancelPending?.Invoke();
            if (stopExecutor)
            {
                if (!_stop.HasAction) throw new InvalidOperationException("vnavmesh 停止接口不可用");
                _stop.InvokeAction();
            }
            LastMessage = "已停止本插件发起的寻路和移动";
        }
        catch (Exception ex)
        {
            LastMessage = $"无法确认停止：{ex.Message}";
            PluginLog.Warning(ex, $"Could not stop {engine} movement");
        }
    }

    private void ClearCurrentRequest()
    {
        if (_drTask != null)
            _ = _drTask.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _drTask = null; _drCancellation = null;
        _nxMovePlanId = 0;
        _nxDrPlanId = 0;
        _activeEngine = NavEngine.None;
        _movingTo = null;
        _mountTarget = null;
        _pendingStop = null;
        _lastStatusCheck = 0;
    }

    private void UpdateMount(HuntTrainMob mob)
    {
        var reason = GetContextReason(mob);
        if (reason.Length != 0 || Environment.TickCount64 >= _mountDeadline)
        {
            Interrupted = true;
            ClearCurrentRequest();
            LastMessage = reason.Length != 0 ? reason : "等待坐骑超时，请确认角色可以骑乘";
            return;
        }

        if (_isFlying() || _canTakeOff())
        {
            ClearCurrentRequest();
            Interrupted = !TryMoveTo(mob, fly: true);
            return;
        }

        if (Environment.TickCount64 < _nextMountRequest) return;
        if (HasNavex)
        {
            if (_nxCurrentPlanId.InvokeFunc() != 0) return;
        }
        else if (HasVnav)
        {
            if (_pathfinding.InvokeFunc() || _running.InvokeFunc() ||
                _movementAllowed.HasFunction && !_movementAllowed.InvokeFunc()) return;
        }
        _nextMountRequest = Environment.TickCount64 + 1000;
        _requestMount?.Invoke();
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        lock (_requestLock)
        {
            if (_disposed) return;
            if (_mountTarget is { } mountTarget)
            {
                try { UpdateMount(mountTarget); }
                catch (Exception ex)
                {
                    Interrupted = true;
                    ClearCurrentRequest();
                    LastMessage = $"坐骑准备失败：{ex.Message}";
                    PluginLog.Warning(ex, "Could not prepare mount for hunt movement");
                }
                return;
            }
            if (_movingTo == null) return;
            if (GetContextReason(_movingTo).Length != 0)
            {
                Interrupted = true;
                StopCurrentRequest();
                return;
            }
            try
            {
                if (_activeEngine == NavEngine.Navex)
                {
                    if (_nxDrPlanId != 0) return;
                    var planId = _nxMovePlanId;
                    var info = _nxPlanGetInfo.InvokeFunc(planId);
                    var state = info.Item1;
                    if (state is NavexStatePlanning or NavexStateMoving or NavexStatePaused &&
                        _nxCurrentPlanId.InvokeFunc() == planId)
                        return;

                    if (state == NavexStateArrived)
                    {
                        Interrupted = false;
                        ReleaseNavexPlan(planId);
                        ClearCurrentRequest();
                        LastMessage = "已到达目标点位";
                        return;
                    }

                    var deltaNx = _objectTable.LocalPlayer!.Position - _destination;
                    if (!_requestFly) deltaNx.Y = 0;
                    Interrupted = state == NavexStateUserCanceled || deltaNx.LengthSquared() > 25;
                    ReleaseNavexPlan(planId);
                    ClearCurrentRequest();
                    LastMessage = Interrupted ? "Navex 已停止或取消移动；本插件不会自动重启路线" : "已到达目标点位";
                    return;
                }

                if (_drTask != null) return;
                if (_pathfinding.InvokeFunc() || _running.InvokeFunc()) return;
                var delta = _objectTable.LocalPlayer!.Position - _destination;
                if (!_requestFly) delta.Y = 0;
                // Completion reporting only; never override native movement preferences.
                Interrupted = delta.LengthSquared() > 25;
                ClearCurrentRequest();
                LastMessage = Interrupted ? "vnavmesh 已停止或取消移动；本插件不会自动重启路线" : "已到达目标点位";
            }
            catch (Exception)
            {
                Interrupted = true;
                StopCurrentRequest();
            }
        }
    }

    public void Dispose()
    {
        lock (_requestLock)
        {
            if (_disposed) return;
            _disposed = true;
            _framework.Update -= OnFrameworkUpdate;
            StopCurrentRequest();
        }
    }
}
