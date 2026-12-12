// Based on NiGuangOwO/LuckyStar; modified 2026-11-13. AGPL-3.0-or-later.
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using ECommons;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace LuckyStar;

public sealed unsafe class FarmController : IDisposable
{
    private readonly GameFarmHost host = new();
    private readonly SSpawnMonitor sSpawn = new();
    private readonly GameDeathRecovery gameRecovery = new();
    private sealed record RecoveryPlan(FarmProfile Profile, Vector3[] Points, FarmScope Scope, int FarmIndex);
    private RecoveryPlan? recoveryPlan;
    private FarmDeathRecovery? recovery;
    private FarmCheckpoint? recoveryCheckpoint;
    public FarmSession Session { get; }
    public RubyPatrol Ruby { get; }
    public LegacyFarmController Legacy { get; }
    internal BRankPatrol BRank { get; }
    internal bool ShowingBRank { get; private set; }
    private bool legacyMode;
    private FarmScope legacyScope;
    private string legacyStatus = "未运行";
    private long? legacyLoadingSince;
    private static readonly Dictionary<uint,int> NoLegacyDeaths = [];
    public bool IsRunning => recovery != null || Session.Running || Ruby.Running || Legacy.IsRunning || BRank.Running;
    private string cleanupError="";
    public bool CleanupFailed=>cleanupError.Length>0;
    public string State
    {
        get
        {
            var state = recovery?.State ?? (ShowingBRank ? BRank.State : !legacyMode ? Ruby.State :
                legacyStatus.Length > 0 ? legacyStatus : Legacy.State);
            return CleanupFailed ? $"{state}；{cleanupError}" : state;
        }
    }
    public bool ShowingRuby => !legacyMode && !ShowingBRank;
    public IReadOnlyDictionary<uint,int> Deaths => ShowingRuby ? Ruby.Deaths : NoLegacyDeaths;
    public FarmProfile? ActiveProfile { get; private set; }
    private FarmProgress Progress => Ruby.Progress;
    private long nextUpdate;
    public FarmController()
    {
        Session = new(host);
        Ruby = new(host);
        BRank = new(host);
        Legacy = new(false, host, SelectedTargetId);
        legacyMode = Plugin.Configuration.SelectedFarm != 0;
        Svc.Framework.Update += Update;
    }
    public void Dispose() { Svc.Framework.Update -= Update; try { Stop("插件已卸载"); } finally { sSpawn.Dispose();Legacy.Dispose();host.Dispose(); } }
    public string CombatAvailability => host.Rotation.Availability(Plugin.Configuration.Rotation);
    public string CombatStatus => host.Rotation.Message;
    public string StatusJson()
    {
        var c=host.Context;
        if (ShowingBRank)
            return JsonSerializer.Serialize(new { Running = IsRunning, State, Version = typeof(FarmController).Assembly.GetName().Version?.ToString(),
                Phase = "BRankPatrol", Position = new { c.Position.X, c.Position.Y, c.Position.Z }, c.Scope, SessionScope = BRank.Scope,
                Rotation = Plugin.Configuration.Rotation.ToString(), CombatStatus, c.Mounted, c.Flying, c.Diving, c.Combat, c.Ready,
                Names = BRank.Selected.Select(mark => mark.NameId), BRank.KillGoal, Kills = BRank.Kills, Navigation = BRank.Diagnostics });
        return JsonSerializer.Serialize(new{Running=IsRunning,State,Version=typeof(FarmController).Assembly.GetName().Version?.ToString(),
            Phase=recovery!=null?"DeathRecovery":legacyMode?"OriginalPatrol":Ruby.Phase.ToString(),Ruby.CaveIndex,Ruby.CompletedVisits,Rotation=Plugin.Configuration.Rotation.ToString(),CombatStatus,
            Position=new{c.Position.X,c.Position.Y,c.Position.Z},c.Scope,SessionScope=legacyMode?legacyScope:Ruby.BoundScope,
            FarmIndex=Plugin.Configuration.SelectedFarm,Names=ActiveProfile?.Names,
            c.Mounted,c.Flying,c.Diving,c.Combat,c.Ready,EngageDistance=host.EngageDistance,Deaths,SStop=sSpawn.Diagnostics,Navigation=legacyMode?LegacyDiagnostics():Ruby.NavigationDiagnostics});
    }
    public void Stop(string reason = "已停止")
    {
        if (ShowingBRank)
        {
            StopBRank(reason);
            return;
        }
        recovery=null;
        recoveryPlan=null;
        recoveryCheckpoint=null;
        sSpawn.Disarm();
        StopFarm(reason);
    }
    private bool StopFarm(string reason)
    {
        var stopped=true;
        try
        {
            if (legacyMode)
            {
                legacyStatus = reason;
                legacyLoadingSince = null;
                Legacy.Stop();
            }
            else
            {
                try { Session.Stop(reason); }
                finally { Ruby.Stop(reason); }
            }
        }
        catch (Exception ex) { stopped=false;Svc.Log.Error(ex, "LuckyStarMOGAI stop failed"); }
        finally { EndRotation(); }
        return stopped && !CleanupFailed;
    }
    public bool Start(FarmProfile profile, IEnumerable<Vector3> points,FarmCheckpoint? checkpoint=null)
    {
        if(IsRunning) return false;
        var context=host.Context;
        var plan=new RecoveryPlan(profile,points.ToArray(),context.Scope,Plugin.Configuration.SelectedFarm);
        return StartFarm(plan,checkpoint,false);
    }
    private bool StartFarm(RecoveryPlan plan,FarmCheckpoint? checkpoint,bool resuming)
    {
        ShowingBRank=false;
        var profile=plan.Profile;
        recoveryPlan=null;
        legacyMode = !profile.Ground;
        legacyStatus = "";
        legacyLoadingSince = null;
        ActiveProfile = null;
        cleanupError="";
        if (profile.Names.Length == 0 || legacyMode && plan.Points.Length == 0)
        {
            Stop("请至少勾选一种有巡航点位的小怪");
            return false;
        }
        try{if(!resuming)sSpawn.Arm(profile,host.Context);}
        catch(Exception ex){Stop("S怪检测未能确认服务器／地图："+ex.Message);return false;}
        if(legacyMode)
        {
            try
            {
                if(checkpoint!=null)throw new InvalidOperationException("原版项目不使用红玉海进度恢复");
                legacyScope=host.Context.Scope;
                var useAe = Plugin.Configuration.Rotation == RotationProvider.AE;
                if (useAe) Legacy.SetRotationCallbacks(null, null);
                else
                {
                    host.Rotation.Begin(Plugin.Configuration.Rotation,Plugin.Configuration.AllowRotationStart);
                    Legacy.SetRotationCallbacks(host.Rotation.SetCombat, () => FocusLegacyTarget(profile.Names));
                }
                Legacy.Start(plan.Points.Select(p => (p.X, p.Y, p.Z)).ToList(), useAe ? null : profile.Names);
                recoveryPlan=plan;
                return true;
            }
            catch(Exception ex){Stop("启动失败：" + ex.Message);Svc.Log.Error(ex,"LuckyStarMOGAI original patrol start failed");return false;}
        }
        Session.DelaySeconds = Plugin.Configuration.DelayEnable ? Plugin.Configuration.DelayTime : 0;
        Ruby.DelaySeconds = Session.DelaySeconds;
        Session.MountBetweenTargets=Ruby.MountBetweenTargets=Plugin.Configuration.MountBetweenTargets;
        Session.FlyBetweenTargets=Ruby.FlyBetweenTargets=Plugin.Configuration.FlyBetweenTargets;
        ActiveProfile=profile;
        try
        {
            host.BeginTick();
            if(checkpoint!=null && (checkpoint.Scope.Territory!=profile.Territory || !checkpoint.Matches(host.Context.Scope,Plugin.Configuration.SelectedFarm,profile.Names,DateTimeOffset.UtcNow)))
                throw new InvalidOperationException("进度记录已过期，或服务器、地图、分线、农怪项目已变化");
            var error=CombatAvailability;if(error.Length>0)throw new InvalidOperationException(error);
            var started = Ruby.Start(profile, Plugin.Configuration.RubyCaves, Environment.TickCount64);
            if(!started){sSpawn.Disarm();return false;}
            if(checkpoint!=null)Progress.RestoreDeaths(checkpoint.Deaths);
            host.Rotation.Begin(Plugin.Configuration.Rotation,Plugin.Configuration.AllowRotationStart);
            recoveryPlan=plan;
            return true;
        }
        catch (Exception ex) { Stop("启动失败："+ex.Message); Svc.Log.Error(ex, "LuckyStarMOGAI start failed"); return false; }
    }
    internal bool StartBRank(BRankMap map, IReadOnlyCollection<uint> names, int killGoal)
    {
        if (IsRunning) return false;
        ShowingBRank = true;
        ActiveProfile = null;
        cleanupError = "";
        try
        {
            if (!BRank.Start(map, names, killGoal)) return false;
            host.Rotation.Begin(Plugin.Configuration.Rotation, Plugin.Configuration.AllowRotationStart);
            nextUpdate = 0;
            return true;
        }
        catch (Exception ex)
        {
            StopBRank("无法开始 B 级狩猎：" + ex.Message);
            Svc.Log.Error(ex, "LuckyStarMOGAI B-rank start failed");
            return false;
        }
    }
    private void StopBRank(string reason)
    {
        try { BRank.Stop(reason); }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "LuckyStarMOGAI B-rank cleanup failed");
            EndRotation();
            if (!CleanupFailed) cleanupError = "导航或目标释放失败，请再次点停止";
            return;
        }
        EndRotation();
    }
    private void TickBRank(long now)
    {
        if (now < nextUpdate) return;
        nextUpdate = now + 100;
        try
        {
            var context = host.Context;
            if (context.Ready && !context.Busy && host.Rotation.CheckWhileReady() is { } error)
                StopBRank(error);
            else
            {
                BRank.Tick(now);
                if (!BRank.Running) EndRotation();
            }
        }
        catch (Exception ex)
        {
            StopBRank("B 级狩猎中断：" + ex.Message);
            Svc.Log.Error(ex, "LuckyStarMOGAI B-rank tick failed");
        }
        if (!BRank.Running) Notify(State);
    }
    public List<Vector3> RubyPoints(uint[] names)
    {
        host.BeginTick();
        var c = host.Context;
        return host.Mobs.Where(m => names.Contains(m.NameId) && m.Hp > 0 && FarmSession.Finite(m.Position) &&
            Vector3.Distance(m.Position, c.Position) <= 120 && Math.Abs(m.Position.Y - c.Position.Y) <= 18)
            .Select(m => m.Position).Distinct().Take(80).ToList();
    }
    private void Update(IFramework framework)
    {
        if (BRank.Running) { TickBRank(Environment.TickCount64); return; }
        if (!IsRunning) return;
        host.BeginTick();
        FarmContext? observedContext=null;
        try
        {
            var context=host.Context;
            observedContext=context;
            if(sSpawn.Check(context,()=>host.Mobs,recovery!=null) is { } spawned)
            {Stop(spawned);Notify(spawned);return;}
        }
        catch(Exception ex){Svc.Log.Warning(ex,"LuckyStarMOGAI S-spawn observation skipped");}
        if(recovery is { } currentRecovery && recoveryPlan is { } pendingPlan)
        {
            if(observedContext is { } context)TickRecovery(currentRecovery,pendingPlan,context);
            else
            {
                Stop("无法读取复活或传送状态，农怪已停止");
                Notify(State);
            }
            return;
        }
        if(recoveryPlan is { } plan && observedContext is { } observed && FarmDeathRecovery.CanBegin(observed,plan.Scope))
        {
            BeginRecovery(plan);
            return;
        }
        if(legacyMode)
        {
            try { TickLegacy(framework, observedContext, Environment.TickCount64); }
            catch (Exception ex)
            {
                Stop("农怪中断：" + ex.Message);
                Svc.Log.Error(ex, "LuckyStarMOGAI original patrol tick failed");
            }
            return;
        }
        if(Environment.TickCount64<nextUpdate)return;
        nextUpdate = Environment.TickCount64 + 50;
        try
        {
            var context=observedContext ?? host.Context;
            if(context.Ready && !context.Busy && host.Rotation.CheckWhileReady() is { } error){Stop(error);return;}
            if(Ruby.Running) Ruby.Tick(Environment.TickCount64); else Session.Tick(Environment.TickCount64);
        }
        catch (Exception ex) { Stop("运行中断："+ex.Message); Svc.Log.Error(ex, "LuckyStarMOGAI farm tick failed"); }
        finally { if(!IsRunning){sSpawn.Disarm();EndRotation();} }
        try
        {
            foreach(var name in Progress.TakeCompletedKinds())
                Notify($"{MobName(name)} 数量已完成（{Deaths.GetValueOrDefault(name)}/{ActiveProfile?.Goals?.GetValueOrDefault(name)}），将跳过该种类");
            if(!IsRunning && Ruby.Completed)
                Notify($"{ActiveProfile?.Name}：已勾选小怪数量目标全部完成，已停止农怪。S 怪是否刷新仍受冷却等条件影响。");
            else if(!IsRunning && State.StartsWith("发现"))Notify(State);
        }
        catch(Exception ex){Svc.Log.Error(ex,"LuckyStarMOGAI notification failed");}
    }
    private void TickLegacy(IFramework framework, FarmContext? observed, long now)
    {
        if (observed is not { } context)
        {
            Stop("无法读取角色状态，农怪已停止");
            return;
        }
        if (!context.LoggedIn && !context.Loading)
        {
            Stop("已登出，农怪已停止");
            return;
        }
        if (!context.Ready || context.Loading || context.Scope.World == 0 || context.Scope.Territory == 0)
        {
            Legacy.SuspendNavigation(now);
            legacyLoadingSince ??= now;
            legacyStatus = "等待角色和地图加载完成";
            if (now - legacyLoadingSince >= 120000) Stop("地图加载超时，农怪已停止");
            return;
        }
        legacyLoadingSince = null;
        if (context.Scope != legacyScope)
        {
            Stop("地图、服务器或分线已变化，农怪已停止");
            return;
        }
        if (context.Busy)
        {
            Legacy.SuspendNavigation(now);
            legacyStatus = "等待过场结束";
            return;
        }
        legacyStatus = "";
        if (now >= nextUpdate)
        {
            nextUpdate = now + 50;
            if (host.Rotation.Begun && host.Rotation.CheckWhileReady() is { } error)
            {
                Stop(error);
                return;
            }
        }
        Legacy.Tick(framework);
        if (!Legacy.IsRunning) Stop(Legacy.State);
    }

    private void BeginRecovery(RecoveryPlan plan)
    {
        recoveryCheckpoint=ShowingRuby ? new(plan.Scope,plan.FarmIndex,plan.Profile.Names,new Dictionary<uint,int>(Deaths),DateTimeOffset.UtcNow) : null;
        if(!StopFarm("已死亡，准备返回复活点"))
        {
            Stop("导航或循环未能释放，农怪已停止");
            return;
        }
        host.ClearTarget();
        cleanupError="";
        gameRecovery.Reset();
        recovery=new(plan.Scope,Environment.TickCount64);
    }
    private void TickRecovery(FarmDeathRecovery currentRecovery,RecoveryPlan plan,FarmContext context)
    {
        try
        {
            if(context.Ready && !context.Dead && GenericHelpers.IsOccupied())
                context=context with { Busy=true };
            var result=currentRecovery.Tick(context,Environment.TickCount64,
                !plan.Profile.Ground || RubyCaves.CanStartPatrol(context),gameRecovery.TryReturnHome,
                ()=>gameRecovery.TryTeleport(plan.Scope.Territory),
                ()=>host.NavigationReady && host.MovementAllowed && !host.NavigationBusy);
            if(result==RecoveryAction.Waiting)return;
            if(result==RecoveryAction.Failed)
            {
                Stop(currentRecovery.State);
                Notify(currentRecovery.State);
                return;
            }

            recovery=null;
            var checkpoint=recoveryCheckpoint;
            recoveryCheckpoint=null;
            if(StartFarm(plan,checkpoint,true))Notify("已复活并返回原农怪地图，继续农怪");
            else Notify("死亡恢复后无法继续农怪："+State);
        }
        catch(Exception ex)
        {
            Stop("死亡恢复失败，农怪已停止");
            Svc.Log.Error(ex,"LuckyStarMOGAI death recovery failed");
            Notify(State);
        }
    }
    public static string MobName(uint name)
    {
        for(var i=0;i<FarmProfiles.NameIds.Length;i++)
        {var at=Array.IndexOf(FarmProfiles.NameIds[i],name);if(at>=0)return FarmProfiles.Labels[i][at];}
        return name.ToString();
    }
    private object LegacyDiagnostics()=>new
    {
        OriginalPresetRoute=true,Legacy.DataIndex,Legacy.PosDistance,Legacy.WaitingFirst,Legacy.NavigationDiagnostics,
        Legacy.NeedToTakeOff,Legacy.ReadyToTheNextPos,PointCount=Legacy.CurrentList.Count,
        Goal=Legacy.DataIndex<Legacy.CurrentList.Count ? new{Legacy.CurrentList[Legacy.DataIndex].X,Legacy.CurrentList[Legacy.DataIndex].Y,Legacy.CurrentList[Legacy.DataIndex].Z} : new{X=0f,Y=0f,Z=0f}
    };
    // AE keeps its original selection mode. Don't move toward incidental targets it selects.
    private ulong SelectedTargetId() =>
        recoveryPlan is { } plan && Svc.Targets.Target is IBattleChara target && plan.Profile.Names.Contains(target.NameId)
            ? target.GameObjectId : 0;

    private void FocusLegacyTarget(uint[] names)
    {
        if (Svc.Objects.LocalPlayer is not { } player) return;
        var position = player.Position;
        var currentId = Svc.Targets.Target?.GameObjectId;
        var nearest = 25f * 25f;
        ulong id = 0;
        foreach (var mob in host.Mobs)
        {
            if (mob.Hp == 0 || !names.Contains(mob.NameId)) continue;
            var distance = Vector3.DistanceSquared(position, mob.Position);
            if (!(distance <= 25 * 25)) continue;
            if (mob.Id == currentId)
            {
                id = mob.Id;
                break;
            }
            if (distance > nearest) continue;
            nearest = distance;
            id = mob.Id;
        }
        if (id != 0) host.Focus(id);
    }
    private static void Notify(string message)
    {
        Svc.Chat.Print("[LuckyStarMOGAI] "+message);
        Svc.Toasts.ShowNormal(message);
    }
    private void EndRotation()
    {
        try{host.Rotation.End();cleanupError="";}
        catch(Exception ex){cleanupError="循环释放失败，请再次点停止或在所选插件中检查状态";Svc.Log.Error(ex,cleanupError);}
        finally{host.StopOwnedAttack();}
    }
}

internal sealed unsafe partial class GameFarmHost : IBRankHost, IDisposable
{
    // All consumers finish on the framework thread before the next update.
    private readonly List<FarmMob> tickMobs = [];
    private bool mobsLoaded;
    public void BeginTick() => mobsLoaded = false;
    private readonly GameRotationApi rotationApi = new();
    public CombatRotationSession Rotation { get; }
    public GameFarmHost()=>Rotation=new(rotationApi);
    public void Dispose(){try{Rotation.Dispose();}finally{StopOwnedAttack();rotationApi.Dispose();}}
    public bool ManagesCombatMovement => (Rotation.Begun ? Rotation.Provider : Plugin.Configuration.Rotation) != RotationProvider.AE;
    public float EngageDistance => !ManagesCombatMovement || Svc.Objects.LocalPlayer?.ClassJob.Value.Role is 3 or 4 ? 25 : 3;
    public FarmContext Context
    {
        get
        {
            var p = Svc.Objects.LocalPlayer;
            var loading = Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51] ||
                Svc.GameGui.GetAddonByName("NowLoading",1).IsVisible || Svc.GameGui.GetAddonByName("FadeMiddle",1).IsVisible || Svc.GameGui.GetAddonByName("FadeBack",1).IsVisible;
            var ready = Svc.ClientState.IsLoggedIn && p != null && !loading;
            return new(ready, new(p?.CurrentWorld.RowId ?? 0, Svc.ClientState.TerritoryType, UIState.Instance()->PublicInstance.InstanceId),
                p?.Position ?? Vector3.Zero, p?.CurrentHp == 0,
                Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Svc.Condition[ConditionFlag.WatchingCutscene78],
                Svc.Condition[ConditionFlag.InCombat], Svc.Condition[ConditionFlag.Mounted], Svc.Condition[ConditionFlag.InFlight],
                Svc.Condition[ConditionFlag.Diving], loading, Svc.ClientState.IsLoggedIn, p?.IsCasting ?? false);
        }
    }
    public IReadOnlyList<FarmMob> Mobs
    {
        get
        {
            if (mobsLoaded) return tickMobs;
            tickMobs.Clear();
            foreach (var obj in Svc.Objects)
            {
                if (obj is not IBattleChara b || b.EntityId == 0xE0000000) continue;
                var nameId = b.NameId;
                if (nameId != 0)
                    tickMobs.Add(new(b.GameObjectId, nameId, b.Position, b.CurrentHp, b.MaxHp, b.HitboxRadius));
            }
            mobsLoaded = true;
            return tickMobs;
        }
    }
    public bool NavigationReady => Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady") is { HasFunction: true } gate && gate.InvokeFunc();
    public bool PathRunning => Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc();
    public bool NavigationBusy => Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress").InvokeFunc() || PathRunning;
    public Vector3? NavigationPoint(Vector3 candidate, bool fly)
    {
        var query = fly ? "vnavmesh.Query.Voxel.NearestPoint" : "vnavmesh.Query.Mesh.NearestPointReachable";
        try
        {
            var gate = Svc.PluginInterface.GetIpcSubscriber<Vector3, float, float, Vector3?>(query);
            return gate.HasFunction ? gate.InvokeFunc(candidate, 1.5f, 1.5f) : null;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, $"LuckyStarMOGAI 无法确认微调点，跳过本次调整 ({query})");
            return null;
        }
    }
    public void ReportNavigation(string message)
    {
        var c = Context;
        Svc.Log.Information($"[LuckyStar] {message}，位置 {c.Position}，{c.Scope}，骑乘 {c.Mounted}，飞行 {c.Flying}，潜水 {c.Diving}");
    }
    public bool MovementAllowed => Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.GetMovementAllowed") is { HasFunction: true } gate && gate.InvokeFunc();
    public bool Move(Vector3 p, bool fly) => Svc.PluginInterface.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo").InvokeFunc(p, fly);
    public Vector3? GroundPoint(Vector3 position)
    {
        var gate=Svc.PluginInterface.GetIpcSubscriber<Vector3,bool,float,Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
        return gate.HasFunction ? gate.InvokeFunc(position+new Vector3(0,3,0),false,1) : null;
    }
    public bool MoveDirect(Vector3 p,bool fly)
    {
        // Short preset portal corridor only. Native vnavmesh executor/settings, no coordinate writes.
        var gate=Svc.PluginInterface.GetIpcSubscriber<List<Vector3>,bool,object>("vnavmesh.Path.MoveTo");
        if(!gate.HasAction) return false;
        gate.InvokeAction([p],fly);return true;
    }
    public void StopMovement()
    {
        // Dispatch to the loaded CN plugin's own command handler; cancels pending calculation too.
        if (!Svc.Commands.ProcessCommand("/vnav stop"))
            Svc.PluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
    }
    public void SetCombat(bool on)
    {
        try{Rotation.SetCombat(on);}finally{if(!on)StopOwnedAttack();}
    }
    public void Focus(ulong id)
    {
        var current = Svc.Targets.Target;
        var b = current?.GameObjectId == id ? current : Svc.Objects.SearchById(id);
        if (b == null) return;
        focusedTarget = id;
        if (current?.GameObjectId != id) Svc.Targets.Target = b;
        if(b is IBattleChara battle && battle.CurrentHp>0 && Rotation.Provider!=RotationProvider.AE &&
            !Svc.Condition[ConditionFlag.InCombat] && !UIState.Instance()->WeaponState.AutoAttackState.IsAutoAttacking &&
            Svc.Objects.LocalPlayer is { } player && Vector3.Distance(player.Position,b.Position)<=3 && Environment.TickCount64>=nextAttack)
        {
            nextAttack=Environment.TickCount64+2000;
            if(ActionManager.Instance()->UseAction(ActionType.GeneralAction,1)) ownsAutoAttack=true;
        }
    }
    private ulong focusedTarget;
    public void ClearTarget()
    {
        if(focusedTarget!=0 && Svc.Targets.Target?.GameObjectId==focusedTarget)Svc.Targets.Target=null;
        focusedTarget=0;
    }
    private long nextAttack;
    private bool ownsAutoAttack;
    public void StopOwnedAttack()
    {
        if(!ownsAutoAttack)return;
        ownsAutoAttack=false;
        if(Svc.Objects.LocalPlayer!=null && UIState.Instance()->WeaponState.AutoAttackState.IsAutoAttacking)
            ActionManager.Instance()->UseAction(ActionType.GeneralAction,1);
    }
    public void Mount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, 9);
    public void TakeOff() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, 2);
    public void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23);
}



