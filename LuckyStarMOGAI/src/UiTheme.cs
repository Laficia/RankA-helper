// LuckyStarMOGAI UI Theme & Widgets, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
using System;
using System.Numerics;

namespace LuckyStar;

internal static class UiTheme
{
    public static readonly Vector4 Accent = new(0.29f, 0.66f, 1.00f, 1.00f);
    public static readonly Vector4 AccentHover = new(0.39f, 0.73f, 1.00f, 1.00f);
    public static readonly Vector4 AccentActive = new(0.22f, 0.56f, 0.92f, 1.00f);
    public static readonly Vector4 Success = new(0.30f, 0.85f, 0.55f, 1.00f);
    public static readonly Vector4 Warning = new(0.96f, 0.73f, 0.26f, 1.00f);
    public static readonly Vector4 Danger = new(0.91f, 0.35f, 0.35f, 1.00f);
    public static readonly Vector4 DangerHover = new(0.96f, 0.44f, 0.44f, 1.00f);
    public static readonly Vector4 DangerActive = new(0.80f, 0.27f, 0.27f, 1.00f);
    public static readonly Vector4 Muted = new(0.64f, 0.69f, 0.77f, 1.00f);
    public static readonly Vector4 TextBright = new(0.95f, 0.96f, 0.99f, 1.00f);
    public static readonly Vector4 ForcedOpen = new(0.92f, 0.56f, 0.16f, 1.00f);
    public static readonly Vector4 HighProgressGold = new(0.86f, 0.71f, 0.28f, 1.00f);
    public static readonly Vector4 MidProgressGreen = new(0.24f, 0.78f, 0.46f, 1.00f);

    // CN 4 Data Center distinct badge colors (white bold text on rich rounded square, matching ref image 2).
    public static readonly Vector4 DcChocobo = new(0.84f, 0.53f, 0.12f, 1.00f); // 鸟: 暖琥珀橙
    public static readonly Vector4 DcMoogle = new(0.84f, 0.20f, 0.46f, 1.00f);  // 猪: 饱和玫红
    public static readonly Vector4 DcFatCat = new(0.55f, 0.34f, 0.86f, 1.00f);  // 猫: 柔雅紫罗兰
    public static readonly Vector4 DcDog = new(0.15f, 0.55f, 0.86f, 1.00f);     // 狗: 清亮天蓝

    public static Vector4 DcColor(string dc) => dc switch
    {
        "陆行鸟" => DcChocobo,
        "莫古力" => DcMoogle,
        "猫小胖" => DcFatCat,
        "豆豆柴" => DcDog,
        _ => Accent
    };

    public static readonly Vector4 CardBg = new(0.11f, 0.13f, 0.17f, 0.82f);
    public static readonly Vector4 CardBorder = new(0.42f, 0.50f, 0.64f, 0.24f);
    public static readonly Vector4 FrameBg = new(0.16f, 0.19f, 0.25f, 0.90f);
    public static readonly Vector4 FrameHover = new(0.21f, 0.25f, 0.33f, 0.95f);
    public static readonly Vector4 FrameActive = new(0.24f, 0.31f, 0.42f, 1.00f);
    public static readonly Vector4 ActiveRow = new(0.22f, 0.72f, 0.46f, 0.16f);

    public readonly struct StyleScope : IDisposable
    {
        private readonly int colors;
        private readonly int vars;
        public StyleScope(int colors, int vars) { this.colors = colors; this.vars = vars; }
        public void Dispose()
        {
            if (vars > 0) ImGui.PopStyleVar(vars);
            if (colors > 0) ImGui.PopStyleColor(colors);
        }
    }

    public static StyleScope PushScope()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 10));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 4.5f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 5f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.TabRounding, 5f);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 4f);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 6f);

        ImGui.PushStyleColor(ImGuiCol.ChildBg, CardBg);
        ImGui.PushStyleColor(ImGuiCol.Border, CardBorder);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, FrameBg);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, FrameHover);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, FrameActive);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.19f, 0.24f, 0.32f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.25f, 0.33f, 0.45f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.20f, 0.28f, 0.40f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Accent);
        ImGui.PushStyleColor(ImGuiCol.Tab, new Vector4(0.14f, 0.17f, 0.23f, 0.90f));
        ImGui.PushStyleColor(ImGuiCol.TabHovered, new Vector4(0.24f, 0.48f, 0.78f, 0.85f));
        ImGui.PushStyleColor(ImGuiCol.TabActive, new Vector4(0.20f, 0.44f, 0.72f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.17f, 0.22f, 0.30f, 0.88f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.23f, 0.31f, 0.43f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.20f, 0.38f, 0.62f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.Separator, new Vector4(0.42f, 0.50f, 0.64f, 0.22f));
        return new StyleScope(16, 8);
    }

    public static bool PrimaryButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.17f, 0.48f, 0.84f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, AccentActive);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static bool DangerButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.76f, 0.24f, 0.26f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, DangerHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, DangerActive);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static bool SuccessButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.17f, 0.58f, 0.38f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.68f, 0.45f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.14f, 0.48f, 0.31f, 1.00f));
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static void DrawStatusDot(Vector4 color, float radius = 4.5f, bool glow = false)
    {
        var pos = ImGui.GetCursorScreenPos();
        var frameH = ImGui.GetFrameHeight();
        var center = new Vector2(pos.X + radius + 2, pos.Y + frameH * 0.5f);
        var dl = ImGui.GetWindowDrawList();
        if (glow)
        {
            var halo = color with { W = 0.26f };
            dl.AddCircleFilled(center, radius + 3.2f, ImGui.ColorConvertFloat4ToU32(halo), 16);
        }
        dl.AddCircleFilled(center, radius, ImGui.ColorConvertFloat4ToU32(color), 16);
        ImGui.Dummy(new Vector2(radius * 2 + 4, frameH));
    }

    public static void DrawBadge(string text, Vector4 tint, string? tooltip = null)
    {
        var textSize = ImGui.CalcTextSize(text);
        var padX = 8f;
        var height = Math.Max(ImGui.GetTextLineHeight() + 6f, ImGui.GetFrameHeight() - 2f);
        var width = textSize.X + padX * 2f + 10f;
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();

        var bg = new Vector4(tint.X, tint.Y, tint.Z, 0.15f);
        var border = new Vector4(tint.X, tint.Y, tint.Z, 0.42f);
        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(bg), height * 0.5f);
        dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(border), height * 0.5f, ImDrawFlags.None, 1f);

        var dotCenter = new Vector2(pos.X + padX + 2.5f, pos.Y + height * 0.5f);
        dl.AddCircleFilled(dotCenter, 3.2f, ImGui.ColorConvertFloat4ToU32(tint), 12);

        var textPos = new Vector2(pos.X + padX + 9f, pos.Y + (height - textSize.Y) * 0.5f);
        dl.AddText(textPos, ImGui.ColorConvertFloat4ToU32(TextBright), text);

        ImGui.Dummy(new Vector2(width, height));
        if (!string.IsNullOrEmpty(tooltip) && ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);
    }

    public static void DrawTag(string text, Vector4 tint)
    {
        var textSize = ImGui.CalcTextSize(text);
        var padX = 5.5f;
        var height = ImGui.GetTextLineHeight() + 3f;
        var width = textSize.X + padX * 2f;
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(new Vector4(tint.X, tint.Y, tint.Z, 0.18f)), 4f);
        dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(new Vector4(tint.X, tint.Y, tint.Z, 0.45f)), 4f);
        dl.AddText(new Vector2(pos.X + padX, pos.Y + (height - textSize.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(tint), text);
        ImGui.Dummy(new Vector2(width, height));
    }

    public static void DrawSolidPill(string text, Vector4 bg, Vector4? textColor = null, float minWidth = 0f, float padX = 6f)
    {
        var textSize = ImGui.CalcTextSize(text);
        var height = ImGui.GetTextLineHeight() + 4f;
        var width = Math.Max(minWidth, textSize.X + padX * 2f);
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(bg), 4f);
        var fg = textColor ?? new Vector4(0.98f, 0.99f, 1.00f, 1.00f);
        dl.AddText(new Vector2(pos.X + (width - textSize.X) * 0.5f, pos.Y + (height - textSize.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(fg), text);
        ImGui.Dummy(new Vector2(width, height));
    }

    public static void DrawDcPill(string dc)
    {
        var badge = FarmGateSpecs.DcShortBadge(dc);
        var color = DcColor(dc);
        var size = Math.Max(22f, ImGui.GetTextLineHeight() + 5f);
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + size, pos.Y + size);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(color), 5f);
        var ts = ImGui.CalcTextSize(badge);
        dl.AddText(new Vector2(pos.X + (size - ts.X) * 0.5f, pos.Y + (size - ts.Y) * 0.5f - 0.5f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 1f)), badge);
        ImGui.Dummy(new Vector2(size, size));
    }

    /// <summary>
    /// Ref-image-2 style gate progress capsule: dark translucent base, soft tinted fill,
    /// crisp 2.5px bright progress accent bar along the bottom edge, subtle border, centered pure white label.
    /// </summary>
    public static void DrawGateCapsule(float fraction, string label, Vector4 tint, float width = 104f, float height = 22f)
    {
        fraction = Math.Clamp(fraction, 0f, 1f);
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();
        const float radius = 5f;

        // Dark charcoal capsule base
        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(new Vector4(0.09f, 0.11f, 0.15f, 0.92f)), radius);

        if (fraction > 0.005f)
        {
            var fillW = Math.Max(radius * 1.4f, width * fraction);
            var fillX = Math.Min(end.X, pos.X + fillW);
            var roundFlags = fraction >= 0.97f ? ImDrawFlags.RoundCornersAll : ImDrawFlags.RoundCornersLeft;
            // Soft translucent progress wash
            dl.AddRectFilled(pos, new Vector2(fillX, end.Y),
                ImGui.ColorConvertFloat4ToU32(tint with { W = 0.36f }), radius, roundFlags);
            // Crisp bright bottom accent bar (signature visual of ref image 2)
            var barTop = Math.Max(pos.Y, end.Y - 2.6f);
            dl.AddRectFilled(new Vector2(pos.X + 1f, barTop), new Vector2(Math.Max(pos.X + 4f, fillX - 1f), end.Y - 0.5f),
                ImGui.ColorConvertFloat4ToU32(tint with { W = 0.96f }), 1.5f);
        }

        // Crisp subtle outline in matching tint
        dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(tint with { W = 0.58f }), radius, ImDrawFlags.None, 1f);

        // Centered crisp white label
        var textSize = ImGui.CalcTextSize(label);
        var textPos = new Vector2(pos.X + (width - textSize.X) * 0.5f, pos.Y + (height - textSize.Y) * 0.5f - 0.5f);
        dl.AddText(textPos, ImGui.ColorConvertFloat4ToU32(new Vector4(0.98f, 0.99f, 1.00f, 1.00f)), label);
        ImGui.Dummy(new Vector2(width, height));
    }

    public static void DrawInlineMeterPill(float fraction, string label, Vector4 fillColor, float width, float height = 20f) =>
        DrawGateCapsule(fraction, label, fillColor, width, height);

    public static bool SegmentButton(string label, bool active, Vector4? activeColor = null, Vector2 size = default)
    {
        if (!active) return ImGui.Button(label, size);
        var c = activeColor ?? Accent;
        ImGui.PushStyleColor(ImGuiCol.Button, c with { W = 0.85f });
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, c with { W = 0.95f });
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, c);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static void DrawProgressBar(float fraction, string overlay, Vector4 fillColor, float height = 18f)
    {
        fraction = Math.Clamp(fraction, 0f, 1f);
        var padRight = CardStack.Count > 0 ? 10f : 0f;
        var width = Math.Max(40f, ImGui.GetContentRegionAvail().X - padRight);
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();
        var radius = height * 0.35f;

        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(new Vector4(0.14f, 0.17f, 0.22f, 0.95f)), radius);
        if (fraction > 0.001f)
        {
            var fillWidth = Math.Max(radius * 2f, width * fraction);
            var fillEnd = new Vector2(Math.Min(end.X, pos.X + fillWidth), end.Y);
            dl.AddRectFilled(pos, fillEnd, ImGui.ColorConvertFloat4ToU32(fillColor with { W = 0.85f }), radius);
        }
        dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(CardBorder), radius);

        if (!string.IsNullOrEmpty(overlay))
        {
            var textSize = ImGui.CalcTextSize(overlay);
            var textPos = new Vector2(pos.X + (width - textSize.X) * 0.5f, pos.Y + (height - textSize.Y) * 0.5f);
            dl.AddText(textPos, ImGui.ColorConvertFloat4ToU32(TextBright), overlay);
        }
        ImGui.Dummy(new Vector2(width, height));
    }

    private static readonly System.Collections.Generic.Stack<(Vector2 TopLeft, float Width)> CardStack = new();

    public static bool BeginCard(string id, float height = 0f)
    {
        var padX = 10f;
        var padY = 8f;
        var pos = ImGui.GetCursorScreenPos();
        var localX = ImGui.GetCursorPosX();
        var availW = Math.Max(40f, ImGui.GetContentRegionAvail().X);
        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        CardStack.Push((pos, availW));

        ImGui.PushID(id);
        ImGui.BeginGroup();
        ImGui.SetCursorScreenPos(new Vector2(pos.X + padX, pos.Y + padY));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(localX + availW - padX);
        ImGui.PushItemWidth(Math.Max(60f, availW - padX * 2f));
        return true;
    }

    public static void CardSeparator()
    {
        if (CardStack.Count == 0) { ImGui.Separator(); return; }
        var (topLeft, width) = CardStack.Peek();
        var y = ImGui.GetCursorScreenPos().Y + 2f;
        var dl = ImGui.GetWindowDrawList();
        dl.AddLine(new Vector2(topLeft.X + 10f, y), new Vector2(topLeft.X + width - 10f, y), ImGui.ColorConvertFloat4ToU32(CardBorder), 1f);
        ImGui.Dummy(new Vector2(0, 5f));
    }

    public static void EndCard()
    {
        const float padY = 8f;
        ImGui.PopItemWidth();
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var contentMax = ImGui.GetItemRectMax();
        var (topLeft, width) = CardStack.Pop();
        var bottomRight = new Vector2(topLeft.X + width, Math.Max(topLeft.Y + padY * 2f + 4f, contentMax.Y + padY));

        ImGui.SetCursorScreenPos(topLeft);
        ImGui.Dummy(new Vector2(width, bottomRight.Y - topLeft.Y));
        ImGui.EndGroup();
        ImGui.PopID();

        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSetCurrent(0);
        dl.AddRectFilled(topLeft, bottomRight, ImGui.ColorConvertFloat4ToU32(CardBg), 6f);
        dl.AddRect(topLeft, bottomRight, ImGui.ColorConvertFloat4ToU32(CardBorder), 6f, ImDrawFlags.None, 1f);
        dl.ChannelsMerge();
    }

    public static void SectionTitle(string title, string? subtitle = null)
    {
        ImGui.TextColored(Accent, title);
        if (!string.IsNullOrEmpty(subtitle))
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, subtitle);
        }
    }

    public static string FormatElapsed(TimeSpan? elapsed)
    {
        if (elapsed is not { } span) return "--:--";
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes:00}:{span.Seconds:00}";
    }
}
