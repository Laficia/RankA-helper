using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using HuntHelper.Gui.Native;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace HuntHelper.Gui;

public partial class HuntTrainUI
{
    internal Func<IDisposable>? CopyLabelFont { get; set; }
    private readonly CompactTrainColumnResize _compactColumn = new();
    private readonly CompactTrainColumnResize _compactLocationColumn = new(defaultWidth: 128);
    private readonly CompactTrainToolbar _compactToolbar = new();
    private readonly List<HuntTrainMob> _compactRows = new();
    private readonly HashSet<uint> _compactWorlds = new();
    private bool _applyCompactWindowBounds;
    private bool _compactWasLeading;
    private (Vector2 Size, Vector2 Position)? _temporaryLeaderBounds;
    private string CompactWindowTitle => _isS ? "S车###SRankWindow" : "A车###HuntTrainWindow";

    public void DrawHuntTrainWindow()
    {
        if (!_huntTrainWindowVisible)
        {
            _rowDrag.Cancel();
            _compactColumn.Cancel();
            _compactLocationColumn.Cancel();
            _compactToolbar.Cancel();
            if (_nativePanel != null) DrawNativeDialogs();
            SaveCompactWindowBounds();
            return;
        }
        var scale = ImGuiHelpers.GlobalScale;
        using var polish = TrainTheme.Polish(scale);
        var (current, worlds, view) = PrepareTrainTabs();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 8) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 5) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(4, 8) * scale);
        var leading = _isS && _settings.STrainLeaderEnabled;
        if (leading != _compactWasLeading || _applyCompactWindowBounds)
        {
            // A freshly installed 520x300 S window has no room left for stops below the open panel.
            // Keep the original bounds for saving and restore them unless the user resized the window.
            var restore = _temporaryLeaderBounds.HasValue;
            _temporaryLeaderBounds = leading && !_applyCompactWindowBounds
                ? CompactTrainLeader.ExpandedBounds(_huntTrainWindowSize, _huntTrainWindowPos, scale) : null;
            _applyCompactWindowBounds |= restore || _temporaryLeaderBounds.HasValue;
            _compactWasLeading = leading;
        }
        var bounds = _temporaryLeaderBounds ?? (Size: _huntTrainWindowSize, Position: _huntTrainWindowPos);
        var drawWindow = HuntTrainWindowLayout.Begin(CompactWindowTitle, ref _huntTrainWindowVisible,
            bounds.Size, bounds.Position, scale, _applyCompactWindowBounds);
        _applyCompactWindowBounds = false;
        NativeTrainRequest? leaderRequest = null;
        if (drawWindow)
        {
            var actual = (Size: ImGui.GetWindowSize(), Position: ImGui.GetWindowPos());
            if (_temporaryLeaderBounds == null || actual.Size != bounds.Size)
            {
                _temporaryLeaderBounds = null;
                (_huntTrainWindowSize, _huntTrainWindowPos) = actual;
            }
            else if (actual.Position != bounds.Position)
            {
                _huntTrainWindowPos = actual.Position;
                _temporaryLeaderBounds = actual;
            }
            var leader = _isS ? GetLeaderView() : null;
            if (DrawCompactHeader(scale, leader))
                leaderRequest = new(NativeTrainAction.LeaderToggle);
            if (leader is { Enabled: true } && CompactTrainLeader.Draw(leader, scale, copyFont: CopyLabelFont) is { } action)
                leaderRequest = new(action, Key: leader.CurrentKey);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 5) * scale);
            view = DrawWorldTabs(current, worlds, view);
            view = DrawVersionTabs(view);
            ImGui.PopStyleVar();
            ImGui.Separator();
            DrawCompactRows(scale, view, leader?.Enabled == true);
            DrawCompactToolbar(scale);
            DrawCompactStatus(scale, leader);
            var message = _trainManager.ActionError ?? (_trainActionMessage.Length > 0 ? _trainActionMessage : _automation.CrystalTravelStatus);
            if (message.Length > 0) ImGui.TextWrapped(message);
            if (_trainManager.PersistenceError is { } error) ImGui.TextWrapped($"记录文件异常：{error}");
        }
        else { _rowDrag.Cancel(); _compactColumn.Cancel(); _compactLocationColumn.Cancel(); _compactToolbar.Cancel(); }
        HuntTrainWindowLayout.End(); ImGui.PopStyleVar(4);
        // Advancing can change the active world and record. Finish drawing the original snapshot first.
        if (leaderRequest != null) NativeDispatch(leaderRequest);
        DrawNativeDialogs();
        SaveCompactWindowBounds();
    }

    private void SaveCompactWindowBounds()
    {
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && (_huntTrainWindowSize != _savedWindowSize || _huntTrainWindowPos != _savedWindowPos))
        { SaveSettings(); _config.Save(); _savedWindowSize = _huntTrainWindowSize; _savedWindowPos = _huntTrainWindowPos; }
    }

    private bool DrawCompactHeader(float scale, TrainLeaderView? leader)
    {
        const ImGuiTableFlags flags = ImGuiTableFlags.NoPadOuterX | ImGuiTableFlags.NoPadInnerX;
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, Vector2.Zero);
        if (!ImGui.BeginTable("CompactTrainHeader", 2, flags))
        {
            ImGui.PopStyleVar();
            return false;
        }
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var height = 28 * scale;
        ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("##settings", ImGuiTableColumnFlags.WidthFixed, height + 6 * scale + spacing);
        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);

        string finder = _isS ? "狭缝点位" : "找怪";
        string otherRank = _isS ? "A车" : "S车";
        var neutral = new TrainTheme(TrainButtonTone.Neutral);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(4, 5) * scale);
        float MinWidth(string label) => MathF.Ceiling(ImGui.CalcTextSize(label).X + 2 * ImGui.GetStyle().FramePadding.X);
        float finderMin = MinWidth(finder);
        float functionMin = MinWidth("功能");
        float otherMin = MinWidth(otherRank);
        float gaps = 2 * spacing;
        float minimum = finderMin + functionMin + otherMin + gaps;
        float preferred = 242 * scale + gaps;
        float available = ImGui.GetContentRegionAvail().X;
        float right = ImGui.GetCursorScreenPos().X + available;
        float toggleWidth = leader == null ? 0 : CompactTrainLeader.ToggleWidth(scale);
        float reserved = leader != null && minimum + spacing + toggleWidth <= available ? toggleWidth + spacing : 0;
        float fraction = Math.Clamp((available - reserved - minimum) / Math.Max(1, preferred - minimum), 0, 1);
        bool first = true;
        bool Button(TrainTheme theme, string label, float min, float ideal)
        {
            float width = MathF.Floor(min + Math.Max(0, ideal * scale - min) * fraction);
            if (!first && ImGui.GetItemRectMax().X + spacing + width <= right + .5f)
                ImGui.SameLine();
            first = false;
            return theme.Button(label, new Vector2(width, height));
        }

        var world = DisplayWorldId;
        if (Button(new TrainTheme(TrainButtonTone.Accent), finder, finderMin, 88))
            NativeDispatch(new(_isS ? NativeTrainAction.NarrowRift : NativeTrainAction.Finder, world));
        if (Button(neutral, "功能", functionMin, 68)) _toggleMacros?.Invoke();
        if (Button(neutral, otherRank, otherMin, 86)) _toggleOther?.Invoke();
        var toggle = false;
        if (leader != null)
        {
            if (ImGui.GetItemRectMax().X + spacing + toggleWidth <= right + .5f)
                ImGui.SameLine();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - toggleWidth));
            toggle = CompactTrainLeader.Toggle(leader.Enabled, scale, new(toggleWidth, height));
        }
        ImGui.PopStyleVar();

        ImGui.TableSetColumnIndex(1);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + spacing);
        ImGui.PushFont(UiBuilder.IconFont);
        var settingsClicked = neutral.Button(FontAwesomeIcon.Cog.ToIconString() + "###CompactTrainSettings", new Vector2(height + 6 * scale, height));
        ImGui.PopFont();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("设置");
        if (settingsClicked) NativeDispatch(new(NativeTrainAction.Settings, world));
        ImGui.EndTable();
        ImGui.PopStyleVar();
        return toggle;
    }

    private void DrawCompactRows(float scale, TrainView view, bool leading)
    {
        _compactRows.Clear();
        _compactWorlds.Clear();
        var visible = view.Visible;
        var missing = _settings.HuntTrainShowMissingRoster && _rosterSnapshot != null ? _rosterSnapshot.Missing : Array.Empty<HuntRosterSlot>();
        bool showStatus = _trainManager.ActionError != null || _trainActionMessage.Length > 0 || _automation.CrystalTravelStatus.Length > 0 || _trainManager.PersistenceError != null;
        float footerHeight = CompactTrainToolbar.Height(scale) + (showStatus ? 60 : 38) * scale;
        float height = Math.Max(42 * scale, ImGui.GetContentRegionAvail().Y - footerHeight);
        if (visible.Count == 0 && missing.Count == 0)
        {
            _rowDrag.Cancel();
            _compactColumn.Cancel();
            _compactLocationColumn.Cancel();
            ImGui.TextDisabled("暂无记录");
            ImGui.Dummy(new(0, Math.Max(0, ImGui.GetContentRegionAvail().Y - footerHeight)));
            return;
        }
        var records = _mobList;
        var mobs = _compactRows;
        bool mergedS = _isS && AllWorldsSelected;
        float worldWidth = mergedS ? 62 * scale : 0;
        foreach (var index in visible)
        {
            var mob = records[index];
            mobs.Add(mob);
            if (AllWorldsSelected && _compactWorlds.Add(mob.WorldID) && mergedS)
                worldWidth = Math.Max(worldWidth, ImGui.CalcTextSize(mob.WorldName).X);
        }
        _rowDrag.Begin($"compact/{DisplayWorldId}/{view.Selected.Label ?? "全部"}", mobs);
        float columnWidth = _compactColumn.Width(_settings.CompactMonsterColumnWidth);
        bool showLocation = _settings.CompactShowLocationColumn;
        float? locationWidth = showLocation ? _compactLocationColumn.Width(_settings.CompactLocationColumnWidth) : null;
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(3, 2) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(4, 2) * scale);
        var groupHeaders = mergedS ? 0 : _compactWorlds.Count;
        if (!CompactTrainTable.Begin(height, columnWidth, locationWidth, scale, visible.Count + missing.Count + groupHeaders,
            worldWidth, out var stackedWorld))
        {
            _rowDrag.Cancel();
            _compactColumn.Cancel();
            _compactLocationColumn.Cancel();
            ImGui.PopStyleVar(2);
            return;
        }
        var worldColumn = mergedS && !stackedWorld;
        int locationColumn = worldColumn ? 3 : 2;
        int actionColumn = locationColumn + (showLocation ? 2 : 0);
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        ImGui.TableSetColumnIndex(0); ImGui.TableHeader("怪物");
        var openColumns = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        ImGui.TableSetColumnIndex(1);
        var savedWidth = _settings.CompactMonsterColumnWidth;
        if (_compactColumn.Draw(scale, ref savedWidth))
        {
            _settings.CompactMonsterColumnWidth = savedWidth;
            _config.Save();
        }
        if (worldColumn)
        {
            ImGui.TableSetColumnIndex(2); ImGui.TableHeader("区服");
            openColumns |= ImGui.IsItemClicked(ImGuiMouseButton.Right);
        }
        if (showLocation)
        {
            ImGui.TableSetColumnIndex(locationColumn); ImGui.TableHeader("地点");
            openColumns |= ImGui.IsItemClicked(ImGuiMouseButton.Right);
            ImGui.TableSetColumnIndex(locationColumn + 1);
            var savedLocationWidth = _settings.CompactLocationColumnWidth;
            if (_compactLocationColumn.Draw(scale, ref savedLocationWidth, "地点"))
            {
                _settings.CompactLocationColumnWidth = savedLocationWidth;
                _config.Save();
            }
        }
        ImGui.TableSetColumnIndex(actionColumn);
        var buttonSize = CompactTrainTable.ActionButtonSize(scale);
        var rowAction = new TrainTheme(TrainButtonTone.Row);
        var text = TrainTheme.Color(ImGuiCol.Text);
        var mutedText = TrainTheme.Color(ImGuiCol.TextDisabled);
        var locationText = Vector4.Lerp(text, mutedText, .33f);
        var accent = ImGui.GetColorU32(Vector4.Lerp(text, TrainTheme.Color(ImGuiCol.CheckMark), .55f));
        ImGui.TableHeader("操作");
        openColumns |= ImGui.IsItemClicked(ImGuiMouseButton.Right);
        ImGui.TableSetColumnIndex(actionColumn + 1); ImGui.TableHeader("死亡");
        openColumns |= ImGui.IsItemClicked(ImGuiMouseButton.Right);
        var cellPadding = ImGui.GetStyle().CellPadding.Y;
        var rowHeight = CompactTrainTable.RowHeight(scale, stackedWorld);
        var innerHeight = rowHeight - 2 * cellPadding;
        var textOffset = Math.Max(0, (innerHeight - ImGui.GetTextLineHeight()) / 2);
        var checkOffset = Math.Max(0, (innerHeight - ImGui.GetFrameHeight()) / 2);
        var drawList = ImGui.GetWindowDrawList();
        bool changed = false;
        for (int row = 0; row < visible.Count; row++)
        {
            var index = visible[row]; var mob = mobs[row];
            if (groupHeaders > 0 && (row == 0 || mobs[row - 1].WorldID != mob.WorldID))
            {
                ImGui.TableNextRow();
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.FrameBg));
                ImGui.TableSetColumnIndex(0);
                ImGui.TextUnformatted(mob.WorldName);
            }
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight); ImGui.TableSetColumnIndex(0);
            var rowY = ImGui.GetCursorPosY();
            var rowTop = ImGui.GetCursorScreenPos().Y - cellPadding;
            if (rowTop + rowHeight <= drawList.GetClipRectMin().Y || rowTop >= drawList.GetClipRectMax().Y)
                continue;
            ImGui.PushID(NativeKey(mob));
            ImGui.SetCursorPosY(rowY + (stackedWorld ? 0 : textOffset));
            var current = leading && IsLeaderCurrent(mob);
            if (current)
            {
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.Header));
                var x = ImGui.GetCursorScreenPos().X - scale;
                drawList.AddLine(new(x, rowTop), new(x, rowTop + rowHeight), accent, 2 * scale);
            }
            var trigger = _isS ? TriggerLabel(mob) : "";
            var glyph = mob.Instance.GetInstanceGlyph();
            var name = glyph.Length == 0 ? mob.Name : mob.Name + " " + glyph;
            var origin = _isS ? ImGui.GetCursorScreenPos() : default;
            var nameWidth = _isS ? ImGui.GetContentRegionAvail().X : 0;
            var icon = CompactTrainTable.TriggerButton(scale, name, trigger);
            var rowText = mob.Dead ? mutedText : text;
            ImGui.PushStyleColor(ImGuiCol.Text, rowText);
            if (_rowDrag.Selectable(mob, _isS ? "##Name" : name, _selectedIndex == index, rowTop, rowHeight,
                stackedWorld ? new Vector2(0, innerHeight) : default) && !icon.Hovered)
                SelectRecordAndOpenMap(index);
            ImGui.PopStyleColor();
            if (_isS)
                CompactTrainTable.DrawSName(origin, nameWidth, scale, name, stackedWorld ? mob.WorldName : null,
                    icon, ImGui.GetColorU32(rowText), ImGui.GetColorU32(mob.Dead ? mutedText : locationText),
                    mob.Dead ? ImGui.GetColorU32(mutedText) : accent);
            if (icon.Clicked && !_rowDrag.Dragging) OpenTriggerThanks(mob);
            if (!icon.Hovered && !_rowDrag.Dragging && ImGui.IsItemHovered())
            {
                var title = _isS ? $"{name} · {mob.WorldName}\n" : "";
                if (trigger.Length > 0) title += $"触发人：{trigger}\n";
                ImGui.SetTooltip(title + MapHelpers.GetMapName(mob.TerritoryID) + "\n" + HuntRecordInfo.Describe(mob));
            }
            if (ImGui.BeginPopupContextItem("CompactRowMenu"))
            {
                if (_isS && ImGui.MenuItem(trigger.Length > 0 ? "修改触发人" : "填写触发人")) OpenTriggerEditor(mob);
                if (!_isS && ImGui.MenuItem("选择")) _selectedIndex = index;
                if (ImGui.MenuItem("查看地图")) _trainManager.OpenMap(mob, true);
                if (ImGui.MenuItem("上移", enabled: row > 0 && (mergedS || mobs[row - 1].WorldID == mob.WorldID))) MoveBy(-1);
                if (ImGui.MenuItem("下移", enabled: row + 1 < mobs.Count && (mergedS || mobs[row + 1].WorldID == mob.WorldID))) MoveBy(1);
                if (ImGui.MenuItem("删除记录")) { if (_navigation.IsMovingTo(mob)) _navigation.Stop(); ApplyTrainChange(() => _trainManager.TrainRemove(mob)); changed = true; }
                ImGui.EndPopup();

                void MoveBy(int offset)
                {
                    if (mergedS)
                    {
                        var order = mobs.ToArray();
                        (order[row], order[row + offset]) = (order[row + offset], order[row]);
                        ApplyTrainChange(() => ReorderSAll(mobs, order));
                    }
                    else ApplyTrainChange(() => _trainManager.SwapTrainMobs(mob, mobs[row + offset]));
                    changed = true;
                }
            }
            if (worldColumn)
            {
                ImGui.TableSetColumnIndex(2);
                ImGui.SetCursorPosY(rowY + textOffset);
                ImGui.TextColored(mob.Dead ? mutedText : locationText, mob.WorldName);
            }
            if (showLocation)
            {
                ImGui.TableSetColumnIndex(locationColumn);
                ImGui.SetCursorPosY(rowY + textOffset);
                var map = MapHelpers.GetMapName(mob.TerritoryID);
                ImGui.PushStyleColor(ImGuiCol.Text, mob.Dead ? mutedText : locationText);
                if (ImGui.Selectable(map + "##location")) _trainManager.OpenMap(mob, true);
                ImGui.PopStyleColor();
                openColumns |= ImGui.IsItemClicked(ImGuiMouseButton.Right);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(_isS ? map : $"{map}\n点击查看地图，右键可隐藏地点列");
            }
            ImGui.TableSetColumnIndex(actionColumn);
            if (stackedWorld) ImGui.SetCursorPosY(rowY + (innerHeight - buttonSize.Y) / 2);
            var teleportProblem = _automation.GetHuntTeleportProblem(mob, !_isS);
            var travelLabel = _automation.IsTravelTarget(mob) ? "取消" : "传送";
            if (DrawCompactAction(rowAction, travelLabel, buttonSize, teleportProblem.Length == 0, TeleportTooltip(mob, teleportProblem)))
                TeleportRecord(mob, false);
            ImGui.SameLine();
            var reason = GetMoveProblem(mob);
            if (DrawCompactAction(rowAction, "移动", buttonSize, reason.Length == 0, reason.Length == 0 ? "使用 vnavmesh 前往该点位" : reason))
                _navigation.TryMoveToHunt(mob);
            ImGui.SameLine();
            if (DrawCompactAction(rowAction, "坐标", buttonSize, !mob.Dead, "发送点位预设宏")) _macros?.Send(mob, _rankLabel);
            ImGui.TableSetColumnIndex(actionColumn + 1);
            ImGui.SetCursorPosY(rowY + checkOffset);
            var dead = mob.Dead;
            if (!changed && ImGui.Checkbox("##dead", ref dead)) { _trainManager.SetDead(mob, dead); if (dead && index == _selectedIndex) SelectNext(); }
            ImGui.PopID(); if (changed) break;
        }
        if (!changed) foreach (var slot in missing)
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight); ImGui.TableSetColumnIndex(0);
            var textY = ImGui.GetCursorPosY() + textOffset;
            ImGui.SetCursorPosY(textY);
            ImGui.TextColored(new Vector4(.92f, .3f, .3f, 1), slot.Entry.Name + " · 未发现");
            if (showLocation)
            {
                ImGui.TableSetColumnIndex(locationColumn);
                ImGui.SetCursorPosY(textY);
                ImGui.TextDisabled(slot.TerritoryId == 0 ? "地图待识别" : MapHelpers.GetMapName(slot.TerritoryId));
            }
        }
        var reordered = _rowDrag.Finish(scale, mergedS ? null : static (source, target) => source.WorldID == target.WorldID);
        ImGui.EndTable();
        ImGui.PopStyleVar(2);
        if (CompactTrainTable.LocationToggleRequested(openColumns, showLocation))
        {
            _settings.CompactShowLocationColumn = !showLocation;
            _compactLocationColumn.Cancel();
            _config.Save();
        }
        if (changed) _rowDrag.Cancel();
        else if (reordered != null)
        {
            if (mergedS) ApplyTrainChange(() => ReorderSAll(mobs, reordered));
            else ApplyTrainChange(() => _trainManager.ReorderTrainMobs(mobs, reordered, AllWorldsSelected));
        }
    }

    private void DrawCompactStatus(float scale, TrainLeaderView? leader)
    {
        var recording = _trainManager.CanRecord;
        var dot = ImGui.GetCursorScreenPos() + new Vector2(4 * scale, ImGui.GetTextLineHeight() / 2);
        var draw = ImGui.GetWindowDrawList();
        if (recording) draw.AddCircleFilled(dot, 3.5f * scale, ImGui.GetColorU32(ImGuiCol.CheckMark));
        else draw.AddCircle(dot, 3.5f * scale, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 12 * scale);
        if (recording) ImGui.TextUnformatted(_trainManager.ManualARecording ? $"录制中 · {_trainManager.RecordingSummary}" : "正在录制");
        else ImGui.TextDisabled(_trainManager.RecordingSuppressed ? "巡逻中 · 暂停录制" : "录制关闭");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"当前区服：{_trainManager.GetCurrentWorld().WorldName}\n已录入 {_compactRows.Count} 条\n{HuntFinderUI.RouteModeLabel(_config.HuntFinderRouteMode)}\n{_relayStatus?.Invoke()}\n{_navigation.LastMessage}\n{_macros?.Status}");
        string progress;
        if (leader is { Enabled: true }) progress = leader.Progress;
        else
        {
            int dead = 0;
            foreach (var row in _compactRows) if (row.Dead) dead++;
            progress = $"已击杀 {dead} · 剩余 {_compactRows.Count - dead}";
        }
        var x = ImGui.GetWindowContentRegionMax().X - ImGui.CalcTextSize(progress).X;
        if (x >= ImGui.GetCursorPosX() + 12 * scale + ImGui.GetItemRectSize().X + ImGui.GetStyle().ItemSpacing.X)
            ImGui.SameLine();
        ImGui.SetCursorPosX(Math.Max(x, ImGui.GetCursorPosX()));
        ImGui.TextColored(Vector4.Lerp(TrainTheme.Color(ImGuiCol.Text), TrainTheme.Color(ImGuiCol.TextDisabled), .33f), progress);
    }

    private void DrawCompactToolbar(float scale)
    {
        ImGui.Separator();
        var order = _settings.HuntTrainToolbarOrder ??= new();
        var clicked = _compactToolbar.Draw(order, scale, DrawCompactToolIcon, out var reordered);
        ImGui.Separator();
        if (reordered) _config.Save();
        if (clicked is not { } action) return;
        if (action == NativeTrainAction.Clear) ClearDisplayedRecords(VisibleMobs);
        else NativeDispatch(new(action, DisplayWorldId));
    }

    private bool DrawCompactToolIcon(NativeTrainAction action, Vector2 size)
    {
        var (icon, description) = action switch
        {
            NativeTrainAction.ClearDead => (FontAwesomeIcon.History, $"清理死亡\n只删除所有服务器中「死亡」已勾选的 {_rankLabel} 怪，可撤销。"),
            NativeTrainAction.Revive => (FontAwesomeIcon.Syringe, "恢复存活\n清除当前标签中记录的死亡标记。"),
            NativeTrainAction.Backups => (FontAwesomeIcon.Archive, "备份与撤销\n点击查看备份，再点关闭。"),
            NativeTrainAction.ToggleHuntMap => (FontAwesomeIcon.Map, "狩猎地图\n单击打开或关闭 /hh 狩猎地图。"),
            NativeTrainAction.Recording when _trainManager.RecordingSuppressed => (FontAwesomeIcon.Pause, "巡逻中暂停录制，结束后恢复之前的录制状态。"),
            NativeTrainAction.Recording when !_isS && !_patrolActive() =>
                _trainManager.RecordTrain ? (FontAwesomeIcon.Pause, "左键停止录制，右键重选服务器和版本。")
                : (FontAwesomeIcon.Play, "左键录制当前服、当前地图版本的 A 怪。\n右键自选服务器和版本。"),
            NativeTrainAction.Recording when _trainManager.RecordTrain => (FontAwesomeIcon.Pause, "停止录制\n停止扫描录入，保留已有车序。"),
            NativeTrainAction.Recording => (FontAwesomeIcon.Play, "开始录制\n将扫描到的怪物保存到当前所在服务器。"),
            NativeTrainAction.Clear => (FontAwesomeIcon.Skull, AllWorldsSelected ? "清空当前标签\n删除全部服务器中当前版本标签的记录，包括未勾选死亡的记录。可撤销。" : "清空当前标签\n删除当前服务器、当前标签的记录，包括未勾选死亡的记录。可撤销。"),
            NativeTrainAction.Export => (FontAwesomeIcon.SignOutAlt, "导出\n点击选择车序导出范围，再点关闭。"),
            _ => (FontAwesomeIcon.SignInAlt, "导入\n从剪贴板读取狩猎车序代码。"),
        };
        var theme = new TrainTheme(TrainButtonTone.Accent);
        ImGui.PushFont(UiBuilder.IconFont);
        var clicked = theme.Button($"{icon.ToIconString()}###CompactTrainTool{(uint)action}", size);
        ImGui.PopFont();
        if (!_isS && action == NativeTrainAction.Recording && ImGui.IsItemClicked(ImGuiMouseButton.Right))
            ToggleRecording(custom: true);
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) ImGuiUtil.ImGui_HoveredToolTip(description);
        return clicked;
    }

    private static bool DrawCompactAction(TrainTheme theme, string label, Vector2 size, bool enabled, string hint)
    {
        ImGui.BeginDisabled(!enabled);
        var clicked = theme.Button(label, size);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(hint);
        return clicked;
    }
}
