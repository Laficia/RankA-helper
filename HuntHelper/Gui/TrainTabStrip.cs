using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Utilities;

namespace HuntHelper.Gui;

internal sealed class TrainTabStrip<T>(Func<T, uint> keyOf, Func<T, string> labelOf)
{
    private readonly Dictionary<uint, T> byId = new();
    private readonly List<uint> keys = new();
    internal readonly List<(uint Id, T Item, string Label, float Width)> Tabs = new();

    public bool Synchronize(IReadOnlyList<T> items, List<uint> order)
    {
        byId.Clear();
        keys.Clear();
        Tabs.Clear();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var key = keyOf(item);
            byId.Add(key, item);
            keys.Add(key);
        }
        return WorldTabOrder.SynchronizeUnique(order, keys);
    }

    public bool Begin(string id, List<uint> order, float scale, out float buttonHeight, bool pill = false)
    {
        var scrollbar = 8 * scale;
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(pill ? 10 : 7, 3) * scale);
        // Draw calls clamp the radius to half the button height, so a large value yields a capsule.
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, (pill ? 16 : 4) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, scrollbar);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);

        var gap = ImGui.GetStyle().ItemSpacing.X;
        var totalWidth = -gap;
        // Snapshot the draw order before a context menu can move a tab. Measure once at the current scale.
        var padding = 2 * ImGui.GetStyle().FramePadding.X;
        foreach (var key in order)
        {
            var item = byId[key];
            var label = labelOf(item);
            var width = MathF.Ceiling(ImGui.CalcTextSize(label, hideTextAfterDoubleHash: true).X + padding);
            totalWidth += width + gap;
            Tabs.Add((key, item, label, width));
        }
        var overflow = totalWidth > MathF.Floor(ImGui.GetContentRegionAvail().X);
        buttonHeight = MathF.Ceiling(Math.Max(22 * scale, ImGui.GetFrameHeight()));
        var height = buttonHeight + (overflow ? scrollbar + 3 * scale : 0);
        var flags = overflow ? ImGuiWindowFlags.HorizontalScrollbar : ImGuiWindowFlags.NoScrollbar;
        var visible = ImGui.BeginChild(id, new Vector2(0, height), false, flags);
        if (!overflow && ImGui.GetScrollX() != 0) ImGui.SetScrollX(0);
        return visible;
    }

    public void End()
    {
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
    }
}
