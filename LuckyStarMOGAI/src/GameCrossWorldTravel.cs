// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Plugin.Ipc;
using ECommons.DalamudServices;
using Lumina.Excel.Sheets;
using System;

namespace LuckyStar;

/// <summary>
/// Live cross-world / cross-DC travel bridge:
/// Primary: Lifestream 2.6+ EzIPC (ChangeWorldById / ChangeWorld, supports both Same-DC and Cross-DC).
/// Secondary fallback (Same-DC only): DailyRoutines `/pdr worldtravel <world>`.
/// Map teleport after arrival uses native Telepo via GameDeathRecovery.TryTeleport.
/// </summary>
internal sealed class GameCrossWorldTravelGateway : ICrossWorldTravelGateway
{
    private readonly GameDeathRecovery teleporter;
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
        lsChangeWorld = pi.GetIpcSubscriber<string, bool>("Lifestream.ChangeWorld");
        lsChangeWorldById = pi.GetIpcSubscriber<uint, bool>("Lifestream.ChangeWorldById");
        lsCanVisitSameDc = pi.GetIpcSubscriber<string, bool>("Lifestream.CanVisitSameDC");
        lsCanVisitCrossDc = pi.GetIpcSubscriber<string, bool>("Lifestream.CanVisitCrossDC");
        lsIsBusy = pi.GetIpcSubscriber<bool>("Lifestream.IsBusy");
        lsAbort = pi.GetIpcSubscriber<object>("Lifestream.Abort");
    }

    public bool HasLifestream => lsChangeWorldById.HasFunction || lsChangeWorld.HasFunction;

    public bool HasDailyRoutinesWorldTravel => Svc.Commands.Commands.ContainsKey("/pdr");

    public bool IsLifestreamBusy()
    {
        if (!lsIsBusy.HasFunction) return false;
        try { return lsIsBusy.InvokeFunc(); }
        catch { return false; }
    }

    public TravelDispatchResult DispatchWorldTravel(string targetWorld, bool isCrossDc)
    {
        // 1) Primary: Lifestream (supports both Same-DC and Cross-DC).
        if (HasLifestream)
        {
            try
            {
                if (IsLifestreamBusy())
                    return new(false, false, "Lifestream 正在执行其他任务，请稍候或先中止");

                if (isCrossDc && lsCanVisitCrossDc.HasFunction && !lsCanVisitCrossDc.InvokeFunc(targetWorld))
                    return new(false, false, $"Lifestream 当前不支持或无法跨大区前往「{targetWorld}」，请检查跨大区开关或角色状态");

                if (!isCrossDc && lsCanVisitSameDc.HasFunction && !lsCanVisitSameDc.InvokeFunc(targetWorld))
                    return new(false, false, $"Lifestream 提示当前无法同大区跨服前往「{targetWorld}」");

                var worldId = ResolveWorldId(targetWorld);
                var ok = worldId != 0 && lsChangeWorldById.HasFunction
                    ? lsChangeWorldById.InvokeFunc(worldId)
                    : lsChangeWorld.HasFunction && lsChangeWorld.InvokeFunc(targetWorld);

                if (ok)
                    return new(true, true, $"已通过 Lifestream 发起{(isCrossDc ? "跨大区" : "跨服")}前往「{targetWorld}」");

                return new(false, false, $"Lifestream 未接受前往「{targetWorld}」的请求（请确认未处于副本/交易/跨服限制状态）");
            }
            catch (Exception ex)
            {
                Svc.Log.Warning(ex, "LuckyStarMOGAI Lifestream 跨服调用失败");
                if (isCrossDc)
                    return new(false, false, $"Lifestream 跨大区调用异常：{ex.Message}");
            }
        }

        // 2) Secondary fallback (Same-DC only): DailyRoutines `/pdr worldtravel <world>`.
        if (!isCrossDc && HasDailyRoutinesWorldTravel)
        {
            if (Svc.Commands.ProcessCommand($"/pdr worldtravel {targetWorld}"))
                return new(true, false, $"已通过 DailyRoutines (/pdr worldtravel) 发起跨服前往「{targetWorld}」");
        }

        return isCrossDc
            ? new(false, false, "跨大区前往需要安装并启用 Lifestream 插件")
            : new(false, false, "未检测到可用的跨服插件，请安装并启用 Lifestream（或启用 DailyRoutines 跨界传送模块）");
    }

    public void AbortLifestream()
    {
        if (!lsAbort.HasAction) return;
        try { lsAbort.InvokeAction(); }
        catch (Exception ex) { Svc.Log.Warning(ex, "LuckyStarMOGAI Lifestream.Abort 调用失败"); }
    }

    public string? TryNativeTeleport(uint territory) => teleporter.TryTeleport(territory);

    private static uint ResolveWorldId(string worldName)
    {
        try
        {
            var sheet = Svc.Data.GetExcelSheet<World>();
            if (sheet == null) return 0;
            foreach (var row in sheet)
            {
                if (row.RowId == 0 || !row.IsPublic) continue;
                if (string.Equals(row.Name.ToString(), worldName, StringComparison.Ordinal))
                    return row.RowId;
            }
        }
        catch { }
        return 0;
    }
}
