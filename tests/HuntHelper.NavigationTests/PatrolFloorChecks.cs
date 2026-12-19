using System.Numerics;
using System.Runtime.CompilerServices;
using HuntHelper.Utilities;

namespace HuntHelper.NavigationTests;

internal static class PatrolFloorChecks
{
    private static readonly Vector2 LakelandSix = new(35.10f, 15.95f);
    private const string Floor = "vnavmesh.Query.Mesh.PointOnFloor";

    internal static void Run(Action<string, Action> run)
    {
        run("A preset departure checks fresh mesh state even if the UI saw a ready map", () =>
        {
            using var f = new Fixture();
            Check(f.Manager.GetDisabledReason(f.Mob).Length == 0);
            f.Ready = false;
            Check(f.Manager.GetDisabledReason(f.Mob, refresh: true).Contains("网格尚未就绪"));
            Check(f.FloorQueries == 0 && f.MoveRequests == 0);
            f.Ready = true;
            Check(f.Manager.GetDisabledReason(f.Mob, refresh: true).Length == 0);
        });

        run("Unready meshes skip all floor probes until the native provider is ready", () =>
        {
            using var f = new Fixture { Ready = false };
            Check(!f.Manager.TryResolvePatrolPoint(f.Client.MapId, LakelandSix, out var result, out var error));
            Check(result == default && error.Contains("vnavmesh 地图网格尚未就绪"));
            Check(f.FloorQueries == 0 && f.MoveRequests == 0);
            f.Ready = true;
            f.Floor = new Vector3(681, 24.89f, -276.5f);
            Check(f.Manager.TryResolvePatrolPoint(f.Client.MapId, LakelandSix, out result, out error));
            Check(f.FloorQueries == 1 && result == f.Floor && error.Length == 0);
        });

        run("Preset points keep their original floor result without additional queries", () =>
        {
            using var f = new Fixture();
            var raw = NavigationRules.FromHuntMapCoordinates(LakelandSix, 100);
            var floor = raw with { Y = 24.89f };
            var probes = Observe(f, _ => floor);
            Check(f.Manager.TryResolvePatrolPoint(f.Client.MapId, LakelandSix, out var result, out var error));
            Check(result == floor && error.Length == 0 && probes.SequenceEqual([raw]));
        });

        run("Lakeland preset 6 recovers from X=680.99994 at X=681 without changing probe height", () =>
        {
            using var f = new Fixture();
            var raw = NavigationRules.FromHuntMapCoordinates(LakelandSix, 100);
            var exact = new Vector3(681, 1024, -276.5f);
            var floor = exact with { Y = 24.890747f };
            var probes = Observe(f, p => p == exact ? floor : null);
            Check(f.Manager.TryResolvePatrolPoint(f.Client.MapId, LakelandSix, out var result, out var error));
            Check(result == floor && error.Length == 0 && probes.SequenceEqual([raw, exact]));
            Check(!f.Manager.OwnsMovement && f.MoveRequests == 0);
        });

        run("Off-center floor hits stop preset retries for Lakeland points 5, 9 and 16", () =>
        {
            // The map coordinates are from SpawnPointData. The simulated floor is deliberately
            // reachable only on the outer ring, so a successful early probe cannot mask a gap.
            foreach (var map in new Vector2[] { new(27.65f, 15.35f), new(30.75f, 22.65f), new(27.9f, 30.9f) })
            {
                using var f = new Fixture();
                var raw = NavigationRules.FromHuntMapCoordinates(map, 100);
                var hit = new Vector3(MathF.Round(raw.X, 2), raw.Y, MathF.Round(raw.Z, 2) + .5f);
                var probes = Observe(f, p => p == hit ? p with { Y = 32 } : null);
                Check(f.Manager.TryResolvePatrolPoint(f.Client.MapId, map, out var result, out _));
                Check(result.Y == 32 && probes[0] == raw && probes[^1] == hit);
                Check(probes.Count <= 18 && probes.Distinct().Count() == probes.Count);
            }
        });

        run("Missing and non-finite preset floors exhaust only the small local probes and never move", () =>
        {
            using var f = new Fixture();
            var attempt = 0;
            var probes = Observe(f, p => (++attempt % 3) switch
            {
                1 => null,
                2 => p with { Y = float.NaN },
                _ => p with { X = float.PositiveInfinity }
            });
            Check(!f.Manager.TryResolvePatrolPoint(f.Client.MapId, LakelandSix, out var result, out var error));
            Check(result == default && error.Contains("预设点无法确定高度"));
            Check(f.MoveRequests == 0 && !f.Manager.OwnsMovement);
            Check(probes.Count == 18 && probes.Distinct().Count() == probes.Count);
            Check(probes.All(p => p.Y == 1024));
            foreach (var (ring, radius) in probes.Skip(2).Chunk(8).Zip(new[] { .1f, .5f }))
            {
                Check(ring.All(p => MathF.Abs(Vector3.Distance(p, probes[1]) - radius) < .001f));
                Check(ring.Select(p => (MathF.Sign(p.X - 681), MathF.Sign(p.Z + 276.5f))).Distinct().Count() == 8);
            }
        });

        run("Preset fallback resolves drifted 2D points via wider floor probes or flight voxel without failing unready meshes", () =>
        {
            using var f = new Fixture();
            var kozamaPoint3 = new Vector2(9.5f, 7.85f);
            var raw = NavigationRules.FromHuntMapCoordinates(kozamaPoint3, 100);
            var driftedFloor = new Vector3(raw.X - 12f, 1.22f, raw.Z);
            f.Plugin.At(Floor).Function = (Func<Vector3, bool, float, Vector3?>)((p, _, _) =>
                MathF.Abs(p.X - (raw.X - 12f)) < 0.01f && MathF.Abs(p.Z - raw.Z) < 0.01f ? driftedFloor : null);
            Check(f.Manager.TryResolvePatrolPointWithFallback(f.Client.MapId, kozamaPoint3, preferFlight: true, out var resolved, out var err));
            Check(resolved == driftedFloor && err.Length == 0);

            // When all floor probes miss (e.g. deep water/cliff), flight patrol falls back to nearest flight voxel.
            f.Plugin.At(Floor).Function = (Func<Vector3, bool, float, Vector3?>)((_, _, _) => null);
            var skyPoint = new Vector3(raw.X - 15f, 18f, raw.Z + 2.5f);
            f.Plugin.At("vnavmesh.Query.Voxel.NearestPoint").Function = (Func<Vector3, float, float, Vector3?>)((_, _, _) => skyPoint);
            Check(f.Manager.TryResolvePatrolPointWithFallback(f.Client.MapId, kozamaPoint3, preferFlight: true, out resolved, out err));
            Check(resolved == skyPoint && err.Length == 0);

            // Unready mesh still fails fast so PatrolSession waits instead of querying empty geometry.
            f.Ready = false;
            Check(!f.Manager.TryResolvePatrolPointWithFallback(f.Client.MapId, kozamaPoint3, preferFlight: true, out _, out err));
            Check(err.Contains("网格尚未就绪"));
        });
    }

    private static List<Vector3> Observe(Fixture f, Func<Vector3, Vector3?> query)
    {
        var probes = new List<Vector3>();
        f.Plugin.At(Floor).Function = (Func<Vector3, bool, float, Vector3?>)((p, allowUnlandable, radius) =>
        {
            Check(!allowUnlandable && radius == 10);
            probes.Add(p);
            return query(p);
        });
        return probes;
    }

    private static void Check(bool value, [CallerArgumentExpression(nameof(value))] string expression = "")
    {
        if (!value) throw new Exception($"Patrol floor lookup assertion failed: {expression}");
    }
}
