using Dalamud.Bindings.ImGui;
using HuntHelper.Gui.Native;
using HuntHelper.Gui.Resource;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui;

public partial class HuntTrainUI
{
    internal bool NativePresentation { get; set; }
    private string? _nativePanel;
    private string? _nativePopup;
    private bool _focusTrainSettings;
    private List<HuntTrainMob>? _nativeClearRecords;
    private uint? _nativeClearWorld;
    private string _nativeClearLabel = "";
    private string _nativeClearToken = "";
    private bool _nativeClearAll;
    private readonly HashSet<uint> _nativeVisitedWorlds = new();
    private static string NativeKey(HuntTrainMob mob) => $"{mob.WorldID}/{mob.TerritoryID}/{mob.MapID}/{mob.MobID}/{mob.Instance}";

    private static uint VersionKey(int? version) => version.HasValue ? (uint)version.Value : uint.MaxValue;

    // Both presentations need tab synchronization, but only native windows need native rows and labels.
    private (HuntTrainWorld Current, IReadOnlyList<HuntTrainWorld> Worlds, TrainView View) PrepareTrainTabs()
    {
        var current = _trainManager.GetCurrentWorld();
        var worlds = _trainManager.GetWorlds();
        EnsureVisibleWorld(worlds, current.WorldID);
        _settings.HuntTrainWorldTabOrder ??= new();
        var worldOrder = _settings.HuntTrainWorldTabOrder;
        if (WorldTabOrder.Synchronize(worldOrder, worlds.Select(w => w.WorldID))) _config.Save();
        var world = DisplayWorldId;
        // Optional placeholders only fill missing hunts in expansions with real records.
        _versions.ShowEmptyRosters = false;
        var groups = _versions.Groups(_mobList);
        var orderChanged = false;
        if (!_settings.NativeVersionOrderInitialized)
        {
            foreach (var savedOrder in _settings.HuntTrainVersionTabOrders.Values)
                if (savedOrder.Remove(uint.MaxValue)) { savedOrder.Insert(0, uint.MaxValue); orderChanged = true; }
            _settings.NativeVersionOrderInitialized = true; orderChanged = true;
        }
        if (!_settings.HuntTrainVersionTabOrders.TryGetValue(world, out var versionOrder))
            _settings.HuntTrainVersionTabOrders[world] = versionOrder = new();
        var hadAll = versionOrder.Contains(uint.MaxValue);
        orderChanged |= WorldTabOrder.Synchronize(versionOrder, groups.Select(g => VersionKey(g.Version)));
        if (!hadAll && versionOrder.Remove(uint.MaxValue)) { versionOrder.Insert(0, uint.MaxValue); orderChanged = true; }
        if (orderChanged) _config.Save();
        if (_nativeVisitedWorlds.Add(world)) _versions.Select(world, null);
        var view = ResolveTrainView(groups);
        ClampSelection(view.Visible);
        return (current, worlds, view);
    }

    internal NativeTrainSnapshot NativeSnapshot()
    {
        var (current, worlds, view) = PrepareTrainTabs();
        var world = DisplayWorldId;
        var worldOrder = _settings.HuntTrainWorldTabOrder;
        var versionOrder = _settings.HuntTrainVersionTabOrders[world];
        var records = _mobList;
        var (groups, selected, visible) = view;
        var version = selected.Version;
        var nativeVisible = _huntTrainWindowVisible && NativePresentation;
        var leader = nativeVisible ? GetLeaderView() : null;
        var rows = (nativeVisible ? visible : Enumerable.Empty<int>()).Select(index =>
        {
            var mob = records[index];
            var mapName = MapHelpers.GetMapName(mob.TerritoryID);
            var tooltip = HuntRecordTooltip.Format(mob, mapName);
            var reason = GetMoveProblem(mob);
            var teleportProblem = _automation.GetHuntTeleportProblem(mob, !_isS);
            return new NativeTrainRow(NativeKey(mob), mob.TerritoryID, mob.Instance, mapName,
                mob.Name, false, mob.Dead, index == _selectedIndex, teleportProblem.Length == 0, reason.Length == 0,
                reason, tooltip.Text,
                TeleportTooltip(mob, teleportProblem), mob.WorldID, mob.WorldName,
                IsLeaderCurrent(mob), TriggerLabel(mob), _automation.IsTravelTarget(mob), tooltip.Origin, tooltip.Update);
        }).ToList();
        if (!AllWorldsSelected && rows.Count > 0 && _settings.HuntTrainShowMissingRoster && version is >= 2)
        {
            var roster = _roster.Snapshot(world, version.Value, records, territory => _automation.GetMapInstances(world, territory));
            rows.AddRange(roster.Missing.Select(slot => new NativeTrainRow("", slot.TerritoryId, slot.Instance,
                slot.TerritoryId == 0 ? "地图待识别" : MapHelpers.GetMapName(slot.TerritoryId), slot.Entry.Name,
                true, false, false, false, false, "尚未发现", "该服务器、该分线尚无此怪记录", WorldId: world)));
        }
        var status = new[] { _relayStatus?.Invoke(), _macros?.Status, _navigation.LastMessage, _automation.CrystalTravelStatus, _trainActionMessage, _trainManager.ActionError }
            .LastOrDefault(message => !string.IsNullOrWhiteSpace(message)) ?? "";
        return new(nativeVisible, _rankLabel, world, current.WorldName, NearbyPlayersText, _trainManager.CanRecord,
            _patrolActive(), _navigation.OwnsMovement, status,
            worldOrder.Select(id => worlds.First(w => w.WorldID == id)).Select(w => new NativeTrainTab(w.WorldID, $"{w.WorldName} ({w.Count})", w.WorldID == world)).ToArray(),
            versionOrder.Select(id => groups.First(g => VersionKey(g.Version) == id)).Select(g => new NativeTrainTab(VersionKey(g.Version), g.DisplayLabel, g.Version == version)).ToArray(), rows,
            _nativeClearRecords == null ? null : new NativeClearSnapshot(_nativeClearToken, _rankLabel, _nativeClearLabel,
                _nativeClearRecords.Count, _nativeClearRecords.Select(m => m.WorldID).Distinct().Count(), _nativeClearAll), AllWorldsSelected, leader, _trainManager.RecordingSuppressed, _trainManager.RecordingSummary);
    }

    internal void NativeDispatch(NativeTrainRequest request)
    {
        if (request.Action is >= NativeTrainAction.LeaderToggle and <= NativeTrainAction.LeaderUndo)
        {
            DispatchLeader(request);
            return;
        }
        if (request.Action == NativeTrainAction.Close) { CancelNativeClear(); _huntTrainWindowVisible = false; return; }
        if (request.Action is NativeTrainAction.ConfirmClear or NativeTrainAction.CancelClear)
        {
            if (_nativeClearRecords == null || request.Key != _nativeClearToken) return;
            if (request.Action == NativeTrainAction.ConfirmClear) ConfirmNativeClear(); else CancelNativeClear();
            return;
        }
        if (request.Action == NativeTrainAction.World) { SelectDisplayedWorld(request.World); return; }
        if (request.Action == NativeTrainAction.AllWorlds) { SelectAllWorlds(); return; }
        if (request.Action == NativeTrainAction.Finder) { _toggleFinder(); return; }
        // Recording belongs to the train, even if the displayed tab changed since the native snapshot.
        if (request.Action == NativeTrainAction.Recording) { ToggleRecording(request.Value); return; }
        if (request.Action == NativeTrainAction.NarrowRift) { ToggleRiftWindow(); return; }
        if (request.Action == NativeTrainAction.StopMovement)
        {
            if (!_patrolActive() && _navigation.OwnsMovement) _navigation.Stop();
            return;
        }
        if (request.Action == NativeTrainAction.ToggleHuntMap) { _toggleHuntMap(); return; }
        if (request.Action == NativeTrainAction.Macros) { _toggleMacros?.Invoke(); return; }
        if (request.Action == NativeTrainAction.OtherRank) { _toggleOther?.Invoke(); return; }
        if (request.Action == NativeTrainAction.Export) { _exportWindow.Toggle(); return; }
        if (request.Action == NativeTrainAction.Backups)
        {
            _backupWindow.Toggle();
            if (!_backupWindow.IsOpen) { _pendingRestore = null; _openRestore = false; }
            return;
        }
        // Discard stale row actions if the player changes tabs before a native click is processed.
        if (request.World != DisplayWorldId) return;
        var index = _mobList.FindIndex(m => NativeKey(m) == request.Key);
        var mob = index >= 0 ? _mobList[index] : null;
        if (mob != null && !VisibleIndices.Contains(index)) return;
        switch (request.Action)
        {
            case NativeTrainAction.Version:
                if (uint.TryParse(request.Key, out var key)) _versions.Select(request.World, key == uint.MaxValue ? null : (int)key);
                _trainActionMessage = ""; break;
            case NativeTrainAction.EditTrigger when _isS && mob != null: OpenTriggerEditor(mob); break;
            case NativeTrainAction.ThankTrigger when _isS && mob != null: OpenTriggerThanks(mob); break;
            case NativeTrainAction.Select when mob != null:
                SelectRecordAndOpenMap(index); break;
            case NativeTrainAction.SelectOnly when mob != null: _selectedIndex = index; break;
            case NativeTrainAction.Map when mob != null: _trainManager.OpenMap(mob, true); break;
            case NativeTrainAction.Teleport when mob != null: TeleportRecord(mob, _openMap); break;
            case NativeTrainAction.Move when mob != null && GetMoveProblem(mob).Length == 0:
                _navigation.TryMoveToHunt(mob); break;
            case NativeTrainAction.Coordinates when mob != null: _selectedIndex = index; _macros?.Send(mob, _rankLabel); break;
            case NativeTrainAction.Dead when mob != null:
                _trainManager.SetDead(mob, request.Value); if (mob.Dead && index == _selectedIndex) SelectNext(); break;
            case NativeTrainAction.Import:
                var code = ""; try { code = ImGui.GetClipboardText(); } catch { }
                _trainManager.Import(code); _nativePanel = "导入";
                _nativePopup = $"{GuiResources.HuntTrainGuiText["ImportWindowTitle"]}##popup"; break;
            case NativeTrainAction.Settings:
                _nativePanel = "设置";
                _focusTrainSettings = true;
                break;
            case NativeTrainAction.ClearDead: ClearDeadAcrossWorlds(); break;
            case NativeTrainAction.Revive:
                var count = _trainManager.RestoreRecords(VisibleMobs, AllWorldsSelected);
                _trainActionMessage = _trainManager.ActionError ?? $"已恢复 {count} 条记录为存活"; break;
            case NativeTrainAction.Clear:
                RequestNativeClear(); break;
            case NativeTrainAction.ClearAll:
                RequestNativeClear(allWorlds: true); break;
            case NativeTrainAction.ClearVersion:
                if (uint.TryParse(request.Key, out var clearVersion))
                {
                    var group = _versions.Groups(_mobList).Find(g => (g.Version.HasValue ? (uint)g.Version.Value : uint.MaxValue) == clearVersion);
                    if (group.Count > 0) ClearVersionTab(group.Version);
                }
                break;
            case NativeTrainAction.RowUp when mob != null:
            case NativeTrainAction.RowDown when mob != null:
                var indices = VisibleIndices;
                var rowPosition = indices.IndexOf(index);
                if (rowPosition < 0) break;
                var offset = rowPosition + (request.Action == NativeTrainAction.RowUp ? -1 : 1);
                if (offset < 0 || offset >= indices.Count) break;
                if (_isS && AllWorldsSelected)
                {
                    var original = VisibleMobs;
                    var moved = original.ToList();
                    (moved[rowPosition], moved[offset]) = (moved[offset], moved[rowPosition]);
                    ApplyTrainChange(() => ReorderSAll(original, moved));
                }
                else if (_mobList[indices[offset]].WorldID == mob.WorldID)
                    ApplyTrainChange(() => _trainManager.SwapTrainMobs(mob, _mobList[indices[offset]]));
                break;
            case NativeTrainAction.RemoveRow when mob != null:
                if (!VisibleMobs.Contains(mob)) break;
                if (_navigation.IsMovingTo(mob)) _navigation.Stop();
                ApplyTrainChange(() => _trainManager.TrainRemove(mob)); break;
            case NativeTrainAction.ShiftWorld:
            case NativeTrainAction.ShiftVersion:
                if (uint.TryParse(request.Key, out var tab))
                {
                    var tabOrder = request.Action == NativeTrainAction.ShiftWorld ? _settings.HuntTrainWorldTabOrder : _settings.HuntTrainVersionTabOrders[request.World];
                    if (WorldTabOrder.MoveBy(tabOrder, tab, request.Value ? 1 : -1)) _config.Save();
                }
                break;
            case NativeTrainAction.DeleteWorld:
                if (uint.TryParse(request.Key, out var deleted))
                {
                    var stop = _trainManager.GetTrainRecords(deleted).Any(_navigation.IsMovingTo);
                    if (_trainManager.DeleteWorld(deleted))
                    {
                        if (stop) _navigation.Stop();
                        _settings.HuntTrainWorldTabOrder.Remove(deleted); _selectedByWorld.Remove(deleted); _versions.Forget(deleted);
                        EnsureVisibleWorld(_trainManager.GetWorlds(), _trainManager.CurrentWorldId); _config.Save();
                    }
                }
                break;
            case NativeTrainAction.ReorderRow when mob != null:
                var currentVersion = _versions.Selected(request.World, _mobList);
                if (request.VersionTab != (currentVersion.HasValue ? (uint)currentVersion.Value : uint.MaxValue)) break;
                var target = _mobList.FirstOrDefault(m => NativeKey(m) == request.Target);
                var acrossS = _isS && AllWorldsSelected;
                if (target == null || target == mob || (!acrossS && target.WorldID != mob.WorldID)) break;
                var visible = acrossS ? VisibleMobs : VisibleMobs.Where(row => row.WorldID == mob.WorldID).ToList();
                if (!visible.Contains(target)) break;
                var reordered = visible.ToList(); reordered.Remove(mob);
                reordered.Insert(reordered.IndexOf(target) + (request.Value ? 1 : 0), mob);
                if (acrossS) ApplyTrainChange(() => ReorderSAll(visible, reordered));
                else ApplyTrainChange(() => _trainManager.ReorderTrainMobs(visible, reordered, AllWorldsSelected));
                break;
            case NativeTrainAction.ReorderWorld:
            case NativeTrainAction.ReorderVersion:
                if (uint.TryParse(request.Key, out var sourceId) && uint.TryParse(request.Target, out var targetId))
                {
                    var order = request.Action == NativeTrainAction.ReorderWorld ? _settings.HuntTrainWorldTabOrder : _settings.HuntTrainVersionTabOrders[request.World];
                    if (WorldTabOrder.MoveRelative(order, sourceId, targetId, request.Value)) _config.Save();
                }
                break;
        }
    }

    private void RequestNativeClear(bool allWorlds = false)
    {
        _nativeClearWorld = AllWorldsSelected || allWorlds ? null : DisplayWorldId;
        _nativeClearAll = allWorlds;
        _nativeClearToken = Guid.NewGuid().ToString("N");
        _nativeClearRecords = allWorlds ? _trainManager.GetAllTrainRecords() : VisibleMobs.ToList();
        var server = _nativeClearWorld.HasValue
            ? _trainManager.GetWorlds().FirstOrDefault(w => w.WorldID == _nativeClearWorld)?.WorldName ?? "当前服务器"
            : "全部服务器";
        _nativeClearLabel = allWorlds ? $"全部服务器 / 全部版本（{_rankLabel}怪）" : $"{server} / {VersionLabel}";
    }

    private void CancelNativeClear()
    {
        _nativeClearRecords = null; _nativeClearToken = "";
    }

    private void ConfirmNativeClear()
    {
        if (_nativeClearRecords == null) return;
        var captured = _nativeClearRecords;
        var stopNavigation = captured.Any(_navigation.IsMovingTo);
        var before = _trainManager.GetAllTrainRecords().Count;
        var previousWorld = _trainManager.SelectedWorldId;
        try
        {
            if (!_nativeClearWorld.HasValue) _trainManager.RemoveRecordsAcrossWorlds(captured);
            else
            {
                _trainManager.SelectWorld(_nativeClearWorld.Value);
                _trainManager.RemoveRecords(captured, pauseRecording: true);
            }
        }
        finally { _trainManager.SelectWorld(previousWorld); }
        var removed = before - _trainManager.GetAllTrainRecords().Count;
        if (_trainManager.ActionError == null && removed > 0)
        {
            if (stopNavigation) _navigation.Stop();
            if (_nativeClearAll && !_isS && _patrolActive()) _stopPatrol();
        }
        _trainActionMessage = _trainManager.ActionError ?? $"已清除 {removed} 条记录，可在备份撤销中恢复";
        CancelNativeClear(); ClampSelection();
    }

    private void DrawNativeDialogs()
    {
        if (_trainManager.ImportFromIPC)
        {
            _trainManager.ImportFromIPC = false; _nativePanel = "导入";
            _nativePopup = $"{GuiResources.HuntTrainGuiText["ImportWindowTitle"]}##popup";
        }
        if (_nativePanel == null) return;
        using var polish = TrainTheme.Polish(ImGui.GetFontSize() / 14f);
        var open = true;
        if (_focusTrainSettings)
        {
            if (_nativePanel == "设置") ImGui.SetNextWindowFocus();
            _focusTrainSettings = false;
        }
        ImGui.SetNextWindowSize(new Vector2(420, 180), ImGuiCond.FirstUseEver);
        if (ImGui.Begin($"{(_isS ? "S 怪记录" : "狩猎车")} · {_nativePanel}###NativeTrainTools{_rankLabel}", ref open, ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (_nativePopup != null) { ImGui.OpenPopup(_nativePopup); _nativePopup = null; }
            if (_nativePanel == "设置") DrawTrainSettings();
            if (_nativePanel == "导入" && ImGui.Button("重新读取剪贴板"))
            { _trainManager.Import(ImGui.GetClipboardText()); ImGui.OpenPopup($"{GuiResources.HuntTrainGuiText["ImportWindowTitle"]}##popup"); }
            DrawImportWindowModal();
            if (_teleportManager.TeleportPluginNotFound) ImGui.OpenPopup($"{GuiResources.HuntTrainGuiText["TeleportWindowTitle"]}##ModalPopupWindowThingymajig");
            DrawTeleportPluginNotFoundModal();
        }
        ImGui.End();
        if (!open) _nativePanel = null;
    }
}
