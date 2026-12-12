using HuntHelper.Gui.Native;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HuntHelper.Gui;

public sealed partial class HuntPointMacroUI
{
    internal Action? OpenLegacyUi { get; set; }

    internal NativeFormSnapshot NativeSnapshot()
    {
        if (!_open || !NativePresentation) return NativeFormSnapshot.Hidden;
        var entries = _library.Entries;
        var entry = FindEntry(entries, _selected) ?? entries[0];
        _selected = entry.Id;
        var draft = _drafts.GetValueOrDefault(_selected, (entry.Name, entry.Text));
        var rows = new List<NativeFormRow>();
        if (_delete != null)
        {
            rows.Add(new("confirm-text", $"删除「{_library.Find(_delete)?.Name}」及其集合按钮？", NativeFormKind.Label));
            rows.Add(new("confirm", "", NativeFormKind.Buttons, Choices: new[] { new NativeFormChoice("delete-confirm", "确认删除"), new NativeFormChoice("delete-cancel", "取消") }));
        }
        var source = entry.SendRank(_sourceRank);
        rows.Add(new("source", "发送来源", NativeFormKind.Choice, source, Enabled: entry.STrainTemplateId is null, Choices: new[] { new NativeFormChoice("A", "A 怪狩猎车"), new NativeFormChoice("S", "S 怪记录") }));
        rows.Add(new("target", _target?.Invoke(source) ?? "先在 HHT / HHS 选中怪物记录", NativeFormKind.Label));
        var busy = _busy();
        var sRecord = _selectedSMob?.Invoke();
        var currentWorld = _currentWorld?.Invoke() ?? 0;
        rows.Add(new("collection", "宏集合", NativeFormKind.Collection,
            Choices: _library.Collection.Select(id => FindEntry(entries, id)).OfType<Utilities.HuntMacroEntry>()
                .Select(e => new NativeFormChoice(e.Id, e.Name, Tooltip: e.Name + "\n" + EntryPreview(e, sRecord, currentWorld) +
                    (e.CopyOnly ? "\n点击复制；右键编辑或移出集合" : "\n点击发送；右键编辑或移出集合"),
                    Enabled: e.CopyOnly || !busy)).ToArray()));
        rows.Add(new("pages", "", NativeFormKind.Pages, _selected,
            Choices: entries.Select(e => new NativeFormChoice(e.Id, e.Tab, e.Id == _selected, PageTooltip(e, sRecord, currentWorld))).ToArray()));
        rows.Add(new("name:" + _selected, "缩略名称", NativeFormKind.Input, draft.Item1));
        rows.Add(new("text:" + _selected, "宏正文", NativeFormKind.Multiline, draft.Item2,
            Tooltip: "支持中文输入与多行宏，Enter 换行；编辑不会自动发送。快捷按钮只发送已保存的正文。"));
        rows.Add(new("variables", VariableHelpText, NativeFormKind.Label, WrapLabel: true));
        rows.Add(new("game-commands", GameCommandHelpText, NativeFormKind.Label, Tooltip: GameCommandHelpTooltip, WrapLabel: true));
        var actions = new List<NativeFormChoice> { new("save", entry.CopyOnly ? "保存文本" : "保存宏") };
        if (entry.CopyOnly) actions.Add(new("copy-text", "复制正文"));
        actions.Add(new("pin-selected", "加入宏集合", Enabled: !_library.Collection.Contains(_selected)));
        rows.Add(new("save-row", "", NativeFormKind.Buttons, Choices: actions));
        var shownTemplate = CurrentTemplate(_library.STrainTemplates);
        var templateTip = shownTemplate == null ? "暂无 S 车模板" :
            shownTemplate.TryRenderNativeText(sRecord, currentWorld, out var tip) ? tip : shownTemplate.Text;
        var toolbar = new List<NativeFormChoice> { new("legacy", "原版窗口"), new("et", "ET 换算", _etWindow.IsOpen), new("templates", "S 车模板", _templateWindow.IsOpen, Tooltip: templateTip) };
        if (_openedFromRank == "S") toolbar.Add(new("thanks", "感谢触发", _thanksWindow.IsOpen));
        if (busy) toolbar.Insert(0, new("cancel", "取消发送"));
        return new(true, toolbar, rows, string.Join(" · ", new[] { _status, _sendStatus() }.Where(s => s.Length > 0)));
    }

    internal void NativeDispatch(NativeFormRequest request)
    {
        if (request.Key.StartsWith("name:", StringComparison.Ordinal) || request.Key.StartsWith("text:", StringComparison.Ordinal))
        {
            var id = request.Key[5..]; var entry = _library.Find(id); if (entry == null) return;
            var previous = _drafts.GetValueOrDefault(id, (entry.Name, entry.Text));
            _drafts[id] = request.Key.StartsWith("name:", StringComparison.Ordinal) ? (request.Value, previous.Item2) : (previous.Item1, request.Value);
            return;
        }
        switch (request.Key)
        {
            case "close": _open = false; break;
            case "legacy": OpenLegacyUi?.Invoke(); break;
            case "et": ToggleEtWindow(); break;
            case "templates": ToggleTemplates(); break;
            case "thanks": ToggleThanks(); break;
            case "copy-text":
                if (_library.Find(_selected) is { CopyOnly: true } textPage)
                    _status = CopyPageText(textPage, _drafts.TryGetValue(_selected, out var textDraft) ? textDraft.Text : textPage.Text);
                break;
            case "source": _sourceRank = request.Value == "S" ? "S" : "A"; break;
            case "pages": case "edit": if (_library.Find(request.Value) != null) _selected = request.Value; break;
            case "add": _selected = _library.Add().Id; _save(); _status = "已新增自定义宏"; break;
            case "save":
                var entry = _library.Find(_selected); if (entry == null) break;
                var draft = _drafts.GetValueOrDefault(_selected, (entry.Name, entry.Text));
                if (_library.Save(_selected, draft.Item1, draft.Item2)) _save();
                _drafts.Remove(_selected); _status = "已保存「" + _library.Find(_selected)!.Name + "」"; break;
            case "send":
                if (_library.Find(request.Value) is { } saved) UseSavedMacro(saved);
                break;
            case "cancel": _cancel(); break;
            case "pin-selected": if (_library.Pin(_selected)) _save(); break;
            case "pin": if (_library.Pin(request.Value, request.Target.Length == 0 ? null : request.Target, request.After)) _save(); break;
            case "unpin": if (_library.Unpin(request.Value)) _save(); break;
            case "delete": if (_library.Find(request.Value) is { BuiltIn: false }) _delete = request.Value; break;
            case "delete-cancel": _delete = null; break;
            case "delete-confirm":
                if (_delete != null && _library.Delete(_delete)) { _drafts.Remove(_delete); _save(); if (_selected == _delete) _selected = "a"; }
                _delete = null; break;
        }
    }
}
