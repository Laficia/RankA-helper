using Dalamud.Bindings.ImGui;
using System;
using System.Numerics;

namespace HuntHelper.Gui;

internal enum TrainExportScope { Version, Server, AllServers }

internal sealed class TrainExportWindow(string rank)
{
    private readonly TrainToolWindow _window = new(rank, "导出", "HHTTrainExport", 23);
    private string? _code;
    private string _status = string.Empty;

    internal bool IsOpen => _window.IsOpen;

    internal void Toggle()
    {
        _window.Toggle();
        _code = null;
        _status = string.Empty;
    }

    internal void Draw(string version, Func<TrainExportScope, string?> createCode, Func<string, bool> copyCode, bool singleServerSelected = true)
    {
        _window.Draw(() =>
        {
            var accent = new TrainTheme(TrainButtonTone.Accent);
            var neutral = new TrainTheme(TrainButtonTone.Neutral);
            DrawScope($"当前标签（{version}）###ExportVersion", TrainExportScope.Version);
            ImGui.BeginDisabled(!singleServerSelected);
            DrawScope(singleServerSelected ? "当前服务器###ExportServer" : "请先选择服务器标签###ExportServer", TrainExportScope.Server);
            ImGui.EndDisabled();
            DrawScope("全部服务器###ExportAllServers", TrainExportScope.AllServers);
            if (_status.Length > 0)
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextUnformatted(_status);
                ImGui.PopTextWrapPos();
            }
            if (_code is { } code)
            {
                ImGui.SetNextItemWidth(-1);
                ImGui.InputText("##ExportCode", ref code, code.Length + 1, ImGuiInputTextFlags.ReadOnly | ImGuiInputTextFlags.AutoSelectAll);
                if (ImGui.Button("重新复制")) Copy(code);
            }

            void DrawScope(string label, TrainExportScope scope)
            {
                var style = scope == TrainExportScope.Version ? accent : neutral;
                if (!style.Button(label, new Vector2(-1, 0))) return;
                _code = createCode(scope);
                if (_code is { } result) Copy(result);
                else _status = "这个范围没有可导出的记录。";
            }

            void Copy(string value) => _status = copyCode(value)
                ? "导出代码已复制到剪贴板。"
                : "导出代码已生成。剪贴板写入未确认，可重新复制或选中下方代码手动复制。";
        });
        if (!_window.IsOpen) _code = null;
    }
}
