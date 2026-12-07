namespace HuntHelper.Gui.Native;

internal enum NativeWindowAction { None, Open, Show, Close }

internal sealed class NativeWindowTravel
{
    private uint? lastWorld;
    private long settleUntil;

    internal uint Observe(uint world, long now)
    {
        if (lastWorld.HasValue && lastWorld != world) settleUntil = now + 1000;
        lastWorld = world;
        return now >= settleUntil ? world : 0;
    }
}

/// <summary>Keeps native allocation state separate from the user's requested visibility.</summary>
internal sealed class NativeWindowLifetime
{
    private bool setup, closing, seenVisible, hidden;
    internal void Setup() { setup = true; closing = seenVisible = hidden = false; }
    internal bool BeginClose()
    {
        if (closing) return false;
        closing = true; return true;
    }
    // Some native close buttons call Hide directly, bypassing NativeAddon.Close.
    // Only an unrequested hide while the game is interactive is a user dismissal.
    internal bool Hidden(bool interactive = false)
    {
        var userDismissed = setup && !closing && !hidden && interactive;
        hidden = true;
        seenVisible = false;
        return userDismissed;
    }
    internal void Finalized() { setup = closing = seenVisible = hidden = false; }
    internal bool DismissedWhileReady(bool ready, bool visible)
    {
        if (!ready) { seenVisible = false; return false; }
        if (visible) { seenVisible = true; hidden = false; return false; }
        // Hide2 bypasses OnHide in the bundled toolkit. After a visible frame,
        // hiding while the game remains usable is also a dismissal, not zoning.
        return seenVisible && Hidden(true);
    }

    internal NativeWindowAction Evaluate(bool wanted, bool ready, bool allocated, bool visible)
    {
        if (!wanted || !ready) return allocated && setup && !closing ? NativeWindowAction.Close : NativeWindowAction.None;
        if (closing || visible) return NativeWindowAction.None;
        if (!allocated) return NativeWindowAction.Open;
        return setup ? NativeWindowAction.Show : NativeWindowAction.None;
    }
}
