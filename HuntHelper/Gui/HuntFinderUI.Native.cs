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
        var active = _automation.Session.Active;
        var dr = _options.RouteMode == PatrolRouteMode.DRCoverage;
        var patrol = _options.RouteMode == PatrolRouteMode.RecordedPatrol;
        var maps = _automation.GetMaps(patrol ? PatrolRouteMode.Preset : _options.RouteMode);
        var modeId = _options.RouteMode switch
        {
            PatrolRouteMode.DRCoverage => "dr",
            PatrolRouteMode.RecordedPatrol => "patrol",
            _ => "preset",
        };
        var rows = new List<NativeFormRow> {
            new("mode", "寻路模式", NativeFormKind.Choice, modeId, !active,
                new[] {
                    new NativeFormChoice("dr", "DR 巡航"),
                    new NativeFormChoice("preset", "预设点位"),
                    new NativeFormChoice("patrol", "巡逻模式"),
                }),
        };
        var advanced = new List<NativeFormRow>();
        if (!patrol)
        {
            advanced.Add(new("recorded", "跳过已找齐的地图", NativeFormKind.Check, _options.UseRecordedHunts.ToString(), !active,
                Tooltip: "自动跳过当前服务器已收录齐全部存活 A 怪的地图（含现场扫描、Sonar 及导入记录），不重复传送巡逻。"));
            advanced.Add(new("recheck", "缺怪时本服复核 1 次", NativeFormKind.Check, _options.RecheckMissingOnce.ToString(), !active,
                Tooltip: "单服所选地图全部找完后，若仍有未找齐 A 怪的地图，仅对缺少的地图再复核 1 次。"));
        }
        advanced.Add(new("monitor", "自动监测怪物死亡", NativeFormKind.Check, _config.HuntDeathMonitoring.ToString()));
        if (dr)
            advanced.Add(new("dr-info", "自动飞行 · 安全离地高度 · 拉怪暂停脱战继续", NativeFormKind.Label,
                Tooltip: "400 米是 DR 算法假设，不是实测探测距离；使用正常水晶传送与 vnavmesh 飞行，不自动切换分线。"));
        else if (patrol)
        {
            advanced.AddRange(new[] {
                new NativeFormRow("mount", "自动上坐骑", NativeFormKind.Check, _options.Mount.ToString(), !active),
                new("takeoff", "可飞行时自动起飞", NativeFormKind.Check, _options.Takeoff.ToString(), !active),
                new("smart", "智能水晶传送", NativeFormKind.Check, _options.SmartTeleport.ToString(), !active),
                new("teleport-seconds", "读条 / 加载（秒）", NativeFormKind.Number, ((int)_options.TeleportSeconds).ToString(), !active, Min: 10, Max: 120),
                new("wait", "点位确认等待（秒）", NativeFormKind.Number, Math.Max(3, _options.WaitMs / 1000).ToString(), !active, Min: 3, Max: 30),
            });
        }
        else
        {
            advanced.AddRange(new[] {
                new NativeFormRow("rankA", "A 怪", NativeFormKind.Check, _options.RankA.ToString(), !active),
                new("rankB", "B 怪", NativeFormKind.Check, _options.RankB.ToString(), !active),
                new("mount", "自动上坐骑", NativeFormKind.Check, _options.Mount.ToString(), !active),
                new("takeoff", "可飞行时自动起飞", NativeFormKind.Check, _options.Takeoff.ToString(), !active),
                new("smart", "智能水晶传送", NativeFormKind.Check, _options.SmartTeleport.ToString(), !active),
                new("teleport-seconds", "读条 / 加载（秒）", NativeFormKind.Number, ((int)_options.TeleportSeconds).ToString(), !active, Min: 10, Max: 120),
                new("adaptive", "自适应探测距离", NativeFormKind.Check, _options.AdaptiveDetection.ToString(), !active),
                new("radius", "基础停靠距离（米）", NativeFormKind.Number, ((int)_options.Radius).ToString(), !active, Min: 10, Max: 150),
                new("wait", "点位等待（秒）", NativeFormKind.Number, (_options.WaitMs / 1000).ToString(), !active, Min: 1, Max: 30),
            });
        }
        rows.Add(new("multi", "多服找怪（按勾选顺序）", NativeFormKind.Check, _config.HuntFinderMultiWorld.ToString(), !active));
        if (_config.HuntFinderMultiWorld)
        {
            RefreshWorlds();
            var order = _config.HuntFinderWorlds ??= new();
            rows.Add(new("world-info", "DR 快捷跨服 · 跨游戏数据中心需 DCTravelerX", NativeFormKind.Label, Tooltip: _automation.WorldTravelError));
            rows.Add(new("world-actions", "", NativeFormKind.Buttons, Enabled: !active, Choices: new[] {
                new NativeFormChoice("world-refresh", "刷新列表"), new NativeFormChoice("world-clear", "清空服务器"),
                new NativeFormChoice("dr-travel", "下载说明") }));
            _worldPicker.AddNativeRows(rows, _worldCatalog, _automation.Context.World, order, !active);
            if (MapHelpers.WorldCatalogError.Length > 0) rows.Add(new("world-error", MapHelpers.WorldCatalogError, NativeFormKind.Label));
        }
        rows.Add(new("version", "版本", NativeFormKind.Choice, _expansion.ToString(), !active,
            new[] { new NativeFormChoice("-1", "全部版本") }.Concat(maps.Select(m => m.Expansion).Distinct().Order().Select(v => new NativeFormChoice(v.ToString(), $"{v + 2}.0"))).ToArray()));
        if (patrol)
        {
            rows.Add(new("patrol-summary", RecordedPatrolSummary(), NativeFormKind.Label,
                Tooltip: "按已记录的存活 A 怪点位逐一巡逻核对；确认目标丢失时仅标记为已击杀，不会删除记录。"));
        }
        else
        {
            rows.Add(new("map-actions", "", NativeFormKind.Buttons, Enabled: !active,
                Choices: new[] { new NativeFormChoice("maps-all", "全选本版本"), new NativeFormChoice("maps-clear", "清空") }));
            rows.Add(new("map", $"地图 · 已选 {_selectedMaps.Count} 张", NativeFormKind.CheckList, Enabled: !active,
                Choices: maps.Where(m => _expansion < 0 || m.Expansion == _expansion)
                    .Select(m => new NativeFormChoice(m.TerritoryId.ToString(), $"{m.Expansion + 2}.0 · {m.Name}", _selectedMaps.Contains(m.TerritoryId))).ToArray()));
        }
        if (_compactOptions) rows.AddRange(advanced);
        var status = _feedback.Length > 0 ? _feedback : _automation.CoverageDataError.Length > 0 && dr ? _automation.CoverageDataError : _automation.Session.Message;
        if (active)
        {
            if (_automation.Session.RouteMode == PatrolRouteMode.RecordedPatrol)
                status += $" · 已核对 {_automation.Session.PatrolChecked}/{_automation.Session.PatrolTotal}（存活 {_automation.Session.PatrolAlive} / 标死 {_automation.Session.PatrolMarkedDead}）";
            else
                status += $" · 已发现 A {_automation.Session.FoundA}" + (!dr ? $" / B {_automation.Session.FoundB}" : "") +
                    (_automation.Session.IsReviewPass ? " · 复核中" : "");
        }
        var actionLabel = patrol
            ? (active ? "停止巡逻" : "开始巡逻")
            : (active ? "停止找怪" : "开始找怪");
        return new(true, new[] { new NativeFormChoice("settings", "设置", _compactOptions), new NativeFormChoice("legacy", "原版窗口") }, rows, status,
            new NativeFormChoice("start", actionLabel));
    }

    internal void NativeDispatch(NativeFormRequest request)
    {
        if (request.Key == "close") { _open = false; return; }
        if (request.Key == "settings") { _compactOptions = !_compactOptions; return; }
        if (request.Key == "legacy") { _config.SetNativeHuntWindows(false); return; }
        if (request.Key == "start") { if (_automation.Session.Active) _automation.Session.Stop(); else { RefreshWorlds(); StartPatrol(); } return; }
        if (request.Key == "monitor") { _config.HuntDeathMonitoring = request.Value == "True"; _config.Save(); return; }
        if (_automation.Session.Active) return;
        var value = request.Value == "True";
        _ = int.TryParse(request.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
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
            case "map": if (uint.TryParse(request.Value, out var map) && _automation.GetMaps(_options.RouteMode).Any(m => m.TerritoryId == map)) { if (!_selectedMaps.Add(map)) _selectedMaps.Remove(map); } break;
            case "maps-all": foreach (var route in _automation.GetMaps(_options.RouteMode).Where(m => _expansion < 0 || m.Expansion == _expansion)) _selectedMaps.Add(route.TerritoryId); break;
            case "maps-clear": _selectedMaps.Clear(); break;
            case "multi": _config.HuntFinderMultiWorld = value; _config.Save(); break;
            case "world":
                if (uint.TryParse(request.Value, out var world) && _worldCatalog.Find(world) != null)
                { var list = _config.HuntFinderWorlds ??= new(); if (!list.Remove(world)) list.Add(world); _config.Save(); } break;
            case "world-clear": (_config.HuntFinderWorlds ??= new()).Clear(); _config.Save(); break;
            case "world-refresh": _catalogWorld = 0; _nextCatalogRefresh = 0; RefreshWorlds(); break;
            case "dr-travel": System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/Dalamud-DailyRoutines/DailyRoutines") { UseShellExecute = true }); break;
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
