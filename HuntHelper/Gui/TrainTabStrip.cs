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
    private uint? lastFocusKey;
    private uint? pendingScrollKey;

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

    public bool Begin(string id, List<uint> order, float scale, out float buttonHeight, bool pill = false, bool compact = true, uint? focusKey = null)
    {
        var scrollbar = 8 * scale;
        var padX = (pill ? (compact ? 10 : 12) : (compact ? 7 : 9)) * scale;
        var padY = (compact ? 3 : 4) * scale;
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(padX, padY));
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
        var availWidth = MathF.Floor(ImGui.GetContentRegionAvail().X);
        var overflow = totalWidth > availWidth;
        buttonHeight = MathF.Ceiling(Math.Max((compact ? 22 : 26) * scale, ImGui.GetFrameHeight()));
        var height = buttonHeight + (overflow ? scrollbar + 3 * scale : 0);
        var flags = overflow ? ImGuiWindowFlags.HorizontalScrollbar | ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.NoScrollbar;
        var visible = ImGui.BeginChild(id, new Vector2(0, height), false, flags);
        if (!overflow)
        {
            if (ImGui.GetScrollX() != 0) ImGui.SetScrollX(0);
            if (focusKey != lastFocusKey) { lastFocusKey = focusKey; pendingScrollKey = null; }
            return visible;
        }

        if (focusKey != lastFocusKey)
        {
            lastFocusKey = focusKey;
            pendingScrollKey = focusKey;
        }
        if (visible)
        {
            // Mouse wheel scrolls overflowing tab strips horizontally so clipped worlds stay reachable.
            var wheel = ImGui.GetIO().MouseWheel;
            if (wheel != 0 && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows))
            {
                var maxScroll = MathF.Max(0, totalWidth - availWidth);
                ImGui.SetScrollX(Math.Clamp(ImGui.GetScrollX() - wheel * 42 * scale, 0, maxScroll));
                pendingScrollKey = null;
            }
            if (pendingScrollKey is { } target)
            {
                float x = 0;
                foreach (var (key, _, _, width) in Tabs)
                {
                    if (key == target)
                    {
                        var scrollX = ImGui.GetScrollX();
                        var margin = 8 * scale;
                        var maxScroll = MathF.Max(0, totalWidth - availWidth);
                        if (x < scrollX)
                            ImGui.SetScrollX(Math.Clamp(x - margin, 0, maxScroll));
                        else if (x + width > scrollX + availWidth)
                            ImGui.SetScrollX(Math.Clamp(x + width - availWidth + margin, 0, maxScroll));
                        break;
                    }
                    x += width + gap;
                }
                pendingScrollKey = null;
            }
        }
        return visible;
    }

    public void End()
    {
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
    }
}
