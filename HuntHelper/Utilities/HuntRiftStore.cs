using HuntHelper.Managers;
using HuntHelper.Managers.Hunts.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Utilities;

public sealed record HuntRiftStop(uint WorldId, string WorldName, uint Instance, float X, float Y, DateTimeOffset FetchedAt,
    long Cycle = 0, bool Maintenance = false)
{
    // The outdoor CN map is 960/699. The identically named quest instance uses 1027/751.
    internal const uint TerritoryId = 960, MapId = 699, MobId = 10622;
    internal bool IsValid => HuntMacroWorldName.IsValid(WorldId, WorldName) && Instance <= 9 &&
        X is >= 1 and <= 42 && Y is >= 1 and <= 42 && FetchedAt > DateTimeOffset.UnixEpoch;

    internal (uint WorldId, string WorldName, uint Instance) Scope => (WorldId, WorldName, Instance);
    internal (uint, string, uint, float, float, long, bool) PointKey => (WorldId, WorldName, Instance, X, Y, Cycle, Maintenance);

    // This transient record provides macro fields and a flag. Fetching a candidate is not a sighting.
    internal HuntTrainMob AsMacroTarget()
    {
        if (!IsValid) throw new InvalidOperationException("狭缝预存点位的服务器、分线或坐标无效。");
        return new HuntTrainMob("狭缝", MobId, TerritoryId, MapId, Instance, "天外天垓", new Vector2(X, Y),
            DateTime.UnixEpoch, worldId: WorldId, worldName: WorldName);
    }
}

internal sealed class HuntRiftStore
{
    private readonly List<HuntRiftStop> stops;
    private readonly Action save;
    private readonly Func<DateTimeOffset> utcNow;
    private readonly Dictionary<(uint, string, uint), Verification> verified = new();
    private static readonly TimeSpan PointLifetime = TimeSpan.FromMinutes(10);
    private sealed record Verification(BearRiftWindow Window, HashSet<(float, float)> Points, DateTimeOffset? PointTime)
    {
        internal bool PointsAvailable(DateTimeOffset now, TimeSpan renewBefore) =>
            PointTime is { } time && now >= time && now - time < PointLifetime - renewBefore;
    }

    internal IReadOnlyList<HuntRiftStop> Stops => stops.Where(IsEligible).ToArray();

    // Refresh eligibility every frame. Only the list storage is reused.
    internal void CopyEligibleStops(List<HuntRiftStop> destination)
    {
        destination.Clear();
        foreach (var stop in stops)
            if (IsEligible(stop)) destination.Add(stop);
    }

    internal IReadOnlyList<(uint WorldId, string WorldName, uint Instance)> PendingWorldLines =>
        WorldLinesNeedingPoints(TimeSpan.Zero);

    internal IReadOnlyList<(uint WorldId, string WorldName, uint Instance)> WorldLinesNeedingPoints(TimeSpan renewBefore)
    {
        var now = utcNow();
        return stops.Select(stop => stop.Scope).Distinct().Where(scope =>
            !verified.TryGetValue(scope, out var entry) || !entry.PointsAvailable(now, renewBefore)).ToArray();
    }

    internal HuntRiftStore(List<HuntRiftStop> stops, Action save, Func<DateTimeOffset>? utcNow = null)
    {
        this.stops = stops;
        this.save = save;
        this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        var seen = new HashSet<(uint, string, uint, float, float, long, bool)>();
        stops.RemoveAll(stop => stop is null || !stop.IsValid || !seen.Add(stop.PointKey));
    }

    internal void Invalidate(uint worldId, string worldName, uint instance) =>
        verified.Remove((worldId, worldName, instance));

    internal void ApplyVerification(uint worldId, string worldName, uint instance, BearRiftWindow window,
        IReadOnlyList<HuntRiftStop> candidates, bool addToRoute = false) => Update((worldId, worldName, instance), window, candidates, addToRoute);

    internal void RefreshVerifiedTimer(uint worldId, string worldName, uint instance, BearRiftWindow window) =>
        Update((worldId, worldName, instance), window, null);

    private void Update((uint WorldId, string WorldName, uint Instance) scope, BearRiftWindow window,
        IReadOnlyList<HuntRiftStop>? candidates, bool addToRoute = false)
    {
        var now = utcNow();
        if (window.WorldName != scope.WorldName || window.Instance != scope.Instance || window.CycleId <= 0 ||
            !HuntMacroWorldName.IsValid(scope.WorldId, scope.WorldName) || !window.IsFresh(now) ||
            candidates != null && candidates.Any(p => !p.IsValid || p.Scope != scope || p.Cycle != window.CycleId || p.Maintenance != window.Maintenance))
        {
            verified.Remove(scope);
            return;
        }
        verified.TryGetValue(scope, out var prior);
        var sameCycle = prior?.Window.CycleId == window.CycleId && prior.Window.Maintenance == window.Maintenance;
        if (prior?.Window.CheckedAt > window.CheckedAt)
        {
            if (candidates == null || !sameCycle) return;
            window = prior.Window; // A point response for this same cycle may arrive just after a fresher timer.
        }
        var open = window.IsOpen(now);
        var matches = open ? candidates?.Select(p => (p.X, p.Y)).ToHashSet() : [];
        verified[scope] = matches != null ? new(window, matches, open ? now : null)
            : sameCycle ? prior! with { Window = window } : new(window, [], null);
        ReconcileRoute(scope, window, matches, addToRoute ? candidates : null, now);
    }

    // A new explicit fetch can use a recent map, including an empty one, without extending its lifetime.
    internal bool AddCachedToRoute((uint WorldId, string WorldName, uint Instance) scope, IReadOnlyList<HuntRiftStop> candidates)
    {
        var now = utcNow();
        if (!verified.TryGetValue(scope, out var entry) || !entry.Window.IsFresh(now) ||
            !entry.Window.IsOpen(now) || !entry.PointsAvailable(now, TimeSpan.Zero)) return false;
        ReconcileRoute(scope, entry.Window, entry.Points, candidates, now);
        return true;
    }

    private void ReconcileRoute((uint WorldId, string WorldName, uint Instance) scope, BearRiftWindow window,
        HashSet<(float, float)>? matches, IReadOnlyList<HuntRiftStop>? toAdd, DateTimeOffset now)
    {
        var open = window.IsOpen(now);
        // A confirmed new kill, maintenance cycle or a removed candidate retires its old stop.
        // A local route on startup has no verification. Keep those rows until their own world/line is checked.
        List<HuntRiftStop>? before = null;
        for (int i = stops.Count - 1; i >= 0; i--)
        {
            var stop = stops[i];
            if (stop.Scope != scope) continue;
            var sameStopCycle = stop.Cycle == window.CycleId && stop.Maintenance == window.Maintenance;
            var inPoints = matches?.Contains((stop.X, stop.Y));
            var legacyThisCycle = stop.Cycle == 0 && stop.FetchedAt >= window.OpensAt && stop.FetchedAt <= now;
            // A timer alone cannot exclude points or attest a legacy one. Keep them until the map is verified.
            if (open && (sameStopCycle && inPoints != false || legacyThisCycle && inPoints == null)) continue;
            before ??= new List<HuntRiftStop>(stops);
            var migrated = stop with { Cycle = window.CycleId, Maintenance = window.Maintenance };
            if (open && legacyThisCycle && inPoints == true && IndexOf(migrated) < 0)
                stops[i] = migrated;
            else
                stops.RemoveAt(i);
        }
        if (open && toAdd is { Count: > 0 })
        {
            var known = stops.Where(s => s.Scope == scope).Select(s => s.PointKey).ToHashSet();
            foreach (var point in toAdd)
            {
                if (point.Scope != scope || !IsEligible(point) || !known.Add(point.PointKey)) continue;
                before ??= new(stops);
                stops.Add(point);
            }
        }
        if (before != null) Persist(() => { stops.Clear(); stops.AddRange(before); });
    }

    internal bool IsEligible(HuntRiftStop stop)
    {
        if (!verified.TryGetValue(stop.Scope, out var entry)) return false;
        var now = utcNow();
        return entry.Window.IsFresh(now) && entry.Window.IsOpen(now) && entry.PointsAvailable(now, TimeSpan.Zero) &&
               entry.Window.CycleId == stop.Cycle && entry.Window.Maintenance == stop.Maintenance &&
               entry.Points.Contains((stop.X, stop.Y));
    }

    internal bool Contains(HuntRiftStop stop) => IndexOf(stop) >= 0;

    internal bool TryAdd(HuntRiftStop stop)
    {
        if (!stop.IsValid || !IsEligible(stop) || Contains(stop)) return false;
        var index = stops.Count;
        stops.Add(stop);
        Persist(() => stops.RemoveAt(index));
        return true;
    }

    internal bool Remove(HuntRiftStop stop)
    {
        var index = IndexOf(stop);
        if (index < 0) return false;
        var saved = stops[index];
        stops.RemoveAt(index);
        Persist(() => stops.Insert(index, saved));
        return true;
    }

    internal bool Move(HuntRiftStop stop, int delta)
    {
        if (delta is not (1 or -1)) return false;
        var index = IndexOf(stop);
        if (index < 0 || !IsEligible(stop)) return false;
        var target = index + delta;
        while (target >= 0 && target < stops.Count && !IsEligible(stops[target])) target += delta;
        if (target < 0 || target >= stops.Count) return false;
        (stops[index], stops[target]) = (stops[target], stops[index]);
        Persist(() => (stops[index], stops[target]) = (stops[target], stops[index]));
        return true;
    }

    internal bool MoveTo(HuntRiftStop source, HuntRiftStop target, bool after, IReadOnlyList<HuntRiftStop>? visibleOrder = null)
    {
        if (source.PointKey == target.PointKey || !IsEligible(source) || !IsEligible(target)) return false;
        var visibleKeys = visibleOrder?.Select(s => s.PointKey).ToHashSet();
        var slots = Enumerable.Range(0, stops.Count).Where(i => IsEligible(stops[i]) &&
            (visibleKeys == null || visibleKeys.Contains(stops[i].PointKey))).ToArray();
        var before = slots.Select(i => stops[i]).ToList();
        var reordered = new List<HuntRiftStop>(before);
        int from = reordered.FindIndex(s => s.PointKey == source.PointKey);
        int to = reordered.FindIndex(s => s.PointKey == target.PointKey);
        if (from < 0 || to < 0) return false;
        if (after) to++;
        if (from < to) to--;
        if (from == to) return false;
        var moving = reordered[from];
        reordered.RemoveAt(from);
        reordered.Insert(to, moving);
        void Assign(IReadOnlyList<HuntRiftStop> rows)
        {
            for (int i = 0; i < slots.Length; i++) stops[slots[i]] = rows[i];
        }
        Assign(reordered);
        Persist(() => Assign(before));
        return true;
    }

    internal bool SortVisible(IReadOnlyList<HuntRiftStop> visibleOrder, Comparison<HuntRiftStop> comparison)
    {
        if (visibleOrder.Count <= 1) return false;
        var visibleKeys = visibleOrder.Select(s => s.PointKey).ToHashSet();
        var slots = Enumerable.Range(0, stops.Count)
            .Where(i => IsEligible(stops[i]) && visibleKeys.Contains(stops[i].PointKey))
            .ToArray();
        if (slots.Length <= 1) return false;
        var before = slots.Select(i => stops[i]).ToList();
        var reordered = before.OrderBy(s => s, Comparer<HuntRiftStop>.Create(comparison)).ToList();
        var changed = false;
        for (int i = 0; i < before.Count; i++)
        {
            if (before[i].PointKey != reordered[i].PointKey) { changed = true; break; }
        }
        if (!changed) return false;
        void Assign(IReadOnlyList<HuntRiftStop> rows)
        {
            for (int i = 0; i < slots.Length; i++) stops[slots[i]] = rows[i];
        }
        Assign(reordered);
        Persist(() => Assign(before));
        return true;
    }

    private int IndexOf(HuntRiftStop stop) => stops.FindIndex(row => row.PointKey == stop.PointKey);

    private void Persist(Action undo)
    {
        try { save(); }
        catch { undo(); throw; }
    }
}
