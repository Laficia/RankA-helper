using LuckyStar;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;
using System.Numerics;

internal static class LegacyChecks
{
    public static int Run()
    {
        var count=0;
        void Check(string name,Action test){LegacyRuntime.Reset();test();count++;Console.WriteLine("PASS original patrol: "+name);}
        static void Assert(bool value){if(!value)throw new Exception("original patrol assertion failed");}
        static void Tick()=>Svc.Framework.Tick();
        static List<string> Flights()=>LegacyRuntime.Commands.Where(c=>c.StartsWith("/vnav flyto ")).ToList();
        Check("idle stop and repeated stop leave other navigation and rotation alone", () =>
        {
            using var patrol = new LegacyFarmController();
            patrol.Stop();
            Assert(LegacyRuntime.Commands.Count == 0);
            patrol.Start([(10, 0, 0)]);
            patrol.Stop();
            var afterStop = LegacyRuntime.Commands.Count;
            patrol.Stop();
            Assert(LegacyRuntime.Commands.Count == afterStop);
        });
        Check("empty route and empty selected names never turn on a rotation", () =>
        {
            using var patrol = new LegacyFarmController();
            try { patrol.Start([]); throw new Exception("empty route accepted"); }
            catch (InvalidOperationException) { }
            try { patrol.Start([(10, 0, 0)], []); throw new Exception("empty selection accepted"); }
            catch (InvalidOperationException) { }
            patrol.Stop();
            Assert(!patrol.IsRunning && LegacyRuntime.Commands.Count == 0);
        });
        Check("loading without a player suspends the original route and arrival check", () =>
        {
            using var patrol = new LegacyFarmController();
            var player = Svc.Objects.LocalPlayer!;
            Svc.Objects.LocalPlayer = null;
            try { patrol.Start([(10, 0, 0)]); throw new Exception("empty scene accepted"); }
            catch (InvalidOperationException) { }
            Assert(!patrol.IsRunning && LegacyRuntime.Commands.Count == 0);
            Svc.Objects.LocalPlayer = player;
            patrol.Start([(10, 0, 0)]);
            Tick();
            Tick();
            Svc.Objects.LocalPlayer = null;
            Tick();
            Assert(patrol.DataIndex == 0 && Flights().Count == 1 && LegacyRuntime.Actions.Count == 0);
            player.Position = new(10, 0, 0);
            Svc.Objects.LocalPlayer = player;
            Tick();
            Assert(patrol.DataIndex == 1 && Flights().Count == 1);
        });
        Check("mount and dismount wait for confirmation without repeating commands each frame", () =>
        {
            using var patrol = new LegacyFarmController(false);
            Svc.Condition[ConditionFlag.Mounted] = Svc.Condition[ConditionFlag.InFlight] = false;
            patrol.Start([(2, 0, 0)]);
            for (var t = 0; t < 250; t += 10) patrol.Tick(t);
            Assert(LegacyRuntime.Actions.SequenceEqual([9u]));
            Svc.Condition[ConditionFlag.Mounted] = true;
            patrol.Tick(250);
            Assert(LegacyRuntime.Actions.SequenceEqual([9u, 2u]));
            Svc.Condition[ConditionFlag.InFlight] = true;
            Svc.Objects.Add(new LegacyMob(113, new(2, 0, 0), false));
            for (var t = 260; t < 500; t += 10) patrol.Tick(t);
            Assert(LegacyRuntime.Actions.SequenceEqual([9u, 2u, 23u]));
            Assert(LegacyRuntime.Commands.Count(c => c == "/vnav stop") == 2);
            patrol.Tick(1200);
            Assert(LegacyRuntime.Actions.Count(a => a == 23) == 2);
            patrol.Stop();
            patrol.Start([(20, 0, 0)]);
            Assert(patrol.State == "准备农怪" && patrol.PosDistance == 0);
        });
        Check("takeoff retries are throttled until actual flight is confirmed", () =>
        {
            using var patrol = new LegacyFarmController(false);
            Svc.Condition[ConditionFlag.InFlight] = false;
            patrol.Start([(10, 0, 0)]);
            patrol.Tick(0);
            patrol.Tick(100);
            patrol.Tick(1499);
            Assert(patrol.NeedToTakeOff && LegacyRuntime.Actions.SequenceEqual([2u]) && Flights().Count == 0);
            patrol.Tick(1500);
            Assert(patrol.NeedToTakeOff && LegacyRuntime.Actions.SequenceEqual([2u, 2u]));
            Svc.Condition[ConditionFlag.InFlight] = true;
            patrol.Tick(1600);
            patrol.Tick(1700);
            Assert(!patrol.NeedToTakeOff && Flights().Single() == "/vnav flyto 10 0 0");
        });
        Check("manual rotation ignores nearby unselected species at a preset point", () =>
        {
            using var patrol = new LegacyFarmController();
            var focus = 0;
            patrol.SetRotationCallbacks(_ => { }, () => focus++);
            patrol.Start([(10, 0, 0), (35, 0, 0)], [10701]);
            Tick();
            Tick();
            Svc.Objects.LocalPlayer!.Position = new(10, 0, 0);
            Svc.Objects.Add(new LegacyMob(10697, new(10, 0, 0), false));
            Tick();
            Assert(patrol.DataIndex == 1 && focus == 0 && !LegacyRuntime.Actions.Contains(23));
            Tick();
            Tick();
            Svc.Objects.LocalPlayer.Position = new(35, 0, 0);
            Svc.Objects.Add(new LegacyMob(10701, new(35, 0, 0), false));
            Tick();
            Assert(LegacyRuntime.Actions.Last() == 23);
            Svc.Condition[ConditionFlag.Mounted] = false;
            Svc.Condition[ConditionFlag.InFlight] = false;
            Tick();
            Assert(focus == 1 && Flights().Count == 2);
        });
        Check("first spawn delay uses a 64-bit millisecond deadline", () =>
        {
            using var patrol = new LegacyFarmController(false);
            Plugin.Configuration.DelayEnable = true;
            Plugin.Configuration.DelayTime = int.MaxValue;
            patrol.Start([(10, 0, 0)]);
            Svc.Objects.LocalPlayer!.Position = new(10, 0, 0);
            for (var frame = 0; frame < 7; frame++) patrol.Tick(frame);
            Assert(patrol.WaitingFirst);
            Svc.Objects.Add(new LegacyMob(113, new(10, 0, 0), false));
            patrol.Tick(10);
            patrol.Tick(1000);
            Assert(patrol.WaitingFirst && !LegacyRuntime.Actions.Contains(23));
            patrol.Tick(11 + int.MaxValue * 1000L);
            Assert(!patrol.WaitingFirst && LegacyRuntime.Actions.Last() == 23);
        });
        Check("a stuck flight offsets once and resumes its original preset before advancing", () =>
        {
            var host = new PatrolHost();
            using var patrol = new LegacyFarmController(false, host);
            patrol.Start([(100, 10, 0), (150, 0, 0)]);
            patrol.Tick(0);
            patrol.Tick(1);
            host.Busy = true;
            var now = 100L;
            while (now <= 30000 && host.Moves.Count == 0)
            {
                patrol.Tick(now);
                now += 100;
            }
            Assert(patrol.IsRunning && patrol.DataIndex == 0 && host.Moves.Count == 1);
            var offset = host.Moves[0];
            Assert(offset.Fly && offset.Goal.Length() is > 0 and < 20);
            Svc.Objects.LocalPlayer!.Position = offset.Goal;
            host.Busy = false;
            for (var i = 0; i < 30 && host.Moves.Count == 1; i++) patrol.Tick(now += 100);
            Assert(patrol.IsRunning && patrol.DataIndex == 0);
            Assert(host.Moves.Count == 2 && host.Moves[1] == (new Vector3(100, 10, 0), true));
            Assert(Flights().SequenceEqual(["/vnav flyto 100 10 0"]));
            Svc.Objects.LocalPlayer.Position = new(100, 10, 0);
            host.Busy = false;
            patrol.Tick(now += 100);
            Assert(patrol.DataIndex == 1 && patrol.NeedToTakeOff);
        });
        Check("a manually stopped flight never starts a detour or cancels another path", () =>
        {
            var host = new PatrolHost();
            using var patrol = new LegacyFarmController(false, host);
            patrol.Start([(100, 0, 0)]);
            patrol.Tick(0);
            patrol.Tick(1);
            host.Busy = true;
            patrol.Tick(200);
            var sent = LegacyRuntime.Commands.Count(c => c == "/vnav stop");
            host.Busy = false;
            for (var now = 300; now < 10000 && patrol.IsRunning; now += 100) patrol.Tick(now);
            Assert(!patrol.IsRunning && host.Moves.Count == 0 && host.Stops == 0);
            Assert(LegacyRuntime.Commands.Count(c => c == "/vnav stop") == sent && Flights().Count == 1);
        });
        Check("another active path at launch is left untouched", () =>
        {
            var host = new PatrolHost { Busy = true };
            using var patrol = new LegacyFarmController(false, host);
            patrol.Start([(100, 0, 0)]);
            patrol.Tick(0);
            patrol.Tick(1);
            Assert(!patrol.IsRunning && host.Busy && host.Stops == 0);
            Assert(!LegacyRuntime.Commands.Any(c => c.StartsWith("/vnav ")));
        });
        Check("loading and cutscenes never count towards flight stall time", () =>
        {
            var host = new PatrolHost();
            using var patrol = new LegacyFarmController(false, host);
            patrol.Start([(100, 0, 0)]);
            patrol.Tick(0);
            patrol.Tick(1);
            host.Busy = true;
            patrol.Tick(100);
            patrol.SuspendNavigation(60000);
            patrol.Tick(60050);
            Assert(patrol.IsRunning && host.Moves.Count == 0 && Flights().Count == 1);
        });
        Check("on-foot positioning follows the rotation's selected target and returns to preset order", () =>
        {
            var host = new PatrolHost();
            using var patrol = new LegacyFarmController(false, host, () => 42);
            patrol.SetRotationCallbacks(_ => { }, () => { });
            patrol.Start([(10, 0, 0), (50, 0, 0)], [113]);
            patrol.Tick(0);
            patrol.Tick(1);
            Svc.Objects.LocalPlayer!.Position = new(10, 0, 0);
            host.Seen.Add(new(41, 113, new(11, 0, 0), 100, 100));
            host.Seen.Add(new(42, 113, new(24, 0, 0), 100, 100));
            patrol.Tick(20);
            Svc.Condition[ConditionFlag.Mounted] = Svc.Condition[ConditionFlag.InFlight] = false;
            for (var now = 100; now <= 2500 && host.Moves.Count == 0; now += 100) patrol.Tick(now);
            Assert(host.Moves.Count == 1 && !host.Moves[0].Fly && host.Moves[0].Goal.X > 15);
            Svc.Objects.LocalPlayer.Position = new(22, 0, 0);
            patrol.Tick(2600);
            Assert(!host.Busy && patrol.DataIndex == 0);
            host.Seen[1] = host.Seen[1] with { Position = new(23, 0, 0) };
            patrol.Tick(3000);
            Assert(host.Moves.Count == 1);
            host.Seen.Clear();
            patrol.Tick(3100);
            Assert(patrol.DataIndex == 1 && patrol.NeedToTakeOff);
            Svc.Condition[ConditionFlag.Mounted] = Svc.Condition[ConditionFlag.InFlight] = true;
            patrol.Tick(3200);
            patrol.Tick(3300);
            Assert(Flights().SequenceEqual(["/vnav flyto 10 0 0", "/vnav flyto 50 0 0"]));
        });
        Check("standing inside attack range or targeting an unselected species never triggers positioning", () =>
        {
            var host = new PatrolHost();
            ulong id = 1;
            using var patrol = new LegacyFarmController(false, host, () => id);
            patrol.SetRotationCallbacks(_ => { }, () => { });
            patrol.Start([(10, 0, 0)], [113]);
            patrol.Tick(0);
            patrol.Tick(1);
            Svc.Objects.LocalPlayer!.Position = new(10, 0, 0);
            host.Seen.Add(new(1, 113, new(11, 0, 0), 100, 100));
            host.Seen.Add(new(2, 10701, new(25, 0, 0), 100, 100));
            patrol.Tick(20);
            Svc.Condition[ConditionFlag.Mounted] = Svc.Condition[ConditionFlag.InFlight] = false;
            for (var now = 100; now <= 3000; now += 100) patrol.Tick(now);
            id = 2;
            for (var now = 3100; now <= 6000; now += 100) patrol.Tick(now);
            Assert(patrol.IsRunning && host.Moves.Count == 0 && host.Stops == 0);
        });
        Check("losing the rotation target stops only the current approach", () =>
        {
            var host = new PatrolHost();
            ulong id = 1;
            using var patrol = new LegacyFarmController(false, host, () => id);
            patrol.Start([(10, 0, 0)]);
            patrol.Tick(0);
            patrol.Tick(1);
            Svc.Objects.LocalPlayer!.Position = new(10, 0, 0);
            host.Seen.Add(new(1, 113, new(22, 0, 0), 100, 100));
            patrol.Tick(20);
            Svc.Condition[ConditionFlag.Mounted] = Svc.Condition[ConditionFlag.InFlight] = false;
            for (var now = 100; now <= 2500 && !host.Busy; now += 100) patrol.Tick(now);
            Assert(host.Busy && host.Moves.Count == 1);
            id = 0;
            patrol.Tick(2600);
            Assert(!host.Busy && host.Stops == 1 && patrol.IsRunning && patrol.DataIndex == 0);
            host.Busy = true;
            patrol.Stop();
            Assert(host.Busy && host.Stops == 1 && LegacyRuntime.Commands.Count(c => c == "/vnav stop") == 2);
        });
        Check("a blocked AE target prompts a short sidestep that ends as soon as attacks work", () =>
        {
            var host = new PatrolHost { Reach = AttackReach.InRange };
            using var patrol = new LegacyFarmController(false, host, () => 42);
            patrol.Start([(10, 0, 0)]);
            patrol.Tick(0);
            patrol.Tick(1);
            Svc.Objects.LocalPlayer!.Position = new(10, 0, 0);
            host.Seen.Add(new(42, 113, new(18, 0, 0), 100, 100));
            patrol.Tick(20);
            Svc.Condition[ConditionFlag.Mounted] = Svc.Condition[ConditionFlag.InFlight] = false;
            patrol.Tick(100);
            Assert(host.Moves.Count == 0);
            host.Reach = AttackReach.Blocked;
            patrol.Tick(1000);
            Assert(host.Moves.Count == 0);
            patrol.Tick(1600);
            var step = host.Moves.Single();
            Assert(!step.Fly && Math.Abs(step.Goal.Z) > 1 &&
                Vector3.Distance(step.Goal, Svc.Objects.LocalPlayer.Position) < 4);
            host.Reach = AttackReach.InRange;
            patrol.Tick(1700);
            host.Seen[0] = host.Seen[0] with { Position = new(24, 0, 0) };
            patrol.Tick(2100);
            Assert(!host.Busy && host.Stops == 1 && host.Moves.Count == 1);
            Assert(patrol.IsRunning && patrol.DataIndex == 0 && Flights().Count == 1);
        });
        Check("AE retains the original on, mode7, pull and stop commands",()=>{
            using var c=new LegacyFarmController();c.Start([(10,0,0)]);
            Assert(LegacyRuntime.Commands.SequenceEqual(["/aeTargetSelector on","/aeTargetSelector mode7","/aepull on"]));
            c.Stop();Assert(LegacyRuntime.Commands.TakeLast(3).SequenceEqual(["/vnav stop","/aeTargetSelector off","/aepull off"]));
        });
        Check("flight keeps the exact preset XYZ and waits for descent before dismounting",()=>{
            using var c=new LegacyFarmController();c.Start([(10,20,30)]);Tick();Tick();
            Assert(Flights().Single()=="/vnav flyto 10 20 30");
            Svc.Objects.LocalPlayer!.Position=new(12,24,30);Svc.Objects.Add(new LegacyMob(113,new(10,20,30),false));Tick();
            Assert(LegacyRuntime.Actions.Count == 0 && LegacyRuntime.Commands.Count(c => c == "/vnav stop") == 1);
            Svc.Objects.LocalPlayer.Position=new(12,20.8f,30);Tick();
            Assert(LegacyRuntime.Actions.Last()==23 && Flights().Count==1 && c.PosDistance==2);
        });
        Check("Northern Thanalan at 2.96 horizontal and 6.86 vertical keeps recovery armed until low", () =>
        {
            var host = new PatrolHost();
            using var patrol = new LegacyFarmController(false, host);
            patrol.Start([(236.53552f, 25.176203f, 12.5873575f)]);
            patrol.Tick(0);
            patrol.Tick(1);
            host.Busy = true;
            host.Seen.Add(new(1, 113, new(235, 25, 8.93f), 2501, 2501));
            Svc.Objects.LocalPlayer!.Position = new(233.68315f, 32.038704f, 11.789191f);
            patrol.Tick(100);
            patrol.Tick(5000);
            Assert(patrol.PosDistance is > 2.95 and < 3 && !LegacyRuntime.Actions.Contains(23));
            Assert(patrol.State.Contains("下降") && host.Moves.Count == 0);
            patrol.Tick(5150);
            Assert(host.Moves.Count == 1 && host.Moves[0].Fly && host.Stops == 1);
            Svc.Objects.LocalPlayer.Position = host.Moves[0].Goal;
            patrol.Tick(5400);
            Assert(host.Moves.Count == 2 && host.Moves[1].Goal == new Vector3(236.53552f, 25.176203f, 12.5873575f));
            Svc.Objects.LocalPlayer.Position = new(236.53552f, 25.55f, 12.5873575f);
            patrol.Tick(6200);
            Assert(patrol.IsRunning && patrol.DataIndex == 0 && LegacyRuntime.Actions.SequenceEqual([23u]));
            Assert(patrol.State.Contains("下坐骑") && Flights().Count == 1);
        });
        Check("an interrupted high approach inside the dismount radius cannot resubmit or attack", () =>
        {
            var host = new PatrolHost();
            using var patrol = new LegacyFarmController(false, host);
            patrol.Start([(10, 0, 0)]);
            patrol.Tick(0);
            patrol.Tick(1);
            host.Busy = true;
            host.Seen.Add(new(1, 113, new(10, 0, 0), 100, 100));
            Svc.Objects.LocalPlayer!.Position = new(9, 7, 0);
            patrol.Tick(120);
            host.Busy = false;
            patrol.Tick(300);
            patrol.Tick(8000);
            Assert(!patrol.IsRunning && host.Moves.Count == 0 && LegacyRuntime.Actions.Count == 0);
            Assert(LegacyRuntime.Commands.Count(c => c == "/vnav stop") == 1);
        });
        Check("the rotation does not get the target while the flight flag is still set", () =>
        {
            using var patrol = new LegacyFarmController(false);
            var focus = 0;
            patrol.SetRotationCallbacks(_ => { }, () => focus++);
            patrol.Start([(1, 0, 0)]);
            Svc.Objects.Add(new LegacyMob(113, new(1, 0, 0), false));
            patrol.Tick(0);
            patrol.Tick(1);
            patrol.Tick(2);
            Svc.Condition[ConditionFlag.Mounted] = false;
            patrol.Tick(600);
            Assert(focus == 0 && LegacyRuntime.Actions.Count == 1);
            Svc.Condition[ConditionFlag.InFlight] = false;
            patrol.Tick(700);
            Assert(focus == 1 && patrol.State == "等待击杀当前小怪");
        });
        Check("a game refusal to dismount times out without endless landing commands", () =>
        {
            using var patrol = new LegacyFarmController(false);
            patrol.Start([(1, 0, 0)]);
            Svc.Objects.Add(new LegacyMob(113, new(1, 0, 0), false));
            for (var now = 0; now < 17000 && patrol.IsRunning; now += 100) patrol.Tick(now);
            Assert(!patrol.IsRunning && patrol.State.Contains("下坐骑超时"));
            Assert(LegacyRuntime.Actions.Count is > 1 and <= 30);
        });
        Check("a roaming mob never redirects the preset route or creates a nearby landing point",()=>{
            using var c=new LegacyFarmController();c.Start([(10,0,0)]);Tick();Tick();
            Svc.Objects.LocalPlayer!.Position=new(12,0,0);Svc.Condition[ConditionFlag.Mounted] = Svc.Condition[ConditionFlag.InFlight] = false;
            foreach(var offset in new[]{5,10,15}){Svc.Objects.Clear();Svc.Objects.Add(new LegacyMob(113,new(10+offset,0,0),false));Tick();}
            Assert(Flights().Count==1 && c.DataIndex==0 && c.State=="等待击杀当前小怪");
        });
        Check("an empty completed point advances and flies directly to the next original point",()=>{
            using var c=new LegacyFarmController();c.Start([(10,0,0),(30,5,0)]);Tick();Tick();Svc.Objects.LocalPlayer!.Position=new(10,4,0);Tick();
            Assert(c.DataIndex==1 && c.NeedToTakeOff && c.ReadyToTheNextPos);Tick();Tick();
            Assert(Flights().SequenceEqual(["/vnav flyto 10 0 0","/vnav flyto 30 5 0"]));
        });
        Check("round completion retains the original first-spawn wait without an added ten-second delay",()=>{
            using var c=new LegacyFarmController();c.Start([(10,0,0)]);Tick();Tick();Svc.Objects.LocalPlayer!.Position=new(10,0,0);Tick();Tick();Tick();Tick();Tick();
            Assert(c.WaitingFirst && c.DataIndex==0 && c.State=="等待第一只刷新");var routes=Flights().Count;
            for(var i=0;i<10;i++)Tick();Assert(Flights().Count==routes);
            Svc.Objects.Add(new LegacyMob(113,new(10,0,0),false));Tick();Assert(!c.WaitingFirst && LegacyRuntime.Actions.Last()==23);
        });
        foreach(var provider in new[]{RotationProvider.RotationSolverReborn,RotationProvider.WrathCombo,RotationProvider.Prome})
            Check($"{provider} replaces rotation calls without changing the original movement path",()=>{
                var api=new RotationChecks.FakeRotationApi();using var rotation=new CombatRotationSession(api);rotation.Begin(provider,true);
                using var c=new LegacyFarmController();var focus=0;c.SetRotationCallbacks(rotation.SetCombat,()=>focus++);c.Start([(10,0,0)]);
                Tick();Tick();Svc.Objects.LocalPlayer!.Position=new(12,4,0);Svc.Objects.Add(new LegacyMob(113,new(10,0,0),false));Tick();
                Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted]=false;Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InFlight]=false;Tick();
                Assert(focus==1 && Flights().Single()=="/vnav flyto 10 0 0" && !LegacyRuntime.Commands.Any(c=>c.StartsWith("/ae")));
                c.Stop();rotation.End();Assert(!rotation.Begun);
            });
        return count;
    }

    private sealed class PatrolHost : IFarmHost
    {
        public bool Busy;
        public AttackReach Reach;
        public int Stops;
        public List<FarmMob> Seen = [];
        public List<(Vector3 Goal, bool Fly)> Moves = [];
        public FarmContext Context => new(true, new(1, 147, 0), Svc.Objects.LocalPlayer!.Position, false,
            false, false, Svc.Condition[ConditionFlag.Mounted], Svc.Condition[ConditionFlag.InFlight], false);
        public IReadOnlyList<FarmMob> Mobs => Seen;
        public float EngageDistance => 3;
        public AttackReach ProbeAttack(FarmMob mob) => Reach;
        public bool NavigationReady => true;
        public bool NavigationBusy => Busy;
        public bool PathRunning => Busy;
        public bool MovementAllowed => true;
        public Vector3? NavigationPoint(Vector3 candidate, bool fly) => candidate;
        public bool Move(Vector3 position, bool fly)
        {
            Moves.Add((position, fly));
            Busy = true;
            return true;
        }
        public void StopMovement() { Busy = false; Stops++; }
        public bool MoveDirect(Vector3 position, bool fly) => throw new NotSupportedException();
        public void SetCombat(bool enabled) => throw new NotSupportedException();
        public void Focus(ulong id) => throw new NotSupportedException();
        public void Mount() => throw new NotSupportedException();
        public void TakeOff() => throw new NotSupportedException();
        public void Dismount() => throw new NotSupportedException();
    }
}
