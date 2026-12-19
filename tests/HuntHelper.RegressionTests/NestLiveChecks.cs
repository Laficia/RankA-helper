using HuntHelper.Managers;
using System.Net;
using System.Text.Json;

internal static partial class Program
{
    private static void NestLiveChecks()
    {
        // Public CN /hunt/live example. "lastUpdated" and "now" are Unix milliseconds.
        const long now = 1797114266176;
        const long seen = 1797114264000;
        var at = DateTimeOffset.FromUnixTimeMilliseconds(now);
        Dictionary<string, object?> Row(params (string Key, object? Value)[] fields)
        {
            var row = new Dictionary<string, object?>
            {
                ["id"] = "hunt-8905", ["rawId"] = "8905", ["type"] = "hunt", ["rank"] = "S", ["name"] = "戾虫",
                ["worldId"] = "1081", ["worldName"] = "神意之地", ["territoryId"] = "813", ["territoryName"] = "雷克兰德",
                ["instance"] = "", ["x"] = "31.1", ["y"] = "22.32", ["progress"] = 100,
                ["lastUpdated"] = seen, ["isFinished"] = false
            };
            foreach (var (key, value) in fields)
                if (value == null) row.Remove(key); else row[key] = value;
            return row;
        }
        IReadOnlyList<NestLiveEntry> Read(params object[] results) => NestLiveReader.Parse(
            JsonSerializer.SerializeToUtf8Bytes(new { type = "snapshot", region = "cn", world = (string?)null, now, results }), at);

        var entry = Read(Row()).Single();
        Equal(new NestLiveEntry(8905, 1081, "神意之地", 813, 0, new(31.1f, 22.32f),
            DateTimeOffset.FromUnixTimeMilliseconds(seen).UtcDateTime), entry);
        Equal(DateTimeKind.Utc, entry.SeenUtc.Kind);
        var latest = Row(("x", 24.7), ("progress", 0.1), ("lastUpdated", now));
        var otherWorld = Row(("worldId", 1044), ("worldName", "拉诺西亚"));
        var otherInstance = Row(("instance", "2"));
        var live = Read(latest, otherWorld, Row(), otherInstance, Row(("instance", 2)));
        Equal(3, live.Count);
        Near(24.7f, live.Single(x => x.WorldId == 1081 && x.Instance == 0).Position.X);
        var dead = Row(("lastUpdated", now), ("isFinished", true), ("x", null), ("y", null));
        Equal(0, Read(Row(), dead).Count);
        Equal(0, Read(dead, latest).Count);
        Equal(0, Read(latest, dead).Count);
        Equal(1, Read(Row(("progress", 0)), latest).Count);
        Equal(2, Read(latest, dead, otherWorld, otherInstance).Count);

        var a = Row(("rank", "A"), ("lastUpdated", now - 120_000));
        var aDead = Row(("rank", "A"), ("lastUpdated", now), ("isFinished", true), ("x", null), ("y", null));
        Equal("A", Read(a).Single().Rank);
        Equal(0, Read(Row(("rank", "A"), ("lastUpdated", now - 120_001))).Count);
        Equal(0, Read(a, aDead).Count);
        Equal(0, Read(aDead, Row(("rank", "A"), ("lastUpdated", now))).Count);
        Equal("S", Read(a, aDead, latest).Single().Rank);
        Equal("A", Read(a, dead).Single().Rank);
        var conflict = Row(("rank", "A"), ("lastUpdated", now - 120_000), ("x", "2.4"));
        Equal(0, Read(a, conflict).Count);
        Equal(0, Read(conflict, a).Count);
        Equal(1, Read(a, a).Count);
        (string Key, object? Value)[] invalid =
        [
            ("rank", "B"), ("rank", "SS"), ("type", "fate"), ("progress", 0), ("progress", null), ("progress", 101),
            ("progress", "NaN"), ("isFinished", null), ("isFinished", true), ("endedReason", "killed"), ("endedAt", now),
            ("isFinished", "false"), ("endedReason", 1), ("endedAt", "unknown"),
            ("rawId", "hunt-8905"), ("worldId", 0), ("worldId", -1), ("worldName", " "), ("territoryId", "0"),
            ("instance", "10"), ("instance", -1), ("instance", null), ("x", "31,1"), ("x", "Infinity"), ("x", null),
            ("y", 0), ("y", 101), ("lastUpdated", now / 1000), ("lastUpdated", now - 121000), ("lastUpdated", now + 6000)
        ];
        foreach (var field in invalid)
        {
            Equal(0, Read(Row(field)).Count);
            Equal(0, Read(Row(("rank", "A"), field)).Count);
        }
        // Spawned SS bosses (e.g. Ker 10615, Arch Aethereater 13406) are accepted, while SS minions (10616/13407) are rejected.
        var ssKer = Read(Row(("rank", "SS"), ("rawId", "10615"), ("name", "克尔"), ("territoryId", "961"))).Single();
        Equal("SS", ssKer.Rank);
        Equal(10615u, ssKer.MobId);
        Equal(0, Read(Row(("rank", "SS"), ("rawId", "10616"), ("name", "克尔的侍从"), ("territoryId", "961"))).Count);
        Equal(0, Read(Row(("rank", "SS"), ("rawId", "13407"), ("name", "水晶化身"), ("territoryId", "1187"))).Count);
        Equal(1, Read("bad", Row(("x", false)), Row(("worldId", "1044"), ("worldName", "拉诺西亚"))).Count);
        foreach (var header in new[]
        {
            new { type = "history", region = "cn", now, results = new[] { Row() } },
            new { type = "snapshot", region = "jp", now, results = new[] { Row() } },
            new { type = "snapshot", region = "cn", now = now - 121000, results = new[] { Row() } },
            new { type = "snapshot", region = "cn", now = now + 121000, results = new[] { Row() } }
        }) Throws<InvalidDataException>(() => NestLiveReader.Parse(JsonSerializer.SerializeToUtf8Bytes(header), at));

        using var handler = new NestHandler();
        using var reader = new NestLiveReader(handler);
        using var stop = new CancellationTokenSource();
        var pending = reader.ReadAsync(stop.Token);
        Throws<InvalidOperationException>(() => reader.ReadAsync(default).GetAwaiter().GetResult());
        stop.Cancel();
        Throws<OperationCanceledException>(() => pending.GetAwaiter().GetResult());
        Throws<OperationCanceledException>(() => reader.ReadAsync(stop.Token).GetAwaiter().GetResult());
        Throws<TimeoutException>(() => reader.ReadAsync(default).GetAwaiter().GetResult());
        Throws<InvalidDataException>(() => reader.ReadAsync(default).GetAwaiter().GetResult());
        Equal(0, reader.ReadAsync(default).GetAwaiter().GetResult().Count);
        Equal(4, handler.Count);
    }

    private sealed class NestHandler : HttpMessageHandler
    {
        internal int Count;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Equal(HttpMethod.Get, request.Method);
            Equal("https://nest.garlandtools.cn/api/hunts/snapshot?all_worlds=1&type=hunt", request.RequestUri!.AbsoluteUri);
            True(request.Content == null && !request.Headers.Contains("Cookie") && request.Headers.Authorization == null);
            switch (++Count)
            {
                case 1: await Task.Delay(Timeout.InfiniteTimeSpan, token); break;
                case 2: throw new TaskCanceledException("Simulated timeout");
                case 3: return new(HttpStatusCode.OK) { Content = new StringContent("<html>unavailable</html>") };
            }
            return new(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    type = "snapshot", region = "cn", now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    results = Array.Empty<object>()
                }))
            };
        }
    }
}
