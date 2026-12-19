using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HuntHelper.Managers;

internal sealed record BearRiftWindow(string WorldName, uint Instance, long CycleId, bool Maintenance, DateTimeOffset CheckedAt)
{
    private DateTimeOffset Baseline => DateTimeOffset.FromUnixTimeMilliseconds(CycleId);
    internal DateTimeOffset OpensAt => Baseline.AddHours(Maintenance ? 50.4 : 84);
    internal DateTimeOffset ForcedAt => Baseline.AddHours(Maintenance ? 79.2 : 132);
    internal bool IsFresh(DateTimeOffset now) => now >= CheckedAt && now - CheckedAt < TimeSpan.FromMinutes(2);
    internal bool IsOpen(DateTimeOffset now) => now >= OpensAt;
    internal bool IsForced(DateTimeOffset now) => now >= ForcedAt;

    internal int ProgressPercent(DateTimeOffset now)
    {
        if (now >= ForcedAt) return 100;
        if (now < OpensAt) return 0;
        var span = (ForcedAt - OpensAt).TotalSeconds;
        if (span <= 0) return 100;
        var pct = (int)Math.Round((now - OpensAt).TotalSeconds / span * 100.0);
        return Math.Clamp(pct, 1, 99);
    }

    internal double ProgressScore(DateTimeOffset now)
    {
        if (now >= ForcedAt) return 1000.0 + (now - ForcedAt).TotalSeconds / 3600.0;
        if (now < OpensAt) return -1.0;
        var span = Math.Max(1.0, (ForcedAt - OpensAt).TotalSeconds);
        return (now - OpensAt).TotalSeconds / span * 100.0;
    }

    internal string ProgressBadge(DateTimeOffset now) =>
        now >= ForcedAt ? "强制 100%" : now >= OpensAt ? $"进闸 {ProgressPercent(now)}%" : "冷却中";

    internal string ProgressDetail(DateTimeOffset now)
    {
        var maint = Maintenance ? " · 维护周期" : "";
        if (now >= ForcedAt) return $"已超强制 {FormatDuration(now - ForcedAt)}{maint}";
        if (now >= OpensAt) return $"距强制 {FormatDuration(ForcedAt - now)}{maint}";
        return $"距开闸 {FormatDuration(OpensAt - now)}{maint}";
    }

    internal static string FormatDuration(TimeSpan duration)
    {
        var totalSeconds = Math.Max(0, (long)duration.TotalSeconds);
        if (totalSeconds < 60) return "不足1m";
        var totalMinutes = totalSeconds / 60;
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours >= 24) return $"{hours}h";
        if (hours > 0) return minutes > 0 ? $"{hours}h{minutes:D2}m" : $"{hours}h";
        return $"{minutes}m";
    }
}

internal sealed record BearRiftSnapshot(BearRiftWindow Window, IReadOnlyList<BearRiftPoint> Points);

internal sealed partial class BearNarrowRiftClient
{
    internal static readonly TimeSpan DirectoryRefreshInterval = TimeSpan.FromSeconds(110);
    private static readonly Uri Tracker = new("https://tracker.beartoolkit.com/");
    private readonly SemaphoreSlim timerGate = new(1);
    private sealed record WorldTimers(DateTimeOffset CheckedAt, IReadOnlyList<BearRiftWindow> Windows);
    private readonly Dictionary<string, WorldTimers> timerCache = new(StringComparer.Ordinal);
    private DateTimeOffset nextTimerRequest;
    private string? sessionToken;

    internal async Task<BearRiftWindow> CheckWindowAsync(string worldName, uint instance, CancellationToken token)
    {
        var rows = await CheckWorldsAsync(new[] { worldName }, token).ConfigureAwait(false);
        if (rows.TryGetValue((worldName, instance), out var row)) return row;
        throw new InvalidOperationException("熊站暂无可核实的该服线狭缝触发计时。");
    }

    internal async Task<IReadOnlyDictionary<(string World, uint Instance), BearRiftWindow>> CheckWorldsAsync(
        IReadOnlyCollection<string> worlds, CancellationToken token, bool renewBeforeExpiry = false)
    {
        var wanted = worlds.ToHashSet(StringComparer.Ordinal);
        if (wanted.Count > 64 || wanted.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("请先选择有效的服务器。");
        await timerGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var now = utcNow();
            var refreshAfter = renewBeforeExpiry ? DirectoryRefreshInterval : TimeSpan.FromMinutes(2);
            var expired = wanted.Where(w => !timerCache.TryGetValue(w, out var prior) ||
                now < prior.CheckedAt || now - prior.CheckedAt >= refreshAfter).ToHashSet(StringComparer.Ordinal);
            if (expired.Count != 0)
            {
                if (now < nextTimerRequest) throw new InvalidOperationException($"请在 {Math.Ceiling((nextTimerRequest - now).TotalSeconds)} 秒后再核验熊站计时。");
                nextTimerRequest = now.AddSeconds(15);
                await EnsureSessionAsync(token).ConfigureAwait(false);
                using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Tracker, "api/lastDeathTimers"));
                request.Headers.Referrer = new Uri(Tracker, "srank");
                request.Headers.Add("X-CSRFToken", sessionToken);
                request.Content = new StringContent(JsonSerializer.Serialize(new { QueryDeathTimers = expired, RankType = "sRank" }), Encoding.UTF8, "application/json");
                using var response = await client.SendAsync(request, token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.Forbidden) sessionToken = null;
                CheckTimerResponse(response);
                var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                var checkedAt = utcNow();
                using var document = JsonDocument.Parse(bytes);
                var result = ParseTimers(document.RootElement, expired, checkedAt);
                token.ThrowIfCancellationRequested();
                foreach (string world in expired)
                    timerCache[world] = new(checkedAt, result.Where(r => r.WorldName == world).ToArray());
            }
            return wanted.SelectMany(w => timerCache[w].Windows).ToDictionary(w => (w.WorldName, w.Instance));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("查询熊站触发计时超时。");
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("无法连接熊站核验触发期。", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("熊站触发计时格式无效。", ex);
        }
        finally { timerGate.Release(); }
    }

    // Bear's public timer page starts an anonymous CSRF session even for read-only queries.
    [GeneratedRegex("""<input\b(?=[^>]*\bname\s*=\s*["']csrfmiddlewaretoken["'])(?=[^>]*\bvalue\s*=\s*["']([^"']+)["'])[^>]*>""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SessionField();

    private async Task EnsureSessionAsync(CancellationToken token)
    {
        if (sessionToken != null) return;
        using var page = await client.GetAsync(Tracker, token).ConfigureAwait(false);
        CheckTimerResponse(page);
        var field = SessionField().Match(await page.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        if (!field.Success) throw new InvalidOperationException("熊站暂未提供公开计时查询。");
        sessionToken = WebUtility.HtmlDecode(field.Groups[1].Value);
    }

    private void CheckTimerResponse(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
        {
            var until = RetryAt(response);
            if (nextTimerRequest < until) nextTimerRequest = until;
            throw new InvalidOperationException("熊站计时查询限流，请稍后重试。");
        }
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"熊站计时查询失败（HTTP {(int)response.StatusCode}）。");
    }

    internal static List<BearRiftWindow> ParseTimers(JsonElement root, IReadOnlySet<string> worlds, DateTimeOffset now)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("timers", out var timers) || timers.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("熊站未返回计时列表。");
        var byKey = new Dictionary<(string, uint), BearRiftWindow>();
        var invalid = new HashSet<(string, uint)>();
        foreach (var timer in timers.EnumerateArray())
        {
            if (timer.ValueKind != JsonValueKind.Object || !ReadString(timer, "worldName", out var world) ||
                !worlds.Contains(world) || !ReadString(timer, "huntName", out var hunt)) continue;
            if (!TryInstance(hunt, out var instance)) continue;
            // A base name paired with an instance-qualified key belongs only to that
            // instance. Conflicting qualified names cannot verify either scope.
            if (!ReadString(timer, "huntKey", out var huntKey) || !TryInstance(huntKey, out var keyInstance)) continue;
            if (instance != 0 && keyInstance != 0 && instance != keyInstance)
            {
                invalid.Add((world, instance));
                invalid.Add((world, keyInstance));
                continue;
            }
            instance = Math.Max(instance, keyInstance);
            var key = (world, instance);
            if (!timer.TryGetProperty("lastDeathTime", out var death) || death.ValueKind != JsonValueKind.Number ||
                !death.TryGetDecimal(out var seconds) || seconds <= 0 || seconds > now.ToUnixTimeMilliseconds() / 1000m ||
                !timer.TryGetProperty("isMaint", out var maint) || maint.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                !timer.TryGetProperty("missingCounter", out var missing) ||
                missing.ValueKind != JsonValueKind.Number || !missing.TryGetDecimal(out var count) || count != 0)
            {
                invalid.Add(key);
                continue;
            }
            var window = new BearRiftWindow(world, instance, (long)decimal.Ceiling(seconds * 1000), maint.GetBoolean(), now);
            if (byKey.TryGetValue(key, out var previous) && previous != window) invalid.Add(key);
            else byKey[key] = window;
        }
        return byKey.Where(pair => !invalid.Contains(pair.Key)).Select(pair => pair.Value).ToList();
    }

    private static bool ReadString(JsonElement row, string name, out string text)
    {
        text = "";
        if (!row.TryGetProperty(name, out var field) || field.ValueKind != JsonValueKind.String) return false;
        text = field.GetString()!;
        return true;
    }

    private static bool TryInstance(string name, out uint instance)
    {
        instance = 0;
        if (name == "Narrow-rift") return true;
        if (name.Length != 13 || !name.StartsWith("Narrow-rift ", StringComparison.Ordinal) ||
            name[^1] is < '1' or > '9') return false;
        instance = (uint)(name[^1] - '0');
        return true;
    }
}
