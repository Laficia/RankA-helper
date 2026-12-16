using HuntHelper.Managers;
using System.Net;
using System.Text.Json;

internal static partial class Program
{
    private static void NestKillChecks()
    {
        // The CN history feed uses Unix milliseconds and an empty string for an unsplit zone.
        const long now = 1797429809133, ended = 1797429819000;
        var clock = DateTimeOffset.FromUnixTimeMilliseconds(now);
        var death = DateTimeOffset.FromUnixTimeMilliseconds(ended).UtcDateTime;
        Dictionary<string, object?> Kill(params (string Key, object? Value)[] fields)
        {
            var row = new Dictionary<string, object?>
            {
                ["observationId"] = 31536748, ["id"] = "hunt-13442", ["rawId"] = "13442",
                ["type"] = "hunt", ["rank"] = "A", ["name"] = "惊雨蟾蜍",
                ["worldId"] = "1175", ["worldName"] = "晨曦王座", ["territoryId"] = "1188", ["instance"] = "",
                ["x"] = "20.04", ["y"] = "28.33", ["lastUpdated"] = ended, ["progress"] = 0, ["isFinished"] = true,
                ["endedReason"] = "killed", ["endedAt"] = ended
            };
            foreach (var (key, value) in fields)
                if (value is null) row.Remove(key); else row[key] = value;
            return row;
        }

        IReadOnlyList<NestLiveEntry> Read(params object[] results) => NestLiveReader.ParseAKills(
            JsonSerializer.SerializeToUtf8Bytes(new { type = "history", region = "cn", world = (string?)null, now, results }), clock);
        var report = Read(Kill(), Kill()).Single();
        Equal(new NestLiveEntry(13442, 1175, "晨曦王座", 1188, 0, new(20.04f, 28.33f), death, "A", death), report);
        Equal(DateTimeKind.Utc, report.KilledUtc!.Value.Kind);
        Equal(2u, Read(Kill(("instance", "2"))).Single().Instance);
        Equal(4, Read(Kill(), Kill(("instance", 1)), Kill(("worldId", "1201"), ("worldName", "红茶川")),
            Kill(("territoryId", "1189"))).Count);
        Equal(0, Read().Count);
        Equal(death, Read(Kill(("x", null), ("y", null), ("lastUpdated", now - 30000))).Single().SeenUtc);
        Equal(1, Read(Kill(("endedAt", now - 21_600_000))).Count);
        Equal(1, Read(Kill(("endedAt", now + 15_000))).Count);
        (string Key, object? Value)[] invalid =
        [
            ("rank", "S"), ("rank", "B"), ("type", "fate"), ("rawId", null), ("worldId", 0),
            ("worldName", " "), ("territoryId", 0), ("instance", null), ("instance", "10"),
            ("isFinished", null), ("isFinished", false), ("isFinished", "true"),
            ("endedReason", "missing"), ("endedReason", "expired"), ("endedReason", null), ("endedReason", ""),
            ("progress", 1), ("endedAt", null), ("endedAt", 0), ("endedAt", now / 1000),
            ("endedAt", now + 15_001), ("endedAt", now - 21_600_001)
        ];
        foreach (var field in invalid)
            Equal(0, Read(Kill(("lastUpdated", ended), field)).Count);

        Equal(report, Read(Kill(("endedAt", now - 10000)), Kill()).Single());
        Equal(report, Read(Kill(), Kill(("endedAt", now - 10000))).Single());
        foreach (var header in new[]
        {
            new { type = "snapshot", region = "cn", now, results = new[] { Kill() } },
            new { type = "history", region = "jp", now, results = new[] { Kill() } },
            new { type = "history", region = "cn", now = now - 121_000, results = new[] { Kill() } }
        }) Throws<InvalidDataException>(() => NestLiveReader.ParseAKills(JsonSerializer.SerializeToUtf8Bytes(header), clock));

        using var handler = new NestKillHandler();
        using var reader = new NestLiveReader(handler);
        Equal(0, reader.ReadAKillsAsync([0], default).GetAwaiter().GetResult().Count);
        Equal(0, handler.Count);
        var pending = reader.ReadAKillsAsync([1175, 1183, 1175], default);
        Throws<InvalidOperationException>(() => reader.ReadAKillsAsync([1175], default).GetAwaiter().GetResult());
        var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        handler.Body.SetResult(JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "history", region = "cn", now = time, offset = 0, limit = 200, hasMore = true,
            results = new[] { Kill(("endedAt", time)), Kill(("endedAt", time), ("worldId", "1201")) }
        }));
        Equal(1175u, pending.GetAwaiter().GetResult().Single().WorldId);
        Equal(1, handler.Count);
    }

    private sealed class NestKillHandler : HttpMessageHandler
    {
        internal int Count;
        internal readonly TaskCompletionSource<byte[]> Body = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            Equal(HttpMethod.Get, request.Method);
            True(request.Content == null && !request.Headers.Contains("Cookie") && request.Headers.Authorization == null);
            var url = request.RequestUri!.AbsoluteUri;
            True(url.StartsWith("https://nest.garlandtools.cn/api/hunts/history?rank=A&outcome=killed&all_worlds=1&type=hunt&offset=0&limit=200&from="));
            True(url.EndsWith("&worlds=ChenXiWangZuo,YinLeiHu2"));
            var from = long.Parse(url.Split("from=")[1].Split('&')[0]);
            True(Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - from - 21_600_000) < 5000);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(await Body.Task.WaitAsync(token)) };
        }
    }
}
