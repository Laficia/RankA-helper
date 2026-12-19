using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HuntHelper.Gui;

internal static class CompactTrainTable
{
    private const float PreferredActionWidth = 50;
    private const int ActionCount = 3;
    private const float DeathWidth = 34;
    private const float CompactActionHeight = 22;
    private const float RelaxedActionHeight = 26;

    private static float ButtonHeight(float scale, bool compact = true) =>
        Math.Max((compact ? CompactActionHeight : RelaxedActionHeight) * scale, ImGui.GetFrameHeight());
    public static float RowHeight(float scale, bool stackedWorld = false, bool compact = true) =>
        Math.Max(ButtonHeight(scale, compact), stackedWorld ? 2 * ImGui.GetTextLineHeight() + (compact ? 2 : 4) * scale : 0) +
        2 * ImGui.GetStyle().CellPadding.Y;

    public static bool Begin(float height, float monsterWidth, float? locationWidth, float scale, int rowCount) =>
        Begin(height, monsterWidth, locationWidth, scale, rowCount, 0, out _);

    public static bool Begin(float height, float monsterWidth, float? locationWidth, float scale, int rowCount,
        float worldWidth, out bool stackedWorld, bool compact = true)
    {
        // Rows are separated by spacing and hover/selection backgrounds rather than ruled lines.
        var flags = ImGuiTableFlags.ScrollY |
            ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings;
        var style = ImGui.GetStyle();
        var columns = locationWidth.HasValue ? 6 : 4;
        var handles = locationWidth.HasValue ? 2 : 1;
        var minimumAction = MinimumActionWidth();
        var deathWidth = MathF.Ceiling(Math.Max(DeathWidth * scale, Math.Max(ImGui.CalcTextSize("死亡").X, ImGui.GetFrameHeight())));
        var fixedWidth = handles * CompactTrainColumnResize.HandleWidth * scale + deathWidth +
            (ActionCount - 1) * style.ItemSpacing.X + 2 * columns * style.CellPadding.X;
        var contentHeight = ImGui.GetTextLineHeight() + 2 * style.CellPadding.Y + rowCount * RowHeight(scale, compact: compact);
        var availableWidth = ImGui.GetContentRegionAvail().X - (contentHeight > height ? style.ScrollbarSize : 0);
        var preferredMonster = monsterWidth * scale;
        var preferredLocation = (locationWidth ?? 0) * scale;
        var minimumMonster = Math.Min(preferredMonster, MathF.Ceiling(ImGui.CalcTextSize("怪物").X));
        var minimumLocation = Math.Min(preferredLocation, MathF.Ceiling(ImGui.CalcTextSize("地点").X));
        stackedWorld = false;
        if (worldWidth > 0)
        {
            // In the merged S train a world belongs to a row, even on narrow windows.
            worldWidth = MathF.Ceiling(Math.Max(worldWidth, ImGui.CalcTextSize("区服").X));
            var worldColumn = worldWidth + 2 * style.CellPadding.X;
            var readableMonster = Math.Min(preferredMonster, MathF.Ceiling(5 * ImGui.GetFontSize() + 12 * scale));
            stackedWorld = fixedWidth + readableMonster + worldColumn + minimumLocation + ActionCount * minimumAction > availableWidth;
            if (stackedWorld)
            {
                minimumMonster = Math.Max(minimumMonster, worldWidth);
                preferredMonster = Math.Max(preferredMonster, minimumMonster);
                contentHeight += rowCount * (RowHeight(scale, true, compact) - RowHeight(scale, false, compact));
                availableWidth = ImGui.GetContentRegionAvail().X - (contentHeight > height ? style.ScrollbarSize : 0);
            }
            else
            {
                columns++;
                minimumMonster = readableMonster;
                fixedWidth += worldColumn;
            }
            // Use spare width for map names before stretching the three action buttons.
            var mapRoom = availableWidth - fixedWidth - minimumMonster - ActionCount * minimumAction;
            var readableMap = Math.Min(preferredLocation, 7 * ImGui.GetFontSize());
            minimumLocation = Math.Max(minimumLocation, MathF.Floor(Math.Min(mapRoom, readableMap)));
        }
        var minimumWidth = MathF.Ceiling(fixedWidth + minimumMonster + minimumLocation + ActionCount * minimumAction);
        var preferredWidth = fixedWidth + preferredMonster + preferredLocation +
            ActionCount * Math.Max(minimumAction, PreferredActionWidth * scale);
        // Compress both text columns and the buttons within the available width.
        // Leave the saved drag widths intact so they return when the window grows.
        var fraction = Math.Clamp((availableWidth - minimumWidth) / Math.Max(1, preferredWidth - minimumWidth), 0, 1);
        var fittedMonster = MathF.Floor(minimumMonster + (preferredMonster - minimumMonster) * fraction);
        var fittedLocation = MathF.Floor(minimumLocation + (preferredLocation - minimumLocation) * fraction);
        var needsHorizontalScroll = availableWidth < minimumWidth;
        if (needsHorizontalScroll) flags |= ImGuiTableFlags.ScrollX;

        // An explicit inner width bounds stretch sizing. Use the viewport's own
        // width whenever it can hold the table without a horizontal scrollbar.
        if (!ImGui.BeginTable("CompactTrainRows", columns, flags, new(0, height), needsHorizontalScroll ? minimumWidth : 0)) return false;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("怪物", ImGuiTableColumnFlags.WidthFixed, fittedMonster);
        ImGui.TableSetupColumn("##怪物列宽", ImGuiTableColumnFlags.WidthFixed, CompactTrainColumnResize.HandleWidth * scale);
        if (worldWidth > 0 && !stackedWorld) ImGui.TableSetupColumn("区服", ImGuiTableColumnFlags.WidthFixed, worldWidth);
        if (locationWidth.HasValue)
        {
            ImGui.TableSetupColumn("地点", ImGuiTableColumnFlags.WidthFixed, fittedLocation);
            ImGui.TableSetupColumn("##地点列宽", ImGuiTableColumnFlags.WidthFixed, CompactTrainColumnResize.HandleWidth * scale);
        }
        ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("死亡", ImGuiTableColumnFlags.WidthFixed, deathWidth);
        return true;
    }

    internal readonly record struct TriggerHit(Vector2? Position, bool Hovered, bool Clicked);

    private static float GripWidth(float width, float line, float scale) => width >= 5 * line + 3 * scale ? 13 * scale : 0;

    // Register the small button before the row so it owns the mouse press. Restore the cursor
    // and draw the glyph after the selectable, keeping the name and stacked world in place.
    public static TriggerHit TriggerButton(float scale, string name, string trigger)
    {
        if (trigger.Length == 0) return default;
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var line = ImGui.GetTextLineHeight();
        var offset = GripWidth(width, line, scale) + ImGui.CalcTextSize(name).X + 3 * scale;
        var position = origin + new Vector2(Math.Clamp(offset, 0, Math.Max(0, width - line)), 0);
        ImGui.SetCursorScreenPos(position);
        ImGui.PushID(trigger);
        bool clicked = ImGui.InvisibleButton("##TriggerThanks", new Vector2(line));
        bool hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip($"触发人：{trigger}\n点击选择感谢方式");
        }
        ImGui.PopID();
        ImGui.SetCursorScreenPos(origin);
        return new(position, hovered, clicked);
    }

    public static void DrawSName(Vector2 origin, float width, float scale, string name, string? world,
        TriggerHit trigger, uint text, uint muted, uint accent, bool strike = false)
    {
        var draw = ImGui.GetWindowDrawList();
        var line = ImGui.GetTextLineHeight();
        var iconWidth = trigger.Position.HasValue ? line + 3 * scale : 0;
        if (world != null) draw.AddText(origin + new Vector2(0, line + 2 * scale), muted, world);
        var grip = GripWidth(width, line, scale);
        if (grip > 0)
        {
            for (int i = 0; i < 6; i++)
                draw.AddCircleFilled(origin + new Vector2((3 + 4 * (i % 2)) * scale, line / 2 + (i / 2 - 1) * 4 * scale),
                    1.3f * scale, muted);
            origin.X += grip;
            width -= grip;
        }
        var room = Math.Max(0, width - iconWidth);
        draw.PushClipRect(origin, origin + new Vector2(room, line), true);
        draw.AddText(origin, text, name);
        if (strike)
        {
            // A killed record keeps its name readable but crossed out.
            var y = MathF.Round(origin.Y + line * .55f);
            draw.AddLine(new(origin.X, y), new(origin.X + Math.Min(room, ImGui.CalcTextSize(name).X), y), muted, Math.Max(1, scale));
        }
        draw.PopClipRect();
        if (trigger.Position is { } icon)
            TriggerIcon(icon, line, trigger.Hovered ? ImGui.GetColorU32(ImGuiCol.Text) : accent);
    }

    public static void TriggerIcon(Vector2 origin, float size, uint color)
    {
        var draw = ImGui.GetWindowDrawList();
        var stroke = Math.Max(1, size / 12);
        Vector2 At(float x, float y) => origin + new Vector2(x, y) * size;
        draw.AddCircle(At(.39f, .29f), .22f * size, color, 14, stroke);
        draw.AddBezierCubic(At(.05f, .87f), At(.06f, .56f), At(.31f, .48f), At(.58f, .59f), color, stroke);
        draw.AddLine(At(.51f, .76f), At(.66f, .91f), color, stroke);
        draw.AddLine(At(.66f, .91f), At(.96f, .58f), color, stroke);
    }

    public static Vector2 ActionButtonSize(float scale, bool compact = true)
    {
        var width = (ImGui.GetContentRegionAvail().X - (ActionCount - 1) * ImGui.GetStyle().ItemSpacing.X) / ActionCount;
        return new(Math.Max(MinimumActionWidth(), MathF.Floor(width)), ButtonHeight(scale, compact));
    }

    private static float MinimumActionWidth()
    {
        var text = Math.Max(ImGui.CalcTextSize("传送").X, Math.Max(ImGui.CalcTextSize("移动").X, ImGui.CalcTextSize("坐标").X));
        return MathF.Ceiling(text + 2 * ImGui.GetStyle().FramePadding.X);
    }

    public static bool LocationToggleRequested(bool open, bool locationVisible)
    {
        const string popup = "CompactTrainColumns";
        if (open) ImGui.OpenPopup(popup);
        if (!ImGui.BeginPopup(popup)) return false;
        var toggle = ImGui.MenuItem(locationVisible ? "隐藏地点列" : "显示地点列");
        ImGui.EndPopup();
        return toggle;
    }
}
