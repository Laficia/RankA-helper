using System.Numerics;
using HuntHelper.Utilities;
namespace HuntHelper.NavigationTests;
internal static class Program
{
    private static int passed, failed;
    private static int Main()
    {
        Run("Nearby player counts follow the character across areas, share a sample, and pause when hidden", NearbyPlayerChecks.Run);
        LifestreamChecks.Run(Run);
        CombatTeleportChecks.Run(Run);
        DRWorldTravelChecks.Run(Run);
        DRPathChecks.Run(Run);
        PatrolFloorChecks.Run(Run);
        Run("DR voxel lookup preserves player-height inputs and the original horizontal/vertical extents", () => {
            using var f = new Fixture(); var input = new Vector3(400, 37, 0); var seen = false;
            f.Plugin.At("vnavmesh.Query.Voxel.NearestPoint").Function = (Func<Vector3, float, float, Vector3?>)((p, x, y) => {
                seen = p == input && x == 80 && y == 2048; return p with { Y = -170 }; });
            Check(f.Manager.TryResolveCoveragePoint(input, out var resolved) && resolved.Y == -170 && seen);
            Check(f.FloorQueries == 0);
        });
        PendingStopChecks.Run(Run);
        OwnedPathChecks.Run(Run);
        Run("Native SimpleMove owns pending calculation and execution",()=>
        {using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); f.Framework.Tick(); Check(f.Manager.OwnsMovement&&f.Busy&&f.MoveRequests==1); f.NativeStart(); f.Framework.Tick(); Check(f.Manager.OwnsMovement); Check(f.Plugin.At("vnavmesh.Path.MoveTo").Calls==0&&f.Plugin.At("vnavmesh.Nav.PathfindCancelable").Calls==0);});
        Run("vnav stop while pathfinding never causes a late HHT restart",()=>
        {using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); f.NativeStop(); for(var i=0;i<10;i++)f.Framework.Tick(); Check(!f.Manager.OwnsMovement&&f.Manager.Interrupted&&f.MoveRequests==1&&f.StopRequests==0);});
        Run("vnav stop while moving clears ownership without restarting",()=>
        {using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); f.NativeStart(); f.Framework.Tick(); f.NativeStop(); f.Framework.Tick(); Check(!f.Manager.OwnsMovement&&f.Manager.Interrupted&&f.MoveRequests==1);});
        Run("Native manual-input cancellation is honored when enabled",()=>
        {using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); f.NativeStart(); f.NativeStop(); f.Framework.Tick(); Check(f.Manager.Interrupted&&!f.Manager.OwnsMovement);});
        Run("HHT imposes no input cancellation when native provider keeps moving",()=>
        {using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); f.NativeStart(); for(var i=0;i<4;i++)f.Framework.Tick(); Check(f.Manager.OwnsMovement&&f.StopRequests==0&&f.MoveRequests==1);});
        Run("HHT stop cancels native pending work and active motion exactly once",()=>
        {foreach(var started in new[]{false,true}){using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); if(started)f.NativeStart(); f.Manager.Stop(); f.Manager.Stop(); f.Framework.Tick(); Check(f.StopRequests==1&&!f.Busy&&!f.Running&&!f.Manager.OwnsMovement);}});
        Run("Unowned routes are never stopped",()=>
        {using var f=new Fixture(); f.Running=true; Check(!f.Manager.TryMoveTo(f.Mob)); f.Manager.Stop(); f.Manager.Dispose(); Check(f.StopRequests==0);});
        Run("Refused requests retain no ownership",()=>
        {using var f=new Fixture(); f.Accept=false; Check(!f.Manager.TryMoveTo(f.Mob)); f.Framework.Tick(); Check(!f.Manager.OwnsMovement&&f.StopRequests==0);});
        Run("Camera tolerance and movement settings are never overwritten",()=>
        {using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); f.Framework.Tick(); f.Manager.Stop(); foreach(var key in new[]{"SetMovementAllowed","SetAlignCamera","SetTolerance"})Check(f.Plugin.At("vnavmesh.Path."+key).Calls==0);});
        Run("Native movement pause prevents new requests",()=>
        {using var f=new Fixture(); f.MovementAllowed=false; Check(!f.Manager.TryMoveTo(f.Mob)&&f.MoveRequests==0);});
        Run("Flight mode is delegated unchanged",()=>
        {using var f=new Fixture(); f.Flying=true; Check(f.Manager.TryMoveTo(f.Mob)&&f.LastFly);});
        Run("Hunt row defaults to flight after mounting and to ground on locked maps", () =>
        {
            using var flight = new Fixture { FlightUnlocked = true };
            Check(flight.Manager.TryMoveToHunt(flight.Mob) && flight.Manager.IsMovingTo(flight.Mob));
            flight.Framework.Tick();
            Check(flight.MountRequests == 1 && flight.MoveRequests == 0);
            flight.CanTakeOff = true;
            flight.Framework.Tick();
            Check(flight.MoveRequests == 1 && flight.LastFly);
            using var ground = new Fixture();
            Check(ground.Manager.TryMoveToHunt(ground.Mob) && ground.MoveRequests == 1 && !ground.LastFly);
        });
        Run("Native stop cancels a hunt awaiting its mount without touching unrelated paths", () =>
        {
            using var f = new Fixture { FlightUnlocked = true };
            Check(f.Manager.TryMoveToHunt(f.Mob));
            f.Framework.Tick();
            f.Manager.NotifyStopCommand();
            f.CanTakeOff = true;
            f.Framework.Tick();
            Check(f.MountRequests == 1 && f.MoveRequests == 0 && f.StopRequests == 0 && !f.Manager.OwnsMovement);
        });
        Run("Ground destination snaps to reachable native mesh",()=>
        {using var f=new Fixture(); f.Plugin.At("vnavmesh.Query.Mesh.NearestPointReachable").Function=(Func<Vector3,float,float,Vector3?>)((p,_,_)=>p with{Y=7}); Check(f.Manager.TryMoveTo(f.Mob)&&f.LastDestination.Y==7&&!f.LastFly);});
        Run("Map-only records resolve height before native movement",()=>
        {using var f=new Fixture(); f.Mob.WorldPosition=null; Check(f.Manager.TryMoveTo(f.Mob)&&f.FloorQueries==1&&f.LastDestination==f.Floor);});
        Run("Unresolved floors never move",()=>
        {using var f=new Fixture(); f.Mob.WorldPosition=null; f.Floor=null; Check(!f.Manager.TryMoveTo(f.Mob)&&f.MoveRequests==0);});
        Run("World map instance and death guards prevent wrong targets",()=>
        {using var f=new Fixture(); f.PlayerState.CurrentWorld=new(999); Check(!f.Manager.TryMoveTo(f.Mob)); f.PlayerState.CurrentWorld=new(100); f.Client.MapId=99; Check(!f.Manager.TryMoveTo(f.Mob)); f.Client.MapId=20; MapHelpers.CurrentInstance=2; Check(!f.Manager.TryMoveTo(f.Mob)); MapHelpers.CurrentInstance=1; f.Mob.Dead=true; Check(!f.Manager.TryMoveTo(f.Mob)&&f.MoveRequests==0);});
        Run("World transfer and logout cancel owned work",()=>
        {foreach(var logout in new[]{false,true}){using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); if(logout)f.Client.IsLoggedIn=false; else f.PlayerState.CurrentWorld=new(999); f.Framework.Tick(); Check(!f.Manager.OwnsMovement&&f.StopRequests==1);}});
        Run("Arrival clears ownership without interruption",()=>
        {using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); f.Objects.LocalPlayer!.Position=f.LastDestination; f.NativeStop(); f.Framework.Tick(); Check(!f.Manager.OwnsMovement&&!f.Manager.Interrupted&&f.StopRequests==0);});
        Run("Dispose cancels native pending work and removes update handler",()=>
        {using var f=new Fixture(); Check(f.Manager.TryMoveTo(f.Mob)); f.Manager.Dispose(); f.Framework.Tick(); Check(f.Framework.SubscriberCount==0&&f.StopRequests==1&&f.MoveRequests==1);});
        Run("Navex is preferred automatically over vnavmesh when loaded and falls back to vnavmesh when disabled", () =>
        {
            using var f = new Fixture();
            ulong activePlan = 0;
            int nxMoveCalls = 0, nxStopCalls = 0, nxReleaseCalls = 0;
            int nxState = 3; // Moving
            var nxPath = new List<Vector3> { new(10, 2, 10), f.Mob.WorldPosition!.Value };
            f.Plugin.At("Navex.Nav.IsReady").Function = (Func<bool>)(() => true);
            f.Plugin.At("Navex.Move.CurrentPlanID").Function = (Func<ulong>)(() => activePlan);
            f.Plugin.At("Navex.Move.To").Function = (Func<Vector3, int, float, ulong>)((dest, mode, tol) =>
            {
                nxMoveCalls++;
                activePlan = 42;
                nxState = 3;
                return activePlan;
            });
            f.Plugin.At("Navex.Plan.GetInfo").Function = (Func<ulong, ValueTuple<int, int, int, int, int, Vector3?, List<Vector3>>>)(id =>
                (nxState, 1, 0, nxPath.Count, 0, f.Mob.WorldPosition, nxPath));
            f.Plugin.At("Navex.Move.Stop").Action = (Action)(() => { nxStopCalls++; activePlan = 0; nxState = 6; });
            f.Plugin.At("Navex.Plan.Release").Action = (Action<ulong>)(_ => nxReleaseCalls++);

            Check(f.Manager.ActiveEngineName == "Navex");
            Check(f.Manager.TryMoveTo(f.Mob) && nxMoveCalls == 1 && f.MoveRequests == 0);
            var owned = f.Manager.GetOwnedPath(out var ownedStatus);
            Check(owned.Count == 2 && ownedStatus.Contains("Navex"));
            f.Manager.Stop();
            Check(nxStopCalls == 1 && nxReleaseCalls == 1 && f.StopRequests == 0 && !f.Manager.OwnsMovement);

            // Arrival transitions cleanly without interruption
            Check(f.Manager.TryMoveTo(f.Mob) && nxMoveCalls == 2);
            nxState = 5; // Arrived
            activePlan = 0;
            f.Framework.Tick();
            Check(!f.Manager.OwnsMovement && !f.Manager.Interrupted && nxReleaseCalls == 2);

            // Unloading Navex immediately falls back to vnavmesh
            f.Plugin.At("Navex.Nav.IsReady").Function = null;
            Check(f.Manager.ActiveEngineName == "vnavmesh");
            Check(f.Manager.TryMoveTo(f.Mob) && f.MoveRequests == 1);
            Check(VnavmeshPendingStop.IsStopCommand("/nx stop") && VnavmeshPendingStop.IsStopCommand("/navex stop") && VnavmeshPendingStop.IsStopCommand("/vnav stop"));
        });
        Console.WriteLine($"{passed} passed, {failed} failed");return failed==0?0:1;
    }
    private static void Check(bool value){if(!value)throw new Exception("Navigation assertion failed");}
    private static void Run(string name,Action action){try{action();passed++;Console.WriteLine("PASS "+name);}catch(Exception ex){failed++;Console.Error.WriteLine("FAIL "+name+": "+ex);}}
}
