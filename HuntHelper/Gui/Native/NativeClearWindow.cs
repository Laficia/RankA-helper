using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Enums;
using KamiToolKit.Nodes;

namespace HuntHelper.Gui.Native;

/// <summary>A fixed native confirmation dialog styled after FFXIV system dialogs.</summary>
internal sealed class NativeClearWindow(Action cancel, Action<string> confirm, Func<uint> interactiveWorld)
    : NativePersistentAddon(cancel, interactiveWorld)
{
    private NativeClearSnapshot? snapshot, lastLaidOutSnapshot;
    private int layoutThemeGen = -1;
    private ResNode? body;
    private NativeUiStyle.NativeListFrame? card;
    private TextNode? scope, count, boundary, recovery, footerHint;
    private HorizontalLineNode? footerRule;
    private TextButtonNode? accept, reject;

    internal void Apply(NativeClearSnapshot value, int themeGen = 0)
    {
        snapshot = value;
        if (accept == null) return;
        if (lastLaidOutSnapshot == value && layoutThemeGen == themeGen) return;
        layoutThemeGen = themeGen;
        Layout();
    }

    protected override unsafe void OnSetup(AtkUnitBase* addon, Span<AtkValue> values)
    {
        base.OnSetup(addon, values);
        body = new ResNode(); body.AttachNode(this);
        card = new NativeUiStyle.NativeListFrame(body);
        scope = Label(); count = Label(); boundary = Label(); recovery = Label();
        footerRule = NativeUiStyle.Divider(body);
        footerHint = NativeUiStyle.Label(body, "仅清除上方范围", 11);
        reject = NativeUiStyle.Button(body, "取消", CloseByUser, ButtonTextureType.ButtonA, 12, 26);
        accept = NativeUiStyle.Button(body, "确认清空", () =>
        {
            if (snapshot is not { Count: > 0 } current) return;
            confirm(current.Token); CloseFromModel();
        }, ButtonTextureType.ButtonA, 12, 26);
        Layout();
    }

    private TextNode Label()
    {
        var label = NativeUiStyle.Label(body!, "", 12);
        return label;
    }

    private void Layout()
    {
        if (snapshot == null || accept == null || card == null) return;
        var start = ContentStartPosition;
        var width = MathF.Max(220, Size.X - start.X * 2);
        card.Arrange(start.X, start.Y + 2, width, 114);
        var textX = start.X + 10;
        var textW = width - 20;
        NativeUiStyle.Place(scope!, textX, start.Y + 10, textW, 22);
        NativeUiStyle.Place(count!, textX, start.Y + 34, textW, 22);
        NativeUiStyle.Place(boundary!, textX, start.Y + 60, textW, 22);
        NativeUiStyle.Place(recovery!, textX, start.Y + 84, textW, 22);

        scope!.String = "清理范围：" + snapshot.Scope;
        scope.TextTooltip = scope.String;
        scope.TextColor = NativeUiStyle.Accent();
        count!.String = $"影响数量：共 {snapshot.Count} 条 {snapshot.Rank} 怪记录，涉及 {snapshot.WorldCount} 个服务器";
        count.TextColor = NativeUiStyle.TextColor();
        boundary!.String = snapshot.AllWorlds ? "将清除当前模块的全部服线；A/S 记录互不影响。" : "仅清除上方范围内列出的记录。";
        boundary.TextColor = NativeUiStyle.Muted();
        recovery!.String = "删除前会自动备份，可在「备份撤销」中随时恢复。";
        recovery.TextColor = NativeUiStyle.Muted();

        var ruleY = start.Y + 124;
        NativeUiStyle.Place(footerRule!, start.X, ruleY, width, 4);

        var buttonY = ruleY + 10;
        var acceptW = snapshot.AllWorlds ? 116f : 96f;
        const float rejectW = 76f;
        NativeUiStyle.Place(footerHint!, start.X + 2, buttonY + 4, MathF.Max(60, width - acceptW - rejectW - 18), 20);
        footerHint!.String = snapshot.AllWorlds ? "清除范围：全部服务器" : "删除前自动创建备份";
        footerHint.TextColor = NativeUiStyle.Muted();

        accept.String = snapshot.AllWorlds ? "确认清除全部" : "确认清空";
        NativeUiStyle.Place(accept, start.X + width - acceptW, buttonY, acceptW, 26);
        NativeUiStyle.StyleButton(accept, enabled: snapshot.Count > 0, primary: snapshot.Count > 0);

        NativeUiStyle.Place(reject!, start.X + width - acceptW - rejectW - 6, buttonY, rejectW, 26);
        NativeUiStyle.StyleButton(reject!, enabled: true);
        lastLaidOutSnapshot = snapshot;
    }

    protected override unsafe void OnFinalize(AtkUnitBase* addon)
    {
        lastLaidOutSnapshot = null; body = null; card = null; footerRule = null; footerHint = null;
        scope = count = boundary = recovery = null; accept = reject = null;
        base.OnFinalize(addon);
    }
}
