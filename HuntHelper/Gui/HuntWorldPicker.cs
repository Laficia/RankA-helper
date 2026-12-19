using Dalamud.Bindings.ImGui;
using HuntHelper.Gui.Native;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui;

/// <summary>Shared production/test view; selections append in click order across DC filters.</summary>
internal sealed class HuntWorldPicker(bool recording = false)
{
    private string? _dataCenter;
    internal string DataCenter { get => _dataCenter ?? string.Empty; set => _dataCenter = value; }
    internal (Vector2 Min, Vector2 Max) ComboBounds { get; private set; }
    internal readonly Dictionary<string, (Vector2 Min, Vector2 Max)> GroupBounds = new();
    internal readonly Dictionary<uint, (Vector2 Min, Vector2 Max)> WorldBounds = new();
    internal IReadOnlyList<HuntTrainWorld> VisibleWorlds { get; private set; } = Array.Empty<HuntTrainWorld>();

    private void UpdateDataCenter(HuntFinderWorldCatalog catalog, uint current)
    {
        if (catalog.Worlds.Count == 0) return;
        _dataCenter ??= catalog.CurrentGroup(current);
        if (_dataCenter.Length > 0 && !catalog.DataCenters.Contains(_dataCenter)) _dataCenter = string.Empty;
    }

    internal void AddNativeRows(List<NativeFormRow> rows, HuntFinderWorldCatalog catalog, uint current, List<uint> order, bool enabled)
    {
        UpdateDataCenter(catalog, current);
        var groups = new List<NativeFormChoice> { new("", "全部大区") };
        groups.AddRange(catalog.DataCenters.Select(name => new NativeFormChoice(name, name)));
        rows.Add(new(recording ? "record-dc" : "dc", "大区", NativeFormKind.Choice, DataCenter, enabled, groups));

        var servers = new List<NativeFormChoice>();
        foreach (var world in catalog.VisibleWorlds(DataCenter))
        {
            var index = order.IndexOf(world.WorldID);
            var label = index >= 0 ? $"{index + 1}. {world.WorldName}" : world.WorldName;
            servers.Add(new(world.WorldID.ToString(), label, index >= 0));
        }
        rows.Add(new(recording ? "record-world" : "world", "服务器", NativeFormKind.CheckList, Enabled: enabled, Choices: servers));
        if (servers.Count == 0 && catalog.Worlds.Count > 0)
            rows.Add(new("world-empty", "该大区暂无可选服务器", NativeFormKind.Label));
        var queue = order.Select(id => catalog.Find(id)?.WorldName ?? $"区服{id}");
        rows.Add(new(recording ? "record-queue" : "queue", (recording ? "录制范围：" : "执行顺序：") +
            (order.Count == 0 ? "请勾选服务器" : string.Join(recording ? "、" : " → ", queue)), NativeFormKind.Label, WrapLabel: recording));
    }

    /// <summary>Draws DC combo + bordered server list box inside a split column (no redundant header/footer).</summary>
    internal bool DrawCompactBox(HuntFinderWorldCatalog catalog, uint current, List<uint> order, float boxHeight, float scale, int maxColumns = 1)
    {
        var changed = false;
        UpdateDataCenter(catalog, current);
        var groups = catalog.DataCenters;
        GroupBounds.Clear(); WorldBounds.Clear();
        ImGui.SetNextItemWidth(-1);
        var preview = $"{(DataCenter.Length == 0 ? "全部大区" : DataCenter)}（{catalog.VisibleWorlds(DataCenter).Count}服）";
        if (ImGui.BeginCombo("##FinderDataCenter", preview))
        {
            if (ImGui.Selectable($"全部大区（{catalog.Worlds.Count}服）", DataCenter.Length == 0)) DataCenter = string.Empty;
            GroupBounds[""] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            foreach (var group in groups)
            {
                if (ImGui.Selectable($"{group}（{catalog.VisibleWorlds(group).Count}服）", DataCenter == group)) DataCenter = group;
                GroupBounds[group] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            }
            ImGui.EndCombo();
        }
        ComboBounds = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        VisibleWorlds = catalog.VisibleWorlds(DataCenter);

        if (ImGui.BeginChild("FinderWorlds", new Vector2(0, boxHeight), true))
        {
            if (VisibleWorlds.Count == 0)
                ImGui.TextWrapped(catalog.Worlds.Count == 0 ? "服务器名单暂未加载，请稍后刷新" : "该大区暂无可选服务器");
            else
            {
                var columns = maxColumns > 1 && ImGui.GetContentRegionAvail().X >= 320 * scale ? 2 : 1;
                if (ImGui.BeginTable("WorldChoices", columns, ImGuiTableFlags.SizingStretchSame))
                {
                    foreach (var world in VisibleWorlds)
                    {
                        ImGui.TableNextColumn();
                        var index = order.IndexOf(world.WorldID); var selected = index >= 0;
                        if (ImGui.Checkbox($"{(selected ? (index + 1) + ". " : "")}{world.WorldName}###FinderWorld{world.WorldID}", ref selected))
                        { if (selected) order.Add(world.WorldID); else order.Remove(world.WorldID); changed = true; }
                        WorldBounds[world.WorldID] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
                    }
                    ImGui.EndTable();
                }
            }
        }
        ImGui.EndChild();
        return changed;
    }

    internal void DrawQueueSummary(HuntFinderWorldCatalog catalog, List<uint> order)
    {
        var prefix = recording ? $"已选范围（{order.Count}服）：" : $"执行顺序（{order.Count}服）：";
        var names = order.Select((id, i) => recording
            ? (catalog.Find(id)?.WorldName ?? $"区服{id}")
            : $"{i + 1}.{catalog.Find(id)?.WorldName ?? $"区服{id}"}");
        var body = order.Count == 0 ? (recording ? "请勾选服务器" : "请按执行先后勾选服务器") : string.Join(recording ? "、" : " → ", names);
        ImGui.TextDisabled(prefix);
        ImGui.SameLine(0, 2);
        ImGui.TextWrapped(body);
    }

    public bool Draw(HuntFinderWorldCatalog catalog, uint current, List<uint> order, float scale = 1)
    {
        var changed = false;
        UpdateDataCenter(catalog, current);
        var groups = catalog.DataCenters;
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("大区"); ImGui.SameLine();
        var clearLabel = "清空";
        var clearW = MathF.Ceiling(ImGui.CalcTextSize(clearLabel).X + 16 * scale);
        var comboW = Math.Clamp(ImGui.GetContentRegionAvail().X - clearW - 6 * scale, 120 * scale, 280 * scale);
        ImGui.SetNextItemWidth(comboW);
        GroupBounds.Clear(); WorldBounds.Clear();
        var preview = $"{(DataCenter.Length == 0 ? "全部大区" : DataCenter)}（{catalog.VisibleWorlds(DataCenter).Count}服）";
        if (ImGui.BeginCombo("##FinderDataCenter", preview))
        {
            if (ImGui.Selectable($"全部大区（{catalog.Worlds.Count}服）", DataCenter.Length == 0)) DataCenter = string.Empty;
            GroupBounds[""] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            foreach (var group in groups)
            {
                if (ImGui.Selectable($"{group}（{catalog.VisibleWorlds(group).Count}服）", DataCenter == group)) DataCenter = group;
                GroupBounds[group] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            }
            ImGui.EndCombo();
        }
        ComboBounds = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        ImGui.SameLine();
        if (new TrainTheme(TrainButtonTone.Ghost).Button($"{clearLabel}##ClearPickerWorlds", new Vector2(clearW, 0)))
        {
            order.Clear();
            changed = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("清空已选服务器");

        VisibleWorlds = catalog.VisibleWorlds(DataCenter);
        if (VisibleWorlds.Count == 0) ImGui.TextWrapped(catalog.Worlds.Count == 0 ? "服务器名单暂未加载，请稍后刷新" : "该大区暂无可选服务器");
        else
        {
            var columns = ImGui.GetContentRegionAvail().X >= 340 * scale ? 2 : 1;
            var rows = (VisibleWorlds.Count + columns - 1) / columns;
            var height = Math.Clamp(rows * ImGui.GetFrameHeightWithSpacing() + 10 * scale, 84 * scale, 176 * scale);
            if (ImGui.BeginChild("FinderWorlds", new(0, height), true))
            {
                if (ImGui.BeginTable("WorldChoices", columns, ImGuiTableFlags.SizingStretchSame))
                {
                    foreach (var world in VisibleWorlds)
                    {
                        ImGui.TableNextColumn();
                        var index = order.IndexOf(world.WorldID); var selected = index >= 0;
                        if (ImGui.Checkbox($"{(selected ? (index + 1) + ". " : "")}{world.WorldName}###FinderWorld{world.WorldID}", ref selected))
                        { if (selected) order.Add(world.WorldID); else order.Remove(world.WorldID); changed = true; }
                        WorldBounds[world.WorldID] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
                    }
                    ImGui.EndTable();
                }
            }
            ImGui.EndChild();
        }
        DrawQueueSummary(catalog, order);
        return changed;
    }
}
