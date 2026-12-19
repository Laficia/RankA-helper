// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Plugin.Ipc;
using ECommons.DalamudServices;
using Lumina.Excel.Sheets;
using System;
using System.Linq;

namespace LuckyStar;

/// <summary>
/// Live CN cross-world / cross-DC travel bridge:
/// 1) Resolves real active World.RowId & DataCenter.RowId from Lumina (ignoring IsPublic, which is false on CN worlds).
/// 2) Primary: DailyRoutines FastWorldTravel (`/pdr worldtravel <WorldID>`, same path as RankA helper / MagicBucket).
/// 3) Fallback: Lifestream 2.6+ EzIPC (`CanVisitSameDC || CanVisitCrossDC`, `ChangeWorldById` / `ChangeWorld`).
/// 4) Arrival map teleport uses native Telepo via GameDeathRecovery.TryTeleport.
/// </summary>
internal sealed class GameCrossWorldTravelGateway : ICrossWorldTravelGateway
{
    private readonly GameDeathRecovery teleporter;
    private readonly ICallGateSubscriber<string, bool?> drModuleEnabled;
    private readonly ICallGateSubscriber<bool> dcTravelerValid;
    private readonly ICallGateSubscriber<string, bool> lsChangeWorld;
    private readonly ICallGateSubscriber<uint, bool> lsChangeWorldById;
    private readonly ICallGateSubscriber<string, bool> lsCanVisitSameDc;
    private readonly ICallGateSubscriber<string, bool> lsCanVisitCrossDc;
    private readonly ICallGateSubscriber<bool> lsIsBusy;
    private readonly ICallGateSubscriber<object> lsAbort;

    public GameCrossWorldTravelGateway(GameDeathRecovery teleporter)
    {
        this.teleporter = teleporter;
        var pi = Svc.PluginInterface;
        drModuleEnabled = pi.GetIpcSubscriber<string, bool?>("DailyRoutines.IsModuleEnabled");
        dcTravelerValid = pi.GetIpcSubscriber<bool>("DCTravelerX.IsValid");
        lsChangeWorld = pi.GetIpcSubscriber<string, bool>("Lifestream.ChangeWorld");
        lsChangeWorldById = pi.GetIpcSubscriber<uint, bool>("Lifestream.ChangeWorldById");
        lsCanVisitSameDc = pi.GetIpcSubscriber<string, bool>("Lifestream.CanVisitSameDC");
        lsCanVisitCrossDc = pi.GetIpcSubscriber<string, bool>("Lifestream.CanVisitCrossDC");
        lsIsBusy = pi.GetIpcSubscriber<bool>("Lifestream.IsBusy");
        lsAbort = pi.GetIpcSubscriber<object>("Lifestream.Abort");
    }

    public bool HasLifestream => lsChangeWorldById.HasFunction || lsChangeWorld.HasFunction;

    public bool HasDailyRoutinesWorldTravel
    {
        get
        {
            try
            {
                if (drModuleEnabled.HasFunction)
                    return drModuleEnabled.InvokeFunc("FastWorldTravel") == true;
            }
            catch { }
            return Svc.Commands.Commands.ContainsKey("/pdr");
        }
    }

    public bool IsLifestreamBusy()
    {
        if (!lsIsBusy.HasFunction) return false;
        try { return lsIsBusy.InvokeFunc(); }
        catch { return false; }
    }

    /// <summary>
    /// Determines whether targetWorld is in a different in-game Lumina DataCenter than the local player.
    /// Note: on CN 7.x, all 4 community DCs (Chocobo/Moogle/FatCat/Dog) share the same in-game DataCenter (101).
    /// </summary>
    public bool IsDifferentGameDataCenter(string targetWorld)
    {
        var currentDcId = Svc.Objects.LocalPlayer?.CurrentWorld.ValueNullable?.DataCenter.RowId ?? 0;
        var (_, targetDcId) = ResolveActiveWorld(targetWorld, currentDcId);
        return currentDcId != 0 && targetDcId != 0 && currentDcId != targetDcId;
    }

    public TravelDispatchResult DispatchWorldTravel(string targetWorld, bool isCrossDc)
    {
        var currentDcId = Svc.Objects.LocalPlayer?.CurrentWorld.ValueNullable?.DataCenter.RowId ?? 0;
        var (worldId, targetDcId) = ResolveActiveWorld(targetWorld, currentDcId);
        var realCrossGameDc = currentDcId != 0 && targetDcId != 0 && currentDcId != targetDcId;

        string? drReason = null;
        string? lsReason = null;

        // 1) Primary: DailyRoutines FastWorldTravel (`/pdr worldtravel <WorldID>`), proven on CN 28 worlds.
        if (HasDailyRoutinesWorldTravel)
        {
            var canUseDr = !realCrossGameDc || IsDcTravelerValid();
            if (canUseDr)
            {
                var arg = worldId != 0 ? worldId.ToString() : targetWorld;
                if (Svc.Commands.ProcessCommand($"/pdr worldtravel {arg}"))
                    return new(true, false, $"已通过 DailyRoutines (/pdr worldtravel) 发起跨服前往「{targetWorld}」");
                drReason = "DailyRoutines 跨服命令未被接收";
            }
            else
            {
                drReason = "跨游戏数据中心使用 DR 需启用 DCTravelerX";
            }
        }

        // 2) Fallback: Lifestream EzIPC (check CanVisitSameDC || CanVisitCrossDC; never trust static DC guesses).
        if (HasLifestream)
        {
            try
            {
                if (IsLifestreamBusy())
                    return new(false, false, "Lifestream 正在执行其他任务，请稍候或先中止");

                var canSame = lsCanVisitSameDc.HasFunction && lsCanVisitSameDc.InvokeFunc(targetWorld);
                var canCross = lsCanVisitCrossDc.HasFunction && lsCanVisitCrossDc.InvokeFunc(targetWorld);
                var hasGuard = lsCanVisitSameDc.HasFunction || lsCanVisitCrossDc.HasFunction;

                if (!hasGuard || canSame || canCross)
                {
                    var ok = worldId != 0 && lsChangeWorldById.HasFunction
                        ? lsChangeWorldById.InvokeFunc(worldId)
                        : lsChangeWorld.HasFunction && lsChangeWorld.InvokeFunc(targetWorld);

                    if (ok)
                        return new(true, true, $"已通过 Lifestream 发起前往「{targetWorld}」");

                    lsReason = $"Lifestream 未接受前往「{targetWorld}」的请求";
                }
                else
                {
                    lsReason = $"Lifestream 提示当前无法前往「{targetWorld}」";
                }
            }
            catch (Exception ex)
            {
                Svc.Log.Warning(ex, "LuckyStarMOGAI Lifestream 跨服调用失败");
                lsReason = $"Lifestream 调用异常：{ex.Message}";
            }
        }

        var detail = string.Join("；", new[] { drReason, lsReason }.Where(s => !string.IsNullOrEmpty(s)));
        return new(false, false, detail.Length > 0
            ? detail
            : "未检测到可用的跨服插件，请安装并启用 DailyRoutines（快捷跨服模块）或 Lifestream");
    }

    public void AbortLifestream()
    {
        if (!lsAbort.HasAction) return;
        try { lsAbort.InvokeAction(); }
        catch (Exception ex) { Svc.Log.Warning(ex, "LuckyStarMOGAI Lifestream.Abort 调用失败"); }
    }

    public string? TryNativeTeleport(uint territory) => teleporter.TryTeleport(territory);

    private bool IsDcTravelerValid()
    {
        try { return dcTravelerValid.HasFunction && dcTravelerValid.InvokeFunc(); }
        catch { return false; }
    }

    /// <summary>
    /// Resolves active CN/Global World.RowId & DataCenter.RowId by exact world name.
    /// Does NOT filter by IsPublic because CN active worlds have IsPublic == false;
    /// instead filters by DataCenter.RowId != 0 and prefers the local player's DataCenter.
    /// </summary>
    private static (uint WorldId, uint DataCenterId) ResolveActiveWorld(string worldName, uint preferredDcId)
    {
        try
        {
            var sheet = Svc.Data.GetExcelSheet<World>();
            if (sheet == null) return (0, 0);
            (uint WorldId, uint DataCenterId) fallback = (0, 0);
            foreach (var row in sheet)
            {
                if (row.RowId == 0) continue;
                var dcId = row.DataCenter.RowId;
                if (dcId == 0) continue;
                if (!string.Equals(row.Name.ToString(), worldName, StringComparison.Ordinal)) continue;
                if (preferredDcId != 0 && dcId == preferredDcId)
                    return (row.RowId, dcId);
                if (fallback.WorldId == 0)
                    fallback = (row.RowId, dcId);
            }
            return fallback;
        }
        catch
        {
            return (0, 0);
        }
    }
}
