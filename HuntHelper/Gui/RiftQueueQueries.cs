using HuntHelper.Managers;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Scope = (uint WorldId, string WorldName, uint Instance);

namespace HuntHelper.Gui;

// World timers are a batch directory. Only explicit selections and persisted stops fetch individual point maps.
internal sealed class RiftQueueQueries(HuntRiftStore store, BearNarrowRiftClient client, Func<DateTimeOffset>? clock = null) : IDisposable
{
    private readonly Func<DateTimeOffset> utcNow = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Dictionary<Scope, HuntRiftStop[]> points = new();
    private readonly Dictionary<Scope, DateTimeOffset> lastAttempt = new();
    private Dictionary<Scope, BearRiftWindow> windows = new();
    private DateTimeOffset nextDirectory, nextFetch, nextRouteCheck, nextDisplayChange;
    private Task<Action>? directory, fetch;
    private Scope? manual;
    private CancellationTokenSource? session;
    internal IReadOnlyList<Scope> OpenScopes { get; private set; } = [];
    internal string DirectoryStatus { get; private set; } = "";
    internal string Status { get; private set; } = "";

    internal void Open()
    {
        Close();
        session = new();
        nextDirectory = nextDisplayChange = DateTimeOffset.MinValue;
        DirectoryStatus = "正在读取熊站触发期…";
        Status = "";
    }

    internal void Close()
    {
        session?.Cancel();
        session?.Dispose();
        session = null;
        directory = fetch = null;
        manual = null;
    }

    internal void RefreshDirectory()
    {
        nextDirectory = DateTimeOffset.MinValue;
        DirectoryStatus = "正在核对熊站触发期…";
    }

    internal void Request(Scope target)
    {
        var now = utcNow();
        if (!OpenNow(target, now)) { Status = "该服线当前没有可核实的触发期。"; return; }
        if (lastAttempt.TryGetValue(target, out var attempt) && now >= attempt && now - attempt < TimeSpan.FromMinutes(2))
        {
            if (points.TryGetValue(target, out var prior))
                Status = $"{Label(target)} · 上次查询得到 {prior.Length} 个候选点。";
            return;
        }
        manual = target;
        Status = $"{Label(target)} 已排队查询。";
    }

    internal void Tick(IReadOnlyList<HuntTrainWorld> worlds)
    {
        if (session == null || worlds.Count == 0) return;
        Complete(ref directory, message => DirectoryStatus = message);
        if (fetch?.IsCompleted == true && directory == null)
            Complete(ref fetch, message => Status = message);

        var now = utcNow();
        if (directory == null && now >= nextDirectory)
        {
            nextDirectory = now.AddMinutes(2);
            directory = LoadDirectory(worlds, session.Token);
        }
        if (now >= nextDisplayChange)
        {
            OpenScopes = windows.Where(row => row.Value.IsFresh(now) && row.Value.IsOpen(now))
                .Select(row => row.Key).OrderBy(row => row.WorldName, StringComparer.Ordinal).ThenBy(row => row.Instance).ToArray();
            // A verified cooldown can enter its window before this cached timer expires.
            nextDisplayChange = windows.Values.Where(w => w.IsFresh(now)).Select(w =>
                w.OpensAt > now && w.OpensAt < w.CheckedAt.AddMinutes(2) ? w.OpensAt : w.CheckedAt.AddMinutes(2))
                .DefaultIfEmpty(DateTimeOffset.MaxValue).Min();
        }
        if (directory != null || fetch != null || now < nextFetch) return;
        var target = manual;
        manual = null;
        if (target == null && now >= nextRouteCheck)
        {
            nextRouteCheck = now.AddSeconds(2);
            target = store.WorldLinesNeedingPoints(TimeSpan.FromMinutes(2)).Where(p => OpenNow(p, now) &&
                (!lastAttempt.TryGetValue(p, out var last) || now - last >= TimeSpan.FromMinutes(2)))
                .OrderBy(p => lastAttempt.GetValueOrDefault(p)).Select(p => (Scope?)p).FirstOrDefault();
        }
        if (target is not {} scope || !OpenNow(scope, now)) return;
        lastAttempt[scope] = now;
        nextFetch = now.AddSeconds(16);
        Status = $"正在核对 {Label(scope)} 的排点…";
        fetch = CheckPoints(scope, session.Token);
    }

    private static void Complete(ref Task<Action>? pending, Action<string> failure)
    {
        if (pending?.IsCompleted != true) return;
        try { pending.GetAwaiter().GetResult()(); }
        catch (Exception ex) { failure($"校验失败：{ex.Message}"); }
        pending = null;
    }

    private async Task<Action> LoadDirectory(IReadOnlyList<HuntTrainWorld> worlds, CancellationToken token)
    {
        try
        {
            // The CN catalog currently fits a single Bear batch (29 worlds, API cap 64).
            var result = await client.CheckWorldsAsync(worlds.Select(w => w.WorldName).Distinct().ToArray(), token,
                renewBeforeExpiry: true).ConfigureAwait(false);
            var byName = worlds.ToDictionary(w => w.WorldName, StringComparer.Ordinal);
            var next = new Dictionary<Scope, BearRiftWindow>();
            foreach (var timer in result.Values)
                if (timer.Instance <= 9 && byName.TryGetValue(timer.WorldName, out var world))
                    next[(world.WorldID, world.WorldName, timer.Instance)] = timer;
            return () =>
            {
                var now = utcNow();
                foreach (var scope in windows.Keys)
                    if (!next.ContainsKey(scope))
                        InvalidatePoints(scope);
                foreach (var (scope, timer) in next)
                {
                    if (!timer.IsFresh(now) || !timer.IsOpen(now) || windows.TryGetValue(scope, out var old) &&
                        (old.CycleId != timer.CycleId || old.Maintenance != timer.Maintenance))
                        points.Remove(scope);
                    store.RefreshVerifiedTimer(scope.WorldId, scope.WorldName, scope.Instance, timer);
                }
                windows = next;
                nextDisplayChange = DateTimeOffset.MinValue;
                var fresh = next.Values.Where(w => w.IsFresh(now)).ToArray();
                var known = fresh.Select(w => w.WorldName).Distinct().Count();
                var active = fresh.Count(w => w.IsOpen(now));
                DirectoryStatus = active == 0 ? "当前没有已核实的开放服线。" : $"触发期内 {active} 个服线。";
                if (known < worlds.Count) DirectoryStatus += $" {worlds.Count - known} 个服务器缺少有效计时。";
                // Allow an in-flight refresh to finish while its old server timers are still verifiable.
                if (fresh.Length != 0)
                    nextDirectory = fresh.Min(w => w.CheckedAt) + BearNarrowRiftClient.DirectoryRefreshInterval;
            };
        }
        catch (Exception ex)
        {
            return () =>
            {
                foreach (var scope in windows.Keys) InvalidatePoints(scope);
                windows.Clear();
                nextDisplayChange = DateTimeOffset.MinValue;
                nextDirectory = utcNow().AddMinutes(1);
                DirectoryStatus = $"无法核实触发期：{ex.Message}";
            };
        }
    }

    private async Task<Action> CheckPoints(Scope scope, CancellationToken token)
    {
        try
        {
            var data = await client.FetchAsync(scope.WorldName, scope.Instance, token).ConfigureAwait(false);
            return () =>
            {
                var timer = data.Window;
                var now = utcNow();
                if (!OpenNow(scope, now) || !timer.IsFresh(now) || !timer.IsOpen(now) ||
                    timer.CycleId != windows[scope].CycleId || timer.Maintenance != windows[scope].Maintenance)
                { InvalidatePoints(scope); Status = $"{Label(scope)} 计时已变化，请重新核对。"; return; }
                var available = data.Points.Select(p => new HuntRiftStop(scope.WorldId, scope.WorldName, scope.Instance,
                    p.X, p.Y, now, timer.CycleId, timer.Maintenance)).ToArray();
                // A directory reload can verify a newer timer while this unchanged-cycle map is in flight.
                store.ApplyVerification(scope.WorldId, scope.WorldName, scope.Instance, windows[scope], available);
                points[scope] = available;
                Status = $"{Label(scope)} · {available.Length} 个熊站候选点。";
            };
        }
        catch (Exception ex) { return () => { InvalidatePoints(scope); Status = $"{Label(scope)} 排点未核实：{ex.Message}"; }; }
    }

    private void InvalidatePoints(Scope scope)
    {
        points.Remove(scope);
        store.Invalidate(scope.WorldId, scope.WorldName, scope.Instance);
    }

    private bool OpenNow(Scope scope, DateTimeOffset now) =>
        windows.TryGetValue(scope, out var window) && window.IsFresh(now) && window.IsOpen(now);

    internal string Summary(Scope scope, DateTimeOffset now) => !OpenNow(scope, now) ? "等待核实触发期"
        : now >= windows[scope].ForcedAt ? "强制期 · 待踩候选" : "触发期 · 待踩候选";

    internal HuntRiftStop[] Candidates(Scope scope) => OpenNow(scope, utcNow()) &&
        points.TryGetValue(scope, out var rows) && rows.Length > 0 && store.IsEligible(rows[0]) ? rows : [];

    private static string Label(Scope scope) => scope.WorldName + (scope.Instance == 0 ? " · 无分线" : $" · {scope.Instance} 线");
    public void Dispose() { Close(); client.Dispose(); }
}
