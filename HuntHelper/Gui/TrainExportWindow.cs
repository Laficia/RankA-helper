using Dalamud.Bindings.ImGui;
using System;
using System.Numerics;

namespace HuntHelper.Gui;

internal enum TrainExportScope { Version, Server, AllServers }

internal sealed class TrainExportWindow(string rank)
{
    private readonly string _title = $"{(rank == "S" ? "S 怪记录" : "狩猎车")} · 导出###HHTTrainExport{rank}";
    private bool _open;
    private bool _focus;
    private bool _centerAfterLayout;
    private Vector2 _lastPosition;
    private Vector2 _lastSize;
    private string? _code;
    private string _status = string.Empty;

    internal bool IsOpen => _open;

    internal void Open()
    {
        if (!_open)
        {
            _code = null;
            _status = string.Empty;
        }
        _open = _focus = true;
    }

    internal void Draw(string version, Func<TrainExportScope, string?> createCode, Func<string, bool> copyCode, bool singleServerSelected = true)
    {
        var viewport = ImGui.GetMainViewport();
        var style = ImGui.GetStyle();
        var font = ImGui.GetFontSize();
        var frame = ImGui.GetFrameHeight();
        var margin = new Vector2(MathF.Ceiling(font * .5f));
        var available = viewport.WorkSize - 2 * margin;
        // The game can briefly report an empty work area when minimized or switching display modes.
        if ((viewport.Flags & ImGuiViewportFlags.Minimized) != 0 ||
            available.X < font * 8 || available.Y < frame * 2 + style.WindowPadding.Y * 2)
        {
            _lastSize = default;
            return;
        }

        var width = MathF.Min(available.X, MathF.Ceiling(font * 23 + style.WindowPadding.X * 2));
        var minHeight = MathF.Min(available.Y, MathF.Ceiling(frame * 4 + style.WindowPadding.Y * 2 + style.ItemSpacing.Y * 2));
        ImGui.SetNextWindowSizeConstraints(new(width, minHeight), new(width, available.Y));
        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowCollapsed(false, ImGuiCond.Always);
        bool restore = _focus || _lastSize == Vector2.Zero;
        if (restore || _centerAfterLayout)
        {
            ImGui.SetNextWindowDockID(0, ImGuiCond.Always);
            ImGui.SetNextWindowPos(viewport.WorkPos + viewport.WorkSize * .5f, ImGuiCond.Always, new Vector2(.5f));
            if (_focus) ImGui.SetNextWindowFocus();
            // Auto-fit measures the contents in Begin and uses that height on the following frame.
            _centerAfterLayout = restore;
            _focus = false;
        }
        else if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            var size = new Vector2(width, Math.Clamp(_lastSize.Y, minHeight, available.Y));
            var origin = viewport.WorkPos + margin;
            var position = Vector2.Clamp(_lastPosition, origin, origin + (available - size));
            if (position != _lastPosition) ImGui.SetNextWindowPos(position, ImGuiCond.Always);
        }

        const ImGuiWindowFlags flags = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking;
        if (ImGui.Begin(_title, ref _open, flags))
        {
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
                if (!ImGui.Button(label, new Vector2(-1, 0))) return;
                _code = createCode(scope);
                if (_code is { } result) Copy(result);
                else _status = "这个范围没有可导出的记录。";
            }

            void Copy(string value) => _status = copyCode(value)
                ? "导出代码已复制到剪贴板。"
                : "导出代码已生成。剪贴板写入未确认，可重新复制或选中下方代码手动复制。";
        }
        _lastPosition = ImGui.GetWindowPos();
        _lastSize = ImGui.GetWindowSize();
        ImGui.End();
        if (!_open) _code = null;
    }
}
