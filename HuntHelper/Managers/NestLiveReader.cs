using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HuntHelper.Managers;

// Nest reports map coordinates and the last observation, not world coordinates or first discovery.
internal readonly record struct NestLiveEntry(uint MobId, uint WorldId, string WorldName, uint TerritoryId,
    uint Instance, Vector2 Position, DateTime SeenUtc, string Rank = "S");

/// <summary>One anonymous snapshot of the public /hunt/live board, shared by both recorders.</summary>
internal sealed class NestLiveReader : IDisposable
{
    private const string Endpoint = "https://nest.garlandtools.cn/api/hunts/snapshot?all_worlds=1&type=hunt";
    private const long MaxAgeMs = 120_000;
    private const long ClockSkewMs = 10_000;
    private readonly HttpClient client;
    private int pending;

    internal NestLiveReader() : this(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All
    }) { }

    internal NestLiveReader(HttpMessageHandler handler)
    {
        client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 2 * 1024 * 1024
        };
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RankA-helper");
    }

    internal async Task<IReadOnlyList<NestLiveEntry>> ReadAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref pending, 1) != 0) throw new InvalidOperationException("雀窝正在读取。");
        try
        {
            var bytes = await client.GetByteArrayAsync(Endpoint, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var entries = Parse(bytes, DateTimeOffset.UtcNow);
            token.ThrowIfCancellationRequested();
            return entries;
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("读取雀窝超时。", ex);
        }
        catch (JsonException ex) { throw new InvalidDataException("无法识别雀窝实时数据。", ex); }
        finally { Volatile.Write(ref pending, 0); }
    }

    internal static IReadOnlyList<NestLiveEntry> Parse(ReadOnlyMemory<byte> bytes, DateTimeOffset utcNow)
    {
        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || Text(root, "type") != "snapshot" || Text(root, "region") != "cn" ||
            (root.TryGetProperty("world", out var world) && world.ValueKind != JsonValueKind.Null) ||
            !root.TryGetProperty("results", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("雀窝未返回国服实时列表。");

        long local = utcNow.ToUnixTimeMilliseconds();
        if (!Timestamp(root, "now", out long now) || now < local - MaxAgeMs || now > local + ClockSkewMs)
            throw new InvalidDataException("雀窝实时数据已过期或系统时间不准确。");

        // A death report may have no coordinates. Compare identity and time before validating the live payload.
        var newest = new Dictionary<(string Rank, uint Mob, uint World, uint Zone, uint Instance), (long Seen, NestLiveEntry? Entry)>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || Text(row, "type") != "hunt") continue;
            var rank = Text(row, "rank");
            if (rank is not ("A" or "S") ||
                !Id(row, "rawId", out uint mob) || mob == 0 ||
                !Id(row, "worldId", out uint server) || server is 0 or > ushort.MaxValue ||
                !Id(row, "territoryId", out uint zone) || zone is 0 or > ushort.MaxValue ||
                !Timestamp(row, "lastUpdated", out long seen) || seen < now - MaxAgeMs || seen > now + 5000 ||
                seen < local - MaxAgeMs || seen > local + ClockSkewMs) continue;
            uint instance = 0;
            if (Text(row, "instance") != "" && (!Id(row, "instance", out instance) || instance > 9)) continue;
            var key = (rank, mob, server, zone, instance);
            if (newest.TryGetValue(key, out var old) &&
                (old.Seen > seen || old.Seen == seen && old.Entry == null)) continue;

            NestLiveEntry? entry = null;
            if (row.TryGetProperty("isFinished", out var finished) && finished.ValueKind == JsonValueKind.False &&
                (!row.TryGetProperty("endedReason", out var reason) || reason.ValueKind == JsonValueKind.Null ||
                    reason.ValueKind == JsonValueKind.String && reason.GetString() == "") &&
                (!row.TryGetProperty("endedAt", out var ended) || ended.ValueKind == JsonValueKind.Null ||
                    ended.ValueKind == JsonValueKind.Number && ended.TryGetInt64(out var end) && end == 0) &&
                Number(row, "progress", out float hp) && hp is > 0 and <= 100 &&
                Text(row, "worldName") is { Length: > 0 and <= 32 } name && !string.IsNullOrWhiteSpace(name) &&
                Number(row, "x", out float x) && x is >= 1 and <= 100 &&
                Number(row, "y", out float y) && y is >= 1 and <= 100)
                entry = new(mob, server, name, zone, instance, new(x, y),
                    DateTimeOffset.FromUnixTimeMilliseconds(seen).UtcDateTime, rank);
            // Equally recent contradictory reports have no safe winner.
            if (old.Seen == seen && old.Entry != entry) entry = null;
            newest[key] = (seen, entry);
        }

        var results = new List<NestLiveEntry>(newest.Count);
        foreach (var row in newest.Values)
            if (row.Entry is { } live) results.Add(live);
        return results;
    }

    private static string? Text(JsonElement row, string key) =>
        row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Timestamp(JsonElement row, string key, out long value)
    {
        value = 0;
        return row.TryGetProperty(key, out var number) && number.ValueKind == JsonValueKind.Number &&
               number.TryGetInt64(out value) && value > 0;
    }

    // The board's IDs and coordinates are normally strings, but HP is numeric.
    private static bool Id(JsonElement row, string key, out uint value)
    {
        value = 0;
        if (!row.TryGetProperty(key, out var number)) return false;
        return number.ValueKind == JsonValueKind.Number ? number.TryGetUInt32(out value) :
            number.ValueKind == JsonValueKind.String && uint.TryParse(number.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool Number(JsonElement row, string key, out float value)
    {
        value = 0;
        if (!row.TryGetProperty(key, out var number)) return false;
        return number.ValueKind == JsonValueKind.Number ? number.TryGetSingle(out value) :
            number.ValueKind == JsonValueKind.String && float.TryParse(number.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    public void Dispose() => client.Dispose();
}
