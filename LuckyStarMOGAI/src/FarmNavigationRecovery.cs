using System;
using System.Numerics;

namespace LuckyStar;

internal enum NavigationStep { Travelling, Recovering, Failed, Cancelled }

/// <summary>Tracks one submitted path. The caller still owns arrival, target changes and stopping.</summary>
internal sealed class FarmNavigationRecovery(IFarmHost host)
{
    private const long StallMs = 5000;
    private const int MaxAttempts = 2;
    private bool active, fly, sawRunning, pending;
    private Vector3 destination, lastPosition, detourStart, detour;
    private long submittedAt, progressAt, nextProbeAt;
    private int attempts, probes;
    private NavigationStep step;

    public bool Adjusting => step == NavigationStep.Recovering;
    public string State { get; private set; } = "";
    public object Diagnostics => new
    {
        Active = active, Adjusting, Attempts = attempts, Probes = probes, State,
        Destination = new { destination.X, destination.Y, destination.Z },
        Detour = new { detour.X, detour.Y, detour.Z }
    };

    public void Begin(Vector3 from, Vector3 destination, bool fly, long now)
    {
        Reset();
        active = true;
        this.destination = destination;
        this.fly = fly;
        lastPosition = from;
        submittedAt = progressAt = now;
    }

    public void Reset()
    {
        active = fly = sawRunning = pending = false;
        destination = lastPosition = detourStart = detour = default;
        attempts = probes = 0;
        nextProbeAt = 0;
        step = NavigationStep.Travelling;
        State = "";
    }

    public void Suspend(long now) => submittedAt = progressAt = now;

    public NavigationStep Tick(FarmContext c, long now)
    {
        if (!active) return step;
        if (!FarmSession.Finite(c.Position) || !FarmSession.Finite(destination) || !FarmSession.Finite(lastPosition))
            return Finish(NavigationStep.Failed, "导航坐标无效");
        if (!c.Ready || c.Busy || c.Dead || c.Loading || !c.LoggedIn || c.Casting ||
            !host.MovementAllowed || !host.NavigationReady)
        {
            Suspend(now);
            return step;
        }

        var running = host.PathRunning;
        if (!running && host.NavigationBusy)
        {
            // A new calculation after our path started may belong to another navigator.
            if (sawRunning) return Finish(NavigationStep.Cancelled, "导航任务已切换");
            if (now - submittedAt >= 30000) return Finish(NavigationStep.Failed, "等待导航算路超时");
            pending = true;
            return step;
        }

        // Native navigation can finish between ticks. Only an actual short move
        // to the verified detour endpoint permits resuming an already idle path.
        if (Adjusting && Vector3.DistanceSquared(c.Position, detourStart) >= 1 &&
            Vector3.DistanceSquared(c.Position, detour) <= (running ? 1.2f * 1.2f : .8f * .8f))
            return ReplaceRoute(c.Position, destination, false, running, now);

        if (Adjusting && running && (Vector3.DistanceSquared(c.Position, detourStart) > 25 || now - submittedAt > 10000))
            return Finish(NavigationStep.Failed, "微调绕行超出范围，已停止寻路");

        if (!running)
        {
            if (sawRunning || now - submittedAt >= 1500)
                return Finish(NavigationStep.Cancelled, host.LastNavigationTermination ?? "寻路已停止或未找到路线");
            return step;
        }
        sawRunning = true;
        if (pending || Vector3.DistanceSquared(c.Position, lastPosition) >= 1)
        {
            pending = false;
            lastPosition = c.Position;
            progressAt = now;
        }
        var stagnant = now - progressAt;
        if (stagnant < StallMs || now < nextProbeAt) return step;
        if (stagnant >= 30000 || attempts >= MaxAttempts)
            return Finish(NavigationStep.Failed, "导航持续停滞，请检查路线");
        if (probes >= MaxAttempts) return step;

        var forward = destination - c.Position;
        var side = new Vector3(-forward.Z, 0, forward.X);
        side = side.LengthSquared() > .01f ? Vector3.Normalize(side) : Vector3.UnitX;
        var candidate = c.Position + side * (probes == 0 ? 2.5f : -2.5f);
        if (fly) candidate.Y += 1;
        probes++;
        nextProbeAt = now + StallMs;
        var projected = host.NavigationPoint(candidate, fly);
        if (projected is not { } point || !FarmSession.Finite(point) ||
            Vector3.DistanceSquared(candidate, point) > 1.5f * 1.5f ||
            Vector3.Distance(c.Position, point) is < 1.8f or > 3.8f ||
            Math.Abs(c.Position.Y - point.Y) > (fly ? 2 : 1))
        {
            host.ReportNavigation("附近没有合适的微调点，保留当前路线");
            return step;
        }
        return ReplaceRoute(c.Position, point, true, true, now);
    }

    private NavigationStep ReplaceRoute(Vector3 from, Vector3 point, bool offset, bool running, long now)
    {
        if (!host.MovementAllowed || !host.NavigationReady || host.PathRunning != running)
            return Finish(NavigationStep.Cancelled, "导航状态已变化，取消路线微调");
        if (running) host.StopMovement();
        if (host.NavigationBusy || !host.MovementAllowed || !host.NavigationReady)
            return Finish(NavigationStep.Cancelled, "导航已暂停或已有其他任务");
        if (!host.Move(point, fly))
            return host.NavigationBusy
                ? Finish(NavigationStep.Cancelled, "已有其他导航任务")
                : Finish(NavigationStep.Failed, "微调路线提交失败");

        if (offset)
        {
            attempts++;
            detourStart = from;
            detour = point;
        }
        sawRunning = host.PathRunning;
        pending = !sawRunning && host.NavigationBusy;
        lastPosition = from;
        submittedAt = progressAt = now;
        step = offset ? NavigationStep.Recovering : NavigationStep.Travelling;
        State = offset ? $"导航受阻，正在微调位置（{attempts}/{MaxAttempts}）" : "已调整位置，继续原路线";
        host.ReportNavigation($"{State}，原目标 {destination}，绕行点 {detour}");
        return step;
    }

    private NavigationStep Finish(NavigationStep result, string message)
    {
        active = false;
        step = result;
        State = message;
        host.ReportNavigation($"{State}，原目标 {destination}，已尝试 {attempts} 次");
        return step;
    }
}
