using LuckyStar;
using System.Numerics;
using System.Text.Json;

internal static class GateAndFeatureChecks
{
    private static readonly BRankMark First = new(6002, 6851, "剑豪 刑具");
    private static readonly BRankMark Second = new(6003, 6852, "姑获鸟");
    private static readonly BRankMap Ruby = new(613, "红玉海", [First, Second], [new(160, 0), new(220, 0)]);

    public static int Run()
    {
        var count = 0;
        void Check(string name, Action test)
        {
            test();
            count++;
            Console.WriteLine("PASS feature/gate: " + name);
        }
        static void Assert(bool value, string message = "feature/gate assertion failed")
        {
            if (!value) throw new Exception(message);
        }

        Check("Navex build progress and termination diagnostics flow through NavigationRouter", () =>
        {
            var navex = new FakeNavProvider(NavigationBackend.Navex)
            {
                IsLoaded = true,
                IsReady = false,
                BuildProgress = 0.634f,
                LastTerminationReason = "检测到手动操作中断了 Navex 寻路",
                LosResult = true
            };
            var vnav = new FakeNavProvider(NavigationBackend.Vnavmesh) { IsLoaded = true, IsReady = true };
            var router = new NavigationRouter(navex, vnav);

            var status = router.GetStatus();
            Assert(status.Summary == "Navex · 网格加载 63%", status.Summary);
            Assert(status.LastTerminationReason == "检测到手动操作中断了 Navex 寻路");
            Assert(router.HasGroundLineOfSight(Vector3.Zero, new Vector3(1, 0, 0)) == true);
        });

        Check("CombatPositioning prefers ground LOS-clear sidestep point over blocked candidate", () =>
        {
            var host = new LosFarmHost
            {
                // Reject positive Z sidestep via LOS (from=candidate, to=enemy), accept negative Z sidestep.
                LosPredicate = (from, _) => from.Z < 0
            };
            var positioning = new CombatPositioning(host);
            var mob = new FarmMob(1, 5750, new Vector3(3, 0, 0), 100, 100);
            Assert(positioning.Tick(host.Context, mob, 3f, 0, AttackReach.Blocked) == CombatStep.Adjusting);
            Assert(positioning.Tick(host.Context, mob, 3f, 350, AttackReach.Blocked) == CombatStep.Adjusting);
            Assert(host.Moves.Count == 1 && host.Moves[0].Z < 0, $"expected LOS-clear Z<0, got {(host.Moves.Count > 0 ? host.Moves[0].ToString() : "none")}");

            // When LOS reports false for all candidates, fallback still picks a projected point.
            var fallbackHost = new LosFarmHost { LosPredicate = (_, _) => false };
            var fallbackPos = new CombatPositioning(fallbackHost);
            Assert(fallbackPos.Tick(fallbackHost.Context, mob, 3f, 0, AttackReach.Blocked) == CombatStep.Adjusting);
            Assert(fallbackPos.Tick(fallbackHost.Context, mob, 3f, 350, AttackReach.Blocked) == CombatStep.Adjusting);
            Assert(fallbackHost.Moves.Count == 1 && Math.Abs(fallbackHost.Moves[0].Z) >= 1f);
        });

        Check("BRankPatrol supports independent per-mark goals and restores kills after recovery", () =>
        {
            var host = new BRankHost();
            var patrol = new BRankPatrol(host);
            var goals = new Dictionary<uint, int> { [First.NameId] = 1, [Second.NameId] = 3 };
            Assert(patrol.Start(Ruby, goals));
            Assert(patrol.GoalFor(First.NameId) == 1 && patrol.GoalFor(Second.NameId) == 3);

            // Kill First once -> should complete First and immediately switch to Second.
            host.Seen = [Sighting(First, 1), Sighting(Second, 2)];
            patrol.Tick(0);
            host.Seen = [Sighting(First, 1, hp: 0), Sighting(Second, 2)];
            patrol.Tick(100);
            Assert(patrol.Running && patrol.Kills.GetValueOrDefault(First.NameId) == 1);
            Assert(host.Actions.Contains("focus:2"));

            // Simulate death recovery restoring First=1, Second=2; only 1 more Second kill needed.
            var resumed = new BRankPatrol(host);
            var restored = new Dictionary<uint, int> { [First.NameId] = 1, [Second.NameId] = 2 };
            Assert(resumed.Start(Ruby, goals, restored));
            Assert(resumed.Kills[First.NameId] == 1 && resumed.Kills[Second.NameId] == 2);

            host.Actions.Clear();
            host.Seen = [Sighting(First, 3), Sighting(Second, 4)];
            resumed.Tick(0);
            Assert(!host.Actions.Contains("focus:3") && host.Actions.Contains("focus:4"));
            host.Seen = [Sighting(First, 3), Sighting(Second, 4, hp: 0)];
            resumed.Tick(100);
            Assert(!resumed.Running && resumed.Kills[Second.NameId] == 3);
        });

        Check("FarmGateSpecs aligns 1:1 with all 7 FarmProfiles S-rank targets", () =>
        {
            Assert(FarmGateSpecs.All.Length == FarmProfiles.SRankNameIds.Length);
            for (var i = 0; i < FarmGateSpecs.All.Length; i++)
            {
                var spec = FarmGateSpecs.All[i];
                Assert(spec.FarmIndex == i);
                Assert(spec.NameId == FarmProfiles.SRankNameIds[i]);
                Assert(spec.TerritoryId == FarmProfiles.Territories[i]);
            }
            // Minhocao has distinct 57h/6h normal and 34.2h/4.8h maint windows.
            var minhocao = FarmGateSpecs.ByNameId[2961];
            Assert(Math.Abs(minhocao.CooldownHours - 57) < 0.01 && Math.Abs(minhocao.WindowHours - 6) < 0.01);
            Assert(Math.Abs(minhocao.MaintCooldownHours - 34.2) < 0.01 && Math.Abs(minhocao.MaintWindowHours - 4.8) < 0.01);
            Assert(FarmGateSpecs.DefaultCnWorlds.Length == 28 && FarmGateSpecs.DefaultCnWorlds.Select(w => w.Name).Distinct().Count() == 28);
        });

        Check("FarmGateParser.ParseNest filters strictly to the 7 farmable S-ranks and preserves multi-instance windows", () =>
        {
            const string json = """
            {
              "region": "cn",
              "rank": "S",
              "now": "2026-12-20T00:00:00Z",
              "worlds": [
                { "id": 1169, "name": "延夏", "label": "YanXia", "dc": "莫古力" },
                { "id": 1175, "name": "晨曦王座", "label": "ChenXiWangZuo", "dc": "陆行鸟" }
              ],
              "results": [
                {
                  "id": 99999,
                  "name": "无关S怪",
                  "names": { "en": "UnrelatedMob" },
                  "worlds": []
                },
                {
                  "id": 5984,
                  "name": "巨大鳐",
                  "names": { "en": "Okina" },
                  "worlds": [
                    {
                      "world": { "id": 1169, "name": "延夏", "label": "YanXia", "dc": "莫古力" },
                      "instance_count": 2,
                      "timers": [
                        {
                          "instance": 2,
                          "anchor": "reboot",
                          "anchor_at": "2026-12-17T00:00:00Z",
                          "last_killed_at": null,
                          "window_start": "2026-12-19T02:24:00Z",
                          "window_end": "2026-12-20T07:12:00Z"
                        },
                        {
                          "instance": 1,
                          "anchor": "kill",
                          "anchor_at": "2026-12-16T00:00:00Z",
                          "last_killed_at": "2026-12-16T00:00:00Z",
                          "window_start": "2026-12-19T12:00:00Z",
                          "window_end": "2026-12-21T12:00:00Z"
                        }
                      ]
                    }
                  ]
                }
              ]
            }
            """;
            using var doc = JsonDocument.Parse(json);
            var nowUnix = DateTimeOffset.Parse("2026-12-20T00:00:00Z").ToUnixTimeSeconds();
            var parsed = FarmGateParser.ParseNest(doc.RootElement, nowUnix);

            Assert(parsed.Source == "雀巢公开源（备用）");
            Assert(parsed.Worlds.Count == 2);
            Assert(parsed.Mobs.Count == 1 && parsed.Mobs.ContainsKey(5984));
            var entry = parsed.Mobs[5984]["延夏"];
            Assert(entry.InstanceCount == 2 && entry.Timers.Count == 2);
            Assert(entry.Timers[0].Instance == 1 && entry.Timers[1].Instance == 2);

            var eval1 = FarmGateEvaluator.Evaluate(entry.Timers[0], nowUnix);
            Assert(eval1.Status == FarmGateStatus.Open && !eval1.IsReboot);
            Assert(Math.Abs(eval1.Percent - 25.0) < 0.2, $"expected ~25%, got {eval1.Percent}");

            var eval2 = FarmGateEvaluator.Evaluate(entry.Timers[1], nowUnix);
            Assert(eval2.Status == FarmGateStatus.Open && eval2.IsReboot);
        });

        Check("FarmGateParser.ParseBear computes normal/maint windows and preserves other cached worlds", () =>
        {
            var existing = new FarmGateCacheData
            {
                Worlds = [new FarmGateWorldInfo { Name = "延夏", Dc = "莫古力" }],
                Mobs = new Dictionary<uint, Dictionary<string, FarmGateMobWorldEntry>>
                {
                    [5984] = new() { ["延夏"] = new FarmGateMobWorldEntry { WorldName = "延夏", InstanceCount = 1 } }
                }
            };
            var deathTs = 1700000000L;
            var json = $$"""
            {
              "timers": [
                { "huntName": "Minhocao", "worldName": "银泪湖", "lastDeathTime": {{deathTs - 500}}.0, "isMaint": false },
                { "huntName": "Minhocao", "worldName": "银泪湖", "lastDeathTime": {{deathTs}}.5, "isMaint": false },
                { "huntName": "Okina", "worldName": "银泪湖", "lastDeathTime": {{deathTs}}, "isMaint": false },
                { "huntName": "Okina", "worldName": "银泪湖", "lastDeathTime": {{deathTs}}, "isMaint": true },
                { "huntName": "NonFarmableMob", "worldName": "银泪湖", "lastDeathTime": {{deathTs}}, "isMaint": false }
              ]
            }
            """;
            using var doc = JsonDocument.Parse(json);
            var parsed = FarmGateParser.ParseBear(doc.RootElement, "银泪湖", deathTs + 100, existing);

            Assert(parsed.Source == "熊站公开源");
            // NonFarmableMob ignored; existing 延夏 preserved; newer Minhocao & isMaint Okina win.
            Assert(parsed.Mobs.Count == 2 && parsed.Mobs[5984].ContainsKey("延夏"));
            var minho = parsed.Mobs[2961]["银泪湖"].Timers.Single();
            Assert(minho.WindowStartUnix == deathTs + 57 * 3600);
            Assert(minho.WindowEndUnix == deathTs + (57 + 6) * 3600);

            var okina = parsed.Mobs[5984]["银泪湖"].Timers.Single();
            Assert(okina.Anchor == "reboot");
            Assert(okina.WindowStartUnix == deathTs + (long)Math.Round(50.4 * 3600));
            Assert(okina.WindowEndUnix == okina.WindowStartUnix + (long)Math.Round(28.8 * 3600));
        });

        Check("FarmGateEvaluator handles Cooldown, Open, OpenFull and Unknown states accurately", () =>
        {
            var rec = new FarmGateTimerRecord { Instance = 1, Anchor = "kill", WindowStartUnix = 1000, WindowEndUnix = 2000 };
            var unknown = FarmGateEvaluator.Evaluate(null, 1500);
            Assert(unknown.Status == FarmGateStatus.Unknown);

            var cd = FarmGateEvaluator.Evaluate(rec, 800);
            Assert(cd.Status == FarmGateStatus.Cooldown && cd.RemainingSeconds == 200);

            var open = FarmGateEvaluator.Evaluate(rec, 1500);
            Assert(open.Status == FarmGateStatus.Open && Math.Abs(open.Percent - 50.0) < 0.01 && open.RemainingSeconds == 500);

            var full = FarmGateEvaluator.Evaluate(rec, 9999);
            Assert(full.Status == FarmGateStatus.OpenFull && Math.Abs(full.Percent - 100.0) < 0.01 && full.RemainingSeconds == 0);
        });

        Check("FarmGateParser.ExtractBearCsrfToken handles both attribute orderings", () =>
        {
            Assert(FarmGateParser.ExtractBearCsrfToken("<input type='hidden' name='csrfmiddlewaretoken' value='abc123'>") == "abc123");
            Assert(FarmGateParser.ExtractBearCsrfToken("<input value=\"xyz789\" type=\"hidden\" name=\"csrfmiddlewaretoken\">") == "xyz789");
            Assert(FarmGateParser.ExtractBearCsrfToken("<html>no token</html>") == null);
        });

        Check("FarmGatePolicy enforces strict 5-minute cooldown, cache seed and Retry-After backoff", () =>
        {
            var policy = new FarmGatePolicy();
            Assert(policy.CanRefresh(1000, out var wait) && wait == 0);

            policy.SeedFromCache(900);
            Assert(!policy.CanRefresh(1000, out wait) && wait == 200);
            Assert(policy.CanRefresh(1200, out _));

            policy.RecordSuccess(1200);
            Assert(!policy.CanRefresh(1499, out wait) && wait == 1);
            Assert(policy.CanRefresh(1500, out _));

            policy.RecordFailure(1500, retryAfterSeconds: 60);
            Assert(!policy.CanRefresh(1799, out wait) && wait == 1); // clamped to min 300s

            policy.RecordFailure(2000, retryAfterSeconds: 99999);
            Assert(!policy.CanRefresh(5599, out wait) && wait == 1); // clamped to max 3600s
        });

        Check("FarmGateQuery supports All-DC and per-DC comparison, urgency sorting and 3h-soon counts", () =>
        {
            Assert(FarmGateSpecs.WorldNamesInScope(FarmGateSpecs.AllDcScope).Length == 28);
            Assert(FarmGateSpecs.WorldNamesInScope("陆行鸟").Length == 8);
            Assert(FarmGateSpecs.WorldNamesInScope("莫古力").Length == 8);
            Assert(FarmGateSpecs.WorldNamesInScope("猫小胖").Length == 7);
            Assert(FarmGateSpecs.WorldNamesInScope("豆豆柴").Length == 5);
            Assert(FarmGateSpecs.DcShortBadge("陆行鸟") == "鸟" && FarmGateSpecs.DcShortBadge("莫古力") == "猪" &&
                   FarmGateSpecs.DcShortBadge("猫小胖") == "猫" && FarmGateSpecs.DcShortBadge("豆豆柴") == "狗");

            var now = 2_000_000L;
            var cache = new FarmGateCacheData
            {
                Mobs = new Dictionary<uint, Dictionary<string, FarmGateMobWorldEntry>>
                {
                    [5984] = new()
                    {
                        ["红茶川"] = new() { WorldName = "红茶川", Timers = [new() { Instance = 1, WindowStartUnix = now - 5000, WindowEndUnix = now - 10 }] }, // FullOpen
                        ["延夏"]   = new() { WorldName = "延夏",   Timers = [new() { Instance = 1, WindowStartUnix = now - 3000, WindowEndUnix = now + 1000 }] }, // Open 75%
                        ["红玉海"] = new() { WorldName = "红玉海", Timers = [new() { Instance = 1, WindowStartUnix = now - 1000, WindowEndUnix = now + 3000 }] }, // Open 25%
                        ["白银乡"] = new() { WorldName = "白银乡", Timers = [new() { Instance = 1, WindowStartUnix = now + 3600, WindowEndUnix = now + 9000 }] }, // Soon 3h (1h)
                        ["银泪湖"] = new() { WorldName = "银泪湖", Timers = [new() { Instance = 1, WindowStartUnix = now + 20000, WindowEndUnix = now + 40000 }] } // Cooldown (>3h)
                    }
                }
            };

            var allRows = FarmGateQuery.BuildRows(cache, FarmGateSpecs.AllDcScope, 5984, now);
            Assert(allRows.Count == 28);
            var counts = FarmGateQuery.Summarize(allRows);
            Assert(counts.FullOpen == 1 && counts.Open == 2 && counts.Soon3h == 1 && counts.Cooldown == 1 && counts.Unknown == 23);

            FarmGateQuery.Sort(allRows, FarmGateSortMode.Urgency);
            Assert(allRows[0].WorldName == "红茶川"); // FullOpen
            Assert(allRows[1].WorldName == "延夏");   // Open 75%
            Assert(allRows[2].WorldName == "红玉海"); // Open 25%
            Assert(allRows[3].WorldName == "白银乡"); // Soon 3h
            Assert(allRows[4].WorldName == "银泪湖"); // Cooldown

            var dcRows = FarmGateQuery.BuildRows(cache, "豆豆柴", 5984, now);
            Assert(dcRows.Count == 5);
            var dcCounts = FarmGateQuery.Summarize(dcRows);
            Assert(dcCounts.FullOpen == 1 && dcCounts.Cooldown == 1 && dcCounts.Unknown == 3);

            FarmGateQuery.Sort(allRows, FarmGateSortMode.Server);
            Assert(allRows[0].Dc == "陆行鸟" && allRows[8].Dc == "莫古力" && allRows[16].Dc == "猫小胖" && allRows[23].Dc == "豆豆柴");
        });

        Check("CrossWorldTravelSession handles same-world direct teleport, cross-DC logout survival and arrival teleport", () =>
        {
            // 1) Same world, different map -> immediate native teleport without dispatching world travel.
            var gw1 = new FakeTravelGateway();
            var s1 = new CrossWorldTravelSession(gw1);
            var req1 = new TravelRequest(1, "红茶川", "豆豆柴", 957, "萨维奈岛", "颇胝迦", false);
            var obs1 = new TravelObservation(true, true, false, false, false, false, false, false, false, "红茶川", 129);
            Assert(s1.Start(req1, obs1, 0, out _));
            Assert(gw1.DispatchedWorlds.Count == 0 && gw1.Teleports.SequenceEqual([957u]));
            // Transition through loading -> arrive in territory 957 -> settle 500ms -> Arrived.
            Assert(s1.Tick(obs1 with { Loading = true, Ready = false }, 5000) == TravelStage.TeleportingToMap);
            Assert(s1.Tick(obs1 with { CurrentTerritory = 957 }, 7000) == TravelStage.TeleportingToMap);
            Assert(s1.Tick(obs1 with { CurrentTerritory = 957 }, 7600) == TravelStage.Arrived);
            Assert(!s1.IsActive);

            // 2) Cross-DC travel: survives logout/title-screen (!LoggedIn), waits for Lifestream idle & 1.2s world settle, then teleports.
            var gw2 = new FakeTravelGateway();
            var s2 = new CrossWorldTravelSession(gw2);
            var req2 = new TravelRequest(0, "白银乡", "莫古力", 613, "红玉海", "巨大鳐", true);
            Assert(s2.Start(req2, obs1, 0, out _));
            Assert(s2.Stage == TravelStage.WaitingWorldTravel && gw2.DispatchedWorlds.Single() == ("白银乡", true));
            // Character logs out for cross-DC transfer
            Assert(s2.Tick(obs1 with { LoggedIn = false, Ready = false, Loading = false, CurrentWorld = "", CurrentTerritory = 0 }, 30_000) == TravelStage.WaitingWorldTravel);
            // Logs back in on 白银乡, Lifestream still busy
            var arrivedWorld = obs1 with { CurrentWorld = "白银乡", CurrentTerritory = 128, LifestreamBusy = true };
            Assert(s2.Tick(arrivedWorld, 60_000) == TravelStage.WaitingWorldTravel);
            Assert(gw2.Teleports.Count == 0);
            // Lifestream finishes, wait 1.2s settle
            var settled = arrivedWorld with { LifestreamBusy = false };
            Assert(s2.Tick(settled, 61_000) == TravelStage.WaitingWorldTravel);
            Assert(gw2.Teleports.Count == 0);
            Assert(s2.Tick(settled, 62_300) == TravelStage.TeleportingToMap);
            Assert(gw2.Teleports.SequenceEqual([613u]));
            Assert(s2.Tick(settled with { Loading = true, Ready = false }, 67_000) == TravelStage.TeleportingToMap);
            Assert(s2.Tick(settled with { CurrentTerritory = 613 }, 70_000) == TravelStage.TeleportingToMap);
            Assert(s2.Tick(settled with { CurrentTerritory = 613 }, 70_600) == TravelStage.Arrived);

            // 3) Manual cancel aborts Lifestream cleanly; missing crystal fails immediately without useless retries.
            var gw3 = new FakeTravelGateway();
            var s3 = new CrossWorldTravelSession(gw3);
            Assert(s3.Start(req2, obs1, 0, out _));
            s3.Cancel();
            Assert(s3.Stage == TravelStage.Canceled && gw3.Aborts == 1);

            var gw4 = new FakeTravelGateway { TeleportError = "未解锁红玉海玉水村水晶" };
            var s4 = new CrossWorldTravelSession(gw4);
            Assert(!s4.Start(req1 with { TargetTerritory = 613 }, obs1, 0, out var errMsg));
            Assert(errMsg.Contains("未解锁") && gw4.Teleports.Count == 1);
        });

        Check("Configuration clamps MaxDeathRecoveries and DurabilityWarningThreshold safely", () =>
        {
            var cfg = new Configuration
            {
                Version = 2,
                MaxDeathRecoveries = 0,
                DurabilityWarningThreshold = 85,
                BRankPerMarkGoals = null!
            };
            cfg.Initialize(new ConfigurationStore());
            Assert(cfg.MaxDeathRecoveries == 3);
            Assert(cfg.DurabilityWarningThreshold == 50);
            Assert(cfg.BRankPerMarkGoals != null);

            var cfgHigh = new Configuration { Version = 2, MaxDeathRecoveries = 99, DurabilityWarningThreshold = -10 };
            cfgHigh.Initialize(new ConfigurationStore());
            Assert(cfgHigh.MaxDeathRecoveries == 10 && cfgHigh.DurabilityWarningThreshold == 0);
        });

        return count;
    }

    private static BRankSighting Sighting(BRankMark mark, ulong id, uint hp = 100)
        => new(new(id, mark.NameId, Vector3.Zero, hp, 100), mark.BaseId, hp > 0);

    private sealed class FakeNavProvider(NavigationBackend kind) : INavigationProvider
    {
        public NavigationBackend Kind => kind;
        public bool IsLoaded { get; set; }
        public bool IsReady { get; set; }
        public bool IsPathRunning { get; set; }
        public bool IsBusy { get; set; }
        public bool IsMovementAllowed { get; set; } = true;
        public float? BuildProgress { get; set; }
        public string? LastTerminationReason { get; set; }
        public bool? LosResult { get; set; }
        public bool? HasGroundLineOfSight(Vector3 from, Vector3 to) => LosResult;
        public bool Move(Vector3 destination, bool fly) => true;
        public bool MoveDirect(Vector3 destination, bool fly) => true;
        public void Stop() { }
        public Vector3? GroundPoint(Vector3 position) => position;
        public Vector3? NavigationPoint(Vector3 candidate, bool fly) => candidate;
        public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight) => new(point.X, playerHeight, point.Y);
    }

    private sealed class LosFarmHost : IFarmHost
    {
        public Func<Vector3, Vector3, bool>? LosPredicate;
        public List<Vector3> Moves = [];
        public FarmContext Context => new(true, new(1, 613, 0), Vector3.Zero, false, false, false, false, false, false);
        public IReadOnlyList<FarmMob> Mobs => [];
        public bool NavigationReady => true;
        public bool NavigationBusy => false;
        public bool MovementAllowed => true;
        public Vector3? NavigationPoint(Vector3 candidate, bool fly) => candidate;
        public bool? HasGroundLineOfSight(Vector3 from, Vector3 to) => LosPredicate?.Invoke(from, to);
        public bool Move(Vector3 position, bool fly) { Moves.Add(position); return true; }
        public bool MoveDirect(Vector3 position, bool fly) { Moves.Add(position); return true; }
        public void StopMovement() { }
        public void SetCombat(bool enabled) { }
        public void Focus(ulong id) { }
        public void Mount() { }
        public void TakeOff() { }
        public void Dismount() { }
    }

    private sealed class FakeTravelGateway : ICrossWorldTravelGateway
    {
        public bool HasLifestream => true;
        public bool HasDailyRoutinesWorldTravel => true;
        public string? TeleportError;
        public int Aborts;
        public List<(string World, bool CrossDc)> DispatchedWorlds = [];
        public List<uint> Teleports = [];
        public bool IsLifestreamBusy() => false;
        public TravelDispatchResult DispatchWorldTravel(string targetWorld, bool isCrossDc)
        {
            DispatchedWorlds.Add((targetWorld, isCrossDc));
            return new(true, true, "ok");
        }
        public void AbortLifestream() => Aborts++;
        public string? TryNativeTeleport(uint territory)
        {
            Teleports.Add(territory);
            return TeleportError;
        }
    }

    private sealed class BRankHost : IBRankHost
    {
        public FarmContext Ctx = new(true, new(1, 613, 0), Vector3.Zero, false, false, false, false, false, false);
        public List<BRankSighting> Seen = [];
        public List<string> Actions = [];
        public FarmContext Context => Ctx;
        public IReadOnlyList<FarmMob> Mobs => [];
        public void CollectHuntSightings(ReadOnlySpan<BRankMark> marks, List<BRankSighting> results) => results.AddRange(Seen);
        public bool NavigationReady => true;
        public bool NavigationBusy => false;
        public bool PathRunning => false;
        public bool MovementAllowed => true;
        public float HuntAttackRange => 2.8f;
        public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight) => new(point.X, 5, point.Y);
        public bool Move(Vector3 position, bool fly) => true;
        public bool MoveDirect(Vector3 position, bool fly) => true;
        public void StopMovement() => Actions.Add("stop");
        public void SetCombat(bool enabled) => Actions.Add(enabled ? "fight:on" : "fight:off");
        public void Focus(ulong id) => Actions.Add($"focus:{id}");
        public void Mount() { }
        public void TakeOff() { }
        public void Dismount() { }
    }
}
