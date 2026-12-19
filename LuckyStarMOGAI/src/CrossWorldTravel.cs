// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using System;

namespace LuckyStar;

public enum TravelStage
{
    Idle,
    WaitingWorldTravel,
    TeleportingToMap,
    Arrived,
    Failed,
    Canceled
}

public readonly record struct TravelRequest(
    int FarmIndex,
    string TargetWorld,
    string TargetDc,
    uint TargetTerritory,
    string TerritoryName,
    string MobName,
    bool IsCrossDc);

public readonly record struct TravelObservation(
    bool LoggedIn,
    bool Ready,
    bool Loading,
    bool Busy,
    bool Dead,
    bool Combat,
    bool Casting,
    bool BoundByDuty,
    bool LifestreamBusy,
    string CurrentWorld,
    uint CurrentTerritory);

public readonly record struct TravelDispatchResult(bool Accepted, bool UsedLifestream, string Message);

internal interface ICrossWorldTravelGateway
{
    bool HasLifestream { get; }
    bool HasDailyRoutinesWorldTravel { get; }
    bool IsLifestreamBusy();
    TravelDispatchResult DispatchWorldTravel(string targetWorld, bool isCrossDc);
    void AbortLifestream();
    string? TryNativeTeleport(uint territory);
}

/// <summary>
/// Pure deterministic state machine for one-click cross-world / cross-DC travel + arrival map teleport.
/// Handles same-world direct teleport, same-DC world travel, and cross-DC travel (surviving logout transitions).
/// </summary>
internal sealed class CrossWorldTravelSession(ICrossWorldTravelGateway gateway)
{
    public const long SameDcTravelTimeoutMs = 150_000;
    public const long CrossDcTravelTimeoutMs = 360_000;
    public const long MapTeleportTimeoutMs = 90_000;
    public const long WorldSettleMs = 1_200;
    public const long ArrivalSettleMs = 500;
    public const long TeleportRetryIntervalMs = 1_500;
    public const int MaxTeleportAttempts = 4;

    private TravelRequest? request;
    private bool usedLifestream;
    private long stageStartedAt;
    private long? worldSettledSince;
    private long? arrivalSettledSince;
    private long nextTeleportAttemptAt;
    private int teleportAttempts;
    private uint teleportFromTerritory;
    private bool sawMapTransition;

    public TravelStage Stage { get; private set; } = TravelStage.Idle;
    public TravelRequest? CurrentRequest => request;
    public string State { get; private set; } = "";
    public bool IsActive => Stage is TravelStage.WaitingWorldTravel or TravelStage.TeleportingToMap;

    public bool Start(TravelRequest req, TravelObservation obs, long now, out string message)
    {
        if (IsActive)
        {
            message = "已有正在进行的前往任务，请先取消后再发起新的前往";
            return false;
        }
        if (!obs.LoggedIn || !obs.Ready || obs.Loading)
        {
            message = "请等待角色和地图加载完成后再前往";
            return false;
        }
        if (obs.Dead || obs.Combat || obs.Casting || obs.Busy || obs.BoundByDuty)
        {
            message = "请先确保角色存活、脱战、不在副本中且未读条或过场";
            return false;
        }
        if (string.IsNullOrWhiteSpace(req.TargetWorld) || req.TargetTerritory == 0)
        {
            message = "目标服务器或地图无效";
            return false;
        }

        var alreadySameWorld = string.Equals(obs.CurrentWorld, req.TargetWorld, StringComparison.Ordinal);
        if (alreadySameWorld && obs.CurrentTerritory == req.TargetTerritory)
        {
            request = null;
            Stage = TravelStage.Arrived;
            State = $"已在目标位置：{req.TargetWorld} · {req.TerritoryName}";
            message = State;
            return true;
        }

        ResetInternal();
        request = req;
        stageStartedAt = now;

        if (alreadySameWorld)
        {
            Stage = TravelStage.TeleportingToMap;
            State = $"本服直传：{req.TerritoryName}（{req.MobName}）";
            nextTeleportAttemptAt = now;
            var immediateErr = TryIssueTeleport(obs, now);
            if (immediateErr != null && teleportAttempts >= MaxTeleportAttempts)
            {
                Fail(immediateErr);
                message = State;
                return false;
            }
            message = State;
            return true;
        }

        // Cross-world or Cross-DC travel required
        if (obs.LifestreamBusy)
        {
            request = null;
            message = "Lifestream 正在执行其他移动/跨服任务，请稍候或先中止 Lifestream";
            return false;
        }

        var dispatch = gateway.DispatchWorldTravel(req.TargetWorld, req.IsCrossDc);
        if (!dispatch.Accepted)
        {
            request = null;
            message = dispatch.Message;
            return false;
        }

        usedLifestream = dispatch.UsedLifestream;
        Stage = TravelStage.WaitingWorldTravel;
        State = req.IsCrossDc
            ? $"正在跨大区前往「{req.TargetWorld}」，落地后自动传送至 {req.TerritoryName}"
            : $"正在跨服前往「{req.TargetWorld}」，落地后自动传送至 {req.TerritoryName}";
        message = dispatch.Message.Length > 0 ? dispatch.Message : State;
        return true;
    }

    public void Cancel(string reason = "已取消自动前往")
    {
        if (!IsActive) return;
        if (usedLifestream)
        {
            try { gateway.AbortLifestream(); }
            catch { }
        }
        Stage = TravelStage.Canceled;
        State = reason;
        usedLifestream = false;
        request = null;
    }

    public TravelStage Tick(TravelObservation obs, long now)
    {
        if (!IsActive || request is not { } req) return Stage;

        if (obs.LoggedIn && obs.Ready && !obs.Loading)
        {
            if (obs.Dead) return Fail("角色已死亡，已取消自动前往");
            if (obs.BoundByDuty) return Fail("已进入副本区域，已取消自动前往");
        }

        if (Stage == TravelStage.WaitingWorldTravel)
            return TickWorldTravel(req, obs, now);

        return TickMapTeleport(req, obs, now);
    }

    private TravelStage TickWorldTravel(TravelRequest req, TravelObservation obs, long now)
    {
        var timeoutMs = req.IsCrossDc ? CrossDcTravelTimeoutMs : SameDcTravelTimeoutMs;
        var elapsed = Math.Max(0, now - stageStartedAt);
        if (elapsed >= timeoutMs)
            return Fail($"跨服前往「{req.TargetWorld}」超时，已停止后续自动传送");

        var secs = elapsed / 1000;
        var prefix = req.IsCrossDc ? "跨大区" : "跨服";

        // Cross-DC travel intentionally logs out through the title/character select screen.
        if (!obs.LoggedIn || !obs.Ready || obs.Loading)
        {
            worldSettledSince = null;
            State = $"正在{prefix}前往「{req.TargetWorld}」（过图/切区中 · {secs}s）";
            return Stage;
        }

        if (!string.Equals(obs.CurrentWorld, req.TargetWorld, StringComparison.Ordinal))
        {
            worldSettledSince = null;
            State = $"正在{prefix}前往「{req.TargetWorld}」（当前：{obs.CurrentWorld} · {secs}s）";
            return Stage;
        }

        if (obs.LifestreamBusy || obs.Busy || obs.Casting || obs.Combat)
        {
            worldSettledSince = null;
            State = $"已到达「{req.TargetWorld}」，等待角色与跨服流程就绪（{secs}s）";
            return Stage;
        }

        worldSettledSince ??= now;
        if (now - worldSettledSince.Value < WorldSettleMs)
        {
            State = $"已落地「{req.TargetWorld}」，准备自动传送至 {req.TerritoryName}";
            return Stage;
        }

        if (obs.CurrentTerritory == req.TargetTerritory)
        {
            Stage = TravelStage.Arrived;
            State = $"已到达「{req.TargetWorld} · {req.TerritoryName}」（{req.MobName}）";
            request = null;
            usedLifestream = false;
            return Stage;
        }

        // Transition to map teleport stage
        Stage = TravelStage.TeleportingToMap;
        stageStartedAt = now;
        nextTeleportAttemptAt = now;
        teleportAttempts = 0;
        teleportFromTerritory = 0;
        sawMapTransition = false;
        arrivalSettledSince = null;
        usedLifestream = false;
        State = $"已落地「{req.TargetWorld}」，正在自动传送至 {req.TerritoryName}";
        return TickMapTeleport(req, obs, now);
    }

    private TravelStage TickMapTeleport(TravelRequest req, TravelObservation obs, long now)
    {
        var elapsed = Math.Max(0, now - stageStartedAt);
        if (elapsed >= MapTeleportTimeoutMs)
            return Fail($"传送至「{req.TerritoryName}」超时（90 秒未确认落地）");

        if (!obs.LoggedIn && !obs.Loading)
            return Fail("角色已登出，已取消自动传送");

        if (obs.Loading || !obs.Ready)
        {
            if (teleportFromTerritory != 0) sawMapTransition = true;
            arrivalSettledSince = null;
            return Stage;
        }

        if (!string.Equals(obs.CurrentWorld, req.TargetWorld, StringComparison.Ordinal))
            return Fail($"当前服务器已变更为「{obs.CurrentWorld}」，已取消自动传送");

        if (obs.CurrentTerritory == req.TargetTerritory && (teleportFromTerritory == 0 || sawMapTransition || teleportFromTerritory != req.TargetTerritory))
        {
            if (obs.Busy || obs.Casting)
            {
                arrivalSettledSince = null;
                return Stage;
            }
            arrivalSettledSince ??= now;
            if (now - arrivalSettledSince.Value >= ArrivalSettleMs)
            {
                Stage = TravelStage.Arrived;
                State = $"已到达「{req.TargetWorld} · {req.TerritoryName}」（{req.MobName}）";
                request = null;
                return Stage;
            }
            return Stage;
        }

        arrivalSettledSince = null;

        // Already casting teleport or waiting for zone transition
        if (obs.Casting)
        {
            State = $"正在咏唱传送至「{req.TargetWorld} · {req.TerritoryName}」...";
            return Stage;
        }
        if (obs.Combat || obs.Busy)
        {
            State = $"等待脱战/退出忙碌后传送至 {req.TerritoryName}";
            return Stage;
        }

        // If we already issued a teleport and haven't zoned yet, give it a brief window before retrying
        if (teleportFromTerritory != 0 && !sawMapTransition && now < nextTeleportAttemptAt)
            return Stage;

        if (now < nextTeleportAttemptAt) return Stage;

        if (teleportAttempts >= MaxTeleportAttempts)
            return Fail($"未能传送至「{req.TerritoryName}」，请检查目标水晶是否解锁或角色状态");

        var err = TryIssueTeleport(obs, now);
        if (err != null && teleportAttempts >= MaxTeleportAttempts)
            return Fail(err);

        return Stage;
    }

    private string? TryIssueTeleport(TravelObservation obs, long now)
    {
        if (request is not { } req) return "无目标";
        teleportAttempts++;
        var err = gateway.TryNativeTeleport(req.TargetTerritory);
        if (err == null)
        {
            teleportFromTerritory = obs.CurrentTerritory;
            sawMapTransition = false;
            // Allow enough time for normal teleport cast (4.5s) + brief network latency before considering retry.
            nextTeleportAttemptAt = now + 7_000;
            State = $"正在传送至「{req.TargetWorld} · {req.TerritoryName}」（{req.MobName}）";
            return null;
        }
        // Fatal missing crystal error should not waste retries
        if (err.Contains("未解锁", StringComparison.Ordinal) || err.Contains("没有已解锁", StringComparison.Ordinal))
        {
            teleportAttempts = MaxTeleportAttempts;
            return err;
        }
        nextTeleportAttemptAt = now + TeleportRetryIntervalMs;
        State = $"等待传送就绪（{teleportAttempts}/{MaxTeleportAttempts}）：{err}";
        return err;
    }

    private TravelStage Fail(string reason)
    {
        Stage = TravelStage.Failed;
        State = reason;
        usedLifestream = false;
        request = null;
        return Stage;
    }

    private void ResetInternal()
    {
        request = null;
        usedLifestream = false;
        stageStartedAt = 0;
        worldSettledSince = null;
        arrivalSettledSince = null;
        nextTeleportAttemptAt = 0;
        teleportAttempts = 0;
        teleportFromTerritory = 0;
        sawMapTransition = false;
    }
}
