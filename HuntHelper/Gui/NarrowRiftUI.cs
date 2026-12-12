using Dalamud.Bindings.ImGui;
using HuntHelper.Managers;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace HuntHelper.Gui;

internal sealed class NarrowRiftUI(HuntRiftStore store, BearNarrowRiftClient client,
    Func<bool> macroBusy, Func<HuntRiftStop, bool, string> sendMacro,
    Func<string> getMacro, Action<string> saveMacro, Func<uint> currentWorld) : IDisposable
{
    private readonly TrainToolWindow window = new("S", "狭缝点位", "HHSTrainRift", 33);
    private readonly RiftQueueQueries queries = new(store, client);
    private HuntFinderWorldCatalog catalog = HuntFinderWorldCatalog.Empty;
    private string group = "";
    private bool showBatchProgress;
    private bool resetRouteScroll;
    private readonly HuntRowDragGesture<HuntRiftStop> routeDrag = new();
    private readonly List<HuntRiftStop> visible = new();
    private HuntRiftStop? selected;
    private string status = "";
    private string? macroDraft;

    internal void Toggle(uint currentWorld)
    {
        window.Toggle();
        if (!window.IsOpen) { queries.Close(); return; }
        queries.Open();
        var loaded = MapHelpers.GetImportableWorlds(currentWorld, out var chineseRegion);
        catalog = HuntFinderWorldCatalog.ForNarrowRift(loaded, chineseRegion);
        routeDrag.Cancel();
        showBatchProgress = false;
        status = catalog.Worlds.Count == 0
            ? (MapHelpers.WorldCatalogError.Length > 0 ? MapHelpers.WorldCatalogError : "等待国服服务器名单。")
            : "";
    }

    internal void Draw()
    {
        if (!window.IsOpen) return;
        queries.Tick(catalog.Worlds);
        window.Draw(DrawContents);
        if (!window.IsOpen) queries.Close();
    }

    private void DrawContents()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("范围");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6);
        if (ImGui.BeginCombo("##RiftGroup", group.Length == 0 ? "全区" : group))
        {
            DrawGroupOption("", "全区");
            foreach (var dataCenter in catalog.DataCenters)
                DrawGroupOption(dataCenter, dataCenter);
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (queries.BatchRunning)
        {
            if (ImGui.Button("停止获取")) queries.CancelBatch();
        }
        else
        {
            var targetWorlds = catalog.VisibleWorlds(group);
            ImGui.BeginDisabled(targetWorlds.Count == 0);
            if (ImGui.Button("获取点位"))
            {
                queries.RequestBatch(targetWorlds);
                showBatchProgress = true;
                status = "";
            }
            ImGui.EndDisabled();
        }
        if (queries.DirectoryStatus.Length != 0) ImGui.TextWrapped(queries.DirectoryStatus);
        if (showBatchProgress && queries.BatchProgress.Length != 0 && queries.BatchProgress != queries.DirectoryStatus)
            ImGui.TextWrapped(queries.BatchProgress);
        ImGui.Separator();
        DrawRoute();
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
        if (status.Length != 0) ImGui.TextUnformatted(status);
        ImGui.PopTextWrapPos();
    }

    private void DrawGroupOption(string value, string label)
    {
        if (!ImGui.Selectable(label, group == value) || group == value) return;
        queries.CancelBatch();
        group = value;
        showBatchProgress = false;
        resetRouteScroll = true;
        routeDrag.Cancel();
        status = "";
    }

    private void DrawRoute()
    {
        store.CopyEligibleStops(visible);
        if (group.Length != 0)
            visible.RemoveAll(s => catalog.CurrentGroup(s.WorldId) != group);
        routeDrag.Begin(group, visible);
        ImGui.TextUnformatted($"可踩车序（{visible.Count}）");
        if (visible.Count == 0)
        {
            ImGui.TextDisabled("所选范围暂无已核实的点位。");
            return;
        }
        ImGui.SameLine();
        ImGui.TextDisabled("长按行拖动排序");
        var lineHeight = ImGui.GetTextLineHeight();
        var rowHeight = lineHeight + 2 * ImGui.GetStyle().CellPadding.Y;
        var height = rowHeight * Math.Min(visible.Count, 6);
        if (ImGui.BeginTable("RiftRoute", 2, ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg, new Vector2(0, height)))
        {
            if (resetRouteScroll)
            {
                ImGui.SetScrollY(0);
                resetRouteScroll = false;
            }
            ImGui.TableSetupColumn("服线与坐标", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, PointButtonWidth());
            for (int i = 0; i < visible.Count; i++)
            {
                var stop = visible[i];
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight);
                ImGui.TableSetColumnIndex(0);
                // Reserve the row for scrolling without formatting every off-screen server and point.
                if (!ImGui.IsRectVisible(new Vector2(1, lineHeight))) continue;
                ImGui.PushID(stop.PointKey.ToString());
                if (routeDrag.Selectable(stop, $"{i + 1}. {stop.WorldName} · {LineLabel(stop.Instance)}   ({stop.X:0.0}, {stop.Y:0.0})",
                    selected?.PointKey == stop.PointKey))
                    selected = stop;
                if (!routeDrag.Dragging && ImGui.IsItemHovered())
                    ImGui.SetTooltip($"{queries.Summary(stop.Scope, DateTimeOffset.UtcNow)} · {stop.FetchedAt.ToLocalTime():MM-dd HH:mm} 获取");
                ImGui.TableSetColumnIndex(1);
                DrawPointButton(stop);
                ImGui.PopID();
            }
            if (routeDrag.FinishDrop(ImGui.GetFontSize() / 16f) is {} drop)
                Change(() => store.MoveTo(drop.Source, drop.Target, drop.After, visible));
            ImGui.EndTable();
        }
        var current = selected == null ? null : visible.Find(s => s.PointKey == selected.PointKey);
        ImGui.BeginDisabled(current == null);
        if (ImGui.Button("移除") && current != null) Change(() => store.Remove(current), () => selected = null);
        ImGui.EndDisabled();
    }

    private static string LineLabel(uint line) => line == 0 ? "无分线" : $"{line} 线";

    private static float PointButtonWidth() => ImGui.CalcTextSize("点位").X + 2 * ImGui.GetStyle().FramePadding.X;

    private void DrawPointButton(HuntRiftStop point)
    {
        ImGui.BeginDisabled(macroBusy() || !store.IsEligible(point));
        if (ImGui.SmallButton("点位"))
            status = sendMacro(point, true);
        ImGui.EndDisabled();
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) return;
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 30 * ImGui.GetFontSize());
        ImGui.TextUnformatted($"{point.WorldName} · {LineLabel(point.Instance)} · 天外天垓 ({point.X:0.0}, {point.Y:0.0})");
        var macro = getMacro();
        ImGui.TextUnformatted(HuntPointMacro.TryRenderNativeText(macro, point.AsMacroTarget(), "S", currentWorld(), out var text)
            ? text : macro);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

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

    public void Dispose() => queries.Dispose();
}
