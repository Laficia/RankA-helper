// Based on NiGuangOwO/LuckyStar; modified 2026-11-13. AGPL-3.0-or-later.
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using ECommons;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel.Sheets;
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
    private readonly GameCrossWorldTravelGateway travelGateway;
    private readonly CrossWorldTravelSession travel;
    private long nextTravelTick;
    private sealed record RecoveryPlan(FarmProfile Profile, Vector3[] Points, FarmScope Scope, int FarmIndex);
    private sealed record BRankRecoveryPlan(BRankMap Map, Dictionary<uint, int> Goals, Dictionary<uint, int> Kills, FarmScope Scope);
    private RecoveryPlan? recoveryPlan;
    private BRankRecoveryPlan? bRankRecoveryPlan;
    private FarmDeathRecovery? recovery;
    private FarmCheckpoint? recoveryCheckpoint;
    private readonly FarmProgress legacyProgress = new();
    private int consecutiveDeaths;
    private int lastTrackedTotalKills;
    private long nextDurabilityCheck;
    private bool durabilityWarned;
    private long nextBRankSRankCheck;
    private readonly HashSet<ulong> alertedBRankSRanks = [];
    private uint cachedSRankTerritory;
    private Dictionary<uint, string> cachedTerritorySRanks = [];
    public FarmSession Session { get; }
    public RubyPatrol Ruby { get; }
    public LegacyFarmController Legacy { get; }
    internal BRankPatrol BRank { get; }
    internal bool ShowingBRank { get; private set; }
    private bool legacyMode;
    private FarmScope legacyScope;
    private string legacyStatus = "未运行";
    private long? legacyLoadingSince;
    private long? sessionStartedAt;
    private TimeSpan? lastSessionDuration;
    private static readonly Dictionary<uint,int> NoLegacyDeaths = [];
    public bool IsRunning => recovery != null || Session.Running || Ruby.Running || Legacy.IsRunning || BRank.Running;
    public bool IsTraveling => travel.IsActive;
    public TravelRequest? ActiveTravel => travel.CurrentRequest;
    public string TravelState => travel.State;
    public bool HasCrossWorldSupport => travelGateway.HasLifestream || travelGateway.HasDailyRoutinesWorldTravel;
    public bool HasCrossDcSupport => travelGateway.HasLifestream;
    public TimeSpan? Elapsed => IsRunning && sessionStartedAt is { } start
        ? TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64 - start))
        : lastSessionDuration;
    public NavigationStatus NavigationStatus => host.GetNavigationStatus();
    public string NavigationEngineName => host.NavigationEngineName;
    public string NavigationSummary()
    {
        var s = host.GetNavigationStatus();
        var navexState = s.NavexLoaded ? (s.NavexReady ? "已装载/就绪" : "已装载/网格加载中") : "未装载";
        var vnavState = s.VnavLoaded ? (s.VnavReady ? "已装载/就绪" : "已装载/网格加载中") : "未装载";
        return $"当前寻路：{s.Summary}（自动优先 Navex，回退 vnavmesh）｜Navex：{navexState}｜vnavmesh：{vnavState}";
    }
    private string cleanupError="";
    public bool CleanupFailed=>cleanupError.Length>0;
    public string State
    {
        get
        {
            if (travel.IsActive) return travel.State;
            var state = recovery?.State ?? (ShowingBRank ? BRank.State : !legacyMode ? Ruby.State :
                legacyStatus.Length > 0 ? legacyStatus : Legacy.State);
            return CleanupFailed ? $"{state}；{cleanupError}" : state;
        }
    }
    public bool ShowingRuby => !legacyMode && !ShowingBRank;
    public IReadOnlyDictionary<uint, int> Deaths => ShowingRuby ? Ruby.Deaths : legacyMode ? legacyProgress.Deaths : NoLegacyDeaths;
    public int ConsecutiveDeaths => consecutiveDeaths;
    public FarmProfile? ActiveProfile { get; private set; }
    private FarmProgress Progress => Ruby.Progress;
    private long nextUpdate;

    public string CompactProgressText()
    {
        if (ShowingBRank && BRank.Selected.Count > 0)
            return string.Join(" · ", BRank.Selected.Select(m => $"{m.Label} {BRank.Kills.GetValueOrDefault(m.NameId)}/{BRank.GoalFor(m.NameId)}"));
        if (!ShowingBRank && ActiveProfile is { } active && active.Names.Length > 0)
        {
            var fallbackGoal = FarmProfiles.KillGoal(Plugin.Configuration.SelectedFarm);
            return string.Join(" · ", active.Names.Select(n =>
                $"{MobName(n)} {Deaths.GetValueOrDefault(n)}/{(active.Goals != null && active.Goals.TryGetValue(n, out var g) ? g : fallbackGoal)}"));
        }
        return "";
    }

    public bool TeleportToFarm(int farmIndex, out string message)
    {
        if (farmIndex < 0 || farmIndex >= FarmProfiles.Territories.Length)
        {
            message = "无效的农怪项目";
            return false;
        }
        if (IsRunning)
        {
            message = "请先停止当前运行中的任务再传送";
            return false;
        }
        var c = host.Context;
        if (!c.Ready || !c.LoggedIn || c.Loading || c.Dead || c.Busy || c.Combat || c.Casting)
        {
            message = "请先确保角色存活、脱战、未读条且加载完成";
            return false;
        }
        var territory = FarmProfiles.Territories[farmIndex];
        var err = gameRecovery.TryTeleport(territory);
        if (err != null)
        {
            message = err;
            Svc.Chat.PrintError("[LuckyStarMOGAI] " + err);
            Svc.Toasts.ShowError(err);
            return false;
        }
        message = $"正在传送至：{FarmProfiles.Titles[farmIndex]}";
        Svc.Chat.Print("[LuckyStarMOGAI] " + message);
        return true;
    }

    public bool StartCrossWorldTravel(int farmIndex, string targetWorld, out string message)
    {
        if (farmIndex < 0 || farmIndex >= FarmGateSpecs.All.Length)
        {
            message = "无效的农怪目标";
            return false;
        }
        if (IsRunning)
        {
            message = "请先停止当前运行中的农怪或 B 级狩猎任务再前往";
            Svc.Chat.PrintError("[LuckyStarMOGAI] " + message);
            Svc.Toasts.ShowError(message);
            return false;
        }
        if (travel.IsActive)
            travel.Cancel("切换至新的前往目标");

        var spec = FarmGateSpecs.All[farmIndex];
        var obs = CaptureTravelObservation();
        var currentDc = FarmGateSpecs.DcOfWorld(obs.CurrentWorld);
        var targetDc = FarmGateSpecs.DcOfWorld(targetWorld);
        var isCrossDc = !string.IsNullOrEmpty(currentDc) && !string.IsNullOrEmpty(targetDc) &&
                        !string.Equals(currentDc, targetDc, StringComparison.Ordinal);
        var req = new TravelRequest(farmIndex, targetWorld, targetDc, spec.TerritoryId, spec.TerritoryName, spec.ChineseName, isCrossDc);

        var ok = travel.Start(req, obs, Environment.TickCount64, out message);
        nextTravelTick = 0;
        if (ok)
        {
            Svc.Chat.Print("[LuckyStarMOGAI] " + message);
            Svc.Toasts.ShowNormal(message);
        }
        else
        {
            Svc.Chat.PrintError("[LuckyStarMOGAI] " + message);
            Svc.Toasts.ShowError(message);
        }
        return ok;
    }

    public void CancelTravel(string reason = "已取消自动前往")
    {
        if (!travel.IsActive) return;
        travel.Cancel(reason);
        Svc.Chat.Print("[LuckyStarMOGAI] " + reason);
    }

    private TravelObservation CaptureTravelObservation()
    {
        var c = host.Context;
        var currentWorld = Svc.Objects.LocalPlayer?.CurrentWorld.ValueNullable?.Name.ToString() ?? "";
        var busy = c.Busy || (c.Ready && !c.Dead && GenericHelpers.IsOccupied()) ||
                   Svc.Condition[ConditionFlag.Crafting] || Svc.Condition[ConditionFlag.PreparingToCraft];
        return new(
            c.LoggedIn,
            c.Ready,
            c.Loading,
            busy,
            c.Dead,
            c.Combat,
            c.Casting,
            Svc.Condition[ConditionFlag.BoundByDuty],
            travelGateway.IsLifestreamBusy(),
            currentWorld,
            c.Scope.Territory);
    }

    public FarmController()
    {
        travelGateway = new(gameRecovery);
        travel = new(travelGateway);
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
        var navStatus=host.GetNavigationStatus();
        var elapsedSec=Elapsed is { } span ? Math.Round(span.TotalSeconds,1) : 0;
        if (ShowingBRank)
            return JsonSerializer.Serialize(new { Running = IsRunning, State, Version = typeof(FarmController).Assembly.GetName().Version?.ToString(),
                Phase = recovery != null ? "DeathRecovery" : "BRankPatrol", ElapsedSeconds = elapsedSec, ConsecutiveDeaths = consecutiveDeaths,
                NavigationEngine = new { Engine = navStatus.EngineLabel, navStatus.Summary, navStatus.NavexLoaded, navStatus.VnavLoaded, navStatus.Ready, navStatus.Locked, navStatus.BuildProgress, navStatus.LastTerminationReason },
                Position = new { c.Position.X, c.Position.Y, c.Position.Z }, c.Scope, SessionScope = BRank.Scope,
                Rotation = Plugin.Configuration.Rotation.ToString(), CombatStatus, c.Mounted, c.Flying, c.Diving, c.Combat, c.Ready,
                Names = BRank.Selected.Select(mark => mark.NameId), BRank.KillGoal, Goals = BRank.GoalMap, Kills = BRank.Kills, Navigation = BRank.Diagnostics });
        return JsonSerializer.Serialize(new{Running=IsRunning,State,Version=typeof(FarmController).Assembly.GetName().Version?.ToString(),
            Phase=recovery!=null?"DeathRecovery":legacyMode?"OriginalPatrol":Ruby.Phase.ToString(),ElapsedSeconds=elapsedSec,ConsecutiveDeaths=consecutiveDeaths,
            NavigationEngine=new{Engine=navStatus.EngineLabel,navStatus.Summary,navStatus.NavexLoaded,navStatus.VnavLoaded,navStatus.Ready,navStatus.Locked,navStatus.BuildProgress,navStatus.LastTerminationReason},
            Ruby.CaveIndex,Ruby.CompletedVisits,Rotation=Plugin.Configuration.Rotation.ToString(),CombatStatus,
            Position=new{c.Position.X,c.Position.Y,c.Position.Z},c.Scope,SessionScope=legacyMode?legacyScope:Ruby.BoundScope,
            FarmIndex=Plugin.Configuration.SelectedFarm,Names=ActiveProfile?.Names,
            c.Mounted,c.Flying,c.Diving,c.Combat,c.Ready,EngageDistance=host.EngageDistance,Deaths,SStop=sSpawn.Diagnostics,Navigation=legacyMode?LegacyDiagnostics():Ruby.NavigationDiagnostics});
    }
    public void Stop(string reason = "已停止")
    {
        if (travel.IsActive) travel.Cancel("已停止自动前往");
        if (ShowingBRank)
        {
            recovery = null;
            bRankRecoveryPlan = null;
            consecutiveDeaths = 0;
            StopBRank(reason);
            return;
        }
        recovery=null;
        recoveryPlan=null;
        bRankRecoveryPlan=null;
        recoveryCheckpoint=null;
        consecutiveDeaths=0;
        sSpawn.Disarm();
        try { StopFarm(reason); }
        finally { RecordSessionEnd(); host.UnlockNavigation(); }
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
        if(IsRunning || travel.IsActive) return false;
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
        if (host.LockNavigation() == NavigationBackend.None)
        {
            Stop("未检测到可用的寻路插件，请安装并启用 Navex 或国服 vnavmesh");
            return false;
        }
        if (!host.NavigationReady || !host.MovementAllowed)
        {
            Stop($"请等待 {host.NavigationEngineName} 网格就绪并允许移动");
            return false;
        }
        try{if(!resuming)sSpawn.Arm(profile,host.Context);}
        catch(Exception ex){Stop("S怪检测未能确认服务器／地图："+ex.Message);return false;}
        if (!resuming)
        {
            consecutiveDeaths = 0;
            lastTrackedTotalKills = 0;
            durabilityWarned = false;
            nextDurabilityCheck = 0;
        }
        if(legacyMode)
        {
            try
            {
                if(checkpoint!=null)throw new InvalidOperationException("原版项目不使用红玉海进度恢复");
                if(host.NavigationBusy)throw new InvalidOperationException($"{host.NavigationEngineName} 正在移动，请先停止其他路线");
                legacyScope=host.Context.Scope;
                var legacyGoal = FarmProfiles.KillGoal(plan.FarmIndex);
                var legacyProfile = profile with { Goals = profile.Names.ToDictionary(n => n, _ => legacyGoal) };
                if (!resuming) legacyProgress.Reset(legacyProfile);
                ActiveProfile = legacyProfile;
                var useAe = Plugin.Configuration.Rotation == RotationProvider.AE;
                if (useAe) Legacy.SetRotationCallbacks(null, null);
                else
                {
                    host.Rotation.Begin(Plugin.Configuration.Rotation,Plugin.Configuration.AllowRotationStart);
                    Legacy.SetRotationCallbacks(host.Rotation.SetCombat, () => FocusLegacyTarget(profile.Names));
                }
                Legacy.Start(plan.Points.Select(p => (p.X, p.Y, p.Z)).ToList(), useAe ? null : profile.Names);
                recoveryPlan=plan;
                if(!resuming) { RecordSessionStart(); CheckDurability(Environment.TickCount64, force: true); }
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
            if(!started){sSpawn.Disarm();host.UnlockNavigation();return false;}
            if(checkpoint!=null)Progress.RestoreDeaths(checkpoint.Deaths);
            host.Rotation.Begin(Plugin.Configuration.Rotation,Plugin.Configuration.AllowRotationStart);
            recoveryPlan=plan;
            if(!resuming) { RecordSessionStart(); CheckDurability(Environment.TickCount64, force: true); }
            return true;
        }
        catch (Exception ex) { Stop("启动失败："+ex.Message); Svc.Log.Error(ex, "LuckyStarMOGAI start failed"); return false; }
    }
    internal bool StartBRank(BRankMap map, IReadOnlyCollection<uint> names, int killGoal)
    {
        var goals = new Dictionary<uint, int>(names.Count);
        foreach (var id in names) goals[id] = killGoal;
        return StartBRank(map, goals);
    }
    internal bool StartBRank(BRankMap map, IReadOnlyDictionary<uint, int> markGoals, IReadOnlyDictionary<uint, int>? restoredKills = null, bool resuming = false)
    {
        if (IsRunning || travel.IsActive) return false;
        ShowingBRank = true;
        ActiveProfile = null;
        cleanupError = "";
        if (!resuming)
        {
            consecutiveDeaths = 0;
            lastTrackedTotalKills = 0;
            durabilityWarned = false;
            nextDurabilityCheck = 0;
            alertedBRankSRanks.Clear();
            bRankRecoveryPlan = null;
        }
        try
        {
            if (host.LockNavigation() == NavigationBackend.None)
            {
                StopBRank("未检测到可用的寻路插件，请安装并启用 Navex 或国服 vnavmesh");
                return false;
            }
            var combatError = CombatAvailability;
            if (combatError.Length > 0)
            {
                StopBRank("无法开始 B 级狩猎：" + combatError);
                return false;
            }
            if (!BRank.Start(map, markGoals, restoredKills))
            {
                host.UnlockNavigation();
                return false;
            }
            host.Rotation.Begin(Plugin.Configuration.Rotation, Plugin.Configuration.AllowRotationStart);
            bRankRecoveryPlan = new(map, new Dictionary<uint, int>(markGoals), new Dictionary<uint, int>(BRank.Kills), BRank.Scope);
            if (!resuming)
            {
                RecordSessionStart();
                CheckDurability(Environment.TickCount64, force: true);
                var targetDesc = string.Join("、", BRank.Selected.Select(m => $"{m.Label} {BRank.GoalFor(m.NameId)} 次"));
                Notify($"B 级狩猎已启动（{host.NavigationEngineName}）：{map.Label}，目标 {targetDesc}", sound: false);
            }
            nextUpdate = 0;
            nextBRankSRankCheck = 0;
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
            RecordSessionEnd();
            host.UnlockNavigation();
            if (!CleanupFailed) cleanupError = "导航或目标释放失败，请再次点停止";
            return;
        }
        EndRotation();
        RecordSessionEnd();
        host.UnlockNavigation();
    }
    private void TickBRank(long now)
    {
        if (now < nextUpdate) return;
        nextUpdate = now + 100;
        try
        {
            host.BeginTick();
            var context = host.Context;
            if (Plugin.Configuration.BRankDeathRecovery && bRankRecoveryPlan is { } plan &&
                FarmDeathRecovery.CanBegin(context, plan.Scope))
            {
                BeginBRankRecovery(plan);
                return;
            }
            if (CheckBRankTerritorySRank(context, now)) return;
            CheckDurability(now, force: false);
            if (context.Ready && !context.Busy && host.Rotation.CheckWhileReady() is { } error)
                StopBRank(error);
            else
            {
                BRank.Tick(now);
                var killsNow = BRank.Kills.Values.Sum();
                if (killsNow > lastTrackedTotalKills) { lastTrackedTotalKills = killsNow; consecutiveDeaths = 0; }
                if (!BRank.Running) { bRankRecoveryPlan = null; EndRotation(); RecordSessionEnd(); host.UnlockNavigation(); }
            }
        }
        catch (Exception ex)
        {
            StopBRank("B 级狩猎中断：" + ex.Message);
            Svc.Log.Error(ex, "LuckyStarMOGAI B-rank tick failed");
        }
        if (!BRank.Running && recovery == null) Notify(State, sound: true);
    }
    private bool CheckBRankTerritorySRank(FarmContext context, long now)
    {
        if (!Plugin.Configuration.AlertSRankDuringBRank && !Plugin.Configuration.StopBRankOnSRank) return false;
        if (!context.Ready || context.Loading || context.Scope.Territory == 0 || now < nextBRankSRankCheck) return false;
        nextBRankSRankCheck = now + 200;
        if (cachedSRankTerritory != context.Scope.Territory)
        {
            cachedSRankTerritory = context.Scope.Territory;
            cachedTerritorySRanks = LoadTerritorySRanks(context.Scope.Territory);
        }
        if (cachedTerritorySRanks.Count == 0) return false;
        foreach (var mob in host.Mobs)
        {
            if (mob.Hp == 0 || !cachedTerritorySRanks.TryGetValue(mob.NameId, out var sName)) continue;
            if (!alertedBRankSRanks.Add(mob.Id)) continue;
            if (Plugin.Configuration.StopBRankOnSRank)
            {
                Stop($"B 级狩猎中发现本图 S 怪：{sName}，已自动停止");
                Notify(State, sound: true);
                return true;
            }
            Notify($"B 级狩猎途中发现本图活着的 S 怪：{sName}！", sound: true);
            break;
        }
        return false;
    }
    private static Dictionary<uint, string> LoadTerritorySRanks(uint territoryId)
    {
        var result = new Dictionary<uint, string>();
        try
        {
            var territory = Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territoryId);
            var notorious = territory?.NotoriousMonsterTerritory.ValueNullable;
            if (notorious == null) return result;
            var names = Svc.Data.GetExcelSheet<BNpcName>();
            foreach (var link in notorious.Value.NotoriousMonsters)
            {
                if (link.ValueNullable is not { Rank: 3 } nm || nm.BNpcName.RowId == 0) continue;
                var label = names.GetRowOrDefault(nm.BNpcName.RowId)?.Singular.ToString();
                if (!string.IsNullOrWhiteSpace(label)) result[nm.BNpcName.RowId] = label;
            }
        }
        catch { }
        return result;
    }
    private void CheckDurability(long now, bool force)
    {
        var threshold = Plugin.Configuration.DurabilityWarningThreshold;
        if (threshold <= 0) return;
        if (!force && now < nextDurabilityCheck) return;
        nextDurabilityCheck = now + 30_000;
        try
        {
            var snap = EquipmentDurability.Inspect(threshold);
            if (!snap.HasEquipped) return;
            if (snap.LowCount > 0)
            {
                if (!durabilityWarned)
                {
                    durabilityWarned = true;
                    Notify($"装备耐久偏低：有 {snap.LowCount} 件装备耐久度 <= {threshold}%（最低 {snap.LowestPercent}%），请及时修理！", sound: true);
                }
            }
            else durabilityWarned = false;
        }
        catch { }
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
        if (travel.IsActive)
        {
            var now = Environment.TickCount64;
            if (now >= nextTravelTick)
            {
                nextTravelTick = now + 200;
                try
                {
                    var stage = travel.Tick(CaptureTravelObservation(), now);
                    if (stage == TravelStage.Arrived) Notify(travel.State, sound: true);
                    else if (stage == TravelStage.Failed)
                    {
                        Svc.Chat.PrintError("[LuckyStarMOGAI] " + travel.State);
                        Svc.Toasts.ShowError(travel.State);
                    }
                }
                catch (Exception ex)
                {
                    Svc.Log.Error(ex, "LuckyStarMOGAI cross-world travel tick failed");
                    travel.Cancel("自动前往异常已停止：" + ex.Message);
                }
            }
            return;
        }
        if (BRank.Running) { TickBRank(Environment.TickCount64); return; }
        if (!IsRunning) return;
        host.BeginTick();
        if (recovery is { } activeBRankRecovery && bRankRecoveryPlan is { } pendingBRankPlan && ShowingBRank)
        {
            TickBRankRecovery(activeBRankRecovery, pendingBRankPlan, host.Context);
            return;
        }
        FarmContext? observedContext=null;
        try
        {
            var context=host.Context;
            observedContext=context;
            if(sSpawn.Check(context,()=>host.Mobs,recovery!=null) is { } spawned)
            {Stop(spawned);Notify(spawned, sound: true);return;}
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
            CheckDurability(Environment.TickCount64, force: false);
            if(Ruby.Running) Ruby.Tick(Environment.TickCount64); else Session.Tick(Environment.TickCount64);
            var rubyKills = Ruby.Deaths.Values.Sum();
            if (rubyKills > lastTrackedTotalKills) { lastTrackedTotalKills = rubyKills; consecutiveDeaths = 0; }
        }
        catch (Exception ex) { Stop("运行中断："+ex.Message); Svc.Log.Error(ex, "LuckyStarMOGAI farm tick failed"); }
        finally { if(!IsRunning){sSpawn.Disarm();EndRotation();RecordSessionEnd();host.UnlockNavigation();} }
        try
        {
            foreach(var name in Progress.TakeCompletedKinds())
                Notify($"{MobName(name)} 数量已完成（{Deaths.GetValueOrDefault(name)}/{ActiveProfile?.Goals?.GetValueOrDefault(name)}），将跳过该种类", sound: true);
            if(!IsRunning && Ruby.Completed)
                Notify($"{ActiveProfile?.Name}：已勾选小怪数量目标全部完成，已停止农怪。S 怪是否刷新仍受冷却等条件影响。", sound: true);
            else if(!IsRunning && State.StartsWith("发现"))Notify(State, sound: true);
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
            CheckDurability(now, force: false);
            legacyProgress.Observe(host.Mobs);
            var legKills = legacyProgress.Deaths.Values.Sum();
            if (legKills > lastTrackedTotalKills) { lastTrackedTotalKills = legKills; consecutiveDeaths = 0; }
            if (Plugin.Configuration.StopLegacyOnGoal && legacyProgress.Completed)
            {
                Stop($"{ActiveProfile?.Name}：已勾选小怪观测数量达标，自动停止农怪");
                Notify(State, sound: true);
                return;
            }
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
        consecutiveDeaths++;
        var limit = Plugin.Configuration.MaxDeathRecoveries;
        if (consecutiveDeaths > limit)
        {
            Stop($"单次会话已连续死亡 {consecutiveDeaths} 次（超过上限 {limit} 次），触发熔断保护并已停止，请检查职业或装备");
            Notify(State, sound: true);
            return;
        }
        recoveryCheckpoint=ShowingRuby ? new(plan.Scope,plan.FarmIndex,plan.Profile.Names,new Dictionary<uint,int>(Deaths),DateTimeOffset.UtcNow) : null;
        if(!StopFarm($"已死亡（第 {consecutiveDeaths}/{limit} 次），准备返回复活点"))
        {
            Stop("导航或循环未能释放，农怪已停止");
            return;
        }
        host.ClearTarget();
        cleanupError="";
        gameRecovery.Reset();
        recovery=new(plan.Scope,Environment.TickCount64);
    }
    private void BeginBRankRecovery(BRankRecoveryPlan plan)
    {
        consecutiveDeaths++;
        var limit = Plugin.Configuration.MaxDeathRecoveries;
        if (consecutiveDeaths > limit)
        {
            Stop($"B 级狩猎单次会话已连续死亡 {consecutiveDeaths} 次（超过上限 {limit} 次），触发熔断保护并已停止");
            Notify(State, sound: true);
            return;
        }
        bRankRecoveryPlan = plan with { Kills = new Dictionary<uint, int>(BRank.Kills) };
        try { BRank.Stop($"已死亡（第 {consecutiveDeaths}/{limit} 次），准备返回复活点"); }
        catch { }
        EndRotation();
        host.ClearTarget();
        cleanupError = "";
        gameRecovery.Reset();
        recovery = new(plan.Scope, Environment.TickCount64);
    }
    private void TickBRankRecovery(FarmDeathRecovery currentRecovery, BRankRecoveryPlan plan, FarmContext context)
    {
        try
        {
            if (context.Ready && !context.Dead && GenericHelpers.IsOccupied())
                context = context with { Busy = true };
            var result = currentRecovery.Tick(context, Environment.TickCount64, true,
                gameRecovery.TryReturnHome, () => gameRecovery.TryTeleport(plan.Scope.Territory),
                () => host.NavigationReady && host.MovementAllowed && !host.NavigationBusy);
            if (result == RecoveryAction.Waiting) return;
            if (result == RecoveryAction.Failed)
            {
                Stop(currentRecovery.State);
                Notify(currentRecovery.State, sound: true);
                return;
            }
            recovery = null;
            if (StartBRank(plan.Map, plan.Goals, plan.Kills, resuming: true))
                Notify("已复活并返回原地图，保留进度继续 B 级狩猎", sound: false);
            else
                Notify("死亡恢复后无法继续 B 级狩猎：" + State, sound: true);
        }
        catch (Exception ex)
        {
            Stop("B 级狩猎死亡恢复失败，已停止");
            Svc.Log.Error(ex, "LuckyStarMOGAI B-rank death recovery failed");
            Notify(State, sound: true);
        }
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
    private void RecordSessionStart()
    {
        sessionStartedAt = Environment.TickCount64;
        lastSessionDuration = null;
    }
    private void RecordSessionEnd()
    {
        if (sessionStartedAt is not { } start) return;
        lastSessionDuration = TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64 - start));
        sessionStartedAt = null;
    }
    private static void Notify(string message, bool sound = false)
    {
        Svc.Chat.Print("[LuckyStarMOGAI] "+message);
        Svc.Toasts.ShowNormal(message);
        if (sound && Plugin.Configuration.PlayNotificationSound)
        {
            try { UIGlobals.PlaySoundEffect(6); }
            catch { }
        }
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
    private readonly NavigationRouter navigation = new(new NavexNavigationProvider(), new VnavmeshNavigationProvider());
    public CombatRotationSession Rotation { get; }
    public GameFarmHost()=>Rotation=new(rotationApi);
    public void Dispose(){try{Rotation.Dispose();}finally{StopOwnedAttack();rotationApi.Dispose();navigation.Unlock();}}
    public NavigationStatus GetNavigationStatus() => navigation.GetStatus();
    public NavigationBackend LockNavigation() => navigation.Lock();
    public void UnlockNavigation() => navigation.Unlock();
    public string NavigationEngineName => navigation.EngineName;
    public bool PreferHostFlight => navigation.PreferHostFlight;
    public string? LastNavigationTermination => navigation.LastTerminationReason;
    public bool? HasGroundLineOfSight(Vector3 from, Vector3 to) => navigation.HasGroundLineOfSight(from, to);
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
                if (obj is not IBattleChara b || b.ObjectKind != ObjectKind.BattleNpc || b.EntityId == 0xE0000000) continue;
                var nameId = b.NameId;
                if (nameId != 0)
                    tickMobs.Add(new(b.GameObjectId, nameId, b.Position, b.CurrentHp, b.MaxHp, b.HitboxRadius));
            }
            mobsLoaded = true;
            return tickMobs;
        }
    }
    public bool NavigationReady => navigation.NavigationReady;
    public bool PathRunning => navigation.PathRunning;
    public bool NavigationBusy => navigation.NavigationBusy;
    public Vector3? NavigationPoint(Vector3 candidate, bool fly) => navigation.NavigationPoint(candidate, fly);
    public void ReportNavigation(string message)
    {
        var c = Context;
        Svc.Log.Information($"[LuckyStar/{navigation.EngineName}] {message}，位置 {c.Position}，{c.Scope}，骑乘 {c.Mounted}，飞行 {c.Flying}，潜水 {c.Diving}");
    }
    public bool MovementAllowed => navigation.MovementAllowed;
    public bool Move(Vector3 p, bool fly) => navigation.Move(p, fly);
    public Vector3? GroundPoint(Vector3 position) => navigation.GroundPoint(position);
    public bool MoveDirect(Vector3 p, bool fly) => navigation.MoveDirect(p, fly);
    public void StopMovement() => navigation.StopMovement();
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



