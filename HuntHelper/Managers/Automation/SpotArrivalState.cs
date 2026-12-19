using System;
using System.Numerics;

namespace HuntHelper.Managers.Automation;

public enum SpotArrivalPhase
{
    Idle,
    WaitingForZone,
    WaitingForNavMesh,
    MovingToSpot,
    Landing,
}

public enum SpotArrivalCommand
{
    None,
    ResolveAndMove,
    RetryLowerFlight,
    RequestDismount,
}

public readonly record struct SpotArrivalContext(
    bool LoggedIn,
    bool AreaReady,
    bool VisitingWorld,
    bool InCombat,
    bool Dead,
    bool Casting,
    bool InFlight,
    bool Mounted,
    uint CurrentWorld,
    uint CurrentTerritory,
    uint CurrentMap,
    Vector3 PlayerPosition,
    bool CrystalTravelBusy,
    string CrystalTravelStatus,
    bool NavOwnsMovement,
    bool NavInterrupted,
    string NavMessage);

/// <summary>
/// Pure state machine orchestrating cross-world crystal teleport -> wait for zone &amp; navmesh ->
/// auto-mount flight to exact 3D ground coordinate -> touch down / dismount landing.
/// </summary>
public sealed class SpotArrivalState
{
    public const long ZoneTravelTimeoutMs = 600_000;
    public const long CrystalIdleGraceMs = 4_500;
    public const long NavReadyTimeoutMs = 25_000;
    public const long LandingRetryIntervalMs = 650;
    public const int MaxDismountAttempts = 5;

    public SpotArrivalPhase Phase { get; private set; } = SpotArrivalPhase.Idle;
    public bool Active => Phase != SpotArrivalPhase.Idle;
    public string Status { get; private set; } = string.Empty;

    public uint TargetWorldId { get; private set; }
    public uint TargetTerritoryId { get; private set; }
    public uint TargetMapId { get; private set; }
    public Vector2 TargetMapCoord { get; private set; }
    public string TargetLabel { get; private set; } = string.Empty;
    public Vector3? ResolvedFloor { get; private set; }

    private long _phaseStartedAt;
    private long _crystalStoppedAt;
    private long _nextAttemptAt;
    private int _dismountAttempts;
    private bool _retriedLowerFlight;

    public void Begin(uint targetWorldId, uint territoryId, uint mapId, Vector2 mapCoord, string label, bool needTeleport, long now)
    {
        TargetWorldId = targetWorldId;
        TargetTerritoryId = territoryId;
        TargetMapId = mapId;
        TargetMapCoord = mapCoord;
        TargetLabel = label;
        ResolvedFloor = null;
        _phaseStartedAt = now;
        _crystalStoppedAt = 0;
        _nextAttemptAt = 0;
        _dismountAttempts = 0;
        _retriedLowerFlight = false;

        if (needTeleport)
        {
            Phase = SpotArrivalPhase.WaitingForZone;
            Status = $"正在传送至 {label} 最近水晶…";
        }
        else
        {
            Phase = SpotArrivalPhase.WaitingForNavMesh;
            Status = $"正在解析 {label} ({mapCoord.X:0.00}, {mapCoord.Y:0.00}) 地面高度…";
        }
    }

    public void NotifyMoveStarted(Vector3 floorPosition, long now)
    {
        if (Phase is not (SpotArrivalPhase.WaitingForNavMesh or SpotArrivalPhase.Landing)) return;
        ResolvedFloor = floorPosition;
        Phase = SpotArrivalPhase.MovingToSpot;
        _phaseStartedAt = now;
        Status = $"正在自动飞往 {TargetLabel} ({TargetMapCoord.X:0.00}, {TargetMapCoord.Y:0.00})…";
    }

    public void NotifyLowerFlightRetried(long now)
    {
        _retriedLowerFlight = true;
        Phase = SpotArrivalPhase.MovingToSpot;
        _phaseStartedAt = now;
        Status = $"正在调整高度贴近地面：{TargetLabel}…";
    }

    public void Cancel(string reason)
    {
        Phase = SpotArrivalPhase.Idle;
        ResolvedFloor = null;
        Status = reason;
    }

    /// <summary>
    /// Guard against accidentally clicking "前往" on a server in another physical data center,
    /// which would otherwise hang waiting for cross-DC travel instead of fast-failing cleanly.
    /// </summary>
    public static bool TryCheckSameDataCenterForSpot(
        string currentWorldName, string currentDcName,
        string targetWorldName, string targetDcName,
        out string error)
    {
        error = string.Empty;
        var curDc = !string.IsNullOrWhiteSpace(currentDcName)
            ? currentDcName.Trim()
            : AfkSpotClient.ResolveDataCenter(currentWorldName);
        var dstDc = !string.IsNullOrWhiteSpace(targetDcName)
            ? targetDcName.Trim()
            : AfkSpotClient.ResolveDataCenter(targetWorldName);
        if (curDc.Length > 0 && dstDc.Length > 0 && !string.Equals(curDc, dstDc, StringComparison.Ordinal))
        {
            error = $"目标服务器「{targetWorldName}（{dstDc}）」不在当前大区（{curDc}），请先跨大区后再点前往";
            return false;
        }
        return true;
    }

    public SpotArrivalCommand Step(SpotArrivalContext ctx, long now)
    {
        if (!Active) return SpotArrivalCommand.None;
        if (!ctx.LoggedIn || ctx.Dead)
        {
            Cancel(ctx.Dead ? "角色已死亡，已停止前往点位" : "角色已登出，已停止前往点位");
            return SpotArrivalCommand.None;
        }

        switch (Phase)
        {
            case SpotArrivalPhase.WaitingForZone:
                return StepWaitingForZone(ctx, now);
            case SpotArrivalPhase.WaitingForNavMesh:
                return StepWaitingForNavMesh(ctx, now);
            case SpotArrivalPhase.MovingToSpot:
                return StepMovingToSpot(ctx, now);
            case SpotArrivalPhase.Landing:
                return StepLanding(ctx, now);
            default:
                return SpotArrivalCommand.None;
        }
    }

    private SpotArrivalCommand StepWaitingForZone(SpotArrivalContext ctx, long now)
    {
        if (now - _phaseStartedAt > ZoneTravelTimeoutMs)
        {
            Cancel($"等待抵达 {TargetLabel} 超时，已取消自动飞行");
            return SpotArrivalCommand.None;
        }

        var arrived = ctx.AreaReady && !ctx.VisitingWorld && !ctx.Casting &&
                      ctx.CurrentWorld == TargetWorldId &&
                      ctx.CurrentTerritory == TargetTerritoryId &&
                      ctx.CurrentMap == TargetMapId;

        if (!ctx.CrystalTravelBusy && arrived)
        {
            Phase = SpotArrivalPhase.WaitingForNavMesh;
            _phaseStartedAt = now;
            _nextAttemptAt = 0;
            Status = $"已到达目标地图，正在准备飞往 {TargetLabel} ({TargetMapCoord.X:0.00}, {TargetMapCoord.Y:0.00})…";
            return SpotArrivalCommand.None;
        }

        if (ctx.CrystalTravelBusy)
        {
            _crystalStoppedAt = 0;
            if (!string.IsNullOrWhiteSpace(ctx.CrystalTravelStatus))
                Status = $"{ctx.CrystalTravelStatus}（到达后自动飞往点位并落地）";
            return SpotArrivalCommand.None;
        }

        // Crystal travel finished or was cancelled; give a brief grace period for teleport cast/loading screen.
        if (ctx.Casting || ctx.VisitingWorld || !ctx.AreaReady)
        {
            _crystalStoppedAt = 0;
            Status = $"正在传送加载至 {TargetLabel}…";
            return SpotArrivalCommand.None;
        }

        if (_crystalStoppedAt == 0) _crystalStoppedAt = now;
        if (now - _crystalStoppedAt >= CrystalIdleGraceMs)
        {
            var reason = string.IsNullOrWhiteSpace(ctx.CrystalTravelStatus)
                ? $"未能抵达 {TargetLabel}，已取消自动飞行"
                : $"传送未完成（{ctx.CrystalTravelStatus}），已取消自动飞行";
            Cancel(reason);
        }
        return SpotArrivalCommand.None;
    }

    private SpotArrivalCommand StepWaitingForNavMesh(SpotArrivalContext ctx, long now)
    {
        if (ctx.CurrentWorld != TargetWorldId || ctx.CurrentTerritory != TargetTerritoryId || ctx.CurrentMap != TargetMapId)
        {
            Cancel("所在服务器或地图已变更，已取消前往点位");
            return SpotArrivalCommand.None;
        }
        if (ctx.InCombat)
        {
            Cancel("角色进入战斗，已取消前往点位");
            return SpotArrivalCommand.None;
        }
        if (now - _phaseStartedAt > NavReadyTimeoutMs)
        {
            Cancel($"等待 {TargetLabel} 导航网格就绪超时，请确认 Navex 或 vnavmesh 已加载");
            return SpotArrivalCommand.None;
        }
        if (!ctx.AreaReady || ctx.Casting || now < _nextAttemptAt)
            return SpotArrivalCommand.None;

        _nextAttemptAt = now + 400;
        return SpotArrivalCommand.ResolveAndMove;
    }

    private SpotArrivalCommand StepMovingToSpot(SpotArrivalContext ctx, long now)
    {
        if (ctx.CurrentWorld != TargetWorldId || ctx.CurrentTerritory != TargetTerritoryId || ctx.CurrentMap != TargetMapId)
        {
            Cancel("所在服务器或地图已变更，已停止前往点位");
            return SpotArrivalCommand.None;
        }
        if (ctx.InCombat)
        {
            Cancel("角色进入战斗，已停止前往点位");
            return SpotArrivalCommand.None;
        }
        if (ctx.NavOwnsMovement)
        {
            if (!string.IsNullOrWhiteSpace(ctx.NavMessage))
                Status = ctx.NavMessage;
            return SpotArrivalCommand.None;
        }

        if (ctx.NavInterrupted)
        {
            Cancel(string.IsNullOrWhiteSpace(ctx.NavMessage) ? "已停止前往点位" : ctx.NavMessage);
            return SpotArrivalCommand.None;
        }

        // Flight/navigation completed cleanly! Verify touch-down.
        if (!ctx.InFlight)
        {
            FinishSuccess();
            return SpotArrivalCommand.None;
        }

        Phase = SpotArrivalPhase.Landing;
        _phaseStartedAt = now;
        _nextAttemptAt = now;
        _dismountAttempts = 0;
        Status = $"已飞抵 {TargetLabel}，正在落地…";
        return SpotArrivalCommand.None;
    }

    private SpotArrivalCommand StepLanding(SpotArrivalContext ctx, long now)
    {
        if (ctx.CurrentWorld != TargetWorldId || ctx.CurrentTerritory != TargetTerritoryId || ctx.CurrentMap != TargetMapId)
        {
            Cancel("所在地图已变更，已结束落地");
            return SpotArrivalCommand.None;
        }
        if (!ctx.InFlight)
        {
            FinishSuccess();
            return SpotArrivalCommand.None;
        }
        if (ctx.InCombat)
        {
            Cancel("角色进入战斗，已停止自动落地");
            return SpotArrivalCommand.None;
        }
        if (now < _nextAttemptAt) return SpotArrivalCommand.None;

        // If hovering significantly above the resolved ground point, issue one final lower-altitude descent.
        if (!_retriedLowerFlight && ResolvedFloor is { } floor && ctx.PlayerPosition.Y - floor.Y > 3.2f)
        {
            _nextAttemptAt = now + LandingRetryIntervalMs;
            return SpotArrivalCommand.RetryLowerFlight;
        }

        if (_dismountAttempts >= MaxDismountAttempts)
        {
            Cancel($"已飞抵 {TargetLabel} ({TargetMapCoord.X:0.00}, {TargetMapCoord.Y:0.00}) 上方，当前地形无法自动下坐骑，请微调后手动落地");
            return SpotArrivalCommand.None;
        }

        _dismountAttempts++;
        _nextAttemptAt = now + LandingRetryIntervalMs;
        Status = $"已飞抵 {TargetLabel}，正在着陆下坐骑…";
        return SpotArrivalCommand.RequestDismount;
    }

    private void FinishSuccess()
    {
        Phase = SpotArrivalPhase.Idle;
        ResolvedFloor = null;
        Status = $"已抵达并落地：{TargetLabel} ({TargetMapCoord.X:0.00}, {TargetMapCoord.Y:0.00})";
    }
}
