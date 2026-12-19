using LuckyStar;
using Dalamud.Game.ClientState.Conditions;
using ECommons.DalamudServices;
using System.Numerics;

internal static class NavigationRouterChecks
{
    public static int Run()
    {
        var count = 0;
        void Check(string name, Action test)
        {
            LegacyRuntime.Reset();
            test();
            count++;
            Console.WriteLine("PASS nav router: " + name);
        }
        static void Assert(bool value, string message = "nav router assertion failed")
        {
            if (!value) throw new Exception(message);
        }

        Check("prefers Navex when both Navex and vnavmesh are loaded", () =>
        {
            var navex = new FakeProvider(NavigationBackend.Navex) { IsLoaded = true, IsReady = true, IsMovementAllowed = true };
            var vnav = new FakeProvider(NavigationBackend.Vnavmesh) { IsLoaded = true, IsReady = true, IsMovementAllowed = true };
            var router = new NavigationRouter(navex, vnav);

            Assert(router.ActiveBackend == NavigationBackend.Navex);
            Assert(router.PreferHostFlight);
            Assert(router.EngineName == "Navex");
            Assert(router.Move(new Vector3(1, 2, 3), true));
            Assert(navex.Moves == 1 && vnav.Moves == 0);
            router.StopMovement();
            Assert(navex.Stops == 1 && vnav.Stops == 0);
        });

        Check("automatically falls back to vnavmesh when Navex is not loaded", () =>
        {
            var navex = new FakeProvider(NavigationBackend.Navex) { IsLoaded = false, IsReady = false };
            var vnav = new FakeProvider(NavigationBackend.Vnavmesh) { IsLoaded = true, IsReady = true, IsMovementAllowed = true };
            var router = new NavigationRouter(navex, vnav);

            Assert(router.ActiveBackend == NavigationBackend.Vnavmesh);
            Assert(!router.PreferHostFlight);
            Assert(router.EngineName == "vnavmesh");
            Assert(router.Move(new Vector3(4, 5, 6), false));
            Assert(navex.Moves == 0 && vnav.Moves == 1);
            var resolved = router.ResolveHuntPoint(new Vector2(10, 20), 5);
            Assert(resolved.HasValue && vnav.HuntResolves == 1 && navex.HuntResolves == 0);
        });

        Check("hot-switches to Navex when it becomes loaded while idle", () =>
        {
            var navex = new FakeProvider(NavigationBackend.Navex) { IsLoaded = false, IsReady = false, IsMovementAllowed = true };
            var vnav = new FakeProvider(NavigationBackend.Vnavmesh) { IsLoaded = true, IsReady = true, IsMovementAllowed = true };
            var router = new NavigationRouter(navex, vnav);

            Assert(router.ActiveBackend == NavigationBackend.Vnavmesh);
            navex.IsLoaded = true;
            navex.IsReady = true;
            Assert(router.ActiveBackend == NavigationBackend.Navex);
            var status = router.GetStatus();
            Assert(status.Active == NavigationBackend.Navex && status.NavexLoaded && status.VnavLoaded && status.Ready);
        });

        Check("locks active backend during a run so mid-run plugin load never splits start and stop", () =>
        {
            var navex = new FakeProvider(NavigationBackend.Navex) { IsLoaded = false, IsReady = false, IsMovementAllowed = true };
            var vnav = new FakeProvider(NavigationBackend.Vnavmesh) { IsLoaded = true, IsReady = true, IsMovementAllowed = true };
            var router = new NavigationRouter(navex, vnav);

            Assert(router.Lock() == NavigationBackend.Vnavmesh);
            navex.IsLoaded = true;
            navex.IsReady = true;
            Assert(router.ActiveBackend == NavigationBackend.Vnavmesh);
            router.StopMovement();
            Assert(vnav.Stops == 1 && navex.Stops == 0);

            router.Unlock();
            Assert(router.ActiveBackend == NavigationBackend.Navex);
        });

        Check("reports None and throws clear error on ResolveHuntPoint when neither plugin is loaded", () =>
        {
            var navex = new FakeProvider(NavigationBackend.Navex) { IsLoaded = false };
            var vnav = new FakeProvider(NavigationBackend.Vnavmesh) { IsLoaded = false };
            var router = new NavigationRouter(navex, vnav);

            Assert(router.ActiveBackend == NavigationBackend.None);
            Assert(!router.NavigationReady && !router.Move(Vector3.Zero, true));
            var status = router.GetStatus();
            Assert(status.Summary.Contains("未检测到寻路引擎"));
            var threw = false;
            try { router.ResolveHuntPoint(Vector2.Zero, 0); }
            catch (InvalidOperationException) { threw = true; }
            Assert(threw);
        });

        Check("legacy patrol dispatches flight and stop through Navex host instead of /vnav chat commands", () =>
        {
            var host = new NavexHost();
            using var patrol = new LegacyFarmController(false, host);
            patrol.Start([(15, 25, 35)]);
            patrol.Tick(0);
            patrol.Tick(1);
            Assert(host.Moves.Count == 1 && host.Moves[0] == (new Vector3(15, 25, 35), true));
            Assert(!LegacyRuntime.Commands.Any(c => c.StartsWith("/vnav ")));
            patrol.Stop();
            Assert(host.Stops >= 2 && !LegacyRuntime.Commands.Any(c => c.StartsWith("/vnav ")));
        });

        Check("configuration clamps out-of-range BRankKillGoal and initializes BRankSelections safely", () =>
        {
            var cfg = new Configuration { Version = 2, BRankKillGoal = -5, BRankSelections = null! };
            cfg.Initialize(new ConfigurationStore());
            Assert(cfg.BRankKillGoal == 0 && cfg.BRankSelections != null);

            var cfgHigh = new Configuration { Version = 2, BRankKillGoal = 999999 };
            cfgHigh.Initialize(new ConfigurationStore());
            Assert(cfgHigh.BRankKillGoal == 9999);
        });

        return count;
    }

    private sealed class FakeProvider(NavigationBackend kind) : INavigationProvider
    {
        public NavigationBackend Kind => kind;
        public bool IsLoaded { get; set; }
        public bool IsReady { get; set; }
        public bool IsPathRunning { get; set; }
        public bool IsBusy { get; set; }
        public bool IsMovementAllowed { get; set; } = true;
        public int Moves { get; private set; }
        public int Stops { get; private set; }
        public int HuntResolves { get; private set; }

        public bool Move(Vector3 destination, bool fly) { Moves++; IsBusy = IsPathRunning = true; return true; }
        public bool MoveDirect(Vector3 destination, bool fly) { Moves++; IsBusy = IsPathRunning = true; return true; }
        public void Stop() { Stops++; IsBusy = IsPathRunning = false; }
        public Vector3? GroundPoint(Vector3 position) => position;
        public Vector3? NavigationPoint(Vector3 candidate, bool fly) => candidate;
        public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight) { HuntResolves++; return new Vector3(point.X, playerHeight, point.Y); }
    }

    private sealed class NavexHost : IFarmHost
    {
        public bool Busy;
        public int Stops;
        public List<(Vector3 Goal, bool Fly)> Moves = [];
        public string NavigationEngineName => "Navex";
        public bool PreferHostFlight => true;
        public FarmContext Context => new(true, new(1, 147, 0), Svc.Objects.LocalPlayer!.Position, false,
            false, false, Svc.Condition[ConditionFlag.Mounted], Svc.Condition[ConditionFlag.InFlight], false);
        public IReadOnlyList<FarmMob> Mobs => [];
        public bool NavigationReady => true;
        public bool NavigationBusy => Busy;
        public bool PathRunning => Busy;
        public bool MovementAllowed => true;
        public bool Move(Vector3 position, bool fly) { Moves.Add((position, fly)); Busy = true; return true; }
        public bool MoveDirect(Vector3 position, bool fly) { Moves.Add((position, fly)); Busy = true; return true; }
        public void StopMovement() { Busy = false; Stops++; }
        public void SetCombat(bool enabled) { }
        public void Focus(ulong id) { }
        public void Mount() { }
        public void TakeOff() { }
        public void Dismount() { }
    }
}
