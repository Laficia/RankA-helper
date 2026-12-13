using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using HuntHelper.Managers.Automation;
using System;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui;

public sealed partial class HuntFinderUI
{
    private bool _compactOptions;

    public void Draw()
    {
        if (!_open || NativePresentation) return;
        var scale = ImGuiHelpers.GlobalScale;
        using var polish = TrainTheme.Polish(scale);
        ImGui.SetNextWindowSize(new Vector2(600, 540) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(360, 300) * scale, new Vector2(float.MaxValue));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 6) * scale);
        if (ImGui.Begin("A 怪找怪##HuntFinder", ref _open, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            var accent = new TrainTheme(TrainButtonTone.Accent);
            var neutral = new TrainTheme(TrainButtonTone.Neutral);
            var start = false;
            var patrol = _options.RouteMode == PatrolRouteMode.RecordedPatrol;
            var startLabel = patrol
                ? (_automation.Session.Active ? "停止巡逻" : "开始巡逻")
                : (_automation.Session.Active ? "停止找怪" : "开始找怪");
            if (accent.Button(startLabel, new Vector2(96, 28) * scale))
            { if (_automation.Session.Active) _automation.Session.Stop(); else start = true; }
            ImGui.SameLine(); if (neutral.Button("设置", new Vector2(64, 28) * scale)) _compactOptions = !_compactOptions;
            ImGui.Separator();
            if (ImGui.BeginChild("FinderSettings", new Vector2(0, -30 * scale), false)) DrawCompactFinder(scale);
            ImGui.EndChild();
            if (start) StartPatrol();
            var status = _feedback.Length > 0 ? _feedback : _automation.Session.Message;
            if (_automation.Session.Active)
            {
                if (_automation.Session.RouteMode == PatrolRouteMode.RecordedPatrol)
                    status += $" · 已核对 {_automation.Session.PatrolChecked}/{_automation.Session.PatrolTotal}（存活 {_automation.Session.PatrolAlive} / 标死 {_automation.Session.PatrolMarkedDead}）";
                else
                    status += $" · 已发现 A {_automation.Session.FoundA}" + (_automation.Session.IsReviewPass ? " · 复核中" : "");
            }
            ImGui.Separator();
            ImGui.TextUnformatted(status);
            if (ImGui.IsItemHovered() && status.Length > 0)
            {
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(status);
                ImGui.EndTooltip();
            }
        }
        ImGui.End(); ImGui.PopStyleVar(2);
    }

    private void DrawCompactFinder(float scale)
    {
        ImGui.BeginDisabled(_automation.Session.Active);
        ImGui.SetNextItemWidth(Math.Max(120 * scale, ImGui.GetContentRegionAvail().X - 90 * scale));
        if (ImGui.BeginCombo("寻路模式", RouteModeLabel(_options.RouteMode)))
        {
            if (ImGui.Selectable("DR 巡航", _options.RouteMode == PatrolRouteMode.DRCoverage)) SetRouteMode(PatrolRouteMode.DRCoverage);
            if (ImGui.Selectable("预设点位", _options.RouteMode == PatrolRouteMode.Preset)) SetRouteMode(PatrolRouteMode.Preset);
            if (ImGui.Selectable("巡逻模式", _options.RouteMode == PatrolRouteMode.RecordedPatrol)) SetRouteMode(PatrolRouteMode.RecordedPatrol);
            ImGui.EndCombo();
        }
        var dr = _options.RouteMode == PatrolRouteMode.DRCoverage;
        var patrol = _options.RouteMode == PatrolRouteMode.RecordedPatrol;
        var maps = _automation.GetMaps(patrol ? PatrolRouteMode.Preset : _options.RouteMode);
        DrawWorldSelection();
        ImGui.SetNextItemWidth(Math.Max(120 * scale, ImGui.GetContentRegionAvail().X - 90 * scale));
        if (ImGui.BeginCombo("版本", _expansion < 0 ? "全部版本" : $"{_expansion + 2}.0"))
        {
            if (ImGui.Selectable("全部版本", _expansion == -1)) _expansion = -1;
            foreach (var version in maps.Select(m => m.Expansion).Distinct().Order())
                if (ImGui.Selectable($"{version + 2}.0", _expansion == version)) _expansion = version;
            ImGui.EndCombo();
        }
        if (patrol)
        {
            ImGui.TextWrapped(RecordedPatrolSummary());
        }
        else
        {
            var neutral = new TrainTheme(TrainButtonTone.Neutral);
            if (neutral.Button("全选本版本", new Vector2(100, 28) * scale)) SelectVisibleMaps(maps);
            ImGui.SameLine(); if (neutral.Button("清空", new Vector2(60, 28) * scale)) _selectedMaps.Clear();
            ImGui.SameLine(); ImGui.TextDisabled($"已选 {_selectedMaps.Count} 张");
            var height = Math.Clamp(ImGui.GetContentRegionAvail().Y - 8 * scale, 120 * scale, 240 * scale);
            if (ImGui.BeginChild("FinderMaps", new Vector2(0, height), true))
            {
                var columns = ImGui.GetContentRegionAvail().X >= 440 * scale ? 2 : 1;
                if (ImGui.BeginTable("FinderMapGrid", columns))
                {
                    for (var i = 0; i < maps.Count; i++)
                    {
                        var map = maps[i];
                        if (!MatchesExpansion(map)) continue;
                        ImGui.TableNextColumn(); var selected = _selectedMaps.Contains(map.TerritoryId);
                        if (ImGui.Checkbox($"{map.Expansion + 2}.0 · {map.Name}##Find{map.TerritoryId}", ref selected))
                        { if (selected) _selectedMaps.Add(map.TerritoryId); else _selectedMaps.Remove(map.TerritoryId); }
                    }
                    ImGui.EndTable();
                }
            }
            ImGui.EndChild();
        }
        if (_compactOptions) DrawCompactOptions(dr, patrol, scale);
        ImGui.EndDisabled();
        if (_compactOptions)
        {
            var monitor = _config.HuntDeathMonitoring;
            if (ImGui.Checkbox("自动监测怪物死亡", ref monitor)) { _config.HuntDeathMonitoring = monitor; _config.Save(); }
        }
        if (dr && _automation.CoverageDataError.Length > 0) ImGui.TextWrapped(_automation.CoverageDataError);
    }

    private void DrawCompactOptions(bool dr, bool patrol, float scale)
    {
        ImGui.Separator();
        if (!patrol)
        {
            var recorded = _options.UseRecordedHunts;
            if (ImGui.Checkbox("跳过已找齐的地图", ref recorded))
            { _options.UseRecordedHunts = _config.HuntFinderUseRecordedHunts = recorded; _config.Save(); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("自动跳过当前服务器已收录齐全部存活 A 怪的地图（含现场扫描、Sonar 及导入记录），不重复传送巡逻。");
            var recheck = _options.RecheckMissingOnce;
            if (ImGui.Checkbox("缺怪时本服复核 1 次", ref recheck))
            { _options.RecheckMissingOnce = _config.HuntFinderRecheckMissingOnce = recheck; _config.Save(); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("单服所选地图全部找完后，若仍有未找齐 A 怪的地图，仅对缺少的地图再复核 1 次。");
        }
        if (dr)
        {
            ImGui.TextDisabled("自动飞行 · 安全离地高度 · 拉怪暂停脱战继续");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("400米是DR算法假设，不是实测距离。使用正常水晶传送与vnavmesh飞行，不自动切线。");
            return;
        }
        if (!patrol)
        {
            var a = _options.RankA; var b = _options.RankB;
            ImGui.Checkbox("A 怪", ref a); ImGui.SameLine(); ImGui.Checkbox("B 怪", ref b); _options.RankA = a; _options.RankB = b;
        }
        var mount = _options.Mount; var fly = _options.Takeoff;
        ImGui.Checkbox("自动上坐骑", ref mount); ImGui.SameLine(); ImGui.Checkbox("自动起飞", ref fly); _options.Mount = mount; _options.Takeoff = fly;
        var smart = _options.SmartTeleport;
        if (ImGui.Checkbox("智能水晶传送", ref smart)) { _options.SmartTeleport = _config.HuntFinderSmartTeleport = smart; _config.Save(); }
        var overhead = _options.TeleportSeconds; ImGui.SetNextItemWidth(100 * scale);
        if (ImGui.InputFloat("读条 / 加载（秒）", ref overhead, 0, 0, "%.0f"))
        { _options.TeleportSeconds = _config.HuntFinderTeleportSeconds = float.IsFinite(overhead) ? Math.Clamp(overhead, 10, 120) : 25; _config.Save(); }
        if (!patrol)
        {
            var adaptive = _options.AdaptiveDetection;
            if (ImGui.Checkbox("自适应探测距离", ref adaptive)) { _options.AdaptiveDetection = _config.HuntFinderAdaptiveDetection = adaptive; _config.Save(); }
            var radius = _options.Radius;
            ImGui.SetNextItemWidth(100 * scale); ImGui.SliderFloat("停靠距离（米）", ref radius, 10, 150, "%.0f");
            _options.Radius = radius;
        }
        var minWait = patrol ? 3 : 1;
        var wait = Math.Max(minWait, _options.WaitMs / 1000);
        ImGui.SetNextItemWidth(100 * scale); ImGui.SliderInt(patrol ? "点位确认等待（秒）" : "点位等待（秒）", ref wait, minWait, 30);
        _options.WaitMs = wait * 1000;
    }
}
