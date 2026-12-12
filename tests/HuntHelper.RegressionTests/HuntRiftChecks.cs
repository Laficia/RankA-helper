using HuntHelper.Managers;
using HuntHelper.Utilities;
using Newtonsoft.Json;

internal static class HuntRiftChecks
{
    internal static (string Name, Action Run)[] Tests =>
    [
        ("saved rift stops retain distinct worlds and instances, order and fetch times", PersistedStops),
        ("rift route mutations restore the previous state if saving fails", SaveFailure),
        ("rift stop macro uses its own world, outdoor map, instance and flag", MacroTarget),
        ("invalid or duplicate persisted rift candidates never reach the route", InvalidStops),
        ("rift stops remain invisible until their own world, instance and kill cycle are verified", VerifiedScope),
        ("new kills, maintenance changes and removed map candidates retire old rift stops", ChangedCycle),
        ("expired rift timers and failed loads prevent addition and sending", Expiry),
        ("legacy rift stops require observed coordinates in the same open cycle", LegacyStops),
        ("reordering visible rift stops preserves unverified rows", MovePastHidden),
        ("fresh timers keep same-cycle verified points until their own ten-minute deadline", SeparateLifetimes),
        ("timer-only changes clear old-cycle points but never verify a candidate", TimerChanges),
        ("reused rift route reflects reordering, invalidation and expiry without mutating saved stops", RouteBuffer),
    ];

    private static readonly DateTimeOffset Time = new(2026, 12, 11, 1, 0, 0, TimeSpan.FromHours(8));
    private static readonly long Cycle = Time.AddHours(-100).ToUnixTimeMilliseconds();
    private static readonly HuntRiftStop First = new(1183, "银泪湖", 0, 16.29f, 26.09f, Time, Cycle);
    private static readonly HuntRiftStop Second = First with { WorldId = 1192, WorldName = "水晶塔", Instance = 2 };

    private static void Check(bool value)
    {
        if (!value) throw new Exception("Rift stop regression");
    }

    private static BearRiftWindow Window(HuntRiftStop stop, DateTimeOffset? checkedAt = null) =>
        new(stop.WorldName, stop.Instance, stop.Cycle, stop.Maintenance, checkedAt ?? Time);

    private static void Verify(HuntRiftStore store, HuntRiftStop first, params HuntRiftStop[] extra)
        => store.ApplyVerification(first.WorldId, first.WorldName, first.Instance, Window(first), [first, .. extra]);

    private static void PersistedStops()
    {
        List<HuntRiftStop> rows = [];
        var saved = "";
        var store = new HuntRiftStore(rows, () => saved = JsonConvert.SerializeObject(rows), () => Time);
        var otherInstance = First with { Instance = 1 };
        Check(!store.TryAdd(First) && !store.IsEligible(First));
        Verify(store, First); Verify(store, Second); Verify(store, otherInstance);
        Check(store.TryAdd(First) && store.TryAdd(Second) && store.TryAdd(otherInstance));
        Check(!store.TryAdd(First with { FetchedAt = Time.AddHours(1) }));
        Check(store.Move(Second, -1) && !store.Move(Second, -1) && store.Remove(otherInstance));
        var restored = new HuntRiftStore(JsonConvert.DeserializeObject<List<HuntRiftStop>>(saved)!, () => {}, () => Time);
        Check(restored.Stops.Count == 0 && restored.PendingWorldLines.Count == 2);
        Verify(restored, First); Verify(restored, Second);
        Check(restored.Stops.SequenceEqual([Second, First]));
        Check(restored.Stops[0].FetchedAt.ToUnixTimeSeconds() == Time.ToUnixTimeSeconds());
    }

    private static void SaveFailure()
    {
        List<HuntRiftStop> rows = [First, Second];
        var store = new HuntRiftStore(rows, () => throw new IOException("Failure"), () => Time);
        Verify(store, First, First with { Y = 33 }); Verify(store, Second);
        Func<bool>[] operations = [() => store.TryAdd(First with { Y = 33 }), () => store.Remove(First), () => store.Move(Second, -1)];
        foreach (var operation in operations)
        {
            try { operation(); throw new Exception("Expected save failure"); }
            catch (IOException) { }
            Check(rows.SequenceEqual([First, Second]));
        }
    }

    private static void MacroTarget()
    {
        var target = Second.AsMacroTarget();
        Check(target.WorldID == Second.WorldId && target.Instance == 2 && target.TerritoryID == 960 && target.MapID == 699 &&
              target.MobID == 10622 && target.Position.X == Second.X && target.Position.Y == Second.Y &&
              target.LastObservedUtc is null && target.SonarReceivedUtc is null);
        var line = HuntPointMacro.Expand("/sh 【<记录服务器>】<名字><分线><地图><flag>", target, "S", First.WorldId).Single();
        Check(line.Count(part => part.IsFlag) == 1 && string.Concat(line.Select(part => part.Text)) == "/sh 【水晶塔】狭缝2线天外天垓");
    }

    private static void InvalidStops()
    {
        List<HuntRiftStop> rows = [First, null!, First with { X = float.NaN }, First with { FetchedAt = Time.AddMinutes(1) }, Second];
        var store = new HuntRiftStore(rows, () => {}, () => Time);
        Verify(store, First); Verify(store, Second);
        Check(store.Stops.SequenceEqual([First, Second]));
        foreach (var invalid in new[] { First with { Instance = 10 }, First with { WorldId = 0 },
            First with { WorldName = "<flag>" }, First with { Y = 43 }, First with { FetchedAt = default } })
            Check(!store.TryAdd(invalid));
    }

    private static void VerifiedScope()
    {
        List<HuntRiftStop> rows = [First, Second, First with { Instance = 1 }];
        var store = new HuntRiftStore(rows, () => {}, () => Time);
        Verify(store, Second);
        Check(store.Stops.SequenceEqual([Second]) && store.PendingWorldLines.Count == 2);
        store.ApplyVerification(First.WorldId, First.WorldName, First.Instance, Window(Second), []);
        Check(rows.Count == 3 && !store.IsEligible(First) && store.IsEligible(Second));
        store.ApplyVerification(First.WorldId, First.WorldName, First.Instance, Window(First), [Second]);
        Check(rows.Count == 3 && !store.IsEligible(First));
    }

    private static void ChangedCycle()
    {
        List<HuntRiftStop> rows = [First, Second];
        var store = new HuntRiftStore(rows, () => {}, () => Time);
        Verify(store, First); Verify(store, Second);
        // A new cycle may still have the identical point as a candidate.
        var next = First with { Cycle = Time.AddHours(-98).ToUnixTimeMilliseconds() };
        Verify(store, next);
        Check(!store.IsEligible(First) && store.Stops.SequenceEqual([Second]) && !store.Contains(First) && store.TryAdd(next));
        var maint = next with { Maintenance = true };
        Verify(store, maint);
        Check(!store.IsEligible(next) && store.TryAdd(maint));
        store.ApplyVerification(maint.WorldId, maint.WorldName, maint.Instance, Window(maint), []);
        Check(!store.Contains(maint) && store.Stops.SequenceEqual([Second]));
        var cooled = Second with { Cycle = Time.AddHours(-2).ToUnixTimeMilliseconds() };
        store.ApplyVerification(cooled.WorldId, cooled.WorldName, cooled.Instance, Window(cooled), []);
        Check(store.Stops.Count == 0 && rows.Count == 0 && !store.TryAdd(cooled));
    }

    private static void Expiry()
    {
        var now = Time;
        List<HuntRiftStop> rows = [First];
        var store = new HuntRiftStore(rows, () => {}, () => now);
        var extra = First with { X = 21 };
        Verify(store, First, extra);
        now = now.AddMinutes(2).AddSeconds(1);
        Check(store.Stops.Count == 0 && !store.IsEligible(First) && !store.TryAdd(extra) && rows.Count == 1);
        store.ApplyVerification(First.WorldId, First.WorldName, First.Instance, Window(First, now), [First, extra]);
        Check(store.IsEligible(First) && store.PendingWorldLines.Count == 0);
        store.Invalidate(First.WorldId, First.WorldName, First.Instance);
        Check(!store.IsEligible(First) && rows.Count == 1 && store.PendingWorldLines.Count == 1);
    }

    private static void LegacyStops()
    {
        var old = First with { Cycle = 0, FetchedAt = Time.AddHours(-110) };
        var later = First with { Cycle = 0, Y = 32 };
        List<HuntRiftStop> rows = [old, later];
        var store = new HuntRiftStore(rows, () => {}, () => Time);
        Check(store.Stops.Count == 0);
        Verify(store, First, First with { Y = 32 });
        Check(rows.Count == 1 && store.Stops.SequenceEqual([First with { Y = 32 }]));
    }

    private static void MovePastHidden()
    {
        var hidden = First with { Instance = 1 };
        List<HuntRiftStop> rows = [First, hidden, Second];
        var store = new HuntRiftStore(rows, () => {}, () => Time);
        Verify(store, First); Verify(store, Second);
        Check(store.Move(Second, -1) && rows.SequenceEqual([Second, hidden, First]) && !store.Move(hidden, -1));
    }

    private static void SeparateLifetimes()
    {
        var now = Time;
        var store = new HuntRiftStore([First], () => {}, () => now);
        store.RefreshVerifiedTimer(First.WorldId, First.WorldName, First.Instance, Window(First, now));
        Check(!store.IsEligible(First) && store.WorldLinesNeedingPoints(TimeSpan.Zero).Count == 1);
        Verify(store, First);
        for (int minute = 1; minute < 10; minute++)
        {
            now = Time.AddMinutes(minute);
            store.RefreshVerifiedTimer(First.WorldId, First.WorldName, First.Instance, Window(First, now));
            Check(store.IsEligible(First) && store.Stops.Count == 1);
            Check(store.WorldLinesNeedingPoints(TimeSpan.FromMinutes(2)).Count == (minute >= 8 ? 1 : 0));
        }
        now = Time.AddMinutes(10);
        store.RefreshVerifiedTimer(First.WorldId, First.WorldName, First.Instance, Window(First, now));
        Check(!store.IsEligible(First) && store.Stops.Count == 0 && store.Contains(First));
        store.ApplyVerification(First.WorldId, First.WorldName, First.Instance, Window(First, now), [First]);
        Check(store.IsEligible(First) && store.WorldLinesNeedingPoints(TimeSpan.Zero).Count == 0);
        now = now.AddMinutes(2);
        Check(!store.IsEligible(First)); // recent coordinates cannot replace a stale timer.
    }

    private static void RouteBuffer()
    {
        var now = Time;
        List<HuntRiftStop> saved = [First, Second];
        var store = new HuntRiftStore(saved, () => {}, () => now);
        List<HuntRiftStop> visible = [First];
        store.CopyEligibleStops(visible);
        Check(visible.Count == 0);
        Verify(store, First); Verify(store, Second);
        store.CopyEligibleStops(visible);
        Check(visible.SequenceEqual(store.Stops));
        visible.RemoveAt(0); // The UI filters a single data center.
        Check(store.Move(Second, -1));
        store.CopyEligibleStops(visible);
        Check(visible.SequenceEqual([Second, First]));
        store.Invalidate(Second.WorldId, Second.WorldName, Second.Instance);
        store.CopyEligibleStops(visible);
        Check(visible.SequenceEqual([First]));
        now = Time.AddMinutes(2);
        store.CopyEligibleStops(visible);
        Check(visible.Count == 0 && saved.SequenceEqual([Second, First]));
    }

    private static void TimerChanges()
    {
        List<HuntRiftStop> rows = [First, Second];
        var store = new HuntRiftStore(rows, () => {}, () => Time);
        Verify(store, First); Verify(store, Second);
        var changed = First with { Cycle = Time.AddHours(-139).ToUnixTimeMilliseconds() };
        store.RefreshVerifiedTimer(First.WorldId, First.WorldName, First.Instance, Window(changed));
        Check(!store.IsEligible(changed) && !store.TryAdd(changed) && !store.Contains(First) && rows.SequenceEqual([Second]));
        store.RefreshVerifiedTimer(Second.WorldId, Second.WorldName, Second.Instance, Window(Second with { Cycle = Time.AddHours(-2).ToUnixTimeMilliseconds() }));
        Check(rows.Count == 0 && store.Stops.Count == 0);
    }
}
