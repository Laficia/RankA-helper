using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;
using HuntHelper.Gui.Native;

internal static class CompactToolbarChecks
{
    public static void Run()
    {
        var toolbar = new CompactTrainToolbar();
        var exportWindow = new TrainExportWindow("A");
        var order = new List<uint>();
        var bounds = new Dictionary<NativeTrainAction, (Vector2 Min, Vector2 Max)>();
        var clicks = new List<NativeTrainAction>();
        var attempted = new List<TrainExportScope>();
        var copied = new List<string>();
        bool clipboardAvailable = false;
        int saves = 0;
        float width = 450, reservedHeight = 0;

        void Frame()
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(Vector2.Zero);
            ImGui.SetNextWindowSize(new(width, 200));
            ImGui.Begin("CompactToolbar", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings);
            reservedHeight = CompactTrainToolbar.Height(1);
            var selected = toolbar.Draw(order, 1, (action, size) =>
            {
                var clicked = ImGui.Button(action.ToString(), size);
                bounds[action] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
                return clicked;
            }, out bool reordered);
            if (selected.HasValue) clicks.Add(selected.Value);
            if (selected == NativeTrainAction.Export) exportWindow.Toggle();
            if (reordered) saves++;
            ImGui.End();
            if (exportWindow.IsOpen)
                exportWindow.Draw("7A", scope =>
                {
                    attempted.Add(scope);
                    return scope == TrainExportScope.Version ? null : scope.ToString();
                }, code => { copied.Add(code); return clipboardAvailable; });
            ImGui.Render();
        }

        void Point(Vector2 point) { ImGui.GetIO().AddMousePosEvent(point.X, point.Y); Frame(); }
        void Mouse(bool down) { ImGui.GetIO().AddMouseButtonEvent(0, down); Frame(); }
        void Aim(NativeTrainAction action, float offsetX = 0)
        {
            var (min, max) = bounds[action];
            Point((min + max) / 2 + new Vector2(offsetX, 0));
        }
        void Hold(NativeTrainAction action)
        {
            Aim(action); Mouse(true);
            for (int i = 0; i < 30; i++) Frame();
        }
        static void Check(bool success, string message)
        {
            if (!success) throw new Exception("Compact toolbar: " + message);
        }

        Frame(); Frame();
        uint mapId = (uint)NativeTrainAction.ToggleHuntMap;
        var defaults = new uint[] { 19, 20, 17, mapId, 21, 16, 15, 2 };
        Check(order.SequenceEqual(defaults), "stored toolbar action IDs changed");
        var record = bounds[NativeTrainAction.Recording];
        var import = bounds[NativeTrainAction.Import];
        Check(bounds.Count == 8 && bounds.Values.All(box => box.Min.Y == record.Min.Y) &&
            import.Max.X < record.Min.X && bounds[NativeTrainAction.Clear].Min.X - bounds[NativeTrainAction.ToggleHuntMap].Max.X > 12,
            "the two groups should share one line with recording on the right");
        Check(bounds[NativeTrainAction.ToggleHuntMap].Min.X > bounds[NativeTrainAction.Backups].Max.X &&
            bounds[NativeTrainAction.ToggleHuntMap].Max.X < record.Min.X, "hunt map fits between backup and recording");
        Aim(NativeTrainAction.Recording); Mouse(true); Mouse(false);
        Check(clicks.SequenceEqual(new[] { NativeTrainAction.Recording }) && saves == 0, "short click activates exactly once");
        Hold(NativeTrainAction.Clear); Mouse(false);
        Check(clicks.Count == 1 && saves == 0, "long hold without moving never dispatches clear");

        var singleHeight = reservedHeight;
        width = 280; Frame(); Frame();
        Check(bounds[NativeTrainAction.Recording].Min.Y > bounds[NativeTrainAction.ToggleHuntMap].Min.Y &&
            bounds.Values.All(box => box.Max.X <= width) && reservedHeight > singleHeight,
            "the narrow toolbar should wrap without clipping");
        Hold(NativeTrainAction.Recording); Aim(NativeTrainAction.Backups, 8); Mouse(false); Frame();
        Check(order[3] == (uint)NativeTrainAction.Recording && saves == 1 && clicks.Count == 1, "cross-row reorder persists without recording");
        var saved = order.ToArray();
        Hold(NativeTrainAction.Clear); Aim(NativeTrainAction.Revive, -8);
        ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape, true); Frame();
        ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape, false); Frame();
        Mouse(false); Frame();
        Check(order.SequenceEqual(saved) && clicks.Count == 1 && saves == 1, "Escape cancels a drop");

        toolbar = new CompactTrainToolbar();
        order = saved.ToList();
        width = 450;
        Frame(); Frame();
        Check(bounds[NativeTrainAction.Recording].Min.X < bounds[NativeTrainAction.ToggleHuntMap].Min.X &&
            bounds[NativeTrainAction.Recording].Min.X > bounds[NativeTrainAction.Backups].Min.X && saves == 1,
            "a recreated toolbar honors the saved order");
        Console.WriteLine("PASS Compact toolbar groups 4+4, wraps on narrow windows and never executes a dragged icon");

        Hold(NativeTrainAction.Export); Mouse(false);
        Check(!exportWindow.IsOpen, "holding the Export icon opened the dialog");
        var originalWindow = ImGui.GetCurrentContext().NavWindow;
        Aim(NativeTrainAction.Export); Mouse(true); Mouse(false); Frame(); Frame();
        Check(exportWindow.IsOpen && attempted.Count == 0, "a normal Export click did not open the separate scope dialog");
        var window = ImGui.GetCurrentContext().NavWindow;
        Check(!window.IsNull && !window.Collapsed && window != originalWindow,
            "Export dialog was not visible and focused above the train window");
        var style = ImGui.GetStyle();
        var buttonHeight = ImGui.GetFrameHeight();
        var first = window.Pos + new Vector2(style.WindowPadding.X + 20, buttonHeight + style.WindowPadding.Y + buttonHeight / 2);
        var row = new Vector2(0, buttonHeight + style.ItemSpacing.Y);
        void Click(Vector2 point) { Point(point); Mouse(true); Mouse(false); }
        Click(first);
        Check(attempted.SequenceEqual(new[] { TrainExportScope.Version }) && copied.Count == 0, "empty export attempted to replace clipboard contents");
        Click(first + row);
        Check(attempted.LastOrDefault() == TrainExportScope.Server && copied.SequenceEqual(new[] { "Server" }),
            "server export was not produced when the clipboard write failed");
        Frame();
        var retryY = window.Pos.Y + window.Size.Y - style.WindowPadding.Y - buttonHeight / 2;
        clipboardAvailable = true;
        Click(new Vector2(first.X, retryY));
        Check(copied.SequenceEqual(new[] { "Server", "Server" }), "retry did not copy the same saved code");
        Click(first + row * 2);
        Check(attempted.LastOrDefault() == TrainExportScope.AllServers && copied[^1] == "AllServers",
            "all-server export selected the wrong scope or did not copy");
        Console.WriteLine("PASS Compact Export opens a focused dialog, preserves scopes and retries the generated code after clipboard failure");

        var heightWithCode = window.Size.Y;
        var exportsBeforeClose = attempted.Count;
        var copiesBeforeClose = copied.Count;
        Aim(NativeTrainAction.Export); Mouse(true); Mouse(false); Frame(); Frame();
        Check(!exportWindow.IsOpen && !window.Active, "second click did not close the Export dialog");
        Aim(NativeTrainAction.Export); Mouse(true); Mouse(false); Frame(); Frame();
        Check(exportWindow.IsOpen && window.Active && window.Size.Y < heightWithCode,
            "third click did not open a fresh export session");
        Click(window.Pos + new Vector2(window.Size.X - buttonHeight / 2, buttonHeight / 2));
        Check(!exportWindow.IsOpen, "the title bar close button did not close the dialog");
        Aim(NativeTrainAction.Export); Mouse(true); Mouse(false); Frame(); Frame();
        Check(exportWindow.IsOpen && attempted.Count == exportsBeforeClose && copied.Count == copiesBeforeClose,
            "toggling the Export dialog after closing with X changed the clipboard or export scope");
        Console.WriteLine("PASS Export icon toggles visibility, reopens after X and never implicitly copies");
        order = new List<uint> { 16, 2, 20, 15, 19, 17, 21 };
        var beforeMigration = saves;
        Frame(); Frame();
        Check(order.SequenceEqual(new uint[] { 16, 2, 20, 15, 19, 17, mapId, 21 }) && saves == beforeMigration + 1,
            "upgrading a custom toolbar keeps all old positions relative to each other");

        var beforeMapClicks = clicks.Count;
        Aim(NativeTrainAction.ToggleHuntMap); Mouse(true); Mouse(false);
        Aim(NativeTrainAction.ToggleHuntMap); Mouse(true); Mouse(false);
        Check(mapId == 36 && clicks.Skip(beforeMapClicks).SequenceEqual(new[] {
            NativeTrainAction.ToggleHuntMap, NativeTrainAction.ToggleHuntMap }),
            "two consecutive map clicks must dispatch exactly two toggles using the saved icon ID");
        Console.WriteLine("PASS The compact map icon dispatches one toggle per click and retains its saved toolbar position");
        toolbar = new CompactTrainToolbar();
        order = new List<uint> { 19, 20, 17, mapId, 2, 21, 16, 15 };
        beforeMigration = saves;
        Frame(); Frame();
        Check(order.SequenceEqual(defaults) && saves == beforeMigration + 1,
            "the previous default order should migrate once without changing custom orders");
        Console.WriteLine("PASS Compact toolbar updates the old default and preserves custom orders");
    }
}
