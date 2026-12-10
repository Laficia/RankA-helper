using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using HuntHelper.Gui;
using HuntHelper.Managers;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;

internal static class RiftBatchChecks
{
    internal static (string Name, Action Run)[] Tests =>
    [
        ("Rift batch waits for the initial directory and isolates regions, instances, and empty successes", RegionalBatch),
        ("Rift batch cancellation and Bear Retry-After retain results and pace subsequent requests", StopAndThrottle),
        ("Rift batch stops offering a closed scope even when its turn has already been queued", CloseDuringBatch),
        ("Switching regions during an in-flight map lookup keeps completion and macros world-scoped", SwitchDuringFetch),
        ("A saved out-of-region route keeps its renewal slot during a regional batch", RenewDuringBatch)
    ];

    private sealed class Fixture : HttpMessageHandler
    {
        internal readonly HuntTrainWorld[] Worlds =
            [new(1106, "银泪湖", "", 0), new(1175, "水晶塔", "", 0), new(1044, "拉诺西亚", "", 0)];
        internal readonly DateTimeOffset Start = DateTimeOffset.UtcNow;
        internal DateTimeOffset Now;
        internal List<(string World, string Hunt, DateTimeOffset At)> Maps = [];
        internal Task? TimerDelay, MapDelay;
        internal bool ThrottleFirst, CoolSecondLine, FailTimers;
        internal readonly RiftQueueQueries Queries;
        internal readonly HuntRiftStore Store;
        internal Fixture(bool savedOutside = false)
        {
            Now = Start;
            List<HuntRiftStop> saved = savedOutside
                ? [new(1044, "拉诺西亚", 0, 18.2f, 22.3f, Start.AddMinutes(-12), Start.AddHours(-86).ToUnixTimeSeconds() * 1000)]
                : [];
            Store = new(saved, () => throw new Exception("Bulk fetching wrote a route without a user action"), () => Now);
            Queries = new(Store, new BearNarrowRiftClient(this, () => Now), () => Now);
            Queries.Open();
        }
        internal void Pump(int seconds = 0)
        {
            Now = Now.AddSeconds(seconds);
            for (int i = 0; i < 8; i++) Queries.Tick(Worlds);
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            if (message.Method == HttpMethod.Get) return Ok("""<input name="csrfmiddlewaretoken" value="test">""");
            if (message.RequestUri!.AbsolutePath == "/api/lastDeathTimers")
            {
                if (TimerDelay != null) await TimerDelay.WaitAsync(token);
                if (FailTimers) return new(HttpStatusCode.BadGateway);
                object Timer(string world, int line, bool cooling = false)
                {
                    var hunt = line == 0 ? "Narrow-rift" : $"Narrow-rift {line}";
                    return new { worldName = world, huntName = hunt, huntKey = hunt,
                        lastDeathTime = Start.AddHours(cooling ? -1 : -86).ToUnixTimeSeconds(), isMaint = false, missingCounter = 0 };
                }
                return Ok(JsonSerializer.Serialize(new { timers = new[] { Timer("银泪湖", 1), Timer("银泪湖", 2, CoolSecondLine),
                    Timer("水晶塔", 0, true), Timer("拉诺西亚", 0) } }));
            }
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(token));
            var world = json.RootElement.GetProperty("WorldName").GetString()!;
            var hunt = json.RootElement.GetProperty("HuntName").GetString()!;
            Maps.Add((world, hunt, Now));
            if (MapDelay != null) await MapDelay.WaitAsync(token);
            if (ThrottleFirst && Maps.Count == 1)
            {
                var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(65));
                return limited;
            }
            return hunt.EndsWith(" 2") ? Ok("""{"spawnPoints":[]}""")
                : Ok("""{"spawnPoints":[{"key":"SpawnPoint1","x":18.2,"y":22.3}]}""");
        }
        private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    }

    private static void RegionalBatch()
    {
        var f = new Fixture();
        using var q = f.Queries;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.TimerDelay = gate.Task;
        q.RequestBatch([f.Worlds[0], f.Worlds[1]]);
        f.Pump();
        if (!q.BatchRunning || f.Maps.Count > 0) throw new Exception("Batch used unverified timers on initial open");
        gate.SetResult();
        if (!SpinWait.SpinUntil(() => { f.Pump(); return q.Candidates((1106, "银泪湖", 1)).Length == 1; }, 2000))
            throw new Exception("First result never appeared progressively");
        f.Pump(15);
        if (f.Maps.Count != 1) throw new Exception("Burst request before 16 seconds");
        f.Pump(1);
        if (q.BatchRunning || !q.BatchProgress.Contains("2/2") || q.BatchProgress.Contains("未核实") ||
            !f.Maps.Select(m => (m.World, m.Hunt)).SequenceEqual([("银泪湖", "Narrow-rift 1"), ("银泪湖", "Narrow-rift 2")]) ||
            q.Candidates((1106, "银泪湖", 2)).Length != 0 || f.Store.Stops.Count != 0)
            throw new Exception("Region, cooldown, or empty-success handling failed");
        q.RequestBatch(f.Worlds);
        f.Pump(16);
        if (q.BatchRunning || !q.BatchProgress.Contains("3/3") || f.Maps.Count != 3 ||
            q.Candidates((1044, "拉诺西亚", 0)).Single().WorldName != "拉诺西亚" ||
            q.Candidates((1106, "银泪湖", 1)).Single().Instance != 1)
            throw new Exception("All-world batch discarded cached maps, confused identities, or refetched empty map");
        q.RequestBatch([f.Worlds[1]]);
        f.Pump();
        if (q.BatchRunning || !q.BatchProgress.Contains("没有") || f.Maps.Count != 3)
            throw new Exception("No active scopes incorrectly stayed queued");
    }

    private static void StopAndThrottle()
    {
        var f = new Fixture { ThrottleFirst = true };
        using var q = f.Queries;
        q.RequestBatch(f.Worlds);
        f.Pump();
        f.Pump(64);
        if (f.Maps.Count != 1 || !q.BatchRunning) throw new Exception("Batch ran during Retry-After");
        f.Pump(1);
        f.Pump(16);
        f.Pump(39);
        if (q.BatchRunning || f.Maps.Count != 4 || !q.BatchProgress.Contains("3/3") || q.BatchProgress.Contains("未核实") ||
            f.Maps.Zip(f.Maps.Skip(1)).Any(pair => pair.Second.At - pair.First.At < TimeSpan.FromSeconds(16)))
            throw new Exception("Throttled scope failed or escaped serial pacing");
        q.RequestBatch(f.Worlds);
        f.Pump(150);
        q.CancelBatch();
        int count = f.Maps.Count;
        f.Pump(20);
        if (q.BatchRunning || f.Maps.Count != count || q.Candidates((1106, "银泪湖", 1)).Length != 1)
            throw new Exception("Cancel fetched additional scopes or cleared valid return values");
    }

    private static void CloseDuringBatch()
    {
        var f = new Fixture();
        using var q = f.Queries;
        q.RequestBatch(f.Worlds);
        f.Pump();
        // Only the first map has finished. A new kill for a queued scope arrives before its turn.
        f.CoolSecondLine = true;
        f.Pump(110);
        f.Pump(16);
        if (q.BatchRunning || f.Maps.Count != 2 || q.OpenScopes.Any(s => s.Instance == 2) ||
            f.Maps.Any(s => s.Hunt == "Narrow-rift 2"))
            throw new Exception("Closing a scope kept it visible");
        // A directory failure carries an actionable result rather than a misleading empty success.
        f.FailTimers = true;
        q.RequestBatch(f.Worlds);
        f.Pump(110);
        if (q.BatchRunning || !q.BatchProgress.Contains("无法核实"))
            throw new Exception("Unavailable directory claimed the batch completed successfully");
    }

    private static void SwitchDuringFetch()
    {
        var f = new Fixture();
        using var q = f.Queries;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.MapDelay = gate.Task;
        q.RequestBatch([f.Worlds[0]]);
        f.Pump();
        if (f.Maps.Single().World != "银泪湖") throw new Exception("First region did not start");
        q.CancelBatch();
        q.RequestBatch([f.Worlds[2]]);
        gate.SetResult();
        if (!SpinWait.SpinUntil(() => { f.Pump(); return q.Candidates((1106, "银泪湖", 1)).Length == 1; }, 2000) ||
            !q.BatchRunning || f.Maps.Count != 1 || q.Candidates((1044, "拉诺西亚", 0)).Length != 0)
            throw new Exception("Old region completion leaked into the new group");
        f.Pump(16);
        if (q.BatchRunning || !q.BatchProgress.Contains("1/1") || f.Maps.Count != 2 ||
            q.Candidates((1044, "拉诺西亚", 0)).Single().AsMacroTarget().WorldName != "拉诺西亚")
            throw new Exception("Switched group lost its own candidate's macro target");
    }

    private static void RenewDuringBatch()
    {
        var f = new Fixture(savedOutside: true);
        using var q = f.Queries;
        q.RequestBatch([f.Worlds[0]]);
        f.Pump();
        f.Pump(16);
        if (!q.BatchRunning || f.Store.Stops.Single().WorldId != 1044 || f.Maps.Count != 2)
            throw new Exception("Bulk fetch starved saved route verification or counted the other region's map");
        f.Pump(16);
        if (q.BatchRunning || !q.BatchProgress.Contains("2/2") || f.Maps.Count != 3)
            throw new Exception("Periodic route refresh starved regional batch");
    }
}
