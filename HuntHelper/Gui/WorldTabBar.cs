using Dalamud.Bindings.ImGui;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System.Collections.Generic;
using System;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui;

public readonly record struct WorldTabAction(uint? Selected, uint? Deleted, bool OrderChanged);
internal readonly record struct WorldTabBounds(uint WorldId, Vector2 Min, Vector2 Max, bool Hovered);

/// <summary>A server tab strip whose visible order is always the saved order.</summary>
public sealed class WorldTabBar
{
    private readonly TabDragGesture _drag = new();
    // The label only reserves room: the name is drawn at the left and the count inside a badge at the right.
    private readonly TrainTabStrip<HuntTrainWorld> _strip = new(w => w.WorldID, w => $"{w.WorldName}    {w.Count}");
    private readonly List<WorldTabBounds> _bounds = new();
    internal IReadOnlyList<WorldTabBounds> VisibleTabs => _bounds;

    public WorldTabAction Draw(IReadOnlyList<HuntTrainWorld> worlds, uint selected, List<uint> order, float scale = 1, bool compact = true)
    {
        uint? selection = null;
        uint? deletion = null;
        var changed = _strip.Synchronize(worlds, order);
        _bounds.Clear();
        if (worlds.Count == 0) { _drag.EndFrame(); return new(null, null, changed); }

        // Buttons avoid the native tab bar's cached display order. No drag/drop payload
        // is used, so ImGui cannot add its yellow drop target or floating preview.
        uint? focus = selected is 0 or uint.MaxValue ? null : selected;
        if (_strip.Begin("HuntTrainServerTabs", order, scale, out var height, pill: true, compact: compact, focusKey: focus))
        {
            var accent = new TrainTheme(TrainButtonTone.Accent);
            var neutral = new TrainTheme(TrainButtonTone.Ghost);
            foreach (var (worldId, world, _, width) in _strip.Tabs)
            {
                if (_bounds.Count != 0) ImGui.SameLine();
                var theme = worldId == selected ? accent : neutral;
                var clicked = theme.Button($"###Server{worldId}", new(width, height));
                var min = ImGui.GetItemRectMin();
                var max = ImGui.GetItemRectMax();
                DrawCountLabel(world.WorldName, world.Count, min, max, theme.LabelColor, scale);
                _bounds.Add(new(worldId, min, max, ImGui.IsMouseHoveringRect(min, max)));
                _drag.RegisterItem(worldId);
                if (clicked && !_drag.Dragging) selection = worldId;

                if (ImGui.BeginPopupContextItem($"ServerMenu{worldId}"))
                {
                    var index = order.IndexOf(worldId);
                    if (ImGui.MenuItem("选择")) selection = worldId;
                    if (ImGui.MenuItem("向左移动", enabled: index > 0)) changed |= WorldTabOrder.MoveBy(order, worldId, -1);
                    if (ImGui.MenuItem("向右移动", enabled: index + 1 < order.Count)) changed |= WorldTabOrder.MoveBy(order, worldId, 1);
                    ImGui.Separator();
                    if (ImGui.MenuItem("删除该服记录及标签")) deletion = worldId;
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("删除当前所在服务器时会暂停录制；重新开始录制可再次扫描附近 A 怪。");
                    ImGui.EndPopup();
                }
            }

            if (_drag.Dragging) changed |= _drag.Finish(order, _bounds.Select(b => (b.WorldId, b.Min, b.Max)), scale);
        }
        _strip.End();
        _drag.EndFrame();
        return new(selection, deletion, changed);
    }

    /// <summary>Draws "name [count]" inside a capsule button; the count sits in a darker rounded badge.</summary>
    internal static void DrawCountLabel(string name, int count, Vector2 min, Vector2 max, uint color, float scale)
    {
        var draw = ImGui.GetWindowDrawList();
        var line = ImGui.GetTextLineHeight();
        var y = min.Y + MathF.Floor((max.Y - min.Y - line) / 2);
        var number = count.ToString();
        var numberWidth = ImGui.CalcTextSize(number).X;
        var badgeMax = new Vector2(max.X - 4 * scale, max.Y - 3 * scale);
        var badgeMin = new Vector2(badgeMax.X - numberWidth - 10 * scale, min.Y + 3 * scale);
        draw.PushClipRect(min, max, true);
        draw.AddText(new(min.X + ImGui.GetStyle().FramePadding.X, y), color, name);
        draw.AddRectFilled(badgeMin, badgeMax, ImGui.GetColorU32(new Vector4(0, 0, 0, .26f)), (badgeMax.Y - badgeMin.Y) / 2);
        draw.AddText(new(badgeMin.X + 5 * scale, y), color, number);
        draw.PopClipRect();
    }
}
