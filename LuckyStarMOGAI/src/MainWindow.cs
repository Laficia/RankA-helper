// Modified from NiGuangOwO/LuckyStar MainWindow, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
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
    private string bRankMapFilter = "";
    private static readonly int[] RowOrder = [1, 2, 3, 0, 4, 5, 6];
    private static readonly int[] QuickGoals = [1, 5, 10, 20];

    public MainWindow() : base("LuckyStarMOGAI###LuckyStarMOGAI")
    {
        Size = new Vector2(660, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new(560, 430),
            MaximumSize = new(float.MaxValue, float.MaxValue)
        };
        var savedGoal = Plugin.Configuration.BRankKillGoal;
        bRankKillInput = savedGoal > 0 ? savedGoal.ToString(CultureInfo.InvariantCulture) : "1";
    }

    public void Dispose() => controller.Dispose();
    public void Stop() => controller.Stop();
    public string StatusJson() => controller.StatusJson();
    public string NavigationSummary() => controller.NavigationSummary();

    public bool ResumeFromCheckpoint(string json)
    {
        if (Plugin.Configuration.SelectedFarm != 0) return false;
        if (json.Length > 8192) return false;
        try { return JsonSerializer.Deserialize<FarmCheckpoint>(json) is { } checkpoint && StartSelected(checkpoint); }
        catch (JsonException) { return false; }
    }

    public bool StartSelected(FarmCheckpoint? checkpoint = null)
    {
        var config = Plugin.Configuration;
        var profile = FarmProfiles.Profile(config.SelectedFarm, config.Selections[config.SelectedFarm]);
        // RubyPatrol picks live points on arrival at each cave.
        var points = config.SelectedFarm == 0 ? [] : FarmProfiles.Preset(config.SelectedFarm, config.Selections[config.SelectedFarm]);
        var started = controller.Start(profile, points, checkpoint);
        if (config.SelectedFarm != 0 && started) return true;
        var message = started ? $"农怪已启动（{controller.NavigationEngineName}）：{controller.State}" : "无法开始农怪：" + controller.State;
        if (started) { Svc.Chat.Print("[LuckyStarMOGAI] " + message); Svc.Toasts.ShowNormal(message); }
        else { Svc.Chat.PrintError("[LuckyStarMOGAI] " + message); Svc.Toasts.ShowError(message); Svc.Log.Warning(message); }
        return started;
    }

    public bool StartBRankCommand(int? overrideGoal = null)
    {
        var territory = Svc.ClientState.TerritoryType;
        RefreshBRankTerritory(territory);
        if (bRankMap is not { } map)
        {
            var err = bRankDataError ?? "当前地图没有可用的 B 怪巡航路线";
            Svc.Chat.PrintError("[LuckyStarMOGAI] " + err);
            Svc.Toasts.ShowError(err);
            return false;
        }
        var goal = overrideGoal ?? (int.TryParse(bRankKillInput, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : Math.Max(1, Plugin.Configuration.BRankKillGoal));
        if (goal <= 0) goal = 1;
        bRankKillInput = goal.ToString(CultureInfo.InvariantCulture);
        if (bRankSelection.Count == 0)
            bRankSelection.UnionWith(map.Marks.Select(m => m.NameId));
        var config = Plugin.Configuration;
        if (config.BRankKillGoal != goal)
        {
            config.BRankKillGoal = goal;
            config.Save();
        }
        if (controller.StartBRank(map, bRankSelection, goal)) return true;
        Svc.Chat.PrintError("[LuckyStarMOGAI] " + controller.State);
        Svc.Toasts.ShowError(controller.State);
        return false;
    }

    public override void Draw()
    {
        using var _ = UiTheme.PushScope();
        DrawHeroHeader();
        ImGui.Spacing();
        if (!ImGui.BeginTabBar("mainTab")) return;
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
        if (ImGui.BeginTabItem("运行设置"))
        {
            if (ImGui.BeginChild("SettingsContent", Vector2.Zero)) DrawSettingsTab();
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

    private void DrawHeroHeader()
    {
        var config = Plugin.Configuration;
        var running = controller.IsRunning;
        var navStatus = controller.NavigationStatus;
        var combatAvail = controller.CombatAvailability;

        if (!UiTheme.BeginCard("HeroHeaderCard")) { UiTheme.EndCard(); return; }

        // Row 1: Primary Stop control + Live Status + Elapsed Timer
        ImGui.BeginDisabled(!running && !controller.CleanupFailed);
        var stopClicked = running || controller.CleanupFailed
            ? UiTheme.DangerButton("停止", new Vector2(68, 0))
            : ImGui.Button("停止", new Vector2(68, 0));
        if (stopClicked) controller.Stop();
        ImGui.EndDisabled();

        if (!controller.ShowingBRank && !controller.ShowingRuby && controller.Legacy.DataIndex == 0 && controller.Legacy.WaitingFirst)
        {
            ImGui.SameLine();
            if (UiTheme.PrimaryButton("强制跳过")) controller.Legacy.ForceSkipFirst();
        }

        ImGui.SameLine();
        var dotColor = controller.CleanupFailed ? UiTheme.Danger : running ? UiTheme.Success : UiTheme.Muted;
        UiTheme.DrawStatusDot(dotColor, 4.5f, glow: running);
        ImGui.SameLine(0, 4);

        var elapsedText = controller.Elapsed.HasValue ? $"耗时 {UiTheme.FormatElapsed(controller.Elapsed)}" : "";
        var rightEdge = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var elapsedWidth = elapsedText.Length > 0 ? ImGui.CalcTextSize(elapsedText).X + 18 : 0;

        ImGui.AlignTextToFramePadding();
        if (elapsedWidth > 0) ImGui.PushTextWrapPos(Math.Max(ImGui.GetCursorPosX() + 100, rightEdge - elapsedWidth));
        ImGui.TextColored(controller.CleanupFailed ? UiTheme.Danger : running ? UiTheme.Success : UiTheme.TextBright, controller.State);
        if (elapsedWidth > 0)
        {
            ImGui.PopTextWrapPos();
            ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 8, rightEdge - elapsedWidth + 8));
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Muted, elapsedText);
        }

        UiTheme.CardSeparator();

        // Row 2: Auto-detected Nav Engine & Rotation Engine Health Badges + Rotation Selector + First-Spawn Delay
        var navTint = navStatus.Active switch
        {
            NavigationBackend.None => UiTheme.Danger,
            _ when !navStatus.Ready || !navStatus.MovementAllowed => UiTheme.Warning,
            NavigationBackend.Navex => UiTheme.Success,
            _ => UiTheme.Accent
        };
        var navTip = $"自动寻路优先级：Navex（优先） › vnavmesh（自动回退），无需手动切换。\n" +
                     $"Navex：{(navStatus.NavexLoaded ? (navStatus.NavexReady ? "已装载 · 就绪" : "已装载 · 网格加载中") : "未装载")}\n" +
                     $"vnavmesh：{(navStatus.VnavLoaded ? (navStatus.VnavReady ? "已装载 · 就绪" : "已装载 · 网格加载中") : "未装载")}" +
                     (navStatus.Locked ? "\n当前运行已锁定生效引擎，停止后自动释放。" : "");
        UiTheme.DrawBadge($"寻路：{navStatus.Summary}", navTint, navTip);

        ImGui.SameLine();
        var rotOk = combatAvail.Length == 0;
        var rotShort = config.Rotation switch
        {
            RotationProvider.AE => "AE",
            RotationProvider.RotationSolverReborn => "RSR",
            RotationProvider.WrathCombo => "Wrath",
            _ => "Prome"
        };
        var rotTip = rotOk
            ? $"当前循环引擎：{CombatRotationSession.Names[(int)config.Rotation]}（接口就绪）\n状态：{controller.CombatStatus}"
            : $"循环引擎未就绪：{combatAvail}";
        UiTheme.DrawBadge($"循环：{rotShort} · {(rotOk ? "就绪" : "待配置")}", rotOk ? UiTheme.Success : UiTheme.Warning, rotTip);

        // Quick Controls Row: Rotation Combo + Delay
        ImGui.BeginDisabled(running);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.Muted, "循环引擎");
        ImGui.SameLine();
        var comboWidth = Math.Min(190f, Math.Max(130f, ImGui.GetContentRegionAvail().X * 0.42f));
        ImGui.SetNextItemWidth(comboWidth);
        var rotation = (int)config.Rotation;
        if (ImGui.Combo("##循环插件", ref rotation, CombatRotationSession.Names, CombatRotationSession.Names.Length))
        {
            config.Rotation = (RotationProvider)rotation;
            config.Save();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && combatAvail.Length > 0)
            ImGui.SetTooltip(combatAvail);

        var delayWidth = CheckboxWidth("首怪延迟下骑") + (config.DelayEnable ? 92f : 0f);
        SameLineIfFits(delayWidth + 12f);
        if (ImGui.Checkbox("首怪延迟下骑", ref config.DelayEnable)) config.Save();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("农怪时，每轮第一只小怪刷新后延迟若干秒再下坐骑。");
        if (config.DelayEnable)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(76f);
            if (ImGui.InputInt("秒##DelaySec", ref config.DelayTime))
            {
                config.DelayTime = Math.Clamp(config.DelayTime, 0, 120);
                config.Save();
            }
        }
        ImGui.EndDisabled();

        UiTheme.EndCard();
    }

    private void DrawFarmTab()
    {
        var width = ImGui.GetContentRegionAvail().X;
        var titleWidth = Math.Min(width * 0.40f, FarmProfiles.Titles.Max(t => ImGui.CalcTextSize(t).X) + 16f);
        var buttonWidth = Math.Max(64f, ImGui.GetFontSize() * 4.2f);
        var flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX;

        if (!ImGui.BeginTable("FarmList", 3, flags)) return;
        ImGui.TableSetupColumn("地图与 S 怪目标", ImGuiTableColumnFlags.WidthFixed, titleWidth);
        ImGui.TableSetupColumn("触发小怪勾选", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, buttonWidth);
        ImGui.TableHeadersRow();

        var running = controller.IsRunning;
        var selectedFarm = Plugin.Configuration.SelectedFarm;
        foreach (var farm in RowOrder)
            DrawFarmRow(farm, running, selectedFarm);

        ImGui.EndTable();
    }

    private void DrawFarmRow(int farm, bool running, int selectedFarm)
    {
        var config = Plugin.Configuration;
        var choices = config.Selections[farm];
        var isActiveRow = running && !controller.ShowingBRank && selectedFarm == farm;

        ImGui.PushID(farm);
        ImGui.TableNextRow(ImGuiTableRowFlags.None, 32f);
        if (isActiveRow)
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.ColorConvertFloat4ToU32(UiTheme.ActiveRow));

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(isActiveRow ? UiTheme.Success : UiTheme.TextBright, FarmProfiles.Titles[farm]);

        ImGui.TableNextColumn();
        ImGui.BeginDisabled(running);
        if (farm != 6)
        {
            for (var i = 0; i < choices.Length; i++)
            {
                var label = FarmProfiles.Labels[farm][i];
                if (i > 0) SameLineIfFits(CheckboxWidth(label));
                if (ImGui.Checkbox(label, ref choices[i])) config.Save();
            }
        }
        else
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Muted, "土元精（固定全点位）");
        }
        ImGui.EndDisabled();

        ImGui.TableNextColumn();
        var empty = farm != 6 && !choices.Contains(true);
        if (isActiveRow)
        {
            if (UiTheme.SuccessButton("运行中", new Vector2(-1, 0)))
                controller.Stop();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("点击立即停止当前农怪任务");
        }
        else
        {
            ImGui.BeginDisabled(running || empty);
            if (UiTheme.PrimaryButton("开始", new Vector2(-1, 0)))
            {
                config.SelectedFarm = farm;
                if (farm == 6) choices[0] = true;
                config.Save();
                StartSelected();
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                if (empty) ImGui.SetTooltip("请至少勾选一种触发小怪");
                else if (farm == 0) ImGui.SetTooltip("可从玉水村、三个农怪洞穴或已下潜的海底开始。\n洞穴与骑乘飞行选项可在「运行设置」页调整。");
            }
            ImGui.EndDisabled();
        }
        ImGui.PopID();
    }

    private void RefreshBRankTerritory(uint territory)
    {
        if (bRankTerritory == territory) return;
        bRankTerritory = territory;
        bRankDataError = null;
        bRankMap = null;
        bRankSelection.Clear();
        try
        {
            bRankMap = GameBRankCatalog.ForTerritory(territory);
            if (bRankMap is { } current)
            {
                if (Plugin.Configuration.BRankSelections.TryGetValue(territory, out var saved) && saved.Length > 0)
                {
                    var valid = current.Marks.Select(m => m.NameId).Intersect(saved).ToArray();
                    if (valid.Length > 0) bRankSelection.UnionWith(valid);
                    else bRankSelection.UnionWith(current.Marks.Select(m => m.NameId));
                }
                else
                {
                    bRankSelection.UnionWith(current.Marks.Select(m => m.NameId));
                }
            }
        }
        catch (Exception ex)
        {
            bRankDataError = "无法读取 B 怪名单或巡航点位";
            Svc.Log.Error(ex, bRankDataError);
        }
    }

    private void SaveBRankSelection(uint territory)
    {
        Plugin.Configuration.BRankSelections[territory] = bRankSelection.ToArray();
        Plugin.Configuration.Save();
    }

    private void DrawBRankTab()
    {
        var territory = Svc.ClientState.TerritoryType;
        RefreshBRankTerritory(territory);

        if (bRankMap is not { } map)
        {
            DrawBRankEmptyState();
            return;
        }

        var patrol = controller.BRank;
        var running = controller.IsRunning;

        if (UiTheme.BeginCard("BRankConfigCard"))
        {
            UiTheme.SectionTitle($"当前地图 · {map.Label}");
            ImGui.SameLine();
            UiTheme.DrawTag($"{map.Marks.Length} 种 B 怪", UiTheme.Accent);
            ImGui.SameLine();
            UiTheme.DrawTag($"{map.Points.Length} 个巡航点", UiTheme.Muted);
            UiTheme.CardSeparator();

            ImGui.BeginDisabled(running);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Muted, "狩猎目标");
            for (var i = 0; i < map.Marks.Length; i++)
            {
                var mark = map.Marks[i];
                SameLineIfFits(CheckboxWidth(mark.Label) + 8);
                var selected = bRankSelection.Contains(mark.NameId);
                if (!ImGui.Checkbox($"{mark.Label}##BRank{mark.NameId}", ref selected)) continue;
                if (selected) bRankSelection.Add(mark.NameId);
                else bRankSelection.Remove(mark.NameId);
                SaveBRankSelection(territory);
            }

            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Muted, "每种击杀");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(82f);
            ImGui.InputTextWithHint("##BRankKillGoal", "正整数", ref bRankKillInput, 8, ImGuiInputTextFlags.CharsDecimal);
            ImGui.SameLine();
            ImGui.TextUnformatted("次");

            foreach (var preset in QuickGoals)
            {
                ImGui.SameLine();
                var text = preset.ToString(CultureInfo.InvariantCulture);
                var isCurrent = bRankKillInput == text;
                if (isCurrent ? UiTheme.PrimaryButton($"{text}##q{text}", new Vector2(34, 0)) : ImGui.Button($"{text}##q{text}", new Vector2(34, 0)))
                    bRankKillInput = text;
            }

            var validGoal = int.TryParse(bRankKillInput, NumberStyles.None, CultureInfo.InvariantCulture, out var killGoal) && killGoal > 0;
            SameLineIfFits(104f);
            ImGui.BeginDisabled(bRankSelection.Count == 0 || !validGoal);
            if (UiTheme.PrimaryButton("开始巡航", new Vector2(96, 0)))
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
                ImGui.TextColored(UiTheme.Warning, "请输入大于 0 的整数。");
            else if (bRankSelection.Count == 0)
                ImGui.TextColored(UiTheme.Warning, "请至少勾选一种 B 怪。");
            else if (!patrol.Running)
                ImGui.TextColored(UiTheme.Muted, $"所选目标全部达标后自动停止并通知（当前寻路引擎：{controller.NavigationEngineName}）。");
        }
        UiTheme.EndCard();

        if (controller.ShowingBRank && patrol.Scope.Territory == map.Territory && patrol.Selected.Count > 0)
        {
            ImGui.Spacing();
            if (UiTheme.BeginCard("BRankProgressCard"))
            {
                UiTheme.SectionTitle(patrol.Running ? "本次巡航进度" : "上次巡航结果",
                    $"· 第 {patrol.Laps + 1} 轮 · 耗时 {UiTheme.FormatElapsed(controller.Elapsed)}");
                UiTheme.CardSeparator();

                var totalKills = 0;
                foreach (var mark in patrol.Selected)
                {
                    var count = patrol.Kills.GetValueOrDefault(mark.NameId);
                    totalKills += count;
                    var done = count >= patrol.KillGoal;
                    var ratio = patrol.KillGoal > 0 ? (float)count / patrol.KillGoal : 0f;
                    ImGui.TextColored(done ? UiTheme.Success : UiTheme.TextBright, mark.Label);
                    UiTheme.DrawProgressBar(ratio, $"{count} / {patrol.KillGoal}" + (done ? "（已完成）" : ""), done ? UiTheme.Success : UiTheme.Accent, 18f);
                }

                if (patrol.TotalPointCount > 0)
                {
                    ImGui.Spacing();
                    var scanned = patrol.CoveredCount + patrol.SkippedCount;
                    var pointRatio = Math.Clamp((float)scanned / patrol.TotalPointCount, 0f, 1f);
                    ImGui.TextColored(UiTheme.Muted, $"本轮点位覆盖（剩余 {patrol.PendingCount} 点）");
                    UiTheme.DrawProgressBar(pointRatio, $"已查 {patrol.CoveredCount} / 共 {patrol.TotalPointCount} 点", UiTheme.Accent, 16f);
                }

                if (totalKills > 0 && controller.Elapsed is { TotalMinutes: >= 0.5 } span)
                {
                    var rate = totalKills / span.TotalHours;
                    ImGui.TextColored(UiTheme.Muted, $"本次总击杀 {totalKills} 只，约 {rate:F1} 只/小时");
                }
            }
            UiTheme.EndCard();
        }
    }

    private void DrawBRankEmptyState()
    {
        if (UiTheme.BeginCard("BRankEmptyCard"))
        {
            UiTheme.SectionTitle("当前地图没有可用的 B 怪巡航路线");
            ImGui.Spacing();
            ImGui.TextWrapped(bRankDataError ?? "请传送至任意支持恶名精英（B 怪）的 2.0–7.0 野外地图，页面将自动识别该地图的 B 怪并载入巡航点位。");
            ImGui.TextColored(UiTheme.Muted, $"内置数据覆盖 47 张野外地图、77 种 B 怪、920 个点位；快捷命令：/luckystar b [次数]");
        }
        UiTheme.EndCard();

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("查看支持的 47 张 B 怪地图"))
        {
            ImGui.SetNextItemWidth(220f);
            ImGui.InputTextWithHint("##MapFilter", "按地图 ID 或名称筛选...", ref bRankMapFilter, 32);
            if (ImGui.BeginChild("BRankSupportedList", new Vector2(-1, 180), true))
            {
                var territories = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>();
                var filter = bRankMapFilter.Trim();
                foreach (var entry in BRankRoutes.All.OrderBy(z => z.Key))
                {
                    var name = territories.GetRowOrDefault(entry.Key)?.PlaceName.ValueNullable?.Name.ToString() ?? $"地图 {entry.Key}";
                    if (filter.Length > 0 && !name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                        !entry.Key.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    ImGui.BulletText($"{name}（{entry.Value.NameIds.Length} 种 B 怪 · {entry.Value.Points.Length} 点）");
                }
            }
            ImGui.EndChild();
        }
    }

    private void DrawSettingsTab()
    {
        var config = Plugin.Configuration;
        var navStatus = controller.NavigationStatus;

        // Card 1: Auto Navigation Engine Status
        if (UiTheme.BeginCard("NavEngineCard"))
        {
            UiTheme.SectionTitle("自动寻路引擎", "· 免配置自动检测");
            UiTheme.CardSeparator();
            ImGui.TextWrapped("自动检测卫月装载情况：优先使用 Navex，未装载或未启用时自动回退国服 vnavmesh，无需手动选择。");
            ImGui.Spacing();

            if (ImGui.BeginTable("NavEngineTable", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg))
            {
                ImGui.TableSetupColumn("引擎", ImGuiTableColumnFlags.WidthFixed, 100f);
                ImGui.TableSetupColumn("优先级", ImGuiTableColumnFlags.WidthFixed, 90f);
                ImGui.TableSetupColumn("当前装载与网格状态", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableHeadersRow();

                DrawNavRow("Navex", "首选", navStatus.NavexLoaded, navStatus.NavexReady, navStatus.Active == NavigationBackend.Navex);
                DrawNavRow("vnavmesh", "自动回退", navStatus.VnavLoaded, navStatus.VnavReady, navStatus.Active == NavigationBackend.Vnavmesh);
                ImGui.EndTable();
            }
        }
        UiTheme.EndCard();

        ImGui.Spacing();

        // Card 2: Rotation & Ruby Sea Settings
        if (UiTheme.BeginCard("FarmSettingsCard"))
        {
            UiTheme.SectionTitle("自动循环与红玉海设置");
            UiTheme.CardSeparator();
            ImGui.BeginDisabled(controller.IsRunning);
            if (config.Rotation is RotationProvider.RotationSolverReborn or RotationProvider.Prome)
            {
                if (ImGui.Checkbox("一键托管循环（自动开启，停止时自动释放）", ref config.AllowRotationStart))
                    config.Save();
            }
            if (ImGui.Checkbox("红玉海：小怪之间自动上坐骑（潜水也骑乘）", ref config.MountBetweenTargets))
                config.Save();
            if (config.MountBetweenTargets && ImGui.Checkbox("红玉海：骑乘使用飞行寻路（包含洞内）", ref config.FlyBetweenTargets))
                config.Save();

            ImGui.Spacing();
            ImGui.TextColored(UiTheme.Muted, "红玉海循环洞穴：");
            for (var i = 0; i < RubyCaves.All.Length; i++)
            {
                ImGui.SameLine();
                if (ImGui.Checkbox(RubyCaves.All[i].Name, ref config.RubyCaves[i])) config.Save();
            }
            ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.TextColored(UiTheme.Warning, FarmProfiles.EorzeaDate(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            ImGui.TextWrapped("观梦螺、无壳观梦螺各 100；还受满月和 S 怪冷却影响。数量完成不代表确认 S 怪刷新。本次只统计本机观测死亡，重新开始清零。");
            ImGui.TextColored(UiTheme.Muted, "提示：请勿同时运行原版 LuckyStar 或 RankA helper 找怪；Wrath 严格限定目标时请关闭 AoEIgnoreManual。");
        }
        UiTheme.EndCard();

        ImGui.Spacing();

        // Card 3: Notifications & Developer Options
        if (UiTheme.BeginCard("NotifyDevCard"))
        {
            UiTheme.SectionTitle("提醒与高级选项");
            UiTheme.CardSeparator();
            if (ImGui.Checkbox("完成目标或发现 S 怪时播放游戏提示音", ref config.PlayNotificationSound))
                config.Save();
            if (ImGui.Checkbox("开发者模式（显示 Debug 诊断页签）", ref config.DevMode))
                config.Save();
        }
        UiTheme.EndCard();
    }

    private static void DrawNavRow(string name, string priority, bool loaded, bool ready, bool isActive)
    {
        ImGui.TableNextRow();
        if (isActive)
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.ColorConvertFloat4ToU32(UiTheme.ActiveRow));
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(isActive ? UiTheme.Success : UiTheme.TextBright, isActive ? $"{name}（生效中）" : name);
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.Muted, priority);
        ImGui.TableNextColumn();
        var tint = !loaded ? UiTheme.Muted : ready ? UiTheme.Success : UiTheme.Warning;
        var label = !loaded ? "未装载" : ready ? "已装载 · 网格就绪" : "已装载 · 网格加载中";
        UiTheme.DrawBadge(label, tint);
    }

    private void DrawDebugTab()
    {
        if (!ImGui.BeginChild("DebugContent", Vector2.Zero)) { ImGui.EndChild(); return; }
        var player = Svc.Objects.LocalPlayer;
        if (UiTheme.BeginCard("DebugPosCard"))
        {
            UiTheme.SectionTitle("实时诊断");
            UiTheme.CardSeparator();
            ImGui.TextUnformatted($"角色坐标：{player?.Position}");
            if (ImGui.Button("复制坐标"))
                ImGui.SetClipboardText($"({player?.Position.X}f,{player?.Position.Y}f,{player?.Position.Z}f),");
            ImGui.SameLine();
            if (ImGui.Button("复制状态 JSON"))
                ImGui.SetClipboardText(controller.StatusJson());
            ImGui.Spacing();
            ImGui.TextWrapped(controller.NavigationSummary());
            ImGui.TextWrapped($"循环状态：{controller.CombatStatus}");
            if (controller.CombatAvailability is { Length: > 0 } reason)
                ImGui.TextColored(UiTheme.Warning, $"循环检查：{reason}");
        }
        UiTheme.EndCard();

        ImGui.Spacing();
        if (UiTheme.BeginCard("DebugStateCard"))
        {
            UiTheme.SectionTitle("运行状态机");
            UiTheme.CardSeparator();
            if (controller.ShowingBRank)
            {
                ImGui.TextUnformatted($"B 怪巡查轮次：{controller.BRank.Laps}，已查 {controller.BRank.CoveredCount}，剩余 {controller.BRank.PendingCount}");
            }
            else if (controller.ShowingRuby)
            {
                ImGui.TextUnformatted($"洞穴：{RubyCaves.All[controller.Ruby.CaveIndex].Name}，阶段：{controller.Ruby.Phase}，已巡：{controller.Ruby.CompletedVisits}");
            }
            else
            {
                var legacy = controller.Legacy;
                ImGui.TextUnformatted($"点位索引：{legacy.DataIndex} / {legacy.CurrentList.Count}，水平距离：{legacy.PosDistance:F2}");
                ImGui.TextWrapped($"等待首怪：{legacy.WaitingFirst}　待起飞：{legacy.NeedToTakeOff}　准备换点：{legacy.ReadyToTheNextPos}");
            }
            if (!controller.ShowingBRank && controller.ActiveProfile is { } active)
            {
                UiTheme.CardSeparator();
                ImGui.TextUnformatted(active.Name);
                foreach (var name in active.Names)
                    ImGui.TextUnformatted($"{FarmController.MobName(name)}：{controller.Deaths.GetValueOrDefault(name)} / {active.Goals?.GetValueOrDefault(name)}");
            }
        }
        UiTheme.EndCard();

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("关于与开源许可"))
        {
            ImGui.TextWrapped("原作 NiGuangOwO/LuckyStar，定制 Laficia。遵循 AGPL-3.0-or-later 许可；完整许可与第三方 MIT 声明随包附带，完整源码随发行版提供。");
            ImGui.TextColored(UiTheme.Accent, "https://github.com/Laficia/RankA-helper");
            ImGui.TextColored(UiTheme.Muted, "统一订阅：https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json");
        }
        ImGui.EndChild();
    }

    private static float CheckboxWidth(string label) =>
        ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(label).X;

    private static void SameLineIfFits(float width)
    {
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right)
            ImGui.SameLine();
    }
}
