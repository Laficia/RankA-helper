using Dalamud.Bindings.ImGui;
using HuntHelper.Utilities;
using System;

namespace HuntHelper.Gui;

public sealed partial class HuntPointMacroUI
{
    private readonly TrainToolWindow _thanksWindow = new("感谢触发###HHSTriggerThanks", 27);
    private readonly HuntPointMacroSettings _settings;
    private HuntFinderWorldCatalog _thanksCatalog = HuntFinderWorldCatalog.Empty;
    private uint _thanksWorld;
    private string _triggerName = "", _thanksStatus = "";
    private bool _focusTriggerName;
    private string? _thanksTemplateDraft;
    private (string Name, uint World, string Template)? _previewInput;
    private string _previewLine = "", _previewError = "";
    internal Func<HuntFinderWorldCatalog>? ThanksWorlds { get; set; }
    internal Func<string, string>? SendThanks { get; set; }

    private void ToggleThanks()
    {
        if (!_open || _openedFromRank != "S") return;
        _thanksWindow.Toggle();
        if (!_thanksWindow.IsOpen) return;
        _thanksCatalog = ThanksWorlds?.Invoke() ?? HuntFinderWorldCatalog.Empty;
        _thanksWorld = _currentWorld?.Invoke() ?? 0;
        _triggerName = _thanksStatus = "";
        _previewInput = null;
        _focusTriggerName = true;
    }

    private void DrawThanksContents()
    {
        ImGui.TextUnformatted("触发者角色名");
        ImGui.SetNextItemWidth(-1);
        if (_focusTriggerName) { ImGui.SetKeyboardFocusHere(); _focusTriggerName = false; }
        if (ImGui.InputTextWithHint("##TriggerName", "输入游戏角色名", ref _triggerName, 128)) _thanksStatus = "";
        Remember("thanks-name");

        ImGui.TextUnformatted("角色所在服务器");
        var world = _thanksCatalog.Find(_thanksWorld);
        ImGui.SetNextItemWidth(-1);
        bool expanded = ImGui.BeginCombo("##TriggerWorld", world?.WorldName ?? "选择服务器", ImGuiComboFlags.HeightLarge);
        if (expanded)
        {
            foreach (var group in _thanksCatalog.DataCenters)
            {
                var choices = _thanksCatalog.VisibleWorlds(group);
                if (choices.Count == 0) continue;
                ImGui.Separator();
                ImGui.TextDisabled(group);
                foreach (var choice in choices)
                {
                    bool selected = _thanksWorld == choice.WorldID;
                    if (ImGui.Selectable(choice.WorldName, selected))
                    {
                        _thanksWorld = choice.WorldID;
                        _thanksStatus = "";
                    }
                    Remember("thanks-world:" + choice.WorldID);
                    if (selected) ImGui.SetItemDefaultFocus();
                }
            }
            ImGui.EndCombo();
        }
        Remember("thanks-world");

        var input = (_triggerName, _thanksWorld, _settings.TriggerThanksTemplate);
        if (_previewInput != input)
        {
            HuntTriggerThanks.TryRender(_settings.TriggerThanksTemplate, _triggerName, _thanksCatalog, _thanksWorld,
                out _previewLine, out _previewError);
            _previewInput = input;
        }
        bool ready = _previewLine.Length != 0 && _previewError.Length == 0;
        ImGui.Separator();
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(ready ? _previewLine : _previewError);
        ImGui.PopTextWrapPos();
        ImGui.BeginDisabled(!ready || _busy() || SendThanks == null);
        if (ImGui.Button("发送") && SendThanks != null) _thanksStatus = SendThanks(_previewLine);
        Remember("thanks-send");
        ImGui.EndDisabled();
        if (_thanksStatus.Length > 0)
        {
            ImGui.PushTextWrapPos(0);
            ImGui.TextUnformatted(_thanksStatus);
            ImGui.PopTextWrapPos();
        }
        bool edit = ImGui.CollapsingHeader("喊话模板");
        Remember("thanks-edit");
        if (edit) DrawThanksTemplate();
    }

    private void DrawThanksTemplate()
    {
        ImGui.TextDisabled("<ID> 角色名　<服务器> 所选服务器");
        var draft = _thanksTemplateDraft ?? _settings.TriggerThanksTemplate;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputText("##ThanksTemplate", ref draft, 600)) _thanksTemplateDraft = draft;
        Remember("thanks-template");
        ImGui.BeginDisabled(_thanksTemplateDraft == null);
        if (ImGui.Button("保存模板"))
        {
            if (!HuntTriggerThanks.TryValidateTemplate(draft, out var error)) _thanksStatus = error;
            else
            {
                var previous = _settings.TriggerThanksTemplate;
                _settings.TriggerThanksTemplate = draft;
                try { _save(); _thanksTemplateDraft = null; _thanksStatus = "喊话模板已保存。"; }
                catch (Exception ex) { _settings.TriggerThanksTemplate = previous; _thanksStatus = $"保存失败：{ex.Message}"; }
            }
        }
        Remember("thanks-save");
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("载入默认")) _thanksTemplateDraft = HuntTriggerThanks.DefaultTemplate;
    }
}
