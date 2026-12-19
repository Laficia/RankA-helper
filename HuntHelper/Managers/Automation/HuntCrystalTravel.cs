using System;
using HuntHelper.Managers.Hunts.Models;

namespace HuntHelper.Managers.Automation;

internal readonly record struct CombatTravelOrigin(ulong Character, uint World, uint Territory, uint Instance);

internal sealed class HuntCrystalTravel(Func<IPatrolWorldTravel> selectedProvider, Func<uint, bool> teleport)
{
    private sealed record Request(HuntTrainWorld World, uint Crystal, long Deadline,
        IPatrolWorldTravel Provider, Func<uint, bool> Dispatch, HuntTrainMob? Record);
    private sealed record CombatRequest(CombatTravelOrigin Origin, HuntTrainMob Record, HuntTrainWorld World,
        uint Crystal, long Deadline, Func<uint, bool> Dispatch);
    private Request? pending;
    private CombatRequest? queued;
    private long? idleSince;
    private int dispatchRetries;
    private long nextDispatchAt;

    public bool Busy => pending != null || queued != null;
    public HuntTrainMob? QueuedRecord => queued?.Record;
    public HuntTrainMob? ActiveRecord => queued?.Record ?? pending?.Record;
    public string Status { get; private set; } = string.Empty;

    public bool Queue(CombatTravelOrigin origin, HuntTrainMob record, HuntTrainWorld world, uint crystal,
        Func<uint, bool> dispatch, long now)
    {
        if (pending != null || origin.Character == 0 || origin.World == 0 || origin.Territory == 0 ||
            record.Dead || record.WorldID == 0 || record.WorldID != world.WorldID || crystal == 0) return false;
        // Only the last explicit selection survives. Nothing is dispatched in combat.
        queued = new(origin, record, world, crystal, now + 600_000, dispatch);
        Status = $"已预存「{world.WorldName} · {record.Name}」，脱战后传送";
        return true;
    }

    public void TickCombat(CombatTravelOrigin origin, bool valid, bool canDispatch, long now)
    {
        if (queued is not { } request) return;
        if (origin != request.Origin || !valid || request.Record.Dead || now >= request.Deadline)
        {
            Cancel(now >= request.Deadline ? "预存传送已超时" : "角色状态、地图或记录已变更，已取消预存传送");
            return;
        }
        if (!canDispatch) return;

        queued = null;
        if (origin.World == request.World.WorldID)
            Send(request.Crystal, request.World.WorldName, request.Dispatch);
        else
            Begin(request.World, request.Crystal, now, request.Record, request.Dispatch);
    }

    public bool Begin(HuntTrainWorld world, uint crystal, long now, HuntTrainMob? record = null,
        Func<uint, bool>? dispatch = null)
    {
        if (Busy || crystal == 0) return false;
        var provider = selectedProvider();
        if (!provider.Change(world, out var error))
        {
            Status = error;
            return false;
        }

        idleSince = null;
        dispatchRetries = 0;
        nextDispatchAt = 0;
        pending = new(world, crystal, now + 600_000, provider, dispatch ?? teleport, record);
        Status = $"{provider.Name} 正在前往「{world.WorldName}」，到服后传送水晶";
        return true;
    }

    public bool Send(uint crystal, string worldName, Func<uint, bool>? dispatch = null)
    {
        if (Busy || crystal == 0) return false;
        var sent = (dispatch ?? teleport)(crystal);
        Status = sent ? $"已发起「{worldName}」的水晶传送" : "水晶传送未能发起，请检查水晶解锁与角色状态";
        return sent;
    }

    public void Tick(uint currentWorld, bool ready, bool canTeleport, long now)
    {
        if (pending is not { } request) return;
        if (request.Provider != selectedProvider() || request.Record?.Dead == true)
        {
            CancelContinuation();
            return;
        }
        if (now >= request.Deadline)
        {
            Cancel($"等待「{request.World.WorldName}」超时，未发起水晶传送。{request.Provider.StopHint}");
            return;
        }
        if (ready && currentWorld != request.World.WorldID && request.Provider.Error is { Length: > 0 } problem)
        {
            request.Provider.AbortOwnedRequest();
            Cancel(problem);
            return;
        }
        // Poll through loading screens and intermediate worlds so DR resets its arrival timer.
        if (request.Provider.Busy || !ready || currentWorld == 0)
        {
            idleSince = null;
            return;
        }
        if (currentWorld != request.World.WorldID)
        {
            // ChangeWorldById can accept a known world without starting a visit.
            idleSince ??= now;
            if (now - idleSince >= 10_000)
                Cancel($"{request.Provider.Name} 未到达「{request.World.WorldName}」，已取消水晶传送，请检查跨服限制");
            return;
        }
        idleSince = null;
        if (!canTeleport || now < nextDispatchAt) return;

        if (request.Dispatch(request.Crystal))
        {
            pending = null;
            dispatchRetries = 0;
            nextDispatchAt = 0;
            request.Provider.ReleaseOwnedRequest();
            Status = $"已发起「{request.World.WorldName}」的水晶传送";
            return;
        }
        if (dispatchRetries < 3)
        {
            dispatchRetries++;
            nextDispatchAt = now + 1500;
            Status = $"到服后水晶传送繁忙，稍后自动重试（{dispatchRetries}/3）";
            return;
        }
        pending = null;
        dispatchRetries = 0;
        nextDispatchAt = 0;
        request.Provider.ReleaseOwnedRequest();
        Status = "水晶传送未能发起，请检查水晶解锁与角色状态";
    }

    public void CancelContinuation()
    {
        if (pending == null) { Cancel("已取消预存传送"); return; }
        var provider = pending.Provider;
        provider.AbortOwnedRequest();
        Cancel($"已取消到服后的水晶传送。{provider.StopHint}");
    }

    public void Cancel(string status)
    {
        if (!Busy) return;
        queued = null;
        pending?.Provider.ReleaseOwnedRequest();
        pending = null;
        dispatchRetries = 0;
        nextDispatchAt = 0;
        Status = status;
    }
}
