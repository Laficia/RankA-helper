using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HuntHelper.Managers;

public readonly record struct BearHuntMapFetchResult(
    JsonDocument? Doc,
    bool FromCache,
    bool RateLimited);

/// <summary>
/// Shared in-memory HTTP JSON cache used by Narrow-rift, AFK S-rank and Kirlirger tabs.
/// Enforces polite low-load access to both Bear Tracker (2 concurrent max, dynamic
/// RateLimit-Remaining reserve &gt;= 6, 429/503 circuit-breaker, 5-minute TTL) and Nest
/// (4 concurrent max, 5-minute dynamic TTL, 6-hour static zone TTL, 15s manual-refresh cooldown).
/// </summary>
public sealed class BucketFeedCache : IDisposable
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ManualRefreshMinInterval = TimeSpan.FromSeconds(15);
    private const int MaxConcurrentNestRequests = 4;
    private const int MaxConcurrentBearRequests = 2;
    private const int BearPoliteReserveRemaining = 6; // Keep >=30% of Bear's 20/min budget untouched

    private static readonly JsonSerializerOptions BearJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private sealed record Entry(byte[] Bytes, DateTimeOffset FetchedAt);
    private sealed record BearFetchOutcome(byte[]? Bytes, bool RateLimited);

    private readonly HttpClient _http;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly TimeSpan _ttl;
    private readonly TimeSpan _minManualInterval;
    private readonly SemaphoreSlim _nestGate = new(MaxConcurrentNestRequests, MaxConcurrentNestRequests);
    private readonly SemaphoreSlim _bearGate = new(MaxConcurrentBearRequests, MaxConcurrentBearRequests);
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<byte[]?>> _inflightGet = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<BearFetchOutcome>> _inflightBear = new(StringComparer.Ordinal);
    private readonly object _bearRateLock = new();
    private DateTimeOffset _bearPausedUntil = DateTimeOffset.MinValue;
    private bool _disposed;

    public BucketFeedCache(
        HttpMessageHandler? handler = null,
        Func<DateTimeOffset>? utcNow = null,
        TimeSpan? ttl = null,
        TimeSpan? minManualInterval = null)
    {
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _ttl = ttl ?? DefaultTtl;
        _minManualInterval = minManualInterval ?? ManualRefreshMinInterval;
        _http = new HttpClient(handler ?? new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = 8 * 1024 * 1024,
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("RankA-helper/1.0");
    }

    public bool IsBearPaused
    {
        get
        {
            lock (_bearRateLock)
                return _utcNow() < _bearPausedUntil;
        }
    }

    /// <summary>Returns remaining seconds before a manual force-refresh is allowed for this cache key (0 if ready).</summary>
    public int GetManualRefreshCooldownSeconds(string key)
    {
        if (!_entries.TryGetValue(key, out var cached)) return 0;
        var age = _utcNow() - cached.FetchedAt;
        if (age < TimeSpan.Zero || age >= _minManualInterval) return 0;
        return Math.Max(1, (int)Math.Ceiling((_minManualInterval - age).TotalSeconds));
    }

    public bool TryGetCachedJson(string key, bool forceRefresh, out JsonDocument? doc, TimeSpan? ttlOverride = null)
    {
        doc = null;
        if (!_entries.TryGetValue(key, out var cached)) return false;
        var age = _utcNow() - cached.FetchedAt;
        var effectiveTtl = ttlOverride ?? _ttl;
        if (age >= TimeSpan.Zero && (age < effectiveTtl && !forceRefresh || forceRefresh && age < _minManualInterval))
        {
            doc = TryParse(cached.Bytes);
            return doc != null;
        }
        return false;
    }

    public async Task<(JsonDocument? Doc, bool FromCache)> GetJsonOptionalAsync(
        string url, bool forceRefresh, CancellationToken token, TimeSpan? ttlOverride = null)
    {
        if (TryGetCachedJson(url, forceRefresh, out var hit, ttlOverride))
            return (hit, true);

        var task = _inflightGet.GetOrAdd(url, u => FetchBytesCoreAsync(u));
        byte[]? bytes;
        try
        {
            bytes = await task.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            bytes = null;
        }

        if (bytes != null)
            return (TryParse(bytes), false);

        // Graceful degradation: reuse stale cache on transient network error rather than blanking the UI.
        if (_entries.TryGetValue(url, out var stale))
            return (TryParse(stale.Bytes), true);

        return (null, false);
    }

    public async Task<(JsonDocument Doc, bool FromCache)> GetJsonRequiredAsync(
        string url, bool forceRefresh, CancellationToken token, TimeSpan? ttlOverride = null)
    {
        var (doc, fromCache) = await GetJsonOptionalAsync(url, forceRefresh, token, ttlOverride).ConfigureAwait(false);
        if (doc == null)
            throw new InvalidOperationException("无法连接到上游点位接口，请稍后重试");
        return (doc, fromCache);
    }

    /// <summary>
    /// Polite read-only POST to Bear Tracker /public/huntmap. Honors RateLimit-Remaining reserve,
    /// pauses immediately on 429/503 or low remaining budget, coalesces concurrent callers, and caches for 5 minutes.
    /// </summary>
    public async Task<BearHuntMapFetchResult> PostBearHuntMapAsync(
        string endpointUrl, string huntName, string worldName, bool forceRefresh, CancellationToken token)
    {
        var cacheKey = BuildBearCacheKey(endpointUrl, huntName, worldName);
        if (TryGetCachedJson(cacheKey, forceRefresh, out var hit))
            return new(hit, FromCache: true, RateLimited: false);

        if (IsBearPaused)
        {
            if (_entries.TryGetValue(cacheKey, out var stalePaused))
                return new(TryParse(stalePaused.Bytes), FromCache: true, RateLimited: true);
            return new(null, FromCache: false, RateLimited: true);
        }

        var task = _inflightBear.GetOrAdd(cacheKey, _ => FetchBearCoreAsync(endpointUrl, cacheKey, huntName, worldName));
        BearFetchOutcome outcome;
        try
        {
            outcome = await task.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            outcome = new(null, false);
        }

        if (outcome.Bytes != null)
            return new(TryParse(outcome.Bytes), FromCache: false, RateLimited: outcome.RateLimited);

        if (_entries.TryGetValue(cacheKey, out var stale))
            return new(TryParse(stale.Bytes), FromCache: true, RateLimited: outcome.RateLimited);

        return new(null, FromCache: false, RateLimited: outcome.RateLimited);
    }

    public bool HasFreshBearCache(string endpointUrl, string huntName, string worldName, bool forceRefresh)
    {
        var cacheKey = BuildBearCacheKey(endpointUrl, huntName, worldName);
        if (!_entries.TryGetValue(cacheKey, out var cached)) return false;
        var age = _utcNow() - cached.FetchedAt;
        return age >= TimeSpan.Zero && (age < _ttl && !forceRefresh || forceRefresh && age < _minManualInterval);
    }

    public static string BuildBearCacheKey(string endpointUrl, string huntName, string worldName) =>
        $"bear|{endpointUrl}|{huntName}|{worldName}";

    private async Task<byte[]?> FetchBytesCoreAsync(string url)
    {
        var acquired = false;
        try
        {
            await _nestGate.WaitAsync().ConfigureAwait(false);
            acquired = true;
            using var resp = await _http.GetAsync(url).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (bytes.Length == 0) return null;
            using (JsonDocument.Parse(bytes)) { }
            _entries[url] = new Entry(bytes, _utcNow());
            return bytes;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (acquired)
            {
                try { _nestGate.Release(); } catch (ObjectDisposedException) { }
            }
            _inflightGet.TryRemove(url, out _);
        }
    }

    private async Task<BearFetchOutcome> FetchBearCoreAsync(string endpointUrl, string cacheKey, string huntName, string worldName)
    {
        var acquired = false;
        try
        {
            await _bearGate.WaitAsync().ConfigureAwait(false);
            acquired = true;

            if (IsBearPaused)
                return new(null, RateLimited: true);

            using var content = new StringContent(
                JsonSerializer.Serialize(new { HuntName = huntName, WorldName = worldName }, BearJsonOptions),
                Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(endpointUrl, content).ConfigureAwait(false);

            UpdateBearRateLimitBudget(resp);

            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                PauseBearFor(ReadRetrySeconds(resp, fallbackSeconds: 60));
                return new(null, RateLimited: true);
            }

            if ((int)resp.StatusCode >= 500)
            {
                PauseBearFor(ReadRetrySeconds(resp, fallbackSeconds: 30));
                return new(null, RateLimited: true);
            }

            if (!resp.IsSuccessStatusCode)
                return new(null, RateLimited: false);

            var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (bytes.Length == 0)
                return new(null, RateLimited: false);

            using (JsonDocument.Parse(bytes)) { }
            _entries[cacheKey] = new Entry(bytes, _utcNow());
            return new(bytes, RateLimited: false);
        }
        catch
        {
            return new(null, RateLimited: false);
        }
        finally
        {
            if (acquired)
            {
                try { _bearGate.Release(); } catch (ObjectDisposedException) { }
            }
            _inflightBear.TryRemove(cacheKey, out _);
        }
    }

    private void UpdateBearRateLimitBudget(HttpResponseMessage resp)
    {
        var rem = TryReadIntHeader(resp, "RateLimit-Remaining") ?? TryReadIntHeader(resp, "X-RateLimit-Remaining");
        if (rem is { } remaining && remaining <= BearPoliteReserveRemaining)
        {
            var resetSec = ReadRetrySeconds(resp, fallbackSeconds: 45);
            PauseBearFor(resetSec);
        }
    }

    private void PauseBearFor(int seconds)
    {
        var clamped = Math.Clamp(seconds, 5, 180);
        var until = _utcNow().AddSeconds(clamped);
        lock (_bearRateLock)
        {
            if (until > _bearPausedUntil)
                _bearPausedUntil = until;
        }
    }

    private int ReadRetrySeconds(HttpResponseMessage resp, int fallbackSeconds)
    {
        var reset = TryReadIntHeader(resp, "RateLimit-Reset") ?? TryReadIntHeader(resp, "X-RateLimit-Reset");
        if (reset is > 0 and <= 300) return reset.Value + 1;
        if (resp.Headers.RetryAfter?.Delta is { } delta)
            return Math.Max(5, (int)Math.Ceiling(delta.TotalSeconds));
        if (resp.Headers.RetryAfter?.Date is { } date)
            return Math.Max(5, (int)Math.Ceiling((date - _utcNow()).TotalSeconds));
        return fallbackSeconds;
    }

    private static int? TryReadIntHeader(HttpResponseMessage resp, string name)
    {
        if (!resp.Headers.TryGetValues(name, out var values)) return null;
        var first = values.FirstOrDefault();
        return int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private static JsonDocument? TryParse(byte[] bytes)
    {
        try { return JsonDocument.Parse(bytes); }
        catch { return null; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _http.Dispose();
        _nestGate.Dispose();
        _bearGate.Dispose();
    }
}
