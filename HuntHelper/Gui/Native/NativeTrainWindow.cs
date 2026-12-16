using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.BaseTypes;
using KamiToolKit.Classes;
using KamiToolKit.Nodes;

namespace HuntHelper.Gui.Native;

/// <summary>Local native prototype. All widgets belong to the addon's root and die with it.</summary>
internal sealed partial class NativeTrainWindow : NativePersistentAddon
{
    private sealed class Item
    {
        internal required NativeTrainText Name;
        internal required NativeTrainText Map;
        internal NativeTrainText? Trigger;
        private ColorImageNode[]? triggerIcon;

        // Use the same native tinted shapes as the title lock, so the person
        // marker is available even with fonts that have no matching glyph.
        private static readonly (int Width, int Top, int Height)[] IconParts =
            [(4, 0, 1), (6, 1, 4), (4, 5, 1), (8, 8, 1), (12, 9, 1), (14, 10, 4)];
        internal void ShowTriggerIcon(Vector4 color)
        {
            if (Trigger == null) return;
            if (triggerIcon == null)
            {
                triggerIcon = new ColorImageNode[IconParts.Length];
                for (var i = 0; i < triggerIcon.Length; i++)
                {
                    var part = IconParts[i];
                    var node = new ColorImageNode { Size = new(part.Width, part.Height) };
                    node.AttachNode(Trigger);
                    triggerIcon[i] = node;
                }
            }
            var top = MathF.Floor((Trigger.Height - 14) / 2);
            for (var i = 0; i < triggerIcon.Length; i++)
            {
                var part = IconParts[i];
                triggerIcon[i].Position = new((Trigger.Width - part.Width) / 2, top + part.Top);
                triggerIcon[i].Color = color;
            }
        }

        internal TextNode? World;
        internal required TextButtonNode Teleport;
        internal required TextButtonNode Move;
        internal required TextButtonNode Coordinates;
        internal required CheckboxNode Dead;
        internal NativeTrainRow? Row;
        internal string? GroupKey;
        internal bool Header;
        internal bool Binding;
        internal void Hide()
        {
            Name.IsVisible = Map.IsVisible = Teleport.IsVisible = Move.IsVisible = Coordinates.IsVisible = Dead.IsVisible = false;
            if (Trigger != null) Trigger.IsVisible = false;
            if (World != null) World.IsVisible = false;
            Row = null; GroupKey = null;
        }
    }
    private readonly Action<NativeTrainRequest> dispatch;
    private readonly Action<Vector2> saveSize;
    private readonly List<TextButtonNode> worldButtons = new(), versionButtons = new(), tools = new();
    private readonly List<Item> items = new();
    private readonly HashSet<string> collapsed = new();
    private NativeTrainSnapshot? snapshot;
    // Only the immutable row crosses into DrawUI. Native node pointers stay on the framework tick.
    internal volatile NativeTrainRow? HoveredRecord;
    private ResNode? body;
    private ScrollingNode<ResNode>? scroll;
    private TextNode? worldLabel, nearbyPlayers, footer, emptyTitle, emptyHint;
    private TextButtonNode? finder, huntMap, recording, functions, more, allWorlds;
    private TextureButtonNode? resize;
    private bool showTools, setup, dragDone;
    private readonly NativePressGesture press = new();
    private NodeBase? pressNode;
    private Item? pressedRow;
    private static readonly string BuildVersion = typeof(NativeTrainWindow).Assembly.GetName().Version?.ToString() ?? "";
    private ViewportEventListener? pointer;
    private Vector2 startMouse, startSize, lastSize;
    private string dragKind = "", dragKey = "";
    private uint dragWorld;
    private long suppressClickUntil;
    private ResNode? contextPanel;
    private ColorImageNode? contextBackground, dropCue, currentStation;
    private readonly List<TextButtonNode> contextButtons = new();
    private ViewportEventListener? contextPointer;
    private bool contextClosePending;
    private long contextOpenedAt;
    private Vector2 pointerPosition;
    private long lastAutoScroll;
    private float autoScrollRemainder;

    internal NativeTrainWindow(Action<NativeTrainRequest> dispatch, Action<Vector2> saveSize, Func<uint> interactiveWorld)
        : base(() => dispatch(new(NativeTrainAction.Close)), interactiveWorld)
    { this.dispatch = dispatch; this.saveSize = saveSize; }

    internal void Apply(NativeTrainSnapshot value)
    {
        if (pointer != null && dragKind == "row" && snapshot != null && !snapshot.SameRowOrder(value)) EndPointer();
        if (setup && nearbyPlayers != null && snapshot?.NearbyPlayersText != value.NearbyPlayersText)
            nearbyPlayers.String = value.NearbyPlayersText;
        snapshot = value;
        if (setup && pointer == null) Layout();
    }

    private void Send(NativeTrainAction action, string key = "", bool value = false)
    {
        if (snapshot != null && Environment.TickCount64 >= suppressClickUntil)
            dispatch(new(action, snapshot.World, key, Value: value));
    }

    protected override unsafe void OnSetup(AtkUnitBase* addon, Span<AtkValue> values)
    {
        base.OnSetup(addon, values);
        showTools = false;
        worldButtons.Clear(); versionButtons.Clear(); tools.Clear(); items.Clear();
        body = new ResNode(); body.AttachNode(this);
        finder = Button(body, "找怪", () => Send(snapshot?.Rank == "S" ? NativeTrainAction.StopMovement : NativeTrainAction.Finder));
        huntMap = Button(body, "狩猎地图", () => Send(NativeTrainAction.ToggleHuntMap));
        huntMap.TextTooltip = "单击打开或关闭狩猎地图（/hh）";
        recording = Button(body, "开始录制", () => Send(NativeTrainAction.Recording));
        recording.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
        {
            if (data != null && data->MouseData.ButtonId == 1 && snapshot is { Rank: "A", Patrol: false, Verifying: false })
                Send(NativeTrainAction.Recording, value: true);
        });
        functions = Button(body, "功能", () => Send(NativeTrainAction.Macros));
        more = Button(body, "更多", () =>
        {
            showTools = !showTools;
            Layout();
            if (sHeader != null) sHeader.ScrollBarNode.ScrollPosition = 0;
        });
        var sRank = snapshot?.Rank == "S";
        if (sRank)
        {
            leaderToggle = Button(body, "带车模式", () => Send(NativeTrainAction.LeaderToggle));
            leaderToggle.TextTooltip = "展开或收起 S 车带车模式";
            sHeader = new NativeScrollViewport { AutoHideScrollBar = true, ScrollSpeed = 32 };
            sHeader.AttachNode(body);
        }
        var header = sHeader?.ContentNode ?? body;
        worldLabel = Label(header, "");
        nearbyPlayers = Label(header, snapshot?.NearbyPlayersText ?? "");
        nearbyPlayers.AlignmentType = AlignmentType.Right;
        allWorlds = Button(header, "全部", () => Send(NativeTrainAction.AllWorlds));
        allWorlds.TextTooltip = sRank ? "查看全部 S 怪，长按怪名可跨服调整车序" : "按服务器标签顺序查看全部已录入的怪物";
        foreach (var (label, action) in new[] {
            ("导入", NativeTrainAction.Import), ("导出", NativeTrainAction.Export),
            ("备份撤销", NativeTrainAction.Backups), ("设置", NativeTrainAction.Settings),
            ("清理死亡", NativeTrainAction.ClearDead), ("恢复存活", NativeTrainAction.Revive),
            ("清空标签", NativeTrainAction.Clear), ("清除全部", NativeTrainAction.ClearAll),
            (snapshot?.Rank == "S" ? "A车" : "S车", NativeTrainAction.OtherRank) })
        {
            var button = Button(header, label, () => Send(action));
            if (action == NativeTrainAction.ClearDead) button.TextTooltip = "只删除本车所有服务器中「死亡」已勾选的记录，可撤销。";
            if (action == NativeTrainAction.Clear) button.TextTooltip = "删除当前标签内的记录，包括未勾选死亡的记录。可撤销。";
            if (action == NativeTrainAction.ClearAll) button.TextTooltip = "删除本车所有服务器的记录，包括未勾选死亡的记录。可撤销。";
            tools.Add(button);
        }
        scroll = new ScrollingNode<ResNode> { AutoHideScrollBar = true, ScrollSpeed = 34 };
        scroll.AttachNode(body);
        if (sHeader != null)
        {
            tools.Add(Button(header, "狭缝点位", () => Send(NativeTrainAction.NarrowRift)));
            foreach (var tool in tools) tool.AddLinkedEvent(sHeader.ScrollBarNode, 5, AtkEventType.MouseWheel);
            allWorlds.AddLinkedEvent(sHeader.ScrollBarNode, 5, AtkEventType.MouseWheel);
            sColumns = new SColumns(scroll.ContentNode);
            sProgress = Label(body, "", 12);
            sProgress.AlignmentType = AlignmentType.Right;
            currentStation = new ColorImageNode { IsVisible = false };
            currentStation.AttachNode(scroll.ContentNode);
        }
        emptyTitle = Label(scroll.ContentNode, sRank ? "暂无 S 怪记录" : "暂无记录");
        emptyHint = Label(scroll.ContentNode, sRank ? "开启录制以记录 S 怪或 Sonar 定位" : "开启录制，或点击「找怪」");
        footer = Label(body, "", 12);
        footer.AddTextFlags(TextFlags.MultiLine);
        resize = new TextureButtonNode {
            Size = new(18, 18), TexturePath = "ui/uld/ChatLog.tex",
            TextureCoordinates = new(32, 34), TextureSize = new(18, 18), TextTooltip = "拖动调整窗口大小" };
        resize.ImageNode.ImageNodeFlags = ImageNodeFlags.FlipV;
        resize.AddEvent(AtkEventType.MouseDown, (_, _, _, evt, data) => BeginPointer("resize", "", resize, evt, data));
        resize.AttachNode(this);
        dropCue = new ColorImageNode { IsVisible = false };
        dropCue.AttachNode(this);
        AddCloseLockButton();
        setup = true; Layout();
    }

    private static TextNode Label(NodeBase parent, string text, uint fontSize = 14)
    {
        var node = new TextNode { String = text, FontSize = fontSize, Size = new(200, 24), TextColorID = 8 };
        node.AddTextFlags(TextFlags.Ellipsis);
        node.AttachNode(parent); return node;
    }

    private static TextButtonNode Button(NodeBase parent, string text, Action click)
    {
        var node = new TextButtonNode { String = text, Size = new(70, 28), OnClick = click };
        node.LabelNode.FontSize = 13;
        node.AttachNode(parent); return node;
    }

    private static void Place(NodeBase node, float x, float y, float width, float height = 28)
    {
        var size = new Vector2(MathF.Max(16, width), height);
        node.Position = new(x, y);
        if (node.Size != size) node.Size = size;
        node.IsVisible = true;
        // Native buttons own their label positions through their timelines. Overriding
        // those positions here would make the label jump back when hover begins.
        if (node is NativeTrainText text) text.Arrange();
    }

    private float Tabs(List<TextButtonNode> nodes, IReadOnlyList<NativeTrainTab> tabs, float y, float width, bool worlds)
    {
        while (nodes.Count < tabs.Count)
        {
            var button = Button(sHeader?.ContentNode ?? body!, "", () => { });
            if (sHeader != null)
                unsafe { button.AddLinkedEvent(sHeader.ScrollBarNode, 5, AtkEventType.MouseWheel); }
            nodes.Add(button);
            unsafe { button.AddEvent(AtkEventType.MouseDown, (_, _, _, evt, data) => {
                if (data == null || snapshot == null || !tabKeys.TryGetValue(button, out var id)) return;
                if (data->MouseData.ButtonId == 1 && uint.TryParse(id, out var tabId))
                    ShowContext(new(data->MouseData.PosX, data->MouseData.PosY), NativeTrainMenus.Tab(snapshot.World, tabId, worlds));
                else BeginPointer(worlds ? "world" : "version", id, button, evt, data);
            }); }
        }
        float x = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            var button = nodes[i];
            button.IsVisible = i < tabs.Count;
            if (i >= tabs.Count) continue;
            var tab = tabs[i];
            var w = Math.Clamp(tab.Text.Length * 10 + 30, 76, width);
            if (x > 0 && x + w > width) { x = 0; y += 30; }
            Place(button, x, y, w);
            button.String = tab.Text; button.IsChecked = tab.Selected;
            button.LabelNode.TextColor = tab.Selected ? Accent(true) : ColorHelper.GetColor(50);
            // Keep IDs in a separate managed lookup; tooltips contain only user-facing text.
            tabKeys[button] = tab.Id.ToString();
            button.TextTooltip = "单击选择；长按0.35秒后左右拖拽排序；右键调整或删除";
            // Selection is dispatched once on a matching left release by OnPointer.
            button.OnClick = () => { };
            x += w + 4;
        }
        return y + (tabs.Count == 0 ? 0 : 32);
    }
    private readonly Dictionary<TextButtonNode, string> tabKeys = new();

    private Item CreateItem()
    {
        var root = scroll!.ContentNode;
        var item = new Item { Name = new NativeTrainText(), Map = new NativeTrainText(),
            Teleport = Button(root, "传送", () => { }), Move = Button(root, "移动", () => { }), Coordinates = Button(root, "坐标", () => { }),
            Dead = new CheckboxNode { Size = new(22, 22) } };
        item.Dead.AttachNode(root);
        item.Name.AttachNode(root); item.Map.AttachNode(root);
        item.Map.LabelNode.FontSize = 12;
        if (sHeader != null)
        {
            item.World = Label(root, "", 12);
            item.World.AlignmentType = AlignmentType.Left;
            item.Trigger = new NativeTrainText();
            item.Trigger.AttachNode(root);
            item.Trigger.OnClick = () =>
            {
                if (item.Row is { Trigger.Length: > 0 } row) Send(NativeTrainAction.ThankTrigger, row.Key);
            };
            unsafe { item.Trigger.Hitbox.AddLinkedEvent(scroll.ScrollBarNode, 5, AtkEventType.MouseWheel); }
        }
        item.Map.OnClick = () => { if (item.Row is { Missing: false } row) Send(NativeTrainAction.Map, row.Key); };
        item.Name.OnClick = () => {
            if (Environment.TickCount64 < suppressClickUntil) return;
            if (item.Header && item.GroupKey != null) { if (!collapsed.Add(item.GroupKey)) collapsed.Remove(item.GroupKey); Layout(); }
            // Real rows open their map pin on a release click; headers expand or collapse.
        };
        item.Teleport.OnClick = () => { if (item.Row != null) Send(NativeTrainAction.Teleport, item.Row.Key); };
        item.Move.OnClick = () => { if (item.Row != null) Send(NativeTrainAction.Move, item.Row.Key); };
        item.Coordinates.OnClick = () => { if (item.Row != null) Send(NativeTrainAction.Coordinates, item.Row.Key); };
        item.Dead.OnClick = value => { if (!item.Binding && item.Row != null) Send(NativeTrainAction.Dead, item.Row.Key, value); };
        unsafe { item.Name.Hitbox.AddEvent(AtkEventType.MouseDown, (_, _, _, evt, data) => {
            if (data == null || snapshot == null || item.Header || item.Row is not { Missing: false } row) return;
            if (data->MouseData.ButtonId == 1)
                ShowContext(new(data->MouseData.PosX, data->MouseData.PosY), NativeTrainMenus.Row(
                    snapshot.World, row.Key, snapshot.Rank == "S", row.Trigger.Length != 0));
            else if (data->MouseData.ButtonId == 0)
            {
                BeginPointer("row", row.Key, item.Name.Hitbox, evt, data);
                pressedRow = item;
            }
        });
        item.Map.Hitbox.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) => {
            if (data != null && data->MouseData.ButtonId == 1 && snapshot != null && item.Row is { Missing: false } row)
                ShowContext(new(data->MouseData.PosX, data->MouseData.PosY), NativeTrainMenus.Map(snapshot.World, row.Key));
        });
        item.Name.Hitbox.AddLinkedEvent(scroll.ScrollBarNode, 5, AtkEventType.MouseWheel);
        item.Map.Hitbox.AddLinkedEvent(scroll.ScrollBarNode, 5, AtkEventType.MouseWheel);
        }
        items.Add(item); return item;
    }

    private void Layout()
    {
        UpdateCloseLockButton();
        if (!setup || snapshot == null || body == null || scroll == null) return;
        body.Position = ContentStartPosition;
        var width = MathF.Max(310, Size.X - ContentStartPosition.X * 2);
        body.Size = new(width, MathF.Max(180, Size.Y - ContentStartPosition.Y - 12));
        finder!.String = snapshot.Rank == "A" ? "找怪" : "停止移动";
        finder.IsVisible = snapshot.Rank == "A" || (snapshot.Moving && !snapshot.Patrol);
        recording!.String = snapshot.Verifying ? "暂停录制" : snapshot.Recording ? "停止录制" : "开始录制";
        recording.IsEnabled = !snapshot.Verifying;
        recording.IsChecked = snapshot.Recording;
        if (snapshot.Rank == "A")
            recording.TextTooltip = snapshot.Patrol ? "按找怪任务的服务器和地图录制" :
                snapshot.Recording ? "左键停止录制，右键重选服务器和版本" : "左键选择服务器和版本，确认后开始录制";
        var leader = snapshot.Leader;
        var expanded = leader is { Enabled: true };
        if (leaderToggle != null)
        {
            leaderToggle.IsChecked = expanded;
            leaderToggle.LabelNode.TextColor = expanded ? Accent(true) : ColorHelper.GetColor(50);
        }
        var toolbar = NativeTrainToolbar.Arrange(width, finder.IsVisible, leaderToggle != null);
        foreach (var slot in toolbar)
        {
            var node = slot.Key switch { "finder" => finder, "huntMap" => huntMap, "recording" => recording, "functions" => functions, "more" => more, "leader" => leaderToggle, _ => throw new ArgumentOutOfRangeException(nameof(slot)) };
            Place(node!, slot.Position.X, slot.Position.Y, slot.Width);
        }
        more!.IsChecked = showTools;
        var toolbarEnd = toolbar.Max(slot => slot.Position.Y) + 34;
        var headerWidth = sHeader == null ? width : width - 16;
        var y = sHeader == null ? toolbarEnd : 0;
        var resetHeader = leaderToggle != null && expanded != (leaderPanel?.Visible == true);
        if (sHeader != null && leader is { Enabled: true })
        {
            leaderPanel ??= new LeaderPanel(this, sHeader);
            y = leaderPanel.Arrange(leader, y, headerWidth);
        }
        else leaderPanel?.Hide();
        foreach (var tool in tools) tool.IsVisible = showTools;
        if (showTools)
        {
            float x = 0;
            foreach (var tool in tools) {
                var w = 90f;
                if (x > 0 && x + w > headerWidth) { x = 0; y += 30; }
                Place(tool, x, y, w); x += w + 4;
            }
            y += 34;
        }
        const float countWidth = 112;
        const float allWidth = 58;
        Place(worldLabel!, 2, y, headerWidth - countWidth - allWidth - 12, 24); worldLabel!.String = $"当前区服：{snapshot.CurrentWorld}";
        Place(nearbyPlayers!, headerWidth - allWidth - countWidth - 6, y, countWidth, 24);
        Place(allWorlds!, headerWidth - allWidth, y, allWidth);
        allWorlds!.IsChecked = snapshot.AllWorlds;
        allWorlds.LabelNode.TextColor = snapshot.AllWorlds ? Accent(true) : ColorHelper.GetColor(50);
        y = Tabs(worldButtons, snapshot.Worlds, y + 32, headerWidth, true);
        y = Tabs(versionButtons, snapshot.Versions, y + 2, headerWidth, false) + 4;
        if (sHeader != null)
        {
            var viewport = NativeLeaderLayout.Viewport(y, Size.Y - ContentStartPosition.Y - toolbarEnd);
            Place(sHeader, 0, toolbarEnd, width, viewport);
            sHeader.ContentNode.Size = new(headerWidth, y);
            sHeader.RecalculateSizes();
            if (resetHeader) sHeader.ScrollBarNode.ScrollPosition = 0;
            y = toolbarEnd + viewport;
        }
        var height = MathF.Max(60, Size.Y - ContentStartPosition.Y - y - 52);
        scroll.Position = new(0, y); scroll.Size = new(width, height);
        var listWidth = width - 16;
        var content = scroll.ContentNode;
        var rowLayout = new NativeTrainRowLayout(listWidth, expanded, snapshot.InlineWorlds);
        var actionX = rowLayout.ActionX;
        var coordinateHint = $"发送 {snapshot.Rank} 类预设宏";
        var grouped = snapshot.DisplayGroups;
        if (currentStation != null) currentStation.IsVisible = false;
        int used = 0;
        var rowY = sColumns?.Arrange(rowLayout, snapshot.Rows.Count > 0) ?? 0f;
        foreach (var group in grouped)
        {
            Item item;
            if (snapshot.AllWorlds && !snapshot.InlineWorlds)
            {
                var key = $"server/{group.WorldId}";
                item = used < items.Count ? items[used] : CreateItem(); used++;
                item.Hide(); item.Header = true; item.GroupKey = key;
                Place(item.Name, 0, rowY, listWidth, 28);
                item.Name.String = $"{(collapsed.Contains(key) ? "+" : "−")}  {group.Title}   {group.Rows.Count(r => !r.Missing)}";
                item.Name.LabelNode.AlignmentType = AlignmentType.Left;
                item.Name.Paint(Accent(), Accent());
                item.Name.IsEnabled = true;
                item.Name.IsChecked = false;
                item.Name.TextTooltip = "点击折叠或展开此服务器";
                rowY += 34;
                if (collapsed.Contains(key)) continue;
            }
            foreach (var row in group.Rows)
            {
                item = used < items.Count ? items[used] : CreateItem(); used++;
                item.Hide(); item.Header = false; item.Row = row;
                var current = expanded && row.IsLeaderCurrent;
                if (current && currentStation != null)
                {
                    Place(currentStation, 0, rowY, listWidth, rowLayout.Height - 4);
                    currentStation.Color = Accent() with { W = .14f };
                }
                var showTrigger = item.Trigger != null && row.Trigger.Length != 0;
                Place(item.Name, 4, rowY, rowLayout.NameWidth - (showTrigger ? 26 : 0), rowLayout.TextHeight);
                var marker = current ? "▶ " : snapshot.InlineWorlds ? "∷ " : "";
                item.Name.String = marker + row.Name + (row.Missing ? " · 未发现" : row.Dead ? " · 已死亡" : "");
                item.Name.TextTooltip = row.Missing ? row.Tooltip : "";
                if (showTrigger)
                {
                    var markerX = MathF.Min(rowLayout.NameWidth - 22, item.Name.LabelNode.GetTextDrawSize(considerScale: false).X + 12);
                    Place(item.Trigger!, markerX, rowY, 26, rowLayout.TextHeight);
                    item.Trigger!.TextTooltip = $"触发人：{row.Trigger}\n点击选择感谢方式";
                    item.ShowTriggerIcon(row.Dead ? Muted() : Accent());
                    item.Trigger.Paint(row.Dead ? Muted() : Accent(), Accent());
                }
                if (rowLayout.ShowWorld && item.World != null)
                {
                    Place(item.World, rowLayout.WorldX, rowY, rowLayout.WorldWidth, rowLayout.TextHeight);
                    item.World.String = item.World.TextTooltip = row.WorldName;
                    item.World.TextColor = row.Dead ? Muted() : ColorHelper.GetColor(8);
                }
                item.Name.IsChecked = row.Selected; item.Name.IsEnabled = !row.Missing;
                item.Name.LabelNode.AlignmentType = AlignmentType.Left;
                item.Name.Paint(row.Missing ? Semantic(false) : row.Dead ? Muted() : current ? Accent() : ColorHelper.GetColor(8), Accent());
                Place(item.Map, rowLayout.MapX, rowY + rowLayout.MapOffset, rowLayout.MapWidth, rowLayout.TextHeight);
                item.Map.String = (snapshot.InlineWorlds && rowLayout.Stacked ? row.WorldName + " · " : "") + row.Map + (row.Instance == 0 ? "" : $" · {row.Instance}线");
                item.Map.IsChecked = false; item.Map.IsEnabled = !row.Missing;
                item.Map.TextTooltip = row.Missing ? (snapshot.InlineWorlds ? row.WorldName + " · " : "") + row.Map : "";
                item.Map.Paint(Muted(), Accent());
                if (!row.Missing)
                {
                    var actionY = rowY + rowLayout.ActionOffset;
                    Place(item.Teleport, actionX, actionY, rowLayout.ActionWidth); item.Teleport.IsEnabled = row.CanTeleport;
                    item.Teleport.String = row.TravelTarget ? "取消" : "传送";
                    item.Teleport.TextTooltip = row.TeleportTooltip;
                    Place(item.Move, actionX + rowLayout.ActionStep, actionY, rowLayout.ActionWidth); item.Move.IsEnabled = row.CanMove;
                    item.Move.TextTooltip = row.MoveReason.Length == 0 ? "通过 vnavmesh 前往该点位" : row.MoveReason;
                    Place(item.Coordinates, actionX + 2 * rowLayout.ActionStep, actionY, rowLayout.ActionWidth);
                    item.Coordinates.TextTooltip = coordinateHint;
                    Place(item.Dead, listWidth - (expanded || snapshot.InlineWorlds ? 28 : 24), actionY, 28, 28);
                    item.Binding = true; item.Dead.IsChecked = row.Dead; item.Binding = false;
                    item.Dead.TextTooltip = "标记已死亡";
                }
                rowY += rowLayout.Height;
            }
            rowY += 8;
        }
        for (int i = used; i < items.Count; i++) items[i].Hide();
        emptyTitle!.IsVisible = emptyHint!.IsVisible = used == 0;
        if (used == 0)
        {
            Place(emptyTitle, 12, 14, listWidth - 24, 22);
            Place(emptyHint, 12, 36, listWidth - 24, 22);
        }
        content.Size = new(listWidth, MathF.Max(rowY, height)); scroll.RecalculateSizes();
        Place(footer!, 2, y + height + 5, width - 10, 32);
        var state = snapshot.Verifying ? "巡逻中" : snapshot.Patrol ? "找怪中" : snapshot.Recording ? "录制中" : "录制关闭";
        if (snapshot.Recording && snapshot.RecordingSummary.Length > 0)
            state += " · " + snapshot.RecordingSummary;
        var showError = snapshot.Status.Contains("无法") || snapshot.Status.Contains("失败") || snapshot.Status.Contains("错误") ||
            snapshot.Status.Contains("未到达") || snapshot.Status.Contains("超时") || snapshot.Status.StartsWith("已预存");
        var summary = expanded ? (snapshot.Recording ? "正在录制" : state) : $"{state} · 已录入 {snapshot.Rows.Count(r => !r.Missing)} · v{BuildVersion}";
        footer!.String = showError ? $"{summary}\n{snapshot.Status}" : summary;
        if (sProgress != null)
        {
            sProgress.IsVisible = expanded;
            if (leader is { Enabled: true })
            {
                Place(sProgress, 82, y + height + (showError ? 5 : 11), width - 110, 18);
                sProgress.String = sProgress.TextTooltip = leader.Progress;
                sProgress.TextColor = Accent();
            }
        }
        footer.TextTooltip = snapshot.Status.Length == 0 ? "扫描和 Sonar 录制保存到记录对应的服务器" : snapshot.Status;
        resize!.Position = Size - new Vector2(23, 23);
        lastSize = Size;
        if (contextBackground != null) contextBackground.Color = DarkText() ? new(.9f, .89f, .86f, 1) : new(.07f, .10f, .16f, 1);
    }

    private unsafe void ShowContext(Vector2 screen, IReadOnlyList<NativeMenuChoice> choices)
    {
        if (!setup || snapshot == null) return;
        if (contextPanel == null)
        {
            contextPanel = new ResNode(); contextPanel.AttachNode(this);
            contextBackground = new ColorImageNode(); contextBackground.AttachNode(contextPanel);
        }
        while (contextButtons.Count < choices.Count) contextButtons.Add(Button(contextPanel, "", () => { }));
        contextPanel.IsVisible = true; contextClosePending = false; contextOpenedAt = Environment.TickCount64;
        contextPanel.Size = new(174, choices.Count * 32 + 12);
        var scale = InternalAddon == null ? 1 : MathF.Max(.1f, InternalAddon->Scale);
        contextPanel.Position = Vector2.Clamp((screen - RootNode.ScreenPosition) / scale,
            new(8, ContentStartPosition.Y), Vector2.Max(new(8, ContentStartPosition.Y), Size - contextPanel.Size - new Vector2(8)));
        contextBackground!.Size = contextPanel.Size;
        contextBackground.Color = DarkText() ? new(.9f, .89f, .86f, 1) : new(.07f, .10f, .16f, 1);
        for (int i = 0; i < contextButtons.Count; i++)
        {
            var button = contextButtons[i]; button.IsVisible = i < choices.Count;
            if (i >= choices.Count) continue;
            var choice = choices[i];
            Place(button, 6, 6 + i * 32, 162); button.String = choice.Label;
            button.OnClick = () => { HideContext(); dispatch(choice.Request); };
        }
        if (contextPointer != null) return;
        contextPointer = new ViewportEventListener((_, _, _, _, data) => {
            if (data == null || contextPanel == null || !contextPanel.IsVisible || Environment.TickCount64 - contextOpenedAt < 150) return;
            var mouse = new Vector2(data->MouseData.PosX, data->MouseData.PosY);
            var currentScale = InternalAddon == null ? 1 : MathF.Max(.1f, InternalAddon->Scale);
            if (!NativeDragGeometry.Contains(mouse, contextPanel.ScreenPosition, contextPanel.Size, currentScale)) contextClosePending = true;
        });
        contextPointer.AddEvent(AtkEventType.MouseDown, contextPanel);
    }

    private void HideContext()
    { if (contextPanel != null) contextPanel.IsVisible = false; contextClosePending = true; }

    // Follow the player's native light/dark theme instead of imposing white text on a light window.
    private static bool DarkText(bool button = false)
    {
        var color = ColorHelper.GetColor(button ? 50u : 8u);
        return color.X * .2126f + color.Y * .7152f + color.Z * .0722f < .5f;
    }
    private static Vector4 Accent(bool button = false) => DarkText(button) ? new(.38f, .23f, .04f, 1) : new(1, .86f, .58f, 1);
    private static Vector4 Muted(bool button = false) => DarkText(button) ? new(.38f, .38f, .38f, 1) : new(.63f, .63f, .63f, 1);
    private static Vector4 Semantic(bool alive, bool button = false) => DarkText(button)
        ? alive ? new(.08f, .36f, .23f, 1) : new(.67f, .08f, .08f, 1)
        : alive ? new(.45f, .82f, .65f, 1) : new(1, .35f, .32f, 1);

    private unsafe void BeginPointer(string kind, string key, NodeBase source, AtkEvent* evt, AtkEventData* data)
    {
        if (data == null || data->MouseData.ButtonId != 0 || snapshot == null) return;
        HideContext();
        EndPointer();
        dragKind = kind; dragKey = source is TextButtonNode tab && kind != "row" && tabKeys.TryGetValue(tab, out var tabId) ? tabId : key;
        dragWorld = snapshot.World; startMouse = new(data->MouseData.PosX, data->MouseData.PosY); startSize = Size;
        pressNode = source; press.Begin(startMouse, kind == "resize" ? 0 : 350);
        pointerPosition = startMouse; lastAutoScroll = Environment.TickCount64; autoScrollRemainder = 0;
        pointer = new ViewportEventListener(OnPointer);
        pointer.AddEvent(AtkEventType.MouseMove, source); pointer.AddEvent(AtkEventType.MouseUp, source);
        if (kind == "resize" && evt != null) evt->SetEventIsHandled();
    }

    private unsafe void OnPointer(AtkEventListener* listener, AtkEventType type, int param, AtkEvent* evt, AtkEventData* data)
    {
        if (data == null || dragDone || snapshot == null) return;
        if (type == AtkEventType.MouseUp && data->MouseData.ButtonId != 0) return;
        var mouse = new Vector2(data->MouseData.PosX, data->MouseData.PosY);
        pointerPosition = mouse;
        var delta = mouse - startMouse;
        press.Move(mouse);
        if (press.Dragging) suppressClickUntil = Environment.TickCount64 + 250;
        if (dragKind == "resize" && type == AtkEventType.MouseMove)
        {
            var scale = InternalAddon == null ? 1 : MathF.Max(.1f, InternalAddon->Scale);
            Size = Vector2.Clamp(startSize + delta / scale, new(350, 300), new(1500, 1400));
            Layout();
        }
        if (type == AtkEventType.MouseUp) dragDone = true;
        if (dragKind == "resize") { if (type == AtkEventType.MouseUp) saveSize(Size); return; }
        if (type != AtkEventType.MouseMove && type != AtkEventType.MouseUp) return;
        if (dragWorld != snapshot.World) { press.Cancel(); return; }
        var nativeScale = InternalAddon == null ? 1 : MathF.Max(.1f, InternalAddon->Scale);
        if (type == AtkEventType.MouseUp && press.Release(mouse, pressNode != null &&
            NativeDragGeometry.Contains(mouse, pressNode.ScreenPosition, pressNode.Size, nativeScale), clickAfterHold: dragKind != "row"))
        {
            if (dragKind == "world" && uint.TryParse(dragKey, out var world)) dispatch(new(NativeTrainAction.World, world));
            else dispatch(new(dragKind == "row" ? NativeTrainAction.Select : NativeTrainAction.Version, dragWorld, dragKey));
            return;
        }
        if (!press.Dragging) return;
        suppressClickUntil = Environment.TickCount64 + 250;
        if (dropCue != null) dropCue.IsVisible = false;
        if (dragKind == "row" && scroll != null && !NativeDragGeometry.Contains(mouse, scroll.ScreenPosition, scroll.Size, nativeScale)) return;
        if (dragKind is "world" or "version" && sHeader != null &&
            !NativeDragGeometry.Contains(mouse, sHeader.ScreenPosition, sHeader.Size, nativeScale)) return;
        IEnumerable<(NodeBase Node, string Key)> targets = dragKind == "row"
            ? items.Where(i => !i.Header && i.Row != null && pressedRow?.Row is { } source &&
                snapshot.CanDrop(source, i.Row) && i.Name.IsVisible).Select(i => ((NodeBase)i.Name, i.Row!.Key))
            : (dragKind == "world" ? worldButtons : versionButtons).Where(n => n.IsVisible).Select(n => ((NodeBase)n, tabKeys[n]));
        foreach (var (node, key) in targets)
        {
            var targetSize = dragKind == "row" && scroll != null ? new Vector2(scroll.ContentNode.Width - 4,
                new NativeTrainRowLayout(scroll.ContentNode.Width, snapshot.Leader?.Enabled == true, snapshot.InlineWorlds).Height) : node.Size;
            if (!NativeDragGeometry.Contains(mouse, node.ScreenPosition, targetSize, nativeScale)) continue;
            var after = NativeDragGeometry.After(mouse, node.ScreenPosition, targetSize, nativeScale, dragKind == "row");
            if (key == dragKey) break;
            if (type == AtkEventType.MouseMove && dropCue != null)
            {
                dropCue.Position = (node.ScreenPosition - RootNode.ScreenPosition) / nativeScale +
                    (dragKind == "row" ? new Vector2(0, after ? targetSize.Y : 0) : new Vector2(after ? targetSize.X : 0, 0));
                dropCue.Size = dragKind == "row" ? new(targetSize.X, 2) : new(2, targetSize.Y);
                dropCue.Color = DarkText() ? new(.03f, .38f, .42f, .85f) : new(.3f, .85f, .9f, .85f);
                dropCue.IsVisible = true; break;
            }
            if (type != AtkEventType.MouseUp) break;
            dispatch(new(dragKind == "row" ? NativeTrainAction.ReorderRow : dragKind == "world" ? NativeTrainAction.ReorderWorld : NativeTrainAction.ReorderVersion,
                dragWorld, dragKey, key, after, snapshot.SelectedVersion)); break;
        }
    }

    private void EndPointer()
    {
        pointer?.Dispose(); pointer = null; pressNode = null; press.Cancel(); dragDone = false;
        if (pressedRow != null) pressedRow.Name.IsChecked = pressedRow.Row?.Selected == true;
        pressedRow = null;
        if (dropCue != null) dropCue.IsVisible = false;
    }
    protected override unsafe void OnUpdate(AtkUnitBase* addon)
    {
        base.OnUpdate(addon); if (dragDone) EndPointer(); if (setup && Size != lastSize) Layout();
        if (pointer != null) press.Move(pointerPosition);
        if (pressedRow != null && press.Held) pressedRow.Name.IsChecked = true;
        if (contextClosePending) { if (contextPanel != null) contextPanel.IsVisible = false; contextPointer?.Dispose(); contextPointer = null; contextClosePending = false; }
        var stage = AtkStage.Instance();
        var collision = stage == null ? null : stage->AtkCollisionManager;
        var hit = collision != null && collision->IntersectingAddon == addon && pointer == null &&
            contextPanel is not { IsVisible: true } && snapshot is { Visible: true } && IsOpen
            ? (AtkResNode*)collision->IntersectingCollisionNode : null;
        NativeTrainRow? hovered = null;
        if (setup) foreach (var item in items)
        {
            item.Name.Animate(); item.Map.Animate();
            if (item.Trigger is { IsVisible: true }) item.Trigger.Animate();
            if (hit != null && item.Row is { Missing: false } row &&
                (hit == item.Name.Hitbox.ResNode || hit == item.Map.Hitbox.ResNode))
                hovered = row;
        }
        HoveredRecord = hovered;
        if (pointer != null && press.Dragging && InternalAddon != null)
        {
            NodeBase? viewport = dragKind switch { "row" => scroll, "world" or "version" => sHeader, _ => null };
            if (viewport == null) return;
            var bar = dragKind == "row" ? scroll!.ScrollBarNode : sHeader!.ScrollBarNode;
            var now = Environment.TickCount64;
            var direction = NativeDragGeometry.ScrollDirection(pointerPosition, viewport.ScreenPosition, viewport.Size, MathF.Max(.1f, InternalAddon->Scale));
            autoScrollRemainder += direction * Math.Clamp(now - lastAutoScroll, 0, 50) * .3f;
            lastAutoScroll = now;
            var step = (int)autoScrollRemainder;
            if (step != 0) { bar.ScrollPosition = Math.Clamp(bar.ScrollPosition + step, 0, bar.ScrollMaxPosition); autoScrollRemainder -= step; }
        }
    }
    protected override unsafe void OnHide(AtkUnitBase* addon)
    {
        HoveredRecord = null;
        leaderPanel?.CancelPress();
        EndPointer(); contextPointer?.Dispose(); contextPointer = null; saveSize(Size); base.OnHide(addon);
    }
    protected override unsafe void OnFinalize(AtkUnitBase* addon)
    {
        HoveredRecord = null;
        setup = false; EndPointer(); worldButtons.Clear(); versionButtons.Clear(); tools.Clear(); items.Clear(); tabKeys.Clear();
        contextPointer?.Dispose(); contextPointer = null; contextButtons.Clear(); contextPanel = null; contextBackground = null; dropCue = null;
        sColumns = null; sProgress = null;
        sHeader = null; leaderToggle = null; leaderPanel = null; currentStation = null;
        body = null; scroll = null; resize = null; emptyTitle = null; emptyHint = null; base.OnFinalize(addon);
    }
}
