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
    private bool rubyMode;
    private bool legacyMode;
    private FarmScope legacyScope;
    private static readonly Dictionary<uint,int> NoLegacyDeaths = [];
    public bool IsRunning => recovery != null || Session.Running || Ruby.Running || Legacy.IsRunning || BRank.Running;
    private string cleanupError="";
    public bool CleanupFailed=>cleanupError.Length>0;
    public string State => (ShowingBRank ? BRank.State : recovery?.State ?? (legacyMode ? Legacy.State : rubyMode ? Ruby.State : Session.State))+(cleanupError.Length>0?"；"+cleanupError:"");
    public bool ShowingRuby => rubyMode;
    public IReadOnlyDictionary<uint,int> Deaths => legacyMode ? NoLegacyDeaths : rubyMode ? Ruby.Deaths : Session.Deaths;
    public FarmProfile? ActiveProfile { get; private set; }
    private FarmProgress Progress => rubyMode ? Ruby.Progress : Session.Progress;
    private long nextUpdate;
    public FarmController() { Session = new(host); Ruby = new(host); BRank = new(host); Legacy = new(false); legacyMode=Plugin.Configuration.SelectedFarm!=0;rubyMode=!legacyMode;Svc.Framework.Update += Update; }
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
            Phase=recovery!=null?"DeathRecovery":legacyMode?"OriginalPatrol":rubyMode?Ruby.Phase.ToString():"Farm",Ruby.CaveIndex,Ruby.CompletedVisits,Rotation=Plugin.Configuration.Rotation.ToString(),CombatStatus,
            Position=new{c.Position.X,c.Position.Y,c.Position.Z},c.Scope,SessionScope=legacyMode?legacyScope:rubyMode?Ruby.BoundScope:Session.BoundScope,
            FarmIndex=Plugin.Configuration.SelectedFarm,Names=ActiveProfile?.Names,
            c.Mounted,c.Flying,c.Diving,c.Combat,c.Ready,EngageDistance=host.EngageDistance,Deaths,SStop=sSpawn.Diagnostics,Navigation=legacyMode?LegacyDiagnostics():rubyMode?Ruby.NavigationDiagnostics:Session.NavigationDiagnostics});
    }
    public void Stop(string reason = "已停止")
    {
        if (ShowingBRank)
        {
            StopBRank(reason);
            return;
        }
        var wasRecovering=recovery!=null;
        recovery=null;
        recoveryPlan=null;
        recoveryCheckpoint=null;
        sSpawn.Disarm();
        if(wasRecovering && legacyMode)
            cleanupError=reason=="已停止" ? "" : reason;
        else
        {
            StopFarm(reason);
            if(legacyMode && reason!="已停止")cleanupError=reason;
        }
    }
    private bool StopFarm(string reason)
    {
        var stopped=true;
        try { if(legacyMode)Legacy.Stop();else try { Session.Stop(reason); } finally { Ruby.Stop(reason); } }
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
        rubyMode=profile.Ground;
        legacyMode=!rubyMode;
        cleanupError="";
        try{if(!resuming)sSpawn.Arm(profile,host.Context);}
        catch(Exception ex){Stop("S怪检测未能确认服务器／地图："+ex.Message);return false;}
        if(legacyMode)
        {
            ActiveProfile=null;
            try
            {
                if(checkpoint!=null)throw new InvalidOperationException("原版项目不使用红玉海进度恢复");
                legacyScope=host.Context.Scope;
                if(Plugin.Configuration.Rotation==RotationProvider.AE)Legacy.SetRotationCallbacks(null,null);
                else
                {
                    host.Rotation.Begin(Plugin.Configuration.Rotation,Plugin.Configuration.AllowRotationStart);
                    Legacy.SetRotationCallbacks(host.Rotation.SetCombat,FocusLegacyTarget);
                }
                Legacy.Start(plan.Points.Select(p=>(p.X,p.Y,p.Z)).ToList());
                recoveryPlan=plan;
                return true;
            }
            catch(Exception ex){Stop();cleanupError="启动失败："+ex.Message;Svc.Log.Error(ex,"LuckyStarMOGAI original patrol start failed");return false;}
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
            var started=rubyMode ? Ruby.Start(profile,Plugin.Configuration.RubyCaves,Environment.TickCount64) : Session.Start(profile, plan.Points, Environment.TickCount64);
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
        var c = host.Context;
        return host.Mobs.Where(m => names.Contains(m.NameId) && m.Hp > 0 && FarmSession.Finite(m.Position) &&
            Vector3.Distance(m.Position, c.Position) <= 120 && Math.Abs(m.Position.Y - c.Position.Y) <= 18)
            .Select(m => m.Position).Distinct().Take(80).ToList();
    }
    private void Update(IFramework framework)
    {
        if (BRank.Running) { TickBRank(Environment.TickCount64); return; }
        if(!IsRunning){if(legacyMode)Legacy.Tick(framework);return;}
        FarmContext? observedContext=null;
        try
        {
            var context=host.Context;
            observedContext=context;
            if(sSpawn.Check(context,()=>{host.BeginTick();return host.Mobs;},recovery!=null) is { } spawned)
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
            // Keep the original per-frame movement; only the requested stop check precedes it.
            if(Environment.TickCount64>=nextUpdate)
            {
                nextUpdate=Environment.TickCount64+50;
                if(host.Rotation.Begun && host.Rotation.CheckWhileReady() is { } error){Stop(error);return;}
            }
            Legacy.Tick(framework);
            return;
        }
        if(Environment.TickCount64<nextUpdate)return;
        nextUpdate = Environment.TickCount64 + 50;
        try
        {
            host.BeginTick();
            var context=host.Context;
            if(context.Ready && !context.Busy && host.Rotation.CheckWhileReady() is { } error){Stop(error);return;}
            if(Ruby.Running) Ruby.Tick(Environment.TickCount64); else Session.Tick(Environment.TickCount64);
        }
        catch (Exception ex) { Stop("运行中断："+ex.Message); Svc.Log.Error(ex, "LuckyStarMOGAI farm tick failed"); }
        finally { if(!IsRunning){sSpawn.Disarm();EndRotation();} }
        try
        {
            foreach(var name in Progress.TakeCompletedKinds())
                Notify($"{MobName(name)} 数量已完成（{Deaths.GetValueOrDefault(name)}/{ActiveProfile?.Goals?.GetValueOrDefault(name)}），将跳过该种类");
            if(!IsRunning && (rubyMode ? Ruby.Completed : Session.Completed))
                Notify($"{ActiveProfile?.Name}：已勾选小怪数量目标全部完成，已停止农怪。S 怪是否刷新仍受冷却等条件影响。");
            else if(!IsRunning && State.StartsWith("发现"))Notify(State);
        }
        catch(Exception ex){Svc.Log.Error(ex,"LuckyStarMOGAI notification failed");}
    }
    private void BeginRecovery(RecoveryPlan plan)
    {
        recoveryCheckpoint=rubyMode ? new(plan.Scope,plan.FarmIndex,plan.Profile.Names,new Dictionary<uint,int>(Deaths),DateTimeOffset.UtcNow) : null;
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
        OriginalPresetRoute=true,Legacy.DataIndex,Legacy.PosDistance,Legacy.WaitingFirst,
        Legacy.NeedToTakeOff,Legacy.ReadyToTheNextPos,PointCount=Legacy.CurrentList.Count,
        Goal=Legacy.DataIndex<Legacy.CurrentList.Count ? new{Legacy.CurrentList[Legacy.DataIndex].X,Legacy.CurrentList[Legacy.DataIndex].Y,Legacy.CurrentList[Legacy.DataIndex].Z} : new{X=0f,Y=0f,Z=0f}
    };
    private void FocusLegacyTarget()
    {
        host.BeginTick();
        var position=host.Context.Position;
        var target=host.Mobs.Where(m=>MobsData.Nameid.Contains(m.NameId) && m.Hp>0 && Vector3.Distance(position,m.Position)<=25)
            .OrderBy(m=>m.Id==Svc.Targets.Target?.GameObjectId ? -1 : Vector3.DistanceSquared(position,m.Position)).FirstOrDefault();
        if(target.Id!=0)host.Focus(target.Id);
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
    private IReadOnlyList<FarmMob>? tickMobs;
    public void BeginTick()=>tickMobs=null;
    private readonly GameRotationApi rotationApi = new();
    public CombatRotationSession Rotation { get; }
    public GameFarmHost()=>Rotation=new(rotationApi);
    public void Dispose(){try{Rotation.Dispose();}finally{StopOwnedAttack();rotationApi.Dispose();}}
    public float EngageDistance=>Rotation.Provider==RotationProvider.AE || Svc.Objects.LocalPlayer?.ClassJob.Value.Role is 3 or 4 ? 25 : 3;
    public bool ManagesCombatMovement=>Rotation.Provider!=RotationProvider.AE;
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
    public IReadOnlyList<FarmMob> Mobs => tickMobs ??= Svc.Objects.OfType<IBattleChara>()
        .Where(b => b.NameId is > 0 && b.EntityId != 0xE0000000)
        .Select(b => new FarmMob(b.GameObjectId, b.NameId, b.Position, b.CurrentHp, b.MaxHp, b.HitboxRadius)).ToList();
    public bool NavigationReady => Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady") is { HasFunction: true } gate && gate.InvokeFunc();
    public bool NavigationBusy => Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress").InvokeFunc() ||
        Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc();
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
        var b = Svc.Objects.FirstOrDefault(b => b.GameObjectId == id);
        if (b != null){focusedTarget=id;if(Svc.Targets.Target?.GameObjectId != id)Svc.Targets.Target = b;}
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



