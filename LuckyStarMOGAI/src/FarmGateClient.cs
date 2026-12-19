// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using ECommons.DalamudServices;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LuckyStar;

/// <summary>
/// Manual-only, low-impact gate tracker:
/// Primary: public BearToolkit single-request batch query for the active DC (5-8 worlds) or All-DCs (28 worlds),
///          reusing one anonymous CSRF session.
/// Secondary fallback: public Garland Nest (single ~30KB gzip payload without spawn_scan), only when Bear fails.
/// Zero background polling, strict 5-minute client cooldown, zero traffic to third-party proxy servers.
/// </summary>
public sealed class FarmGateClient : IDisposable
{
    private const string BearHomeUrl = "https://tracker.beartoolkit.com/";
    private const string BearApiUrl = "https://tracker.beartoolkit.com/api/lastDeathTimers";
    private const string NestUrl = "https://nest.garlandtools.cn/api/hunts/timers?tracker=1&all_worlds=1";
    private const int MaxResponseBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions CacheJsonOptions = new() { WriteIndented = false };

    private readonly string cachePath;
    private readonly FarmGatePolicy policy = new();
    private readonly CookieContainer cookies = new();
    private readonly HttpClient http;
    private readonly CancellationTokenSource cts = new();
    private readonly object sync = new();

    private FarmGateCacheData? cache;
    private string? cachedBearCsrf;
    private bool isRefreshing;
    private string statusMessage = "尚未刷新，请点击右上角「刷新」拉取进闸数据（优先熊站单次请求，每 5 分钟最多 1 次）";
    private bool lastError;

    public FarmGateClient(string configDirectory)
    {
        cachePath = Path.Combine(configDirectory, "gate-cache.json");
        var handler = new HttpClientHandler
        {
            CookieContainer = cookies,
            UseCookies = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        var version = typeof(FarmGateClient).Assembly.GetName().Version?.ToString() ?? "0.0.0.19";
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"LuckyStarMOGAI/{version}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        LoadDiskCache();
    }

    public void Dispose()
    {
        try { cts.Cancel(); }
        catch { }
        http.Dispose();
        cts.Dispose();
    }

    public FarmGateCacheData? Snapshot
    {
        get { lock (sync) return cache; }
    }

    public bool IsRefreshing
    {
        get { lock (sync) return isRefreshing; }
    }

    public string StatusMessage
    {
        get { lock (sync) return statusMessage; }
    }

    public bool HasError
    {
        get { lock (sync) return lastError; }
    }

    public long RemainingCooldownSeconds(long nowUnix)
    {
        lock (sync)
        {
            return policy.CanRefresh(nowUnix, out var wait) ? 0 : wait;
        }
    }

    public bool TryRefreshScope(string dcScope, out string feedback)
    {
        var scopeLabel = string.IsNullOrWhiteSpace(dcScope) ? FarmGateSpecs.AllDcScope : dcScope.Trim();
        var worlds = FarmGateSpecs.WorldNamesInScope(scopeLabel);
        return TryRefreshWorlds(scopeLabel, worlds, out feedback);
    }

    public bool TryRefreshWorlds(string scopeLabel, IReadOnlyList<string> targetWorlds, out string feedback)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var worlds = targetWorlds.Where(w => !string.IsNullOrWhiteSpace(w)).Distinct(StringComparer.Ordinal).ToArray();
        lock (sync)
        {
            if (isRefreshing)
            {
                feedback = "正在刷新进闸数据，请稍候";
                return false;
            }
            if (!policy.CanRefresh(now, out var wait))
            {
                feedback = $"防频繁请求冷却中，请 {FarmGateEvaluator.FormatDuration(wait)} 后再刷新";
                return false;
            }
            isRefreshing = true;
            lastError = false;
            statusMessage = worlds.Length > 0
                ? $"正在从熊站公开源单次拉取「{scopeLabel}」（{worlds.Length} 服 · 仅保留 7 只农怪 S 怪）..."
                : "正在从备用雀巢公开源拉取全服农怪 S 怪进闸数据...";
            policy.RecordAttempt(now);
        }

        _ = Task.Run(() => RefreshAsync(scopeLabel, worlds, cts.Token));
        feedback = "已开始刷新";
        return true;
    }

    private async Task RefreshAsync(string scopeLabel, string[] targetWorlds, CancellationToken ct)
    {
        long? retryAfter = null;
        string? bearError = null;
        try
        {
            // 1) Primary: Public BearToolkit single batch POST for the requested DC or All-DCs.
            if (targetWorlds.Length > 0)
            {
                var (bearJson, err, bearRetry) = await FetchBearWorldsAsync(targetWorlds, ct).ConfigureAwait(false);
                if (bearJson != null)
                {
                    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    using var doc = JsonDocument.Parse(bearJson);
                    FarmGateCacheData? existing;
                    lock (sync) existing = cache;
                    var parsed = FarmGateParser.ParseBear(doc.RootElement, targetWorlds, now, existing);
                    var matchedWorlds = targetWorlds.Count(w => parsed.Mobs.Values.Any(byW => byW.ContainsKey(w)));
                    if (matchedWorlds > 0)
                    {
                        CommitSuccess(parsed, now, $"熊站直连已同步「{scopeLabel}」（命中 {matchedWorlds}/{targetWorlds.Length} 服 · 仅保留 7 只农怪 S 怪）");
                        return;
                    }
                    bearError = "熊站响应中未包含目标服务器记录";
                }
                else
                {
                    bearError = err;
                    retryAfter = bearRetry;
                }
            }
            else
            {
                bearError = "未指定服务器范围";
            }

            // 2) Secondary fallback: Public Garland Nest (only if Bear failed and was not rate-limited).
            if (retryAfter == null)
            {
                SetStatus($"熊站暂不可用（{bearError}），自动切换备用雀巢公开源...");
                var (nestJson, nestErr, nestRetry) = await FetchNestAsync(ct).ConfigureAwait(false);
                if (nestJson != null)
                {
                    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    using var doc = JsonDocument.Parse(nestJson);
                    var parsed = FarmGateParser.ParseNest(doc.RootElement, now);
                    if (parsed.Mobs.Count > 0)
                    {
                        CommitSuccess(parsed, now, $"熊站暂不可用，已通过备用雀巢同步全四大区（覆盖 {parsed.Worlds.Count} 服 · 仅保留 7 只农怪 S 怪）");
                        return;
                    }
                    nestErr = "雀巢响应中未包含目标 S 怪记录";
                }
                retryAfter ??= nestRetry;
                CommitFailure($"熊站（{bearError}）与备用雀巢（{nestErr}）均暂不可用，已保留本地缓存；5 分钟后可重试", retryAfter);
                return;
            }

            CommitFailure($"熊站限流或暂不可用（{bearError}），已保留本地缓存；冷却结束后可重试", retryAfter);
        }
        catch (OperationCanceledException)
        {
            lock (sync) isRefreshing = false;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 进闸数据刷新异常");
            CommitFailure($"刷新异常：{ex.Message}，已保留本地缓存", retryAfter);
        }
    }

    private async Task<(string? Body, string? Error, long? RetryAfter)> FetchBearWorldsAsync(string[] worlds, CancellationToken ct)
    {
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (string.IsNullOrEmpty(cachedBearCsrf))
                {
                    var (csrf, err, homeRetry) = await BootstrapBearCsrfAsync(ct).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(csrf))
                        return (null, err, homeRetry);
                    cachedBearCsrf = csrf;
                }

                var payload = JsonSerializer.Serialize(new
                {
                    QueryDeathTimers = worlds,
                    RankType = "sRank"
                });

                using var apiReq = new HttpRequestMessage(HttpMethod.Post, BearApiUrl)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                apiReq.Headers.TryAddWithoutValidation("X-CSRFToken", cachedBearCsrf);
                apiReq.Headers.Referrer = new Uri("https://tracker.beartoolkit.com/srank");

                using var apiResp = await http.SendAsync(apiReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                var apiRetry = ParseRetryAfter(apiResp);
                if (apiResp.StatusCode == HttpStatusCode.Forbidden && attempt == 0)
                {
                    // Cached anonymous CSRF expired; refresh once and retry.
                    cachedBearCsrf = null;
                    continue;
                }
                if (!apiResp.IsSuccessStatusCode)
                    return (null, $"接口 HTTP {(int)apiResp.StatusCode}", apiRetry);

                var body = await ReadBoundedStringAsync(apiResp, ct).ConfigureAwait(false);
                return (body, null, null);
            }
            return (null, "CSRF 会话验证失败", null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, "请求超时", null);
        }
        catch (HttpRequestException ex)
        {
            return (null, ex.Message, null);
        }
    }

    private async Task<(string? Token, string? Error, long? RetryAfter)> BootstrapBearCsrfAsync(CancellationToken ct)
    {
        using var homeReq = new HttpRequestMessage(HttpMethod.Get, BearHomeUrl);
        using var homeResp = await http.SendAsync(homeReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var homeRetry = ParseRetryAfter(homeResp);
        if (!homeResp.IsSuccessStatusCode)
            return (null, $"首页 HTTP {(int)homeResp.StatusCode}", homeRetry);

        var html = await ReadBoundedStringAsync(homeResp, ct).ConfigureAwait(false);
        var csrf = FarmGateParser.ExtractBearCsrfToken(html);
        if (string.IsNullOrEmpty(csrf))
            return (null, "未提取到 CSRF 令牌", null);
        return (csrf, null, null);
    }

    private async Task<(string? Body, string? Error, long? RetryAfter)> FetchNestAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, NestUrl);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var retry = ParseRetryAfter(resp);
            if (!resp.IsSuccessStatusCode)
                return (null, $"HTTP {(int)resp.StatusCode}", retry);
            var body = await ReadBoundedStringAsync(resp, ct).ConfigureAwait(false);
            return (body, null, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, "请求超时", null);
        }
        catch (HttpRequestException ex)
        {
            return (null, ex.Message, null);
        }
    }

    private static async Task<string> ReadBoundedStringAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength is > MaxResponseBytes)
            throw new InvalidOperationException("响应体超过安全大小限制");

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > MaxResponseBytes)
                throw new InvalidOperationException("响应体超过安全大小限制");
            ms.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static long? ParseRetryAfter(HttpResponseMessage resp)
    {
        if ((int)resp.StatusCode is not (429 or 503)) return null;
        var ra = resp.Headers.RetryAfter;
        if (ra?.Delta is { } delta) return Math.Max(1, (long)Math.Ceiling(delta.TotalSeconds));
        if (ra?.Date is { } date) return Math.Max(1, (long)Math.Ceiling((date - DateTimeOffset.UtcNow).TotalSeconds));
        return FarmGatePolicy.MinCooldownSeconds;
    }

    private void SetStatus(string msg)
    {
        lock (sync) statusMessage = msg;
    }

    private void CommitSuccess(FarmGateCacheData parsed, long nowUnix, string msg)
    {
        lock (sync)
        {
            cache = parsed;
            isRefreshing = false;
            lastError = false;
            statusMessage = msg;
            policy.RecordSuccess(nowUnix);
        }
        SaveDiskCache(parsed);
    }

    private void CommitFailure(string msg, long? retryAfter)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (sync)
        {
            isRefreshing = false;
            lastError = true;
            statusMessage = msg;
            policy.RecordFailure(now, retryAfter);
        }
    }

    private void LoadDiskCache()
    {
        try
        {
            if (!File.Exists(cachePath)) return;
            var text = File.ReadAllText(cachePath, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<FarmGateCacheData>(text);
            if (loaded == null || loaded.SchemaVersion != 1 || loaded.Mobs.Count == 0) return;
            lock (sync)
            {
                cache = loaded;
                policy.SeedFromCache(loaded.FetchedAtUnix);
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                statusMessage = $"已载入本地缓存（{loaded.Source} · {FarmGateEvaluator.FormatAge(loaded.FetchedAtUnix, now)}更新，未发起网络请求）";
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 读取进闸本地缓存失败，已忽略");
        }
    }

    private void SaveDiskCache(FarmGateCacheData data)
    {
        try
        {
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = cachePath + ".tmp";
            var json = JsonSerializer.Serialize(data, CacheJsonOptions);
            File.WriteAllText(tmp, json, Encoding.UTF8);
            File.Move(tmp, cachePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "LuckyStarMOGAI 写入进闸本地缓存失败");
        }
    }
}
