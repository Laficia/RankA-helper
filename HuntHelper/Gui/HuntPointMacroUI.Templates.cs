using Dalamud.Bindings.ImGui;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui;

public sealed partial class HuntPointMacroUI
{
    private const string ChooseSRecord = "请先在 /hhs 选中一条信息完整的 S 怪记录。";
    private readonly Dictionary<string, (string Name, string Text)> _templateDrafts = new();
    private readonly HuntRowDragGesture<string> _templateDrag = new();
    private bool _editingTemplate;

    private void ToggleTemplates()
    {
        _templateStatus = "";
        _templateDrag.Cancel();
        _templateWindow.Toggle();
    }

    private string? NativeTemplateText(HuntSTrainTemplate template)
    {
        var record = template.RequiresRecord ? _selectedSMob?.Invoke() : null;
        return template.TryRenderNativeText(record, _currentWorld?.Invoke() ?? 0, out var text) ? text : null;
    }

    private HuntSTrainTemplate? CurrentTemplate(IReadOnlyList<HuntSTrainTemplate> choices) =>
        choices.FirstOrDefault(t => t.Id == _templateId) ?? choices.FirstOrDefault();

    private static string EntryPreview(HuntMacroEntry entry, HuntTrainMob? record, uint currentWorld)
    {
        if (entry.STrainTemplateId == null) return entry.Text;
        var page = new HuntSTrainTemplate(entry.STrainTemplateId, entry.Name, entry.Text, entry.CopyOnly);
        return page.TryRenderNativeText(record, currentWorld, out var text) ? text : page.Text;
    }

    private string CopyPageText(HuntMacroEntry entry, string body)
    {
        if (entry.STrainTemplateId == null) return CopyText(body);
        var page = new HuntSTrainTemplate(entry.STrainTemplateId, entry.Name, body, entry.CopyOnly);
        return NativeTemplateText(page) is { } text ? CopyText(text) : ChooseSRecord;
    }

    private static string PageTooltip(HuntMacroEntry entry, HuntTrainMob? record, uint currentWorld)
    {
        var hint = entry.BuiltIn ? "右键管理宏集合" : "右键管理宏集合或删除此页";
        return EntryPreview(entry, record, currentWorld) + "\n" + hint;
    }

    private void ShowTemplateTooltip(HuntSTrainTemplate template)
    {
        if (!ImGui.IsItemHovered()) return;
        TextTooltip(NativeTemplateText(template) ?? template.Text);
    }

    private static void TextTooltip(string text)
    {
        ImGui.BeginTooltip();
        var viewport = ImGui.GetMainViewport();
        var width = MathF.Min(ImGui.GetFontSize() * 34, MathF.Max(ImGui.GetFontSize() * 5,
            viewport.WorkSize.X - 2 * ImGui.GetStyle().WindowPadding.X));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private void DrawTemplateContents()
    {
        var choices = _library.STrainTemplates;
        var template = CurrentTemplate(choices);
        if (template == null)
        {
            ImGui.TextDisabled("暂无 S 车模板。");
            return;
        }
        _templateId = template.Id;
        ImGui.TextDisabled("单击选择，长按拖动排序");
        var rowHeight = ImGui.GetTextLineHeight() + ImGui.GetStyle().CellPadding.Y * 2;
        if (ImGui.BeginTable("##TemplateList", 1, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY,
            new Vector2(0, choices.Count * rowHeight)))
        {
            _templateDrag.Begin("s-templates", choices.Select(t => t.Id).ToArray());
            foreach (var choice in choices)
            {
                ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight);
                ImGui.TableSetColumnIndex(0);
                ImGui.PushID(choice.Id);
                if (_templateDrag.Selectable(choice.Id, "##TemplateChoice", choice.Id == _templateId))
                {
                    _templateId = choice.Id;
                    template = choice;
                    _templateStatus = "";
                }
                var labelPos = ImGui.GetItemRectMin() + ImGui.GetStyle().CellPadding;
                ImGui.GetWindowDrawList().AddText(labelPos, ImGui.GetColorU32(ImGuiCol.Text), choice.Name);
                Remember("template-choice:" + choice.Id);
                if (!_templateDrag.Dragging) ShowTemplateTooltip(choice);
                ImGui.PopID();
            }
            if (_templateDrag.FinishDrop(ImGui.GetFontSize() / 16f) is { } drop)
                _templateStatus = _library.TryMoveSTrainTemplate(drop.Source, drop.Target, drop.After, _save) ? "" : "顺序未更改。";
            ImGui.EndTable();
        }
        ImGui.Separator();

        if (_editingTemplate) DrawTemplateEditor(template);
        else DrawTemplatePreview(template);

        if (_templateStatus.Length > 0) ImGui.TextWrapped(_templateStatus);
    }

    private void DrawTemplatePreview(HuntSTrainTemplate template)
    {
        var preview = NativeTemplateText(template);
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(preview ?? template.Text);
        ImGui.PopTextWrapPos();
        if (preview == null) MutedWrapped(ChooseSRecord);
        else if (template.CopyOnly) MutedWrapped("可复制到招募说明或车序，也可新建文本页再编辑。");
        else if (template.RequiresRecord) MutedWrapped("怪物信息取自 /hhs 当前选中的 S 怪。");
        else if (template.Text.Contains("【时间】", StringComparison.Ordinal)) MutedWrapped("使用前将【时间】改为开怪或倒计时的时间。");

        if (ImGui.Button(template.CopyOnly ? "新建文本页" : "新建宏"))
        {
            _selected = _library.AddTemplate(template).Id;
            _save();
            _drag.Cancel();
            _open = true;
            _templateWindow.Toggle();
            _status = "已新建「" + template.Name + "」";
        }
        Remember("template-add");
        SameLineIfRoom(template.CopyOnly ? "复制文本" : "复制游戏宏");
        ImGui.BeginDisabled(preview == null);
        if (ImGui.Button(template.CopyOnly ? "复制文本" : "复制游戏宏") && preview != null)
            _templateStatus = CopyText(preview);
        Remember("template-copy");
        ImGui.EndDisabled();
        SameLineIfRoom("编辑模板");
        if (ImGui.Button("编辑模板"))
        {
            _editingTemplate = true;
            _templateStatus = "";
        }
        Remember("template-edit");
        SameLineIfRoom("删除模板");
        if (ImGui.Button("删除模板"))
        {
            if (_library.TryDeleteSTrainTemplate(template.Id, _save))
            {
                _templateDrafts.Remove(template.Id);
                _templateId = null;
                _templateStatus = "";
            }
            else _templateStatus = "删除失败，请重试。";
        }
        Remember("template-delete");
    }

    private void DrawTemplateEditor(HuntSTrainTemplate template)
    {
        var id = template.Id;
        var draft = _templateDrafts.GetValueOrDefault(id, (template.Name, template.Text));
        var name = draft.Item1;
        var text = draft.Item2;
        ImGui.PushID(id);
        ImGui.TextUnformatted("模板名称");
        ImGui.SetNextItemWidth(-1);
        bool changed = ImGui.InputText("##TemplateName", ref name, 180);
        Remember("template-name");
        ImGui.TextUnformatted("模板正文");
        changed |= ImGui.InputTextMultiline("##TemplateText", ref text, 6000,
            new Vector2(-1, 5 * ImGui.GetTextLineHeight() + 2 * ImGui.GetStyle().FramePadding.Y));
        Remember("template-text");
        if (changed)
        {
            if (name == template.Name && text == template.Text) _templateDrafts.Remove(id);
            else _templateDrafts[id] = (name, text);
            _templateStatus = "";
        }
        if (ImGui.Button("保存模板"))
        {
            if (_library.TryPersistSTrainTemplate(id, name, text, _save))
            {
                _templateDrafts.Remove(id);
                _editingTemplate = false;
                _templateStatus = "已保存「" + _library.GetSTrainTemplate(id).Name + "」";
            }
            else _templateStatus = "保存失败，草稿已保留。请重试。";
        }
        Remember("template-save");
        SameLineIfRoom("取消编辑");
        if (ImGui.Button("取消编辑"))
        {
            _templateDrafts.Remove(id);
            _editingTemplate = false;
            _templateStatus = "";
        }
        Remember("template-cancel");
        if (_library.IsSTrainTemplateCustomized(id) || _templateDrafts.ContainsKey(id))
        {
            SameLineIfRoom("载入默认");
            if (ImGui.Button("载入默认"))
            {
                var original = HuntSTrainTemplates.All.First(t => t.Id == id);
                _templateDrafts[id] = (original.Name, original.Text);
                _templateStatus = "已载入默认文案，点「保存模板」生效。";
            }
            Remember("template-reset");
        }
        ImGui.PopID();
    }

    private static void SameLineIfRoom(string label)
    {
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        var width = ImGui.CalcTextSize(label).X + 2 * ImGui.GetStyle().FramePadding.X;
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right) ImGui.SameLine();
    }
}
