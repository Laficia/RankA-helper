using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using HuntHelper.Managers;
using HuntHelper.Gui;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;

internal static class BearRiftClientChecks
{
    internal static (string Name, Action Run)[] Tests =>
    [
        ("Bear Narrow-rift reads only the requested world and explicit instance", ScopedRequest),
        ("Bear Narrow-rift rejects malformed responses and ambiguous points", MalformedResponse),
        ("Bear Narrow-rift respects throttling, cancellation and unsupported lines", FailedRequest),
        ("Bear timers strictly scope kill and maintenance cycles and exclude missing records", TimerCases),
        ("Bear skips map queries during cooldown and reuses live batch timer results", WindowGate),
        ("Bear renews an open directory shortly before the hard expiry", DirectoryRenewal),
        ("Rift picker lists only open world instances and does not fetch map points when browsed", OpenDirectory),
        ("A 19-world rift route stays available across timer refreshes while Bear maps are paced and renewed", MultiWorldQueue)
    ];

    private sealed class Reply(HttpStatusCode status, string payload) : HttpMessageHandler
    {
        internal List<(string World, string Hunt)> Scopes { get; } = new();
        internal int TimerPosts { get; private set; }
        internal bool Cooling { get; init; }
        internal string? TimerFixture { get; set; }
        internal Task? TimerDelay { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri?.Host == "tracker.beartoolkit.com")
            {
                if (request.Method == HttpMethod.Get)
                    return new(HttpStatusCode.OK) { Content = new StringContent("""<input type="hidden" name="csrfmiddlewaretoken" value="test-only-session">""") };
                if (request.Method != HttpMethod.Post || request.RequestUri.AbsolutePath != "/api/lastDeathTimers" ||
                    request.Headers.GetValues("X-CSRFToken").Single() != "test-only-session") throw new Exception("Unexpected timer request");
                TimerPosts++;
                if (TimerDelay != null) await TimerDelay.WaitAsync(token);
                using var timerBody = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
                if (timerBody.RootElement.GetProperty("RankType").GetString() != "sRank") throw new Exception("Wrong timer scope");
                var worlds = timerBody.RootElement.GetProperty("QueryDeathTimers").EnumerateArray().Select(w => w.GetString());
                var timestamp = DateTimeOffset.UtcNow.AddHours(Cooling ? -4 : -85).ToUnixTimeSeconds();
                string timers = JsonSerializer.Serialize(new { timers = worlds.SelectMany(w => new[] { "Narrow-rift", "Narrow-rift 1", "Narrow-rift 2", "Narrow-rift 3" }.Select(h =>
                    new { worldName = w, huntName = h, huntKey = h, lastDeathTime = timestamp, isMaint = false, missingCounter = 0 })) });
                return new(HttpStatusCode.OK) { Content = new StringContent(TimerFixture ?? timers) };
            }
            if (request.Method != HttpMethod.Post || request.RequestUri?.AbsoluteUri != "https://tracker-api.beartoolkit.com/public/huntmap")
                throw new Exception("Unexpected Bear API request");
            using var message = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Scopes.Add((message.RootElement.GetProperty("WorldName").GetString()!, message.RootElement.GetProperty("HuntName").GetString()!));
            var response = new HttpResponseMessage(status) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
            if (status == HttpStatusCode.TooManyRequests) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(3));
            return response;
        }
    }

    private static void ScopedRequest()
    {
        const string data = """{"spawnPoints":[{"key":"SpawnPoint06","x":8.2309,"y":20.425,"state":false,"verified":false}]}""";
        foreach (uint instance in new uint[] { 0, 1, 3 })
        {
            var http = new Reply(HttpStatusCode.OK, data);
            using var client = new BearNarrowRiftClient(http);
            var result = client.FetchAsync("银泪湖", instance, default).GetAwaiter().GetResult().Points;
            var name = instance == 0 ? "Narrow-rift" : $"Narrow-rift {instance}";
            if (result.Count != 1 || result[0] != new BearRiftPoint(6, 8.2309f, 20.425f) || http.Scopes.Single() != ("银泪湖", name))
                throw new Exception("Unexpected Bear point or query scope");
            Throws<InvalidOperationException>(() => client.FetchAsync("银泪湖", instance, default).GetAwaiter().GetResult());
            if (http.Scopes.Count != 1) throw new Exception("Repeated the pending or recently refreshed query");
        }
        using var empty = new BearNarrowRiftClient(new Reply(HttpStatusCode.OK, """{"spawnPoints":[]}"""));
        if (empty.FetchAsync("银泪湖", 0, default).GetAwaiter().GetResult().Points.Count != 0)
            throw new Exception("An empty candidate list must not turn into a spawn position");
    }

    private static void MalformedResponse()
    {
        foreach (var data in new[] {
            "null", "{}", """{"spawnPoints":null}""",
            """{"spawnPoints":[{"key":"SpawnPoint01","x":5,"y":6},{"key":"SpawnPoint01","x":7,"y":8}]}""",
            """{"spawnPoints":[{"key":"wrong","x":5,"y":6}]}""",
            """{"spawnPoints":[{"key":"SpawnPoint01","x":100,"y":1}]}""",
            """{"spawnPoints":[{"key":"SpawnPoint01","x":15,"y":"14.5"}]}"""
        })
        {
            using var client = new BearNarrowRiftClient(new Reply(HttpStatusCode.OK, data));
            Throws<InvalidDataException>(() => client.FetchAsync("水晶塔", 2, default).GetAwaiter().GetResult());
        }
    }

    private static void FailedRequest()
    {
        var http = new Reply(HttpStatusCode.TooManyRequests, "{}");
        using var client = new BearNarrowRiftClient(http);
        Throws<OperationCanceledException>(() => client.FetchAsync("银泪湖", 1, new CancellationToken(true)).GetAwaiter().GetResult());
        Throws<InvalidOperationException>(() => client.FetchAsync("银泪湖", 1, default).GetAwaiter().GetResult());
        var throttled = Throws<InvalidOperationException>(() => client.FetchAsync("银泪湖", 0, default).GetAwaiter().GetResult());
        if (!throttled.Message.Contains("秒后") || http.Scopes.Count != 1) throw new Exception("Retry-After was ignored");
        var missing = new Reply(HttpStatusCode.BadRequest, "{}");
        using var bad = new BearNarrowRiftClient(missing);
        Throws<InvalidOperationException>(() => bad.FetchAsync("银泪湖", 1, default).GetAwaiter().GetResult());
        if (missing.Scopes.Single() != ("银泪湖", "Narrow-rift 1")) throw new Exception("Cross-instance fallback");
    }

    private static T Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T ex) { return ex; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static void TimerCases()
    {
        var now = DateTimeOffset.UtcNow;
        var last = now.AddHours(-70).ToUnixTimeMilliseconds() / 1000m;
        using var j = JsonDocument.Parse(JsonSerializer.Serialize(new { timers = new object[] {
            new { huntName = "Narrow-rift", huntKey = "Narrow-rift", worldName = "银泪湖", lastDeathTime = last, isMaint = false, missingCounter = 0 },
            new { huntName = "Narrow-rift", huntKey = "Narrow-rift 1", worldName = "银泪湖", lastDeathTime = last, isMaint = true, missingCounter = 0 },
            new { huntName = "Narrow-rift 2", huntKey = "Narrow-rift 2", worldName = "银泪湖", lastDeathTime = last, isMaint = false, missingCounter = 1 },
            new { huntName = "Narrow-rift 3", huntKey = "Narrow-rift 3", worldName = "银泪湖", lastDeathTime = 0, isMaint = false, missingCounter = 0 },
            new { huntName = "Narrow-rift 4", huntKey = "Narrow-rift 5", worldName = "银泪湖", lastDeathTime = last, isMaint = false, missingCounter = 0 },
            new { huntName = "Narrow-rift 6", huntKey = "Narrow-rift 6", worldName = "银泪湖", lastDeathTime = last, isMaint = false },
            new { huntName = "Narrow-rift", huntKey = "Narrow-rift", worldName = "水晶塔", lastDeathTime = last, isMaint = true, missingCounter = 0 },
            new { huntName = "Other", huntKey = "Other", worldName = "银泪湖", lastDeathTime = last, isMaint = true, missingCounter = 0 }
        }}));
        var rows = BearNarrowRiftClient.ParseTimers(j.RootElement, new HashSet<string>{ "银泪湖" }, now);
        var baseWindow = rows.Single(w => w.Instance == 0);
        var firstLine = rows.Single(w => w.Instance == 1);
        if (rows.Count != 2 || baseWindow.IsOpen(now) || !firstLine.IsOpen(now) ||
            baseWindow.IsOpen(baseWindow.OpensAt.AddMilliseconds(-1)) || !baseWindow.IsOpen(baseWindow.OpensAt) ||
            !baseWindow.IsOpen(baseWindow.ForcedAt.AddDays(1)) || firstLine.IsFresh(now.AddMinutes(2)))
            throw new Exception("Wrong instance, open/forced boundary or freshness");
    }

    private static void OpenDirectory()
    {
        var now = DateTimeOffset.UtcNow;
        string timerFixture = JsonSerializer.Serialize(new { timers = new[] {
            new { worldName = "银泪湖", huntName = "Narrow-rift", huntKey = "Narrow-rift", lastDeathTime = now.AddHours(-2).ToUnixTimeSeconds(), isMaint = false, missingCounter = 0 },
            new { worldName = "银泪湖", huntName = "Narrow-rift 2", huntKey = "Narrow-rift 2", lastDeathTime = now.AddHours(-85).ToUnixTimeSeconds(), isMaint = false, missingCounter = 0 },
        } });
        var reply = new Reply(HttpStatusCode.OK, """{"spawnPoints":[{"key":"SpawnPoint1","x":18.2,"y":22.3}]}""")
            { TimerFixture = timerFixture };
        using var queries = new RiftQueueQueries(new HuntRiftStore([], () => { }), new BearNarrowRiftClient(reply));
        HuntTrainWorld[] worlds = [new(1106, "银泪湖", "", 0), new(1175, "水晶塔", "", 0)];
        queries.Open();
        if (!SpinWait.SpinUntil(() => { queries.Tick(worlds); return queries.OpenScopes.Count != 0; }, 2000))
            throw new Exception("The picker did not receive the batch timer result");
        if (!queries.OpenScopes.SequenceEqual([(1106u, "银泪湖", 2u)]) || reply.TimerPosts != 1 || reply.Scopes.Count != 0)
            throw new Exception("An unverified world, cooling line, or implicit map lookup reached the picker");
        queries.Request((1106, "银泪湖", 0));
        queries.Tick(worlds);
        if (reply.Scopes.Count != 0) throw new Exception("A cooling line requested a candidate table");
        queries.Request((1106, "银泪湖", 2));
        if (!SpinWait.SpinUntil(() => { queries.Tick(worlds); return queries.Candidates((1106, "银泪湖", 2)).Length == 1; }, 2000))
            throw new Exception("Explicit selection did not obtain points on the open line");
        if (!reply.Scopes.SequenceEqual([("银泪湖", "Narrow-rift 2")]))
            throw new Exception("Point lookup escaped the selected world and instance");
    }

    private static void MultiWorldQueue()
    {
        var start = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var now = start;
        long originalCycle = start.AddHours(-86).ToUnixTimeSeconds();
        var worlds = Enumerable.Range(1, 19).Select(i => new HuntTrainWorld((uint)(1000 + i), $"测试服{i:D2}", "", 0)).ToArray();
        var persisted = worlds.Select(w => new HuntRiftStop(w.WorldID, w.WorldName, 0, 18.2f, 22.3f, start.AddMinutes(-10),
            originalCycle * 1000)).ToList();
        var store = new HuntRiftStore(persisted, () => { }, () => now);
        var http = new Reply(HttpStatusCode.OK, """{"spawnPoints":[{"key":"SpawnPoint1","x":18.2,"y":22.3}]}""");
        string Timers(bool changed) => JsonSerializer.Serialize(new { timers = worlds
            .Where(w => !changed || w != worlds[1])
            .Select(w => new { worldName = w.WorldName, huntName = "Narrow-rift", huntKey = "Narrow-rift",
                lastDeathTime = changed && w == worlds[0] ? now.AddHours(-1).ToUnixTimeSeconds() : originalCycle,
                isMaint = false, missingCounter = 0 }) });
        http.TimerFixture = Timers(false);
        using var q = new RiftQueueQueries(store, new BearNarrowRiftClient(http, () => now), () => now);
        q.Open();
        void Pump() { for (int i = 0; i < 6; i++) q.Tick(worlds); }
        if (!SpinWait.SpinUntil(() => { Pump(); return store.Stops.Count > 0; }, 2000))
            throw new Exception("Initial batch and first scheduled point lookup never completed");
        int lastRequests = http.Scopes.Count, lastRequestAt = 0;
        for (int elapsed = 1; elapsed < 1210; elapsed++)
        {
            now = start.AddSeconds(elapsed);
            if (elapsed is 317 or 318)
            {
                q.RefreshDirectory();
                q.Request((worlds[^1].WorldID, worlds[^1].WorldName, 0));
            }
            Pump();
            if (http.Scopes.Count != lastRequests)
            {
                if (http.Scopes.Count != lastRequests + 1 || elapsed - lastRequestAt < 16)
                    throw new Exception("Point-map requests escaped the 16-second batch pacing");
                lastRequests = http.Scopes.Count;
                lastRequestAt = elapsed;
            }
            if (elapsed > 300 && store.Stops.Count != worlds.Length)
                throw new Exception($"Available rift stops rotated out of the verified route at second {elapsed} ({store.Stops.Count})");
        }
        if (http.TimerPosts != 11 || worlds.Any(w => http.Scopes.Count(s => s.World == w.WorldName) < 2))
            throw new Exception("A world missed its timed point renewal or a cached refresh caused an extra timer call");
        // During a slow timer refresh the last genuinely fresh result remains valid for at most ten more seconds.
        var slowResponse = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.TimerFixture = Timers(true);
        http.TimerDelay = slowResponse.Task;
        now = start.AddSeconds(1210);
        Pump();
        if (store.Stops.Count != 19 || http.TimerPosts != 12) throw new Exception("The scheduled directory update flickered a fresh route");
        now = start.AddSeconds(1220);
        Pump();
        if (store.Stops.Count != 0) throw new Exception("An in-flight directory update bypassed the hard two-minute timing limit");
        slowResponse.SetResult(true);
        if (!SpinWait.SpinUntil(() => { Pump(); return store.Stops.Count == 17; }, 2000) ||
            store.Stops.Any(s => s.WorldId == worlds[0].WorldID || s.WorldId == worlds[1].WorldID) ||
            persisted.Any(s => s.WorldId == worlds[0].WorldID) || !persisted.Any(s => s.WorldId == worlds[1].WorldID))
            throw new Exception("New kill and missing timer did not immediately revoke eligibility with correct persistence");
    }

    private static void WindowGate()
    {
        var http = new Reply(HttpStatusCode.OK, """{"spawnPoints":[]}""") { Cooling = true };
        using var client = new BearNarrowRiftClient(http);
        var batch = client.CheckWorldsAsync(new[]{"银泪湖","水晶塔"}, default).GetAwaiter().GetResult();
        if (batch.Count != 8 || http.TimerPosts != 1) throw new Exception("Did not batch world timers");
        var result = client.FetchAsync("水晶塔", 3, default).GetAwaiter().GetResult();
        if (result.Window.IsOpen(DateTimeOffset.UtcNow) || result.Points.Count != 0 || http.Scopes.Count != 0 || http.TimerPosts != 1)
            throw new Exception("Fetched map points outside the verified trigger period");
    }

    private static void DirectoryRenewal()
    {
        var start = DateTimeOffset.UtcNow;
        var now = start;
        var http = new Reply(HttpStatusCode.OK, """{"spawnPoints":[]}""");
        using var client = new BearNarrowRiftClient(http, () => now);
        var target = new[] { "银泪湖", "水晶塔" };
        var original = client.CheckWorldsAsync(target, default).GetAwaiter().GetResult()[("银泪湖", 0u)];
        now = start.AddSeconds(109);
        client.CheckWorldsAsync(target, default, true).GetAwaiter().GetResult();
        now = start.AddSeconds(110);
        client.CheckWindowAsync("水晶塔", 0, default).GetAwaiter().GetResult();
        if (http.TimerPosts != 1) throw new Exception("Single-world lookup renewed a fresh timer prematurely");
        var updated = client.CheckWorldsAsync(target, default, true).GetAwaiter().GetResult()[("银泪湖", 0u)];
        if (http.TimerPosts != 2 || updated.CheckedAt != now || !original.IsFresh(now) ||
            original.IsFresh(start.AddMinutes(2))) throw new Exception("Wrong proactive renewal or hard expiry");
    }
}
