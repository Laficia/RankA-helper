using Dalamud.Bindings.ImGui;
using HuntHelper.Managers;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Scope = (uint WorldId, string WorldName, uint Instance);

namespace HuntHelper.Gui;

internal sealed class NarrowRiftUI(HuntRiftStore store, BearNarrowRiftClient client,
    Func<bool> macroBusy, Func<HuntRiftStop, string> sendMacro,
    Func<string> getMacro, Action<string> saveMacro) : IDisposable
{
    private readonly TrainToolWindow window = new("S", "狭缝点位", "HHSTrainRift", 33);
    private readonly RiftQueueQueries queries = new(store, client);
    private IReadOnlyList<HuntTrainWorld> worlds = [];
    private IReadOnlyList<Scope>? lastScopes;
    private IReadOnlyList<HuntTrainWorld> openWorlds = [];
    private HuntTrainWorld? world;
    private uint preferredId;
    private uint instance;
    private HuntRiftStop? selected;
    private string status = "";
    private string? macroDraft;

    internal void Toggle(uint displayedWorld, uint currentWorld)
    {
        window.Toggle();
        if (!window.IsOpen) { queries.Close(); return; }
        queries.Open();
        var loaded = MapHelpers.GetImportableWorlds(currentWorld, out var chineseRegion);
        worlds = chineseRegion ? loaded : [];
        preferredId = worlds.Any(w => w.WorldID == displayedWorld) ? displayedWorld : currentWorld;
        lastScopes = null;
        SelectWorld(null);
        if (worlds.Count == 0)
            status = MapHelpers.WorldCatalogError.Length > 0 ? MapHelpers.WorldCatalogError : "等待国服服务器名单。";
    }

    internal void Draw()
    {
        if (!window.IsOpen) return;
        queries.Tick(worlds);
        if (!ReferenceEquals(lastScopes, queries.OpenScopes))
        {
            lastScopes = queries.OpenScopes;
            var openKeys = lastScopes.Select(s => (s.WorldId, s.WorldName)).ToHashSet();
            openWorlds = worlds.Where(w => openKeys.Contains((w.WorldID, w.WorldName))).ToArray();
            var next = openWorlds.FirstOrDefault(w => world != null && w.WorldID == world.WorldID && w.WorldName == world.WorldName) ??
                       openWorlds.FirstOrDefault(w => w.WorldID == preferredId) ?? openWorlds.FirstOrDefault();
            if (next != world || next != null && !lastScopes.Contains((next.WorldID, next.WorldName, instance)))
                SelectWorld(next);
        }
        window.Draw(DrawContents);
        if (!window.IsOpen) queries.Close();
    }

    private void DrawContents()
    {
        var buttonHeight = ImGui.GetFrameHeightWithSpacing();
        if (ImGui.Button("刷新触发期")) queries.RefreshDirectory();
        ImGui.SameLine();
        ImGui.TextWrapped(queries.DirectoryStatus);
        ImGui.BeginDisabled(openWorlds.Count == 0);
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6);
        if (ImGui.BeginCombo("##RiftWorld", world?.WorldName ?? "暂无开放服"))
        {
            foreach (var choice in openWorlds)
            {
                if (ImGui.Selectable(choice.WorldName, choice.WorldID == world?.WorldID))
                    SelectWorld(choice);
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 5);
        if (ImGui.BeginCombo("##RiftInstance", world == null ? "—" : LineLabel(instance)))
        {
            foreach (var scope in queries.OpenScopes)
            {
                if (world == null || scope.WorldId != world.WorldID || scope.WorldName != world.WorldName) continue;
                var line = scope.Instance;
                if (ImGui.Selectable(LineLabel(line), instance == line) && instance != line)
                {
                    instance = line;
                    status = "";
                }
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(world == null);
        if (ImGui.Button("从熊站获取") && world is { } target)
        {
            queries.Request((target.WorldID, target.WorldName, instance));
            status = "";
        }
        ImGui.EndDisabled();
        ImGui.Separator();

        HuntRiftStop[] cached = world == null ? [] : queries.Candidates((world.WorldID, world.WorldName, instance));
        ImGui.TextUnformatted("天外天垓 · 熊站候选");
        if (world != null)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(queries.Summary((world.WorldID, world.WorldName, instance), DateTimeOffset.UtcNow));
        }
        if (cached is { Length: > 0 })
        {
            if (ImGui.BeginChild("RiftCandidates", new Vector2(0, buttonHeight * Math.Min(4, cached.Length) + ImGui.GetStyle().WindowPadding.Y * 2), true))
            {
                for (int i = 0; i < cached.Length; i++)
                {
                    var point = cached[i];
                    bool exists = store.Contains(point);
                    ImGui.PushID(i);
                    ImGui.BeginDisabled(exists);
                    if (ImGui.SmallButton(exists ? "已预存" : "预存") && store.IsEligible(point))
                        Change(() => store.TryAdd(point), () => selected = point);
                    ImGui.EndDisabled();
                    ImGui.SameLine();
                    ImGui.TextUnformatted($"({point.X:0.0}, {point.Y:0.0})");
                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
        }
        else
            ImGui.TextDisabled("暂无已核实的触发期候选点。");

        ImGui.Separator();
        var visible = store.Stops;
        ImGui.TextUnformatted($"可踩车序（{visible.Count}）");
        if (visible.Count == 0) ImGui.TextDisabled("仅显示已核实的本轮预存点位。");
        else
        {
            var height = ImGui.GetTextLineHeightWithSpacing() * Math.Min(visible.Count, 6) + 2 * ImGui.GetStyle().WindowPadding.Y;
            if (ImGui.BeginChild("RiftRoute", new Vector2(0, height), true))
            {
                for (int i = 0; i < visible.Count; i++)
                {
                    var stop = visible[i];
                    if (ImGui.Selectable($"{i + 1}. {stop.WorldName} · {LineLabel(stop.Instance)}   ({stop.X:0.0}, {stop.Y:0.0})", selected?.PointKey == stop.PointKey))
                        selected = stop;
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip($"熊站候选 · 取自 {stop.FetchedAt.ToLocalTime():MM-dd HH:mm}");
                }
            }
            ImGui.EndChild();
            var current = selected == null ? null : visible.FirstOrDefault(s => s.PointKey == selected.PointKey);
            ImGui.BeginDisabled(current == null || macroBusy());
            if (ImGui.Button("发送踩点宏") && current != null && store.Contains(current) && store.IsEligible(current))
                status = sendMacro(current);
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.BeginTooltip();
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 28 * ImGui.GetFontSize());
                ImGui.TextUnformatted(getMacro());
                ImGui.PopTextWrapPos();
                ImGui.EndTooltip();
            }
            ImGui.SameLine();
            ImGui.BeginDisabled(current == null || current == visible[0]);
            if (ImGui.Button("上移") && current != null) Change(() => store.Move(current, -1));
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(current == null || current == visible[^1]);
            if (ImGui.Button("下移") && current != null) Change(() => store.Move(current, 1));
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(current == null);
            if (ImGui.Button("移除") && current != null) Change(() => store.Remove(current), () => selected = null);
            ImGui.EndDisabled();
        }
        if (ImGui.CollapsingHeader("踩点宏"))
        {
            var draft = macroDraft ?? getMacro();
            if (ImGui.InputTextMultiline("##RiftMacro", ref draft, 6000, new Vector2(-1, ImGui.GetTextLineHeight() * 4)))
                macroDraft = draft;
            ImGui.BeginDisabled(macroDraft == null || string.IsNullOrWhiteSpace(macroDraft));
            if (ImGui.Button("保存踩点宏") && macroDraft is { } text)
            {
                try { saveMacro(text); macroDraft = null; status = "已保存踩点宏。"; }
                catch (Exception ex) { status = $"宏保存失败：{ex.Message}"; }
            }
            ImGui.EndDisabled();
        }
        ImGui.PushTextWrapPos(0);
        if (queries.Status.Length != 0) ImGui.TextUnformatted(queries.Status);
        if (status.Length != 0) ImGui.TextUnformatted(status);
        ImGui.PopTextWrapPos();
    }

    private static string LineLabel(uint line) => line == 0 ? "无分线" : $"{line} 线";

    private void Change(Func<bool> action, Action? onChanged = null)
    {
        try
        {
            if (action()) onChanged?.Invoke();
            status = "";
        }
        catch (Exception ex)
        {
            status = $"车序保存失败：{ex.Message}";
        }
    }

    private void SelectWorld(HuntTrainWorld? next)
    {
        instance = next == null ? 0 : queries.OpenScopes.First(s => s.WorldId == next.WorldID && s.WorldName == next.WorldName).Instance;
        world = next;
        status = "";
    }

    public void Dispose() => queries.Dispose();
}
