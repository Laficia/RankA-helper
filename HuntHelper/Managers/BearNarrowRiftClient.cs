using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HuntHelper.Managers;

internal sealed record BearRiftPoint(int Id, float X, float Y);
internal sealed class BearMapThrottledException(string message) : InvalidOperationException(message);

/// <summary>Reads Bear's remaining Narrow-rift candidate points for one requested world and instance.</summary>
internal sealed partial class BearNarrowRiftClient : IDisposable
{
    private static readonly Uri Endpoint = new("https://tracker-api.beartoolkit.com/public/huntmap");
    private readonly HttpClient client;
    private readonly Func<DateTimeOffset> utcNow;
    private readonly object gate = new();
    private readonly Dictionary<(string World, uint Instance), DateTimeOffset> lastSuccess = new();
    private DateTimeOffset nextRequest;
    private bool pending;

    internal DateTimeOffset NextMapRequest { get { lock (gate) return nextRequest; } }

    internal BearNarrowRiftClient() : this(new HttpClientHandler { AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All }) { }
    internal BearNarrowRiftClient(HttpMessageHandler handler, Func<DateTimeOffset>? utcNow = null)
    {
        this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RankA-helper");
    }

    internal async Task<BearRiftSnapshot> FetchAsync(string worldName, uint instance, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(worldName) || instance > 9)
            throw new ArgumentException("请先选择有效的服务器和分线。");
        token.ThrowIfCancellationRequested();
        var window = await CheckWindowAsync(worldName, instance, token).ConfigureAwait(false);
        if (!window.IsOpen(utcNow())) return new(window, Array.Empty<BearRiftPoint>());
        var key = (worldName, instance);
        lock (gate)
        {
            var now = utcNow();
            if (pending) throw new InvalidOperationException("熊站排点查询正在进行。");
            var available = nextRequest;
            if (lastSuccess.TryGetValue(key, out var fetched) && fetched.AddMinutes(2) > available)
                available = fetched.AddMinutes(2);
            if (now < available)
                throw new InvalidOperationException($"请在 {Math.Ceiling((available - now).TotalSeconds)} 秒后再刷新熊站排点。");
            pending = true;
            nextRequest = now.AddSeconds(15);
        }
        try
        {
            // An uninstanced map and explicit instance 1 are separate Bear queries. The response
            // doesn't repeat the world, so don't retry using a different world or instance.
            var huntName = instance == 0 ? "Narrow-rift" : "Narrow-rift " + instance.ToString(CultureInfo.InvariantCulture);
            using var body = new StringContent(JsonSerializer.Serialize(new { HuntName = huntName, WorldName = worldName }),
                Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(Endpoint, body, token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                var until = RetryAt(response);
                lock (gate)
                    if (until > nextRequest) nextRequest = until;
                throw new BearMapThrottledException("熊站限流或暂时不可用，请稍后重试。");
            }
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
                throw new InvalidOperationException("熊站未能提供所选服务器和分线的狭缝排点。");
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"熊站查询失败（HTTP {(int)response.StatusCode}）。");
            var points = ReadPoints(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            token.ThrowIfCancellationRequested();
            if (!window.IsFresh(utcNow()))
                throw new InvalidOperationException("熊站触发计时已过期，请重新核验。");
            lock (gate) lastSuccess[key] = utcNow();
            return new(window, points);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("连接熊站超时，请稍后重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("无法连接熊站，请稍后重试。", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("熊站返回了无法读取的排点数据。", ex);
        }
        finally
        {
            lock (gate) pending = false;
        }
    }

    private static IReadOnlyList<BearRiftPoint> ReadPoints(byte[] payload)
    {
        using var json = JsonDocument.Parse(payload);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("spawnPoints", out var rows) ||
            rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > 256)
            throw new InvalidDataException("熊站返回的排点列表格式无效。");
        var points = new List<BearRiftPoint>(rows.GetArrayLength());
        var ids = new HashSet<int>();
        foreach (var row in rows.EnumerateArray())
        {
            const string prefix = "SpawnPoint";
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("key", out var key) ||
                key.ValueKind != JsonValueKind.String || key.GetString() is not { } name ||
                !name.StartsWith(prefix, StringComparison.Ordinal) ||
                !int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                id < 1 || !ids.Add(id) || !ReadCoordinate(row, "x", out var x) || !ReadCoordinate(row, "y", out var y))
                throw new InvalidDataException("熊站返回的点位编号或地图坐标无效。");
            points.Add(new(id, x, y));
        }
        return points;
    }

    private static bool ReadCoordinate(JsonElement row, string key, out float value)
    {
        value = 0;
        return row.TryGetProperty(key, out var coordinate) && coordinate.ValueKind == JsonValueKind.Number &&
               coordinate.TryGetSingle(out value) && value is >= 1 and <= 42;
    }

    public void Dispose() => client.Dispose();

    private DateTimeOffset RetryAt(HttpResponseMessage response)
    {
        var now = utcNow();
        var header = response.Headers.RetryAfter;
        var delay = header?.Delta ?? TimeSpan.FromMinutes(1);
        return header?.Date ?? (delay < DateTimeOffset.MaxValue - now ? now + delay : DateTimeOffset.MaxValue);
    }
}
