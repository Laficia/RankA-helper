using HuntHelper;
using HuntHelper.Managers.Automation;
using HuntHelper.Managers.Hunts.Models;
using Newtonsoft.Json;
using System.Numerics;

internal static class MultiWorldPatrolChecks
{
    public static readonly (string Name,Action Run)[] Tests =
    [
        ("multi-world visits follow checkbox insertion order and run every map on each world", VisitOrder),
        ("already being on the first selected world requires no Lifestream request", CurrentFirst),
        ("travel scans nothing during busy logout loading intermediate worlds or premature arrival", TravelWait),
        ("idle travel waits through logout and loading and releases only after the expected world is ready", IdleDuringTransition),
        ("wrong-world idle grace restarts after another busy period and is bounded by the overall travel deadline", IdleGrace),
        ("travel failure missing IPC unsupported destination and busy plugin prevent starting", Preconditions),
        ("rejected transfer does not scan or abort somebody else's Lifestream job", Rejected),
        ("Stop cancels only a transfer owned by this patrol and cannot restart after arrival", StopTransfer),
        ("combat timeout plugin removal and wrong-world idle stop the multi-world queue", TravelFailure),
        ("an unexpected manual world change during scanning still stops", UnexpectedWorld),
        ("world selections are frozen at Start and duplicate server IDs run once", Snapshot),
        ("single-world mode remains independent of missing Lifestream", SingleWorld),
        ("new finder uses DR coverage, multi-world and Lifestream while explicit zero preferences survive reload", Preferences),
        ("recording skips unselected maps, remote worlds and transfers", RecordingScope),
        ("a completed first-world record set never leaks into a subsequent world's counts", RecordIsolation),
    ];
    private static readonly HuntTrainWorld A=new(101,"A服","测试",0),B=new(102,"B服","测试",0),C=new(103,"C服","测试",0);
    private static PatrolRoute Route(uint territory=10)=>new(){TerritoryId=territory,MapId=territory+10,Expansion=1,
        Points=new(){new(){Position=new Vector3(100,0,0)}}};
    private static PatrolOptions Options(params HuntTrainWorld[] worlds)=>new(){Worlds=worlds.ToList(),Mount=false,Takeoff=false,Radius=10,WaitMs=1000,RecheckMissingOnce=false};
    private static void Check(bool ok){if(!ok)throw new Exception("Multi-world patrol assertion failed");}
    private sealed class Host:IPatrolHost
    {
        public PatrolContext Context{get;set;}=new(101,10,20,1,Vector3.Zero,true,true,false,false);
        public bool Navigating{get;set;}
        public string NavigationMessage=>"停止";
        public string WorldTravelError{get;set;}="";
        public string WorldTravelName => "Lifestream";
        public string WorldTravelStopHint => WorldTravelBusy ? "本次跨服已取消" : "";
        public bool WorldTravelBusy{get;set;}
        public string Problem="";
        public bool Accept=true;
        public List<uint> Changes=new(),ScannedWorlds=new();
        public int Aborts,Releases,Moves,Teleports;
        public IReadOnlyList<PatrolDetection> Known=Array.Empty<PatrolDetection>();
        public string WorldVisitProblem(HuntTrainWorld w)=>Problem;
        public bool ChangeWorld(HuntTrainWorld w,out string error){Changes.Add(w.WorldID);error=Accept?"":"拒绝";WorldTravelBusy=Accept;return Accept;}
        public void AbortWorldTravel(){Aborts++;WorldTravelBusy=false;}
        public void ReleaseWorldTravel(){Releases++;}
        public bool Teleport(PatrolRoute r,out string error){Teleports++;Context=Context with{Territory=r.TerritoryId,Map=r.MapId};error="";return true;}
        public bool PrepareMount(bool m,bool f,out string message){message="";return true;}
        public bool Move(PatrolRoute r,PatrolPoint p,out Vector3 destination,out string error){Moves++;destination=p.Position!.Value;Context=Context with{Position=destination};error="";Navigating=true;return true;}
        public void StopNavigation(){Navigating=false;}
        public IReadOnlyList<PatrolDetection> Scan(bool a,bool b){ScannedWorlds.Add(Context.World);return Array.Empty<PatrolDetection>();}
        public IReadOnlyList<PatrolDetection> KnownDetections(bool a,bool b)=>Known;
        public void Arrive(uint world){WorldTravelBusy=false;Context=Context with{World=world,Ready=true,LoggedIn=true};}
    }
    private static void VisitOrder()
    {
        var h=new Host();var s=new PatrolSession(h);Check(s.Start(new[]{Route(),Route(11)},Options(C,B),0));
        long now=0;var seenMaps=new HashSet<(uint,uint)>();
        for(var i=0;i<60&&s.Active;i++)
        {
            s.Tick(now);if(s.State==PatrolState.ChangingWorld){h.Arrive(s.TargetWorld!.WorldID);s.Tick(++now);}
            if(s.State is PatrolState.PreparingMove or PatrolState.Moving or PatrolState.Scanning)seenMaps.Add((h.Context.World,h.Context.Territory));
            now+=1100;
        }
        Check(s.State==PatrolState.Completed && h.Changes.SequenceEqual(new uint[]{103,102}) && h.Releases==2 && h.Aborts==0);
        Check(seenMaps.SetEquals(new(uint,uint)[]{(103,10),(103,11),(102,10),(102,11)}) && h.ScannedWorlds.All(w=>w is 102 or 103));
    }
    private static void RecordingScope()
    {
        var host = new Host();
        var session = new PatrolSession(host);
        Check(session.Start([Route()], Options(A), 0));
        Check(session.AcceptsRecording(101, 10, true));
        Check(!session.AcceptsRecording(102, 10, true) && !session.AcceptsRecording(101, 11, true));
        session.Stop();
        Check(!session.AcceptsRecording(101, 10, true));
        var (travel, visiting) = Transfer();
        Check(!visiting.AcceptsRecording(101, 10, true) && !visiting.AcceptsRecording(102, 10, true));
        travel.Arrive(102);
        visiting.Tick(1);
        Check(visiting.AcceptsRecording(102, 10, true) && !visiting.AcceptsRecording(101, 10, true));
    }
    private static void CurrentFirst()
    {var h=new Host();var s=new PatrolSession(h);Check(s.Start(new[]{Route()},Options(A),0));s.Tick(0);s.Tick(1);Check(h.Changes.Count==0 && s.State==PatrolState.PreparingMove);}
    private static (Host,PatrolSession) Transfer()
    {var h=new Host();var s=new PatrolSession(h);Check(s.Start(new[]{Route()},Options(B),0));s.Tick(0);Check(s.State==PatrolState.ChangingWorld);return(h,s);}
    private static void TravelWait()
    {
        var(h,s)=Transfer();h.Context=h.Context with{LoggedIn=false,Ready=false,World=0};s.Tick(1);
        h.Context=h.Context with{LoggedIn=true,Ready=true,World=103};s.Tick(2);
        h.Context=h.Context with{World=102};s.Tick(3);Check(h.ScannedWorlds.Count==0 && h.Moves==0);
        h.WorldTravelBusy=false;h.Context=h.Context with{Ready=false};s.Tick(4);Check(s.State==PatrolState.ChangingWorld);
        h.Context=h.Context with{Ready=true};s.Tick(5);Check(s.State==PatrolState.PreparingMap && h.ScannedWorlds.Count==0);
        s.Tick(6);Check(h.ScannedWorlds.SequenceEqual(new uint[]{102}));
    }
    private static void Preconditions()
    {
        foreach(var h in new[]{new Host{WorldTravelError="未安装"},new Host{Problem="不可访问"},new Host{WorldTravelBusy=true}})
        {var s=new PatrolSession(h);Check(!s.Start(new[]{Route()},Options(B),0) && h.Changes.Count==0 && h.Aborts==0);}
    }
    private static void IdleDuringTransition()
    {
        var (h,s) = Transfer();
        Check(s.Message.Contains(h.WorldTravelName));
        h.WorldTravelBusy=false;
        s.Tick(1);
        h.Context=h.Context with { LoggedIn=false, Ready=false, World=0, InCombat=true, Dead=true };
        h.WorldTravelError="接口暂不可用";
        s.Tick(19000); s.Tick(90000);
        h.Context=h.Context with { LoggedIn=true, Ready=true, InCombat=false, Dead=false };
        s.Tick(94000);
        Check(s.State==PatrolState.ChangingWorld && h.Aborts==0 && h.Releases==0);
        h.Context=h.Context with { World=C.WorldID }; h.WorldTravelError="";
        s.Tick(100000);
        h.Context=h.Context with { Ready=false, World=B.WorldID };
        s.Tick(130000);
        Check(s.State==PatrolState.ChangingWorld && h.ScannedWorlds.Count==0);
        h.Context=h.Context with { Ready=true };
        s.Tick(130001); s.Tick(130002);
        Check(h.Releases==1 && h.Aborts==0 && h.ScannedWorlds.SequenceEqual(new[]{B.WorldID}));
    }
    private static void IdleGrace()
    {
        var (h,s) = Transfer();
        h.WorldTravelBusy=false; s.Tick(1); s.Tick(9999);
        Check(s.State==PatrolState.ChangingWorld);
        h.WorldTravelBusy=true; s.Tick(10001);
        h.WorldTravelBusy=false; s.Tick(60000); s.Tick(62999);
        Check(s.State==PatrolState.ChangingWorld);
        h.Context=h.Context with { Ready=false }; s.Tick(63001);
        h.Context=h.Context with { Ready=true, World=C.WorldID };
        s.Tick(120000); s.Tick(122999);
        Check(s.State==PatrolState.ChangingWorld);
        s.Tick(123000);
        Check(!s.Active && h.Aborts==1 && h.Releases==0 && h.ScannedWorlds.Count==0 && s.Message.Contains(h.WorldTravelName));

        (h,s)=Transfer();
        h.WorldTravelBusy=false; h.Context=h.Context with { LoggedIn=false, World=0 };
        s.Tick(599999); Check(s.Active);
        s.Tick(600000);
        Check(!s.Active && h.Aborts==1 && h.Releases==0 && s.Message.Contains(h.WorldTravelName) && s.Message.Contains("超时"));
    }
    private static void Rejected()
    {var h=new Host{Accept=false};var s=new PatrolSession(h);Check(s.Start(new[]{Route()},Options(B),0));s.Tick(0);Check(!s.Active && h.Aborts==0 && h.ScannedWorlds.Count==0);}
    private static void StopTransfer()
    {var(h,s)=Transfer();s.Stop();h.Arrive(102);s.Tick(100);Check(h.Aborts==1 && h.Moves==0 && h.ScannedWorlds.Count==0 && s.Message.Contains("本次跨服已取消"));s.Stop();Check(h.Aborts==1);}
    private static void TravelFailure()
    {
        var(h,s)=Transfer();h.Context=h.Context with{InCombat=true};s.Tick(1);Check(s.Active&&s.State==PatrolState.PausedCombat&&h.Aborts==1);
        h.Context=h.Context with{InCombat=false};s.Tick(2);Check(s.Active&&s.State==PatrolState.PreparingWorld);
        (h,s)=Transfer();s.Tick(600000);Check(!s.Active&&h.Aborts==1);
        (h,s)=Transfer();h.WorldTravelError="插件已卸载";s.Tick(1);Check(!s.Active&&h.Aborts==1);
        (h,s)=Transfer();s.Tick(1);h.WorldTravelBusy=false;s.Tick(4000);Check(s.Active);s.Tick(7000);Check(!s.Active && h.ScannedWorlds.Count==0);
    }
    private static void UnexpectedWorld()
    {var h=new Host();var s=new PatrolSession(h);Check(s.Start(new[]{Route()},Options(A),0));s.Tick(0);s.Tick(1);h.Context=h.Context with{World=103};s.Tick(2);Check(!s.Active && h.ScannedWorlds.All(w=>w==101));}
    private static void Snapshot()
    {
        var h=new Host();var s=new PatrolSession(h);var options=Options(B,B,C);Check(s.Start(new[]{Route()},options,0));options.Worlds.Clear();
        Check(s.WorldCount==2 && s.TargetWorld!.WorldID==102);s.Tick(0);Check(h.Changes.Single()==102);
    }
    private static void SingleWorld()
    {var h=new Host{WorldTravelError="未安装"};var s=new PatrolSession(h);Check(s.Start(new[]{Route()},Options(),0));s.Tick(0);s.Tick(1);Check(h.Moves==1&&h.Changes.Count==0);}
    private static void Preferences()
    {
        foreach (var fresh in new[] { new Configuration(), JsonConvert.DeserializeObject<Configuration>("{}")! })
        {
            Check(fresh.HuntFinderRouteMode == PatrolRouteMode.DRCoverage && fresh.HuntFinderMultiWorld);
            Check(fresh.HuntFinderTravelProvider == HuntWorldTravelProvider.Lifestream && fresh.HuntFinderWorlds.Count == 0);
        }
        var saved = new Configuration
        {
            HuntFinderMultiWorld = false, HuntFinderTravelProvider = HuntWorldTravelProvider.DR,
            HuntFinderRouteMode = PatrolRouteMode.Preset, HuntFinderWorlds = [103, 101, 102]
        };
        var options = new JsonSerializerSettings { DefaultValueHandling = DefaultValueHandling.Ignore };
        var copy = JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(saved, options), options)!;
        Check(!copy.HuntFinderMultiWorld && copy.HuntFinderTravelProvider == HuntWorldTravelProvider.DR);
        Check(copy.HuntFinderRouteMode == PatrolRouteMode.Preset && copy.HuntFinderWorlds.SequenceEqual(saved.HuntFinderWorlds));
    }
    private static void RecordIsolation()
    {
        var h=new Host{Known=new[]{new PatrolDetection(1,true),new PatrolDetection(2,true)}};var s=new PatrolSession(h);
        Check(s.Start(new[]{Route()},Options(A,B),0));s.Tick(0);s.Tick(1);Check(s.TargetWorld!.WorldID==102);
        h.Known=Array.Empty<PatrolDetection>();s.Tick(2);h.Arrive(102);s.Tick(3);s.Tick(4);s.Tick(5);
        Check(s.FoundA==0&&h.Moves==1&&h.ScannedWorlds.All(w=>w==102));
    }
}
