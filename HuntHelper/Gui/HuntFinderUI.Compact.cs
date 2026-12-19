using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using HuntHelper.Managers.Automation;
using HuntHelper.Utilities;
using System;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui;

public sealed partial class HuntFinderUI
{
    private bool _compactOptions;
    private bool _pendingCompactResize = true;
    private bool? _lastCompactRecording;
    private Vector2 _compactFinderSize = new(610, 640);
    private Vector2 _compactRecordingSize = new(500, 470);

    public void Draw()
    {
        if (!_open || NativePresentation) return;
        var scale = ImGuiHelpers.GlobalScale;
        var isRecording = _recording != null;
        using var surface = TrainTheme.NativeSurface(scale);
        using var polish = TrainTheme.Polish(scale);
        var defaultSize = (isRecording ? _compactRecordingSize : _compactFinderSize) * scale;
        if (_pendingCompactResize || _lastCompactRecording != isRecording)
        {
            ImGui.SetNextWindowSize(defaultSize, ImGuiCond.Always);
            _pendingCompactResize = false;
            _lastCompactRecording = isRecording;
        }
        else
        {
            ImGui.SetNextWindowSize(defaultSize, ImGuiCond.FirstUseEver);
        }
        ImGui.SetNextWindowSizeConstraints(new Vector2(360, 300) * scale, new Vector2(float.MaxValue));
        if (_recording is { FocusRequested: true } pending)
        {
            ImGui.SetNextWindowCollapsed(false);
            ImGui.SetNextWindowFocus();
            pending.FocusRequested = false;
        }
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 6) * scale);
        var visible = ImGui.Begin("A 怪找怪##HuntFinder", ref _open, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (!_open) Close();
        else if (visible)
        {
            if (_recording is { } selection) DrawCompactRecording(selection, scale);
            else
            {
            var accent = new TrainTheme(TrainButtonTone.Accent);
            var neutral = new TrainTheme(TrainButtonTone.Neutral);
            var quick = QuickPatrolActive;
            ImGui.BeginDisabled(quick);
            var toggleFinder = accent.Button(FinderActionLabel, new Vector2(96, 28) * scale);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(_automation.Session.Active && !quick);
            var toggleQuick = (quick ? accent : neutral).Button(quick ? "停止巡逻" : "巡逻列表", new Vector2(80, 28) * scale);
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(quick ? "停止本次 A车巡逻" : QuickPatrolHelp);
            ImGui.SameLine();
            if ((_compactOptions ? accent : neutral).Button("设置", new Vector2(64, 28) * scale)) _compactOptions = !_compactOptions;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(_compactOptions ? "收起找怪高级选项" : "展开找怪高级选项");

            // Quiet right-aligned summary badge on the toolbar row when room permits.
            var worldCount = _config.HuntFinderMultiWorld ? (_config.HuntFinderWorlds?.Count ?? 0) : 1;
            var summary = _config.HuntFinderMultiWorld
                ? $"{worldCount} 服 · {_selectedMaps.Count} 张图"
                : $"当前服 · {_selectedMaps.Count} 张图";
            var summaryW = ImGui.CalcTextSize(summary).X;
            if (ImGui.GetContentRegionAvail().X > summaryW + 16 * scale)
            {
                ImGui.SameLine();
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - summaryW);
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(summary);
            }

            ImGui.Separator();
            if (toggleFinder || toggleQuick) ToggleFinderTask(toggleQuick);
            if (QuickPatrolActive) ImGui.TextWrapped(QuickPatrolHelp);
            if (ImGui.BeginChild("FinderSettings", new Vector2(0, -30 * scale), false)) DrawCompactFinder(scale);
            ImGui.EndChild();
            var status = FinderStatus();
            ImGui.Separator();
            if (_automation.Session.Active)
            {
                var paused = _automation.Session.Paused;
                var pauseLabel = paused ? "继续" : "暂停";
                var pauseW = 54 * scale;
                var statusAvail = MathF.Max(60 * scale, ImGui.GetContentRegionAvail().X - pauseW - 8 * scale);
                var cursorPos = ImGui.GetCursorPos();
                ImGui.AlignTextToFramePadding();
                ImGui.PushClipRect(ImGui.GetCursorScreenPos(), ImGui.GetCursorScreenPos() + new Vector2(statusAvail, ImGui.GetFrameHeight()), true);
                ImGui.TextUnformatted(status);
                ImGui.PopClipRect();
                if (ImGui.IsItemHovered() && status.Length > 0)
                {
                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted(status);
                    ImGui.EndTooltip();
                }
                ImGui.SetCursorPos(new Vector2(cursorPos.X + ImGui.GetContentRegionAvail().X - pauseW, cursorPos.Y));
                if ((paused ? accent : neutral).Button($"{pauseLabel}##FinderPause", new Vector2(pauseW, 0)))
                    TogglePause();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(paused ? "从暂停进度继续执行" : "暂停当前找怪/巡逻并保留进度");
            }
            else
            {
                ImGui.TextUnformatted(status);
                if (ImGui.IsItemHovered() && status.Length > 0)
                {
                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted(status);
                    ImGui.EndTooltip();
                }
            }
            }
            if (scale > 0.01f && !ImGui.IsWindowCollapsed())
            {
                var logical = ImGui.GetWindowSize() / scale;
                if (logical.X >= 360 && logical.Y >= 300)
                {
                    if (isRecording) _compactRecordingSize = logical;
                    else _compactFinderSize = logical;
                }
            }
        }
        ImGui.End(); ImGui.PopStyleVar(2);
    }

    private void DrawCompactRecording(RecordingSelection selection, float scale)
    {
        RefreshWorlds();
        var accent = new TrainTheme(TrainButtonTone.Accent);
        var neutral = new TrainTheme(TrainButtonTone.Neutral);
        var ghost = new TrainTheme(TrainButtonTone.Ghost);
        ImGui.BeginDisabled(!CanStartRecording(selection));
        var confirm = accent.Button("开始录制", new Vector2(96, 28) * scale);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (neutral.Button("仅本服", new Vector2(80, 28) * scale)) SelectLocalWorld(selection);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("一键仅选中当前所在服务器");
        ImGui.SameLine();
        if (ghost.Button("取消", new Vector2(64, 28) * scale)) { Close(); return; }
        if (confirm) { ConfirmRecording(selection); return; }

        var modeBadge = "仅录制 · 不自动移动";
        var badgeW = ImGui.CalcTextSize(modeBadge).X;
        if (ImGui.GetContentRegionAvail().X > badgeW + 12 * scale)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - badgeW);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(modeBadge);
        }

        ImGui.Separator();
        if (ImGui.BeginChild("RecordingSettings", new Vector2(0, -30 * scale), false))
        {
            var versionHint = selection.Version is >= 2 and <= 7 ? $"已选：{selection.Version}.0 ({selection.Version}A)" : "请点选版本";
            TrainTheme.DrawSectionHeader("① 选择录制版本", scale, versionHint);
            var width = MathF.Floor((ImGui.GetContentRegionAvail().X - 5 * ImGui.GetStyle().ItemSpacing.X) / 6);
            for (var v = 7; v >= 2; v--)
            {
                if (v != 7) ImGui.SameLine();
                if ((selection.Version == v ? accent : neutral).Button($"{v}.0", new Vector2(width, 28 * scale)))
                    selection.Version = v;
            }
            ImGui.Spacing();
            TrainTheme.DrawSectionHeader("② 选择录制服务器", scale, $"已选 {selection.Worlds.Count} 服");
            if (MapHelpers.WorldCatalogError.Length != 0) ImGui.TextWrapped(MapHelpers.WorldCatalogError);
            selection.Picker.Draw(_worldCatalog, _automation.Context.World, selection.Worlds, scale);
        }
        ImGui.EndChild();
        ImGui.Separator();
        ImGui.TextUnformatted(RecordingStatus(selection));
    }

    private void DrawCompactFinder(float scale)
    {
        var ghost = new TrainTheme(TrainButtonTone.Ghost);
        var dr = _options.RouteMode == PatrolRouteMode.DRCoverage;
        var patrol = _options.RouteMode == PatrolRouteMode.RecordedPatrol;
        var maps = SortedMaps(_automation.GetMaps(patrol ? PatrolRouteMode.Preset : _options.RouteMode));
        var availW = ImGui.GetContentRegionAvail().X;

        ImGui.BeginDisabled(_automation.Session.Active);

        // Top section: Route & Travel (matches user's Image 2)
        TrainTheme.DrawSectionHeader("寻路与跨服", scale, dr ? "自动飞行 · 安全离地 · 拉怪暂停" : "自定义点位巡航");
        var multi = _config.HuntFinderMultiWorld;
        if (multi && availW >= 400 * scale)
        {
            if (ImGui.BeginTable("##FinderRouteTop", 2, ImGuiTableFlags.SizingStretchSame))
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled("寻路模式");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(-1);
                DrawRouteModeCombo();

                ImGui.TableSetColumnIndex(1);
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled("跨服方式");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(-1);
                DrawTravelProviderCombo();
                ImGui.EndTable();
            }
        }
        else
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("寻路模式");
            ImGui.SameLine(72 * scale);
            ImGui.SetNextItemWidth(-1);
            DrawRouteModeCombo();
            if (multi)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled("跨服方式");
                ImGui.SameLine(72 * scale);
                ImGui.SetNextItemWidth(-1);
                DrawTravelProviderCombo();
            }
        }

        if (ImGui.Checkbox("多服找怪（按勾选顺序）", ref multi))
        {
            _config.HuntFinderMultiWorld = multi;
            _config.Save();
        }
        if (multi)
        {
            var helpLabel = "下载说明";
            var helpW = MathF.Ceiling(ImGui.CalcTextSize(helpLabel).X + 16 * scale);
            if (ImGui.GetContentRegionAvail().X > helpW + 10 * scale)
            {
                ImGui.SameLine();
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - helpW);
            }
            if (ghost.Button(helpLabel, new Vector2(helpW, 0))) OpenTravelHelp();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(TravelHelp);
            var travelError = _automation.WorldTravelError;
            if (travelError.Length != 0) ImGui.TextWrapped(travelError);
            RefreshWorlds();
            if (MapHelpers.WorldCatalogError.Length != 0) ImGui.TextWrapped(MapHelpers.WorldCatalogError);
        }

        // Middle section: Side-by-side Server (left) & Map (right) dual columns when wide enough!
        var order = _config.HuntFinderWorlds ??= new();
        var useDual = multi && availW >= 420 * scale;
        var boxHeight = Math.Clamp(ImGui.GetContentRegionAvail().Y - (_compactOptions ? 130 : 46) * scale, 130 * scale, 220 * scale);

        if (useDual)
        {
            ImGui.Spacing();
            ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(5, 2) * scale);
            if (ImGui.BeginTable("##FinderDualSplit", 2, ImGuiTableFlags.SizingStretchSame))
            {
                ImGui.TableNextRow();

                // Left column: ① Servers
                ImGui.TableSetColumnIndex(0);
                DrawColumnHeader($"① 服务器 ({order.Count})", "刷新##WorldRef", "清空##WorldClr",
                    () => { _catalogWorld = 0; _nextCatalogRefresh = 0; },
                    () => { order.Clear(); _config.Save(); }, scale);
                if (_worldPicker.DrawCompactBox(_worldCatalog, _automation.Context.World, order, boxHeight, scale, maxColumns: 1))
                    _config.Save();

                // Right column: ② Maps (supports both A-rank search and map-scoped recorded patrol!)
                ImGui.TableSetColumnIndex(1);
                var mapTitle = patrol
                    ? (_selectedMaps.Count > 0 ? $"② 巡逻地图 ({_selectedMaps.Count})" : "② 巡逻地图 (全图)")
                    : $"② 地图 ({_selectedMaps.Count})";
                DrawMapColumnHeader(mapTitle,
                    () => SelectCurrentMapOnly(maps),
                    () => SelectVisibleMaps(maps),
                    () => _selectedMaps.Clear(), scale);
                ImGui.SetNextItemWidth(-1);
                DrawExpansionCombo(maps);
                DrawMapChecklistBox(maps, boxHeight, scale, maxColumns: 1);

                ImGui.EndTable();
            }
            ImGui.PopStyleVar();
            if (patrol) ImGui.TextDisabled(RecordedPatrolSummary());
            _worldPicker.DrawQueueSummary(_worldCatalog, order);
        }
        else
        {
            if (multi)
            {
                ImGui.Spacing();
                DrawColumnHeader($"① 服务器 ({order.Count})", "刷新##WorldRef", "清空##WorldClr",
                    () => { _catalogWorld = 0; _nextCatalogRefresh = 0; },
                    () => { order.Clear(); _config.Save(); }, scale);
                if (_worldPicker.DrawCompactBox(_worldCatalog, _automation.Context.World, order, Math.Clamp(boxHeight * 0.55f, 92 * scale, 150 * scale), scale, maxColumns: 2))
                    _config.Save();
                _worldPicker.DrawQueueSummary(_worldCatalog, order);
            }

            ImGui.Spacing();
            var mapTitle = patrol
                ? (_selectedMaps.Count > 0 ? $"② 巡逻地图 ({_selectedMaps.Count})" : "② 巡逻地图 (全图)")
                : $"② 地图 ({_selectedMaps.Count})";
            DrawMapColumnHeader(mapTitle,
                () => SelectCurrentMapOnly(maps),
                () => SelectVisibleMaps(maps),
                () => _selectedMaps.Clear(), scale);
            ImGui.SetNextItemWidth(-1);
            DrawExpansionCombo(maps);
            DrawMapChecklistBox(maps, Math.Clamp(ImGui.GetContentRegionAvail().Y - (patrol ? 34 : 10) * scale, 100 * scale, 210 * scale), scale, maxColumns: 2);
            if (patrol) ImGui.TextDisabled(RecordedPatrolSummary());
        }

        if (_compactOptions) DrawCompactOptions(dr, patrol, scale);
        ImGui.EndDisabled();
        if (_compactOptions)
        {
            var monitor = _config.HuntDeathMonitoring;
            if (ImGui.Checkbox("自动监测怪物死亡", ref monitor)) { _config.HuntDeathMonitoring = monitor; _config.Save(); }
        }
        if (!QuickPatrolActive && dr && _automation.CoverageDataError.Length > 0) ImGui.TextWrapped(_automation.CoverageDataError);
    }

    private void DrawRouteModeCombo()
    {
        if (ImGui.BeginCombo("##FinderRouteMode", RouteModeLabel(_options.RouteMode)))
        {
            if (ImGui.Selectable("DR 巡航", _options.RouteMode == PatrolRouteMode.DRCoverage)) SetRouteMode(PatrolRouteMode.DRCoverage);
            if (ImGui.Selectable("预设点位", _options.RouteMode == PatrolRouteMode.Preset)) SetRouteMode(PatrolRouteMode.Preset);
            if (ImGui.Selectable("巡逻模式", _options.RouteMode == PatrolRouteMode.RecordedPatrol)) SetRouteMode(PatrolRouteMode.RecordedPatrol);
            ImGui.EndCombo();
        }
    }

    private void DrawTravelProviderCombo()
    {
        var provider = TravelProvider.ToString();
        if (ImGui.BeginCombo("##FinderTravelProvider", provider))
        {
            foreach (var choice in TravelChoices)
                if (ImGui.Selectable(choice.Label, choice.Id == provider)) SetTravelProvider(choice.Id);
            ImGui.EndCombo();
        }
    }

    private void DrawExpansionCombo(System.Collections.Generic.IReadOnlyList<PatrolRoute> maps)
    {
        if (ImGui.BeginCombo("##FinderExpansion", _expansion < 0 ? "全部版本" : $"{_expansion + 2}.0"))
        {
            if (ImGui.Selectable("全部版本", _expansion == -1)) _expansion = -1;
            foreach (var version in maps.Select(m => m.Expansion).Distinct().OrderDescending())
                if (ImGui.Selectable($"{version + 2}.0", _expansion == version)) _expansion = version;
            ImGui.EndCombo();
        }
    }

    private static void DrawMapColumnHeader(string title, Action onCurrent, Action onAll, Action onClear, float scale)
    {
        var ghost = new TrainTheme(TrainButtonTone.Ghost);
        var wCur = MathF.Ceiling(ImGui.CalcTextSize("本图").X + 10 * scale);
        var wAll = MathF.Ceiling(ImGui.CalcTextSize("全选").X + 10 * scale);
        var wClr = MathF.Ceiling(ImGui.CalcTextSize("清空").X + 10 * scale);
        var btnH = MathF.Max(20 * scale, ImGui.GetTextLineHeight() + 4 * scale);

        ImGui.AlignTextToFramePadding();
        var titleColor = TrainTheme.NativeSurfaceActive && TrainTheme.NativeLightSurface
            ? new Vector4(.46f, .31f, .07f, 1f)
            : Vector4.Lerp(TrainTheme.Color(ImGuiCol.Text), TrainTheme.Color(ImGuiCol.ButtonHovered), .55f);
        ImGui.PushStyleColor(ImGuiCol.Text, titleColor);
        ImGui.TextUnformatted(title);
        ImGui.PopStyleColor();

        var totalBtns = wCur + wAll + wClr + 6 * scale;
        var avail = ImGui.GetContentRegionAvail().X;
        ImGui.SameLine();
        if (avail > totalBtns + 4 * scale)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - totalBtns);
        if (ghost.Button("本图##MapsCur", new Vector2(wCur, btnH))) onCurrent();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("一键仅勾选当前所在地图（便于单图找 A 或单图巡逻）");
        ImGui.SameLine(0, 3 * scale);
        if (ghost.Button("全选##MapsAll", new Vector2(wAll, btnH))) onAll();
        ImGui.SameLine(0, 3 * scale);
        if (ghost.Button("清空##MapsClr", new Vector2(wClr, btnH))) onClear();
    }

    private static void DrawColumnHeader(string title, string firstLabel, string secondLabel, Action onFirst, Action onSecond, float scale)
    {
        var ghost = new TrainTheme(TrainButtonTone.Ghost);
        var cleanFirst = firstLabel.Split("##")[0];
        var cleanSecond = secondLabel.Split("##")[0];
        var w1 = MathF.Ceiling(ImGui.CalcTextSize(cleanFirst).X + 12 * scale);
        var w2 = MathF.Ceiling(ImGui.CalcTextSize(cleanSecond).X + 12 * scale);
        var btnH = MathF.Max(20 * scale, ImGui.GetTextLineHeight() + 4 * scale);

        ImGui.AlignTextToFramePadding();
        var titleColor = TrainTheme.NativeSurfaceActive && TrainTheme.NativeLightSurface
            ? new Vector4(.46f, .31f, .07f, 1f)
            : Vector4.Lerp(TrainTheme.Color(ImGuiCol.Text), TrainTheme.Color(ImGuiCol.ButtonHovered), .55f);
        ImGui.PushStyleColor(ImGuiCol.Text, titleColor);
        ImGui.TextUnformatted(title);
        ImGui.PopStyleColor();

        var totalBtns = w1 + w2 + 4 * scale;
        var avail = ImGui.GetContentRegionAvail().X;
        ImGui.SameLine();
        if (avail > totalBtns + 4 * scale)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - totalBtns);
        if (ghost.Button(firstLabel, new Vector2(w1, btnH))) onFirst();
        ImGui.SameLine(0, 4 * scale);
        if (ghost.Button(secondLabel, new Vector2(w2, btnH))) onSecond();
    }

    private void DrawMapChecklistBox(System.Collections.Generic.IReadOnlyList<PatrolRoute> maps, float height, float scale, int maxColumns)
    {
        if (ImGui.BeginChild("FinderMaps", new Vector2(0, height), true))
        {
            var columns = maxColumns > 1 && ImGui.GetContentRegionAvail().X >= 360 * scale ? 2 : 1;
            if (ImGui.BeginTable("FinderMapGrid", columns, ImGuiTableFlags.SizingStretchSame))
            {
                for (var i = 0; i < maps.Count; i++)
                {
                    var map = maps[i];
                    if (!MatchesExpansion(map)) continue;
                    ImGui.TableNextColumn();
                    var selected = _selectedMaps.Contains(map.TerritoryId);
                    if (ImGui.Checkbox($"{map.Expansion + 2}.0 · {map.Name}##Find{map.TerritoryId}", ref selected))
                    {
                        if (selected) _selectedMaps.Add(map.TerritoryId);
                        else _selectedMaps.Remove(map.TerritoryId);
                    }
                }
                ImGui.EndTable();
            }
        }
        ImGui.EndChild();
    }

    private void DrawCompactOptions(bool dr, bool patrol, float scale)
    {
        ImGui.Spacing();
        TrainTheme.DrawSectionHeader("高级选项", scale, "点击顶部「设置」可收起");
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
