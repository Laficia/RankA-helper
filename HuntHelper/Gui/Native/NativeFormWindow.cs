using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.BaseTypes;
using KamiToolKit.Classes;
using KamiToolKit.Enums;
using KamiToolKit.Nodes;

namespace HuntHelper.Gui.Native;

/// <summary>
/// Shared FFXIV-native form window (Scheme 1) for:
/// 1) A-Rank Finder (top route/travel section + side-by-side World/Map ListB dual columns + title gear + bottom action buttons)
/// 2) Recording Scope Picker (6 quick version buttons + ListB dual-column server checkboxes + bottom Cancel/Start)
/// 3) Function / Macro Editor (TabButtonA tool strip + ListB collection + TabButtonA pages + quick placeholder chips)
/// 4) Native Train Settings (section headers + ListB grouped checkboxes + bottom Close)
/// </summary>
internal sealed class NativeFormWindow : NativePersistentAddon
{
    private sealed class FormInput(bool multiline) : TextInputNode(multiline)
    {
        internal unsafe string ReadText() => Encoding.UTF8.GetString(Component->RawString.AsSpan());

        internal unsafe void Focus(AtkUnitBase* addon)
        {
            if (addon == null || !IsVisible || !IsEnabled || IsFocused) return;
            AtkStage.Instance()->AtkInputManager->SetFocus(FocusNode, addon, 0);
        }
    }

    private static readonly NativeFormChoice AddPage = new("+", "+");
    private static readonly (string Label, string Token)[] MacroChips =
    [
        ("+ <名字>", "<名字>"),
        ("+ <flag>", "<flag>"),
        ("+ <t>", "<t>"),
        ("+ <targethpp>", "<targethpp>"),
        ("+ <pos>", "<pos>"),
    ];
    private static readonly int[] RecordingVersionNumbers = [7, 6, 5, 4, 3, 2];

    private sealed class Field
    {
        internal required ResNode Root;
        internal required TextNode Label;
        internal required NativeFormRow Row;
        internal CheckboxNode? Check;
        internal NumericInputNode? Number;
        internal StringDropDownNode? Choice;
        internal FormInput? Input;
        internal string? InputKey;
        internal string? PressedTrigger;
        internal string LastInput = "";
        internal NativeScrollViewport? List;
        internal NativeTrainText? DropZone;
        internal readonly List<CheckboxNode> Checks = new();
        internal readonly List<TextButtonNode> Buttons = new();
        internal readonly List<TabBarRadioButtonNode> Tabs = new();
        internal bool Binding, Used;
    }

    private readonly Action<NativeFormRequest> dispatch;
    private readonly Action<Vector2> saveSize;
    private readonly string defaultTitle;
    private NativeFormSnapshot snapshot = NativeFormSnapshot.Hidden;
    private NativeFormSnapshot? lastLaidOutSnapshot;
    private readonly Dictionary<string, Field> fields = new();
    private readonly List<TextButtonNode> toolbarButtons = new(), footerButtons = new(), menuButtons = new();
    private readonly List<TabBarRadioButtonNode> toolbarTabs = new();
    private readonly List<TextButtonNode> versionQuickButtons = new(), macroChipButtons = new();
    private readonly List<NativeUiStyle.NativeSectionHeader> sectionPool = new();
    private readonly List<NativeUiStyle.NativeListFrame> framePool = new();
    private readonly List<(NodeBase Node, string Id, bool Collection)> dragTargets = new();
    private ResNode? body, menu, backgroundLayer, contentLayer;
    private NativeScrollViewport? scroll;
    private HorizontalLineNode? toolbarRule, footerRule;
    private TextNode? status, leftColTitle, rightColTitle;
    private TextButtonNode? primaryAction, leftRefreshBtn, leftClearBtn, rightCurBtn, rightAllBtn, rightClearBtn, recordLocalBtn, recordClearBtn, finderHelpBtn;
    private TextureButtonNode? resize;
    private NativeUiStyle.NativeListFrame? menuFrame;
    private ColorImageNode? cue;
    private ViewportEventListener? pointer, menuPointer;
    private bool setup, dragDone, dragging, resizing, closeMenu;
    private int layoutThemeGen = -1;
    private Vector2 startMouse, startSize, mousePosition, lastSize;
    private Vector2 savedFinderSize = new(610, 640);
    private Vector2 savedRecordingSize = new(500, 470);
    private bool? lastRecordingMode;
    private string dragId = "";
    private string? focusInputKey;
    private long suppressClickUntil, menuOpenedAt, lastScroll;
    private float scrollRemainder;
    private int usedSections, usedFrames;
    private string? activeMacroInputKey;

    internal NativeFormWindow(Action<NativeFormRequest> dispatch, Action<Vector2> saveSize, Func<uint> interactiveWorld, string defaultTitle = "")
        : base(() => dispatch(new("close")), interactiveWorld)
    {
        this.dispatch = dispatch;
        this.saveSize = saveSize;
        this.defaultTitle = defaultTitle;
    }

    internal unsafe void Apply(NativeFormSnapshot value, int themeGen = 0)
    {
        if (setup && value.FocusRequest != 0 && snapshot.FocusRequest != value.FocusRequest)
        {
            if (scroll != null && snapshot.FocusRequest == 0) scroll.ScrollBarNode.ScrollPosition = 0;
            if (InternalAddon != null && IsOpen && InternalAddon->ShowHideFlags == 0 && InternalAddon->UiFlagsHideCount == 0)
                InternalAddon->Focus();
        }
        snapshot = value;
        if (!setup || pointer != null) return;
        if (lastLaidOutSnapshot != null && lastLaidOutSnapshot.ContentEquals(value) && Size == lastSize && layoutThemeGen == themeGen) return;
        layoutThemeGen = themeGen;
        Layout();
    }

    private void Send(string key, string value = "", string target = "", bool after = true)
    {
        if (Environment.TickCount64 < suppressClickUntil) return;
        FlushInputs();
        dispatch(new(key, value, target, after));
    }

    private void FlushInputs(bool focusedOnly = false)
    {
        foreach (var field in fields.Values)
            if (field.Used && field.Input != null && (!focusedOnly || field.Input.IsFocused))
                FlushInput(field);
    }

    private void FlushInput(Field field)
    {
        if (field.Binding || field.Input == null || field.InputKey != field.Row.Key) return;
        var text = field.Input.ReadText();
        if (text == field.LastInput) return;
        field.LastInput = text;
        dispatch(new(field.Row.Key, text));
    }

    private void AppendMacroToken(string token)
    {
        if (activeMacroInputKey == null) return;
        var field = fields.GetValueOrDefault("editor:" + NativeFormKind.Multiline);
        if (field == null || field.Input == null || field.InputKey != activeMacroInputKey) return;
        var next = field.Input.ReadText() + token;
        field.Binding = true;
        field.Input.String = next;
        field.LastInput = next;
        field.Binding = false;
        dispatch(new(activeMacroInputKey, next));
    }

    private static TextNode Text(NodeBase parent, uint size = 12) => NativeUiStyle.Label(parent, "", size);

    private static TextButtonNode Button(NodeBase parent, ButtonTextureType type = ButtonTextureType.ButtonA, uint fontSize = 12, float height = 26) =>
        NativeUiStyle.Button(parent, "", () => { }, type, fontSize, height);

    private static void Place(NodeBase node, float x, float y, float width, float height = 26) =>
        NativeUiStyle.Place(node, x, y, width, height);

    private static float ButtonWidth(string label, float min = 76)
    {
        var width = 34f;
        foreach (var rune in label.EnumerateRunes()) width += rune.Value < 128 ? 7.5f : 13.5f;
        return Math.Clamp(width, min, 210);
    }

    private NativeUiStyle.NativeSectionHeader AcquireSection()
    {
        if (usedSections >= sectionPool.Count)
            sectionPool.Add(new NativeUiStyle.NativeSectionHeader(backgroundLayer!));
        var sec = sectionPool[usedSections++];
        sec.IsVisible = true;
        return sec;
    }

    private NativeUiStyle.NativeListFrame AcquireFrame()
    {
        if (usedFrames >= framePool.Count)
            framePool.Add(new NativeUiStyle.NativeListFrame(backgroundLayer!));
        var frame = framePool[usedFrames++];
        frame.IsVisible = true;
        return frame;
    }

    private void BeginDecorations()
    {
        usedSections = 0;
        usedFrames = 0;
    }

    private void FinishDecorations()
    {
        for (int i = usedSections; i < sectionPool.Count; i++) sectionPool[i].IsVisible = false;
        for (int i = usedFrames; i < framePool.Count; i++) framePool[i].IsVisible = false;
    }

    protected override unsafe void OnSetup(AtkUnitBase* addon, Span<AtkValue> values)
    {
        base.OnSetup(addon, values);
        fields.Clear(); toolbarButtons.Clear(); toolbarTabs.Clear(); footerButtons.Clear();
        dragTargets.Clear(); menuButtons.Clear(); sectionPool.Clear(); framePool.Clear();
        versionQuickButtons.Clear(); macroChipButtons.Clear();

        body = new ResNode(); body.AttachNode(this);
        toolbarRule = NativeUiStyle.Divider(body);
        scroll = new NativeScrollViewport { AutoHideScrollBar = true, ScrollSpeed = 32 }; scroll.AttachNode(body);

        // Two-layer structure inside scroll content: frames/headers always render behind interactive controls.
        backgroundLayer = new ResNode(); backgroundLayer.AttachNode(scroll.ContentNode);
        contentLayer = new ResNode(); contentLayer.AttachNode(scroll.ContentNode);

        // Reusable inline helper buttons/labels for specialized layouts (finder dual columns, recording, macro chips).
        leftColTitle = NativeUiStyle.Label(backgroundLayer, "", 12);
        rightColTitle = NativeUiStyle.Label(backgroundLayer, "", 12);
        leftRefreshBtn = Button(contentLayer, ButtonTextureType.ButtonB, 11, 20);
        leftClearBtn = Button(contentLayer, ButtonTextureType.ButtonB, 11, 20);
        rightCurBtn = Button(contentLayer, ButtonTextureType.ButtonA, 11, 20);
        rightAllBtn = Button(contentLayer, ButtonTextureType.ButtonA, 11, 20);
        rightClearBtn = Button(contentLayer, ButtonTextureType.ButtonB, 11, 20);
        recordLocalBtn = Button(contentLayer, ButtonTextureType.ButtonB, 11, 22);
        recordClearBtn = Button(contentLayer, ButtonTextureType.ButtonB, 11, 22);
        finderHelpBtn = Button(contentLayer, ButtonTextureType.ButtonB, 11, 20);

        foreach (var v in RecordingVersionNumbers)
        {
            var version = v;
            var btn = NativeUiStyle.Button(contentLayer, $"{v}.0", () => Send("record-version", version.ToString()),
                ButtonTextureType.ButtonB, fontSize: 12, height: 24);
            btn.TextTooltip = $"录制 {v}.0 版本（{v}A）";
            versionQuickButtons.Add(btn);
        }
        foreach (var (label, token) in MacroChips)
        {
            var t = token;
            var btn = NativeUiStyle.Button(contentLayer, label, () => AppendMacroToken(t),
                ButtonTextureType.ButtonB, fontSize: 10, height: 20);
            btn.TextTooltip = $"插入 {t} 到宏正文末尾";
            macroChipButtons.Add(btn);
        }

        footerRule = NativeUiStyle.Divider(body);
        status = Text(body, 12); status.AddTextFlags(TextFlags.MultiLine);
        primaryAction = Button(body);

        resize = new TextureButtonNode
        {
            Size = new(18), TexturePath = "ui/uld/ChatLog.tex",
            TextureCoordinates = new(32, 34), TextureSize = new(18), TextTooltip = "拖动调整窗口大小"
        };
        resize.ImageNode.ImageNodeFlags = ImageNodeFlags.FlipV;
        resize.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
        {
            if (data != null && data->MouseData.ButtonId == 0) BeginPointer(resize, "", new(data->MouseData.PosX, data->MouseData.PosY), true);
        });
        resize.AttachNode(this);

        cue = new ColorImageNode { IsVisible = false }; cue.AttachNode(this);
        AddCloseLockButton();
        AddTitleConfigButton("展开或收起高级选项", () => Send("settings"));
        AddTitleSmallButton("原版", "切换回 ImGui 原版窗口", () => Send("legacy"));
        setup = true; Layout();
    }

    private Field Create(NativeFormRow row, string poolKey)
    {
        var field = new Field { Root = new ResNode(), Label = null!, Row = row };
        field.Root.AttachNode(contentLayer!); field.Label = Text(field.Root, 12);
        if (row.WrapLabel)
            field.Label.TextFlags = (field.Label.TextFlags & ~TextFlags.Ellipsis) | TextFlags.MultiLine | TextFlags.WordWrap;
        switch (row.Kind)
        {
            case NativeFormKind.Check:
                field.Check = new CheckboxNode { DisableAutoResize = true }; field.Check.Label.FontSize = 12;
                field.Check.AttachNode(field.Root);
                field.Check.OnClick = value => { if (!field.Binding) Send(field.Row.Key, value.ToString()); };
                unsafe { field.Check.AddLinkedEvent(scroll!.ScrollBarNode, 5, AtkEventType.MouseWheel); }
                break;
            case NativeFormKind.Number:
                field.Number = new NumericInputNode(); field.Number.AttachNode(field.Root);
                field.Number.OnValueUpdate = value => { if (!field.Binding) Send(field.Row.Key, value.ToString(CultureInfo.InvariantCulture)); }; break;
            case NativeFormKind.Choice:
                field.Choice = new StringDropDownNode { MaxListOptions = 8 }; field.Choice.AttachNode(field.Root);
                field.Choice.OnOptionSelected = selected =>
                {
                    if (field.Binding) return;
                    var index = field.Choice.Options.IndexOf(selected);
                    if (index >= 0 && index < (field.Row.Choices?.Count ?? 0)) Send(field.Row.Key, field.Row.Choices![index].Id);
                }; break;
            case NativeFormKind.Input:
            case NativeFormKind.Multiline:
                var multiline = row.Kind == NativeFormKind.Multiline;
                field.Input = new FormInput(multiline)
                {
                    MaxCharacters = multiline ? 6000 : 180, MaxBytes = multiline ? 24000u : 720u,
                    MaxLines = multiline ? (byte)255 : (byte)1, ShowLimitText = false, AutoSelectAll = false
                };
                field.Input.CurrentTextNode.FontSize = 12; field.Input.AttachNode(field.Root);
                field.Input.OnInputReceived = _ => FlushInput(field);
                field.Input.OnUnfocused = () => FlushInput(field);
                unsafe
                {
                    field.Input.CollisionNode.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
                    {
                        if (data != null && data->MouseData.ButtonId == 0) field.Input.Focus(InternalAddon);
                    });
                }
                break;
            case NativeFormKind.CheckList:
                field.List = new NativeScrollViewport { AutoHideScrollBar = true, ScrollSpeed = 30 }; field.List.AttachNode(field.Root); break;
            case NativeFormKind.Collection:
                field.DropZone = new NativeTrainText { IsEnabled = false }; field.DropZone.AttachNode(field.Root); break;
        }
        fields.Add(poolKey, field); return field;
    }

    private Field AcquireField(NativeFormRow row)
    {
        var poolKey = row.Kind is NativeFormKind.Input or NativeFormKind.Multiline ? "editor:" + row.Kind : row.Key;
        var field = fields.GetValueOrDefault(poolKey) ?? Create(row, poolKey);
        if (field.Row.Key != row.Key) field.Input?.ClearFocus();
        field.Row = row;
        field.Used = true;
        field.Root.IsVisible = true;
        return field;
    }

    private void BindChoice(Field field, float x, float y, float width, bool showLabel)
    {
        var row = field.Row;
        var choices = row.Choices ?? Array.Empty<NativeFormChoice>();
        field.Binding = true;
        field.Label.IsVisible = showLabel && row.Label.Length > 0;
        if (field.Label.IsVisible)
        {
            field.Label.String = row.Label;
            field.Label.TextColor = NativeUiStyle.TextColor();
            Place(field.Label, 2, 2, 74, 22);
            Place(field.Choice!, 80, 0, MathF.Max(60, width - 80), 24);
        }
        else
        {
            Place(field.Choice!, 0, 0, width, 24);
        }
        var options = field.Choice!.Options;
        var labelsChanged = options.Count != choices.Count;
        var selected = -1;
        for (int i = 0; i < choices.Count; i++)
        {
            if (!labelsChanged && options[i] != choices[i].Label) labelsChanged = true;
            if (selected < 0 && choices[i].Id == row.Value) selected = i;
        }
        if (labelsChanged) field.Choice.Options = choices.Select(c => c.Label).ToList();
        if (selected >= 0 && field.Choice.SelectedIndex != selected) field.Choice.SelectedIndex = selected;
        field.Choice.IsEnabled = row.Enabled;
        field.Choice.Alpha = row.Enabled ? 1f : 0.50f;
        field.Root.Position = new(x, y);
        field.Root.Size = new(width, 24);
        field.Binding = false;
    }

    private float RenderCheckListFramed(Field field, float x, float y, float width, float boxHeight, int columns)
    {
        var row = field.Row;
        var choices = row.Choices ?? Array.Empty<NativeFormChoice>();
        field.Binding = true;
        field.Label.IsVisible = false;
        var frame = AcquireFrame();
        frame.Arrange(x, y, width, boxHeight);

        field.Root.Position = new(x + 2, y + 2);
        field.Root.Size = new(width - 4, boxHeight - 4);
        var innerW = width - 4;
        var innerH = boxHeight - 4;
        Place(field.List!, 0, 0, innerW, innerH);

        while (field.Checks.Count < choices.Count)
        {
            var check = new CheckboxNode { DisableAutoResize = true }; check.Label.FontSize = 12;
            check.AttachNode(field.List!.ContentNode); field.Checks.Add(check);
            unsafe { check.AddLinkedEvent(field.List.ScrollBarNode, 5, AtkEventType.MouseWheel); }
        }
        const float rowStep = 26f;
        var contentW = innerW - 12;
        var colW = contentW / columns;
        for (int i = 0; i < field.Checks.Count; i++)
        {
            var check = field.Checks[i];
            check.IsVisible = i < choices.Count;
            if (i >= choices.Count) continue;
            var choice = choices[i];
            Place(check, (i % columns) * colW + 4, (i / columns) * rowStep + 3, MathF.Max(40, colW - 8), 22);
            check.String = choice.Label;
            check.IsEnabled = row.Enabled && choice.Enabled;
            check.Alpha = check.IsEnabled ? 1f : 0.50f;
            check.IsChecked = choice.Selected;
            check.TextTooltip = choice.Tooltip.Length == 0 ? choice.Label : choice.Tooltip;
            check.OnClick = _ => { if (!field.Binding) Send(field.Row.Key, choice.Id); };
        }
        var totalRows = (choices.Count + columns - 1) / columns;
        field.List!.ContentNode.Size = new(contentW, MathF.Max(innerH, totalRows * rowStep + 6));
        field.List.RecalculateSizes();
        field.Binding = false;
        return boxHeight;
    }

    private float RenderGeneric(Field field, float x, float y, float width, bool framedCheck = false)
    {
        var row = field.Row; var choices = row.Choices ?? Array.Empty<NativeFormChoice>();
        field.Binding = true;
        field.Root.Position = new(x, y);
        field.Label.String = row.Label; field.Label.TextTooltip = row.Tooltip.Length > 0 ? row.Tooltip : row.Label;
        field.Label.TextColor = NativeUiStyle.TextColor();
        Place(field.Label, 2, 1, width, 22);
        field.Label.IsVisible = row.Label.Length > 0 && row.Kind != NativeFormKind.Check && row.Kind != NativeFormKind.Heading;
        float height = 26;
        switch (row.Kind)
        {
            case NativeFormKind.Heading:
                field.Label.IsVisible = false;
                height = AcquireSection().Arrange(x, y, width, row.Label);
                break;
            case NativeFormKind.Label:
                var lines = row.Label.Split('\n').Length;
                height = Math.Clamp(lines * 17 + 4, 22, 68);
                if (row.WrapLabel)
                {
                    field.Label.String = row.Label;
                    height = MathF.Max(height, field.Label.GetTextDrawSize(considerScale: false).Y + 4);
                }
                else field.Label.AddTextFlags(TextFlags.MultiLine);
                field.Label.TextColor = row.Key.EndsWith("-error") ? NativeUiStyle.Semantic(false) : NativeUiStyle.Muted();
                Place(field.Label, 2, 0, width, height);
                break;
            case NativeFormKind.Check:
                height = framedCheck ? 24 : 25;
                Place(field.Check!, framedCheck ? 6 : 2, 1, width - (framedCheck ? 12 : 4), 22);
                field.Check!.String = row.Label;
                field.Check.IsEnabled = row.Enabled;
                field.Check.Alpha = row.Enabled ? 1f : 0.50f;
                field.Check.TextTooltip = row.Tooltip;
                field.Check.IsChecked = row.Value == "True";
                break;
            case NativeFormKind.Number:
                Place(field.Label, 4, 2, MathF.Max(60, width - 122), 22);
                Place(field.Number!, width - 114, 0, 110, 26);
                field.Number!.Min = row.Min; field.Number.Max = row.Max;
                field.Number.IsEnabled = row.Enabled; field.Number.Alpha = row.Enabled ? 1f : 0.50f;
                if (int.TryParse(row.Value, out var number) && field.Number.Value != number) field.Number.Value = number;
                break;
            case NativeFormKind.Choice:
                BindChoice(field, x, y, width, showLabel: true);
                return 24;
            case NativeFormKind.Input:
            case NativeFormKind.Multiline:
                var multi = row.Kind == NativeFormKind.Multiline;
                Place(field.Label, 2, 1, multi ? width : 74, multi ? 18 : 24);
                Place(field.Input!, multi ? 0 : 80, multi ? 20 : 0, multi ? width : MathF.Max(60, width - 80), multi ? 106 : 25);
                if (field.InputKey != row.Key)
                {
                    field.Input!.String = row.Value;
                    field.InputKey = row.Key;
                    field.LastInput = field.Input.ReadText();
                }
                field.Input!.IsEnabled = row.Enabled; field.Input.TextTooltip = row.Tooltip;
                height = multi ? 128 : 26;
                break;
            case NativeFormKind.CheckList:
                var cols = width >= 400 ? 2 : 1;
                var listH = Math.Clamp((choices.Count + cols - 1) / cols * 26 + 10, 66, 166);
                if (row.Label.Length > 0)
                {
                    field.Label.IsVisible = false;
                    var secH = AcquireSection().Arrange(x, y, width, row.Label);
                    RenderCheckListFramed(field, x, y + secH + 2, width, listH, cols);
                    return secH + 2 + listH;
                }
                return RenderCheckListFramed(field, x, y, width, listH, cols);
            case NativeFormKind.Pages:
                field.Label.IsVisible = false;
                while (field.Tabs.Count < choices.Count)
                {
                    var tab = NativeUiStyle.Tab(field.Root, "", () => { });
                    field.Tabs.Add(tab);
                }
                while (field.Buttons.Count < 1)
                    field.Buttons.Add(Button(field.Root, ButtonTextureType.ButtonB, 12, 23));
                float tx = 0, ty = 0;
                for (int i = 0; i < field.Tabs.Count; i++)
                {
                    var tab = field.Tabs[i]; tab.IsVisible = i < choices.Count;
                    if (i >= choices.Count) continue;
                    var choice = choices[i];
                    var w = Math.Min(ButtonWidth(choice.Label, 64), width - 34);
                    if (tx > 0 && tx + w > width - 32) { tx = 0; ty += 26; }
                    Place(tab, tx, ty, w, 24);
                    tab.String = choice.Label;
                    NativeUiStyle.StyleTab(tab, choice.Selected);
                    tab.TextTooltip = choice.Tooltip;
                    tab.OnClick = () => Send("pages", choice.Id);
                    dragTargets.Add((tab, choice.Id, false));
                    unsafe
                    {
                        tab.RemoveEvent(AtkEventType.MouseDown);
                        tab.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
                        {
                            if (data == null) return;
                            var mouse = new Vector2(data->MouseData.PosX, data->MouseData.PosY);
                            if (data->MouseData.ButtonId == 1) OpenMenu(mouse, choice.Id, false);
                            else if (data->MouseData.ButtonId == 0) BeginPointer(tab, choice.Id, mouse, false);
                        });
                    }
                    tx += w + 3;
                }
                var addBtn = field.Buttons[0];
                const float addW = 62f;
                if (tx > 0 && tx + addW > width) { tx = 0; ty += 26; }
                Place(addBtn, tx, ty + 1, addW, 22);
                addBtn.String = "+ 新增"; addBtn.TextTooltip = "新增自定义宏";
                NativeUiStyle.StyleButton(addBtn, enabled: true);
                addBtn.OnClick = () => Send("add", "+");
                for (int i = 1; i < field.Buttons.Count; i++) field.Buttons[i].IsVisible = false;
                height = ty + 26;
                break;
            case NativeFormKind.Collection:
            case NativeFormKind.Buttons:
                var isCollection = row.Kind == NativeFormKind.Collection;
                while (field.Buttons.Count < choices.Count)
                {
                    var index = field.Buttons.Count;
                    var action = Button(field.Root, isCollection ? ButtonTextureType.ButtonA : ButtonTextureType.ButtonB, 12, isCollection ? 24 : 23);
                    field.Buttons.Add(action);
                    if (row.Key == "trigger-actions")
                    {
                        unsafe
                        {
                            action.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
                            {
                                var bound = field.Row.Choices;
                                field.PressedTrigger = data != null && data->MouseData.ButtonId == 0 &&
                                    bound != null && index < bound.Count && bound[index].Enabled ? bound[index].Id : null;
                            });
                        }
                    }
                }
                float topY = 0;
                if (isCollection)
                {
                    field.Label.IsVisible = false;
                    topY = AcquireSection().Arrange(x, y, width, "宏集合（点击发送 · 拖动排序）", "");
                    topY += 3;
                }
                else if (row.Label.Length > 0) topY = 22;

                var pad = isCollection ? 6f : 0f;
                var colsCount = isCollection ? Math.Max(2, Math.Min(3, (int)((width - pad * 2) / 118))) : 1;
                var cellW = isCollection ? MathF.Floor((width - pad * 2 - (colsCount - 1) * 5) / colsCount) : 0f;
                float bx = pad, by = topY + pad;
                for (int i = 0; i < field.Buttons.Count; i++)
                {
                    var button = field.Buttons[i]; button.IsVisible = i < choices.Count; if (i >= choices.Count) continue;
                    var choice = choices[i];
                    var w = isCollection ? cellW : Math.Min(ButtonWidth(choice.Label, 72), width);
                    if (!isCollection && bx > 0 && bx + w > width) { bx = 0; by += 27; }
                    if (isCollection && i > 0 && i % colsCount == 0) { bx = pad; by += 28; }
                    Place(button, bx, by, w, isCollection ? 24 : 23);
                    button.String = choice.Label;
                    var isPrimary = row.Key == "save-row" && choice.Id == "save";
                    NativeUiStyle.StyleButton(button, enabled: row.Enabled && choice.Enabled, active: choice.Selected, primary: isPrimary);
                    button.TextTooltip = choice.Tooltip;
                    if (row.Key == "trigger-actions")
                    {
                        button.OnClick = () =>
                        {
                            var pressed = field.PressedTrigger;
                            field.PressedTrigger = null;
                            if (choice.Id == pressed && choice.Enabled) Send(choice.Id);
                        };
                    }
                    else button.OnClick = () => Send(isCollection ? "send" : choice.Id, choice.Id);
                    if (isCollection)
                    {
                        dragTargets.Add((button, choice.Id, true));
                        unsafe
                        {
                            button.RemoveEvent(AtkEventType.MouseDown);
                            button.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
                            {
                                if (data == null) return;
                                var mouse = new Vector2(data->MouseData.PosX, data->MouseData.PosY);
                                if (data->MouseData.ButtonId == 1) OpenMenu(mouse, choice.Id, true);
                                else if (data->MouseData.ButtonId == 0) BeginPointer(button, choice.Id, mouse, false);
                            });
                        }
                    }
                    bx += w + 5;
                }
                var boxH = (choices.Count > 0 ? by - topY + (isCollection ? 24 : 23) + pad : 24) + (isCollection ? 24 : 0);
                if (isCollection)
                {
                    AcquireFrame().Arrange(x, y + topY, width, boxH);
                    if (field.DropZone != null)
                    {
                        var dropY = topY + boxH - 22;
                        Place(field.DropZone, 6, dropY, MathF.Max(80, width - 12), 20);
                        field.DropZone.String = "+ 拖入下方宏标签到此处";
                        field.DropZone.LabelNode.FontSize = 11;
                        field.DropZone.LabelNode.AlignmentType = AlignmentType.Center;
                        field.DropZone.Paint(NativeUiStyle.Muted(), NativeUiStyle.Accent());
                    }
                }
                height = topY + boxH;
                break;
        }
        field.Root.Size = new(width, MathF.Max(24, height));
        field.Binding = false;
        return MathF.Max(24, height);
    }

    private void HideHelperNodes()
    {
        leftColTitle!.IsVisible = rightColTitle!.IsVisible = false;
        leftRefreshBtn!.IsVisible = leftClearBtn!.IsVisible = false;
        rightCurBtn!.IsVisible = rightAllBtn!.IsVisible = rightClearBtn!.IsVisible = false;
        recordLocalBtn!.IsVisible = recordClearBtn!.IsVisible = false;
        finderHelpBtn!.IsVisible = false;
        foreach (var b in versionQuickButtons) b.IsVisible = false;
        foreach (var b in macroChipButtons) b.IsVisible = false;
        foreach (var b in toolbarButtons) b.IsVisible = false;
        foreach (var t in toolbarTabs) t.IsVisible = false;
        foreach (var b in footerButtons) b.IsVisible = false;
        toolbarRule!.IsVisible = false;
    }

    private void PlaceFooterActionButtons(IReadOnlyList<NativeFormChoice> actions, float width, float footerY, out float reservedRight)
    {
        while (footerButtons.Count < actions.Count) footerButtons.Add(Button(body!));
        reservedRight = 0;
        if (actions.Count == 0) return;

        var rightX = width - 20; // leave space for resize corner grip
        for (int i = actions.Count - 1; i >= 0; i--)
        {
            var act = actions[i];
            var btn = footerButtons[i];
            var w = Math.Clamp(ButtonWidth(act.Label, 72), 68, 128);
            rightX -= w;
            Place(btn, rightX, footerY + 2, w, 25);
            btn.String = act.Label;
            btn.TextTooltip = act.Tooltip;
            var primary = act.Id is "start" or "record-start" or "save" or "stop" or "stop-quick-patrol";
            NativeUiStyle.StyleButton(btn, enabled: act.Enabled, active: act.Selected, primary: primary);
            var id = act.Id;
            btn.OnClick = () => Send(id);
            rightX -= 6;
        }
        reservedRight = width - rightX;
    }

    private unsafe void Layout()
    {
        if (!setup || scroll == null || body == null) return;
        HideHelperNodes();
        BeginDecorations();
        activeMacroInputKey = null;

        var rowsByKey = snapshot.Rows.ToDictionary(r => r.Key);
        var isRecording = rowsByKey.ContainsKey("record-version");
        var isFinder = !isRecording && rowsByKey.ContainsKey("mode");
        if (isRecording || isFinder)
        {
            if (lastRecordingMode == null)
            {
                if (isRecording)
                {
                    savedFinderSize = Size;
                    Size = savedRecordingSize;
                }
                else savedFinderSize = Size;
            }
            else if (lastRecordingMode != isRecording)
            {
                if (isRecording)
                {
                    savedFinderSize = Size;
                    Size = savedRecordingSize;
                }
                else
                {
                    savedRecordingSize = Size;
                    Size = savedFinderSize;
                }
            }
            lastRecordingMode = isRecording;
        }
        var isMacro = !isRecording && !isFinder && rowsByKey.ContainsKey("collection");
        var isSettings = !isRecording && !isFinder && !isMacro && snapshot.Rows.Any(r => r.Kind == NativeFormKind.Heading);

        // Configure window title, subtitle & header chrome per mode
        if (WindowNode is WindowNode win)
        {
            var wantedTitle = isRecording ? "开始录制 A 车" : isFinder ? "A 怪找怪" : isMacro ? "功能窗口" : defaultTitle;
            if (!string.IsNullOrEmpty(wantedTitle) && win.Title != wantedTitle) win.Title = wantedTitle;
        }
        if (isRecording)
        {
            var worldCount = rowsByKey.GetValueOrDefault("record-world")?.Choices?.Count(c => c.Selected) ?? 0;
            SetWindowSubtitle(worldCount > 0 ? $"已选 {worldCount} 服 · 仅录制不自动移动" : "仅录制所选服与版本 · 不自动移动");
            SetTitleConfigVisible(false);
            SetTitleSmallButtonVisible(false);
        }
        else if (isFinder)
        {
            var multi = rowsByKey.GetValueOrDefault("multi")?.Value == "True";
            var worldCount = multi ? (rowsByKey.GetValueOrDefault("world")?.Choices?.Count(c => c.Selected) ?? 0) : 1;
            var mapCount = rowsByKey.GetValueOrDefault("map")?.Choices?.Count(c => c.Selected) ?? 0;
            SetWindowSubtitle(multi ? $"{worldCount} 服 · 已选 {mapCount} 张图" : $"当前服 · 已选 {mapCount} 张图");
            var settingsOpen = snapshot.Toolbar.FirstOrDefault(t => t.Id == "settings")?.Selected == true;
            SetTitleConfigVisible(true, settingsOpen ? "收起高级选项" : "展开高级选项");
            SetTitleSmallButtonVisible(false);
        }
        else if (isMacro)
        {
            var src = rowsByKey.GetValueOrDefault("source")?.Value == "S" ? "S 车" : "A 车";
            SetWindowSubtitle($"发送来源：{src}");
            SetTitleConfigVisible(false);
            SetTitleSmallButtonVisible(snapshot.Toolbar.Any(t => t.Id == "legacy"));
        }
        else if (isSettings)
        {
            SetWindowSubtitle("立即生效并保存");
            SetTitleConfigVisible(false);
            SetTitleSmallButtonVisible(false);
        }
        else
        {
            SetWindowSubtitle("");
            SetTitleConfigVisible(false);
            SetTitleSmallButtonVisible(false);
        }
        UpdateCloseLockButton();

        body.Position = ContentStartPosition;
        var width = MathF.Max(280, Size.X - ContentStartPosition.X * 2);
        var bodyHeight = MathF.Max(140, Size.Y - ContentStartPosition.Y - 10);
        body.Size = new(width, bodyHeight);

        // Top area & bottom footer actions
        float scrollTop = 0;
        var footerActions = new List<NativeFormChoice>();

        if (isFinder)
        {
            // Finder moves Pause/Resume, Patrol & Start/Stop to classic bottom-right dialog position; Settings lives in title-bar gear!
            if (rowsByKey.TryGetValue("run-control", out var runCtl) && runCtl.Choices is { Count: > 0 })
                footerActions.Add(runCtl.Choices[0]);
            var patrolBtn = snapshot.Toolbar.FirstOrDefault(t => t.Id is "quick-patrol" or "stop-quick-patrol");
            var mainBtn = snapshot.Toolbar.FirstOrDefault(t => t.Id is "start" or "stop");
            if (patrolBtn != null) footerActions.Add(patrolBtn);
            if (mainBtn != null) footerActions.Add(mainBtn);
        }
        else if (isRecording)
        {
            var cancelBtn = snapshot.Toolbar.FirstOrDefault(t => t.Id == "record-cancel");
            var startBtn = snapshot.Toolbar.FirstOrDefault(t => t.Id == "record-start");
            if (cancelBtn != null) footerActions.Add(cancelBtn);
            if (startBtn != null) footerActions.Add(startBtn);
        }
        else if (isMacro)
        {
            // Render macro tool strip as native TabButtonA tabs (+ Cancel button when sending)
            var tabEntries = new List<(string Id, string Label, bool Selected, string Tooltip, bool Enabled)>();
            var cancelEntry = snapshot.Toolbar.FirstOrDefault(t => t.Id == "cancel");
            float tx = 0;
            if (cancelEntry != null)
            {
                while (toolbarButtons.Count < 1) toolbarButtons.Add(Button(body, ButtonTextureType.ButtonB, 11, 22));
                var cb = toolbarButtons[0];
                Place(cb, 0, 1, 74, 22);
                cb.String = cancelEntry.Label; cb.TextTooltip = cancelEntry.Tooltip;
                NativeUiStyle.StyleButton(cb, enabled: true, primary: true);
                cb.OnClick = () => Send(cancelEntry.Id);
                tx = 79;
            }
            tabEntries.Add(("", "自定义宏", true, "当前自定义宏编辑页", true));
            foreach (var t in snapshot.Toolbar)
            {
                if (t.Id is "legacy" or "cancel") continue;
                tabEntries.Add((t.Id, t.Label, t.Selected, t.Tooltip, t.Enabled));
            }
            while (toolbarTabs.Count < tabEntries.Count) toolbarTabs.Add(NativeUiStyle.Tab(body, "", () => { }));
            float ty = 0;
            for (int i = 0; i < tabEntries.Count; i++)
            {
                var entry = tabEntries[i];
                var tab = toolbarTabs[i];
                var w = Math.Clamp(ButtonWidth(entry.Label, 64), 62, MathF.Min(110, width));
                if (tx > 0 && tx + w > width) { tx = 0; ty += 26; }
                Place(tab, tx, ty, w, 24);
                tab.String = entry.Label;
                tab.TextTooltip = entry.Tooltip;
                NativeUiStyle.StyleTab(tab, entry.Selected);
                var id = entry.Id;
                tab.OnClick = () => { if (id.Length > 0) Send(id); };
                tx += w + 3;
            }
            Place(toolbarRule!, 0, ty + 23, width, 4);
            scrollTop = ty + 30;
        }
        else if (isSettings)
        {
            footerActions.Add(new("close", "关闭"));
        }
        else if (snapshot.Toolbar.Count > 0)
        {
            while (toolbarButtons.Count < snapshot.Toolbar.Count) toolbarButtons.Add(Button(body));
            float tx = 0, ty = 0;
            for (int i = 0; i < snapshot.Toolbar.Count; i++)
            {
                var btn = toolbarButtons[i];
                var entry = snapshot.Toolbar[i];
                var w = ButtonWidth(entry.Label);
                if (tx > 0 && tx + w > width) { tx = 0; ty += 30; }
                Place(btn, tx, ty, w, 25);
                btn.String = entry.Label; btn.TextTooltip = entry.Tooltip;
                NativeUiStyle.StyleButton(btn, enabled: entry.Enabled, active: entry.Selected);
                var id = entry.Id;
                btn.OnClick = () => Send(id);
                tx += w + 4;
            }
            scrollTop = ty + 32;
        }

        const float footerH = 34f;
        var viewportH = MathF.Max(50, bodyHeight - scrollTop - footerH - 4);
        Place(scroll, 0, scrollTop, width, viewportH);

        FlushInputs();
        foreach (var field in fields.Values) field.Used = false;
        dragTargets.Clear();

        var contentW = width - 14;
        FormInput? focusInput = null;
        float focusRowY = 0;
        float y = 0;

        if (isFinder)
            y = LayoutFinderContent(rowsByKey, contentW);
        else if (isRecording)
            y = LayoutRecordingContent(rowsByKey, contentW);
        else if (isMacro)
            y = LayoutMacroContent(contentW, ref focusInput, ref focusRowY);
        else if (isSettings)
            y = LayoutSettingsContent(contentW);
        else
            y = LayoutDefaultContent(contentW, ref focusInput, ref focusRowY);

        foreach (var field in fields.Values.Where(f => !f.Used))
        {
            field.Input?.ClearFocus();
            field.Root.IsVisible = false;
        }
        var totalContentH = MathF.Max(viewportH, y + 4);
        scroll.ContentNode.Size = new(contentW, totalContentH);
        backgroundLayer!.Size = contentLayer!.Size = scroll.ContentNode.Size;
        scroll.RecalculateSizes();

        if (focusInput != null)
        {
            scroll.ScrollBarNode.ScrollPosition = Math.Clamp((int)focusRowY, 0, scroll.ScrollBarNode.ScrollMaxPosition);
            focusInput.Focus(InternalAddon);
            focusInputKey = null;
        }

        // Bottom rule + left status + right action buttons
        var footRuleY = scrollTop + viewportH + 2;
        Place(footerRule!, 0, footRuleY, width, 4);
        var footerY = footRuleY + 5;

        float rightReserved = 20f;
        if (footerActions.Count > 0)
            PlaceFooterActionButtons(footerActions, width, footerY, out rightReserved);

        float statusX = 2;
        primaryAction!.IsVisible = snapshot.PrimaryAction != null;
        if (snapshot.PrimaryAction is { } action)
        {
            var actionW = Math.Min(ButtonWidth(action.Label), width - rightReserved - 16);
            Place(primaryAction, 0, footerY + 2, actionW, 25);
            primaryAction.String = action.Label;
            NativeUiStyle.StyleButton(primaryAction, enabled: action.Enabled, primary: action.Enabled);
            primaryAction.OnClick = () => Send(action.Id);
            statusX = actionW + 8;
        }

        Place(status!, statusX, footerY + 4, MathF.Max(48, width - statusX - rightReserved - 6), 24);
        status!.String = snapshot.Status;
        status.TextTooltip = snapshot.Status;
        status.TextColor = NativeUiStyle.Muted();

        resize!.Position = Size - new Vector2(22, 22);
        lastSize = Size;
        lastLaidOutSnapshot = snapshot;
        menuFrame?.RefreshTheme();
        FinishDecorations();
    }

    private float LayoutFinderContent(Dictionary<string, NativeFormRow> byKey, float width)
    {
        float y = 0;
        var consumed = new HashSet<string>();

        if (byKey.TryGetValue("quick-patrol-help", out var qpHelp))
        {
            consumed.Add(qpHelp.Key);
            y += RenderGeneric(AcquireField(qpHelp), 0, y, width) + 4;
        }

        // Top section: Route & World Travel (user's Image 2)
        var modeRow = byKey.GetValueOrDefault("mode");
        var drMode = modeRow?.Value == "dr";
        y += AcquireSection().Arrange(0, y, width, "寻路与跨服", drMode ? "自动飞行 · 安全离地 · 拉怪暂停" : "点位巡航配置") + 4;

        if (modeRow != null)
        {
            consumed.Add(modeRow.Key);
            BindChoice(AcquireField(modeRow), 0, y, width, showLabel: true);
            y += 28;
        }

        var multiRow = byKey.GetValueOrDefault("multi");
        var multiOn = multiRow?.Value == "True";
        if (multiOn && byKey.TryGetValue("travel-provider", out var travelRow))
        {
            consumed.Add(travelRow.Key);
            BindChoice(AcquireField(travelRow), 0, y, width, showLabel: true);
            y += 28;
        }
        if (multiRow != null)
        {
            consumed.Add(multiRow.Key);
            var hasHelp = multiOn && byKey.ContainsKey("world-actions");
            var checkW = hasHelp ? MathF.Max(140, width - 78) : width;
            RenderGeneric(AcquireField(multiRow), 0, y, checkW);
            if (hasHelp)
            {
                Place(finderHelpBtn!, width - 72, y + 2, 72, 20);
                finderHelpBtn!.String = "下载说明";
                finderHelpBtn.TextTooltip = byKey.GetValueOrDefault("world-info")?.Label ?? "查看跨服插件下载说明";
                NativeUiStyle.StyleButton(finderHelpBtn, enabled: multiRow.Enabled);
                finderHelpBtn.OnClick = () => Send("travel-help");
            }
            y += 26;
        }
        if (byKey.TryGetValue("run-control", out var runCtlRow)) consumed.Add(runCtlRow.Key);
        if (byKey.TryGetValue("world-info", out var infoRow)) consumed.Add(infoRow.Key);
        if (byKey.TryGetValue("world-actions", out var worldActs)) consumed.Add(worldActs.Key);
        if (byKey.TryGetValue("map-actions", out var mapActs)) consumed.Add(mapActs.Key);
        if (byKey.TryGetValue("world-error", out var worldErr))
        {
            consumed.Add(worldErr.Key);
            y += RenderGeneric(AcquireField(worldErr), 0, y, width) + 2;
        }

        // Middle section: User's Image 1 — side-by-side Server (left) + Map (right) when wide enough!
        var hasWorld = multiOn && byKey.TryGetValue("dc", out var dcRow) && byKey.TryGetValue("world", out var worldRow);
        var versionRow = byKey.GetValueOrDefault("version");
        var mapRow = byKey.GetValueOrDefault("map");
        var patrolSummary = byKey.GetValueOrDefault("patrol-summary");
        var dualColumn = hasWorld && width >= 400;
        var enabledAll = modeRow?.Enabled ?? true;

        if (dualColumn)
        {
            var gap = 10f;
            var colW = MathF.Floor((width - gap) / 2f);
            var rightX = colW + gap;
            var worldSelected = byKey["world"].Choices?.Count(c => c.Selected) ?? 0;
            var mapSelected = mapRow?.Choices?.Count(c => c.Selected) ?? 0;

            // Column headers + compact action buttons
            Place(leftColTitle!, 2, y + 2, MathF.Max(60, colW - 86), 18);
            leftColTitle!.String = $"① 服务器 ({worldSelected})";
            leftColTitle.TextColor = NativeUiStyle.Accent();
            Place(leftRefreshBtn!, colW - 84, y, 40, 20);
            leftRefreshBtn!.String = "刷新"; leftRefreshBtn.TextTooltip = "刷新服务器列表";
            NativeUiStyle.StyleButton(leftRefreshBtn, enabled: enabledAll);
            leftRefreshBtn.OnClick = () => Send("world-refresh");
            Place(leftClearBtn!, colW - 41, y, 40, 20);
            leftClearBtn!.String = "清空"; leftClearBtn.TextTooltip = "清空已选服务器";
            NativeUiStyle.StyleButton(leftClearBtn, enabled: enabledAll);
            leftClearBtn.OnClick = () => Send("world-clear");

            Place(rightColTitle!, rightX + 2, y + 2, MathF.Max(48, colW - 126), 18);
            rightColTitle!.String = patrolSummary != null
                ? (mapSelected > 0 ? $"② 巡逻图 ({mapSelected})" : "② 巡逻图 (全)")
                : $"② 地图 ({mapSelected})";
            rightColTitle.TextColor = NativeUiStyle.Accent();
            if (mapRow != null)
            {
                Place(rightCurBtn!, rightX + colW - 124, y, 40, 20);
                rightCurBtn!.String = "本图"; rightCurBtn.TextTooltip = "一键仅勾选当前所在地图（便于单图找 A 或单图巡逻）";
                NativeUiStyle.StyleButton(rightCurBtn, enabled: enabledAll);
                rightCurBtn.OnClick = () => Send("maps-current");
                Place(rightAllBtn!, rightX + colW - 82, y, 40, 20);
                rightAllBtn!.String = "全选"; rightAllBtn.TextTooltip = "全选当前版本地图";
                NativeUiStyle.StyleButton(rightAllBtn, enabled: enabledAll);
                rightAllBtn.OnClick = () => Send("maps-all");
                Place(rightClearBtn!, rightX + colW - 40, y, 40, 20);
                rightClearBtn!.String = "清空"; rightClearBtn.TextTooltip = "清空已选地图";
                NativeUiStyle.StyleButton(rightClearBtn, enabled: enabledAll);
                rightClearBtn.OnClick = () => Send("maps-clear");
            }
            y += 23;

            // Dropdowns aligned on one horizontal line
            consumed.Add("dc");
            BindChoice(AcquireField(byKey["dc"]), 0, y, colW, showLabel: false);
            if (versionRow != null)
            {
                consumed.Add("version");
                BindChoice(AcquireField(versionRow), rightX, y, colW, showLabel: false);
            }
            y += 28;

            // Paired ListB scroll frames
            const float boxH = 152f;
            consumed.Add("world");
            RenderCheckListFramed(AcquireField(byKey["world"]), 0, y, colW, boxH, columns: 1);

            if (mapRow != null)
            {
                consumed.Add("map");
                RenderCheckListFramed(AcquireField(mapRow), rightX, y, colW, boxH, columns: 1);
            }
            y += boxH + 6;
            if (patrolSummary != null)
            {
                consumed.Add("patrol-summary");
                y += RenderGeneric(AcquireField(patrolSummary), 0, y, width) + 4;
            }
        }
        else
        {
            // Single-column fallback (narrow window or multi-world unchecked)
            if (hasWorld)
            {
                var worldSelected = byKey["world"].Choices?.Count(c => c.Selected) ?? 0;
                y += AcquireSection().Arrange(0, y, width, $"① 服务器 ({worldSelected})") + 3;
                consumed.Add("dc");
                BindChoice(AcquireField(byKey["dc"]), 0, y, MathF.Max(100, width - 88), showLabel: false);
                Place(leftRefreshBtn!, width - 84, y + 2, 40, 20);
                leftRefreshBtn!.String = "刷新"; NativeUiStyle.StyleButton(leftRefreshBtn, enabled: enabledAll); leftRefreshBtn.OnClick = () => Send("world-refresh");
                Place(leftClearBtn!, width - 41, y + 2, 40, 20);
                leftClearBtn!.String = "清空"; NativeUiStyle.StyleButton(leftClearBtn, enabled: enabledAll); leftClearBtn.OnClick = () => Send("world-clear");
                y += 28;
                consumed.Add("world");
                var cols = width >= 380 ? 2 : 1;
                y += RenderCheckListFramed(AcquireField(byKey["world"]), 0, y, width, 118, cols) + 6;
            }
            if (versionRow != null || mapRow != null || patrolSummary != null)
            {
                var mapSelected = mapRow?.Choices?.Count(c => c.Selected) ?? 0;
                y += AcquireSection().Arrange(0, y, width, mapRow != null ? $"② 地图 ({mapSelected})" : "② 巡逻范围") + 3;
                if (versionRow != null)
                {
                    consumed.Add("version");
                    var hasBtns = mapRow != null;
                    BindChoice(AcquireField(versionRow), 0, y, hasBtns ? MathF.Max(80, width - 128) : width, showLabel: false);
                    if (hasBtns)
                    {
                        Place(rightCurBtn!, width - 124, y + 2, 40, 20);
                        rightCurBtn!.String = "本图"; rightCurBtn.TextTooltip = "一键仅勾选当前所在地图（便于单图找 A 或单图巡逻）";
                        NativeUiStyle.StyleButton(rightCurBtn, enabled: enabledAll); rightCurBtn.OnClick = () => Send("maps-current");
                        Place(rightAllBtn!, width - 82, y + 2, 40, 20);
                        rightAllBtn!.String = "全选"; NativeUiStyle.StyleButton(rightAllBtn, enabled: enabledAll); rightAllBtn.OnClick = () => Send("maps-all");
                        Place(rightClearBtn!, width - 40, y + 2, 40, 20);
                        rightClearBtn!.String = "清空"; NativeUiStyle.StyleButton(rightClearBtn, enabled: enabledAll); rightClearBtn.OnClick = () => Send("maps-clear");
                    }
                    y += 28;
                }
                if (mapRow != null)
                {
                    consumed.Add("map");
                    var cols = width >= 380 ? 2 : 1;
                    y += RenderCheckListFramed(AcquireField(mapRow), 0, y, width, 140, cols) + 6;
                }
                if (patrolSummary != null)
                {
                    consumed.Add("patrol-summary");
                    y += RenderGeneric(AcquireField(patrolSummary), 0, y, width) + 4;
                }
            }
        }

        if (byKey.TryGetValue("queue", out var queueRow))
        {
            consumed.Add(queueRow.Key);
            y += RenderGeneric(AcquireField(queueRow), 0, y, width) + 2;
        }
        if (byKey.TryGetValue("world-empty", out var emptyRow))
        {
            consumed.Add(emptyRow.Key);
            y += RenderGeneric(AcquireField(emptyRow), 0, y, width) + 2;
        }

        // Remaining rows (expanded advanced options when gear is clicked, or coverage error)
        var advancedRows = snapshot.Rows.Where(r => !consumed.Contains(r.Key) && r.Key != "coverage-error").ToList();
        if (advancedRows.Count > 0)
        {
            y += AcquireSection().Arrange(0, y + 2, width, "高级选项", "点标题栏 ⚙ 可收起") + 4;
            var boxStart = y;
            y += 5;
            foreach (var row in advancedRows)
                y += RenderGeneric(AcquireField(row), 6, y, width - 12, framedCheck: true) + 3;
            y += 4;
            AcquireFrame().Arrange(0, boxStart, width, y - boxStart);
            y += 4;
        }
        if (byKey.TryGetValue("coverage-error", out var covErr))
            y += RenderGeneric(AcquireField(covErr), 0, y, width) + 2;

        return y;
    }

    private float LayoutRecordingContent(Dictionary<string, NativeFormRow> byKey, float width)
    {
        float y = 0;
        var versionRow = byKey.GetValueOrDefault("record-version");
        int.TryParse(versionRow?.Value, out var selectedVersion);

        // ① Quick 6 version buttons (7.0 ~ 2.0)
        var verHint = selectedVersion is >= 2 and <= 7 ? $"已选：{selectedVersion}.0 ({selectedVersion}A)" : "请点选要录制的版本";
        y += AcquireSection().Arrange(0, y, width, "① 选择录制版本", verHint) + 4;
        var gap = 4f;
        var btnW = MathF.Floor((width - gap * 5) / 6f);
        for (int i = 0; i < versionQuickButtons.Count; i++)
        {
            var btn = versionQuickButtons[i];
            var v = RecordingVersionNumbers[i];
            Place(btn, i * (btnW + gap), y, btnW, 24);
            NativeUiStyle.StyleButton(btn, enabled: true, active: selectedVersion == v, primary: selectedVersion == v);
        }
        y += 30;

        // ② Server selection with DC dropdown + Local / Clear + ListB dual-column checkboxes
        var worldRow = byKey.GetValueOrDefault("record-world");
        var selectedCount = worldRow?.Choices?.Count(c => c.Selected) ?? 0;
        y += AcquireSection().Arrange(0, y, width, "② 选择录制服务器", selectedCount > 0 ? $"已选 {selectedCount} 服" : "请勾选服务器") + 4;

        var dcRow = byKey.GetValueOrDefault("record-dc");
        const float localW = 60f, clearW = 46f;
        if (dcRow != null)
            BindChoice(AcquireField(dcRow), 0, y, MathF.Max(100, width - localW - clearW - 10), showLabel: false);
        Place(recordLocalBtn!, width - localW - clearW - 4, y + 1, localW, 22);
        recordLocalBtn!.String = "仅本服"; recordLocalBtn.TextTooltip = "快速仅勾选当前所在服务器";
        NativeUiStyle.StyleButton(recordLocalBtn, enabled: true);
        recordLocalBtn.OnClick = () => Send("record-local");
        Place(recordClearBtn!, width - clearW, y + 1, clearW, 22);
        recordClearBtn!.String = "清空"; recordClearBtn.TextTooltip = "清空已选服务器";
        NativeUiStyle.StyleButton(recordClearBtn, enabled: true);
        recordClearBtn.OnClick = () => Send("record-clear");
        y += 28;

        if (worldRow != null)
        {
            var cols = width >= 340 ? 2 : 1;
            var rows = ((worldRow.Choices?.Count ?? 0) + cols - 1) / cols;
            var boxH = Math.Clamp(rows * 26 + 10, 74, 168);
            y += RenderCheckListFramed(AcquireField(worldRow), 0, y, width, boxH, cols) + 6;
        }
        if (byKey.TryGetValue("record-queue", out var queueRow))
            y += RenderGeneric(AcquireField(queueRow), 0, y, width) + 2;
        if (byKey.TryGetValue("record-error", out var errRow))
            y += RenderGeneric(AcquireField(errRow), 0, y, width) + 2;
        return y;
    }

    private float LayoutMacroContent(float width, ref FormInput? focusInput, ref float focusRowY)
    {
        float y = 0;
        var hasCustom = snapshot.Rows.Any(r => r.Kind == NativeFormKind.Pages);
        var isCopyOnly = snapshot.Rows.Any(r => r.Key == "save-row" && r.Choices?.Any(c => c.Id == "copy-text") == true);
        foreach (var row in snapshot.Rows)
        {
            if (row.Key == "pages")
                y += AcquireSection().Arrange(0, y + 2, width, "编辑自定义宏", "右键页签管理或删除") + 3;

            var field = AcquireField(row);
            if (row.Key == focusInputKey) { focusInput = field.Input; focusRowY = y; }
            y += RenderGeneric(field, 0, y, width) + 4;

            // Place quick placeholder insert chips right beneath the multiline macro body (skip on CopyOnly text pages).
            if (row.Kind == NativeFormKind.Multiline && hasCustom && !isCopyOnly)
            {
                activeMacroInputKey = row.Key;
                float cx = 0, cy = y;
                for (int i = 0; i < macroChipButtons.Count; i++)
                {
                    var chip = macroChipButtons[i];
                    var w = Math.Clamp(ButtonWidth(MacroChips[i].Label, 50) - 10, 54, 96);
                    if (cx > 0 && cx + w > width) { cx = 0; cy += 23; }
                    Place(chip, cx, cy, w, 20);
                    NativeUiStyle.StyleButton(chip, enabled: row.Enabled);
                    cx += w + 4;
                }
                y = cy + 24;
            }
        }
        return y;
    }

    private float LayoutSettingsContent(float width)
    {
        float y = 0;
        var rows = snapshot.Rows;
        int i = 0;
        while (i < rows.Count)
        {
            var row = rows[i];
            if (row.Kind == NativeFormKind.Heading)
            {
                y += AcquireSection().Arrange(0, y, width, row.Label) + 4;
                i++;
                // Group consecutive checkboxes inside one clean ListB container!
                var groupStart = i;
                while (i < rows.Count && rows[i].Kind == NativeFormKind.Check) i++;
                var count = i - groupStart;
                if (count > 0)
                {
                    var boxStart = y;
                    y += 5;
                    for (int k = groupStart; k < i; k++)
                        y += RenderGeneric(AcquireField(rows[k]), 4, y, width - 8, framedCheck: true) + 2;
                    y += 4;
                    AcquireFrame().Arrange(0, boxStart, width, y - boxStart);
                    y += 6;
                }
            }
            else
            {
                y += RenderGeneric(AcquireField(row), 0, y, width) + 4;
                i++;
            }
        }
        return y;
    }

    private float LayoutDefaultContent(float width, ref FormInput? focusInput, ref float focusRowY)
    {
        float y = 0;
        foreach (var row in snapshot.Rows)
        {
            var field = AcquireField(row);
            if (row.Key == focusInputKey) { focusInput = field.Input; focusRowY = y; }
            y += RenderGeneric(field, 0, y, width) + 4;
        }
        return y;
    }

    private unsafe void OpenMenu(Vector2 mouse, string id, bool collection)
    {
        EndPointer();
        if (menu == null)
        {
            menu = new ResNode(); menu.AttachNode(this);
            menuFrame = new NativeUiStyle.NativeListFrame(menu, popup: true);
            for (int i = 0; i < 3; i++) menuButtons.Add(Button(menu, ButtonTextureType.ButtonB, 12, 24));
        }
        var choices = new List<(string Label, string Key)> { ("编辑", "edit"), (collection ? "移出宏集合" : "加入宏集合", collection ? "unpin" : "pin") };
        if (id is not ("a" or "s")) choices.Add(("删除自定义宏", "delete"));
        var scale = InternalAddon == null ? 1 : MathF.Max(.1f, InternalAddon->Scale);
        menu.IsVisible = true; closeMenu = false; menuOpenedAt = Environment.TickCount64;
        menu.Size = new(164, choices.Count * 28 + 10);
        menu.Position = Vector2.Clamp((mouse - RootNode.ScreenPosition) / scale, new(8, 38), Vector2.Max(new(8, 38), Size - menu.Size - new Vector2(8)));
        menuFrame!.Arrange(0, 0, menu.Size.X, menu.Size.Y);
        for (int i = 0; i < menuButtons.Count; i++)
        {
            var button = menuButtons[i]; button.IsVisible = i < choices.Count; if (i >= choices.Count) continue;
            var choice = choices[i];
            Place(button, 5, 5 + i * 28, menu.Size.X - 10, 24);
            button.String = choice.Label;
            NativeUiStyle.StyleButton(button, enabled: true);
            button.OnClick = () =>
            {
                HideMenu();
                FlushInputs();
                if (choice.Key == "edit") focusInputKey = "text:" + id;
                dispatch(new(choice.Key, id));
            };
        }
        if (menuPointer != null) return;
        menuPointer = new ViewportEventListener((_, _, _, _, data) =>
        {
            if (data == null || menu == null || !menu.IsVisible || Environment.TickCount64 - menuOpenedAt < 150) return;
            if (!NativeDragGeometry.Contains(new(data->MouseData.PosX, data->MouseData.PosY), menu.ScreenPosition, menu.Size, InternalAddon == null ? 1 : InternalAddon->Scale)) closeMenu = true;
        });
        menuPointer.AddEvent(AtkEventType.MouseDown, menu);
    }

    private void HideMenu() { if (menu != null) menu.IsVisible = false; closeMenu = true; }

    private void BeginPointer(NodeBase node, string id, Vector2 mouse, bool isResize)
    {
        HideMenu(); EndPointer(); dragId = id; resizing = isResize;
        startMouse = mousePosition = mouse; startSize = Size; lastScroll = Environment.TickCount64; scrollRemainder = 0;
        unsafe { pointer = new ViewportEventListener(OnPointer); pointer.AddEvent(AtkEventType.MouseMove, node); pointer.AddEvent(AtkEventType.MouseUp, node); }
    }

    private unsafe void OnPointer(AtkEventListener* listener, AtkEventType type, int param, AtkEvent* evt, AtkEventData* data)
    {
        if (data == null || dragDone) return;
        mousePosition = new(data->MouseData.PosX, data->MouseData.PosY); var delta = mousePosition - startMouse;
        dragging |= delta.LengthSquared() >= 36;
        if (dragging) suppressClickUntil = Environment.TickCount64 + 300;
        var scale = InternalAddon == null ? 1 : MathF.Max(.1f, InternalAddon->Scale);
        if (type == AtkEventType.MouseUp) dragDone = true;
        if (resizing)
        {
            if (type == AtkEventType.MouseMove) { Size = Vector2.Clamp(startSize + delta / scale, new(380, 380), new(1600, 1600)); Layout(); }
            else if (dragDone)
            {
                if (lastRecordingMode == true) savedRecordingSize = Size;
                else { if (lastRecordingMode == false) savedFinderSize = Size; saveSize(Size); }
            }
            return;
        }
        if (!dragging || scroll == null) return;
        cue!.IsVisible = false;
        if (!NativeDragGeometry.Contains(mousePosition, scroll.ScreenPosition, scroll.Size, scale)) return;
        foreach (var (node, id, collection) in dragTargets.Where(t => t.Collection))
        {
            if (!NativeDragGeometry.Contains(mousePosition, node.ScreenPosition, node.Size, scale)) continue;
            var after = NativeDragGeometry.After(mousePosition, node.ScreenPosition, node.Size, scale, false);
            if (id == dragId) return;
            if (dragDone) dispatch(new("pin", dragId, id, after));
            else { cue.Position = (node.ScreenPosition - RootNode.ScreenPosition) / scale + new Vector2(after ? node.Width : 0, 0); cue.Size = new(2, 24); cue.Color = NativeUiStyle.DropCueColor(); cue.IsVisible = true; }
            return;
        }
        var zone = fields.GetValueOrDefault("collection")?.DropZone;
        if (zone != null && NativeDragGeometry.Contains(mousePosition, zone.ScreenPosition, zone.Size, scale))
        {
            if (dragDone) dispatch(new("pin", dragId));
            else { cue.Position = (zone.ScreenPosition - RootNode.ScreenPosition) / scale + new Vector2(0, zone.Height); cue.Size = new(zone.Width, 2); cue.Color = NativeUiStyle.DropCueColor(); cue.IsVisible = true; }
        }
    }

    private void EndPointer()
    {
        pointer?.Dispose(); pointer = null; dragDone = dragging = resizing = false;
        if (cue != null) cue.IsVisible = false;
        if (setup && (lastLaidOutSnapshot == null || !lastLaidOutSnapshot.ContentEquals(snapshot)))
            Layout();
    }

    protected override unsafe void OnUpdate(AtkUnitBase* addon)
    {
        base.OnUpdate(addon); if (dragDone) EndPointer(); if (setup && Size != lastSize) Layout();
        if (setup && IsOpen) FlushInputs(focusedOnly: true);
        if (closeMenu) { if (menu != null) menu.IsVisible = false; menuPointer?.Dispose(); menuPointer = null; closeMenu = false; }
        if (pointer != null && dragging && !resizing && scroll != null && InternalAddon != null)
        {
            var now = Environment.TickCount64; var direction = NativeDragGeometry.ScrollDirection(mousePosition, scroll.ScreenPosition, scroll.Size, InternalAddon->Scale);
            scrollRemainder += direction * Math.Clamp(now - lastScroll, 0, 50) * .3f; lastScroll = now;
            var step = (int)scrollRemainder;
            if (step != 0) { scroll.ScrollBarNode.ScrollPosition = Math.Clamp(scroll.ScrollBarNode.ScrollPosition + step, 0, scroll.ScrollBarNode.ScrollMaxPosition); scrollRemainder -= step; }
        }
    }

    protected override unsafe void OnHide(AtkUnitBase* addon)
    {
        EndPointer(); menuPointer?.Dispose(); menuPointer = null;
        FlushInputs();
        foreach (var field in fields.Values) field.Input?.ClearFocus();
        if (lastRecordingMode == true) savedRecordingSize = Size;
        else saveSize(Size);
        base.OnHide(addon);
    }

    protected override unsafe void OnFinalize(AtkUnitBase* addon)
    {
        setup = false; lastLaidOutSnapshot = null; EndPointer(); menuPointer?.Dispose(); menuPointer = null;
        fields.Clear(); toolbarButtons.Clear(); toolbarTabs.Clear(); footerButtons.Clear();
        dragTargets.Clear(); menuButtons.Clear(); sectionPool.Clear(); framePool.Clear();
        versionQuickButtons.Clear(); macroChipButtons.Clear();
        body = null; scroll = null; menu = null; menuFrame = null; cue = null; primaryAction = null;
        backgroundLayer = null; contentLayer = null; toolbarRule = null; footerRule = null;
        leftColTitle = null; rightColTitle = null; leftRefreshBtn = null; leftClearBtn = null;
        rightCurBtn = null; rightAllBtn = null; rightClearBtn = null; recordLocalBtn = null; recordClearBtn = null; finderHelpBtn = null;
        focusInputKey = null; activeMacroInputKey = null;
        base.OnFinalize(addon);
    }
}
