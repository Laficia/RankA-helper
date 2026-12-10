using Dalamud.Bindings.ImGui;
using HuntHelper.Managers;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Scope = (uint WorldId, string WorldName, uint Instance);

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
    private bool resetCandidateScroll;
    private IReadOnlyList<Scope>? lastScopes;
    private IReadOnlyList<Scope> visibleScopes = [];
    private readonly List<HuntRiftStop> candidates = [];
    private HuntRiftStop? selected;
    private string status = "";
    private string? macroDraft;

    internal void Toggle(uint currentWorld)
    {
        window.Toggle();
        if (!window.IsOpen) { queries.Close(); return; }
        queries.Open();
        var loaded = MapHelpers.GetImportableWorlds(currentWorld, out var chineseRegion);
        catalog = chineseRegion ? new(loaded, true) : HuntFinderWorldCatalog.Empty;
        lastScopes = null;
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
        if (showBatchProgress && queries.BatchProgress.Length != 0) ImGui.TextWrapped(queries.BatchProgress);
        else if (queries.DirectoryStatus.Length != 0) ImGui.TextWrapped($"全区计时：{queries.DirectoryStatus}");
        ImGui.Separator();
        DrawCandidates();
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
                    ImGui.PushID(stop.PointKey.ToString());
                    float labelWidth = Math.Max(1, ImGui.GetContentRegionAvail().X - PointButtonWidth() - ImGui.GetStyle().ItemSpacing.X);
                    if (ImGui.Selectable($"{i + 1}. {stop.WorldName} · {LineLabel(stop.Instance)}   ({stop.X:0.0}, {stop.Y:0.0})",
                        selected?.PointKey == stop.PointKey, ImGuiSelectableFlags.None, new Vector2(labelWidth, 0)))
                        selected = stop;
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip($"熊站候选 · 取自 {stop.FetchedAt.ToLocalTime():MM-dd HH:mm}");
                    DrawPointButton(stop, requireSaved: true);
                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
            var current = selected == null ? null : visible.FirstOrDefault(s => s.PointKey == selected.PointKey);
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
        if (status.Length != 0) ImGui.TextUnformatted(status);
        ImGui.PopTextWrapPos();
    }

    private void DrawGroupOption(string value, string label)
    {
        if (!ImGui.Selectable(label, group == value) || group == value) return;
        queries.CancelBatch();
        group = value;
        showBatchProgress = false;
        resetCandidateScroll = true;
        lastScopes = null;
        status = "";
    }

    private void DrawCandidates()
    {
        if (!ReferenceEquals(lastScopes, queries.OpenScopes))
        {
            lastScopes = queries.OpenScopes;
            var targetWorlds = catalog.VisibleWorlds(group).Select(w => (w.WorldID, w.WorldName)).ToHashSet();
            visibleScopes = lastScopes.Where(s => targetWorlds.Contains((s.WorldId, s.WorldName))).ToArray();
        }
        candidates.Clear();
        foreach (var scope in visibleScopes)
            candidates.AddRange(queries.Candidates(scope));
        ImGui.TextUnformatted($"天外天垓 · 熊站候选（{candidates.Count}）");
        if (candidates.Count == 0) return;

        var rowHeight = ImGui.GetTextLineHeightWithSpacing();
        var height = rowHeight * Math.Min(6, candidates.Count) + 2 * ImGui.GetStyle().WindowPadding.Y;
        if (ImGui.BeginChild("RiftCandidates", new Vector2(0, height), true))
        {
            if (resetCandidateScroll)
            {
                ImGui.SetScrollY(0);
                resetCandidateScroll = false;
            }
            var rowSize = new Vector2(1, ImGui.GetTextLineHeight());
            foreach (var point in candidates)
            {
                if (!ImGui.IsRectVisible(rowSize))
                {
                    ImGui.Dummy(rowSize);
                    continue;
                }
                bool exists = store.Contains(point);
                ImGui.PushID(point.PointKey.ToString());
                ImGui.BeginDisabled(exists);
                if (ImGui.SmallButton(exists ? "已预存" : "预存") && store.IsEligible(point))
                    Change(() => store.TryAdd(point), () => selected = point);
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.TextUnformatted($"{point.WorldName} · {LineLabel(point.Instance)}   ({point.X:0.0}, {point.Y:0.0})");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"{queries.Summary(point.Scope, DateTimeOffset.UtcNow)} · {point.FetchedAt.ToLocalTime():HH:mm} 获取");
                DrawPointButton(point, requireSaved: false);
                ImGui.PopID();
            }
        }
        ImGui.EndChild();
    }

    private static string LineLabel(uint line) => line == 0 ? "无分线" : $"{line} 线";

    private static float PointButtonWidth() => ImGui.CalcTextSize("点位").X + 2 * ImGui.GetStyle().FramePadding.X;

    private void DrawPointButton(HuntRiftStop point, bool requireSaved)
    {
        ImGui.SameLine();
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), right - PointButtonWidth()));
        ImGui.BeginDisabled(macroBusy() || !store.IsEligible(point));
        if (ImGui.SmallButton("点位"))
            status = sendMacro(point, requireSaved);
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
