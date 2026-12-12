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
        Check("B patrol confirms delayed zero HP on the same untargetable mark only once", () =>
        {
            var (host, patrol) = BeginWithGoal(2, First.NameId);
            host.Seen = [Sighting(First)];
            patrol.Tick(0);
            host.Seen = [Sighting(First, hp: 1) with { Targetable = false }];
            patrol.Tick(100);
            Expect(patrol.Kills.Count == 0 && host.Actions.Last() == "fight:off");
            host.Seen = [Sighting(First, hp: 0)];
            patrol.Tick(200);
            patrol.Tick(300);
            Expect(patrol.Running && patrol.Kills.GetValueOrDefault(First.NameId) == 1);
        });
        Check("B patrol resumes an engaged mark when targetability returns", () =>
        {
            var (host, patrol) = Begin(First.NameId, Second.NameId);
            host.Seen = [Sighting(First)];
            patrol.Tick(0);
            host.Seen = [Sighting(First) with { Targetable = false }, Sighting(Second, 2)];
            patrol.Tick(100);
            host.Seen = [Sighting(First, position: new(2, 0, 0)), Sighting(Second, 2)];
            patrol.Tick(200);
            Expect(host.Actions.SequenceEqual(["focus:1", "fight:on", "fight:off", "focus:1", "fight:on"]));
            Expect(patrol.Kills.Count == 0);
        });
        Check("B patrol drops stale, missing or reused target identities before a corpse can count", () =>
        {
            foreach (var replacement in new BRankSighting?[] { null, Sighting(Second, hp: 0),
                Sighting(First, 2, hp: 0), Sighting(First, hp: 0) with { BaseId = 1337 } })
            {
                var (host, patrol) = Begin(First.NameId, Second.NameId);
                host.Seen = [Sighting(First)];
                patrol.Tick(0);
                host.Seen = [Sighting(First) with { Targetable = false }];
                patrol.Tick(100);
                host.Seen = replacement.HasValue ? [replacement.Value] : [];
                patrol.Tick(200);
                host.Seen = [Sighting(First, hp: 0)];
                patrol.Tick(300);
                Expect(patrol.Running && patrol.Kills.Count == 0);
            }
            var (staleHost, stalePatrol) = Begin(First.NameId);
            staleHost.Seen = [Sighting(First)];
            stalePatrol.Tick(0);
            staleHost.Seen = [Sighting(First) with { Targetable = false }];
            stalePatrol.Tick(100);
            staleHost.Seen = [Sighting(First, hp: 0)];
            stalePatrol.Tick(2000);
            Expect(stalePatrol.Running && stalePatrol.Kills.Count == 0);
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
        Check("B patrol attacks immediately on foot after its route has stopped", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Seen = [Sighting(First, position: new(6, 0, 0))];
            patrol.Tick(0);
            host.Ctx = host.Ctx with { Position = new(5, 0, 0) };
            patrol.Tick(100);
            Expect(host.Actions.SequenceEqual(["stop", "focus:1", "fight:on"]));
            Expect(!host.NavBusy && host.Moves.Count == 1);
        });
        Check("B patrol waits for navigation to be idle even when the target is in range", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Seen = [Sighting(First)];
            host.NavBusy = true;
            patrol.Tick(0);
            Expect(!patrol.Running && host.NavBusy && host.Actions.Count == 0);
        });
        Check("B patrol stops on verified reach, even beyond the distance estimate and during a detour", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.AllowProjection = true;
            host.Seen = [Sighting(Second, 2), Sighting(First, position: new(7, 0, 0))];
            patrol.Tick(0);
            patrol.Tick(5000);
            Expect(host.Moves.Count == 2 && host.Moves.All(move => !move.Fly));
            host.Reach = AttackReach.InRange;
            patrol.Tick(5100);
            host.Seen = [Sighting(Second, 2), Sighting(First, position: new(8, 0, 0))];
            patrol.Tick(5200);
            Expect(host.Actions.SequenceEqual(["stop", "stop", "focus:1", "fight:on", "focus:1"]));
            Expect(!host.NavBusy && host.Moves.Count == 2 && patrol.Kills.Count == 0);
        });
        Check("B patrol uses a short ground sidestep for blocked sight and never attacks an unselected mark", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.AllowProjection = true;
            host.Reach = AttackReach.Blocked;
            host.Seen = [Sighting(Second, 2), Sighting(First, position: new(2, 0, 0))];
            patrol.Tick(0);
            patrol.Tick(299);
            Expect(host.Moves.Count == 0 && host.Actions.Count == 0);
            patrol.Tick(300);
            Expect(host.Moves is [{ Fly: false }] && Math.Abs(host.Moves[0].Point.Z) >= 1);
            host.Reach = AttackReach.InRange;
            patrol.Tick(400);
            Expect(host.Actions.SequenceEqual(["stop", "focus:1", "fight:on"]) && !host.NavBusy);
            host.Reach = AttackReach.Blocked;
            patrol.Tick(500);
            patrol.Tick(800);
            Expect(host.NavBusy && host.Actions.Last() == "fight:off");
            host.Seen = [Sighting(Second, 2)];
            patrol.Tick(900);
            Expect(!host.NavBusy && host.Actions.Last() == "stop" && patrol.Kills.Count == 0);
            Expect(!host.Actions.Contains("focus:2"));
        });
        Check("B patrol honors an out-of-range result while close and never moves during a cast", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Seen = [Sighting(First, position: new(2, 0, 0))];
            host.Reach = AttackReach.OutOfRange;
            host.Ctx = host.Ctx with { Casting = true };
            patrol.Tick(0);
            Expect(host.Actions.Count == 0 && host.Moves.Count == 0);
            host.Ctx = host.Ctx with { Casting = false };
            patrol.Tick(100);
            Expect(host.Moves is [{ Fly: false }] && host.Actions.Count == 0);
            host.Reach = AttackReach.InRange;
            patrol.Tick(200);
            Expect(host.Actions.SequenceEqual(["stop", "focus:1", "fight:on"]));
        });
        Check("B patrol keeps the 30-second damage deadline through combat repositioning", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Seen = [Sighting(First, position: new(2, 0, 0))];
            patrol.Tick(0);
            host.Reach = AttackReach.OutOfRange;
            patrol.Tick(15000);
            host.Ctx = host.Ctx with { Position = new(1, 0, 0) };
            host.Reach = AttackReach.InRange;
            patrol.Tick(15500);
            Expect(patrol.Running && host.Actions.Last() == "fight:on");
            patrol.Tick(30000);
            Expect(!patrol.Running && patrol.State.Contains("未掉血") && patrol.Kills.Count == 0);
        });
        Check("B patrol allows a long approach with movement, but requires damage after engaging", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Ctx = host.Ctx with { Mounted = true, Flying = true };
            host.Seen = [Sighting(First, position: new(95, 0, 0))];
            for (var now = 0; now <= 30000; now += 1000)
            {
                host.Ctx = host.Ctx with { Position = new(now / 400f, 9, 0) };
                patrol.Tick(now);
            }
            Expect(host.NavBusy && host.Moves.Count == 1 && !host.Actions.Contains("stop"));
            host.Ctx = host.Ctx with { Position = host.Moves[0].Point };
            patrol.Tick(31000);
            host.Ctx = host.Ctx with { Mounted = false, Flying = false, Position = new(95, 0, 0) };
            patrol.Tick(31200);
            Expect(host.Actions.Last() == "fight:on");
            patrol.Tick(61200);
            Expect(!patrol.Running && patrol.State.Contains("未掉血"));
        });
        Check("B patrol still releases a stalled target approach and honors the retry interval", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Seen = [Sighting(First, position: new(7, 0, 0))];
            patrol.Tick(0);
            patrol.Tick(15100);
            Expect(!host.NavBusy && host.Actions.Last() == "stop");
            patrol.Tick(15200);
            Expect(host.Moves.Count == 1);
            patrol.Tick(30200);
            Expect(host.Moves.Count == 2 && host.NavBusy);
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
        Check("B patrol resumes the same flight after a detour without skipping or counting the point", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Ctx = host.Ctx with { Mounted = true, Flying = true };
            host.AllowProjection = true;
            patrol.Tick(0);
            patrol.Tick(100);
            patrol.Tick(5099);
            Expect(host.Moves.Count == 1);
            patrol.Tick(5100);
            Expect(host.Moves.Count == 2 && host.Moves[1].Fly && patrol.State.Contains("微调"));
            host.Ctx = host.Ctx with { Position = host.Moves[1].Point };
            host.NavBusy = false;
            patrol.Tick(5200);
            Expect(host.Moves.Count == 3 && host.Moves[0] == host.Moves[2] && host.NavBusy);
            Expect(patrol.Running && patrol.Kills.Count == 0 && patrol.Laps == 0);
            host.Ctx = host.Ctx with { Position = host.Moves[2].Point };
            patrol.Tick(5300);
            patrol.Tick(5600);
            patrol.Tick(5700);
            Expect(host.Moves.Count == 4 && host.Moves[3].Point.X == 220);
        });
        Check("B patrol never resubmits or stops someone else's path after an observed cancellation", () =>
        {
            foreach (var pending in new[] { false, true })
            {
                var (host, patrol) = Begin(First.NameId);
                host.Ctx = host.Ctx with { Mounted = true, Flying = true };
                patrol.Tick(0);
                patrol.Tick(100);
                patrol.Tick(200);
                host.NavBusy = host.Calculating = pending;
                patrol.Tick(300);
                patrol.Tick(3000);
                Expect(!patrol.Running && host.NavBusy == pending && host.Moves.Count == 1);
                Expect(host.Actions.Count == 0 && patrol.Kills.Count == 0);
            }
        });
        Check("B patrol stops on an interrupted sidestep instead of trying another side", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.AllowProjection = true;
            host.Reach = AttackReach.Blocked;
            host.Seen = [Sighting(First, position: new(2, 0, 0))];
            patrol.Tick(0);
            patrol.Tick(300);
            patrol.Tick(400);
            host.NavBusy = false;
            patrol.Tick(500);
            patrol.Tick(10000);
            Expect(!patrol.Running && host.Moves.Count == 1 && host.Actions.Count == 0);
        });
        Check("B patrol prioritizes external cancellation over a new or moving mark on the same tick", () =>
        {
            foreach (var chasing in new[] { false, true })
            {
                var (host, patrol) = Begin(First.NameId);
                host.Ctx = host.Ctx with { Mounted = true, Flying = true };
                if (chasing) host.Seen = [Sighting(First, position: new(50, 0, 0))];
                patrol.Tick(0);
                patrol.Tick(100);
                patrol.Tick(200);
                host.NavBusy = false;
                host.Seen = [Sighting(First, position: new(70, 0, 0))];
                patrol.Tick(2300);
                patrol.Tick(3000);
                Expect(!patrol.Running && host.Moves.Count == 1 && host.Actions.Count == 0);
            }
        });
        Check("B patrol gives up when every waypoint failed to resolve", () =>
        {
            var (host, patrol) = Begin(First.NameId);
            host.Resolve = false;
            patrol.Tick(0);
            patrol.Tick(100);
            Expect(!patrol.Running && host.Moves.Count == 0);
        });
        Check("B patrol retries only unresolved points on the next lap", () =>
        {
            var host = new Host();
            var patrol = new BRankPatrol(host);
            host.Ctx = host.Ctx with { Mounted = true, Flying = true };
            host.FailFirst.Add(new(160, 0));
            Expect(patrol.Start(Ruby with { Points = [new(0, 0), new(160, 0)] }, [First.NameId], 1));
            for (var now = 0; now <= 3500; now += 100) patrol.Tick(now);
            Expect(patrol.Running && patrol.Laps == 1);
            Expect(host.Queries.SequenceEqual([new Vector2(0, 0), new Vector2(160, 0), new Vector2(160, 0)]));
            Expect(host.Moves.Count == 1 && host.Moves[0].Point == new Vector3(160, 5, 0));
        });
        Check("B patrol shortens a nearest-neighbor backtrack while still visiting every stop", () =>
        {
            var host = new Host();
            host.Ctx = host.Ctx with { Position = new(0, 5, 0), Mounted = true, Flying = true };
            var patrol = new BRankPatrol(host);
            var map = Ruby with { Points = [new(100, 0), new(200, 0), new(400, 0), new(-120, 0)] };
            Expect(patrol.Start(map, [First.NameId], 1));
            for (var now = 0; now <= 5000 && patrol.Laps == 0; now += 100)
            {
                patrol.Tick(now);
                if (host.NavBusy) host.Ctx = host.Ctx with { Position = host.Moves[^1].Point };
            }
            // Moving right first would end with a 520m return flight (920m total).
            Expect(patrol.Laps == 1 && host.Moves.Select(move => move.Point.X).SequenceEqual([-120f, 100f, 200f, 400f]));
        });
        Check("B patrol returns to grouped stops outside the actual observation radius", () =>
        {
            var host = new Host();
            host.Ctx = host.Ctx with { Mounted = true, Flying = true };
            var patrol = new BRankPatrol(host);
            Expect(patrol.Start(Ruby with { Points = [new(160, 0), new(203, 0)] }, [First.NameId], 1));
            patrol.Tick(0);
            patrol.Tick(100);
            host.Ctx = host.Ctx with { Position = new(153, 5, 0) };
            patrol.Tick(200);
            patrol.Tick(500);
            patrol.Tick(600);
            Expect(patrol.Laps == 0 && host.Moves.Select(move => move.Point.X).SequenceEqual([160f, 203f]));
        });
        Check("B patrol replans remaining stops from the actual post-combat position and keeps the kill count", () =>
        {
            var (host, patrol) = BeginWithGoal(2, First.NameId);
            host.Ctx = host.Ctx with { Mounted = true, Flying = true };
            patrol.Tick(0);
            patrol.Tick(100);
            host.Ctx = host.Ctx with { Position = new(160, 5, 0) };
            patrol.Tick(200);
            patrol.Tick(500);
            patrol.Tick(600);
            Expect(host.Moves[^1].Point.X == 220);

            host.Ctx = host.Ctx with { Mounted = false, Flying = false, Position = new(405, 5, 0) };
            host.Seen = [Sighting(First, position: host.Ctx.Position)];
            patrol.Tick(700);
            host.Seen = [Sighting(First, hp: 0)];
            patrol.Tick(800);
            host.Ctx = host.Ctx with { Mounted = true, Flying = true };
            patrol.Tick(1200);
            Expect(host.Moves[^1].Point.X == 390 && patrol.Kills.GetValueOrDefault(First.NameId) == 1);
            for (var now = 1300; now <= 4500 && patrol.Laps == 0; now += 100)
            {
                if (host.NavBusy) host.Ctx = host.Ctx with { Position = host.Moves[^1].Point };
                patrol.Tick(now);
            }
            Expect(patrol.Laps == 1 && patrol.Kills.GetValueOrDefault(First.NameId) == 1);
            Expect(host.Moves.Select(move => move.Point.X).SequenceEqual([160f, 220f, 390f, 220f]));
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
        public List<Vector2> Queries = [];
        public HashSet<Vector2> FailFirst = [];
        public bool NavBusy, Calculating, AllowProjection, Resolve = true;
        public AttackReach Reach;
        public FarmContext Context => Ctx;
        public IReadOnlyList<FarmMob> Mobs => [];
        public void CollectHuntSightings(ReadOnlySpan<BRankMark> marks, List<BRankSighting> results) => results.AddRange(Seen);
        public bool NavigationReady => true;
        public bool NavigationBusy => NavBusy;
        public bool PathRunning => NavBusy && !Calculating;
        public Vector3? NavigationPoint(Vector3 candidate, bool fly) => AllowProjection ? candidate : null;
        public AttackReach ProbeAttack(FarmMob mob) => Reach;
        public bool MovementAllowed => true;
        public float HuntAttackRange => 2.8f;
        public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight)
        {
            Queries.Add(point);
            return Resolve && !FailFirst.Remove(point) ? new(point.X, 5, point.Y) : null;
        }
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
