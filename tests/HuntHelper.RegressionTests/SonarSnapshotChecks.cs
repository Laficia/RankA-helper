using HuntHelper;
using HuntHelper.Managers;
using HuntHelper.Managers.Automation;
using HuntHelper.Managers.Hunts;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;

internal static partial class SonarEventChecks
{
    private sealed class LiveFixture : IDisposable
    {
        private readonly TemporaryDirectory _dir = new();
        internal readonly Host Chat = new();
        internal readonly TrainManager A, S;
        internal readonly Configuration Config = new();
        internal readonly SonarChatRecorder Recorder;
        internal readonly List<SonarLiveEntry> Entries = [];
        internal readonly DateTime Now = DateTime.UtcNow;
        internal int Reads, Saves;
        internal bool Fail;
        internal uint World = 101;
        internal LiveFixture()
        {
            var host = Chat;
            HuntTrainWorld Visited() => new(World, World == 101 ? "银泪湖" : "水晶塔", "", 0);
            A = new(host, host, Path.Combine(_dir.Path, "a.json"), Visited, defaultARankMapOrder: true);
            S = new(host, host, Path.Combine(_dir.Path, "s.json"), Visited, m => m.MobID == 2);
            Recorder = new(host, new Client(), new Data(), new HuntManager(), A, S, Config, (_, _) => [0])
            {
                ReadSnapshot = (bool sRank, out List<SonarLiveEntry> rows, out string error) =>
                {
                    Reads++;
                    rows = Entries;
                    error = Fail ? "Sonar 未加载" : "";
                    return !Fail;
                },
                ResolveMap = id => id switch { 134 => new(30, 100, 5, "地图"), 135 => new(31, 100, 4, "旧图"), _ => default },
                SaveWorldOrder = () => Saves++,
            };
        }
        internal void BeginManualA(int version, params uint[] worlds) =>
            A.StartManualARecording(worlds, version, id => id switch { 1 => 7, 3 => 6, _ => null });
        internal SonarLiveEntry Row(uint id, uint world, uint instance, int minutes) =>
            new(id, world, 134, instance, new(15, 30, 48), Now.AddMinutes(-minutes), Now.AddMinutes(-minutes + 1));
        public void Dispose() { Recorder.Dispose(); S.Dispose(); A.Dispose(); _dir.Dispose(); }
    }

    private static void SnapshotS()
    {
        using var f = new LiveFixture();
        f.Entries.AddRange([f.Row(2, 101, 1, 4), f.Row(2, 102, 2, 5), f.Row(2, 101, 2, 6), f.Row(2, 102, 1, 10),
            f.Row(1, 101, 1, 14), f.Row(2, 999, 1, 15), f.Row(2, 101, 2, 3) with { Position = new(20, 30, 47), FoundUtc = f.Now.AddMinutes(-6) },
            f.Row(2, 101, 3, 4) with { Position = new(float.NaN, 100, 100) }, f.Row(2, 101, 4, 1) with { TerritoryId = 777 }]);
        f.A.RecordTrain = true;
        f.Recorder.TickSRecording(0);
        if (f.Reads != 0) throw new Exception("A must not trigger S snapshot");
        f.S.RecordTrain = true;
        f.Recorder.TickSRecording(1);
        var order = f.Config.SRankTrain.HuntTrainWorldTabOrder;
        var rows = f.S.GetAllTrainRecords(order);
        if (f.Saves != 1 || !rows.Select(m => (m.WorldID, m.Instance)).SequenceEqual([(102u, 1u), (102u, 2u), (101u, 2u), (101u, 1u)]) ||
            rows.Any(m => m.MobID != 2 || m.Dead || m.LastObservedUtc.HasValue || m.Source != HuntRecordSource.Sonar) ||
            rows[2].WorldPosition?.X != 20 || rows[2].Position != MapHelpers.ConvertToMapCoordinate(new(20, 30, 47), 100))
            throw new Exception("S grouping or coordinates: " + f.Recorder.SStatus);
        f.S.TrainRemove(rows[0]);
        f.Recorder.TickSRecording(20000);
        if (f.Reads != 1 || f.S.GetAllTrainRecords().Count != 3 || f.A.GetAllTrainRecords().Count != 0)
            throw new Exception("No re-add during recording");
        f.S.RecordTrain = false;
        f.Recorder.TickSRecording(21000);
        f.S.RecordTrain = true;
        f.Recorder.TickSRecording(22000);
        if (f.Reads != 2 || f.S.GetAllTrainRecords().Count != 4) throw new Exception("New session resync");
        var previous = f.S.GetAllTrainRecords(order);
        var manual = previous.AsEnumerable().Reverse().ToList();
        if (!f.S.ReorderSAll(order, previous, manual)) throw new Exception("manual order");
        f.S.RecordTrain = false; f.Recorder.TickSRecording(23000);
        f.S.RecordTrain = true; f.Entries.Add(f.Row(2, 101, 5, 1)); f.Recorder.TickSRecording(24000);
        var after = f.S.GetAllTrainRecords(order);
        if (after.Count != 5 || after[2].Instance != 5 || !after.Where(m => m.Instance != 5).SequenceEqual(manual))
            throw new Exception("Existing manual order lost");
    }

    private static void SnapshotA()
    {
        using var f = new LiveFixture();
        f.Entries.AddRange([f.Row(1, 101, 0, 2), f.Row(1, 102, 0, 3), f.Row(2, 101, 1, 5)]);
        var route = new PatrolRoute { TerritoryId = 134, MapId = 30, Expansion = 5, Points = [new()] };
        f.Recorder.PreloadA(101, [route]);
        f.A.RecordTrain = true;
        f.Recorder.TickSRecording(0);
        f.Recorder.PreloadA(102, [route]);
        if (f.Reads != 0) throw new Exception("Manual A recording or travel started a read");
        route.Expansion = 4; f.Recorder.PreloadA(101, [route]);
        route.Expansion = 5; route.MapId = 31; f.Recorder.PreloadA(101, [route]);
        route.MapId = 30; route.Points[0].ForA = false; f.Recorder.PreloadA(101, [route]);
        if (f.A.GetAllTrainRecords().Count != 0) throw new Exception("unselected results");
        route.Points[0].ForA = true;
        f.Recorder.PreloadA(101, [route]);
        var a = f.A.GetAllTrainRecords().Single();
        if (a.WorldID != 101 || a.MobID != 1 || f.S.GetAllTrainRecords().Count != 0) throw new Exception("Wrong rank or world");
        a.Dead = true;
        f.Recorder.PreloadA(101, [route]);
        if (!a.Dead || f.A.GetAllTrainRecords().Count != 1) throw new Exception("Duplicate or stale revival");
        f.World = 102;
        f.Recorder.PreloadA(102, [route]);
        if (f.A.GetTrainRecords(102).Single().MobID != 1 || f.A.GetAllTrainRecords().Count != 2)
            throw new Exception("arrival did not load second server");
    }

    private static void ManualASnapshot()
    {
        using var f = new LiveFixture();
        f.Entries.AddRange([f.Row(1, 101, 0, 2), f.Row(1, 102, 0, 3), f.Row(2, 102, 1, 1),
            f.Row(3, 102, 0, 2) with { TerritoryId = 135 }, f.Row(3, 101, 0, 2) with { TerritoryId = 135 }]);
        f.Recorder.TickSRecording(0);
        if (f.Reads != 0) throw new Exception("Sonar queried before confirmation");
        f.BeginManualA(7, 102);
        f.Recorder.TickSRecording(10);
        var row = f.A.GetAllTrainRecords().Single();
        if (row.WorldID != 102 || row.MobID != 1 || row.Source != HuntRecordSource.Sonar)
            throw new Exception("Manual snapshot used the player's server or the wrong version");
        f.A.TrainRemove(row);
        f.Recorder.TickSRecording(30_000);
        if (f.Reads != 1 || f.A.GetAllTrainRecords().Count != 0) throw new Exception("Repeated manual snapshot");
        f.A.RecordTrain = false;
        f.BeginManualA(6, 101, 102);
        f.Recorder.TickSRecording(30_001);
        var rows = f.A.GetAllTrainRecords();
        if (f.Reads != 2 || rows.Count != 2 || rows.Any(r => r.MobID != 3) || rows.Select(r => r.WorldID).Distinct().Count() != 2)
            throw new Exception("Second manual scope must replace the first in the same frame");
    }

    private static void ManualASnapshotRetry()
    {
        using var f = new LiveFixture();
        f.BeginManualA(7, 101);
        f.Config.HuntTrainCaptureSonar = false;
        f.Recorder.TickSRecording(0);
        f.Config.HuntTrainCaptureSonar = true;
        f.A.RecordingSuppressed = true;
        f.Recorder.TickSRecording(1);
        if (f.Reads != 0) throw new Exception("Disabled Sonar read");
        f.A.RecordingSuppressed = false;
        f.Fail = true;
        foreach (var now in new[] { 10, 11, 2510, 5010, 7510, 10010 }) f.Recorder.TickSRecording(now);
        if (f.Reads != 3) throw new Exception("Sonar retry budget should be three per session");
        f.A.RecordTrain = false;
        f.Recorder.TickSRecording(11000);
        f.BeginManualA(7, 101);
        f.Fail = false;
        f.Entries.Add(f.Row(1, 101, 0, 1));
        f.Recorder.TickSRecording(11001);
        if (f.Reads != 4 || f.A.GetTrainRecords(101).Single().MobID != 1) throw new Exception("Retry state leaked");
    }

    private static void SnapshotUnavailable()
    {
        using var f = new LiveFixture();
        f.Entries.Add(f.Row(2, 101, 0, 1));
        f.Fail = true;
        f.S.RecordTrain = true;
        f.Recorder.TickSRecording(0);
        if (!f.S.RecordTrain || !f.Recorder.SStatus.Contains("未加载")) throw new Exception("unavailable");
        f.S.RecordTrain = false;
        f.Fail = false;
        f.Recorder.TickSRecording(3000);
        f.S.RecordTrain = true; f.Config.SRankTrain.HuntTrainCaptureSonar = false;
        f.Recorder.TickSRecording(6000);
        if (f.S.GetAllTrainRecords().Count != 0 || f.Reads != 1) throw new Exception("recorded while disabled");
    }
}
