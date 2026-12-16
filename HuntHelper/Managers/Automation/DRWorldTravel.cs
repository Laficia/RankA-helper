using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using HuntHelper.Managers.Hunts.Models;

namespace HuntHelper.Managers.Automation;

/// <summary>Requests a world visit through Daily Routines' FastWorldTravel module.</summary>
public sealed class DRWorldTravel : IPatrolWorldTravel
{
    private readonly ICallGateSubscriber<string, bool?> enabled;
    private const string RootCommand = "/pdr";
    private const string TravelCommand = RootCommand + " worldtravel";
    private readonly ICommandManager commands;
    private readonly Func<(uint World, bool Ready)> context;
    private readonly Func<bool> gameBusy;
    private readonly Func<long> clock;
    private uint target;
    private long arrivedAt;
    public const string StopHint = "已提交的跨服任务请在 DR 中停止";

    public DRWorldTravel(IDalamudPluginInterface plugin, ICommandManager commands,
        Func<(uint World, bool Ready)> context, Func<bool> gameBusy, Func<long>? clock = null)
    {
        enabled = plugin.GetIpcSubscriber<string, bool?>("DailyRoutines.IsModuleEnabled");
        this.commands = commands; this.context = context; this.gameBusy = gameBusy;
        this.clock = clock ?? (() => Environment.TickCount64);
    }

    public string Error
    {
        get
        {
            try
            {
                if (!commands.Commands.TryGetValue(RootCommand, out var root))
                    return "未检测到 /pdr，请安装并启用 Daily Routines";

                // DR 2.3 uses hashed module identifiers. OmenTools rebuilds the
                // registered /pdr help whenever a subcommand is added or removed.
                // Match the exact entry, never a mention in another command's help.
                var hasList = false;
                foreach (var line in root.HelpMessage.AsSpan().EnumerateLines())
                {
                    var entry = line.TrimStart();
                    if (!entry.StartsWith(RootCommand + " ", StringComparison.Ordinal)) continue;
                    var separator = entry.IndexOf(" →", StringComparison.Ordinal);
                    if (separator < 0) continue;
                    hasList = true;
                    if (entry[..separator].Equals(TravelCommand, StringComparison.Ordinal)) return "";
                }

                // Older builds can expose the module state without listing commands.
                if (!hasList && enabled.HasFunction && enabled.InvokeFunc("FastWorldTravel") == true) return "";
                return "未检测到 /pdr worldtravel，请在 Daily Routines 中启用「快捷跨界传送」";
            }
            catch { return "DR 跨服接口不可用，请确认 Daily Routines 已加载并启用「快捷跨界传送」"; }
        }
    }

    // DR has no public FastWorldTravel busy/cancel IPC. A dispatched command is
    // not arrival: keep our own wait through city teleports, logout and DC travel.
    public bool Busy
    {
        get
        {
            if (target == 0) return gameBusy();
            var current = context();
            if (!current.Ready || current.World != target || gameBusy())
            { arrivedAt = 0; return true; }
            if (arrivedAt == 0) arrivedAt = clock();
            if (clock() - arrivedAt < 2000) return true;
            target = 0; arrivedAt = 0;
            return false;
        }
    }

    public string VisitProblem(HuntTrainWorld world)
    {
        if (world.WorldID == 0 || string.IsNullOrWhiteSpace(world.WorldName)) return "请选择有效服务器";
        return Error;
    }

    public bool Change(HuntTrainWorld world, out string error)
    {
        error = VisitProblem(world);
        if (error.Length != 0) return false;
        if (Busy) { error = "正在跨服，请等待当前任务完成"; return false; }
        try
        {
            // The module explicitly accepts numeric world IDs, avoiding fuzzy name matches.
            if (!commands.ProcessCommand(TravelCommand + " " + world.WorldID))
            { error = "DR 跨服命令未被接收，请确认「快捷跨界传送」已启用"; return false; }
            target = world.WorldID; arrivedAt = 0;
            return true;
        }
        catch (Exception ex) { error = "DR 跨服请求失败：" + ex.Message; return false; }
    }

    // Do not unload DR modules or guess a nonexistent abort command.
    string IPatrolWorldTravel.Name => "DR";
    string IPatrolWorldTravel.StopHint => StopHint;
    void IPatrolWorldTravel.AbortOwnedRequest() => ReleaseOwnedRequest();
    public void ReleaseOwnedRequest() { target = 0; arrivedAt = 0; }
}
