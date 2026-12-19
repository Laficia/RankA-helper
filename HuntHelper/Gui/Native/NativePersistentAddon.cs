using System;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.BaseTypes;

namespace HuntHelper.Gui.Native;

/// <summary>Game hides do not overwrite the user's open/closed preference.</summary>
internal abstract partial class NativePersistentAddon : NativeAddon
{
    private readonly Action userClose;
    private readonly Func<uint> interactiveWorld;
    private readonly NativeWindowLifetime lifetime = new();
    private readonly Func<long> now;

    protected NativePersistentAddon(Action userClose, Func<uint> interactiveWorld, Func<long>? clock = null)
    {
        this.userClose = userClose;
        this.interactiveWorld = interactiveWorld;
        now = clock ?? (() => Environment.TickCount64);
    }
    private uint pendingCloseWorld;
    private long confirmCloseAt;
    private bool patrolInput, restoring;
    private bool disposing;
    // The toolkit normally finalizes immediately after Hide, before the next
    // frame can inspect the game's hide flags. Only an actual Close frees us.
    protected override bool CloseOnHide => false;
    internal bool CloseLocked { get; private set; }
    protected void ToggleCloseLock()
    {
        CloseLocked = !CloseLocked;
        UpdateFocusPolicy();
    }

    internal unsafe void SetPatrolInput(bool active)
    {
        if (patrolInput == active) return;
        patrolInput = active;
        UpdateFocusPolicy();
        if (!active || InternalAddon == null) return;
        var units = RaptureAtkUnitManager.Instance();
        var ui = RaptureAtkModule.Instance();
        if (units != null && ui != null && units->FocusedAddon == InternalAddon)
            ui->ClearFocus();
    }

    private unsafe void UpdateFocusPolicy()
    {
        if (InternalAddon == null) return;
        InternalAddon->DisableUnfocusedCloseOnEsc = patrolInput || CloseLocked;
        InternalAddon->DisableFocusOnShow = patrolInput || restoring;
    }

    partial void ArrangeCloseLock();
    partial void ClearCloseLockButton();

    protected unsafe void CloseByUser()
    {
        if (InternalAddon == null || CloseLocked || disposing || !lifetime.BeginClose()) return;
        pendingCloseWorld = 0;
        userClose();
        base.Close();
    }

    public override unsafe void Close()
    {
        if (InternalAddon == null || CloseLocked || !lifetime.BeginClose()) return;
        RememberPossibleClose();
        base.Close();
    }

    // A game-issued close can precede the first loading/visit flag. Keep the
    // model open until the same interactive world has survived the callback.
    private unsafe void RememberPossibleClose()
    {
        if (disposing || CloseLocked || pendingCloseWorld != 0) return;
        if (InternalAddon != null && (InternalAddon->ShowHideFlags != 0 || InternalAddon->UiFlagsHideCount != 0)) return;
        pendingCloseWorld = interactiveWorld();
        confirmCloseAt = now() + 800;
    }

    internal unsafe void CloseFromModel()
    {
        if (InternalAddon == null || !lifetime.BeginClose()) return;
        base.Close();
    }

    internal unsafe void SyncVisibility(bool wanted, bool ready)
    {
        if (disposing) return;
        var world = ready ? interactiveWorld() : 0;
        var gameHidden = InternalAddon != null && !IsOpen &&
            (InternalAddon->ShowHideFlags != 0 || InternalAddon->UiFlagsHideCount != 0);
        if (!wanted || CloseLocked || gameHidden || pendingCloseWorld != world) pendingCloseWorld = 0;
        if (wanted && (world == 0 || gameHidden)) restoring = true;
        if (lifetime.DismissedWhileReady(wanted && world != 0 && !CloseLocked && !gameHidden, IsOpen))
            RememberPossibleClose();
        if (pendingCloseWorld != 0)
        {
            if (now() >= confirmCloseAt) { pendingCloseWorld = 0; userClose(); CloseFromModel(); }
            return;
        }
        if (wanted && gameHidden && ready) return;
        switch (lifetime.Evaluate(wanted, ready && (world != 0 || IsOpen), InternalAddon != null, IsOpen))
        {
            case NativeWindowAction.Close: CloseFromModel(); break;
            case NativeWindowAction.Open: Open(); break;
            // Hide2 can leave a native addon allocated. Open() alone does not show it.
            case NativeWindowAction.Show: UpdateFocusPolicy(); InternalAddon->Show(false, 0); break;
        }
        if (restoring && !wanted) { restoring = false; UpdateFocusPolicy(); }
    }

    protected override unsafe void OnSetup(AtkUnitBase* addon, Span<AtkValue> values)
    {
        lifetime.Setup();
        addon->DisableCloseOnLoadScreen = true;
        UpdateFocusPolicy();
        base.OnSetup(addon, values);
    }
    protected override unsafe void OnHide(AtkUnitBase* addon)
    {
        if (lifetime.Hidden(!CloseLocked && !disposing)) RememberPossibleClose();
        base.OnHide(addon);
    }
    protected override unsafe void OnFinalize(AtkUnitBase* addon)
    { ClearCloseLockButton(); lifetime.Finalized(); base.OnFinalize(addon); }

    protected void UpdateCloseLockButton() => ArrangeCloseLock();

    public override void Dispose()
    { disposing = true; CloseFromModel(); base.Dispose(); }
}
