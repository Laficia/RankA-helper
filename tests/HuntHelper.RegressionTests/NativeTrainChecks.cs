using HuntHelper.Gui.Native;
using HuntHelper;
using Newtonsoft.Json;
using System.Numerics;

internal static class NativeTrainChecks
{
    internal static readonly (string Name, Action Run)[] Tests = [
        ("native compact rows retain player order across maps", CompactOrder),
        ("native compact rows keep their own map and instance", InstanceIsolation),
        ("retired crystal teleport and map grouping settings migrate safely", OldTrainSettings),
        ("native aggregate rows preserve server and train order with duplicate hunts", AllServers),
        ("native placeholders remain distinguishable from real dead records", Placeholders),
        ("native drag targets use screen origin and active window scale", ScreenDrag),
        ("native horizontal and vertical insertions use scaled target centers", DragDirection),
        ("native row drag scrolls at viewport edges and stops outside", EdgeScroll),
        ("native row menus retain exact world and record identity", RowMenu),
        ("native server deletion targets the right-clicked server", WorldMenu),
        ("native version clear retains the clicked version and server", VersionMenu),
        ("native toolbar has one function entry and wraps without overlap", ToolbarFunctions),
        ("native S leader toggle stays on the right without displacing A actions", LeaderToolbar),
        ("native S leader controls and footer fit narrow, short and full windows", LeaderBounds),
        ("native S leader rows preserve distinct hit areas when text stacks", LeaderRows),
        ("native leader clicks never act on a replacement station after a Sonar kill", LeaderPress),
        ("native left press selects exactly once on inside release", PressClick),
        ("native held movement becomes a drag and never clicks on release", PressDrag),
        ("native outside releases and cancelled gestures cannot select", PressCancel),
        ("native tabs require a long press before held movement can reorder", LongPress),
    ];
    private static NativeTrainRow Row(string key, uint map, uint instance = 0, bool missing = false, bool dead = false) =>
        new(key, map, instance, $"地图{map}", key, missing, dead, false, !missing, !missing, "", "");
    private static NativeTrainSnapshot Snapshot(params NativeTrainRow[] rows) =>
        new(true, "A", 101, "测试服", "附近人数：0", false, false, false, "", [], [], rows);
    private static void Require(bool condition) { if (!condition) throw new Exception("Native train presentation contract failed"); }
    private static void ToolbarFunctions()
    {
        foreach (var finder in new[] { false, true }) foreach (var width in new[] { 310f, 350f, 420f, 560f, 900f })
        {
            var slots = NativeTrainToolbar.Arrange(width, finder);
            var expected = new[] { "huntMap", "recording", "functions", "more" };
            Require(slots.Select(s => s.Key).SequenceEqual(finder ? expected.Prepend("finder") : expected));
            Require(slots.All(s => s.Position.X >= 0 && s.Position.X + s.Width <= width));
            for (int i = 0; i < slots.Count; i++) for (int j = i + 1; j < slots.Count; j++)
                Require(slots[i].Position.Y != slots[j].Position.Y || slots[i].Position.X + slots[i].Width <= slots[j].Position.X);
        }
    }
    private static void LeaderToolbar()
    {
        foreach (var moving in new[] { false, true })
        for (int width = 310; width <= 900; width++)
        {
            var original = NativeTrainToolbar.Arrange(width, moving);
            var s = NativeTrainToolbar.Arrange(width, moving, true);
            Require(s.Count == original.Count + 1 && s.Take(original.Count).SequenceEqual(original));
            var toggle = s[^1];
            Require(toggle.Key == "leader" && toggle.Position.X + toggle.Width == width);
            Require(original.All(slot => slot.Position.Y + 28 <= toggle.Position.Y ||
                slot.Position.X + slot.Width + 4 <= toggle.Position.X));
        }
    }

    private static void LeaderBounds()
    {
        for (int width = 294; width <= 734; width++)
        foreach (var current in new[] { false, true })
        foreach (var later in new[] { false, true })
        foreach (var feedback in new[] { false, true })
        {
            var panel = new NativeLeaderLayout(width, current, later, feedback);
            Require(panel.ActionX >= NativeLeaderLayout.Padding);
            Require(panel.ActionX + NativeLeaderLayout.ActionsWidth <= width - NativeLeaderLayout.Padding);
            if (current)
            {
                Require(panel.ClockY >= panel.TextHeight * 2);
                Require(panel.ActionY >= panel.ClockY + 28 ||
                    panel.ActionX >= NativeLeaderLayout.ClockWidth + NativeLeaderLayout.Padding + NativeLeaderLayout.Gap);
            }
            if (current || later) Require(panel.NoticeY >= panel.ActionY + 28);
            Require(panel.NoticeY + (feedback ? 28 : 0) <= panel.Height);
            // 300 px window, 48 px native frame, two toolbar rows and a long multi-world header.
            const int available = 300 - 48 - 68;
            var height = NativeLeaderLayout.Viewport(panel.Height + 480, available);
            Require(height >= 32 && height + 60 + 52 <= available);
            Require(NativeLeaderLayout.Viewport(panel.Height + 94, 540) == panel.Height + 94);
        }
    }

    private static void LeaderRows()
    {
        for (int width = 294; width <= 900; width++)
        {
            var row = new NativeTrainRowLayout(width, true);
            Require(row.MapOffset >= row.TextHeight || 4 + row.NameWidth <= row.MapX);
            Require(row.MapOffset + row.TextHeight <= row.Height && row.MapX + row.MapWidth <= row.ActionX);
            Require(row.ActionOffset + 28 <= row.Height && row.ActionWidth >= 50 && row.ActionWidth < row.ActionStep);
            Require(row.ActionX + 2 * row.ActionStep + row.ActionWidth <= width - 28);
            var regular = new NativeTrainRowLayout(width, false);
            Require(!regular.Stacked && regular.Height == 34 && regular.ActionX == width - 212);
        }
    }

    private static void LeaderPress()
    {
        var press = new NativeLeaderPress();
        const NativeTrainAction advance = NativeTrainAction.LeaderAdvance;
        press.Begin(advance, "world1/mob1");
        Require(press.Take(advance, "world1/mob2") == null);
        Require(press.Take(advance, "world1/mob1") == null);
        press.Begin(advance, "world1/mob2");
        Require(press.Take(advance, "world1/mob2") == "world1/mob2");
        Require(press.Take(advance, "world1/mob2") == null);
        press.Begin(advance, "world1/mob2");
        Require(press.Take(NativeTrainAction.LeaderSkip, "world1/mob2") == null);
        press.Begin(advance, "world1/mob2");
        press.Cancel();
        Require(press.Take(advance, "world1/mob2") == null);
        press.Begin(NativeTrainAction.LeaderResume, "");
        Require(press.Take(NativeTrainAction.LeaderResume, "") == "");
    }

    private static void PressClick()
    {
        var gesture = new NativePressGesture(); gesture.Begin(new(100, 100));
        gesture.Move(new(102, 101)); Require(!gesture.Dragging);
        Require(gesture.Release(new(102, 101), true));
        Require(!gesture.Release(new(102, 101), true));
    }
    private static void LongPress()
    {
        long now = 0; var gesture = new NativePressGesture(() => now);
        gesture.Begin(new(100, 100), 350); gesture.Move(new(120, 100));
        Require(!gesture.Dragging); now = 349; gesture.Move(new(120, 100)); Require(!gesture.Dragging);
        now = 350; gesture.Move(new(120, 100)); Require(gesture.Dragging);
        Require(!gesture.Release(new(120, 100), true));
        gesture.Begin(new(100, 100), 350); now += 400; Require(gesture.Release(new(100, 100), true));
        gesture.Begin(new(100, 100), 350); now += 400; Require(gesture.Held && !gesture.Release(new(100, 100), true, clickAfterHold: false));
        gesture.Begin(new(100, 100), 350); now += 100; Require(!gesture.Release(new(120, 100), false) && !gesture.Dragging);
    }
    private static void PressDrag()
    {
        var gesture = new NativePressGesture(); gesture.Begin(new(100, 100));
        gesture.Move(new(110, 100)); Require(gesture.Dragging);
        gesture.Move(new(100, 100)); Require(gesture.Dragging);
        Require(!gesture.Release(new(100, 100), true));
    }
    private static void PressCancel()
    {
        var gesture = new NativePressGesture(); gesture.Begin(new(100, 100));
        Require(!gesture.Release(new(101, 100), false));
        gesture.Begin(new(100, 100)); gesture.Move(new(110, 100)); gesture.Cancel();
        Require(!gesture.Dragging && !gesture.Release(new(100, 100), true));
        gesture.Begin(new(200, 200)); Require(gesture.Release(new(200, 200), true));
    }
    private static void CompactOrder()
    {
        var train = Snapshot(Row("B1", 2), Row("A1", 1), Row("B2", 2), Row("B3", 2));
        var compact = train.DisplayGroups.Single();
        Require(compact.Rows.SequenceEqual(train.Rows) && compact.Title.Length == 0);
        Require(train.SameRowOrder(train with { Status = "updated" }));
        Require(!train.SameRowOrder(train with { Versions = [new(6, "6A", true)] }));
        Require(!train.SameRowOrder(train with { Rows = train.Rows.Reverse().ToArray() }));
    }
    private static void InstanceIsolation()
    {
        var rows = Snapshot(Row("1", 7, 1), Row("2", 7, 2), Row("3", 7, 1)).DisplayGroups.Single().Rows;
        Require(rows.Select(r => r.Instance).SequenceEqual(new uint[] { 1, 2, 1 }));
        Require(rows.All(r => r.Territory == 7 && r.Map == "地图7"));
    }

    private sealed class Profile : HuntTrainSettings { }

    private static void OldTrainSettings()
    {
        const string advance = "\"HuntTrainNextTeleportMeOnCommand\":true";
        const string crystal = "\"HuntTrainTeleportToAetheryte\":true";
        foreach (var values in new[] { advance + "," + crystal, crystal + "," + advance })
        {
            var settings = JsonConvert.DeserializeObject<Profile>($"{{{values},\"NativeTrainGroupByMap\":true}}")!;
            Require(!settings.HuntTrainNextTeleportMeOnCommand);
            settings.HuntTrainNextTeleportMeOnCommand = true;
            var saved = JsonConvert.SerializeObject(settings);
            Require(!saved.Contains("HuntTrainTeleportToAetheryte") && !saved.Contains("NativeTrainGroupByMap"));
            Require(JsonConvert.DeserializeObject<Profile>(saved)!.HuntTrainNextTeleportMeOnCommand);
        }
        Require(JsonConvert.DeserializeObject<HuntTrainSettings>($"{{{advance},\"HuntTrainTeleportToAetheryte\":false}}")!.HuntTrainNextTeleportMeOnCommand);
    }
    private static void AllServers()
    {
        var b = Row("202/7/777/1", 7, 1) with { WorldId = 202, WorldName = "乙服" };
        var a = b with { Key = "101/7/777/1", WorldId = 101, WorldName = "甲服" };
        var next = a with { Key = "101/7/888/1", Dead = true };
        foreach (var rank in new[] { "A", "S" })
        {
            var combined = Snapshot(b, a, next) with { Rank = rank, World = uint.MaxValue, AllWorlds = true };
            var compact = combined.DisplayGroups;
            Require(compact.Select(g => g.Title).SequenceEqual(new[] { "乙服", "甲服" }));
            Require(compact.SelectMany(g => g.Rows).SequenceEqual(combined.Rows));
            Require(compact[0].WorldId == b.WorldId && compact[0].Rows.SequenceEqual(new[] { b }));
            Require(compact[1].WorldId == a.WorldId && compact[1].Rows.SequenceEqual(new[] { a, next }));
            Require(NativeTrainMenus.Row(combined.World, a.Key).All(choice => choice.Request.Key == a.Key && choice.Request.World == combined.World));
        }
    }
    private static void Placeholders()
    {
        var snapshot = Snapshot(Row("alive", 1), Row("dead", 1, dead: true), Row("", 1, missing: true));
        Require(snapshot.Rows.Count(r => !r.Missing) == 2 && snapshot.DisplayGroups.Single().Rows.Count == 3);
        Require(!snapshot.Rows[2].CanMove && !snapshot.Rows[2].CanTeleport && !snapshot.Rows[2].Dead);
        var mixed = Snapshot(Row("a", 1), Row("b", 2), Row("c", 1), Row("", 2, missing: true), Row("", 1, missing: true), Row("", 3, missing: true));
        Require(mixed.DisplayGroups.Single().Rows.SequenceEqual(mixed.Rows));
    }
    private static void ScreenDrag()
    {
        foreach (var scale in new[] { .8f, 1f, 1.2f, 1.6f })
        {
            var origin = new Vector2(1280, 480); var size = new Vector2(150, 28);
            Require(NativeDragGeometry.Contains(origin + size * scale * .9f, origin, size, scale));
            Require(!NativeDragGeometry.Contains(new(20, 12), origin, size, scale));
            Require(!NativeDragGeometry.Contains(origin + new Vector2(size.X * scale + 1, 5), origin, size, scale));
        }
    }
    private static void DragDirection()
    {
        var origin = new Vector2(1400, 700); var size = new Vector2(150, 28);
        Require(!NativeDragGeometry.After(new(1450, 705), origin, size, 1.2f, false));
        Require(NativeDragGeometry.After(new(1560, 705), origin, size, 1.2f, false));
        Require(!NativeDragGeometry.After(new(1450, 710), origin, size, 1.2f, true));
        Require(NativeDragGeometry.After(new(1450, 730), origin, size, 1.2f, true));
    }
    private static void EdgeScroll()
    {
        var origin = new Vector2(1200, 500); var size = new Vector2(500, 300);
        Require(NativeDragGeometry.ScrollDirection(new(1300, 510), origin, size, 1.2f) == -1);
        Require(NativeDragGeometry.ScrollDirection(new(1300, 850), origin, size, 1.2f) == 1);
        Require(NativeDragGeometry.ScrollDirection(new(1300, 700), origin, size, 1.2f) == 0);
        Require(NativeDragGeometry.ScrollDirection(new(1300, 900), origin, size, 1.2f) == 0);
    }
    private static void RowMenu()
    {
        var menu = NativeTrainMenus.Row(101, "777/2");
        Require(menu.Select(x => x.Request.Action).SequenceEqual(new[] { NativeTrainAction.SelectOnly, NativeTrainAction.RowUp, NativeTrainAction.RowDown, NativeTrainAction.RemoveRow }));
        Require(menu.All(x => x.Request.World == 101 && x.Request.Key == "777/2"));
    }
    private static void WorldMenu()
    {
        var menu = NativeTrainMenus.Tab(101, 202, true);
        Require(menu[0].Request.Action == NativeTrainAction.World && menu[0].Request.World == 202);
        Require(menu[3].Request.Action == NativeTrainAction.DeleteWorld && menu[3].Request.Key == "202" && menu[3].Request.World == 101);
    }
    private static void VersionMenu()
    {
        var menu = NativeTrainMenus.Tab(101, 7, false);
        Require(menu[3].Request.Action == NativeTrainAction.ClearVersion && menu[3].Request.Key == "7" && menu[3].Request.World == 101);
        Require(!menu[1].Request.Value && menu[2].Request.Value);
    }
}
