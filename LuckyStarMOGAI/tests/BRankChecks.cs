using LuckyStar;
using System.Numerics;

internal static class BRankChecks
{
    private static readonly BRankMark First = new(6002, 6851, "剑豪 刑具");
    private static readonly BRankMark Second = new(6003, 6852, "姑获鸟");
    private static readonly BRankMap Ruby = new(613, "红玉海", [First, Second], [new(160, 0), new(220, 0), new(390, 0)]);

    public static int Run()
    {
        var passed = 0;
        void Check(string name, Action test)
        {
            test();
            passed++;
            Console.WriteLine("PASS " + name);
        }

        Check("B patrol embeds 47 territories, 77 marks and 920 unique points", () =>
        {
            using var stream = typeof(BRankRoutes).Assembly.GetManifestResourceStream("LuckyStar.BRankRoutes.json")!;
            var routes = BRankRoutes.Read(stream);
            Expect(routes.Count == 47);
            Expect(routes.Values.Count(route => route.NameIds.Length == 1) == 17);
            Expect(routes.Values.Count(route => route.NameIds.Length == 2) == 30);
            Expect(routes.Values.SelectMany(route => route.NameIds).Distinct().Count() == 77);
            Expect(routes.Values.Sum(route => route.Points.Length) == 920);
            Expect(routes[147].NameIds.SequenceEqual([2927u]) && routes[613].NameIds.SequenceEqual([6002u, 6003u]));
            Expect(routes.Values.All(route => !route.NameIds.Intersect([4367u, 8916u, 10616u, 13407u]).Any()));
            Expect(routes[397].WorldPoints(95).Length == 24);
        });
        Check("B patrol requires the current territory, selected marks and idle navigation", () =>
        {
            var host = new Host();
            var patrol = new BRankPatrol(host);
            Expect(!patrol.Start(Ruby, [], 1));
            Expect(!patrol.Start(Ruby, [2927], 1));
            Expect(!patrol.Start(Ruby with { Territory = 147 }, [First.NameId], 1));
            host.NavBusy = true;
            Expect(!patrol.Start(Ruby, [First.NameId], 1));
            Expect(host.Actions.Count == 0);
        });
        Check("B patrol requires a positive goal and freezes it for the current run", () =>
        {
            var host = new Host();
            var patrol = new BRankPatrol(host);
            Expect(!patrol.Start(Ruby, [First.NameId], 0));
            Expect(!patrol.Start(Ruby, [First.NameId], -1));
            Expect(patrol.Start(Ruby, [First.NameId], 3));
            Expect(!patrol.Start(Ruby, [First.NameId], 1) && patrol.KillGoal == 3);
        });
        Check("B patrol ignores other marks and same-name objects with a different base ID", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Seen = [Sighting(Second), Sighting(First) with { BaseId = 1337 }, Sighting(First) with { Targetable = false }];
            patrol.Tick(0);
            Expect(host.Actions.Count == 0 && patrol.Kills.Count == 0);
            host.Seen = [Sighting(First)];
            patrol.Tick(100);
            Expect(host.Actions.SequenceEqual(["focus:1", "fight:on"]));
        });
        Check("B patrol moves to the second type after confirming the first and stops after both", () =>
        {
            var (host, patrol) = Begin(First.NameId, Second.NameId);
            host.Seen = [Sighting(First), Sighting(Second, 2, new(1, 0, 0))];
            patrol.Tick(0);
            host.Seen = [Sighting(First, hp: 0), Sighting(Second, 2, new(1, 0, 0))];
            patrol.Tick(100);
            Expect(patrol.Running && patrol.Kills.Count == 1 && patrol.Kills.GetValueOrDefault(First.NameId) == 1);
            Expect(host.Actions.Contains("focus:2"));
            host.Seen = [Sighting(First, 3), Sighting(Second, 2, hp: 0)];
            patrol.Tick(200);
            Expect(!patrol.Running && patrol.Kills.GetValueOrDefault(First.NameId) == 1 && patrol.Kills.GetValueOrDefault(Second.NameId) == 1);
            Expect(patrol.State.Contains("完成") && !host.Actions.Contains("focus:3"));
        });
        Check("B patrol counts repeat kills, skips completed species and stops when both reach the entered goal", () =>
        {
            var (host, patrol) = BeginWithGoal(2, First.NameId, Second.NameId);
            host.Seen = [Sighting(First)];
            patrol.Tick(0);
            host.Seen = [Sighting(First, hp: 0)];
            patrol.Tick(100);
            patrol.Tick(200);
            Expect(patrol.Running && patrol.Kills.GetValueOrDefault(First.NameId) == 1);

            host.Seen = [Sighting(First)];
            patrol.Tick(300);
            host.Seen = [Sighting(First, hp: 0), Sighting(Second, 2)];
            patrol.Tick(400);
            Expect(patrol.Running && patrol.Kills.GetValueOrDefault(First.NameId) == 2 && host.Actions.Last() == "fight:on");
            host.Seen = [Sighting(First, 3), Sighting(Second, 2, hp: 0)];
            patrol.Tick(500);
            Expect(patrol.Running && patrol.Kills.GetValueOrDefault(Second.NameId) == 1 && !host.Actions.Contains("focus:3"));

            host.Seen = [Sighting(First, 3), Sighting(Second, 4)];
            patrol.Tick(600);
            host.Seen = [Sighting(First, 3), Sighting(Second, 4, hp: 0)];
            patrol.Tick(700);
            Expect(!patrol.Running && patrol.Kills.GetValueOrDefault(Second.NameId) == 2);
            Expect(patrol.State.Contains("剑豪 刑具 2 次") && patrol.State.Contains("姑获鸟 2 次"));
            Expect(patrol.Start(Ruby, [First.NameId], 4) && patrol.KillGoal == 4 && patrol.Kills.Count == 0);
        });
        Check("B patrol never counts an existing corpse or a vanished live object", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Seen = [Sighting(First, hp: 0)];
            patrol.Tick(0);
            host.Seen = [Sighting(First)];
            patrol.Tick(100);
            host.Seen = [];
            patrol.Tick(200);
            Expect(patrol.Kills.Count == 0 && patrol.Running && host.Actions.Contains("fight:off"));
        });
        Check("B patrol interrupts flight for a sighting and lands near the target before combat", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Ctx = host.Ctx with { Mounted = true, Flying = true, Position = new(0, 60, 0) };
            patrol.Tick(0);
            patrol.Tick(100);
            Expect(host.Moves.Count == 1 && host.Moves[0].Fly);
            host.Seen = [Sighting(First)];
            patrol.Tick(200);
            Expect(host.Actions.Contains("stop") && !host.Actions.Contains("dismount"));
            patrol.Tick(600);
            Expect(host.Moves.Count == 2 && host.Moves[1].Fly);
            Expect(!host.Actions.Contains("dismount"));
            host.Ctx = host.Ctx with { Position = host.Moves[1].Point };
            patrol.Tick(700);
            Expect(host.Actions.Last() == "dismount" && !host.NavBusy);
            host.Ctx = host.Ctx with { Position = Vector3.Zero, Mounted = false, Flying = false };
            patrol.Tick(1100);
            Expect(host.Actions.Last() == "fight:on");
        });
        Check("B patrol stays still while the moving target remains within attack range", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Seen = [Sighting(First)];
            patrol.Tick(0);
            host.Seen = [Sighting(First, position: new(2, 0, 0), hp: 70)];
            patrol.Tick(100);
            Expect(host.Moves.Count == 0 && patrol.Running);
        });
        Check("B patrol tries the next waypoint after a failed path", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Ctx = host.Ctx with { Mounted = true, Flying = true };
            patrol.Tick(0);
            patrol.Tick(100);
            Expect(host.Moves.Count == 1);
            host.NavBusy = false;
            patrol.Tick(1600);
            patrol.Tick(2000);
            Expect(host.Moves.Count == 2 && host.Moves[0] != host.Moves[1]);
        });
        Check("B patrol gives up when every waypoint failed to resolve", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Resolve = false;
            patrol.Tick(0);
            patrol.Tick(100);
            Expect(!patrol.Running && host.Moves.Count == 0);
        });
        Check("B patrol drops the session on world, territory or instance change", () =>
        {
            foreach (var scope in new FarmScope[] { new(2, 613, 0), new(1, 617, 0), new(1, 613, 2) })
            {
                var (host, patrol) = Begin(First.NameId);
                host.Seen = [Sighting(First)];
                patrol.Tick(0);
                host.Seen = [Sighting(First, hp: 0)];
                host.Ctx = host.Ctx with { Scope = scope };
                patrol.Tick(100);
                Expect(!patrol.Running && patrol.Kills.Count == 0 && host.Actions.Contains("fight:off"));
            }
        });
        Check("manual B patrol stop releases its own path and leaves another path alone", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Ctx = host.Ctx with { Mounted = true, Flying = true };
            patrol.Tick(0);
            patrol.Tick(100);
            patrol.Stop("已停止");
            Expect(!host.NavBusy && host.Actions.Last() == "stop");
            host.NavBusy = true;
            patrol.Stop("已停止");
            Expect(host.NavBusy && host.Actions.Count(action => action == "stop") == 1);
        });
        return passed;
    }

    private static (Host Host, BRankPatrol Patrol) Begin(params uint[] names)
        => BeginWithGoal(1, names);

    private static (Host Host, BRankPatrol Patrol) BeginWithGoal(int goal, params uint[] names)
    {
        var host = new Host();
        var patrol = new BRankPatrol(host);
        Expect(patrol.Start(Ruby, names, goal));
        return (host, patrol);
    }

    private static BRankSighting Sighting(BRankMark mark, ulong id = 1, Vector3 position = default, uint hp = 100)
        => new(new(id, mark.NameId, position, hp, 100), mark.BaseId, hp > 0);

    private static void Expect(bool result)
    {
        if (!result) throw new InvalidOperationException("B-rank patrol regression");
    }

    private sealed class Host : IBRankHost
    {
        public FarmContext Ctx = new(true, new(1, 613, 0), Vector3.Zero, false, false, false, false, false, false);
        public List<BRankSighting> Seen = [];
        public List<string> Actions = [];
        public List<(Vector3 Point, bool Fly)> Moves = [];
        public bool NavBusy, Resolve = true;
        public FarmContext Context => Ctx;
        public IReadOnlyList<FarmMob> Mobs => [];
        public IEnumerable<BRankSighting> HuntSightings => Seen;
        public bool NavigationReady => true;
        public bool NavigationBusy => NavBusy;
        public bool MovementAllowed => true;
        public float HuntAttackRange => 2.8f;
        public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight) => Resolve ? new(point.X, 5, point.Y) : null;
        public bool Move(Vector3 position, bool fly) { Moves.Add((position, fly)); NavBusy = true; return true; }
        public bool MoveDirect(Vector3 position, bool fly) => throw new NotSupportedException();
        public void StopMovement() { Actions.Add("stop"); NavBusy = false; }
        public void SetCombat(bool enabled) => Actions.Add(enabled ? "fight:on" : "fight:off");
        public void Focus(ulong id) => Actions.Add($"focus:{id}");
        public void Mount() => Actions.Add("mount");
        public void TakeOff() => Actions.Add("takeoff");
        public void Dismount() => Actions.Add("dismount");
    }
}
