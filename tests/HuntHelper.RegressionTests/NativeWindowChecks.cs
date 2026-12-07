using HuntHelper.Gui.Native;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Numerics;

internal static class NativeWindowChecks
{
    internal static readonly (string Name, Action Run)[] Tests = [
        ("native game hide waits for finalization then restores the requested window", ZoneHide),
        ("native loading and hidden game UI never reopen windows early", Loading),
        ("native user-close preference stays closed across zone transitions", ManualClose),
        ("native direct Hide dismissal closes only that window and never gets restored", DirectHide),
        ("native Hide2 dismissal is not mistaken for a recoverable loading hide", DirectSoftHide),
        ("native adapter recognizes toolkit-bypassing close and keeps the other window open", AdapterClose),
        ("native adapter distinguishes zoning model close and disposal from user dismissal", AdapterModel),
        ("native close lock blocks Escape, direct hide and soft dismissal until unlocked", CloseLock),
        ("native soft-hidden allocated windows use Show instead of a no-op Open", SoftHide),
        ("native close and reopen animations cannot repeatedly close or allocate", Animations),
        ("native form body scrolling and fixed start footer stay within the same window", FormBounds),
        ("world-visit and relog restore only the open native windows even if Hide arrives first", WorldVisit),
        ("active patrol yields only its own focus and honors focused Escape and the title lock", PatrolFocus),
    ];
    private static void Check(bool ok) { if (!ok) throw new Exception("Native window lifetime/layout contract failed"); }
    private static void ZoneHide()
    {
        var state = new NativeWindowLifetime(); state.Setup(); state.Hidden();
        Check(state.Evaluate(true, true, true, false) == NativeWindowAction.Show);
        state.Finalized(); Check(state.Evaluate(true, true, true, false) == NativeWindowAction.None);
        Check(state.Evaluate(true, true, false, false) == NativeWindowAction.Open);
        state.Setup(); Check(state.Evaluate(true, true, true, true) == NativeWindowAction.None);
    }
    private static void Loading()
    {
        var state = new NativeWindowLifetime();
        Check(state.Evaluate(true, false, false, false) == NativeWindowAction.None);
        state.Setup(); Check(state.Evaluate(true, false, true, true) == NativeWindowAction.Close);
        state.BeginClose(); state.Hidden(); state.Finalized();
        Check(state.Evaluate(true, false, false, false) == NativeWindowAction.None);
        Check(state.Evaluate(true, true, false, false) == NativeWindowAction.Open);
    }
    private static void ManualClose()
    {
        var state = new NativeWindowLifetime(); state.Setup();
        Check(state.BeginClose()); Check(!state.BeginClose());
        state.Hidden(); state.Finalized();
        Check(state.Evaluate(false, true, false, false) == NativeWindowAction.None);
        Check(state.Evaluate(false, false, false, false) == NativeWindowAction.None);
        Check(state.Evaluate(true, true, false, false) == NativeWindowAction.Open);
    }
    private static void SoftHide()
    {
        var state = new NativeWindowLifetime(); state.Setup();
        Check(state.Evaluate(true, true, true, false) == NativeWindowAction.Show);
        Check(state.Evaluate(false, true, true, false) == NativeWindowAction.Close);
    }
    private static void DirectHide()
    {
        var main = new NativeWindowLifetime(); main.Setup();
        var finder = new NativeWindowLifetime(); finder.Setup();
        Check(finder.Hidden(true)); Check(!finder.Hidden(true));
        finder.Finalized();
        Check(finder.Evaluate(false, true, false, false) == NativeWindowAction.None);
        Check(main.Evaluate(true, true, true, true) == NativeWindowAction.None);
        main.BeginClose(); Check(!main.Hidden(true)); // model close must not emit another dismissal
        var zone = new NativeWindowLifetime(); zone.Setup(); Check(!zone.Hidden(false));
        zone.Finalized(); Check(zone.Evaluate(true, true, false, false) == NativeWindowAction.Open);
    }
    private static void DirectSoftHide()
    {
        var state = new NativeWindowLifetime(); state.Setup();
        Check(!state.DismissedWhileReady(true, false)); // setup/open animation
        Check(!state.DismissedWhileReady(true, true));
        Check(state.DismissedWhileReady(true, false));
        Check(!state.DismissedWhileReady(true, false));
        state.Finalized(); Check(state.Evaluate(false, true, false, false) == NativeWindowAction.None);
        state.Setup(); state.DismissedWhileReady(true, true);
        Check(!state.DismissedWhileReady(false, false));
        Check(!state.DismissedWhileReady(true, false)); // hidden by game UI/loading
        Check(state.Evaluate(true, true, true, false) == NativeWindowAction.Show);
    }
    private static void Animations()
    {
        var state = new NativeWindowLifetime(); state.Setup(); state.BeginClose();
        Check(state.Evaluate(true, true, true, false) == NativeWindowAction.None);
        Check(state.Evaluate(false, true, true, true) == NativeWindowAction.None);
        state.Finalized(); Check(state.Evaluate(true, true, true, false) == NativeWindowAction.None);
        Check(state.Evaluate(true, true, false, false) == NativeWindowAction.Open);
    }
    private static void FormBounds()
    {
        foreach (var size in new[] { new Vector2(380, 380), new(600, 540), new(640, 560), new(900, 700) })
        foreach (var start in new[] { new Vector2(14, 42), new(20, 52) })
        foreach (var rows in new[] { 0, 1, 2 })
        {
            var bounds = NativeFormLayout.Arrange(size, start, rows);
            Check(start.X + bounds.Body.X <= size.X && start.Y + bounds.Body.Y <= size.Y);
            Check(bounds.ScrollTop >= 0 && bounds.ScrollHeight >= 40);
            Check(bounds.ScrollTop + bounds.ScrollHeight < bounds.FooterY);
            Check(bounds.FooterY + 36 <= bounds.Body.Y);
        }
    }
    private sealed class Probe(Action closed, Func<uint> world, Func<long>? clock = null) : NativePersistentAddon(closed, world, clock)
    {
        internal void ToggleLock() => ToggleCloseLock();
        internal void TitleClose() => CloseByUser();
        internal unsafe AtkUnitBase* Addon => InternalAddon;
    }

    private static void CloseLock()
    {
        var closes = 0;
        using var target = new Probe(() => closes++, () => 101);
        target.SyncVisibility(true, true);
        target.SyncVisibility(true, true);
        target.ToggleLock();
        target.Close();
        Check(target.IsOpen && closes == 0);
        target.NativeSoftHide();
        target.SyncVisibility(true, true);
        Check(target.IsOpen && closes == 0);
        target.NativeHide();
        target.SyncVisibility(true, true);
        Check(target.IsOpen && target.CloseLocked && closes == 0);
        target.SyncVisibility(false, true);
        Check(!target.IsOpen && closes == 0);
        target.SyncVisibility(true, true);
        target.ToggleLock();
        target.TitleClose();
        Check(!target.IsOpen && closes == 1);
    }
    private static void AdapterClose()
    {
        var ready = true; var closes = 0; var otherCloses = 0; long now = 0;
        using var target = new Probe(() => closes++, () => 101, () => now);
        using var main = new Probe(() => otherCloses++, () => 101, () => now);
        target.SyncVisibility(true, ready); main.SyncVisibility(true, ready);
        target.NativeHide(); target.SyncVisibility(true, ready); Check(!target.IsOpen && closes == 0);
        now += 1000; target.SyncVisibility(true, ready); Check(closes == 1 && main.IsOpen && otherCloses == 0);
        for (var i = 0; i < 10; i++) target.SyncVisibility(false, ready);
        Check(!target.IsOpen && closes == 1);
        target.SyncVisibility(true, ready); target.SyncVisibility(true, ready);
        target.NativeSoftHide(); target.SyncVisibility(true, ready); // stale published snapshot
        now += 1000; target.SyncVisibility(true, ready); Check(closes == 2 && !target.IsOpen && main.IsOpen);
        target.SyncVisibility(false, ready); Check(!target.IsOpen);
        target.SyncVisibility(true, ready); target.TitleClose(); Check(closes == 3 && !target.IsOpen);
    }
    private static void AdapterModel()
    {
        var ready = true; var closes = 0;
        using var target = new Probe(() => closes++, () => ready ? 101u : 0);
        target.SyncVisibility(true, ready); ready = false; target.NativeHide();
        target.SyncVisibility(true, ready); Check(!target.IsOpen && closes == 0);
        ready = true; target.SyncVisibility(true, ready); Check(target.IsOpen);
        ready = false; target.Close(); Check(closes == 0);
        ready = true; target.SyncVisibility(true, ready); Check(target.IsOpen);
        target.SyncVisibility(false, ready); Check(!target.IsOpen && closes == 0);
        target.SyncVisibility(true, ready); target.Dispose(); Check(closes == 0);
        target.SyncVisibility(true, ready); Check(!target.IsOpen);
    }

    private static unsafe void WorldVisit()
    {
        long now = 0;
        uint world = 101;
        var travel = new NativeWindowTravel();
        uint InteractiveWorld() => travel.Observe(world, now);
        var trainCloses = 0; var finderCloses = 0;
        using var train = new Probe(() => trainCloses++, InteractiveWorld, () => now);
        using var finder = new Probe(() => finderCloses++, InteractiveWorld, () => now);
        train.SyncVisibility(true, true); finder.SyncVisibility(true, true);
        Check(train.Addon->DisableCloseOnLoadScreen && finder.Addon->DisableCloseOnLoadScreen);
        finder.TitleClose(); Check(finderCloses == 1);
        train.NativeHide(); train.SyncVisibility(true, true);
        now += 80; world = 0; InteractiveWorld(); // a short loading flag between layout updates
        now += 40; world = 102; train.SyncVisibility(true, true); finder.SyncVisibility(false, true);
        Check(!train.IsOpen && !finder.IsOpen && trainCloses == 0);
        now += 1200; train.SyncVisibility(true, true); finder.SyncVisibility(false, true);
        Check(train.IsOpen && train.Addon->DisableFocusOnShow && !finder.IsOpen && finderCloses == 1);

        train.NativeSoftHide(); train.SyncVisibility(true, true);
        now += 50; world = 103; train.SyncVisibility(true, true); // no observed logout frame
        now += 1200; train.SyncVisibility(true, true);
        Check(train.IsOpen && trainCloses == 0);
        train.Addon->UiFlagsHideCount = 1; train.NativeSoftHide(); train.SyncVisibility(true, true);
        now += 3000; train.SyncVisibility(true, true);
        Check(!train.IsOpen && trainCloses == 0);
        train.Addon->UiFlagsHideCount = 0; train.SyncVisibility(true, true);
        Check(train.IsOpen);
        train.NativeHide(1); // toolkit OnHide runs before the game sets ShowHideFlags
        now += 1200; train.SyncVisibility(true, true); Check(!train.IsOpen && trainCloses == 0);
        train.Addon->ShowHideFlags = 0; train.SyncVisibility(true, true); Check(train.IsOpen);
    }

    private static unsafe void PatrolFocus()
    {
        var units = new RaptureAtkUnitManager();
        var ui = new RaptureAtkModule();
        RaptureAtkUnitManager.Active = &units; RaptureAtkModule.Active = &ui;
        try
        {
            long now = 0; int closes = 0;
            using var finder = new Probe(() => closes++, () => 101, () => now);
            using var other = new Probe(() => { }, () => 101);
            finder.SyncVisibility(true, true); other.SyncVisibility(true, true);
            units.FocusedAddon = other.Addon;
            finder.SetPatrolInput(true);
            Check(units.FocusedAddon == other.Addon && finder.Addon->DisableUnfocusedCloseOnEsc && finder.Addon->DisableFocusOnShow);
            finder.SetPatrolInput(false); units.FocusedAddon = finder.Addon; finder.SetPatrolInput(true);
            Check(units.FocusedAddon == null);
            units.FocusedAddon = finder.Addon; finder.SetPatrolInput(true); // explicit refocus survives refresh
            Check(units.FocusedAddon == finder.Addon);
            finder.ToggleLock(); finder.Close(); finder.TitleClose(); Check(finder.IsOpen && closes == 0);
            finder.ToggleLock(); finder.Close(); now += 1000; finder.SyncVisibility(true, true);
            Check(!finder.IsOpen && closes == 1);
        }
        finally { RaptureAtkUnitManager.Active = null; RaptureAtkModule.Active = null; }
    }
}
