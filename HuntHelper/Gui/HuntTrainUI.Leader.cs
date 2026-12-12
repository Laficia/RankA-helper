using Dalamud.Bindings.ImGui;
using HuntHelper.Gui.Native;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;

namespace HuntHelper.Gui;

public partial class HuntTrainUI
{
    private readonly STrainLeader? _leader;
    private readonly TrainToolWindow _leaderClock = new("S", "开怪时间", "HHSPullTime", 24);
    private string _editingStation = "", _etDraft = "";
    private bool _focusLeaderTime;

    private TrainLeaderView? GetLeaderView() =>
        _leader?.View(DateTimeOffset.UtcNow, _macros is { Busy: false });

    private bool IsLeaderCurrent(HuntTrainMob mob) => _leader is { Enabled: true } && _leader.Current == mob;
    private bool IsLeaderLater(HuntTrainMob mob) => _leader is { Enabled: true } && _leader.IsLater(mob);

    private void FollowLeader()
    {
        SelectAllWorlds();
        if (_leader?.Current is not { } current) return;
        var index = _mobList.IndexOf(current);
        if (index >= 0) _selectedIndex = index;
    }

    private void DispatchLeader(NativeTrainRequest request)
    {
        if (_leader == null || !_huntTrainWindowVisible) return;
        var now = DateTimeOffset.UtcNow;
        if (request.Action == NativeTrainAction.LeaderToggle)
        {
            _settings.STrainLeaderEnabled = !_settings.STrainLeaderEnabled;
            _config.Save();
            if (_leader.Enabled)
            {
                _leader.Refresh();
                FollowLeader();
            }
            return;
        }
        if (!_leader.Matches(request.Key))
        {
            _leader.Notify("当前站已变更，请重新选择操作", now);
            return;
        }

        switch (request.Action)
        {
            case NativeTrainAction.LeaderTime when _leader.Current != null:
                _leaderClock.Toggle();
                _editingStation = request.Key;
                _etDraft = _leader.Input;
                _focusLeaderTime = true;
                break;
            case NativeTrainAction.LeaderCopy:
                var route = _leader.Route();
                _leader.Notify(route.Length == 0 ? "暂无可复制的车序" :
                    CopyExportCode(route) ? "已复制剩余车序" : "复制失败，请重试", now);
                break;
            case NativeTrainAction.LeaderReport:
                if (_macros == null || _macros.Busy) { _leader.Notify("请等待当前宏结束", now); break; }
                var text = _leader.Announcement(request.Key, now);
                if (text == null) { _leader.Notify("请核对当前站的服务器和怪物信息", now); break; }
                _macros.SendTemplate(text, _leader.Current, "S", () =>
                {
                    if (!_leader.Matches(request.Key) || _leader.Current == null)
                        throw new InvalidOperationException("当前站已变更，已取消报时");
                    return true;
                });
                _leader.Notify(_macros.Busy ? "当前站报时已加入喊话队列" : _macros.Status, now);
                break;
            case NativeTrainAction.LeaderSkip:
            case NativeTrainAction.LeaderAdvance:
                if (_leader.Advance(request.Key, request.Action == NativeTrainAction.LeaderAdvance, now)) FollowLeader();
                break;
            case NativeTrainAction.LeaderUndo:
                if (_leader.Undo(request.Key, now)) FollowLeader();
                break;
            case NativeTrainAction.LeaderResume:
                if (_leader.Resume(request.Key, now)) FollowLeader();
                break;
        }
    }

    private void DrawLeaderClock()
    {
        if (!_leaderClock.IsOpen) return;
        if (!_huntTrainWindowVisible || _leader == null || !_leader.Matches(_editingStation))
        {
            _leaderClock.Toggle();
            return;
        }
        _leaderClock.Draw(DrawLeaderTimeInput);
    }

    private void DrawLeaderTimeInput()
    {
        if (_leader?.Current == null) return;
        var now = DateTimeOffset.UtcNow;
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(_leader.View(now, _macros is { Busy: false }).Current);
        ImGui.PopTextWrapPos();
        ImGui.SetNextItemWidth(-1);
        if (_focusLeaderTime) { ImGui.SetKeyboardFocusHere(); _focusLeaderTime = false; }
        ImGui.InputTextWithHint("##PullET", "开怪 ET，例如 18:00、1800", ref _etDraft, 32);
        bool enter = ImGui.IsItemDeactivated() && (ImGui.IsKeyPressed(ImGuiKey.Enter) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter));
        var valid = EorzeaChatTime.TryParseInput(_etDraft, out int minute);
        ImGui.TextUnformatted(_etDraft.Length == 0 ? "开怪时间未定" : EorzeaChatTime.FormatInput(_etDraft, now, TimeZoneInfo.Local));
        ImGui.BeginDisabled(!valid);
        bool save = ImGui.Button("确定") || enter;
        ImGui.EndDisabled();
        ImGui.SameLine();
        bool clear = ImGui.Button("未定");
        ImGui.SameLine();
        bool cancel = ImGui.Button("取消");
        if ((save && valid) || clear)
        {
            if (!_leader.SetTime(_editingStation, clear ? null : minute, now))
                _leader.Notify("当前站已变更，未修改时间", now);
            cancel = true;
        }
        if (cancel && _leaderClock.IsOpen) _leaderClock.Toggle();
    }
}
