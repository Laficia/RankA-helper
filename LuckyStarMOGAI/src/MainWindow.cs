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
    private readonly FarmGateClient gateClient;
    private uint? bRankTerritory;
    private BRankMap? bRankMap;
    private string? bRankDataError;
    private readonly HashSet<uint> bRankSelection = [];
    private readonly Dictionary<uint, int> bRankMarkGoals = [];
    private string bRankKillInput;
    private string bRankMapFilter = "";

    // Gate view state: DC / All-DC comparison with ref-image-2 card styling.
    private string gateDcScope = FarmGateSpecs.AllDcScope;
    private int gateFilterFarmIndex = -1; // -1 = show all 7 S-rank cards
    private bool gateIncludeSoon3h = true;
    private bool gateOnlyCurrentWorld;
    private FarmGateSortMode gateSortMode = FarmGateSortMode.Urgency;
    private readonly HashSet<int> gateExpandedCooldownMobs = [];

    // 250ms throttled header probe cache to avoid 60fps IPC polling.
    private NavigationStatus cachedNavStatus;
    private string cachedCombatAvail = "";
    private long nextHeaderProbeTick;

    private static readonly int[] RowOrder = [1, 2, 3, 0, 4, 5, 6];
    private static readonly int[] QuickGoals = [1, 5, 10, 20];

    public FarmController Controller => controller;

    public MainWindow(FarmGateClient gateClient) : base("LuckyStarMOGAI###LuckyStarMOGAI")
    {
        this.gateClient = gateClient;
        Size = new Vector2(780, 580);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new(620, 460),
            MaximumSize = new(float.MaxValue, float.MaxValue)
        };
        var savedGoal = Plugin.Configuration.BRankKillGoal;
        bRankKillInput = savedGoal > 0 ? savedGoal.ToString(CultureInfo.InvariantCulture) : "1";
    }

    public void Dispose() => controller.Dispose();
    public void Stop() { controller.Stop(); InvalidateHeaderCache(); }
    public string StatusJson() => controller.StatusJson();
    public string NavigationSummary() => controller.NavigationSummary();

    private void InvalidateHeaderCache() => nextHeaderProbeTick = 0;

    private void EnsureHeaderProbe()
    {
        var now = Environment.TickCount64;
        if (now < nextHeaderProbeTick) return;
        nextHeaderProbeTick = now + 250;
        cachedNavStatus = controller.NavigationStatus;
        cachedCombatAvail = controller.CombatAvailability;
    }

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
        InvalidateHeaderCache();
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
        if (bRankSelection.Count == 0)
            bRankSelection.UnionWith(map.Marks.Select(m => m.NameId));

        Dictionary<uint, int> goals;
        if (overrideGoal is { } forced && forced > 0)
        {
            bRankKillInput = forced.ToString(CultureInfo.InvariantCulture);
            ApplyUniformBRankGoal(territory, map, forced);
            goals = bRankSelection.ToDictionary(id => id, _ => forced);
        }
        else
        {
            var fallback = int.TryParse(bRankKillInput, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
                ? parsed
                : Math.Max(1, Plugin.Configuration.BRankKillGoal);
            goals = BuildSelectedBRankGoals(fallback);
        }

        var started = controller.StartBRank(map, goals);
        InvalidateHeaderCache();
        if (started) return true;
        Svc.Chat.PrintError("[LuckyStarMOGAI] " + controller.State);
        Svc.Toasts.ShowError(controller.State);
        return false;
    }

    public override void Draw()
    {
        using var _ = UiTheme.PushScope();
        EnsureHeaderProbe();
        DrawHeroHeader();
        ImGui.Spacing();
        if (!ImGui.BeginTabBar("mainTab")) return;
        if (ImGui.BeginTabItem("农怪"))
        {
            if (ImGui.BeginChild("FarmContent", Vector2.Zero)) DrawFarmTab();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("进闸情况"))
        {
            if (ImGui.BeginChild("GateContent", Vector2.Zero)) DrawGateTab();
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
        var traveling = controller.IsTraveling;
        var busy = running || traveling;
        var navStatus = cachedNavStatus;
        var combatAvail = cachedCombatAvail;

        if (!UiTheme.BeginCard("HeroHeaderCard")) { UiTheme.EndCard(); return; }

        // Row 1: Primary Stop control + Live Status + Elapsed Timer
        ImGui.BeginDisabled(!busy && !controller.CleanupFailed);
        var stopClicked = busy || controller.CleanupFailed
            ? UiTheme.DangerButton(traveling ? "取消" : "停止", new Vector2(68, 0))
            : ImGui.Button("停止", new Vector2(68, 0));
        if (stopClicked) Stop();
        ImGui.EndDisabled();

        if (!controller.ShowingBRank && !controller.ShowingRuby && controller.Legacy.DataIndex == 0 && controller.Legacy.WaitingFirst)
        {
            ImGui.SameLine();
            if (UiTheme.PrimaryButton("强制跳过")) controller.Legacy.ForceSkipFirst();
        }

        ImGui.SameLine();
        var dotColor = controller.CleanupFailed ? UiTheme.Danger : running ? UiTheme.Success : traveling ? UiTheme.Accent : UiTheme.Muted;
        UiTheme.DrawStatusDot(dotColor, 4.5f, glow: busy);
        ImGui.SameLine(0, 4);

        var elapsedText = controller.Elapsed.HasValue ? $"耗时 {UiTheme.FormatElapsed(controller.Elapsed)}" : "";
        var rightEdge = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var elapsedWidth = elapsedText.Length > 0 ? ImGui.CalcTextSize(elapsedText).X + 18 : 0;

        ImGui.AlignTextToFramePadding();
        if (elapsedWidth > 0) ImGui.PushTextWrapPos(Math.Max(ImGui.GetCursorPosX() + 100, rightEdge - elapsedWidth));
        ImGui.TextColored(controller.CleanupFailed ? UiTheme.Danger : running ? UiTheme.Success : traveling ? UiTheme.Accent : UiTheme.TextBright, controller.State);
        if (elapsedWidth > 0)
        {
            ImGui.PopTextWrapPos();
            ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 8, rightEdge - elapsedWidth + 8));
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Muted, elapsedText);
        }

        UiTheme.CardSeparator();

        // Row 2: Auto-detected Nav Engine & Rotation Engine Health Badges
        var navTint = navStatus.Active switch
        {
            NavigationBackend.None => UiTheme.Danger,
            _ when !navStatus.Ready || !navStatus.MovementAllowed => UiTheme.Warning,
            NavigationBackend.Navex => UiTheme.Success,
            _ => UiTheme.Accent
        };
        var navexDetail = !navStatus.NavexLoaded
            ? "未装载"
            : navStatus.NavexReady
                ? "已装载 · 就绪"
                : navStatus.Active == NavigationBackend.Navex && navStatus.BuildProgress is { } pct
                    ? $"已装载 · 网格加载 {Math.Clamp((int)Math.Round(pct * 100f), 0, 99)}%"
                    : "已装载 · 网格加载中";
        var navTip = $"自动寻路优先级：Navex（优先） › vnavmesh（自动回退），无需手动切换。\n" +
                     $"Navex：{navexDetail}\n" +
                     $"vnavmesh：{(navStatus.VnavLoaded ? (navStatus.VnavReady ? "已装载 · 就绪" : "已装载 · 网格加载中") : "未装载")}" +
                     (navStatus.Locked ? "\n当前运行已锁定生效引擎，停止后自动释放。" : "") +
                     (!string.IsNullOrEmpty(navStatus.LastTerminationReason) ? $"\n最近中断：{navStatus.LastTerminationReason}" : "");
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
            InvalidateHeaderCache();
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
        var titleWidth = Math.Min(width * 0.36f, FarmProfiles.Titles.Max(t => ImGui.CalcTextSize(t).X) + 16f);
        var actionWidth = Math.Max(118f, ImGui.GetFontSize() * 7.8f);
        var flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX;

        if (!ImGui.BeginTable("FarmList", 3, flags)) return;
        ImGui.TableSetupColumn("地图与 S 怪目标", ImGuiTableColumnFlags.WidthFixed, titleWidth);
        ImGui.TableSetupColumn("触发小怪勾选", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, actionWidth);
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
        ImGui.BeginDisabled(running);
        if (ImGui.Button("传送", new Vector2(48f, 0)))
            controller.TeleportToFarm(farm, out _);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(farm == 0
                ? "使用已解锁的就近以太之光传送（红玉海优先玉水村）"
                : "使用已解锁的就近以太之光传送至该农怪地图");
        ImGui.EndDisabled();

        ImGui.SameLine(0, 4f);
        var empty = farm != 6 && !choices.Contains(true);
        if (isActiveRow)
        {
            if (UiTheme.SuccessButton("运行中", new Vector2(-1, 0)))
                Stop();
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

    private void DrawGateTab()
    {
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var cache = gateClient.Snapshot;
        var currentWorld = Svc.Objects.LocalPlayer?.CurrentWorld.ValueNullable?.Name.ToString() ?? "";
        var currentDc = FarmGateSpecs.DcOfWorld(currentWorld);
        var moon = FarmGateEvaluator.EvaluateOkinaMoon(nowUnix);
        var running = controller.IsRunning;

        var allScopeRows = FarmGateQuery.BuildRows(cache, gateDcScope, onlyMobNameId: null, nowUnix);
        var totalCounts = FarmGateQuery.Summarize(allScopeRows);

        // Top Compact Toolbar Card
        if (UiTheme.BeginCard("GateTopCard"))
        {
            // Row 1: DC / All-DC scope buttons + Refresh + Source badge
            DrawGateDcButton(FarmGateSpecs.AllDcScope, currentDc, UiTheme.Accent);
            foreach (var dc in FarmGateSpecs.DcOrder)
            {
                ImGui.SameLine(0, 4f);
                DrawGateDcButton(dc, currentDc, UiTheme.DcColor(dc));
            }

            var isRefreshing = gateClient.IsRefreshing;
            var cooldownWait = gateClient.RemainingCooldownSeconds(nowUnix);
            var refreshLabel = isRefreshing
                ? "刷新中..."
                : cooldownWait > 0
                    ? $"冷却 {FarmGateEvaluator.FormatCompactDuration(cooldownWait)}"
                    : "刷新";
            var refreshW = Math.Max(74f, ImGui.CalcTextSize(refreshLabel).X + 18f);
            SameLineIfFits(refreshW + 6f);
            ImGui.BeginDisabled(isRefreshing || cooldownWait > 0);
            if (UiTheme.PrimaryButton(refreshLabel, new Vector2(refreshW, 0)))
                gateClient.TryRefreshScope(gateDcScope, out _);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                var scopeWorldCount = FarmGateSpecs.WorldNamesInScope(gateDcScope).Length;
                ImGui.SetTooltip(cooldownWait > 0
                    ? $"防频繁请求硬冷却中（剩余 {FarmGateEvaluator.FormatDuration(cooldownWait)}）。\n切换大区、排序、筛选均直接读取本地缓存，0 网络请求。"
                    : $"优先公开熊站单次批量拉取「{gateDcScope}」（{scopeWorldCount} 服，1 次请求）；若不可达自动回退公开雀巢。\n严格 5 分钟冷却、零后台轮询、绝不请求魔法水桶服务器。");
            }
            ImGui.EndDisabled();

            if (cache != null)
            {
                var badgeText = $"{cache.Source} · {FarmGateEvaluator.FormatAge(cache.FetchedAtUnix, nowUnix)}";
                var badgeW = ImGui.CalcTextSize(badgeText).X + 26f;
                SameLineIfFits(badgeW);
                UiTheme.DrawBadge(badgeText, UiTheme.Accent);
            }

            UiTheme.CardSeparator();

            // Row 2: Summary counters + Filters + Sort toggle
            UiTheme.DrawTag($"强制 {totalCounts.FullOpen}", totalCounts.FullOpen > 0 ? UiTheme.ForcedOpen : UiTheme.Muted);
            ImGui.SameLine(0, 5f);
            UiTheme.DrawTag($"进闸 {totalCounts.Open}", totalCounts.Open > 0 ? UiTheme.MidProgressGreen : UiTheme.Muted);
            ImGui.SameLine(0, 5f);
            UiTheme.DrawTag($"3h内 {totalCounts.Soon3h}", totalCounts.Soon3h > 0 ? UiTheme.Accent : UiTheme.Muted);
            ImGui.SameLine(0, 5f);
            UiTheme.DrawTag($"未进闸 {totalCounts.Cooldown}", UiTheme.Muted);

            SameLineIfFits(CheckboxWidth("含3h内") + 10f);
            ImGui.Checkbox("含3h内", ref gateIncludeSoon3h);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("将 3 小时内即将进闸的服务器提前展示在活跃列表中");

            if (!string.IsNullOrEmpty(currentWorld))
            {
                SameLineIfFits(CheckboxWidth("仅本服") + 8f);
                ImGui.Checkbox("仅本服", ref gateOnlyCurrentWorld);
            }

            SameLineIfFits(148f);
            if (UiTheme.SegmentButton("按进度##gSortU", gateSortMode != FarmGateSortMode.Server))
                gateSortMode = FarmGateSortMode.Urgency;
            ImGui.SameLine(0, 3f);
            if (UiTheme.SegmentButton("按大区##gSortD", gateSortMode == FarmGateSortMode.Server))
                gateSortMode = FarmGateSortMode.Server;

            // Row 3: Slim single-line mob focus filter pills
            if (UiTheme.SegmentButton("全部(7)##gfAll", gateFilterFarmIndex < 0))
                gateFilterFarmIndex = -1;
            foreach (var idx in FarmGateSpecs.DisplayOrder)
            {
                var spec = FarmGateSpecs.All[idx];
                var btnW = ImGui.CalcTextSize(spec.ChineseName).X + 18f;
                SameLineIfFits(btnW);
                if (UiTheme.SegmentButton($"{spec.ChineseName}##gf{idx}", gateFilterFarmIndex == idx))
                    gateFilterFarmIndex = gateFilterFarmIndex == idx ? -1 : idx;
            }

            if (gateClient.HasError || cache == null || gateClient.IsRefreshing)
            {
                ImGui.TextColored(gateClient.HasError ? UiTheme.Warning : UiTheme.Muted, gateClient.StatusMessage);
            }

            if (controller.IsTraveling)
            {
                UiTheme.CardSeparator();
                UiTheme.DrawStatusDot(UiTheme.Accent, 4f, glow: true);
                ImGui.SameLine(0, 5f);
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(UiTheme.Accent, controller.TravelState);
                var cancelW = 72f;
                var rightLocal = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - 10f;
                var prevLocal = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX();
                if (rightLocal - cancelW > prevLocal + 8f) ImGui.SameLine(rightLocal - cancelW);
                else ImGui.SameLine();
                if (UiTheme.DangerButton("取消前往##GateCancelTravel", new Vector2(cancelW, 0)))
                    controller.CancelTravel();
            }
        }
        UiTheme.EndCard();

        ImGui.Spacing();

        // Build per-mob groups; sort mobs with active open/forced worlds first when showing all 7.
        var rowsByMob = allScopeRows.GroupBy(r => r.Spec.NameId).ToDictionary(g => g.Key, g => g.ToList());
        var mobOrder = FarmGateSpecs.DisplayOrder
            .Where(i => gateFilterFarmIndex < 0 || gateFilterFarmIndex == i)
            .Select(i =>
            {
                var spec = FarmGateSpecs.All[i];
                var list = rowsByMob.TryGetValue(spec.NameId, out var found) ? found : [];
                if (gateOnlyCurrentWorld && !string.IsNullOrEmpty(currentWorld))
                    list = list.Where(r => string.Equals(r.WorldName, currentWorld, StringComparison.Ordinal)).ToList();
                var counts = FarmGateQuery.Summarize(list);
                return (Spec: spec, Rows: list, Counts: counts);
            })
            .OrderByDescending(x => x.Counts.FullOpen > 0 ? 3 : x.Counts.Open > 0 ? 2 : (gateIncludeSoon3h && x.Counts.Soon3h > 0) ? 1 : 0)
            .ThenByDescending(x => x.Counts.FullOpen * 100 + x.Counts.Open * 10 + (gateIncludeSoon3h ? x.Counts.Soon3h : 0))
            .ThenBy(x => FarmGateSpecs.MobRank(x.Spec.FarmIndex))
            .ToList();

        foreach (var item in mobOrder)
        {
            DrawGateMobGroupCard(item.Spec, item.Rows, item.Counts, currentWorld, nowUnix, moon, running);
            ImGui.Spacing();
        }

        ImGui.TextColored(UiTheme.Muted, "数据源：优先直连公开熊站（单次批量查所选大区），次选公开雀巢；无后台轮询、5 分钟硬冷却、零占用魔法水桶服务器。");
    }

    private void DrawGateDcButton(string dc, string currentDc, Vector4 tint)
    {
        var active = string.Equals(gateDcScope, dc, StringComparison.Ordinal);
        var isHomeDc = !string.IsNullOrEmpty(currentDc) && string.Equals(dc, currentDc, StringComparison.Ordinal);
        var label = isHomeDc ? $"{dc}*" : dc;
        if (UiTheme.SegmentButton(label + $"##dc_{dc}", active, tint))
            gateDcScope = dc;
        if (ImGui.IsItemHovered())
        {
            var count = FarmGateSpecs.WorldNamesInScope(dc).Length;
            ImGui.SetTooltip(dc == FarmGateSpecs.AllDcScope
                ? $"跨四大区排比全部 {count} 个服务器（切换纯读本地缓存，0 请求）"
                : $"查看「{dc}」大区 {count} 个服务器排比" + (isHomeDc ? "（当前所在大区）" : ""));
        }
    }

    private void DrawGateMobGroupCard(
        FarmGateSpec spec,
        List<FarmGateRowItem> mobRows,
        FarmGateSummaryCounts counts,
        string currentWorld,
        long nowUnix,
        OkinaMoonInfo moon,
        bool running)
    {
        var activeRows = mobRows.Where(r =>
            r.Eval.Status is FarmGateStatus.OpenFull or FarmGateStatus.Open ||
            (gateIncludeSoon3h && r.Eval.IsSoon3h)).ToList();
        var closedRows = mobRows.Where(r =>
            r.Eval.Status == FarmGateStatus.Cooldown && !(gateIncludeSoon3h && r.Eval.IsSoon3h)).ToList();
        var unknownCount = mobRows.Count(r => r.Eval.Status == FarmGateStatus.Unknown);

        var sortMode = gateSortMode == FarmGateSortMode.Server ? FarmGateSortMode.Server : FarmGateSortMode.Urgency;
        FarmGateQuery.Sort(activeRows, sortMode);
        FarmGateQuery.Sort(closedRows, sortMode);

        if (!UiTheme.BeginCard($"GateMobGroup_{spec.FarmIndex}")) { UiTheme.EndCard(); return; }

        // Card Header (Ref-image-2 header bar: solid green/blue tag + bright title + warm orange count pill + right Teleport button)
        var hasOpen = counts.FullOpen > 0 || counts.Open > 0;
        var expBg = hasOpen ? new Vector4(0.18f, 0.64f, 0.36f, 0.95f) : new Vector4(0.24f, 0.36f, 0.56f, 0.90f);
        UiTheme.DrawSolidPill(spec.Expansion, expBg, new Vector4(1f, 1f, 1f, 1f), minWidth: 34f, padX: 6f);

        ImGui.SameLine(0, 8f);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.TextBright, $"{spec.ChineseName}");
        ImGui.SameLine(0, 6f);
        ImGui.TextColored(UiTheme.Muted, spec.TerritoryName);

        if (counts.FullOpen > 0)
        {
            ImGui.SameLine(0, 8f);
            UiTheme.DrawSolidPill($"满开 {counts.FullOpen}", UiTheme.ForcedOpen, new Vector4(1f, 1f, 1f, 1f));
        }
        if (counts.Open > 0)
        {
            ImGui.SameLine(0, 5f);
            UiTheme.DrawSolidPill($"{counts.Open}服进闸", new Vector4(0.76f, 0.42f, 0.14f, 0.95f), new Vector4(1f, 1f, 1f, 1f));
        }
        else if (gateIncludeSoon3h && counts.Soon3h > 0)
        {
            ImGui.SameLine(0, 5f);
            UiTheme.DrawSolidPill($"{counts.Soon3h}服3h内", new Vector4(0.18f, 0.48f, 0.80f, 0.95f), new Vector4(1f, 1f, 1f, 1f));
        }

        if (spec.FarmIndex == 0)
        {
            ImGui.SameLine(0, 6f);
            UiTheme.DrawTag(moon.IsFullMoon ? "满月窗口中" : $"ET 第 {moon.EorzeaDay} 日", moon.IsFullMoon ? UiTheme.MidProgressGreen : UiTheme.Muted);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(moon.Summary);
        }

        // Right-aligned compact Teleport button without overlapping header badges
        const float tpW = 54f;
        var cardRightLocal = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - 10f;
        var prevRightLocal = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX();
        if (cardRightLocal - tpW > prevRightLocal + 8f)
            ImGui.SameLine(cardRightLocal - tpW);
        else
            ImGui.SameLine();

        ImGui.BeginDisabled(running);
        if (UiTheme.PrimaryButton($"传送##gtp_{spec.FarmIndex}", new Vector2(tpW, 0)))
            controller.TeleportToFarm(spec.FarmIndex, out _);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip($"传送至 {spec.TerritoryName}（使用已解锁的就近以太之光）");
        ImGui.EndDisabled();

        UiTheme.CardSeparator();

        // Active server strips (Ref-image-2 style borderless rounded strips)
        if (activeRows.Count > 0)
        {
            DrawGateStripList(activeRows, currentWorld, nowUnix, running, groupByDc: sortMode == FarmGateSortMode.Server && gateDcScope == FarmGateSpecs.AllDcScope);
        }
        else if (unknownCount == mobRows.Count && mobRows.Count > 0)
        {
            ImGui.TextColored(UiTheme.Muted, $"暂无「{gateDcScope}」缓存数据，请点击上方「刷新」获取。");
        }
        else if (closedRows.Count == 0)
        {
            ImGui.TextColored(UiTheme.Muted, "当前筛选范围内无匹配服务器。");
        }

        // Compact collapsible bar for cooldown (unopened) worlds
        if (closedRows.Count > 0)
        {
            if (activeRows.Count > 0) ImGui.Spacing();
            var expanded = gateExpandedCooldownMobs.Contains(spec.FarmIndex);
            var fastest = closedRows.MinBy(r => r.Eval.RemainingSeconds);
            var foldText = $"未进闸 · 冷却中 ({closedRows.Count} 服)   最快：{fastest.WorldName} {FarmGateEvaluator.FormatShortClock(fastest.Eval.WindowStartUnix, nowUnix)} ({FarmGateEvaluator.FormatCompactDuration(fastest.Eval.RemainingSeconds)}后)";
            if (DrawGateCooldownToggleBar($"cdbar_{spec.FarmIndex}", foldText, expanded))
            {
                if (expanded) gateExpandedCooldownMobs.Remove(spec.FarmIndex);
                else gateExpandedCooldownMobs.Add(spec.FarmIndex);
                expanded = !expanded;
            }
            if (expanded)
            {
                ImGui.Spacing();
                DrawGateStripList(closedRows, currentWorld, nowUnix, running, groupByDc: sortMode == FarmGateSortMode.Server && gateDcScope == FarmGateSpecs.AllDcScope);
            }
        }

        UiTheme.EndCard();
    }

    private static bool DrawGateCooldownToggleBar(string id, string text, bool expanded)
    {
        var availW = Math.Max(120f, ImGui.GetContentRegionAvail().X - 10f);
        const float barH = 26f;
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + availW, pos.Y + barH);

        ImGui.PushID(id);
        var clicked = ImGui.InvisibleButton("##toggle", new Vector2(availW, barH));
        var hovered = ImGui.IsItemHovered();
        ImGui.PopID();

        var dl = ImGui.GetWindowDrawList();
        var bg = hovered ? new Vector4(0.18f, 0.21f, 0.28f, 0.90f) : new Vector4(0.13f, 0.15f, 0.21f, 0.85f);
        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(bg), 5f);
        dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(new Vector4(0.40f, 0.46f, 0.58f, 0.22f)), 5f);

        var arrow = expanded ? "v" : ">";
        var arrowPos = new Vector2(pos.X + 9f, pos.Y + (barH - ImGui.GetTextLineHeight()) * 0.5f - 0.5f);
        dl.PushClipRect(pos, new Vector2(end.X - 6f, end.Y), true);
        dl.AddText(arrowPos, ImGui.ColorConvertFloat4ToU32(UiTheme.Muted), arrow);
        dl.AddText(new Vector2(pos.X + 24f, arrowPos.Y), ImGui.ColorConvertFloat4ToU32(UiTheme.Muted), text);
        dl.PopClipRect();
        return clicked;
    }

    private void DrawGateStripList(List<FarmGateRowItem> rows, string currentWorld, long nowUnix, bool running, bool groupByDc)
    {
        if (!groupByDc)
        {
            foreach (var row in rows)
                DrawGateServerStrip(row, currentWorld, nowUnix, running);
            return;
        }

        var byDc = rows.GroupBy(r => r.Dc).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var firstDc = true;
        foreach (var dc in FarmGateSpecs.DcOrder)
        {
            if (!byDc.TryGetValue(dc, out var dcRows) || dcRows.Count == 0) continue;
            if (!firstDc) ImGui.Spacing();
            firstDc = false;
            var dcCounts = FarmGateQuery.Summarize(dcRows);
            ImGui.TextColored(UiTheme.DcColor(dc), $"▌ {dc}");
            ImGui.SameLine(0, 8f);
            ImGui.TextColored(UiTheme.Muted, $"满 {dcCounts.FullOpen} · 进 {dcCounts.Open} · 3h内 {dcCounts.Soon3h} · 冷 {dcCounts.Cooldown}");
            foreach (var row in dcRows)
                DrawGateServerStrip(row, currentWorld, nowUnix, running);
        }
    }

    /// <summary>
    /// Ref-image-2 server strip: rounded subtle tinted row, rich square DC badge (white text),
    /// crisp white server name, right-aligned bottom-accented gate progress capsule and one-click cross-world "前往" button.
    /// </summary>
    private void DrawGateServerStrip(FarmGateRowItem row, string currentWorld, long nowUnix, bool running)
    {
        var availW = Math.Max(280f, ImGui.GetContentRegionAvail().X - 10f);
        const float rowH = 30f;
        const float capsuleW = 100f;
        const float capsuleH = 22f;
        const float goBtnW = 46f;
        const float goBtnH = 22f;
        var timeColW = availW >= 490f ? 92f : 0f;

        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + availW, pos.Y + rowH);
        var isHomeWorld = !string.IsNullOrEmpty(currentWorld) && string.Equals(row.WorldName, currentWorld, StringComparison.Ordinal);
        var activeTravel = controller.ActiveTravel;
        var isThisTraveling = activeTravel is { } tr &&
                              tr.FarmIndex == row.Spec.FarmIndex &&
                              string.Equals(tr.TargetWorld, row.WorldName, StringComparison.Ordinal);

        var btnPos = new Vector2(end.X - 6f - goBtnW, pos.Y + (rowH - goBtnH) * 0.5f);
        var btnEnd = new Vector2(btnPos.X + goBtnW, btnPos.Y + goBtnH);

        // Two non-overlapping hit regions: row body (tooltip) and right-side "前往" button (action).
        ImGui.PushID($"strip_{row.Spec.FarmIndex}_{row.WorldName}_{row.Eval.Instance}");
        var infoW = Math.Max(40f, btnPos.X - pos.X - 4f);
        ImGui.InvisibleButton("##rowInfo", new Vector2(infoW, rowH));
        var rowHovered = ImGui.IsItemHovered();
        if (rowHovered) ImGui.SetTooltip(BuildGateRowTooltip(row));

        ImGui.SetCursorScreenPos(btnPos);
        ImGui.BeginDisabled(running);
        var goClicked = ImGui.InvisibleButton("##goBtn", new Vector2(goBtnW, goBtnH));
        var btnHovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
        var btnActive = ImGui.IsItemActive();
        ImGui.EndDisabled();

        // Advance cursor cleanly to the bottom of the full strip
        ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y + rowH));
        ImGui.Dummy(new Vector2(availW, 0f));

        if (goClicked)
        {
            if (isThisTraveling) controller.CancelTravel();
            else controller.StartCrossWorldTravel(row.Spec.FarmIndex, row.WorldName, out _);
        }
        if (btnHovered)
        {
            var currentDc = FarmGateSpecs.DcOfWorld(currentWorld);
            var isCrossDc = !string.IsNullOrEmpty(currentDc) && !string.Equals(currentDc, row.Dc, StringComparison.Ordinal);
            var tip = running
                ? "请先停止当前运行中的农怪或 B 级狩猎任务"
                : isThisTraveling
                    ? "点击取消当前跨服前往任务"
                    : isHomeWorld
                        ? $"本服直传：点击传送至 {row.Spec.TerritoryName}（{row.Spec.ChineseName}）"
                        : isCrossDc
                            ? $"点击自动跨大区前往「{row.WorldName}」并传送至 {row.Spec.TerritoryName}（需 Lifestream）"
                            : $"点击自动跨服前往「{row.WorldName}」并传送至 {row.Spec.TerritoryName}（优先 Lifestream / 回退 DailyRoutines）";
            ImGui.SetTooltip(tip);
        }
        ImGui.PopID();

        var dl = ImGui.GetWindowDrawList();

        // Subtle warm/green strip background matching ref image 2
        Vector4 rowBg;
        if (isThisTraveling)
            rowBg = new Vector4(0.16f, 0.30f, 0.48f, 0.56f);
        else if (rowHovered || btnHovered)
            rowBg = new Vector4(0.22f, 0.27f, 0.37f, 0.65f);
        else if (isHomeWorld)
            rowBg = new Vector4(0.14f, 0.36f, 0.26f, 0.34f);
        else if (row.Eval.Status == FarmGateStatus.OpenFull || (row.Eval.Status == FarmGateStatus.Open && row.Eval.Percent >= 50.0))
            rowBg = new Vector4(0.32f, 0.23f, 0.11f, 0.34f);
        else if (row.Eval.Status == FarmGateStatus.Open)
            rowBg = new Vector4(0.14f, 0.21f, 0.24f, 0.36f);
        else if (row.Eval.IsSoon3h)
            rowBg = new Vector4(0.13f, 0.20f, 0.32f, 0.34f);
        else
            rowBg = new Vector4(0.14f, 0.16f, 0.22f, 0.28f);

        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(rowBg), 6f);
        if (isThisTraveling)
            dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(UiTheme.Accent with { W = 0.75f }), 6f);
        else if (isHomeWorld)
            dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(UiTheme.MidProgressGreen with { W = 0.45f }), 6f);

        // 1) Square rounded DC badge on the left (white text on rich color)
        const float badgeSize = 22f;
        var badgePos = new Vector2(pos.X + 6f, pos.Y + (rowH - badgeSize) * 0.5f);
        var badgeEnd = new Vector2(badgePos.X + badgeSize, badgePos.Y + badgeSize);
        var dcColor = UiTheme.DcColor(row.Dc);
        var dcChar = FarmGateSpecs.DcShortBadge(row.Dc);
        dl.AddRectFilled(badgePos, badgeEnd, ImGui.ColorConvertFloat4ToU32(dcColor), 5f);
        var dcTextSz = ImGui.CalcTextSize(dcChar);
        dl.AddText(new Vector2(badgePos.X + (badgeSize - dcTextSz.X) * 0.5f, badgePos.Y + (badgeSize - dcTextSz.Y) * 0.5f - 0.5f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 1f)), dcChar);

        // 2) Server name + subtle inline annotations ([本服], [1线], [维护])
        var textY = pos.Y + (rowH - ImGui.GetTextLineHeight()) * 0.5f - 0.5f;
        var cursorX = badgeEnd.X + 9f;
        dl.AddText(new Vector2(cursorX, textY), ImGui.ColorConvertFloat4ToU32(UiTheme.TextBright), row.WorldName);
        cursorX += ImGui.CalcTextSize(row.WorldName).X + 6f;

        if (isHomeWorld)
        {
            const string tag = "[本服]";
            dl.AddText(new Vector2(cursorX, textY), ImGui.ColorConvertFloat4ToU32(UiTheme.MidProgressGreen), tag);
            cursorX += ImGui.CalcTextSize(tag).X + 5f;
        }
        if (row.MultiInstance)
        {
            var instTag = $"[{row.Eval.Instance}线]";
            dl.AddText(new Vector2(cursorX, textY), ImGui.ColorConvertFloat4ToU32(UiTheme.HighProgressGold), instTag);
            cursorX += ImGui.CalcTextSize(instTag).X + 5f;
        }
        if (row.Eval.IsReboot)
        {
            const string maintTag = "[维护]";
            dl.AddText(new Vector2(cursorX, textY), ImGui.ColorConvertFloat4ToU32(UiTheme.Warning), maintTag);
        }

        // 3) Right-side layout from right to left: [前往 button] <- 6px <- [Progress Capsule] <- 8px <- [Optional ETA]
        var capEnd = new Vector2(btnPos.X - 6f, pos.Y + (rowH + capsuleH) * 0.5f);
        var capPos = new Vector2(capEnd.X - capsuleW, pos.Y + (rowH - capsuleH) * 0.5f);

        if (timeColW > 0f && capPos.X - cursorX > timeColW + 10f)
        {
            var (etaText, etaColor) = row.Eval.Status switch
            {
                FarmGateStatus.OpenFull => ("可随时触发", UiTheme.ForcedOpen),
                FarmGateStatus.Open => ($"距满 {FarmGateEvaluator.FormatCompactDuration(row.Eval.RemainingSeconds)}", UiTheme.Muted),
                FarmGateStatus.Cooldown when row.Eval.IsSoon3h => ($"{FarmGateEvaluator.FormatShortClock(row.Eval.WindowStartUnix, nowUnix)}", UiTheme.Accent),
                FarmGateStatus.Cooldown => ($"{FarmGateEvaluator.FormatCompactDuration(row.Eval.RemainingSeconds)}后", UiTheme.Muted),
                _ => ("", UiTheme.Muted)
            };
            if (etaText.Length > 0)
            {
                var etaSz = ImGui.CalcTextSize(etaText);
                dl.AddText(new Vector2(capPos.X - 8f - etaSz.X, textY), ImGui.ColorConvertFloat4ToU32(etaColor), etaText);
            }
        }

        // 4) Signature Ref-Image-2 Bottom-Accented Gate Progress Capsule
        var (frac, capLabel, capTint) = row.Eval.Status switch
        {
            FarmGateStatus.OpenFull => (1f, "强制 100%", UiTheme.ForcedOpen),
            FarmGateStatus.Open when row.Eval.Percent >= 50.0 => ((float)(row.Eval.Percent / 100.0), $"进闸 {Math.Round(row.Eval.Percent):F0}%", UiTheme.HighProgressGold),
            FarmGateStatus.Open => ((float)(row.Eval.Percent / 100.0), $"进闸 {Math.Round(row.Eval.Percent):F0}%", UiTheme.MidProgressGreen),
            FarmGateStatus.Cooldown when row.Eval.IsSoon3h => (0f, $"3h内 · {FarmGateEvaluator.FormatCompactDuration(row.Eval.RemainingSeconds)}", UiTheme.Accent),
            FarmGateStatus.Cooldown => (0f, "冷却中", UiTheme.Muted),
            _ => (0f, "未同步", UiTheme.Muted)
        };

        const float capRadius = 5f;
        dl.AddRectFilled(capPos, capEnd, ImGui.ColorConvertFloat4ToU32(new Vector4(0.09f, 0.11f, 0.15f, 0.92f)), capRadius);
        if (frac > 0.005f)
        {
            var fillW = Math.Max(capRadius * 1.4f, capsuleW * Math.Clamp(frac, 0f, 1f));
            var fillX = Math.Min(capEnd.X, capPos.X + fillW);
            var rFlags = frac >= 0.97f ? ImDrawFlags.RoundCornersAll : ImDrawFlags.RoundCornersLeft;
            dl.AddRectFilled(capPos, new Vector2(fillX, capEnd.Y), ImGui.ColorConvertFloat4ToU32(capTint with { W = 0.36f }), capRadius, rFlags);
            dl.AddRectFilled(new Vector2(capPos.X + 1f, capEnd.Y - 2.6f), new Vector2(Math.Max(capPos.X + 4f, fillX - 1f), capEnd.Y - 0.5f),
                ImGui.ColorConvertFloat4ToU32(capTint with { W = 0.96f }), 1.5f);
        }
        dl.AddRect(capPos, capEnd, ImGui.ColorConvertFloat4ToU32(capTint with { W = 0.60f }), capRadius, ImDrawFlags.None, 1f);
        var capTextSz = ImGui.CalcTextSize(capLabel);
        dl.AddText(new Vector2(capPos.X + (capsuleW - capTextSz.X) * 0.5f, capPos.Y + (capsuleH - capTextSz.Y) * 0.5f - 0.5f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.98f, 0.99f, 1.00f, 1.00f)), capLabel);

        // 5) Right-edge Steel-Blue Rounded "前往" Button (matching user's button reference image)
        var btnText = isThisTraveling ? "取消" : "前往";
        Vector4 btnBg;
        if (running)
            btnBg = new Vector4(0.22f, 0.28f, 0.38f, 0.45f);
        else if (isThisTraveling)
            btnBg = btnActive ? UiTheme.DangerActive : btnHovered ? UiTheme.DangerHover : new Vector4(0.76f, 0.24f, 0.26f, 0.95f);
        else
            btnBg = btnActive
                ? new Vector4(0.18f, 0.36f, 0.58f, 1.00f)
                : btnHovered
                    ? new Vector4(0.28f, 0.52f, 0.78f, 1.00f)
                    : new Vector4(0.22f, 0.42f, 0.66f, 0.96f);

        dl.AddRectFilled(btnPos, btnEnd, ImGui.ColorConvertFloat4ToU32(btnBg), 5f);
        var btnTxtSz = ImGui.CalcTextSize(btnText);
        var btnFg = running ? UiTheme.Muted : new Vector4(0.98f, 0.99f, 1.00f, 1.00f);
        dl.AddText(new Vector2(btnPos.X + (goBtnW - btnTxtSz.X) * 0.5f, btnPos.Y + (goBtnH - btnTxtSz.Y) * 0.5f - 0.5f),
            ImGui.ColorConvertFloat4ToU32(btnFg), btnText);
    }

    private static string BuildGateRowTooltip(FarmGateRowItem row)
    {
        var spec = row.Spec;
        var eval = row.Eval;
        var tip = $"[{row.Dc}] {row.WorldName}" + (row.MultiInstance ? $" · {eval.Instance}线" : "") +
                  $"\n{spec.Expansion} {spec.TerritoryName} · {spec.ChineseName}" +
                  $"\n常规窗口：{spec.CooldownHours}h 冷却 / {spec.WindowHours}h 进闸｜维护：{spec.MaintCooldownHours}h / {spec.MaintWindowHours}h";
        if (eval.LastKilledAtUnix > 0)
            tip += $"\n上次击杀：{FormatLocalTime(eval.LastKilledAtUnix)}";
        else if (eval.IsReboot && row.RawTimer is { AnchorAtUnix: > 0 } raw)
            tip += $"\n维护开服：{FormatLocalTime(raw.AnchorAtUnix)}";
        if (eval.WindowStartUnix > 0)
            tip += $"\n预计进闸：{FormatLocalTime(eval.WindowStartUnix)}";
        if (eval.WindowEndUnix > 0)
            tip += $"\n预计满开：{FormatLocalTime(eval.WindowEndUnix)}";
        if (!string.IsNullOrEmpty(spec.ExtraHint))
            tip += $"\n特殊条件：{spec.ExtraHint}";
        return tip;
    }

    private static string FormatLocalTime(long unix)
    {
        try { return DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture); }
        catch { return "-"; }
    }

    private void RefreshBRankTerritory(uint territory)
    {
        if (bRankTerritory == territory) return;
        bRankTerritory = territory;
        bRankDataError = null;
        bRankMap = null;
        bRankSelection.Clear();
        bRankMarkGoals.Clear();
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

                var defaultGoal = Math.Max(1, Plugin.Configuration.BRankKillGoal);
                Plugin.Configuration.BRankPerMarkGoals.TryGetValue(territory, out var savedGoals);
                foreach (var mark in current.Marks)
                {
                    var g = savedGoals != null && savedGoals.TryGetValue(mark.NameId, out var sg) && sg > 0 ? sg : defaultGoal;
                    bRankMarkGoals[mark.NameId] = Math.Clamp(g, 1, 9999);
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

    private void SaveBRankMarkGoals(uint territory)
    {
        Plugin.Configuration.BRankPerMarkGoals[territory] = new Dictionary<uint, int>(bRankMarkGoals);
        Plugin.Configuration.Save();
    }

    private void ApplyUniformBRankGoal(uint territory, BRankMap map, int goal)
    {
        goal = Math.Clamp(goal, 1, 9999);
        foreach (var mark in map.Marks)
            bRankMarkGoals[mark.NameId] = goal;
        var config = Plugin.Configuration;
        config.BRankKillGoal = goal;
        config.BRankPerMarkGoals[territory] = new Dictionary<uint, int>(bRankMarkGoals);
        config.Save();
    }

    private Dictionary<uint, int> BuildSelectedBRankGoals(int fallbackGoal)
    {
        var goals = new Dictionary<uint, int>(bRankSelection.Count);
        foreach (var id in bRankSelection)
            goals[id] = bRankMarkGoals.TryGetValue(id, out var g) && g > 0 ? g : Math.Max(1, fallbackGoal);
        return goals;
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

            // Uniform quick goal bar
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Muted, "统一目标");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(68f);
            if (ImGui.InputTextWithHint("##BRankKillGoal", "正整数", ref bRankKillInput, 6, ImGuiInputTextFlags.CharsDecimal) &&
                int.TryParse(bRankKillInput, NumberStyles.None, CultureInfo.InvariantCulture, out var typed) && typed > 0)
            {
                ApplyUniformBRankGoal(territory, map, typed);
            }
            ImGui.SameLine();
            ImGui.TextUnformatted("次");

            foreach (var preset in QuickGoals)
            {
                ImGui.SameLine();
                var text = preset.ToString(CultureInfo.InvariantCulture);
                var isCurrent = bRankKillInput == text && map.Marks.All(m => bRankMarkGoals.GetValueOrDefault(m.NameId) == preset);
                if (isCurrent ? UiTheme.PrimaryButton($"{text}##q{text}", new Vector2(34, 0)) : ImGui.Button($"{text}##q{text}", new Vector2(34, 0)))
                {
                    bRankKillInput = text;
                    ApplyUniformBRankGoal(territory, map, preset);
                }
            }

            var validGoal = int.TryParse(bRankKillInput, NumberStyles.None, CultureInfo.InvariantCulture, out var killGoal) && killGoal > 0;
            SameLineIfFits(104f);
            ImGui.BeginDisabled(bRankSelection.Count == 0);
            if (UiTheme.PrimaryButton("开始巡航", new Vector2(96, 0)))
            {
                var goals = BuildSelectedBRankGoals(validGoal ? killGoal : 1);
                if (!controller.StartBRank(map, goals))
                    Svc.Chat.PrintError("[LuckyStarMOGAI] " + controller.State);
                InvalidateHeaderCache();
            }
            ImGui.EndDisabled();

            UiTheme.CardSeparator();

            // Per-mark selection & independent goal rows
            ImGui.TextColored(UiTheme.Muted, "狩猎目标与单怪次数（可分别微调）：");
            foreach (var mark in map.Marks)
            {
                ImGui.PushID((int)mark.NameId);
                var selected = bRankSelection.Contains(mark.NameId);
                if (ImGui.Checkbox(mark.Label, ref selected))
                {
                    if (selected) bRankSelection.Add(mark.NameId);
                    else bRankSelection.Remove(mark.NameId);
                    SaveBRankSelection(territory);
                }

                var markGoal = bRankMarkGoals.TryGetValue(mark.NameId, out var mg) && mg > 0 ? mg : 1;
                ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 12f, 220f));
                ImGui.BeginDisabled(!selected);
                if (ImGui.Button("-", new Vector2(24f, 0)) && markGoal > 1)
                {
                    bRankMarkGoals[mark.NameId] = markGoal - 1;
                    SaveBRankMarkGoals(territory);
                }
                ImGui.SameLine(0, 4f);
                ImGui.SetNextItemWidth(58f);
                if (ImGui.InputInt("##MarkGoal", ref markGoal, 0, 0))
                {
                    bRankMarkGoals[mark.NameId] = Math.Clamp(markGoal, 1, 9999);
                    SaveBRankMarkGoals(territory);
                }
                ImGui.SameLine(0, 4f);
                if (ImGui.Button("+", new Vector2(24f, 0)) && markGoal < 9999)
                {
                    bRankMarkGoals[mark.NameId] = markGoal + 1;
                    SaveBRankMarkGoals(territory);
                }
                ImGui.SameLine(0, 4f);
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(UiTheme.Muted, "次");
                ImGui.EndDisabled();
                ImGui.PopID();
            }

            ImGui.EndDisabled();

            if (bRankSelection.Count == 0)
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
                var headerLabel = patrol.Running
                    ? "本次巡航进度"
                    : controller.IsRunning ? "巡航死亡恢复中" : "上次巡航结果";
                UiTheme.SectionTitle(headerLabel, $"· 第 {patrol.Laps + 1} 轮 · 耗时 {UiTheme.FormatElapsed(controller.Elapsed)}");
                UiTheme.CardSeparator();

                var totalKills = 0;
                foreach (var mark in patrol.Selected)
                {
                    var count = patrol.Kills.GetValueOrDefault(mark.NameId);
                    var targetGoal = patrol.GoalFor(mark.NameId);
                    totalKills += count;
                    var done = targetGoal > 0 && count >= targetGoal;
                    var ratio = targetGoal > 0 ? (float)count / targetGoal : 0f;
                    ImGui.TextColored(done ? UiTheme.Success : UiTheme.TextBright, mark.Label);
                    UiTheme.DrawProgressBar(ratio, $"{count} / {targetGoal}" + (done ? "（已完成）" : ""), done ? UiTheme.Success : UiTheme.Accent, 18f);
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
            ImGui.TextColored(UiTheme.Muted, "内置数据覆盖 47 张野外地图、77 种 B 怪、920 个点位；快捷命令：/luckystar b [次数]");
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
        var navStatus = cachedNavStatus;

        // Card 1: Auto Navigation Engine Status
        if (UiTheme.BeginCard("NavEngineCard"))
        {
            UiTheme.SectionTitle("自动寻路引擎", "· 免配置自动检测");
            UiTheme.CardSeparator();
            ImGui.TextWrapped("自动检测卫月装载情况：优先使用 Navex，未装载或未启用时自动回退国服 vnavmesh，无需手动选择。");
            ImGui.Spacing();

            if (ImGui.BeginTable("NavEngineTable", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg))
            {
                ImGui.TableSetupColumn("引擎", ImGuiTableColumnFlags.WidthFixed, 110f);
                ImGui.TableSetupColumn("优先级", ImGuiTableColumnFlags.WidthFixed, 90f);
                ImGui.TableSetupColumn("当前装载与网格状态", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableHeadersRow();

                var navexPct = navStatus.Active == NavigationBackend.Navex ? navStatus.BuildProgress : null;
                DrawNavRow("Navex", "首选", navStatus.NavexLoaded, navStatus.NavexReady, navStatus.Active == NavigationBackend.Navex, navexPct);
                DrawNavRow("vnavmesh", "自动回退", navStatus.VnavLoaded, navStatus.VnavReady, navStatus.Active == NavigationBackend.Vnavmesh, null);
                ImGui.EndTable();
            }
        }
        UiTheme.EndCard();

        ImGui.Spacing();

        // Card 2: Rotation, Legacy & Ruby Sea Settings
        if (UiTheme.BeginCard("FarmSettingsCard"))
        {
            UiTheme.SectionTitle("农怪循环与红玉海设置");
            UiTheme.CardSeparator();
            ImGui.BeginDisabled(controller.IsRunning);
            if (config.Rotation is RotationProvider.RotationSolverReborn or RotationProvider.Prome)
            {
                if (ImGui.Checkbox("一键托管循环（自动开启，停止时自动释放）", ref config.AllowRotationStart))
                    config.Save();
            }
            if (ImGui.Checkbox("原版六项：观测到勾选小怪达标时自动停止（默认关）", ref config.StopLegacyOnGoal))
                config.Save();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("不改动原版巡点算法，仅外层统计本机视野死亡；达到社区参考数量（卢克洛塔 50，其余 100）时自动停止。");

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

        // Card 3: Safety & B-Rank Enhancement Settings
        if (UiTheme.BeginCard("SafetyBRankCard"))
        {
            UiTheme.SectionTitle("B 级狩猎增强与安全防护");
            UiTheme.CardSeparator();

            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.TextBright, "连续死亡熔断上限");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(90f);
            if (ImGui.InputInt("次##MaxDeath", ref config.MaxDeathRecoveries))
            {
                config.MaxDeathRecoveries = Math.Clamp(config.MaxDeathRecoveries, 1, 10);
                config.Save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("单次会话连续死亡超过此次数将触发熔断并停止任务；产生有效击杀或重新启动后清零。");

            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.TextBright, "装备低耐久预警阈值");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(90f);
            if (ImGui.InputInt("%##Durability", ref config.DurabilityWarningThreshold))
            {
                config.DurabilityWarningThreshold = Math.Clamp(config.DurabilityWarningThreshold, 0, 50);
                config.Save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("挂机期间每 30 秒检查一次身上装备（跳过灵魂水晶），低于此阈值提醒一次不刷屏；设为 0 关闭。");

            if (ImGui.Checkbox("B 级狩猎：死亡后自动复活返回并保留击杀进度继续", ref config.BRankDeathRecovery))
                config.Save();
            if (ImGui.Checkbox("B 级狩猎：巡航途中加载到本图活着的 S 怪时提醒", ref config.AlertSRankDuringBRank))
                config.Save();
            if (config.AlertSRankDuringBRank)
            {
                ImGui.Indent(20f);
                if (ImGui.Checkbox("发现本图活着的 S 怪时自动停止 B 怪巡航", ref config.StopBRankOnSRank))
                    config.Save();
                ImGui.Unindent(20f);
            }
        }
        UiTheme.EndCard();

        ImGui.Spacing();

        // Card 4: Mini HUD, Notifications & Developer Options
        if (UiTheme.BeginCard("NotifyDevCard"))
        {
            UiTheme.SectionTitle("悬浮条、提醒与高级选项");
            UiTheme.CardSeparator();
            if (ImGui.Checkbox("启用迷你悬浮状态条（也可用 /luckystar hud 切换）", ref config.ShowMiniHud))
                config.Save();
            if (config.ShowMiniHud)
            {
                ImGui.Indent(20f);
                if (ImGui.Checkbox("仅在运行农怪或 B 级狩猎时显示悬浮条", ref config.MiniHudOnlyWhenRunning))
                    config.Save();
                ImGui.Unindent(20f);
            }
            if (ImGui.Checkbox("完成目标或发现 S 怪时播放游戏提示音", ref config.PlayNotificationSound))
                config.Save();
            if (ImGui.Checkbox("开发者模式（显示 Debug 诊断页签）", ref config.DevMode))
                config.Save();
        }
        UiTheme.EndCard();
    }

    private static void DrawNavRow(string name, string priority, bool loaded, bool ready, bool isActive, float? buildProgress)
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
        var label = !loaded
            ? "未装载"
            : ready
                ? "已装载 · 网格就绪"
                : buildProgress is { } pct
                    ? $"已装载 · 网格加载 {Math.Clamp((int)Math.Round(pct * 100f), 0, 99)}%"
                    : "已装载 · 网格加载中";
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
            if (!string.IsNullOrEmpty(cachedNavStatus.LastTerminationReason))
                ImGui.TextColored(UiTheme.Warning, $"寻路终态：{cachedNavStatus.LastTerminationReason}");
            ImGui.TextWrapped($"循环状态：{controller.CombatStatus}");
            ImGui.TextUnformatted($"连续死亡：{controller.ConsecutiveDeaths} / {Plugin.Configuration.MaxDeathRecoveries}");
            if (cachedCombatAvail is { Length: > 0 } reason)
                ImGui.TextColored(UiTheme.Warning, $"循环检查：{reason}");
        }
        UiTheme.EndCard();

        ImGui.Spacing();
        if (UiTheme.BeginCard("DebugStateCard"))
        {
            UiTheme.SectionTitle("运行状态机与观测进度");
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
            if (gateClient.Snapshot is { } gateSnap)
            {
                UiTheme.CardSeparator();
                ImGui.TextUnformatted($"进闸缓存：{gateSnap.Source}，覆盖 {gateSnap.Worlds.Count} 服，{gateSnap.Mobs.Count} 只 S 怪");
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
