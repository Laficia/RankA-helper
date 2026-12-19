// LuckyStarMOGAI Mini Floating HUD, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using System;
using System.Numerics;

namespace LuckyStar;

public sealed class MiniHudWindow : Window
{
    private readonly FarmController controller;
    private readonly Action toggleMainWindow;

    public MiniHudWindow(FarmController controller, Action toggleMainWindow)
        : base("LuckyStarMOGAI 迷你状态条###LuckyStarMiniHud",
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse)
    {
        this.controller = controller;
        this.toggleMainWindow = toggleMainWindow;
        RespectCloseHotkey = false;
        IsOpen = true;
    }

    public override bool DrawConditions()
    {
        var config = Plugin.Configuration;
        if (!config.ShowMiniHud) return false;
        return !config.MiniHudOnlyWhenRunning || controller.IsRunning || controller.IsTraveling || controller.CleanupFailed;
    }

    public override void PreDraw()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 6f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(7f, 3f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(7f, 4f));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.08f, 0.10f, 0.14f, 0.90f));
        ImGui.PushStyleColor(ImGuiCol.Border, UiTheme.CardBorder);
    }

    public override void PostDraw()
    {
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(5);
    }

    public override void Draw()
    {
        var running = controller.IsRunning;
        var traveling = controller.IsTraveling;
        var failed = controller.CleanupFailed;
        var dotColor = failed ? UiTheme.Danger : running ? UiTheme.Success : traveling ? UiTheme.Accent : UiTheme.Muted;

        UiTheme.DrawStatusDot(dotColor, 4.2f, glow: running || traveling);
        ImGui.SameLine(0, 4);

        ImGui.AlignTextToFramePadding();
        var state = controller.State;
        var shortState = state.Length > 22 ? state[..22] + "..." : state;
        ImGui.TextColored(failed ? UiTheme.Danger : running ? UiTheme.Success : traveling ? UiTheme.Accent : UiTheme.TextBright, shortState);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(state);

        var progress = controller.CompactProgressText();
        if (!string.IsNullOrEmpty(progress))
        {
            ImGui.SameLine();
            ImGui.TextColored(UiTheme.Muted, "|");
            ImGui.SameLine();
            ImGui.TextColored(UiTheme.Accent, progress);
        }

        if (controller.Elapsed is { } elapsed)
        {
            ImGui.SameLine();
            ImGui.TextColored(UiTheme.Muted, "|");
            ImGui.SameLine();
            ImGui.TextColored(UiTheme.Muted, UiTheme.FormatElapsed(elapsed));
        }

        if (running || traveling || failed)
        {
            ImGui.SameLine();
            if (UiTheme.DangerButton(traveling ? "取消##HudStop" : "停止##HudStop"))
                controller.Stop();
        }

        ImGui.SameLine();
        if (ImGui.Button("主窗##HudMain"))
            toggleMainWindow();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("呼出或隐藏 LuckyStarMOGAI 主窗口（可拖动本状态条至任意位置）");
    }
}
