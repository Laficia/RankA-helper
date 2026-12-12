// Modified from NiGuangOwO/LuckyStar MainWindow, 2026-11-14. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;
using ECommons.DalamudServices;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
namespace LuckyStar;
public sealed class MainWindow : Window, IDisposable
{
    private readonly FarmController controller = new();
    private uint? bRankTerritory;
    private BRankMap? bRankMap;
    private string? bRankDataError;
    private readonly HashSet<uint> bRankSelection = [];
    private string bRankKillInput;
    private static readonly int[] RowOrder = [1,2,3,0,4,5,6];
    public MainWindow() : base("LuckyStar###LuckyStarMOGAI")
    {
        Size = new Vector2(600,460); SizeCondition=ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize=new(540,400), MaximumSize=new(float.MaxValue,float.MaxValue) };
        var savedGoal = Plugin.Configuration.BRankKillGoal;
        bRankKillInput = savedGoal > 0 ? savedGoal.ToString(CultureInfo.InvariantCulture) : "";
    }
    public void Dispose()=>controller.Dispose();
    public void Stop()=>controller.Stop();
    public string StatusJson()=>controller.StatusJson();
    public bool ResumeFromCheckpoint(string json)
    {
        if(Plugin.Configuration.SelectedFarm!=0)return false;
        if(json.Length>8192)return false;
        try{return JsonSerializer.Deserialize<FarmCheckpoint>(json) is { } checkpoint && StartSelected(checkpoint);}
        catch(JsonException){return false;}
    }
    public bool StartSelected(FarmCheckpoint? checkpoint=null)
    {
        var config=Plugin.Configuration;
        var profile=FarmProfiles.Profile(config.SelectedFarm,config.Selections[config.SelectedFarm]);
        // RubyPatrol picks live points on arrival at each cave.
        var points = config.SelectedFarm == 0 ? [] : FarmProfiles.Preset(config.SelectedFarm, config.Selections[config.SelectedFarm]);
        var started=controller.Start(profile,points,checkpoint);
        if (config.SelectedFarm != 0 && started) return true;
        var message=started ? "农怪已启动："+controller.State : "无法开始农怪："+controller.State;
        if(started){Svc.Chat.Print("[LuckyStarMOGAI] "+message);Svc.Toasts.ShowNormal(message);}
        else{Svc.Chat.PrintError("[LuckyStarMOGAI] "+message);Svc.Toasts.ShowError(message);Svc.Log.Warning(message);}
        return started;
    }
    public override void Draw()
    {
        DrawTopBar();
        if(!ImGui.BeginTabBar("mainTab"))return;
        if (ImGui.BeginTabItem("农怪"))
        {
            if (ImGui.BeginChild("FarmContent", Vector2.Zero)) DrawFarmTab();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("B级狩猎"))
        {
            if (ImGui.BeginChild("HuntContent", Vector2.Zero)) DrawBRankTab();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }
        if (Plugin.Configuration.DevMode && ImGui.BeginTabItem("Debug"))
        {
            DrawDebugTab();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }
    private void DrawTopBar()
    {
        var config = Plugin.Configuration;
        var style = ImGui.GetStyle();
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var devWidth = CheckboxWidth("开发者模式");
        if (ImGui.Button("停止")) controller.Stop();
        if (!controller.ShowingBRank && !controller.ShowingRuby && controller.Legacy.DataIndex == 0 && controller.Legacy.WaitingFirst)
        {
            ImGui.SameLine();
            if (ImGui.Button("强制跳过")) controller.Legacy.ForceSkipFirst();
        }
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.PushTextWrapPos(right - devWidth - style.ItemSpacing.X);
        var running = controller.IsRunning;
        if (running) ImGui.PushStyleColor(ImGuiCol.Text, ImGuiColors.HealerGreen);
        ImGui.TextUnformatted(controller.State);
        if (running) ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
        ImGui.SameLine(right - devWidth);
        if (ImGui.Checkbox("开发者模式", ref config.DevMode)) config.Save();

        ImGui.BeginDisabled(controller.IsRunning);
        if (ImGui.Checkbox("首怪延迟下骑", ref config.DelayEnable)) config.Save();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("农怪时，每轮第一只刷新后延迟下坐骑。");
        if (config.DelayEnable)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 5.5f);
            if (ImGui.InputInt("秒", ref config.DelayTime))
            {
                config.DelayTime = Math.Max(config.DelayTime, 0);
                config.Save();
            }
        }
        var comboWidth = ImGui.CalcTextSize("RotationSolverReborn").X + ImGui.GetFrameHeight() + 2 * style.FramePadding.X + 6;
        var comboStart = right - comboWidth - ImGui.CalcTextSize("循环").X - style.ItemSpacing.X;
        if (ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + style.ItemSpacing.X <= comboStart)
            ImGui.SameLine(comboStart);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("循环");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Min(comboWidth, ImGui.GetContentRegionAvail().X));
        var rotation = (int)config.Rotation;
        if (ImGui.Combo("##循环插件", ref rotation, CombatRotationSession.Names, CombatRotationSession.Names.Length))
        {
            config.Rotation = (RotationProvider)rotation;
            config.Save();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && controller.CombatAvailability is { Length: > 0 } reason)
            ImGui.SetTooltip(reason);
        ImGui.EndDisabled();
        ImGui.Spacing();
    }
    private static float CheckboxWidth(string label) =>
        ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(label).X;

    private void DrawFarmTab()
    {
        var width = ImGui.GetContentRegionAvail().X;
        var titleWidth = Math.Min(width * .39f, FarmProfiles.Titles.Max(title => ImGui.CalcTextSize(title).X) + 4);
        var buttonWidth = ImGui.GetFontSize() * 2.6f;
        var flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.NoPadOuterX;
        if (!ImGui.BeginTable("FarmList", 3, flags)) return;
        ImGui.TableSetupColumn("项目", ImGuiTableColumnFlags.WidthFixed, titleWidth);
        ImGui.TableSetupColumn("小怪", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("启动", ImGuiTableColumnFlags.WidthFixed, buttonWidth);
        ImGui.BeginDisabled(controller.IsRunning);
        foreach (var farm in RowOrder) DrawFarmRow(farm);
        ImGui.EndDisabled();
        ImGui.EndTable();
    }
    private void DrawFarmRow(int farm)
    {
        var config = Plugin.Configuration;
        var choices = config.Selections[farm];
        ImGui.PushID(farm);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(FarmProfiles.Titles[farm]);
        ImGui.TableNextColumn();
        if (farm != 6)
        {
            for (var i = 0; i < choices.Length; i++)
            {
                var label = FarmProfiles.Labels[farm][i];
                if (i > 0) SameLineIfFits(CheckboxWidth(label));
                if (ImGui.Checkbox(label, ref choices[i])) config.Save();
            }
        }
        ImGui.TableNextColumn();
        var empty = farm != 6 && !choices.Contains(true);
        ImGui.BeginDisabled(empty);
        if (ImGui.Button("Go", new Vector2(-1, 0)))
        {
            config.SelectedFarm = farm;
            if (farm == 6) choices[0] = true;
            config.Save();
            StartSelected();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (empty) ImGui.SetTooltip("请至少勾选一种小怪");
            else if (farm == 0) ImGui.SetTooltip("可从玉水村、农怪洞穴或海底开始。\n洞穴和骑乘选项位于开发者模式的运行设置中。");
        }
        ImGui.EndDisabled();
        ImGui.PopID();
    }
    private static void SameLineIfFits(float width)
    {
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right)
            ImGui.SameLine();
    }
    private void DrawBRankTab()
    {
        var territory = Svc.ClientState.TerritoryType;
        if (bRankTerritory != territory)
        {
            bRankTerritory = territory;
            bRankDataError = null;
            bRankMap = null;
            bRankSelection.Clear();
            try
            {
                bRankMap = GameBRankCatalog.ForTerritory(territory);
                if (bRankMap is { } current) bRankSelection.UnionWith(current.Marks.Select(mark => mark.NameId));
            }
            catch (Exception ex)
            {
                bRankDataError = "无法读取 B 怪名单或巡航点位";
                Svc.Log.Error(ex, bRankDataError);
            }
        }
        if (bRankMap is not { } map)
        {
            ImGui.TextUnformatted(bRankDataError ?? "当前地图没有可用的 B 怪巡航路线");
            return;
        }

        var patrol = controller.BRank;
        ImGui.Spacing();
        ImGui.TextUnformatted($"当前地图　{map.Label}");
        ImGui.Spacing();
        ImGui.BeginDisabled(controller.IsRunning);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("狩猎目标");
        for (var i = 0; i < map.Marks.Length; i++)
        {
            var mark = map.Marks[i];
            SameLineIfFits(CheckboxWidth(mark.Label));
            var selected = bRankSelection.Contains(mark.NameId);
            if (!ImGui.Checkbox($"{mark.Label}##BRank{mark.NameId}", ref selected)) continue;
            if (selected) bRankSelection.Add(mark.NameId);
            else bRankSelection.Remove(mark.NameId);
        }
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("每种击杀");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 7);
        ImGui.InputTextWithHint("##BRankKillGoal", "输入正整数", ref bRankKillInput, 16, ImGuiInputTextFlags.CharsDecimal);
        ImGui.SameLine();
        ImGui.TextUnformatted("次");
        var validGoal = int.TryParse(bRankKillInput, NumberStyles.None, CultureInfo.InvariantCulture, out var killGoal) && killGoal > 0;
        SameLineIfFits(ImGui.CalcTextSize("开始巡航").X + 2 * ImGui.GetStyle().FramePadding.X);
        ImGui.BeginDisabled(bRankSelection.Count == 0 || !validGoal);
        if (ImGui.Button("开始巡航"))
        {
            var config = Plugin.Configuration;
            if (config.BRankKillGoal != killGoal)
            {
                config.BRankKillGoal = killGoal;
                config.Save();
            }
            if (!controller.StartBRank(map, bRankSelection, killGoal))
                Svc.Chat.PrintError("[LuckyStarMOGAI] " + controller.State);
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        if (!validGoal && bRankKillInput.Length > 0)
            ImGui.TextColored(ImGuiColors.DalamudYellow, "请输入大于 0 的整数");
        else if (bRankSelection.Count == 0)
            ImGui.TextColored(ImGuiColors.DalamudYellow, "请至少勾选一种 B 怪");
        else if (!patrol.Running)
            ImGui.TextDisabled("所选目标全部达标后自动停止并通知。");
        if (controller.ShowingBRank && patrol.Scope.Territory == map.Territory && patrol.Selected.Count > 0)
        {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextDisabled(patrol.Running ? "本次进度" : "上次进度");
            foreach (var mark in patrol.Selected)
            {
                var count = patrol.Kills.GetValueOrDefault(mark.NameId);
                var text = $"{mark.Label}　{count} / {patrol.KillGoal}";
                if (count >= patrol.KillGoal) ImGui.TextColored(ImGuiColors.HealerGreen, text);
                else ImGui.TextUnformatted(text);
            }
        }
    }
    private void DrawDebugTab()
    {
        if(!ImGui.BeginChild("DebugContent",Vector2.Zero)){ImGui.EndChild();return;}
        var player=Svc.Objects.LocalPlayer;
        ImGui.TextUnformatted($"坐标　{player?.Position}");
        if(ImGui.Button("复制坐标"))ImGui.SetClipboardText($"({player?.Position.X}f,{player?.Position.Y}f,{player?.Position.Z}f),");
        ImGui.Separator();
        if(controller.ShowingBRank)
            ImGui.TextUnformatted($"B 怪巡查轮次：{controller.BRank.Laps}");
        else if(controller.ShowingRuby)
        {
            ImGui.Text($"洞穴: {RubyCaves.All[controller.Ruby.CaveIndex].Name}");
            ImGui.TextUnformatted($"当前阶段　{controller.Ruby.Phase}　已巡洞穴　{controller.Ruby.CompletedVisits}");
        }
        else
        {
            var legacy = controller.Legacy;
            ImGui.TextUnformatted($"点位索引　{legacy.DataIndex} / {legacy.CurrentList.Count}　水平距离　{legacy.PosDistance:F2}");
            ImGui.TextWrapped($"等待首怪　{legacy.WaitingFirst}　待起飞　{legacy.NeedToTakeOff}　准备换点　{legacy.ReadyToTheNextPos}");
        }
        if(!controller.ShowingBRank && controller.ActiveProfile is { } active)
        {
            ImGui.Separator();ImGui.TextUnformatted(active.Name);
            foreach(var name in active.Names)
                ImGui.Text($"{FarmController.MobName(name)}：{controller.Deaths.GetValueOrDefault(name)}/{active.Goals?.GetValueOrDefault(name)}");
        }
        if(ImGui.CollapsingHeader("运行设置"))DrawRunSettings();
        if(ImGui.CollapsingHeader("关于与许可证"))
        {
            ImGui.TextWrapped("原作 NiGuangOwO/LuckyStar，定制 Laficia。AGPL-3.0-or-later；完整许可随包附带 LICENSE.md，源码随发行版提供。");
            ImGui.TextUnformatted("https://github.com/Laficia/RankA-helper");
        }
        ImGui.EndChild();
    }
    private void DrawRunSettings()
    {
        var config=Plugin.Configuration;
        ImGui.BeginDisabled(controller.IsRunning);
        if(config.Rotation is RotationProvider.RotationSolverReborn or RotationProvider.Prome)
            if(ImGui.Checkbox("一键托管循环（自动开启，停止时释放）",ref config.AllowRotationStart))config.Save();
        if(ImGui.Checkbox("红玉海：小怪之间自动上坐骑（潜水也骑乘）",ref config.MountBetweenTargets))config.Save();
        if(config.MountBetweenTargets && ImGui.Checkbox("红玉海：骑乘使用飞行寻路（包含洞内）",ref config.FlyBetweenTargets))config.Save();
        ImGui.TextUnformatted("红玉海洞穴：");
        for(var i=0;i<RubyCaves.All.Length;i++)if(ImGui.Checkbox(RubyCaves.All[i].Name,ref config.RubyCaves[i]))config.Save();
        ImGui.EndDisabled();
        ImGui.TextColored(ImGuiColors.DalamudYellow,FarmProfiles.EorzeaDate(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        ImGui.TextWrapped("观梦螺、无壳观梦螺各 100；还受满月和 S 怪冷却影响。数量完成不代表确认 S 怪刷新。本次只统计本机观测死亡，重新开始清零。");
        ImGui.TextWrapped("需要国服 vnavmesh 和配置好的循环插件。请勿同时运行原 LuckyStar 或 HHT 找怪。Wrath 严格限定目标时需关闭 AoEIgnoreManual。");
        if(controller.CombatAvailability is {Length:>0} reason)ImGui.TextWrapped(reason);
        ImGui.TextWrapped(controller.CombatStatus);
    }
}
