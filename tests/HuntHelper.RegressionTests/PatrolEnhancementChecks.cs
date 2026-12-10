using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using HuntHelper;
using HuntHelper.Managers.Automation;
using HuntHelper.Managers.Hunts;
using HuntHelper.Managers.Hunts.Models;
using Newtonsoft.Json;

internal static class PatrolEnhancementChecks
{
    public static readonly (string Name, Action Run)[] Tests =
    [
        ("finder owns A recording from successful start through stop and failure", FinderRecordingLifecycle),
        ("recorded living hunts skip complete maps before teleporting regardless of source or age", SkipCompleteMapsBeforeTeleport),
        ("dead records do not count as complete and multi-world skips completely recorded servers", DeadRecordsAndWorldSkip),
        ("recorded living hunt rule respects instance isolation when inside vs outside a zone", RecordedHuntInstanceRule),
        ("missing A ranks trigger exactly one review pass only on incomplete maps", MissingRecheckOnce),
        ("review pass stops early when the missing A rank is found", MissingRecheckEarlyComplete),
        ("multi-world grants each world its own single review pass for missing A ranks", MultiWorldRecheckOnce),
        ("DR coverage mode also rechecks incomplete maps once and only once", DRCoverageRecheckOnce),
        ("recorded patrol checks all living points confirms alive marks missing dead and skips other instances", RecordedPatrolMarksMissingWithoutDeleting),
        ("recorded patrol pauses on combat without falsely marking missing and resumes after leaving combat", RecordedPatrolCombatPause),
        ("preset patrol pauses on combat without timeout and resumes to completion after leaving combat", PresetCombatPauseResume),
        ("DR coverage pauses on combat keeps covered progress and resumes after leaving combat", DRCoverageCombatPauseResume),
        ("TrainManager marks missing patrol targets dead without deleting and revives on fresh live scan", TrainManagerPatrolPersistence),
        ("Configuration persists RecordedPatrol mode and RecheckMissingOnce default true", ConfigPersistence),
        ("consecutive complete maps skip in a single tick without idle wait", ConsecutiveCompleteMapsSkipInSingleTick),
        ("HuntDeathMonitor short-circuits safely on empty or out-of-zone records", DeathMonitorShortCircuitSafety),
    ];

    private static void Check(bool condition, string message = "Patrol enhancement assertion failed")
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static PatrolRoute Route(uint territory, params float[] xs) => new()
    {
        TerritoryId = territory,
        MapId = territory + 100,
        Expansion = 5,
        Name = $"地图{territory}",
        Points = (xs.Length == 0 ? [200f] : xs).Select(x => new PatrolPoint { Position = new(x, 0, 0), ForA = true, ForB = false }).ToList(),
    };

    private static PatrolOptions PresetOptions(bool recheck = true) => new()
    {
        RouteMode = PatrolRouteMode.Preset,
        RankA = true,
        RankB = false,
        Mount = false,
        Takeoff = false,
        Radius = 10,
        WaitMs = 1000,
        UseRecordedHunts = true,
        RecheckMissingOnce = recheck,
    };

    private static void FinderRecordingLifecycle()
    {
        var host = new Host();
        var session = new PatrolSession(host);
        var route = Route(10, 100);
        var options = PresetOptions(recheck: false);

        foreach (var manuallyRecording in new[] { false, true })
        {
            host.Recording = manuallyRecording;
            Check(!session.Start([], options, 0));
            session.Stop();
            Check(host.Recording == manuallyRecording && host.RecordingChanges.Count == 0);
        }

        Check(session.Start([route], options, 0) && host.Recording);
        session.Stop();
        Check(!host.Recording && host.RecordingChanges.SequenceEqual([true, false]));

        host.RecordingChanges.Clear();
        Check(session.Start([route], options, 1) && host.Recording);
        host.Recording = false;
        Check(!session.Start([route], options, 2));
        session.Tick(2);
        Check(session.Active && !host.Recording && host.RecordingChanges.SequenceEqual([true]));
        host.Context = host.Context with { LoggedIn = false };
        session.Tick(3);
        Check(!session.Active && !host.Recording && host.RecordingChanges.SequenceEqual([true, false]));

        host.Recording = true;
        session.Tick(4);
        session.Stop();
        Check(host.Recording && host.RecordingChanges.SequenceEqual([true, false]));
    }

    private static void SkipCompleteMapsBeforeTeleport()
    {
        var host = new Host();
        host.RecordedByMap[(101, 10)] = [new PatrolDetection(1, true), new PatrolDetection(2, true)];
        host.RecordedByMap[(101, 11)] = [new PatrolDetection(3, true), new PatrolDetection(4, true)];
        host.RecordedByMap[(101, 12)] = [new PatrolDetection(5, true)]; // Still missing 1 A rank

        var session = new PatrolSession(host);
        var routes = new[] { Route(10, 100), Route(11, 200), Route(12, 300) };
        Check(session.Start(routes, PresetOptions(recheck: false), 0));
        long now = 0;
        for (var i = 0; i < 30 && session.Active; i++)
        {
            session.Tick(now);
            if (session.State == PatrolState.Moving) host.Context = host.Context with { Position = host.LastTarget };
            now += 1100;
        }
        Check(session.State == PatrolState.Completed);
        Check(!host.TeleportedTerritories.Contains(11), "Complete map 11 should be skipped without teleporting");
        Check(host.TeleportedTerritories.SequenceEqual(new uint[] { 12 }), "Only incomplete map 12 should be teleported to");
        Check(host.MovedTerritories.SequenceEqual(new uint[] { 12 }), "Only incomplete map 12 should be patrolled");
    }

    private static void DeadRecordsAndWorldSkip()
    {
        var worldA = new HuntTrainWorld(101, "A服", "测试", 0);
        var worldB = new HuntTrainWorld(102, "B服", "测试", 0);
        var host = new Host();
        // World A already has 2 living A ranks recorded on its only map; World B has only 1.
        host.RecordedByMap[(101, 10)] = [new PatrolDetection(1, true), new PatrolDetection(2, true)];
        host.RecordedByMap[(102, 10)] = [new PatrolDetection(1, true)];
        host.Context = host.Context with { World = 103 };

        var options = PresetOptions(recheck: false);
        options.Worlds = [worldA, worldB];
        var session = new PatrolSession(host);
        Check(session.Start([Route(10, 100)], options, 0));
        long now = 0;
        for (var i = 0; i < 40 && session.Active; i++)
        {
            session.Tick(now);
            if (session.State == PatrolState.ChangingWorld) { host.ArriveWorld(session.TargetWorld!.WorldID); session.Tick(++now); }
            if (session.State == PatrolState.Moving) host.Context = host.Context with { Position = host.LastTarget };
            now += 1100;
        }
        Check(session.State == PatrolState.Completed);
        Check(host.ChangedWorlds.SequenceEqual(new uint[] { 102 }), "World 101 was already complete and must not trigger world travel");
        Check(host.MovedTerritories.SequenceEqual(new uint[] { 10 }));
    }

    private static void RecordedHuntInstanceRule()
    {
        var staleSonar = new HuntTrainMob("A怪", 1, 1190, 860, 0, "荒野", new(10, 10), DateTime.UtcNow.AddHours(-5), false, 101, "A服")
        { Source = HuntRecordSource.Sonar };
        var imported = new HuntTrainMob("A怪2", 2, 1190, 860, 0, "荒野", new(20, 20), DateTime.UtcNow.AddHours(-3), false, 101, "A服")
        { Source = HuntRecordSource.Import };
        var dead = new HuntTrainMob("死怪", 3, 1190, 860, 0, "荒野", new(30, 30), DateTime.UtcNow, true, 101, "A服");
        var instanced = new HuntTrainMob("分线怪", 4, 1190, 860, 2, "荒野", new(25, 25), DateTime.UtcNow, false, 101, "A服");

        Check(PatrolTravelPlanner.RecordedLivingHunt(staleSonar, 101, 1190, 860, null));
        Check(PatrolTravelPlanner.RecordedLivingHunt(imported, 101, 1190, 860, 0));
        Check(!PatrolTravelPlanner.RecordedLivingHunt(dead, 101, 1190, 860, null));
        Check(!PatrolTravelPlanner.RecordedLivingHunt(instanced, 101, 1190, 860, null), "Instanced record must not pre-skip before entering zone");
        Check(PatrolTravelPlanner.RecordedLivingHunt(instanced, 101, 1190, 860, 2));
        Check(!PatrolTravelPlanner.RecordedLivingHunt(instanced, 101, 1190, 860, 1));
    }

    private static void MissingRecheckOnce()
    {
        var host = new Host();
        host.ScanByMap[10] = [new PatrolDetection(1, true), new PatrolDetection(2, true)]; // Map 10 finds both A ranks
        host.ScanByMap[11] = [new PatrolDetection(3, true)]; // Map 11 misses 1 A rank permanently

        var session = new PatrolSession(host);
        Check(session.Start([Route(10, 100), Route(11, 200)], PresetOptions(recheck: true), 0));
        var sawReview = false;
        long now = 0;
        for (var i = 0; i < 60 && session.Active; i++)
        {
            session.Tick(now);
            sawReview |= session.IsReviewPass;
            if (session.State == PatrolState.Moving) host.Context = host.Context with { Position = host.LastTarget };
            now += 1100;
        }
        Check(session.State == PatrolState.Completed && sawReview);
        Check(host.MovedTerritories.Count(t => t == 10) == 0, "Complete map 10 must not be patrolled or rechecked");
        Check(host.MovedTerritories.Count(t => t == 11) == 2, $"Incomplete map 11 must run initial + exactly 1 review pass, got {host.MovedTerritories.Count(t => t == 11)}");
    }

    private static void MissingRecheckEarlyComplete()
    {
        var host = new Host();
        host.ScanByMap[10] = [new PatrolDetection(1, true)];
        var session = new PatrolSession(host);
        Check(session.Start([Route(10, 100, 200)], PresetOptions(recheck: true), 0));
        long now = 0;
        var injected = false;
        for (var i = 0; i < 60 && session.Active; i++)
        {
            session.Tick(now);
            if (session.IsReviewPass && !injected)
            {
                injected = true;
                host.ScanByMap[10] = [new PatrolDetection(1, true), new PatrolDetection(2, true)];
            }
            if (session.State == PatrolState.Moving) host.Context = host.Context with { Position = host.LastTarget };
            now += 1100;
        }
        Check(session.State == PatrolState.Completed && injected);
        Check(host.MovedTerritories.Count == 2, "Review pass should complete immediately upon finding the second A rank without extra moves");
    }

    private static void MultiWorldRecheckOnce()
    {
        var host = new Host();
        var options = PresetOptions(recheck: true);
        options.Worlds = [new(101, "A服", "测试", 0), new(102, "B服", "测试", 0)];
        var session = new PatrolSession(host);
        Check(session.Start([Route(10, 100)], options, 0));
        long now = 0;
        for (var i = 0; i < 80 && session.Active; i++)
        {
            session.Tick(now);
            if (session.State == PatrolState.ChangingWorld) { host.ArriveWorld(session.TargetWorld!.WorldID); session.Tick(++now); }
            if (session.State == PatrolState.Moving) host.Context = host.Context with { Position = host.LastTarget };
            now += 1100;
        }
        Check(session.State == PatrolState.Completed);
        Check(host.RecordingChanges.SequenceEqual([true, false]), "World travel and review must share one recording session");
        Check(host.MovesByWorld.GetValueOrDefault(101u) == 2 && host.MovesByWorld.GetValueOrDefault(102u) == 2,
            $"Each server must run initial + 1 recheck: A={host.MovesByWorld.GetValueOrDefault(101u)}, B={host.MovesByWorld.GetValueOrDefault(102u)}");
    }

    private static void DRCoverageRecheckOnce()
    {
        var host = new Host();
        var options = new PatrolOptions
        {
            RouteMode = PatrolRouteMode.DRCoverage,
            RankA = true,
            RankB = false,
            Mount = true,
            Takeoff = true,
            UseRecordedHunts = true,
            RecheckMissingOnce = true,
        };
        var session = new PatrolSession(host);
        Check(session.Start([Route(10, 100)], options, 0));
        long now = 0;
        var reviewSeen = 0;
        for (var i = 0; i < 60 && session.Active; i++)
        {
            session.Tick(now);
            if (session.IsReviewPass) reviewSeen++;
            now += 300;
        }
        Check(session.State == PatrolState.Completed && reviewSeen > 0 && host.Ends == 1);
        Check(host.RecordingChanges.SequenceEqual([true, false]), "Completing a DR map must keep recording through the review pass");
    }

    private static void RecordedPatrolMarksMissingWithoutDeleting()
    {
        var host = new Host();
        var aliveTarget = new PatrolRecordedTarget(101, 10, 110, 0, 1001, "存活怪", "地图10", 5, new(10, 10), new(100, 0, 0));
        var missingTarget = new PatrolRecordedTarget(101, 10, 110, 0, 1002, "丢失怪", "地图10", 5, new(20, 20), new(500, 0, 0));
        var otherLine = new PatrolRecordedTarget(101, 10, 110, 2, 1003, "异线怪", "地图10", 5, new(25, 25), new(600, 0, 0));
        var corpseTarget = new PatrolRecordedTarget(101, 11, 111, 0, 1004, "尸体怪", "地图11", 5, new(15, 15), new(300, 0, 0));
        host.PatrolTargets[101] = [aliveTarget, missingTarget, otherLine, corpseTarget];
        host.ScanByMap[10] = [new PatrolDetection(1001, true, new(100, 0, 0))];
        host.CorpsesByMap[11] = [new PatrolDetection(1004, true, new(300, 0, 0))];

        var options = new PatrolOptions { RouteMode = PatrolRouteMode.RecordedPatrol, Mount = false, Takeoff = false, WaitMs = 3000 };
        var session = new PatrolSession(host);
        Check(session.Start(Array.Empty<PatrolRoute>(), options, 0));
        long now = 0;
        for (var i = 0; i < 80 && session.Active; i++)
        {
            session.Tick(now);
            if (session.State == PatrolState.Moving)
                host.Context = host.Context with { Position = host.LastTarget };
            now += 1000;
        }
        Check(session.State == PatrolState.Completed);
        Check(session.PatrolAlive == 1 && session.PatrolMarkedDead == 2 && session.PatrolChecked == 3);
        Check(host.RecordingChanges.SequenceEqual([true, false]), "Recorded-point patrol must close recording after its final map");
        Check(host.AliveConfirmed.SequenceEqual(new uint[] { 1001 }));
        Check(host.MarkedDead.Order().SequenceEqual(new uint[] { 1002, 1004 }));
        Check(!host.MarkedDead.Contains(1003), "Monster on a different instance must never be marked dead");
    }

    private static void RecordedPatrolCombatPause()
    {
        var host = new Host();
        var missingTarget = new PatrolRecordedTarget(101, 10, 110, 0, 2001, "待核对怪", "地图10", 5, new(10, 10), new(500, 0, 0));
        host.PatrolTargets[101] = [missingTarget];
        var options = new PatrolOptions { RouteMode = PatrolRouteMode.RecordedPatrol, Mount = false, Takeoff = false, WaitMs = 3000 };
        var session = new PatrolSession(host);
        Check(session.Start(Array.Empty<PatrolRoute>(), options, 0));
        session.Tick(0); session.Tick(100);
        host.Context = host.Context with { Position = new(500, 22, 0) }; // Hovering 22m above recorded ground point
        session.Tick(200);
        Check(session.State == PatrolState.Scanning);
        // Enter combat during verification wait: must pause and NOT mark missing even after 150s in combat
        host.Context = host.Context with { InCombat = true };
        session.Tick(500);
        Check(session.State == PatrolState.PausedCombat && session.Active && host.MarkedDead.Count == 0);
        session.Tick(150000);
        Check(session.State == PatrolState.PausedCombat && session.Active && host.MarkedDead.Count == 0);
        // Leave combat: resumes, waits full duration, then marks missing dead
        host.Context = host.Context with { InCombat = false };
        session.Tick(151000);
        Check(session.State == PatrolState.PreparingMove);
        session.Tick(151500);
        Check(session.State == PatrolState.Scanning && host.MarkedDead.Count == 0);
        session.Tick(154500);
        Check(session.State == PatrolState.Completed && host.MarkedDead.SequenceEqual(new uint[] { 2001 }));
    }

    private static void PresetCombatPauseResume()
    {
        var host = new Host();
        var session = new PatrolSession(host);
        Check(session.Start([Route(10, 100, 200)], PresetOptions(recheck: false), 0));
        session.Tick(0); session.Tick(100);
        Check(session.State == PatrolState.Moving && host.Navigating);
        // Aggro mob: stops navigation and pauses instead of terminating
        host.Context = host.Context with { InCombat = true };
        session.Tick(200);
        Check(session.State == PatrolState.PausedCombat && session.Active && !host.Navigating && host.Stops == 1);
        // Stay in combat for 5 minutes: no timeout
        session.Tick(300200);
        Check(session.State == PatrolState.PausedCombat && session.Active);
        // Leave combat: automatically resumes and finishes patrol
        host.Context = host.Context with { InCombat = false };
        long now = 301000;
        for (var i = 0; i < 30 && session.Active; i++)
        {
            session.Tick(now);
            if (session.State == PatrolState.Moving) host.Context = host.Context with { Position = host.LastTarget };
            now += 1100;
        }
        Check(session.State == PatrolState.Completed);
    }

    private static void DRCoverageCombatPauseResume()
    {
        var host = new Host();
        var options = new PatrolOptions
        {
            RouteMode = PatrolRouteMode.DRCoverage,
            RankA = true,
            RankB = false,
            Mount = true,
            Takeoff = true,
            UseRecordedHunts = false,
            RecheckMissingOnce = false,
        };
        var session = new PatrolSession(host);
        Check(session.Start([Route(10, 100, 700)], options, 0));
        long now = 0;
        for (; now <= 5000 && session.State != PatrolState.Moving; now += 100) session.Tick(now);
        Check(session.State == PatrolState.Moving && session.CompletedPoints == 1 && host.Navigating);
        // Pull aggro mid-flight: stops movement, preserves covered point count, never releases coverage lease
        host.Context = host.Context with { InCombat = true };
        session.Tick(now += 100);
        Check(session.State == PatrolState.PausedCombat && session.Active && !host.Navigating && session.CompletedPoints == 1 && host.Ends == 0);
        // Long fight does not time out
        session.Tick(now += 250000);
        Check(session.State == PatrolState.PausedCombat && session.Active && host.Ends == 0);
        // Leave combat: resumes and finishes remaining point
        host.Context = host.Context with { InCombat = false };
        var sawResumeMove = false;
        for (var i = 0; i < 60 && session.Active; i++)
        {
            now += 200;
            session.Tick(now);
            if (session.State == PatrolState.Moving)
            {
                sawResumeMove = true;
                host.Context = host.Context with { Position = host.LastTarget };
            }
        }
        Check(session.State == PatrolState.Completed && sawResumeMove && host.Ends == 1);
    }

    private static void TrainManagerPatrolPersistence()
    {
        using var dir = new TemporaryDirectory();
        var file = Path.Combine(dir.Path, "HuntTrain.json");
        var world = new HuntTrainWorld(101, "A服", "测试大区", 0);
        using (var manager = new TrainManager(NullGui.Instance, NullGui.Instance, file, () => world))
        {
            var mob = new HuntTrainMob("荒野怪", 13400, 1190, 860, 0, "夏劳尼荒野", new(12.3f, 14.5f), DateTime.UtcNow, false, 101, "A服", "测试大区", new(-624, 30, -244));
            manager.AddMob(mob);
            var marked = manager.MarkPatrolMissingDead(101, 13400, 1190, 860, 0);
            Check(marked != null && marked.Dead);
            Check(manager.GetTrainRecords(101).Count == 1, "Marking missing patrol target dead must preserve the record without deleting");
            Check(manager.MarkPatrolMissingDead(101, 13400, 1190, 860, 0) == null, "Already-dead record should not be marked twice");

            var observed = new FakeNpc(13400, new(-400, 10, 290));
            manager.RecordScannedLivingMob(observed, 1190, 860, 0, "夏劳尼荒野", 100);
            manager.RecordScannedLivingMob(new FakeNpc(13401, new(-200, 10, 170)), 1190, 860, 0, "夏劳尼荒野", 100);
            Check(manager.GetTrainRecords(101).Count == 1);
            Check(marked!.Dead && marked.WorldPosition == new Vector3(-624, 30, -244));
            manager.RecordTrain = true;
            manager.RecordScannedLivingMob(observed, 1190, 860, 0, "夏劳尼荒野", 100);
            var revived = manager.GetTrainRecords(101).Single();
            Check(!revived.Dead && revived.WorldPosition == new Vector3(-400, 10, 290));
        }

        using var reloaded = new TrainManager(NullGui.Instance, NullGui.Instance, file, () => world);
        Check(reloaded.GetTrainRecords(101).Count == 1 && !reloaded.GetTrainRecords(101)[0].Dead);
    }

    private static void ConfigPersistence()
    {
        var defaults = JsonConvert.DeserializeObject<Configuration>("{}")!;
        Check(defaults.HuntFinderRecheckMissingOnce);
        defaults.HuntFinderRouteMode = PatrolRouteMode.RecordedPatrol;
        defaults.HuntFinderRecheckMissingOnce = false;
        var roundTrip = JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(defaults))!;
        Check(roundTrip.HuntFinderRouteMode == PatrolRouteMode.RecordedPatrol && !roundTrip.HuntFinderRecheckMissingOnce);
    }

    private static void ConsecutiveCompleteMapsSkipInSingleTick()
    {
        var host = new Host();
        host.Context = host.Context with { Territory = 9, Map = 109 };
        host.RecordedByMap[(101, 10)] = [new PatrolDetection(1, true), new PatrolDetection(2, true)];
        host.RecordedByMap[(101, 11)] = [new PatrolDetection(3, true), new PatrolDetection(4, true)];
        host.RecordedByMap[(101, 12)] = [new PatrolDetection(5, true)];

        var session = new PatrolSession(host);
        Check(session.Start([Route(10, 100), Route(11, 200), Route(12, 300)], PresetOptions(recheck: false), 0));
        session.Tick(0);
        Check(session.CurrentRoute?.TerritoryId == 12, $"Expected single tick to skip maps 10 & 11 directly to 12, got {session.CurrentRoute?.TerritoryId}");
        Check(host.TeleportedTerritories.SequenceEqual(new uint[] { 12 }), "Expected immediate teleport to map 12 on the same tick");
    }

    private static void DeathMonitorShortCircuitSafety()
    {
        var monitor = new HuntDeathMonitor();
        var zoneA = new PatrolContext(101, 10, 110, 0, new(100, 0, 0), true, true, false, false);
        var zoneB = new PatrolContext(101, 11, 111, 0, new(100, 0, 0), true, true, false, false);
        var mob = new HuntTrainMob("A怪", 5001, 11, 111, 0, "地图11", new(10, 10), DateTime.UtcNow, false, 101, "A服", "测试", new(100, 0, 0));

        // Empty records and records in another zone must short-circuit without mutating dead state
        Check(!monitor.Update(zoneA, Array.Empty<HuntTrainMob>(), Array.Empty<HuntObservation>(), 1000));
        Check(!monitor.Update(zoneA, [mob], [new HuntObservation(5001, new(100, 0, 0), 0, 100)], 2000));
        Check(!mob.Dead);

        // Entering the matching zone with a corpse observation marks dead as expected
        Check(monitor.Update(zoneB, [mob], [new HuntObservation(5001, new(100, 0, 0), 0, 100)], 3000));
        Check(mob.Dead);
    }

    private sealed class NullGui : IChatGui, IGameGui
    {
        public static readonly NullGui Instance = new();
        public void Print(SeString _) { }
        public void OpenMapWithMapLink(MapLinkPayload _) { }
    }

    private sealed record FakeNpc(uint NameId, Vector3 Position) : IBattleNpc
    {
        public SeString Name => new() { TextValue = $"怪{NameId}" };
    }

    private sealed class Host : IPatrolHost
    {
        public PatrolContext Context { get; set; } = new(101, 10, 110, 0, Vector3.Zero, true, true, false, false);
        public bool Navigating { get; set; }
        public string NavigationMessage => "停止";
        public string WorldTravelError => string.Empty;
        public bool WorldTravelBusy { get; set; }
        public bool Recording;
        public List<bool> RecordingChanges { get; } = new();
        public void SetPatrolRecording(bool enabled)
        {
            Recording = enabled;
            RecordingChanges.Add(enabled);
        }
        public int Stops, Ends;
        public Vector3 LastTarget;
        public List<uint> ChangedWorlds = new();
        public List<uint> TeleportedTerritories = new();
        public List<uint> MovedTerritories = new();
        public Dictionary<uint, int> MovesByWorld = new();
        public Dictionary<(uint World, uint Territory), IReadOnlyList<PatrolDetection>> RecordedByMap = new();
        public Dictionary<uint, IReadOnlyList<PatrolDetection>> ScanByMap = new();
        public Dictionary<uint, IReadOnlyList<PatrolDetection>> CorpsesByMap = new();
        public Dictionary<uint, IReadOnlyList<PatrolRecordedTarget>> PatrolTargets = new();
        public List<uint> AliveConfirmed = new();
        public List<uint> MarkedDead = new();

        public string WorldVisitProblem(HuntTrainWorld world) => string.Empty;
        public bool ChangeWorld(HuntTrainWorld world, out string error)
        { ChangedWorlds.Add(world.WorldID); WorldTravelBusy = true; error = string.Empty; return true; }
        public void AbortWorldTravel() => WorldTravelBusy = false;
        public void ArriveWorld(uint world)
        { WorldTravelBusy = false; Context = Context with { World = world, Ready = true, LoggedIn = true }; }

        public bool BeginCoverage(out string error) { error = string.Empty; return true; }
        public void EndCoverage() => Ends++;
        public bool BeginCoveragePath(PatrolRoute route, Vector3 destination) { LastTarget = destination; return true; }
        public List<Vector3>? TakeCoveragePath() => [LastTarget];
        public bool FollowCoveragePath(PatrolRoute route, List<Vector3> path)
        { LastTarget = path[^1]; Navigating = true; return true; }

        public bool Teleport(PatrolRoute route, out string error)
        {
            TeleportedTerritories.Add(route.TerritoryId);
            Context = Context with { Territory = route.TerritoryId, Map = route.MapId, Position = Vector3.Zero };
            error = string.Empty;
            return true;
        }

        public bool PrepareMount(bool mount, bool takeoff, out string message) { message = string.Empty; return true; }
        public bool Move(PatrolRoute route, PatrolPoint point, out Vector3 destination, out string error)
        {
            MovedTerritories.Add(route.TerritoryId);
            MovesByWorld[Context.World] = MovesByWorld.GetValueOrDefault(Context.World) + 1;
            destination = LastTarget = point.Position ?? new Vector3(point.MapPosition.X, 0, point.MapPosition.Y);
            Navigating = true;
            error = string.Empty;
            return true;
        }
        public void StopNavigation() { Stops++; Navigating = false; }
        public IReadOnlyList<PatrolDetection> Scan(bool rankA, bool rankB) =>
            ScanByMap.GetValueOrDefault(Context.Territory) ?? Array.Empty<PatrolDetection>();
        public IReadOnlyList<PatrolDetection> ScanCorpses(bool rankA) =>
            CorpsesByMap.GetValueOrDefault(Context.Territory) ?? Array.Empty<PatrolDetection>();
        public IReadOnlyList<PatrolDetection> RecordedDetections(uint worldId, PatrolRoute route, uint? instance, bool rankA, bool rankB) =>
            RecordedByMap.GetValueOrDefault((worldId, route.TerritoryId)) ?? Array.Empty<PatrolDetection>();
        public IReadOnlyList<PatrolRecordedTarget> RecordedPatrolTargets(uint worldId, int expansionFilter) =>
            PatrolTargets.GetValueOrDefault(worldId) ?? Array.Empty<PatrolRecordedTarget>();
        public bool ConfirmRecordedTargetAlive(PatrolRecordedTarget target, Vector3? livePosition) { AliveConfirmed.Add(target.MobId); return true; }
        public bool MarkRecordedTargetDead(PatrolRecordedTarget target) { MarkedDead.Add(target.MobId); return true; }
    }
}
