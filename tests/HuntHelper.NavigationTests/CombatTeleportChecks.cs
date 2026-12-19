using HuntHelper.Managers.Automation;
using HuntHelper.Managers.Hunts.Models;

namespace HuntHelper.NavigationTests;

internal static class CombatTeleportChecks
{
    private static readonly CombatTravelOrigin Origin = new(9001, 101, 134, 1);
    private static readonly HuntTrainWorld Local = new(101, "水晶塔", "", 1);
    private static readonly HuntTrainWorld Remote = new(102, "银泪湖", "", 1);
    private static HuntTrainMob Mob(HuntTrainWorld world) => new() { WorldID = world.WorldID, WorldName = world.WorldName };
    private static void Check(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression = null)
    {
        if (!value) throw new Exception("Combat teleport assertion failed: " + expression);
    }

    private sealed class Provider(string name) : IPatrolWorldTravel
    {
        public string Name => name;
        public string Error => "";
        public string StopHint => "";
        public bool Busy { get; set; }
        public bool Accept = true;
        public readonly List<uint> Visits = [];
        public int Aborts, Releases;
        public string VisitProblem(HuntTrainWorld world) => "";
        public bool Change(HuntTrainWorld world, out string error)
        {
            Visits.Add(world.WorldID);
            error = Accept ? "" : "未接受跨服请求";
            return Accept;
        }
        public void AbortOwnedRequest() => Aborts++;
        public void ReleaseOwnedRequest() => Releases++;
    }

    private sealed class Fixture
    {
        internal readonly Provider Dr = new("DR"), Lfs = new("Lifestream");
        internal readonly List<uint> Crystals = [], Direct = [];
        internal readonly HuntCrystalTravel Travel;
        internal Provider Selected;
        internal Fixture()
        {
            Selected = Dr;
            Travel = new(() => Selected, id => { Direct.Add(id); return true; });
        }
        internal bool Queue(HuntTrainMob mob, HuntTrainWorld world, uint crystal = 207) =>
            Travel.Queue(Origin, mob, world, crystal, id => { Crystals.Add(id); return true; }, 100);
    }

    internal static void Run(Action<string, Action> run)
    {
        run("Combat queue waits for readiness, replaces the target and sends only the last same-world crystal once", () =>
        {
            var f = new Fixture();
            var local = Mob(Local);
            Check(f.Queue(Mob(Remote), Remote));
            Check(f.Queue(local, Local, 208));
            Check(f.Travel.Busy && f.Travel.QueuedRecord == local && f.Travel.ActiveRecord == local);
            Check(!f.Travel.Send(99, Local.WorldName) && !f.Travel.Begin(Remote, 99, 100));
            f.Travel.TickCombat(Origin, true, false, 200);
            f.Travel.Tick(101, true, true, 201);
            Check(f.Crystals.Count == 0 && f.Direct.Count == 0 && f.Dr.Visits.Count == 0);
            f.Travel.TickCombat(Origin, true, true, 300);
            f.Travel.TickCombat(Origin, true, true, 301);
            Check(f.Crystals.SequenceEqual([208u]) && f.Direct.Count == 0 && f.Dr.Visits.Count == 0);
            Check(!f.Travel.Busy && f.Travel.ActiveRecord == null);
        });
        run("Invalid requests cannot replace a valid queued teleport and cancelling before dispatch calls no provider", () =>
        {
            var f = new Fixture();
            var local = Mob(Local);
            Check(f.Queue(local, Local));
            var dead = Mob(Remote);
            dead.Dead = true;
            Check(!f.Queue(dead, Remote) && !f.Queue(local, Remote) && !f.Queue(local, Local, 0));
            Check(!f.Travel.Queue(default, local, Local, 10, _ => true, 101));
            Check(f.Travel.QueuedRecord == local);
            f.Travel.CancelContinuation();
            f.Travel.TickCombat(Origin, true, true, 200);
            Check(!f.Travel.Busy && f.Dr.Aborts == 0 && f.Dr.Releases == 0 && f.Crystals.Count == 0);
        });
        run("Character, world, territory, instance, deleted row, death and deadline invalidate combat reservations", () =>
        {
            foreach (var origin in new[] { Origin with { Character = 2 }, Origin with { World = 102 },
                Origin with { Territory = 150 }, Origin with { Instance = 2 } })
            {
                var f = new Fixture();
                Check(f.Queue(Mob(Remote), Remote));
                f.Travel.TickCombat(origin, true, true, 200);
                Check(!f.Travel.Busy && f.Dr.Visits.Count == 0 && f.Crystals.Count == 0);
            }
            var g = new Fixture();
            var mob = Mob(Local);
            Check(g.Queue(mob, Local));
            g.Travel.TickCombat(Origin, false, true, 200);
            Check(!g.Travel.Busy);
            Check(g.Queue(mob, Local));
            mob.Dead = true;
            g.Travel.TickCombat(Origin, true, true, 201);
            Check(!g.Travel.Busy);
            Check(g.Queue(Mob(Local), Local));
            g.Travel.TickCombat(Origin, true, false, 600099);
            Check(g.Travel.Busy);
            g.Travel.TickCombat(Origin, true, true, 600100);
            Check(!g.Travel.Busy && g.Travel.Status.Contains("超时") && g.Crystals.Count == 0);
        });
        run("Combat cross-world dispatch uses the selected provider and waits for idle, confirmed arrival and action readiness", () =>
        {
            var f = new Fixture();
            var target = Mob(Remote);
            Check(f.Queue(target, Remote));
            f.Travel.TickCombat(Origin, true, false, 110);
            Check(f.Dr.Visits.Count == 0);
            f.Selected = f.Lfs;
            f.Travel.TickCombat(Origin, true, true, 120);
            Check(f.Travel.ActiveRecord == target && f.Travel.QueuedRecord == null && !f.Queue(Mob(Local), Local));
            Check(f.Dr.Visits.Count == 0 && f.Lfs.Visits.SequenceEqual([102u]));
            f.Lfs.Busy = true;
            f.Travel.Tick(102, true, true, 200);
            f.Lfs.Busy = false;
            f.Travel.Tick(102, false, true, 300);
            f.Travel.Tick(0, true, true, 400);
            f.Travel.Tick(101, true, true, 500);
            f.Travel.Tick(102, true, false, 600);
            Check(f.Crystals.Count == 0 && f.Travel.Busy && f.Lfs.Releases == 0);
            f.Travel.Tick(102, true, true, 700);
            f.Travel.Tick(102, true, true, 800);
            Check(!f.Travel.Busy && f.Crystals.SequenceEqual([207u]) && f.Direct.Count == 0);
            Check(f.Lfs.Releases == 1 && f.Lfs.Aborts == 0);
        });
        run("Rejected travel, a dead en-route target or provider switch cannot trigger a late crystal on either provider", () =>
        {
            var f = new Fixture();
            f.Dr.Accept = false;
            Check(f.Queue(Mob(Remote), Remote));
            f.Travel.TickCombat(Origin, true, true, 150);
            Check(!f.Travel.Busy && f.Travel.Status.Contains("未接受") && f.Dr.Releases == 0);
            f.Dr.Accept = true;
            var target = Mob(Remote);
            Check(f.Travel.Begin(Remote, 210, 200, target));
            target.Dead = true;
            f.Travel.Tick(102, true, true, 201);
            Check(f.Dr.Aborts == 1 && f.Dr.Releases == 1 && !f.Travel.Busy);
            Check(f.Travel.Begin(Remote, 211, 300));
            f.Selected = f.Lfs;
            f.Travel.Tick(102, true, true, 301);
            Check(!f.Travel.Busy && f.Dr.Aborts == 2 && f.Dr.Releases == 2);
            Check(f.Lfs.Aborts == 0 && f.Lfs.Releases == 0 && f.Crystals.Count == 0 && f.Direct.Count == 0);
            Check(f.Travel.Begin(Remote, 212, 400));
            f.Travel.Tick(102, true, true, 401);
            Check(f.Lfs.Visits.SequenceEqual([102u]) && f.Direct.SequenceEqual([212u]) && f.Lfs.Releases == 1);
        });
        run("An accepted Lifestream ChangeWorldById with no visit times out after continuous idle on the wrong world", () =>
        {
            var p = new FakePlugin();
            p.At("Lifestream.IsBusy").Function = (Func<bool>)(() => false);
            p.At("Lifestream.ChangeWorldById").Function = (Func<uint, bool>)(id => id == 102);
            p.At("Lifestream.CanVisitSameDC").Function = (Func<string, bool>)(_ => true);
            p.At("Lifestream.CanVisitCrossDC").Function = (Func<string, bool>)(_ => false);
            p.At("Lifestream.Abort").Action = (Action)(() => { });
            var lfs = new LifestreamWorldTravel(p);
            var travel = new HuntCrystalTravel(() => lfs, _ => throw new Exception("Wrong world"));
            Check(travel.Begin(Remote, 208, 0));
            travel.Tick(101, true, true, 100);
            travel.Tick(101, false, true, 9000);
            travel.Tick(101, true, true, 10000);
            travel.Tick(101, true, true, 19999);
            Check(travel.Busy);
            travel.Tick(101, true, true, 20000);
            travel.Tick(102, true, true, 20001);
            Check(!travel.Busy && travel.Status.Contains("未到达"));
            Check(p.At("Lifestream.ChangeWorldById").Calls == 1 && p.At("Lifestream.Abort").Calls == 0);
        });
        run("Lifestream.Teleport passes uint crystal and byte zero; only missing IPC permits native fallback", () =>
        {
            var p = new FakePlugin();
            var lfs = new LifestreamWorldTravel(p);
            var ipc = p.At("Lifestream.Teleport");
            Check(lfs.TeleportCrystal(0) == false && lfs.TeleportCrystal(207) == null && ipc.Calls == 0);
            var busy = false;
            p.At("Lifestream.IsBusy").Function = (Func<bool>)(() => busy);
            ipc.Function = (Func<uint, byte, bool>)((id, subIndex) => id == 207 && subIndex == 0);
            Check(lfs.TeleportCrystal(207) == true && ipc.Calls == 1);
            Check(lfs.TeleportCrystal(208) == false && ipc.Calls == 2);
            busy = true;
            Check(lfs.TeleportCrystal(207) == false && ipc.Calls == 2);
            busy = false;
            ipc.Function = (Func<uint, byte, bool>)((_, _) => throw new InvalidOperationException("IPC disappeared"));
            Check(lfs.TeleportCrystal(207) == false && ipc.Calls == 3);
            p.Available = false;
            Check(lfs.TeleportCrystal(207) == null && ipc.Calls == 3);
        });
        run("Cross-world arrival retries transient crystal dispatch failure before giving up", () =>
        {
            var attempts = 0;
            var provider = new Provider("Lifestream");
            var travel = new HuntCrystalTravel(() => provider, _ => ++attempts >= 2);
            Check(travel.Begin(Remote, 207, 100));
            travel.Tick(102, true, true, 200);
            Check(travel.Busy && attempts == 1 && provider.Releases == 0);
            travel.Tick(102, true, true, 1000);
            Check(travel.Busy && attempts == 1);
            travel.Tick(102, true, true, 1700);
            Check(!travel.Busy && attempts == 2 && provider.Releases == 1);
        });
    }
}
