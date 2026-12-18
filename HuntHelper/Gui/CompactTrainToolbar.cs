using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui.Native;
using HuntHelper.Utilities;

namespace HuntHelper.Gui;

internal sealed class CompactTrainToolbar
{
    private static readonly uint[] DefaultOrder =
    [
        (uint)NativeTrainAction.ClearDead, (uint)NativeTrainAction.Revive, (uint)NativeTrainAction.Backups, (uint)NativeTrainAction.ToggleHuntMap,
        (uint)NativeTrainAction.Clear, (uint)NativeTrainAction.Export, (uint)NativeTrainAction.Import, (uint)NativeTrainAction.Recording,
    ];
    private static readonly uint[] PreviousDefault = [.. DefaultOrder[..4], DefaultOrder[^1], .. DefaultOrder[4..^1]];
    private const float CompactButtonHeight = 24;
    private const float CompactButtonWidth = 30;
    private const float RelaxedButtonHeight = 28;
    private const float RelaxedButtonWidth = 34;
    private readonly TabDragGesture drag = new(grabOnHold: true);
    private readonly List<(uint Id, Vector2 Min, Vector2 Max)> bounds = new(DefaultOrder.Length);
    private bool checkedOrder;

    private static float ButtonHeightFor(bool compact) => compact ? CompactButtonHeight : RelaxedButtonHeight;
    private static float ButtonWidthFor(bool compact) => compact ? CompactButtonWidth : RelaxedButtonWidth;

    private static bool FitsSingleRow(float scale, bool compact) =>
        ImGui.GetContentRegionAvail().X >= 8 * (ButtonWidthFor(compact) * scale + ImGui.GetStyle().ItemSpacing.X);

    public static float Height(float scale, bool compact = true)
    {
        var rows = FitsSingleRow(scale, compact) ? 1 : 2;
        return rows * ButtonHeightFor(compact) * scale + (rows + 2) * ImGui.GetStyle().ItemSpacing.Y + 2;
    }

    public NativeTrainAction? Draw(List<uint> order, float scale, Func<NativeTrainAction, Vector2, bool> drawButton, out bool reordered, bool compact = true)
    {
        if (ImGui.IsKeyPressed(ImGuiKey.Escape)) drag.Cancel();
        var backupIndex = order.IndexOf((uint)NativeTrainAction.Backups);
        bool addMapToSavedOrder = backupIndex >= 0 && !order.Contains((uint)NativeTrainAction.ToggleHuntMap);
        if (addMapToSavedOrder) order.Insert(backupIndex + 1, (uint)NativeTrainAction.ToggleHuntMap);
        // Preserve custom orders. Move recording to the far right only for the old factory layout.
        bool migrateDefault = !checkedOrder && order.SequenceEqual(PreviousDefault);
        checkedOrder = true;
        if (migrateDefault) order.Clear();
        WorldTabOrder.SynchronizeUnique(order, DefaultOrder);
        bounds.Clear();
        var single = FitsSingleRow(scale, compact);
        var available = ImGui.GetContentRegionAvail().X;
        var right = ImGui.GetCursorPosX() + available;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var width = Math.Min(ButtonWidthFor(compact) * scale, MathF.Floor(available / (single ? 8 : 4) - spacing));
        var size = new Vector2(width, ButtonHeightFor(compact) * scale);
        NativeTrainAction? clicked = null;

        for (int index = 0; index < order.Count; index++)
        {
            if (index > 0 && (single || index != 4)) ImGui.SameLine();
            if (index == 4) ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), right - 4 * size.X - 3 * spacing));
            var id = order[index];
            var action = (NativeTrainAction)id;
            var activated = drawButton(action, size);
            drag.RegisterItem(id);
            bounds.Add((id, ImGui.GetItemRectMin(), ImGui.GetItemRectMax()));
            if (activated && !drag.SuppressClick) clicked = action;
        }

        reordered = drag.Finish(order, bounds, scale) || addMapToSavedOrder || migrateDefault;
        return clicked;
    }

    public void Cancel()
    {
        drag.Cancel();
        drag.EndFrame();
    }
}
