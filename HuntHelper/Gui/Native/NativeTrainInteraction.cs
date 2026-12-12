using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui.Native;

internal readonly record struct NativeToolbarSlot(string Key, Vector2 Position, float Width);

internal static class NativeTrainToolbar
{
    internal static IReadOnlyList<NativeToolbarSlot> Arrange(float width, bool finder, bool sRank = false)
    {
        var result = new List<NativeToolbarSlot>();
        float x = 0, y = 0;
        foreach (var (key, size) in new[] { ("finder", 74f), ("huntMap", 80f), ("recording", 84f), ("functions", 66f), ("more", 56f) })
        {
            if (key == "finder" && !finder) continue;
            if (x > 0 && x + size > width) { x = 0; y += 34; }
            result.Add(new(key, new(x, y), size)); x += size + 4;
        }
        if (sRank)
        {
            const float toggleWidth = 88;
            if (x + toggleWidth > width) y += 34;
            result.Add(new("leader", new(width - toggleWidth, y), toggleWidth));
        }
        return result;
    }
}

// A Sonar update can replace the active station between mouse down and click.
// Empty is a valid end-of-route key for resume/undo. Null means no pending press.
internal sealed class NativeLeaderPress
{
    private NativeTrainAction action;
    private string? key;

    internal void Begin(NativeTrainAction button, string currentKey)
    {
        action = button;
        key = currentKey;
    }

    internal void Cancel() => key = null;

    internal string? Take(NativeTrainAction button, string? currentKey)
    {
        var pressed = key;
        Cancel();
        return action == button && pressed == currentKey ? pressed : null;
    }
}

// Coordinates are relative to the S train panel. At minimum width the clock
// takes its own line so the four actions retain full-size native hitboxes.
internal readonly record struct NativeLeaderLayout(float Width, bool HasCurrent, bool HasLater, bool HasNotice)
{
    internal const float Padding = 6, Gap = 4, ClockWidth = 172;
    internal const float CopyWidth = 74, ReportWidth = 50, SkipWidth = 50, AdvanceWidth = 92;
    internal const float ActionsWidth = CopyWidth + ReportWidth + SkipWidth + AdvanceWidth + 3 * Gap;
    internal float TextHeight => Width < 430 ? 36 : 24;
    internal float ClockY => TextHeight * 2 + 10;
    internal bool Wrapped => Width < Padding * 2 + ClockWidth + Gap + ActionsWidth;
    internal float ActionX => Width - Padding - ActionsWidth;
    internal float ActionY => ClockY + (Wrapped && HasCurrent ? 32 : 0);
    internal float NoticeY => ActionY + (HasCurrent || HasLater ? 32 : 0);
    internal float Height => NoticeY + (HasNotice ? 32 : 0) + 2;

    // Keep room for at least one live record and the footer even on a short
    // window with all servers and the tools drawer visible.
    internal static float Viewport(float content, float available) =>
        MathF.Min(content, MathF.Max(32, available - 60 - 52));
}

// Use two separate text lines in narrow leader windows. The name remains the
// drag handle and the map keeps its independent click target.
internal readonly record struct NativeTrainRowLayout(float Width, bool Leader)
{
    internal bool Stacked => Leader && Width < 400;
    internal float Height => Stacked ? 46 : 34;
    internal float TextHeight => Stacked ? 21 : 28;
    internal float ActionWidth => Stacked ? 52 : 58;
    internal float ActionStep => ActionWidth + 2;
    internal float ActionX => Width - 3 * ActionStep - 32;
    internal float ActionOffset => Stacked ? 7 : 0;
    private float TextWidth => MathF.Max(72, ActionX - 8);
    internal float MapWidth => Stacked ? TextWidth : Math.Clamp(TextWidth * .44f, 42, 148);
    internal float NameWidth => Stacked ? TextWidth : MathF.Max(32, TextWidth - MapWidth - 8);
    internal float MapX => Stacked ? 4 : NameWidth + 12;
    internal float MapOffset => Stacked ? TextHeight : 0;
}

/// <summary>One left press becomes either a release click or a drag, never both.</summary>
internal sealed class NativePressGesture(Func<long>? clock = null)
{
    private readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    private Vector2 origin;
    private bool pressed;
    private bool moved;
    private long started;
    private int holdMilliseconds;
    internal bool Held => pressed && now() - started >= holdMilliseconds;
    internal bool Dragging { get; private set; }
    internal void Begin(Vector2 pointer, int hold = 0)
    { origin = pointer; pressed = true; moved = Dragging = false; started = now(); holdMilliseconds = hold; }
    internal void Move(Vector2 pointer)
    {
        if (!pressed) return;
        moved |= Vector2.DistanceSquared(pointer, origin) >= 36;
        Dragging |= moved && Held;
    }
    internal bool Release(Vector2 pointer, bool inside, bool clickAfterHold = true)
    {
        if (!pressed) return false;
        Move(pointer);
        var click = inside && !moved && !Dragging && (clickAfterHold || !Held);
        pressed = false;
        return click;
    }
    internal void Cancel() { pressed = moved = Dragging = false; }
}

internal readonly record struct NativeMenuChoice(string Label, NativeTrainRequest Request);

internal static class NativeTrainMenus
{
    internal static IReadOnlyList<NativeMenuChoice> Row(uint world, string key) => [
        new("选择", new(NativeTrainAction.SelectOnly, world, key)),
        new("上移", new(NativeTrainAction.RowUp, world, key)),
        new("下移", new(NativeTrainAction.RowDown, world, key)),
        new("删除记录", new(NativeTrainAction.RemoveRow, world, key)),
    ];
    internal static IReadOnlyList<NativeMenuChoice> Map(uint world, string key) => [
        new("打开地图", new(NativeTrainAction.Map, world, key)),
        new("发送坐标", new(NativeTrainAction.Coordinates, world, key)),
    ];
    internal static IReadOnlyList<NativeMenuChoice> Tab(uint world, uint id, bool server) => server ? [
        new("选择", new(NativeTrainAction.World, id)),
        new("向左移动", new(NativeTrainAction.ShiftWorld, world, id.ToString())),
        new("向右移动", new(NativeTrainAction.ShiftWorld, world, id.ToString(), Value: true)),
        new("删除区服记录", new(NativeTrainAction.DeleteWorld, world, id.ToString())),
    ] : [
        new("选择", new(NativeTrainAction.Version, world, id.ToString())),
        new("向左移动", new(NativeTrainAction.ShiftVersion, world, id.ToString())),
        new("向右移动", new(NativeTrainAction.ShiftVersion, world, id.ToString(), Value: true)),
        new("清空此标签", new(NativeTrainAction.ClearVersion, world, id.ToString())),
    ];
}

internal static class NativeDragGeometry
{
    // KamiToolKit NodeBase.Bounds is local. Native mouse events are in screen pixels.
    internal static bool Contains(Vector2 pointer, Vector2 screenPosition, Vector2 localSize, float scale) =>
        pointer.X >= screenPosition.X && pointer.Y >= screenPosition.Y &&
        pointer.X <= screenPosition.X + localSize.X * scale && pointer.Y <= screenPosition.Y + localSize.Y * scale;
    internal static bool After(Vector2 pointer, Vector2 screenPosition, Vector2 localSize, float scale, bool vertical) =>
        vertical ? pointer.Y > screenPosition.Y + localSize.Y * scale / 2 : pointer.X > screenPosition.X + localSize.X * scale / 2;
    internal static int ScrollDirection(Vector2 pointer, Vector2 screenPosition, Vector2 localSize, float scale)
    {
        if (!Contains(pointer, screenPosition, localSize, scale)) return 0;
        if (pointer.Y < screenPosition.Y + 20 * scale) return -1;
        if (pointer.Y > screenPosition.Y + (localSize.Y - 20) * scale) return 1;
        return 0;
    }
}
