using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.BaseTypes;
using KamiToolKit.Classes;
using KamiToolKit.Enums;
using KamiToolKit.Nodes;

namespace HuntHelper.Gui.Native;

/// <summary>
/// Shared FFXIV native ULD styling helpers. All colors resolve dynamically from the
/// active game color theme so Clear White, Classic Light, Dark, Clear Blue and Clear Green
/// stay cohesive without bundling external textures.
/// </summary>
internal static class NativeUiStyle
{
    internal static bool DarkText(bool button = false)
    {
        var color = ColorHelper.GetColor(button ? 50u : 8u);
        return color.X * .2126f + color.Y * .7152f + color.Z * .0722f < .5f;
    }

    internal static Vector4 TextColor() => ColorHelper.GetColor(8);

    internal static Vector4 ButtonTextColor() => ColorHelper.GetColor(50);

    internal static Vector4 Accent(bool button = false) =>
        DarkText(button) ? new(.42f, .27f, .05f, 1f) : new(1f, .86f, .54f, 1f);

    internal static Vector4 PrimaryButtonText() =>
        DarkText(true) ? new(.34f, .21f, .03f, 1f) : new(1f, .95f, .82f, 1f);

    internal static Vector4 TabSelectedText() =>
        DarkText(true) ? new(.38f, .24f, .04f, 1f) : new(1f, .92f, .64f, 1f);

    internal static Vector4 TabUnselectedText() =>
        DarkText(true) ? new(.24f, .22f, .20f, .92f) : new(.92f, .93f, .95f, .92f);

    internal static Vector4 Muted(bool button = false) =>
        DarkText(button) ? new(.42f, .39f, .36f, 1f) : new(.66f, .66f, .68f, 1f);

    internal static Vector4 Semantic(bool alive, bool button = false) => DarkText(button)
        ? alive ? new(.09f, .42f, .25f, 1f) : new(.68f, .12f, .12f, 1f)
        : alive ? new(.42f, .84f, .62f, 1f) : new(1f, .38f, .34f, 1f);

    internal static Vector4 ListBackdrop() =>
        DarkText() ? new(.985f, .982f, .968f, .58f) : new(.06f, .07f, .09f, .52f);

    internal static Vector4 TableHeaderBackdrop() =>
        DarkText() ? new(.78f, .76f, .72f, .52f) : new(.20f, .21f, .24f, .86f);

    internal static Vector4 TableHeaderText() =>
        DarkText() ? new(.28f, .24f, .19f, 1f) : new(.92f, .88f, .80f, 1f);

    internal static Vector4 StripeBackdrop() =>
        DarkText() ? new(.52f, .49f, .44f, .06f) : new(1f, 1f, 1f, .035f);

    internal static Vector4 RowSeparator() =>
        DarkText() ? new(.56f, .52f, .46f, .18f) : new(1f, 1f, 1f, .07f);

    internal static Vector4 SelectionTint() =>
        DarkText() ? new(.92f, .78f, .42f, .28f) : new(.85f, .69f, .32f, .22f);

    internal static Vector4 SelectionBar() =>
        DarkText() ? new(.78f, .57f, .15f, .95f) : new(.92f, .75f, .36f, .95f);

    internal static Vector4 LeaderCardBackdrop() =>
        DarkText() ? new(.99f, .985f, .96f, .76f) : new(.09f, .10f, .13f, .66f);

    internal static Vector4 LeaderCardBorder() =>
        DarkText() ? new(.64f, .58f, .46f, .45f) : new(.85f, .72f, .42f, .32f);

    internal static Vector4 PopupBackdrop() =>
        DarkText() ? new(.93f, .935f, .95f, .96f) : new(.11f, .12f, .15f, .96f);

    internal static Vector4 ProgressTrack() =>
        DarkText() ? new(.36f, .34f, .31f, .28f) : new(0f, 0f, 0f, .42f);

    internal static Vector4 ProgressFill() =>
        DarkText() ? new(.82f, .62f, .18f, .95f) : new(.92f, .76f, .36f, .95f);

    internal static Vector4 DropCueColor() =>
        DarkText() ? new(.78f, .56f, .12f, .92f) : new(.96f, .80f, .40f, .92f);

    internal static TextNode Label(NodeBase parent, string text, uint fontSize = 13, AlignmentType align = AlignmentType.Left, bool ellipsis = true)
    {
        var node = new TextNode
        {
            String = text,
            FontSize = fontSize,
            Size = new(180, 22),
            TextColorID = 8,
            AlignmentType = align,
        };
        if (ellipsis) node.AddTextFlags(TextFlags.Ellipsis);
        node.AttachNode(parent);
        return node;
    }

    internal static TextButtonNode Button(NodeBase parent, string text, Action click,
        ButtonTextureType textureType = ButtonTextureType.ButtonA, uint fontSize = 12, float height = 26)
    {
        var node = new TextButtonNode
        {
            String = text,
            Size = new(70, height),
            TextureType = textureType,
            OnClick = click,
        };
        node.LabelNode.FontSize = fontSize;
        node.AttachNode(parent);
        return node;
    }

    internal static Vector4 ListBorder() =>
        DarkText() ? new(.56f, .53f, .47f, .58f) : new(.58f, .54f, .44f, .42f);

    internal static Vector4 PopupBorder() =>
        DarkText() ? new(.48f, .45f, .40f, .78f) : new(.74f, .64f, .40f, .62f);

    internal static Vector4 DisabledButtonText() =>
        DarkText() ? new(.28f, .27f, .25f, .92f) : new(.76f, .76f, .78f, .86f);

    internal static void StyleButton(TextButtonNode button, bool enabled = true, bool active = false, bool primary = false)
    {
        button.IsEnabled = enabled;
        button.IsChecked = active;
        button.Alpha = enabled ? 1f : (DarkText() ? 0.78f : 0.65f);
        // In FFXIV Clear White / Dark themes, ButtonB is the official golden-accent button skin
        // while ButtonA is the crisp neutral metallic button skin.
        var wantedTexture = enabled && (primary || active) ? ButtonTextureType.ButtonB : ButtonTextureType.ButtonA;
        if (button.TextureType != wantedTexture) button.TextureType = wantedTexture;
        button.BackgroundNode.AddColor = Vector3.Zero;
        if (!enabled)
        {
            button.LabelNode.TextColor = DisabledButtonText();
            return;
        }
        if (primary || active)
            button.LabelNode.TextColor = PrimaryButtonText();
        else
            button.LabelNode.TextColor = ButtonTextColor();
    }

    internal static TabBarRadioButtonNode Tab(NodeBase parent, string text, Action click)
    {
        var node = new TabBarRadioButtonNode
        {
            String = text,
            Size = new(82, 24),
            OnClick = click,
        };
        node.LabelNode.FontSize = 12;
        node.AttachNode(parent);
        return node;
    }

    internal static void StyleTab(TabBarRadioButtonNode tab, bool selected)
    {
        tab.IsSelected = selected;
        tab.IsChecked = selected;
        tab.LabelNode.TextColor = selected ? TabSelectedText() : TabUnselectedText();
    }

    internal static HorizontalLineNode Divider(NodeBase parent)
    {
        var line = new HorizontalLineNode { Size = new(200, 4) };
        line.AttachNode(parent);
        return line;
    }

    internal static void Place(NodeBase node, float x, float y, float width, float height)
    {
        var size = new Vector2(MathF.Max(4, width), MathF.Max(2, height));
        node.Position = new(x, y);
        if (node.Size != size) node.Size = size;
        node.IsVisible = true;
        if (node is NativeTrainText text) text.Arrange();
    }

    /// <summary>Pixel-exact inset frame using theme backdrop and crisp 1px outer borders without nine-grid glow inset clipping.</summary>
    internal sealed class NativeListFrame
    {
        private readonly ResNode root = new();
        private readonly ColorImageNode backdrop = new();
        private readonly ColorImageNode borderTop = new(), borderBottom = new(), borderLeft = new(), borderRight = new();
        private readonly bool popup;

        internal NativeListFrame(NodeBase parent, bool popup = false)
        {
            this.popup = popup;
            root.AttachNode(parent);
            backdrop.AttachNode(root);
            borderTop.AttachNode(root);
            borderBottom.AttachNode(root);
            borderLeft.AttachNode(root);
            borderRight.AttachNode(root);
            RefreshTheme();
        }

        internal ResNode Root => root;
        internal bool IsVisible { get => root.IsVisible; set => root.IsVisible = value; }

        internal void Arrange(float x, float y, float width, float height, Vector4? customBackdrop = null)
        {
            var size = new Vector2(MathF.Max(16, width), MathF.Max(16, height));
            root.Position = new(x, y);
            if (root.Size != size) root.Size = size;
            backdrop.Position = new(1, 1);
            backdrop.Size = new(MathF.Max(4, size.X - 2), MathF.Max(4, size.Y - 2));
            borderTop.Position = Vector2.Zero;
            borderTop.Size = new(size.X, 1);
            borderBottom.Position = new(0, size.Y - 1);
            borderBottom.Size = new(size.X, 1);
            borderLeft.Position = Vector2.Zero;
            borderLeft.Size = new(1, size.Y);
            borderRight.Position = new(size.X - 1, 0);
            borderRight.Size = new(1, size.Y);
            RefreshTheme(customBackdrop);
            root.IsVisible = true;
        }

        internal void RefreshTheme(Vector4? customBackdrop = null)
        {
            backdrop.Color = customBackdrop ?? (popup ? PopupBackdrop() : ListBackdrop());
            var edge = popup ? PopupBorder() : ListBorder();
            borderTop.Color = borderBottom.Color = borderLeft.Color = borderRight.Color = edge;
        }
    }

    /// <summary>FFXIV-style section heading with accent title, optional right hint, and WindowA_Line rule.</summary>
    internal sealed class NativeSectionHeader
    {
        private readonly ResNode root = new();
        private readonly TextNode title;
        private readonly TextNode hint;
        private readonly HorizontalLineNode rule = new();

        internal NativeSectionHeader(NodeBase parent, string text = "", string rightHint = "")
        {
            root.AttachNode(parent);
            title = Label(root, text, 12);
            hint = Label(root, rightHint, 11, AlignmentType.Right);
            rule.AttachNode(root);
        }

        internal bool IsVisible { get => root.IsVisible; set => root.IsVisible = value; }

        internal float Arrange(float x, float y, float width, string text, string rightHint = "")
        {
            const float height = 22f;
            Place(root, x, y, width, height);
            title.String = text;
            title.TextColor = Accent();
            hint.String = rightHint;
            hint.TextColor = Muted();
            hint.IsVisible = rightHint.Length > 0;
            var hintWidth = rightHint.Length > 0 ? MathF.Min(width * 0.52f, MathF.Max(60f, rightHint.Length * 11f)) : 0f;
            Place(title, 2, 0, MathF.Max(40, width - hintWidth - 6), 18);
            if (hint.IsVisible) Place(hint, width - hintWidth - 2, 1, hintWidth, 17);
            Place(rule, 0, height - 3, width, 4);
            return height;
        }
    }
}
