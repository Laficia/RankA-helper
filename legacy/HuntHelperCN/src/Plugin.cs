using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace HuntHelperCN.Migration;

// An opt-in legacy package only. No hunt commands, service overrides, configuration writes or downloads.
public sealed class Plugin : IDalamudPlugin
{
    internal const string Target = "RankA/S Helper";
    internal const string Feed = "https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json";
    private readonly IDalamudPluginInterface plugin;
    private readonly IClientState client;
    private bool visible = true;
    private bool requested;
    private string feedback = "";

    public Plugin(IDalamudPluginInterface plugin, IClientState client)
    {
        this.plugin = plugin;
        this.client = client;
        plugin.UiBuilder.OpenMainUi += Open;
        plugin.UiBuilder.OpenConfigUi += Open;
        plugin.UiBuilder.Draw += Draw;
    }

    private void Open()
    {
        feedback = "";
        visible = requested = true;
    }

    private void Draw()
    {
        if (!visible || (!requested && !client.IsLoggedIn)) return;
        var viewport = ImGui.GetMainViewport();
        var width = Math.Min(450 * ImGuiHelpers.GlobalScale, viewport.WorkSize.X * .93f);
        if (width <= 0 || viewport.WorkSize.Y <= 0) return;
        ImGui.SetNextWindowPos(viewport.WorkPos + viewport.WorkSize * .5f, ImGuiCond.Appearing, new Vector2(.5f));
        ImGui.SetNextWindowSize(new Vector2(width, 0), ImGuiCond.Always);
        ImGui.SetNextWindowSizeConstraints(Vector2.Zero, new Vector2(width, viewport.WorkSize.Y * .92f));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize;
        var draw = ImGui.Begin("HuntHelperCN 已停更###HuntHelperCNMigration", ref visible, flags);
        try
        {
            if (!draw || !visible) return;
            ImGui.TextUnformatted("新版插件   " + Target);
            ImGui.TextWrapped("旧版已停止找怪和录制，请在卫月中换装新版。");
            ImGui.Separator();
            ImGui.TextWrapped("1. 停用 HuntHelperCN，保留旧配置和车序。");
            ImGui.TextWrapped("2. 刷新原订阅，搜索并安装 RankA/S Helper。");
            ImGui.TextWrapped("3. 用 /hht 和 /hhs 核对 A 车、S 车和宏。");
            ImGui.TextWrapped("已安装新版？停用旧版后，直接启用新版即可。");
            ImGui.Separator();
            if (ImGui.Button("复制新版名称")) Copy(Target, "已复制新版名称");
            ContinueRowIfFits("复制订阅地址");
            if (ImGui.Button("复制订阅地址")) Copy(Feed, "已复制订阅地址");
            ContinueRowIfFits("知道了");
            if (ImGui.Button("知道了")) visible = false;
            if (feedback.Length > 0) ImGui.TextWrapped(feedback);
        }
        finally { ImGui.End(); }
    }

    private static void ContinueRowIfFits(string label)
    {
        var style = ImGui.GetStyle();
        var nextRight = ImGui.GetItemRectMax().X + style.ItemSpacing.X +
            ImGui.CalcTextSize(label).X + 2 * style.FramePadding.X;
        if (nextRight <= ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X)
            ImGui.SameLine();
    }

    private void Copy(string value, string success)
    {
        try { ImGui.SetClipboardText(value); feedback = success; }
        catch (Exception) { feedback = "剪贴板不可用，请稍后重试。"; }
    }

    public void Dispose()
    {
        plugin.UiBuilder.Draw -= Draw;
        plugin.UiBuilder.OpenConfigUi -= Open;
        plugin.UiBuilder.OpenMainUi -= Open;
        visible = false;
    }
}
