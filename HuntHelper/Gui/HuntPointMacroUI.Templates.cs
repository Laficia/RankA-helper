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
    private readonly Dictionary<string, string> _templateLabelDrafts = new();
    private readonly HuntRowDragGesture<string> _templateDrag = new();
    private readonly List<string> _templateIds = new();
    private float? _labelWidthPreview;
    private bool _editingTemplate;

    private void ToggleTemplates()
    {
        if (_templateLabelDrafts.Count == 0) _templateStatus = "";
        _templateDrag.Cancel();
        _labelWidthPreview = null;
        _templateWindow.Toggle();
        if (!_templateWindow.IsOpen) FinishTemplateLabelEdits();
    }

    internal Func<string, string>? FormatHuntName { private get; set; }

    private string? NativeTemplateText(HuntSTrainTemplate template)
    {
        var record = template.RequiresRecord ? _selectedSMob?.Invoke() : null;
        return template.TryRenderNativeText(record, _currentWorld?.Invoke() ?? 0, out var text, FormatHuntName) ? text : null;
    }

    private HuntSTrainTemplate? CurrentTemplate(IReadOnlyList<HuntSTrainTemplate> choices) =>
        choices.FirstOrDefault(t => t.Id == _templateId) ?? choices.FirstOrDefault();

    private string EntryPreview(HuntMacroEntry entry, HuntTrainMob? record, uint currentWorld)
    {
        if (entry.STrainTemplateId == null) return entry.Text;
        var page = new HuntSTrainTemplate(entry.STrainTemplateId, entry.Name, entry.Text, entry.CopyOnly);
        return page.TryRenderNativeText(record, currentWorld, out var text, FormatHuntName) ? text : page.Text;
    }

    private string CopyPageText(HuntMacroEntry entry, string body)
    {
        if (entry.STrainTemplateId == null) return CopyText(body);
        var page = new HuntSTrainTemplate(entry.STrainTemplateId, entry.Name, body, entry.CopyOnly);
        return NativeTemplateText(page) is { } text ? CopyText(text) : ChooseSRecord;
    }

    private string PageTooltip(HuntMacroEntry entry, HuntTrainMob? record, uint currentWorld)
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
            ImGui.TextDisabled("还没有暂存的宏。");
            return;
        }
        _templateId = template.Id;
        ImGui.TextDisabled("单击正文选择，长按拖动排序");
        var style = ImGui.GetStyle();
        float available = ImGui.GetContentRegionAvail().X;
        float font = ImGui.GetFontSize();
        float gutter = MathF.Ceiling(font * .45f);
        float usable = MathF.Max(1, available - style.CellPadding.X * 6 - style.ScrollbarSize - gutter);
        float minLabel = MathF.Min(3 * font, usable * .3f);
        float minBody = MathF.Min(8 * font, usable * .5f);
        float defaultLabelWidth = MathF.Min(8 * font, available * .22f);
        var setting = _labelWidthPreview ?? _settings.STrainLabelWidthRatio;
        float preferred = setting is > 0 and < 1 ? setting.Value * usable : defaultLabelWidth;
        float labelWidth = Math.Clamp(preferred, minLabel, usable - minBody);
        float bodyWidth = MathF.Max(1, usable - labelWidth);
        float frameHeight = ImGui.GetFrameHeight();
        float rowPadding = style.CellPadding.Y * 2;
        float headerHeight = frameHeight + rowPadding;
        float maxHeight = MathF.Min(21 * font, ImGui.GetWindowViewport().WorkSize.Y * (_editingTemplate ? .40f : .56f));
        _templateIds.Clear();
        double rowsHeight = 0;
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            _templateIds.Add(choice.Id);
            // Once scrolling is required, later rows cannot increase the table height.
            if (headerHeight + (float)rowsHeight < maxHeight)
                rowsHeight += MathF.Max(frameHeight, ImGui.CalcTextSize(choice.Text, false, bodyWidth).Y) + rowPadding;
        }
        float height = MathF.Min(headerHeight + (float)rowsHeight, maxHeight);
        if (ImGui.BeginTable("##TemplateList", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.NoSavedSettings,
            new Vector2(0, height)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("自定义标签", ImGuiTableColumnFlags.WidthFixed, labelWidth);
            ImGui.TableSetupColumn("##TemplateDivider", ImGuiTableColumnFlags.WidthFixed, gutter);
            ImGui.TableSetupColumn("宏正文", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
            ImGui.TableSetColumnIndex(0);
            ImGui.TableHeader("自定义标签");
            ImGui.TableSetColumnIndex(1);
            DrawTemplateDivider(gutter, usable, labelWidth, minLabel, minBody);
            ImGui.TableSetColumnIndex(2);
            ImGui.TableHeader("宏正文");
            _templateDrag.Begin("s-templates", _templateIds);
            foreach (var choice in choices)
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.PushID(choice.Id);
                DrawTemplateLabel(choice.Id);
                ImGui.TableSetColumnIndex(2);
                var start = ImGui.GetCursorPos();
                float width = MathF.Max(1, ImGui.GetContentRegionAvail().X);
                float textHeight = ImGui.CalcTextSize(choice.Text, false, width).Y;
                float bodyHeight = MathF.Max(frameHeight, textHeight);
                if (_templateDrag.Selectable(choice.Id, "##TemplateChoice", choice.Id == _templateId, size: new(width, bodyHeight)))
                {
                    _templateId = choice.Id;
                    template = choice;
                    _templateStatus = "";
                }
                Remember("template-choice:" + choice.Id);
                if (!_templateDrag.Dragging) ShowTemplateTooltip(choice);
                if (textHeight <= ImGui.GetTextLineHeight())
                    start.Y += MathF.Floor((bodyHeight - textHeight) * .5f);
                ImGui.SetCursorPos(start);
                ImGui.PushTextWrapPos(start.X + width);
                ImGui.TextUnformatted(choice.Text);
                ImGui.PopTextWrapPos();
                Remember("template-body:" + choice.Id);
                ImGui.PopID();
            }
            if (_templateDrag.FinishDrop(font / 16f, dragColumn: 2) is { } drop)
                _templateStatus = _library.TryMoveSTrainTemplate(drop.Source, drop.Target, drop.After, _save) ? "" : "顺序未更改。";
            ImGui.EndTable();
            Remember("template-list");
        }
        ImGui.Separator();

        if (_editingTemplate) DrawTemplateEditor(template);
        else DrawTemplatePreview(template);

        if (_templateStatus.Length > 0) ImGui.TextWrapped(_templateStatus);
    }

    private void DrawTemplateDivider(float gutter, float usable, float labelWidth, float minLabel, float minBody)
    {
        var table = ImGuiP.GetCurrentTable();
        var clip = table.InnerClipRect;
        float x = ImGui.GetCursorScreenPos().X + gutter * .5f;
        var top = new Vector2(x, clip.Min.Y);
        var bottom = new Vector2(x, clip.Max.Y);
        float radius = MathF.Max(2, gutter * .5f);
        ItemBounds["template-divider"] = (top - new Vector2(radius, 0), bottom + new Vector2(radius, 0));

        // Cover the frozen header and scrolling body without adding a full-height item to either row.
        ImGui.PushClipRect(clip.Min, clip.Max, false);
        var id = ImGui.GetID("##TemplateColumnResize");
        var bounds = new ImRect(top - new Vector2(1, 0), bottom + new Vector2(1, 0));
        float left = labelWidth, right = usable - labelWidth;
        bool held = ImGuiP.SplitterBehavior(bounds, id, ImGuiAxis.X, ref left, ref right, minLabel, minBody, radius - 1);
        bool hovered = ImGui.IsItemHovered();
        ImGui.GetWindowDrawList().AddLine(top, bottom, held || hovered ? TrainTheme.DragColor(.9f) : ImGui.GetColorU32(ImGuiCol.Separator));
        if (hovered || held) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
        if (hovered && !held) ImGui.SetTooltip("左右拖动调整列宽");
        if (held && ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            ImGuiP.ClearActiveID();
            _labelWidthPreview = null;
        }
        else if (held && MathF.Abs(left - labelWidth) > .1f)
            _labelWidthPreview = left / usable;
        else if (!held && _labelWidthPreview is { } finalRatio)
        {
            _labelWidthPreview = null;
            if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            {
                var previous = _settings.STrainLabelWidthRatio;
                _settings.STrainLabelWidthRatio = finalRatio;
                try { _save(); }
                catch (Exception ex)
                {
                    _settings.STrainLabelWidthRatio = previous;
                    _templateStatus = "列宽保存失败：" + ex.Message;
                }
            }
        }
        ImGui.PopClipRect();
    }

    private void DrawTemplateLabel(string id)
    {
        var saved = _library.GetSTrainTemplateLabel(id);
        string value = _templateLabelDrafts.GetValueOrDefault(id, saved);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##TemplateLabel", "填写标签", ref value, 160);
        Remember("template-label:" + id);
        if (value == saved) _templateLabelDrafts.Remove(id);
        else _templateLabelDrafts[id] = value;
        if (ImGui.IsItemDeactivated() && _templateLabelDrafts.ContainsKey(id))
            SaveTemplateLabel(id, value);
    }

    private void FinishTemplateLabelEdits()
    {
        foreach (var (id, value) in _templateLabelDrafts.ToArray())
            SaveTemplateLabel(id, value);
    }

    private void SaveTemplateLabel(string id, string value)
    {
        if (_library.TryPersistSTrainTemplateLabel(id, value, _save))
            _templateLabelDrafts.Remove(id);
        else _templateStatus = "标签保存失败，请重试。";
    }

    private void DrawTemplatePreview(HuntSTrainTemplate template)
    {
        var preview = NativeTemplateText(template);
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
        SameLineIfRoom("编辑暂存宏");
        if (ImGui.Button("编辑暂存宏"))
        {
            _editingTemplate = true;
            _templateStatus = "";
        }
        Remember("template-edit");
        SameLineIfRoom("删除暂存宏");
        if (ImGui.Button("删除暂存宏"))
        {
            if (_library.TryDeleteSTrainTemplate(template.Id, _save))
            {
                _templateDrafts.Remove(template.Id);
                _templateLabelDrafts.Remove(template.Id);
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
        ImGui.TextUnformatted("宏名称");
        ImGui.SetNextItemWidth(-1);
        bool changed = ImGui.InputText("##TemplateName", ref name, 180);
        Remember("template-name");
        ImGui.TextUnformatted("宏正文");
        changed |= ImGui.InputTextMultiline("##TemplateText", ref text, 6000,
            new Vector2(-1, 5 * ImGui.GetTextLineHeight() + 2 * ImGui.GetStyle().FramePadding.Y));
        Remember("template-text");
        if (changed)
        {
            if (name == template.Name && text == template.Text) _templateDrafts.Remove(id);
            else _templateDrafts[id] = (name, text);
            _templateStatus = "";
        }
        if (ImGui.Button("保存修改"))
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
                _templateStatus = "已载入默认文案，点击「保存修改」生效。";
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
