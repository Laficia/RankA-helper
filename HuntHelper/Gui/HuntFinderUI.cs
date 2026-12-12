using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using HuntHelper.Gui.Native;
using HuntHelper.Managers.Automation;
using HuntHelper.Utilities;
using HuntHelper.Managers.Hunts.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui;

public sealed partial class HuntFinderUI
{
    internal bool NativePresentation { get; set; }
    private readonly HuntAutomationManager _automation;
    private readonly Configuration _config;
    private readonly HashSet<uint> _selectedMaps = new();
    private readonly PatrolOptions _options = new();
    private bool _open;
    private int _expansion = -1;
    private string _feedback = string.Empty;
    private HuntFinderWorldCatalog _worldCatalog = HuntFinderWorldCatalog.Empty;
    private uint _catalogWorld;
    private readonly HuntWorldPicker _worldPicker = new();
    private readonly uint[] _singleWorldBuffer = new uint[1];
    private long _nextCatalogRefresh;

    public HuntFinderUI(HuntAutomationManager automation, Configuration config)
    {
        _automation = automation; _config = config;
        _options.SmartTeleport = config.HuntFinderSmartTeleport;
        _options.TeleportSeconds = config.HuntFinderTeleportSeconds;
        _options.AdaptiveDetection = config.HuntFinderAdaptiveDetection;
        _options.UseRecordedHunts = config.HuntFinderUseRecordedHunts;
        _options.RecheckMissingOnce = config.HuntFinderRecheckMissingOnce;
        _options.RouteMode = Enum.IsDefined(config.HuntFinderRouteMode)
            ? config.HuntFinderRouteMode : PatrolRouteMode.DRCoverage;
        if (_options.RouteMode is PatrolRouteMode.DRCoverage or PatrolRouteMode.RecordedPatrol)
        { _options.RankA = true; _options.RankB = false; _options.Mount = true; _options.Takeoff = true; }
    }
    public void Open()
    {
        _open = true;
        if (_selectedMaps.Count == 0 && _automation.GetMaps(_options.RouteMode).Any(m => m.TerritoryId == _automation.Context.Territory))
            _selectedMaps.Add(_automation.Context.Territory);
    }

    internal void ToggleWindow()
    {
        if (_open) _open = false;
        else Open();
    }

    private void StartPatrol()
    {
        if (_automation.CrystalTravelPending) { _feedback = _automation.CrystalTravelStatus; return; }
        var current = _automation.Context.Territory;
        var routes = _options.RouteMode == PatrolRouteMode.RecordedPatrol
            ? Enumerable.Empty<PatrolRoute>()
            : _automation.GetMaps(_options.RouteMode).Where(m => _selectedMaps.Contains(m.TerritoryId))
                .OrderByDescending(m => m.TerritoryId == current).ThenBy(m => m.Expansion).ThenBy(m => m.TerritoryId);
        _options.ExpansionFilter = _expansion;
        _options.Worlds = _config.HuntFinderMultiWorld
            ? (_config.HuntFinderWorlds ??= new()).Select(_worldCatalog.Find).OfType<HuntTrainWorld>().ToList() : new();
        if (_options.RouteMode == PatrolRouteMode.DRCoverage && _automation.CoverageDataError.Length > 0) _feedback = _automation.CoverageDataError;
        else if (_config.HuntFinderMultiWorld && _options.Worlds.Count != _config.HuntFinderWorlds.Distinct().Count())
            _feedback = "部分已选服务器已不可用，请清空后重新勾选";
        else if (_config.HuntFinderMultiWorld && (!_options.RankA || _options.Worlds.Count == 0))
            _feedback = "多服务器找怪请勾选 A 怪，并按执行顺序勾选至少一个服务器";
        else { _feedback = string.Empty; _automation.Session.Start(routes, _options, Environment.TickCount64); }
    }

    private bool MatchesExpansion(PatrolRoute map) => _expansion < 0 || map.Expansion == _expansion;

    private void SelectVisibleMaps(IReadOnlyList<PatrolRoute> maps)
    {
        foreach (var map in maps)
            if (MatchesExpansion(map)) _selectedMaps.Add(map.TerritoryId);
    }

    private void SetRouteMode(PatrolRouteMode mode)
    {
        if (_automation.Session.Active || _options.RouteMode == mode) return;
        _options.RouteMode = _config.HuntFinderRouteMode = mode;
        if (mode is PatrolRouteMode.DRCoverage or PatrolRouteMode.RecordedPatrol)
        { _options.RankA = true; _options.RankB = false; _options.Mount = true; _options.Takeoff = true; }
        if (mode != PatrolRouteMode.RecordedPatrol)
        {
            var maps = _automation.GetMaps(mode);
            _selectedMaps.IntersectWith(maps.Select(map => map.TerritoryId));
            if (_selectedMaps.Count == 0 && maps.Any(map => map.TerritoryId == _automation.Context.Territory))
                _selectedMaps.Add(_automation.Context.Territory);
            if (_expansion >= 0 && !maps.Any(map => map.Expansion == _expansion)) _expansion = -1;
        }
        _feedback = string.Empty;
        _config.Save();
    }

    internal static string RouteModeLabel(PatrolRouteMode mode) => mode switch
    {
        PatrolRouteMode.DRCoverage => "DR 巡航",
        PatrolRouteMode.RecordedPatrol => "巡逻模式",
        _ => "预设点位",
    };

    private string RecordedPatrolSummary()
    {
        IReadOnlyList<uint> worlds;
        if (_config.HuntFinderMultiWorld)
        {
            worlds = _config.HuntFinderWorlds ??= new();
            if (worlds.Count == 0) return "等待角色登录以读取已记录 A 怪点位。";
        }
        else
        {
            var currentWorld = _automation.Context.World;
            if (currentWorld == 0) return "等待角色登录以读取已记录 A 怪点位。";
            _singleWorldBuffer[0] = currentWorld;
            worlds = _singleWorldBuffer;
        }
        _automation.GetRecordedPatrolCounts(worlds, _expansion, out var worldHits, out var mapCount, out var total);
        return total == 0
            ? "当前范围内没有未击杀的已记录 A 怪点位。"
            : $"将巡逻 {worldHits} 个服务器、{mapCount} 张地图上的 {total} 个存活 A 怪记录；确认丢失后标为已击杀（不删除）。";
    }

    private void RefreshWorlds()
    {
        var current = _automation.Context.World;
        var now = Environment.TickCount64;
        if (current == 0 || now < _nextCatalogRefresh || (_catalogWorld == current && _worldCatalog.Worlds.Count > 0)) return;
        var worlds = MapHelpers.GetImportableWorlds(current, out var chineseRegion);
        _worldCatalog = new HuntFinderWorldCatalog(worlds, chineseRegion);
        _catalogWorld = current;
        _nextCatalogRefresh = now + 3000;
    }

    private static readonly NativeFormChoice[] TravelChoices =
    {
        new(nameof(HuntWorldTravelProvider.DR), "DR"),
        new(nameof(HuntWorldTravelProvider.Lifestream), "Lifestream"),
    };
    private HuntWorldTravelProvider TravelProvider => _config.HuntFinderTravelProvider == HuntWorldTravelProvider.Lifestream
        ? HuntWorldTravelProvider.Lifestream : HuntWorldTravelProvider.DR;
    private string TravelHelp => TravelProvider == HuntWorldTravelProvider.Lifestream
        ? "安装并启用 Lifestream 后可跨服找怪。" : "在 Daily Routines 中启用「快捷跨界传送」。";

    private void SetTravelProvider(string id)
    {
        if (_automation.Session.Active || !_config.HuntFinderMultiWorld) return;
        if (!Enum.TryParse<HuntWorldTravelProvider>(id, out var next) || !Enum.IsDefined(next) ||
            next.ToString() != id || next == _config.HuntFinderTravelProvider) return;
        _config.HuntFinderTravelProvider = next;
        _config.Save();
    }

    private void OpenTravelHelp()
    {
        var url = TravelProvider == HuntWorldTravelProvider.Lifestream
            ? "https://github.com/NightmareXIV/Lifestream"
            : "https://github.com/Dalamud-DailyRoutines/DailyRoutines";
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void DrawWorldSelection()
    {
        var enabled = _config.HuntFinderMultiWorld;
        if (ImGui.Checkbox("多服找怪（按勾选顺序）", ref enabled))
        { _config.HuntFinderMultiWorld = enabled; _config.Save(); }
        if (!enabled) return;
        var provider = TravelProvider.ToString();
        ImGui.SetNextItemWidth(Math.Max(120 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X - 90 * ImGuiHelpers.GlobalScale));
        if (ImGui.BeginCombo("跨服方式", provider))
        {
            foreach (var choice in TravelChoices)
                if (ImGui.Selectable(choice.Label, choice.Id == provider)) SetTravelProvider(choice.Id);
            ImGui.EndCombo();
        }
        ImGui.TextWrapped(TravelHelp);
        if (ImGui.SmallButton("下载说明")) OpenTravelHelp();
        var error = _automation.WorldTravelError;
        if (error.Length != 0) ImGui.TextWrapped(error);
        if (ImGui.SmallButton("刷新服务器列表")) { _catalogWorld = 0; _nextCatalogRefresh = 0; }
        RefreshWorlds();
        if (MapHelpers.WorldCatalogError.Length != 0) ImGui.TextWrapped(MapHelpers.WorldCatalogError);
        var order = _config.HuntFinderWorlds ??= new();
        if (_worldPicker.Draw(_worldCatalog,_automation.Context.World,order,ImGuiHelpers.GlobalScale)) _config.Save();
    }
}
