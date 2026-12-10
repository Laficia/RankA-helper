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
    internal bool NativePresentation { get; set; }
    internal Action? OpenNativeUi { get; set; }
    private readonly HuntMacroLibrary _library;
    private readonly Action _save, _cancel;
    private readonly Func<bool> _busy;
    private readonly Func<string> _sendStatus;
    private readonly Action<string, string>? _send;
    private readonly Func<string, string>? _target;
    private readonly Func<string, bool> _copy;
    private readonly Func<HuntTrainMob?>? _selectedSMob;
    private readonly MacroCollectionDrag _drag = new();
    private readonly Dictionary<string, (string Name, string Text)> _drafts = new();
    private bool _open;
    private bool _expandOnOpen;
    private const string VariableHelpText = "<服务器>/<sever>  <名字>/<name>  <地图>/<map>\n<等级>/<lv>  <分线>/<ins>  <flag>  <wait.数字>（本地等待）";
    private const string GameCommandHelpText = "游戏命令：/ac /target /mount /mk /countdown /readycheck\n/wait 2 等待2秒；<pos> 玩家位置，<flag> 记录点位";
    private const string GameCommandHelpTooltip = "普通游戏命令交由游戏解析，<me>、<t>、<se.1> 等保持原义。HHT 的 <name>、<lv> 等既有别名不变。/micon、/merror、/mlock 等宏栏专用命令会在发送前提示，请通过游戏宏栏执行。";
    private readonly TrainToolWindow _templateWindow = new("S 车模板###HHTSTrainTemplates", 31);
    private HuntSTrainTemplate _template = HuntSTrainTemplates.All[0];
    private string _templateStatus = "";
    private readonly TrainToolWindow _etWindow = new("ET 换算###HHTEtConverter", 22);
    private string _etInput = "", _etResult = "";
    private bool _focusEtInput;
    internal const string WindowTitle = "功能窗口###HuntPointMacros";
    private string _selected = "a", _sourceRank = "A", _openedFromRank = "A", _status = "";
    private string? _delete;
    internal Dictionary<string, (Vector2 Min, Vector2 Max)> ItemBounds { get; } = new();

    public HuntPointMacroUI(HuntPointMacroSettings settings, Action save, Func<bool> busy, Func<string> status,
        Action cancel, Action<string, string>? send = null, Func<string, string>? target = null, Func<string, bool>? copy = null,
        Func<HuntTrainMob?>? selectedSMob = null)
    {
        _library = new(settings); _save = save; _busy = busy; _sendStatus = status; _cancel = cancel;
        _send = send; _target = target; _copy = copy ?? WriteClipboard; _selectedSMob = selectedSMob;
        if (_library.Repair()) _save();
    }
    public void Open(string rank = "A")
    {
        _openedFromRank = _sourceRank = rank == "S" ? "S" : "A"; _selected = _sourceRank == "S" ? "s" : "a";
        _status = ""; _open = true; _expandOnOpen = true; _drag.Cancel();
    }

    internal void ToggleWindow(string rank)
    {
        if (_open && _openedFromRank == rank)
        {
            _open = false;
            _drag.Cancel();
            return;
        }
        Open(rank);
    }
    public void Draw()
    {
        DrawMacroWindow();
        if (_etWindow.IsOpen) _etWindow.Draw(DrawEtContents);
        if (_templateWindow.IsOpen) _templateWindow.Draw(DrawTemplateContents);
    }

    private void DrawMacroWindow()
    {
        if (!_open) { _drag.Cancel(); return; }
        if (NativePresentation) { _drag.Cancel(); return; }
        var scale = ImGui.GetFontSize() / 14f;
        // The reference layout measures 507 × 612 pixels at a 20 px font.
        var maximum = HuntTrainWindowLayout.MaximumSize(scale);
        var minimum = Vector2.Min(new(300, 330), maximum);
        ImGui.SetNextWindowSize(Vector2.Clamp(new Vector2(355, 428) * scale, minimum, maximum), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(minimum, maximum);
        if (_expandOnOpen)
        {
            ImGui.SetNextWindowCollapsed(false);
            _expandOnOpen = false;
        }
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, minimum);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 4.5f) * scale);
        if (ImGui.Begin(WindowTitle, ref _open))
        {
            var neutral = new TrainTheme(TrainButtonTone.Neutral);
            bool firstHeaderButton = true;
            if (OpenNativeUi != null && HeaderButton("原生窗口")) OpenNativeUi();
            if (HeaderButton("ET 换算")) ToggleEtWindow();
            var etButtonBounds = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            if (HeaderButton("S 车模板")) ToggleTemplates();
            var templateButtonBounds = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            if (_busy() && HeaderButton("取消发送")) _cancel();
            ImGui.Separator();
            ItemBounds.Clear();
            ItemBounds["et-button"] = etButtonBounds;
            ItemBounds["templates-button"] = templateButtonBounds;

            bool HeaderButton(string label)
            {
                var width = 88 * scale;
                if (!firstHeaderButton && ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X)
                    ImGui.SameLine();
                firstHeaderButton = false;
                return neutral.Button(label, new Vector2(width, 28 * scale));
            }
            var entries = _library.Entries;
            if (_library.Find(_selected) == null) _selected = "a";
            _drag.Begin(_sourceRank + ":" + string.Join(",", entries.Select(e => e.Id)) + ":" + string.Join(",", _library.Collection));
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4 * scale);
            DrawCollection(scale);
            ImGui.TextWrapped(_target?.Invoke(_library.Find(_selected)!.SendRank(_sourceRank)) ?? "使用当前选中怪物：请先在 HHT / HHS 选中记录");
            ImGui.Separator();
            DrawTabs(entries, scale);
            ImGui.Separator();
            DrawEditor(scale);
            DrawDeleteModal();
            if (_drag.Finish(scale) is { } drop && _library.Pin(drop.Id, drop.Target, drop.After))
            { _save(); _status = "宏集合顺序已保存。"; }
            ImGui.PopStyleVar();
        }
        else _drag.Cancel();
        ImGui.End();
        ImGui.PopStyleVar(3);
    }

    private void ToggleEtWindow()
    {
        _etWindow.Toggle();
        if (!_etWindow.IsOpen) return;
        _focusEtInput = true;
        UpdateEtResult();
    }

    private void DrawEtContents()
    {
        ImGui.TextUnformatted("艾欧泽亚时间");
        ImGui.SetNextItemWidth(-1);
        if (_focusEtInput) { ImGui.SetKeyboardFocusHere(); _focusEtInput = false; }
        if (ImGui.InputTextWithHint("##EtInput", "例如 12:00、1200", ref _etInput, 48)) UpdateEtResult();
        Remember("et-input");
        if (_etResult.Length > 0) ImGui.TextWrapped(_etResult);
    }

    private void UpdateEtResult() => _etResult = EorzeaChatTime.FormatInput(_etInput, DateTimeOffset.UtcNow, TimeZoneInfo.Local);

    private void ToggleTemplates()
    {
        _templateStatus = "";
        _templateWindow.Toggle();
    }

    private string? CurrentTemplateNativeText()
    {
        var record = _template.Id == "next-world" ? _selectedSMob?.Invoke() : null;
        return _template.TryGetNativeText(record?.WorldID ?? 0, record?.WorldName, out var text) ? text : null;
    }

    private void DrawTemplateContents()
    {
        ImGui.SetNextItemWidth(-1);
        bool select = ImGui.BeginCombo("##STrainTemplate", _template.Name, ImGuiComboFlags.HeightLarge);
        Remember("template-select");
        if (select)
        {
            foreach (var choice in HuntSTrainTemplates.All)
            {
                if (ImGui.Selectable(choice.Name, choice == _template))
                {
                    _template = choice;
                    _templateStatus = "";
                }
                Remember("template-choice:" + choice.Id);
                if (choice == _template) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.Separator();
        const string chooseRecord = "请先在 /hhs 选中有服务器信息的 S 怪记录。";
        var preview = CurrentTemplateNativeText();
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(preview ?? chooseRecord);
        ImGui.PopTextWrapPos();
        if (_template.CopyOnly)
            MutedWrapped("可复制到招募说明或车序，也可新建文本页再编辑。");
        else if (_template.Id == "next-world" && preview != null)
            MutedWrapped("服务器取自 /hhs 当前选中的 S 怪。改选记录后可重新复制。");
        else if (_template.Text.Contains("【时间】", StringComparison.Ordinal))
            MutedWrapped("使用前将【时间】改为开怪或倒计时的时间。");

        if (ImGui.Button(_template.CopyOnly ? "新建文本页" : "新建宏"))
        {
            _selected = _library.AddTemplate(_template).Id;
            _save();
            _drag.Cancel();
            _open = true;
            _templateWindow.Toggle();
            _status = "已新建「" + _template.Name + "」";
        }
        Remember("template-add");
        ImGui.SameLine();
        ImGui.BeginDisabled(preview == null);
        if (ImGui.Button(_template.CopyOnly ? "复制文本" : "复制游戏宏"))
            _templateStatus = CurrentTemplateNativeText() is { } current ? CopyText(current) : chooseRecord;
        Remember("template-copy");
        ImGui.EndDisabled();
        if (_templateStatus.Length != 0) ImGui.TextWrapped(_templateStatus);
    }

    private string CopyText(string text) => _copy(text) ? "已复制到剪贴板" : "未能写入剪贴板，请重试。";

    private static bool WriteClipboard(string text)
    {
        try
        {
            ImGui.SetClipboardText(text);
            return string.Equals(ImGui.GetClipboardText()?.ReplaceLineEndings("\n"), text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        }
        catch (Exception) { return false; }
    }

    private void UseSavedMacro(HuntMacroEntry entry)
    {
        if (entry.CopyOnly) _status = CopyText(entry.Text);
        else if (entry.NeedsTime) _status = "请先把【时间】改为计划时间并保存。";
        else if (_busy()) _status = "坐标宏正在发送，请稍候或取消剩余发送。";
        else if (_send != null) { _send(entry.SendText, entry.SendRank(_sourceRank)); _status = ""; }
        else _status = "发送接口尚未就绪";
    }

    private void DrawCollection(float scale)
    {
        ImGui.TextUnformatted("宏集合");
        if (ImGui.GetContentRegionAvail().X > ImGui.CalcTextSize("宏集合 点击使用 · 按住拖动排序").X) ImGui.SameLine();
        MutedWrapped("点击使用 · 按住拖动排序");
        var available = ImGui.GetContentRegionAvail().X;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var columns = Math.Max(1, (int)((available + spacing) / (145 * scale + spacing)));
        var width = Math.Min(175 * scale, (available - spacing * (columns - 1)) / columns);
        var shortcutTheme = new TrainTheme(TrainButtonTone.Row);
        var n = 0;
        foreach (var id in _library.Collection.ToArray())
        {
            var entry = _library.Find(id); if (entry == null) continue;
            if (n++ % columns != 0) ImGui.SameLine();
            var clicked = shortcutTheme.Button($"##MacroCollection-{id}", new Vector2(width, 28 * scale));
            Remember("collection:" + id); _drag.Register(id, true);
            var min = ImGui.GetItemRectMin(); var max = ImGui.GetItemRectMax();
            var draw = ImGui.GetWindowDrawList();
            draw.AddText(min + new Vector2(9, 6) * scale, ImGui.GetColorU32(ImGuiCol.TextDisabled), "::");
            draw.AddText(min + new Vector2(24, 6) * scale, shortcutTheme.LabelColor, Fit(entry.Name, width - 46 * scale));
            draw.AddText(new(max.X - 17 * scale, min.Y + 6 * scale), ImGui.GetColorU32(ImGuiCol.TextDisabled), ">");
            if (clicked && !_drag.SuppressClick) UseSavedMacro(entry);
            if (ImGui.IsItemHovered() && !_drag.Dragging)
                ImGui.SetTooltip($"{entry.Name}\n{entry.Text}\n{(entry.CopyOnly ? "点击复制" : "点击发送")}；右键编辑或移出集合");
            if (ImGui.BeginPopupContextItem("MacroCollectionMenu-" + id))
            {
                if (ImGui.MenuItem("编辑")) _selected = id;
                if (ImGui.MenuItem("从集合移除") && _library.Unpin(id)) { _save(); _drag.Cancel(); }
                ImGui.EndPopup();
            }
        }
        ImGui.Dummy(new Vector2(available, 22 * scale));
        Remember("drop");
        var lo = ImGui.GetItemRectMin(); var hi = ImGui.GetItemRectMax();
        _drag.AppendZone(lo, hi);
        var list = ImGui.GetWindowDrawList();
        list.AddRect(lo, hi, ImGui.GetColorU32(ImGuiCol.Border), 4 * scale);
        var label = "+ 拖入下方宏标签";
        list.AddText((lo + hi - ImGui.CalcTextSize(label)) / 2, ImGui.GetColorU32(ImGuiCol.TextDisabled), label);
        ImGui.Spacing();
    }

    private void DrawTabs(IReadOnlyList<HuntMacroEntry> entries, float scale)
    {
        var startX = ImGui.GetCursorPosX();
        var right = ImGui.GetWindowContentRegionMax().X;
        var accent = new TrainTheme(TrainButtonTone.Accent);
        var neutral = new TrainTheme(TrainButtonTone.Neutral);
        var first = true;
        foreach (var entry in entries)
        {
            var width = Math.Min(190 * scale, ImGui.CalcTextSize(entry.Tab).X + ImGui.GetStyle().FramePadding.X * 2);
            if (!first && ImGui.GetCursorPosX() + ImGui.GetItemRectSize().X + width + ImGui.GetStyle().ItemSpacing.X <= right)
                ImGui.SameLine();
            else if (!first) ImGui.SetCursorPosX(startX);
            var theme = entry.Id == _selected ? accent : neutral;
            var clicked = theme.Button(Fit(entry.Tab, width - ImGui.GetStyle().FramePadding.X * 2) + "###MacroPage-" + entry.Id,
                new Vector2(width, 28 * scale));
            Remember("tab:" + entry.Id); _drag.Register(entry.Id, false);
            if (clicked && !_drag.SuppressClick) _selected = entry.Id;
            if (ImGui.BeginPopupContextItem("MacroPageMenu-" + entry.Id))
            {
                if (ImGui.MenuItem("加入宏集合", enabled: !_library.Collection.Contains(entry.Id)) && _library.Pin(entry.Id)) _save();
                if (ImGui.MenuItem("从集合移除", enabled: _library.Collection.Contains(entry.Id)) && _library.Unpin(entry.Id)) _save();
                if (!entry.BuiltIn && ImGui.MenuItem("删除自定义宏")) _delete = entry.Id;
                ImGui.EndPopup();
            }
            first = false;
        }
        var addWidth = ImGui.CalcTextSize("+").X + ImGui.GetStyle().FramePadding.X * 2;
        if (ImGui.GetCursorPosX() + ImGui.GetItemRectSize().X + addWidth + ImGui.GetStyle().ItemSpacing.X <= right) ImGui.SameLine();
        if (neutral.Button("+##AddMacroPage", new Vector2(28, 28) * scale)) { _selected = _library.Add().Id; _save(); _drag.Cancel(); _status = "已新增自定义宏"; }
        Remember("add");
    }

    private void DrawEditor(float scale)
    {
        var entry = _library.Find(_selected)!;
        var draft = _drafts.GetValueOrDefault(entry.Id, (entry.Name, entry.Text));
        ImGui.TextUnformatted("缩略名称");
        var available = ImGui.GetContentRegionAvail().X;
        ImGui.SameLine(); ImGui.SetNextItemWidth(Math.Min(180 * scale, Math.Max(80 * scale, available - 95 * scale)));
        var name = draft.Item1;
        ImGui.InputText("##MacroShortName", ref name, 180); Remember("name");
        var binding = entry.CopyOnly ? "文本页 · 快捷按钮复制正文" : entry.Id switch { "a" => "用于 HHT 的“坐标”按钮", "s" => "用于 HHS 的“坐标”按钮", _ => entry.STrainTemplateId is not null ? "S 车模板 · 来源 HHS" : "自定义宏" };
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(binding).X <
            ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X) ImGui.SameLine();
        MutedWrapped(binding);
        var text = draft.Item2;
        var style = ImGui.GetStyle();
        var helpHeight = ImGui.CalcTextSize(VariableHelpText, wrapWidth: available).Y
            + ImGui.CalcTextSize(GameCommandHelpText, wrapWidth: available).Y;
        var saveHeight = 28 * scale;
        var remaining = ImGui.GetWindowSize().Y - style.WindowPadding.Y - ImGui.GetCursorPosY();
        var fullEditorHeight = 112 * scale;
        var minimumEditorHeight = MathF.Min(fullEditorHeight, ImGui.GetFontSize() * 3 + 2 * style.FramePadding.Y);
        var editorHeight = Math.Clamp(remaining - helpHeight - saveHeight - 3 * style.ItemSpacing.Y,
            minimumEditorHeight, fullEditorHeight);
        ImGui.InputTextMultiline("##MacroTemplate", ref text, 6000, new Vector2(-1, editorHeight)); Remember("text");
        _drafts[entry.Id] = (name, text);
        ImGui.TextWrapped(VariableHelpText);
        Remember("variables");
        MutedWrapped(GameCommandHelpText);
        Remember("game-commands");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(GameCommandHelpTooltip);
        var accent = new TrainTheme(TrainButtonTone.Accent);
        if (accent.Button(entry.CopyOnly ? "保存文本" : "保存宏", new Vector2(88, 28) * scale))
        {
            if (_library.Save(entry.Id, name, text)) _save();
            _drafts.Remove(entry.Id); _status = "已保存「" + _library.Find(entry.Id)!.Name + "」";
        }
        Remember("save");
        if (entry.CopyOnly)
        {
            ImGui.SameLine();
            if (new TrainTheme(TrainButtonTone.Neutral).Button("复制正文", new Vector2(88, 28) * scale))
                _status = CopyText(text);
            Remember("copy-text");
        }
        else
        {
            if (ImGui.GetContentRegionAvail().X > 260 * scale) ImGui.SameLine();
            MutedWrapped("快捷按钮发送已保存内容");
        }
        if (_status.Length > 0) ImGui.TextWrapped(_status);
        var sendStatus = _sendStatus(); if (sendStatus.Length > 0) ImGui.TextWrapped(sendStatus);
    }

    private void DrawDeleteModal()
    {
        if (_delete == null) return;
        ImGui.OpenPopup("删除自定义宏##ConfirmMacroDelete");
        if (ImGui.BeginPopupModal("删除自定义宏##ConfirmMacroDelete", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted("删除「" + _library.Find(_delete)?.Name + "」及其集合按钮？");
            if (new TrainTheme(TrainButtonTone.Accent).Button("删除"))
            {
                if (_library.Delete(_delete)) _save();
                _drafts.Remove(_delete); if (_selected == _delete) _selected = "a";
                _delete = null; _drag.Cancel(); ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (new TrainTheme(TrainButtonTone.Neutral).Button("取消")) { _delete = null; ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
        }
    }
    private void Remember(string key) => ItemBounds[key] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
    private static void MutedWrapped(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        ImGui.TextWrapped(text); ImGui.PopStyleColor();
    }
    private static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        var length = text.Length;
        while (length > 0 && ImGui.CalcTextSize(text[..length] + "…").X > width)
        { length--; if (length > 0 && char.IsHighSurrogate(text[length - 1])) length--; }
        return text[..length] + "…";
    }
}
