using Dalamud.Bindings.ImGui;
using HuntHelper.Utilities;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui;

internal readonly record struct TrainVersionTabBounds(int? Version, string Label, Vector2 Min, Vector2 Max);
public readonly record struct TrainVersionTabAction(bool Changed, int? Version, bool OrderChanged = false, int? ClearVersion = null);

public sealed class TrainVersionTabBar
{
    private readonly List<TrainVersionTabBounds> _bounds = new();
    private readonly List<uint> _defaultOrder = new();
    private readonly TabDragGesture _drag = new();
    private readonly TrainTabStrip<TrainVersionGroup> _strip = new(g => Key(g.Version), g => g.DisplayLabel);
    private static uint Key(int? version) => version.HasValue ? (uint)version.Value : uint.MaxValue;
    internal IReadOnlyList<TrainVersionTabBounds> VisibleTabs => _bounds;

    public TrainVersionTabAction Draw(IReadOnlyList<TrainVersionGroup> groups, int? selected, float scale = 1, List<uint>? order = null, bool compact = true)
    {
        _bounds.Clear();
        var result = new TrainVersionTabAction(false, selected);
        order ??= _defaultOrder;
        var orderChanged = _strip.Synchronize(groups, order);
        if (groups.Count == 0) { _drag.EndFrame(); return result with { OrderChanged = orderChanged }; }
        if (_strip.Begin("TrainVersionTabs", order, scale, out var height, compact: compact, focusKey: Key(selected)))
        {
            var underline = ImGui.GetColorU32(ImGuiCol.ButtonHovered);
            foreach (var (id, group, label, width) in _strip.Tabs)
            {
                if (_bounds.Count > 0) ImGui.SameLine();
                var current = group.Version == selected;
                var clicked = TrainTheme.Tab(current).Button($"{label}###Version{group.Version?.ToString() ?? "All"}", new(width, height));
                if (current)
                {
                    var min = ImGui.GetItemRectMin();
                    var max = ImGui.GetItemRectMax();
                    var y = max.Y - scale;
                    ImGui.GetWindowDrawList().AddLine(new(min.X + 3 * scale, y), new(max.X - 3 * scale, y), underline, 2 * scale);
                }
                _drag.RegisterItem(id);
                if (clicked && !_drag.Dragging)
                    result = new TrainVersionTabAction(true, group.Version);
                _bounds.Add(new(group.Version, group.Label, ImGui.GetItemRectMin(), ImGui.GetItemRectMax()));
                if (ImGui.BeginPopupContextItem($"VersionMenu{id}"))
                {
                    var index = order.IndexOf(id);
                    if (ImGui.MenuItem("选择")) result = new(true, group.Version);
                    if (ImGui.MenuItem("向左移动", enabled: index > 0)) orderChanged |= WorldTabOrder.MoveBy(order, id, -1);
                    if (ImGui.MenuItem("向右移动", enabled: index + 1 < order.Count)) orderChanged |= WorldTabOrder.MoveBy(order, id, 1);
                    if (group.Version.HasValue)
                    {
                        ImGui.Separator();
                        if (ImGui.MenuItem("清空此标签", enabled: group.Count > 0)) result = result with { ClearVersion = group.Version };
                    }
                    ImGui.EndPopup();
                }
            }
            if (_drag.Dragging) orderChanged |= _drag.Finish(order, _bounds.Select(b => (Key(b.Version), b.Min, b.Max)), scale);
        }
        _strip.End();
        _drag.EndFrame();
        return result with { OrderChanged = orderChanged };
    }
}
