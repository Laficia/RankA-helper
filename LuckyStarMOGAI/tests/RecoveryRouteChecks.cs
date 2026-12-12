using LuckyStar;
using System.Numerics;

internal static class RecoveryRouteChecks
{
    private static readonly Vector3 Destination = new(50, 0, 0);

    public static int Run()
    {
        var passed = 0;
        void Check(string name, Action body)
        {
            body();
            Console.WriteLine("PASS navigation recovery: " + name);
            passed++;
        }

        Check("travel and harmless jitter do not trigger premature adjustments", () =>
        {
            var (host, nav) = Start();
            for (var now = 1000; now <= 10000; now += 1000)
                Expect(nav.Tick(host.At(new(now / 500f, 0, 0)), now) == NavigationStep.Travelling);
            nav.Tick(host.At(new(20.1f, 0, 0)), 14999);
            Expect(host.Stops == 0 && host.Probes == 0);
            Expect(nav.Tick(host.Context, 15000) == NavigationStep.Recovering);
            Expect(host.Stops == 1 && host.Moves.Count == 1 && !host.Moves[0].Fly);
        });

        Check("the offset resumes the exact original destination with its travel mode", () =>
        {
            foreach (var fly in new[] { false, true })
            foreach (var nativeFinished in new[] { false, true })
            {
                var (host, nav) = Start(fly);
                nav.Tick(host.Context, 5000);
                var (offset, flight) = host.Moves.Single();
                Expect(nav.Adjusting && offset.Length() is >= 2 and <= 3 && flight == fly);
                Expect(offset.Y == (fly ? 1 : 0));
                host.Running = !nativeFinished;
                Expect(nav.Tick(host.At(offset), 5400) == NavigationStep.Travelling);
                Expect(!nav.Adjusting && host.Moves.Count == 2 && host.Moves[^1] == (Destination, fly));
                Expect(host.Stops == (nativeFinished ? 1 : 2) && host.Reports.Count == 2);
            }
        });

        Check("a route stopped short of the detour never restarts itself", () =>
        {
            var (host, nav) = Start();
            nav.Tick(host.Context, 5000);
            nav.Tick(host.Context, 5100);
            host.Running = false;
            Expect(nav.Tick(host.At(new(0, 0, .7f)), 5200) == NavigationStep.Cancelled);
            host.Running = true;
            nav.Tick(host.At(host.Moves[0].Point), 8000);
            Expect(host.Moves.Count == 1 && host.Stops == 1);
        });

        Check("an offset cancelled before the first tick cannot steal a later path", () =>
        {
            var (host, nav) = Start();
            nav.Tick(host.Context, 5000);
            host.Running = false;
            Expect(nav.Tick(host.Context, 5100) == NavigationStep.Cancelled);
            host.Running = true;
            nav.Tick(host.Context, 12000);
            Expect(host.Stops == 1 && host.Moves.Count == 1);
        });

        Check("the startup grace window applies only until a path was seen running", () =>
        {
            var (host, nav) = Start();
            host.Running = false;
            Expect(nav.Tick(host.Context, 1499) == NavigationStep.Travelling);
            Expect(nav.Tick(host.Context, 1500) == NavigationStep.Cancelled);
            nav.Begin(Vector3.Zero, Destination, false, 2000);
            host.Running = true;
            nav.Tick(host.Context, 2100);
            host.Running = false;
            Expect(nav.Tick(host.Context, 2200) == NavigationStep.Cancelled && host.Stops == 0);
        });

        Check("waiting for a pending calculation does not consume the stall interval", () =>
        {
            var (host, nav) = Start();
            host.Running = false;
            host.Pending = true;
            Expect(nav.Tick(host.Context, 9000) == NavigationStep.Travelling);
            host.Pending = false;
            host.Running = true;
            nav.Tick(host.Context, 10000);
            Expect(host.Stops == 0 && host.Probes == 0);
            Expect(nav.Tick(host.Context, 15000) == NavigationStep.Recovering);
        });

        Check("suspension, casting and a navigation pause restart the stall timer", () =>
        {
            var (host, nav) = Start();
            nav.Suspend(19000);
            nav.Tick(host.Context, 20000);
            nav.Tick(host.Context with { Casting = true }, 30000);
            host.Allow = false;
            nav.Tick(host.Context, 40000);
            host.Allow = true;
            nav.Tick(host.Context, 44999);
            Expect(host.Probes == 0);
            Expect(nav.Tick(host.Context, 45000) == NavigationStep.Recovering);
        });

        Check("invalid, distant or excessively steep projections leave the original path running", () =>
        {
            foreach (var point in new Vector3?[] { null, Vector3.Zero, new(float.NaN, 0, 0),
                         new(0, 0, 4), new(0, 1.25f, 2.5f), new(0, 0, 1.5f) })
            {
                var (host, nav) = Start();
                host.Project = _ => point;
                nav.Tick(host.Context, 5000);
                nav.Tick(host.Context, 10000);
                Expect(nav.Tick(host.Context, 21000) == NavigationStep.Travelling);
                Expect(host.Probes == 2 && host.Stops == 0 && host.Moves.Count == 0);
                Expect(nav.Tick(host.Context, 30000) == NavigationStep.Failed);
            }
        });

        Check("two failed offsets try opposite sides and end the route without looping", () =>
        {
            var (host, nav) = Start();
            nav.Tick(host.Context, 5000);
            nav.Tick(host.Context, 10000);
            Expect(host.Moves.Count == 2 && host.Moves[0].Point.Z == -host.Moves[1].Point.Z);
            Expect(nav.Tick(host.Context, 15000) == NavigationStep.Failed);
            nav.Tick(host.Context, 50000);
            Expect(host.Moves.Count == 2 && host.Probes == 2);
        });

        Check("a cancellation during projection or a new route after stop prevents handover", () =>
        {
            var (host, nav) = Start();
            host.Project = point => { host.Running = false; return point; };
            Expect(nav.Tick(host.Context, 5000) == NavigationStep.Cancelled);
            Expect(host.Moves.Count == 0 && host.Stops == 0);
            (host, nav) = Start();
            host.PendingAfterStop = true;
            Expect(nav.Tick(host.Context, 5000) == NavigationStep.Cancelled);
            Expect(host.Moves.Count == 0 && host.Stops == 1);
        });

        Check("a rejected replacement is terminal until a fresh route begins", () =>
        {
            var (host, nav) = Start();
            host.Reject = true;
            Expect(nav.Tick(host.Context, 5000) == NavigationStep.Failed);
            nav.Tick(host.Context, 11000);
            Expect(host.Stops == 1 && host.Moves.Count == 1);
            host.Reject = false;
            host.Running = true;
            nav.Begin(Vector3.Zero, Destination, true, 12000);
            Expect(nav.Tick(host.Context, 17000) == NavigationStep.Recovering);
            Expect(host.Moves.Count == 2 && host.Moves[^1].Fly);
        });

        Check("reset forgets a detour without dispatching stop or a route", () =>
        {
            var (host, nav) = Start();
            nav.Tick(host.Context, 5000);
            nav.Reset();
            nav.Tick(host.At(host.Moves[0].Point), 10000);
            Expect(host.Moves.Count == 1 && host.Stops == 1 && !nav.Adjusting);
        });
        return passed;
    }

    private static (NavigationHost Host, FarmNavigationRecovery Nav) Start(bool fly = false)
    {
        var host = new NavigationHost();
        var nav = new FarmNavigationRecovery(host);
        nav.Begin(Vector3.Zero, Destination, fly, 0);
        return (host, nav);
    }

    private static void Expect(bool valid)
    {
        if (!valid) throw new InvalidOperationException("Navigation recovery regression");
    }

    private sealed class NavigationHost : IFarmHost
    {
        public bool Running = true, Allow = true, Pending, PendingAfterStop, Reject;
        public int Stops, Probes;
        public readonly List<(Vector3 Point, bool Fly)> Moves = [];
        public readonly List<string> Reports = [];
        public Func<Vector3, Vector3?> Project = point => point;
        public FarmContext Context { get; private set; } = new(true, new(1, 613, 0), Vector3.Zero, false, false, false, false, false, false);
        public FarmContext At(Vector3 position) => Context = Context with { Position = position };
        public IReadOnlyList<FarmMob> Mobs => [];
        public bool MovementAllowed => Allow;
        public bool NavigationReady => true;
        public bool NavigationBusy => Running || Pending;
        public bool PathRunning => Running;
        public Vector3? NavigationPoint(Vector3 candidate, bool fly) { Probes++; return Project(candidate); }
        public bool Move(Vector3 point, bool fly) { Moves.Add((point, fly)); Running = !Reject; return Running; }
        public void StopMovement() { Stops++; Running = false; Pending = PendingAfterStop; }
        public void ReportNavigation(string message) => Reports.Add(message);
        public bool MoveDirect(Vector3 point, bool fly) => throw new NotSupportedException();
        public void SetCombat(bool enabled) => throw new NotSupportedException();
        public void Focus(ulong id) => throw new NotSupportedException();
        public void Mount() => throw new NotSupportedException();
        public void TakeOff() => throw new NotSupportedException();
        public void Dismount() => throw new NotSupportedException();
    }
}
