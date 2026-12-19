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

// World timers share a directory. Individual point maps share one paced queue.
internal sealed class RiftQueueQueries(HuntRiftStore store, BearNarrowRiftClient client, Func<DateTimeOffset>? clock = null) : IDisposable
{
    private readonly Func<DateTimeOffset> utcNow = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Dictionary<Scope, HuntRiftStop[]> points = new();
    private readonly Dictionary<Scope, DateTimeOffset> lastAttempt = new();
    private Dictionary<Scope, BearRiftWindow> windows = new();
    private DateTimeOffset nextDirectory, nextFetch, nextRouteCheck, nextDisplayChange;
    private Task<Action>? directory, fetch;
    private Scope? manual, fetching;
    private sealed class Batch(IReadOnlyList<HuntTrainWorld> worlds)
    {
        internal readonly HashSet<(uint, string)> Worlds = worlds.Select(w => (w.WorldID, w.WorldName)).ToHashSet();
        internal readonly List<Scope> Remaining = [];
        internal readonly HashSet<Scope> Retried = [];
        internal int Cooling, MissingTimer, Failed, SaveFailed;
        internal bool Initialized;

        // A world is finished only after all of its open instances have been processed.
        internal string Progress(string state)
        {
            int pendingWorlds = Remaining.Select(s => (s.WorldId, s.WorldName)).Distinct().Count();
            return $"{state} · {Worlds.Count - pendingWorlds}/{Worlds.Count} 服"
                + (Cooling > 0 ? $" · 冷却跳过 {Cooling} 服" : "")
                + (MissingTimer > 0 ? $" · 缺计时 {MissingTimer} 服" : "")
                + (Failed > 0 ? $" · {Failed} 个服线未核实" : "")
                + (SaveFailed > 0 ? $" · {SaveFailed} 个服线保存失败，可重新获取" : "");
        }
    }
    private Batch? batch;
    private bool directoryReady, preferRoute;
    internal bool BatchRunning => batch != null;
    internal string BatchProgress { get; private set; } = "";
    private CancellationTokenSource? session;
    internal IReadOnlyList<Scope> OpenScopes { get; private set; } = [];
    internal string DirectoryStatus { get; private set; } = "";
    internal string Status { get; private set; } = "";

    internal void Open()
    {
        Close();
        session = new();
        directoryReady = false;
        BatchProgress = "";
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
        manual = fetching = null;
        batch = null;
    }

    internal void RefreshDirectory()
    {
        nextDirectory = DateTimeOffset.MinValue;
        DirectoryStatus = "正在核对熊站触发期…";
    }

    internal void RequestBatch(IReadOnlyList<HuntTrainWorld> targetWorlds)
    {
        if (session == null || targetWorlds.Count == 0) return;
        batch = new(targetWorlds);
        preferRoute = false;
        BatchProgress = $"正在核对触发期 · 0/{batch.Worlds.Count} 服";
        if (!directoryReady && directory == null) RefreshDirectory();
    }

    internal void CancelBatch()
    {
        if (batch == null) return;
        BatchProgress = batch.Initialized ? batch.Progress("已停止") : $"已停止 · 0/{batch.Worlds.Count} 服";
        batch = null;
    }

    private void UpdateBatchProgress(Batch active)
    {
        bool finished = active.Remaining.Count == 0;
        BatchProgress = active.Progress(finished ? "获取完成" : "正在获取");
        if (finished) batch = null;
    }

    private void PrepareBatch(DateTimeOffset now)
    {
        if (batch is not {} active || !directoryReady) return;
        bool changed = !active.Initialized;
        if (!active.Initialized)
        {
            active.Remaining.AddRange(OpenScopes.Where(s => active.Worlds.Contains((s.WorldId, s.WorldName))));
            var known = windows.Where(row => row.Value.IsFresh(now)).Select(row => (row.Key.WorldId, row.Key.WorldName))
                .Where(active.Worlds.Contains).ToHashSet();
            int openWorlds = active.Remaining.Select(s => (s.WorldId, s.WorldName)).Distinct().Count();
            active.Cooling = known.Count - openWorlds;
            active.MissingTimer = active.Worlds.Count - known.Count;
            active.Initialized = true;
        }
        // Count a fresh, verified empty map too. A changed cycle removes its cached map in LoadDirectory.
        for (int i = 0; i < active.Remaining.Count;)
        {
            var scope = active.Remaining[i];
            if (!OpenNow(scope, now)) active.Failed++;
            else if (fetch != null && fetching == scope) { i++; continue; }
            else if (points.TryGetValue(scope, out var cached) && RecentAttempt(scope, now))
            {
                try
                {
                    if (!store.AddCachedToRoute(scope, cached)) { i++; continue; }
                }
                catch (Exception ex)
                {
                    Status = $"{Label(scope)} 车序保存失败：{ex.Message}";
                    active.SaveFailed++;
                }
            }
            else { i++; continue; }
            active.Remaining.RemoveAt(i);
            changed = true;
        }
        if (changed) UpdateBatchProgress(active);
    }

    private bool RecentAttempt(Scope scope, DateTimeOffset now) => lastAttempt.TryGetValue(scope, out var last)
        && now >= last && now - last < TimeSpan.FromMinutes(2);

    private void FinishBatchScope(Scope scope, bool success, bool throttled = false, bool saveFailed = false)
    {
        if (batch is not {} active || !active.Remaining.Contains(scope)) return;
        if (throttled && active.Retried.Add(scope))
        {
            BatchProgress = active.Progress("熊站限流，稍后继续");
            return;
        }
        active.Remaining.Remove(scope);
        if (saveFailed) active.SaveFailed++;
        else if (!success) active.Failed++;
        UpdateBatchProgress(active);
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
        Complete(ref directory, FailDirectory);
        if (fetch?.IsCompleted == true && directory == null)
        {
            Complete(ref fetch, message =>
            {
                Status = message;
                if (fetching is {} scope) FinishBatchScope(scope, false);
            });
            fetching = null;
        }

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
        if (directory != null) return;
        // Count skips immediately, even if a previous point request is still in flight.
        if (batch is { Initialized: false }) PrepareBatch(now);
        if (fetch != null) return;
        if (now < nextFetch || now < client.NextMapRequest) return;
        var target = manual;
        manual = null;
        Scope? batchTarget = null, routeTarget = null;
        if (target == null && now >= nextRouteCheck)
        {
            nextRouteCheck = now.AddSeconds(2);
            PrepareBatch(now);
            batchTarget = batch?.Remaining.Where(s => !RecentAttempt(s, now)).Select(s => (Scope?)s).FirstOrDefault();
            routeTarget = store.WorldLinesNeedingPoints(TimeSpan.FromMinutes(2)).Where(p => OpenNow(p, now) && !RecentAttempt(p, now))
                .OrderBy(p => lastAttempt.GetValueOrDefault(p)).Select(p => (Scope?)p).FirstOrDefault();
            // Give saved routes time to renew even during a long batch.
            target = preferRoute ? routeTarget ?? batchTarget : batchTarget ?? routeTarget;
            if (target != null) preferRoute = target == batchTarget;
        }
        if (target is not {} scope || !OpenNow(scope, now)) return;
        lastAttempt[scope] = now;
        fetching = scope;
        nextFetch = now.AddSeconds(16);
        Status = $"正在核对 {Label(scope)} 的排点…";
        fetch = CheckPoints(scope, batch, session.Token);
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
            // All public CN worlds fit a single Bear timer query (API cap 64).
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
                directoryReady = true;
                nextDisplayChange = DateTimeOffset.MinValue;
                var fresh = next.Values.Where(w => w.IsFresh(now)).ToArray();
                var known = fresh.Select(w => w.WorldName).Distinct().Count();
                var active = fresh.Count(w => w.IsOpen(now));
                DirectoryStatus = $"全区 {worlds.Count} 个服务器，{known} 个有有效计时，{active} 个服线已开放。";
                if (known < worlds.Count) DirectoryStatus += $" {worlds.Count - known} 个服暂无计时。";
                // Allow an in-flight refresh to finish while its old server timers are still verifiable.
                if (fresh.Length != 0)
                    nextDirectory = fresh.Min(w => w.CheckedAt) + BearNarrowRiftClient.DirectoryRefreshInterval;
            };
        }
        catch (Exception ex)
        {
            return () => FailDirectory(ex.Message);
        }
    }

    private void FailDirectory(string message)
    {
        foreach (var scope in windows.Keys) InvalidatePoints(scope);
        windows.Clear();
        directoryReady = false;
        nextDisplayChange = DateTimeOffset.MinValue;
        nextDirectory = utcNow().AddMinutes(1);
        DirectoryStatus = $"无法核实触发期：{message}";
        if (batch == null) return;
        BatchProgress = DirectoryStatus;
        batch = null;
    }

    private async Task<Action> CheckPoints(Scope scope, Batch? requestedBy, CancellationToken token)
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
                { InvalidatePoints(scope); Status = $"{Label(scope)} 计时已变化，请重新核对。"; FinishBatchScope(scope, false); return; }
                var available = data.Points.Select(p => new HuntRiftStop(scope.WorldId, scope.WorldName, scope.Instance,
                    p.X, p.Y, now, timer.CycleId, timer.Maintenance)).ToArray();
                points[scope] = available;
                lastAttempt[scope] = now;
                // Only the explicit, still-active batch may append. Periodic route checks reconcile existing stops.
                bool addToRoute = requestedBy != null && requestedBy == batch && requestedBy.Remaining.Contains(scope);
                try
                {
                    store.ApplyVerification(scope.WorldId, scope.WorldName, scope.Instance, windows[scope], available, addToRoute);
                }
                catch (Exception ex)
                {
                    if (addToRoute) FinishBatchScope(scope, false, saveFailed: true);
                    Status = $"{Label(scope)} 车序保存失败：{ex.Message}";
                    return;
                }
                if (addToRoute) FinishBatchScope(scope, true);
                Status = $"{Label(scope)} · {available.Length} 个熊站候选点。";
            };
        }
        catch (Exception ex)
        {
            return () =>
            {
                InvalidatePoints(scope);
                FinishBatchScope(scope, false, ex is BearMapThrottledException);
                Status = $"{Label(scope)} 排点未核实：{ex.Message}";
            };
        }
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

    internal bool TryGetWindow(Scope scope, DateTimeOffset now, out BearRiftWindow window)
    {
        if (windows.TryGetValue(scope, out var found) && found.IsFresh(now))
        {
            window = found;
            return true;
        }
        window = null!;
        return false;
    }

    internal IReadOnlyList<(Scope Scope, BearRiftWindow Window)> GetCoolingWindows(DateTimeOffset now) =>
        windows
            .Where(row => row.Value.IsFresh(now) && !row.Value.IsOpen(now))
            .OrderBy(row => row.Value.OpensAt)
            .ThenBy(row => row.Key.WorldName, StringComparer.Ordinal)
            .ThenBy(row => row.Key.Instance)
            .Select(row => (row.Key, row.Value))
            .ToArray();

    internal bool TryGetBatchCounts(out int processedWorlds, out int totalWorlds)
    {
        if (batch is { Initialized: true } active)
        {
            int pending = active.Remaining.Select(s => (s.WorldId, s.WorldName)).Distinct().Count();
            totalWorlds = active.Worlds.Count;
            processedWorlds = Math.Clamp(totalWorlds - pending, 0, totalWorlds);
            return totalWorlds > 0;
        }
        processedWorlds = totalWorlds = 0;
        return false;
    }

    internal HuntRiftStop[] Candidates(Scope scope) => OpenNow(scope, utcNow()) &&
        points.TryGetValue(scope, out var rows) && rows.Length > 0 && store.IsEligible(rows[0]) ? rows : [];

    private static string Label(Scope scope) => scope.Instance == 0 ? scope.WorldName : $"{scope.WorldName} {scope.Instance}";
    public void Dispose() { Close(); client.Dispose(); }
}
