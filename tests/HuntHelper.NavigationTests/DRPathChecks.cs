using System.Numerics;

namespace HuntHelper.NavigationTests;

internal static class DRPathChecks
{
    internal static void Run(Action<string, Action> run)
    {
        run("DR cancellable path uses player plus 2m and never invokes SimpleMove", () => {
            using var f = new Fixture(); var promise = new TaskCompletionSource<List<Vector3>>();
            CancellationToken token = default; Vector3 start = default; bool fly = false;
            f.Plugin.At("vnavmesh.Nav.PathfindCancelable").Function =
                (Func<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>)((from, to, flying, cancellation) => {
                    start = from; fly = flying; token = cancellation; return promise.Task; });
            Check(f.Manager.BeginCoveragePath(f.Mob)); f.Framework.Tick();
            Check(start == f.Objects.LocalPlayer!.Position + new Vector3(0, 2, 0) && fly && token.CanBeCanceled);
            Check(f.Manager.CoveragePathPending && f.Manager.OwnsMovement && f.MoveRequests == 0);
            var path = new List<Vector3> { new(10, 20, 30), new(40, 50, 60) };
            float tolerance = 0; bool executionFly = false; List<Vector3>? executed = null;
            f.Plugin.At("vnavmesh.Path.SetTolerance").Action = (Action<float>)(value => tolerance = value);
            f.Plugin.At("vnavmesh.Path.MoveTo").Action = (Action<List<Vector3>, bool>)((nodes, flying) => {
                executed = nodes; executionFly = flying; f.Running = true; });
            promise.SetResult(path); var result = f.Manager.TakeCoveragePath();
            Check(result!.SequenceEqual(path) && !ReferenceEquals(result, path));
            f.Manager.Stop();
            Check(f.StopRequests == 0 && f.Manager.FollowCoveragePath(f.Mob, result!));
            Check(f.Plugin.At("vnavmesh.Path.SetTolerance").Calls == 1 && f.Plugin.At("vnavmesh.Path.MoveTo").Calls == 1 && f.MoveRequests == 0);
            Check(tolerance == 2 && executionFly && executed!.SequenceEqual(path) && !ReferenceEquals(executed, result));
        });
        run("DR stop cancels its token and late path results never execute", () => {
            using var f = new Fixture(); var promise = new TaskCompletionSource<List<Vector3>>(); CancellationToken token = default;
            f.Plugin.At("vnavmesh.Nav.PathfindCancelable").Function =
                (Func<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>)((_, _, _, cancellation) => { token = cancellation; return promise.Task; });
            Check(f.Manager.BeginCoveragePath(f.Mob)); f.Manager.Stop();
            Check(token.IsCancellationRequested && !f.Manager.OwnsMovement && f.StopRequests == 0);
            promise.SetResult([new(30, 4, 5)]); f.Framework.Tick();
            Check(f.Manager.TakeCoveragePath() == null && f.Plugin.At("vnavmesh.Path.MoveTo").Calls == 0 && f.MoveRequests == 0);
        });
        run("DR faulted cancelled or null provider tasks fail without moving", () => {
            foreach (var mode in new[] { 0, 1, 2 }) {
                using var f = new Fixture();
                f.Plugin.At("vnavmesh.Nav.PathfindCancelable").Function =
                    (Func<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>)((_, _, _, _) => mode switch {
                        0 => Task.FromException<List<Vector3>>(new Exception("unreachable")),
                        1 => Task.FromCanceled<List<Vector3>>(new CancellationToken(true)), _ => null! });
                Check(f.Manager.BeginCoveragePath(f.Mob) == (mode != 2));
                Check(f.Manager.TakeCoveragePath() == null && f.MoveRequests == 0);
                f.Manager.Stop(); Check(!f.Manager.OwnsMovement);
            }
        });
        run("DR cannot dispatch a path after its server or map changes", () => {
            using var f = new Fixture(); Check(f.Manager.BeginCoveragePath(f.Mob));
            var result = f.Manager.TakeCoveragePath()!; f.Manager.Stop(); f.PlayerState.CurrentWorld = new(999);
            Check(!f.Manager.FollowCoveragePath(f.Mob, result) && f.Plugin.At("vnavmesh.Path.MoveTo").Calls == 0);
        });
        run("DR missing path interfaces and non-finite destinations cannot dispatch work", () => {
            using var f = new Fixture(); f.Plugin.At("vnavmesh.Path.MoveTo").Action = null;
            Check(!f.Manager.BeginCoveragePath(f.Mob));
            Check(f.Plugin.At("vnavmesh.Nav.PathfindCancelable").Calls == 0);
            using var invalid = new Fixture(); invalid.Mob.WorldPosition = new(float.NaN, 0, 0);
            Check(!invalid.Manager.BeginCoveragePath(invalid.Mob) && invalid.Plugin.At("vnavmesh.Nav.PathfindCancelable").Calls == 0);
        });
        run("Safe flight lift raises ground-hugging waypoints in open sky and respects ceilings", () => {
            using var f = new Fixture();
            f.Plugin.At("vnavmesh.Query.Mesh.PointOnFloor").Function = (Func<Vector3, bool, float, Vector3?>)((p, _, _) => p with { Y = 30f });
            f.Plugin.At("vnavmesh.Query.Voxel.NearestPoint").Function = (Func<Vector3, float, float, Vector3?>)((p, _, _) => p);
            var low = new Vector3(-624f, 32f, -244f);
            var lifted = f.Manager.LiftFlightPoint(low, 22f);
            Check(lifted == new Vector3(-624f, 52f, -244f));
            var alreadyHigh = new Vector3(-624f, 60f, -244f);
            Check(f.Manager.LiftFlightPoint(alreadyHigh, 22f) == alreadyHigh);

            // Solid ceiling at midpoint blocks lifting through roofs/caves
            f.Plugin.At("vnavmesh.Query.Voxel.NearestPoint").Function = (Func<Vector3, float, float, Vector3?>)((p, _, _) =>
                p.Y > 38f ? null : p);
            Check(f.Manager.LiftFlightPoint(low, 22f) == low);

            // Midpoint clear (42m) but top blocked (52m): safely adopts partial lift
            f.Plugin.At("vnavmesh.Query.Voxel.NearestPoint").Function = (Func<Vector3, float, float, Vector3?>)((p, _, _) =>
                p.Y > 45f ? null : p);
            var partial = f.Manager.LiftFlightPoint(low, 22f);
            Check(partial.Y > low.Y && partial.Y <= 45f);
        });
        run("LiftFlightPath checks readiness once and reuses floor probe across close waypoints", () => {
            using var f = new Fixture();
            f.Plugin.At("vnavmesh.Query.Mesh.PointOnFloor").Function = (Func<Vector3, bool, float, Vector3?>)((p, _, _) =>
                p with { Y = p.X < -600f ? 30f : 10f });
            f.Plugin.At("vnavmesh.Query.Voxel.NearestPoint").Function = (Func<Vector3, float, float, Vector3?>)((p, _, _) => p);
            var readyBefore = f.Plugin.At("vnavmesh.Nav.IsReady").Calls;
            var floorBefore = f.Plugin.At("vnavmesh.Query.Mesh.PointOnFloor").Calls;
            var path = new List<Vector3> { new(-624f, 32f, -244f), new(-624.8f, 34f, -244.5f), new(-500f, 12f, -200f) };
            var lifted = f.Manager.LiftFlightPath(path, 22f);
            Check(lifted.Count == 3);
            Check(lifted[0] == new Vector3(-624f, 52f, -244f));
            Check(lifted[1] == new Vector3(-624.8f, 52f, -244.5f));
            Check(lifted[2] == new Vector3(-500f, 32f, -200f));
            Check(f.Plugin.At("vnavmesh.Nav.IsReady").Calls - readyBefore == 1);
            Check(f.Plugin.At("vnavmesh.Query.Mesh.PointOnFloor").Calls - floorBefore == 2);
        });
    }
    private static void Check(bool condition) { if (!condition) throw new Exception("DR path IPC contract failed"); }
}
