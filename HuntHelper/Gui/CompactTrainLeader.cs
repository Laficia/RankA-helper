using Dalamud.Bindings.ImGui;
using HuntHelper.Gui.Native;
using System;
using System.Numerics;

namespace HuntHelper.Gui;

/// <summary>Compact S train controls. The caller dispatches actions after the table has finished drawing.</summary>
internal static class CompactTrainLeader
{
    internal static (Vector2 Size, Vector2 Position)? ExpandedBounds(Vector2 size, Vector2 position, float scale)
    {
        static Vector2 Floor(Vector2 v) => new(MathF.Floor(v.X), MathF.Floor(v.Y));
        var initial = new Vector2(520, 300);
        if (size != initial && size != Floor(initial * scale)) return null;
        var target = Floor(HuntTrainWindowLayout.ClampSize(new(size.X, 560 * scale), scale));
        if (target.Y <= size.Y || target.X != size.X) return null;
        var viewport = ImGui.GetMainViewport();
        var margin = new Vector2(8 * scale);
        var minimum = viewport.WorkPos + margin;
        var maximum = Vector2.Max(minimum, viewport.WorkPos + viewport.WorkSize - target - margin);
        return (target, Floor(Vector2.Clamp(position, minimum, maximum)));
    }

    internal static float ToggleWidth(float scale) =>
        MathF.Ceiling(ImGui.CalcTextSize("带车模式").X + 32 * scale);

    internal static bool Toggle(bool enabled, float scale, Vector2 size)
    {
        var theme = new TrainTheme(enabled ? TrainButtonTone.Accent : TrainButtonTone.Neutral);
        ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(.77f, .5f));
        var clicked = theme.Button("带车模式###STrainLeader", size);
        ImGui.PopStyleVar();
        var point = ImGui.GetItemRectMin() + new Vector2(10 * scale, size.Y / 2);
        var arm = enabled ? new Vector2(4, 0) : new Vector2(0, 4);
        var tip = (enabled ? new Vector2(0, 2) : new Vector2(2, 0)) * scale;
        var draw = ImGui.GetWindowDrawList();
        draw.AddLine(point - tip - arm * scale, point + tip, theme.LabelColor, 1.5f * scale);
        draw.AddLine(point - tip + arm * scale, point + tip, theme.LabelColor, 1.5f * scale);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(enabled ? "关闭带车模式" : "按服务器标签与车序带车");
        return clicked;
    }

    internal static NativeTrainAction? Draw(TrainLeaderView view, float scale,
        Action<NativeTrainAction, Vector2, Vector2>? observe = null)
    {
        if (!view.Enabled) return null;
        // If Sonar advances the train while the mouse is held, the release belongs to the old stop.
        ImGui.PushID(view.CurrentKey);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(9, 7) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 5) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(6, 4) * scale);
        NativeTrainAction? action = null;
        if (ImGui.BeginTable("##STrainLeaderPanel", 1, ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoSavedSettings))
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.FrameBg, .52f));
            if (view.CurrentKey.Length > 0)
            {
                DrawStops(view, scale);
                ImGui.Separator();
                DrawActions();
            }
            else
            {
                ImGui.TextUnformatted(view.Current);
                if (view.HasLater) Button(NativeTrainAction.LeaderResume, "继续暂跳", "继续查找本轮暂跳的站点", accent: true);
            }
            if (view.Feedback.Length > 0)
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextUnformatted(view.Feedback);
                ImGui.PopTextWrapPos();
            }
            if (view.CanUndo)
            {
                var gap = ImGui.GetStyle().ItemSpacing.X;
                if (view.Feedback.Length > 0 && ImGui.GetItemRectSize().X + gap + Width("撤回") <= ImGui.GetContentRegionAvail().X)
                    ImGui.SameLine();
                Button(NativeTrainAction.LeaderUndo, "撤回", "撤回上次跳站或击杀推进");
            }
            ImGui.EndTable();
        }
        ImGui.PopStyleVar(3);
        ImGui.PopID();
        return action;

        static float Width(string text) => MathF.Ceiling(ImGui.CalcTextSize(text).X + 2 * ImGui.GetStyle().FramePadding.X);

        void Button(NativeTrainAction id, string label, string hint, float width = 0, bool accent = false, bool enabled = true)
        {
            var theme = new TrainTheme(accent ? TrainButtonTone.Accent : TrainButtonTone.Neutral);
            if (!enabled) ImGui.BeginDisabled();
            if (theme.Button(label, new(width, MathF.Max(27 * scale, ImGui.GetFrameHeight())))) action = id;
            if (!enabled) ImGui.EndDisabled();
            observe?.Invoke(id, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(hint);
        }

        void DrawActions()
        {
            float gap = ImGui.GetStyle().ItemSpacing.X;
            float width = ImGui.GetContentRegionAvail().X;
            float right = ImGui.GetCursorPosX() + width;
            float copy = Width("复制车序"), report = Width("报时"), skip = Width("跳站"), advance = Width("击杀并推进");
            float actions = copy + report + skip + advance + 3 * gap;
            float clock = Width(view.Clock);
            var single = clock + gap + actions <= width;
            var split = actions > width;
            var extra = split || single ? 0 : MathF.Floor((width - actions) / 4);
            if (clock > width)
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextUnformatted(view.Clock);
                ImGui.PopTextWrapPos();
            }
            Button(NativeTrainAction.LeaderTime, clock <= width ? view.Clock : "编辑时间", "编辑当前站开怪时间");
            if (single) { ImGui.SameLine(); ImGui.SetCursorPosX(right - actions); }
            Button(NativeTrainAction.LeaderCopy, "复制车序", "复制未击杀的 S 怪车序", copy + extra);
            if (copy + gap + report <= width) ImGui.SameLine();
            Button(NativeTrainAction.LeaderReport, "报时", view.CanReport ? "发送当前站开怪时间" : "暂时无法报时",
                report + extra, enabled: view.CanReport);
            if (!split) ImGui.SameLine();
            Button(NativeTrainAction.LeaderSkip, "跳站", "本轮暂时跳过，保留存活标记", skip + extra);
            if (skip + gap + advance <= width) ImGui.SameLine();
            Button(NativeTrainAction.LeaderAdvance, "击杀并推进", "标记当前站死亡并切换到下一站", advance + extra, accent: true);
        }
    }

    private static void DrawStops(TrainLeaderView view, float scale)
    {
        var text = TrainTheme.Color(ImGuiCol.Text);
        var secondary = Vector4.Lerp(text, TrainTheme.Color(ImGuiCol.TextDisabled), .36f);
        var accent = Vector4.Lerp(text, TrainTheme.Color(ImGuiCol.CheckMark), .5f);
        var gap = ImGui.GetStyle().ItemSpacing;
        var line = ImGui.GetTextLineHeight();
        var timerWidth = MathF.Max(ImGui.CalcTextSize("距开怪").X, ImGui.CalcTextSize(view.Countdown).X * 1.36f) + 15 * scale;
        var width = ImGui.GetContentRegionAvail().X;
        var side = width >= timerWidth + 11 * ImGui.GetFontSize();
        var end = ImGui.GetCursorPosX() + width;
        var stopEnd = side ? end - timerWidth - gap.X : end;
        ImGui.BeginGroup();
        Station("当前站", view.Current, accent, text);
        Station("下一站", view.Next, secondary, secondary);
        ImGui.EndGroup();
        if (side)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosX(end - timerWidth);
        }
        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        if (side) draw.AddLine(origin, origin + new Vector2(0, line * 2 + gap.Y), ImGui.GetColorU32(ImGuiCol.Separator));
        var center = origin.X + timerWidth / 2 + (side ? 3 * scale : 0);
        draw.AddText(new(center - ImGui.CalcTextSize("距开怪").X / 2, origin.Y), ImGui.GetColorU32(secondary), "距开怪");
        var countdownColor = Vector4.Lerp(text, TrainTheme.Color(ImGuiCol.PlotHistogram), .65f);
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 1.36f,
            new(center - ImGui.CalcTextSize(view.Countdown).X * .68f, origin.Y + line + scale),
            ImGui.GetColorU32(countdownColor), view.Countdown, 0);
        ImGui.Dummy(new(timerWidth, 2.36f * line + scale));

        void Station(string label, string value, Vector4 labelColor, Vector4 valueColor)
        {
            ImGui.TextColored(labelColor, label);
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Text, valueColor);
            ImGui.PushTextWrapPos(stopEnd);
            ImGui.TextUnformatted(value);
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
        }
    }
}
