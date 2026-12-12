using System.Numerics;
using LuckyStar;

internal static class PositionChecks
{
    public static int Run()
    {
        var pass = 0;
        void Check(string label, Action run)
        {
            run();
            Console.WriteLine("PASS position: " + label);
            pass++;
        }
        var profile = FarmProfiles.Profile(0, [true, false]);
        var target = new FarmMob(15, 5750, new(2, 0, 0), 100, 100);
        Fake Host()
        {
            var h = new Fake { Engage = 3, Seen = [target], Projection = (p, _) => p };
            h.Ctx = h.Ctx with { Position = Vector3.Zero };
            return h;
        }
        Check("actual range takes precedence in both directions; no pursuit once usable", () =>
        {
            var h = Host();
            var session = new FarmSession(h);
            h.Reach = AttackReach.InRange;
            h.Seen[0] = target with { Position = new(8, 0, 0) };
            Assert(session.Start(profile, [target.Position], 0));
            session.Tick(0);
            Assert(h.Actions.Last() == "combat:on" && h.Moves.Count == 0);
            h.Ctx = h.Ctx with { Combat = true };
            h.Reach = AttackReach.OutOfRange;
            h.Seen[0] = target;
            session.Tick(100);
            Assert(h.NavBusy && h.Moves.Count == 1);
            h.Reach = AttackReach.InRange;
            h.Seen[0] = target with { Position = new(9, 0, 0) };
            session.Tick(150);
            session.Tick(200);
            Assert(session.Running && !h.NavBusy && h.Moves.Count == 1);
        });
        Check("brief obstruction and casting do not move the player", () =>
        {
            var h = Host();
            var pos = new CombatPositioning(h);
            h.Reach = AttackReach.Blocked;
            Assert(pos.Tick(h.Ctx, target, 3, 0) == CombatStep.Adjusting);
            h.Reach = AttackReach.InRange;
            Assert(pos.Tick(h.Ctx, target, 3, 150) == CombatStep.Ready);
            h.Reach = AttackReach.OutOfRange;
            pos.Tick(h.Ctx with { Casting = true }, target, 3, 3000);
            Assert(!pos.Moving && h.Moves.Count == 0);
        });
        Check("sustained occlusion uses bounded ground steps, then gives up", () =>
        {
            var h = Host();
            h.Reach = AttackReach.Blocked;
            var pos = new CombatPositioning(h);
            pos.Tick(h.Ctx, target, 3, 0);
            for (int i = 1; i <= 2; i++)
            {
                pos.Tick(h.Ctx, target, 3, i * 1000);
                Assert(h.Moves.Count == i && !h.Moves.Last().Fly);
                Assert(Vector3.Distance(h.Moves.Last().Point, h.Ctx.Position) <= 3.8f);
                h.Ctx = h.Ctx with { Position = h.Moves.Last().Point };
                pos.Tick(h.Ctx, target, 3, i * 1000 + 50);
            }
            Assert(pos.Tick(h.Ctx, target, 3, 3000) == CombatStep.Failed);
            Assert(h.Moves.Count == 2 && !h.NavBusy);
        });
        Check("a floor on a different level does not qualify as a sidestep", () =>
        {
            var h = Host();
            h.Reach = AttackReach.Blocked;
            h.Projection = (p, _) => p + Vector3.UnitY * 8;
            var pos = new CombatPositioning(h);
            pos.Tick(h.Ctx, target, 3, 0);
            Assert(pos.Tick(h.Ctx, target, 3, 500) == CombatStep.Failed);
            Assert(h.Moves.Count == 0);
        });
        Check("a stuck cave approach resumes the exact landing point; S detection cancels recovery", () =>
        {
            var h = Host();
            h.Seen[0] = target with { Position = new(35, 0, 0) };
            h.Ctx = h.Ctx with { Mounted = true, Flying = true };
            var s = new FarmSession(h);
            Assert(s.Start(profile, [h.Seen[0].Position], 0));
            s.Tick(0);
            s.Tick(5100);
            Assert(h.Moves.Count == 2 && h.Moves[1].Fly);
            h.Ctx = h.Ctx with { Position = h.Moves[1].Point };
            s.Tick(5500);
            Assert(h.Moves.Count == 3 && h.Moves[0] == h.Moves[2] && s.Index == 0);
            s.Tick(11000);
            Assert(h.Moves.Count == 4);
            h.Seen.Add(new(199, 5984, h.Ctx.Position, 500, 500));
            s.Tick(11100);
            s.Tick(17000);
            Assert(!s.Running && !h.NavBusy && h.Moves.Count == 4);
        });
        Check("diving resumes original cave entrance; portal waits never sidestep", () =>
        {
            var h = Host();
            var exterior = RubyCaves.All[0].Exterior;
            h.Ctx = h.Ctx with { Mounted = true, Diving = true, Position = exterior + Vector3.UnitX * 50 };
            var r = new RubyPatrol(h);
            Assert(r.Start(profile, [true, false, false], 0));
            r.Tick(0);
            r.Tick(5200);
            Assert(h.Moves.Count == 2 && h.Moves[1].Fly);
            h.Ctx = h.Ctx with { Position = h.Moves[1].Point };
            r.Tick(5800);
            Assert(h.Moves.Count == 3 && h.Moves[2] == h.Moves[0]);
            h.Ctx = h.Ctx with { Position = exterior };
            r.Tick(6000);
            r.Tick(6100);
            Assert(r.Phase == RubyPhase.Enter && h.Moves.Count == 4 && h.Moves.Last().Direct);
            r.Tick(12000);
            r.Tick(18000);
            Assert(r.Running && h.Moves.Count == 4);
            r.Stop();
            Assert(!h.NavBusy);
        });
        return pass;
    }

    private static void Assert(bool value)
    {
        if (!value) throw new Exception("Positioning assertion failed");
    }
}
