using HuntHelper.Gui.Native;
using HuntHelper.Managers.Automation;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HuntHelper.Gui;

public sealed partial class HuntFinderUI
{
    internal NativeFormSnapshot NativeSnapshot()
    {
        if (!_open || !NativePresentation) return NativeFormSnapshot.Hidden;
        if (_recording is { } selection) return NativeRecording(selection);
        var active = _automation.Session.Active;
        var dr = _options.RouteMode == PatrolRouteMode.DRCoverage;
        var patrol = _options.RouteMode == PatrolRouteMode.RecordedPatrol;
        var maps = SortedMaps(_automation.GetMaps(patrol ? PatrolRouteMode.Preset : _options.RouteMode));
        var modeId = _options.RouteMode switch
        {
            PatrolRouteMode.DRCoverage => "dr",
            PatrolRouteMode.RecordedPatrol => "patrol",
            _ => "preset",
        };
        var quick = QuickPatrolActive;
        var rows = new List<NativeFormRow>();
        if (quick) rows.Add(new("quick-patrol-help", QuickPatrolHelp, NativeFormKind.Label, WrapLabel: true));
        rows.Add(new("mode", "寻路模式", NativeFormKind.Choice, modeId, !active,
                new[] {
                    new NativeFormChoice("dr", "DR 巡航"),
                    new NativeFormChoice("preset", "预设点位"),
                    new NativeFormChoice("patrol", "巡逻模式"),
                }));
        rows.Add(new("multi", "多服找怪（按勾选顺序）", NativeFormKind.Check, _config.HuntFinderMultiWorld.ToString(), !active));
        if (_config.HuntFinderMultiWorld)
        {
            RefreshWorlds();
            var order = _config.HuntFinderWorlds ??= new();
            rows.Add(new("travel-provider", "跨服方式", NativeFormKind.Choice, TravelProvider.ToString(), !active, TravelChoices));
            rows.Add(new("world-info", TravelHelp, NativeFormKind.Label, Tooltip: _automation.WorldTravelError, WrapLabel: true));
            rows.Add(new("world-actions", "", NativeFormKind.Buttons, Enabled: !active, Choices: new[] {
                new NativeFormChoice("world-refresh", "刷新列表"), new NativeFormChoice("world-clear", "清空服务器"),
                new NativeFormChoice("travel-help", "下载说明") }));
            _worldPicker.AddNativeRows(rows, _worldCatalog, _automation.Context.World, order, !active);
            if (MapHelpers.WorldCatalogError.Length > 0) rows.Add(new("world-error", MapHelpers.WorldCatalogError, NativeFormKind.Label));
        }
        if (active)
        {
            var paused = _automation.Session.Paused;
            rows.Add(new("run-control", "", NativeFormKind.Buttons, Enabled: true,
                Choices: [new(paused ? "resume" : "pause", paused ? "继续" : "暂停", paused,
                    paused ? "从暂停进度继续执行" : "暂停当前找怪/巡逻并保留进度")]));
        }
        rows.Add(new("version", "版本", NativeFormKind.Choice, _expansion.ToString(), !active,
            new[] { new NativeFormChoice("-1", "全部版本") }.Concat(maps.Select(m => m.Expansion).Distinct().OrderDescending().Select(v => new NativeFormChoice(v.ToString(), $"{v + 2}.0"))).ToArray()));
        rows.Add(new("map-actions", "", NativeFormKind.Buttons, Enabled: !active,
            Choices: new[] {
                new NativeFormChoice("maps-current", "仅当前图"),
                new NativeFormChoice("maps-all", "全选本版本"),
                new NativeFormChoice("maps-clear", "清空"),
            }));
        rows.Add(new("map", patrol
                ? (_selectedMaps.Count > 0 ? $"巡逻地图 · 已选 {_selectedMaps.Count} 张" : "巡逻地图 · 未选则全图")
                : $"地图 · 已选 {_selectedMaps.Count} 张",
            NativeFormKind.CheckList, Enabled: !active,
            Choices: maps.Where(MatchesExpansion)
                .Select(m => new NativeFormChoice(m.TerritoryId.ToString(), $"{m.Expansion + 2}.0 · {m.Name}", _selectedMaps.Contains(m.TerritoryId))).ToArray()));
        if (patrol)
        {
            rows.Add(new("patrol-summary", RecordedPatrolSummary(), NativeFormKind.Label,
                Tooltip: "按已记录的存活 A 怪点位逐一巡逻核对；勾选地图可限定单图或多图巡逻，确认目标丢失仅标死不删除。", WrapLabel: true));
        }
        if (_compactOptions) AddNativeOptions(rows, active, dr, patrol);
        if (!quick && dr && _automation.CoverageDataError.Length > 0)
            rows.Add(new("coverage-error", _automation.CoverageDataError, NativeFormKind.Label, WrapLabel: true));
        return new(true, new[] {
            new NativeFormChoice(active && !quick ? "stop" : "start", FinderActionLabel, Enabled: !quick),
            new NativeFormChoice(quick ? "stop-quick-patrol" : "quick-patrol", quick ? "停止巡逻" : "巡逻列表", quick,
                quick ? "停止本次 A车巡逻" : QuickPatrolHelp, !active || quick),
            new NativeFormChoice("settings", "设置", _compactOptions),
        }, rows, FinderStatus());
    }

    private void AddNativeOptions(List<NativeFormRow> rows, bool active, bool dr, bool patrol)
    {
        if (!patrol)
        {
            rows.Add(new("recorded", "跳过已找齐的地图", NativeFormKind.Check, _options.UseRecordedHunts.ToString(), !active,
                Tooltip: "自动跳过当前服务器已收录齐全部存活 A 怪的地图（含现场扫描、Sonar 及导入记录），不重复传送巡逻。"));
            rows.Add(new("recheck", "缺怪时本服复核 1 次", NativeFormKind.Check, _options.RecheckMissingOnce.ToString(), !active,
                Tooltip: "单服所选地图全部找完后，若仍有未找齐 A 怪的地图，仅对缺少的地图再复核 1 次。"));
        }
        rows.Add(new("monitor", "自动监测怪物死亡", NativeFormKind.Check, _config.HuntDeathMonitoring.ToString()));
        if (dr)
        {
            rows.Add(new("dr-info", "自动飞行 · 安全离地高度 · 拉怪暂停脱战继续", NativeFormKind.Label,
                Tooltip: "400 米是 DR 算法假设，不是实测探测距离；使用正常水晶传送与 vnavmesh 飞行，不自动切换分线。"));
            return;
        }
        if (!patrol)
        {
            rows.Add(new("rankA", "A 怪", NativeFormKind.Check, _options.RankA.ToString(), !active));
            rows.Add(new("rankB", "B 怪", NativeFormKind.Check, _options.RankB.ToString(), !active));
        }
        rows.Add(new("mount", "自动上坐骑", NativeFormKind.Check, _options.Mount.ToString(), !active));
        rows.Add(new("takeoff", "可飞行时自动起飞", NativeFormKind.Check, _options.Takeoff.ToString(), !active));
        rows.Add(new("smart", "智能水晶传送", NativeFormKind.Check, _options.SmartTeleport.ToString(), !active));
        rows.Add(new("teleport-seconds", "读条 / 加载（秒）", NativeFormKind.Number, ((int)_options.TeleportSeconds).ToString(), !active, Min: 10, Max: 120));
        if (patrol)
            rows.Add(new("wait", "点位确认等待（秒）", NativeFormKind.Number, Math.Max(3, _options.WaitMs / 1000).ToString(), !active, Min: 3, Max: 30));
        else
        {
            rows.Add(new("adaptive", "自适应探测距离", NativeFormKind.Check, _options.AdaptiveDetection.ToString(), !active));
            rows.Add(new("radius", "基础停靠距离（米）", NativeFormKind.Number, ((int)_options.Radius).ToString(), !active, Min: 10, Max: 150));
            rows.Add(new("wait", "点位等待（秒）", NativeFormKind.Number, (_options.WaitMs / 1000).ToString(), !active, Min: 1, Max: 30));
        }
    }

    private static readonly NativeFormChoice[] RecordingVersions =
    [
        new("0", "请选择版本"),
        .. Enumerable.Range(2, 6).Reverse().Select(v => new NativeFormChoice(v.ToString(), $"{v}.0")),
    ];

    private NativeFormSnapshot NativeRecording(RecordingSelection selection)
    {
        RefreshWorlds();
        var rows = new List<NativeFormRow>
        {
            new("record-version", "录制版本", NativeFormKind.Choice, selection.Version.ToString(), Choices: RecordingVersions),
            new("record-actions", "", NativeFormKind.Buttons, Choices: [new("record-clear", "清空服务器")]),
        };
        selection.Picker.AddNativeRows(rows, _worldCatalog, _automation.Context.World, selection.Worlds, true);
        if (MapHelpers.WorldCatalogError.Length != 0)
            rows.Add(new("record-error", MapHelpers.WorldCatalogError, NativeFormKind.Label, WrapLabel: true));
        return new(true, [
            new("record-start", "开始录制", Enabled: CanStartRecording(selection)),
            new("record-local", "仅本服"),
            new("record-cancel", "取消"),
        ], rows, RecordingStatus(selection), FocusRequest: _recordingFocusId);
    }

    private void DispatchRecording(RecordingSelection selection, NativeFormRequest request)
    {
        switch (request.Key)
        {
            case "record-start": ConfirmRecording(selection); break;
            case "record-cancel": Close(); break;
            case "record-local": SelectLocalWorld(selection); break;
            case "record-clear": selection.Worlds.Clear(); break;
            case "record-dc": selection.Picker.DataCenter = request.Value; break;
            case "record-version":
                selection.Version = int.TryParse(request.Value, out var v) && v is >= 2 and <= 7 ? v : 0;
                break;
            case "record-world":
                if (uint.TryParse(request.Value, out var id) && _worldCatalog.Find(id) != null && !selection.Worlds.Remove(id))
                    selection.Worlds.Add(id);
                break;
        }
    }

    internal void NativeDispatch(NativeFormRequest request)
    {
        if (!_open) return;
        if (request.Key == "close") { Close(); return; }
        if (_recording is { } selection) { DispatchRecording(selection, request); return; }
        if (request.Key == "settings") { _compactOptions = !_compactOptions; return; }
        // Do not turn a delayed Stop click into a fresh run after the session ends.
        if (request.Key is "start" or "quick-patrol")
        {
            if (!_automation.Session.Active) ToggleFinderTask(request.Key == "quick-patrol");
            return;
        }
        if (request.Key is "stop" or "stop-quick-patrol")
        {
            if (_automation.Session.Active) ToggleFinderTask(request.Key == "stop-quick-patrol");
            return;
        }
        if (request.Key is "pause" or "resume")
        {
            if (_automation.Session.Active && ((request.Key == "pause") != _automation.Session.Paused)) TogglePause();
            return;
        }
        if (request.Key == "monitor") { _config.HuntDeathMonitoring = request.Value == "True"; _config.Save(); return; }
        if (_automation.Session.Active) return;
        var value = request.Value == "True";
        _ = int.TryParse(request.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
        var mapMode = _options.RouteMode == PatrolRouteMode.RecordedPatrol ? PatrolRouteMode.Preset : _options.RouteMode;
        switch (request.Key)
        {
            case "mode":
                SetRouteMode(request.Value switch
                {
                    "dr" => PatrolRouteMode.DRCoverage,
                    "patrol" => PatrolRouteMode.RecordedPatrol,
                    _ => PatrolRouteMode.Preset,
                });
                break;
            case "version": _expansion = number; break;
            case "dc": _worldPicker.DataCenter = request.Value; break;
            case "map": if (uint.TryParse(request.Value, out var map) && _automation.GetMaps(mapMode).Any(m => m.TerritoryId == map)) { if (!_selectedMaps.Add(map)) _selectedMaps.Remove(map); } break;
            case "maps-current": SelectCurrentMapOnly(_automation.GetMaps(mapMode)); break;
            case "maps-all": SelectVisibleMaps(_automation.GetMaps(mapMode)); break;
            case "maps-clear": _selectedMaps.Clear(); break;
            case "multi": _config.HuntFinderMultiWorld = value; _config.Save(); break;
            case "world":
                if (uint.TryParse(request.Value, out var world) && _worldCatalog.Find(world) != null)
                { var list = _config.HuntFinderWorlds ??= new(); if (!list.Remove(world)) list.Add(world); _config.Save(); } break;
            case "world-clear": (_config.HuntFinderWorlds ??= new()).Clear(); _config.Save(); break;
            case "world-refresh": _catalogWorld = 0; _nextCatalogRefresh = 0; RefreshWorlds(); break;
            case "travel-provider": SetTravelProvider(request.Value); break;
            case "travel-help": if (_config.HuntFinderMultiWorld) OpenTravelHelp(); break;
            case "recorded": _options.UseRecordedHunts = _config.HuntFinderUseRecordedHunts = value; _config.Save(); break;
            case "recheck": _options.RecheckMissingOnce = _config.HuntFinderRecheckMissingOnce = value; _config.Save(); break;
            case "rankA": _options.RankA = value; break;
            case "rankB": _options.RankB = value; break;
            case "mount": _options.Mount = value; break;
            case "takeoff": _options.Takeoff = value; break;
            case "smart": _options.SmartTeleport = _config.HuntFinderSmartTeleport = value; _config.Save(); break;
            case "adaptive": _options.AdaptiveDetection = _config.HuntFinderAdaptiveDetection = value; _config.Save(); break;
            case "teleport-seconds": _options.TeleportSeconds = _config.HuntFinderTeleportSeconds = Math.Clamp(number, 10, 120); _config.Save(); break;
            case "radius": _options.Radius = Math.Clamp(number, 10, 150); break;
            case "wait": _options.WaitMs = Math.Clamp(number, 1, 30) * 1000; break;
        }
    }
}
