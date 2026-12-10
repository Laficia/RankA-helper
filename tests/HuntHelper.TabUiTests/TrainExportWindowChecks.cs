using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;

internal static class TrainExportWindowChecks
{
    public static void Run()
    {
        var io = ImGui.GetIO();
        var display = io.DisplaySize;
        var fontScale = io.FontGlobalScale;
        var config = io.ConfigFlags;
        try
        {
            io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
            foreach (var rank in new[] { "S", "A" })
            foreach (var testBackups in new[] { false, true })
            {
                var export = new TrainExportWindow(rank);
                var backups = TrainToolWindow.Backups(rank);
                var title = testBackups ? $"###HHTTrainBackups{rank}" : $"###HHTTrainExport{rank}";
                Action toggle = testBackups ? backups.Toggle : export.Toggle;
                void Frame(Action? beforeDraw = null)
                {
                    ImGui.NewFrame();
                    beforeDraw?.Invoke();
                    if (testBackups)
                    {
                        backups.Draw(() =>
                        {
                            for (int i = 0; i < 10; ++i) ImGui.SmallButton($"Restore snapshot {i}");
                        });
                    }
                    else export.Draw("7" + rank, _ => null, _ => false);
                    ImGui.Render();
                }
                void Require(bool ok, string message)
                {
                    if (!ok) throw new Exception($"{title}: {message}");
                }

                io.DisplaySize = Vector2.One;
                toggle();
                Frame(); Frame();
                io.DisplaySize = new(960, 540);
                Frame(); Frame(); Frame();
                var window = ImGuiP.FindWindowByName(title);
                var viewport = ImGui.GetMainViewport();
                Vector2 CenterOffset() => window.Pos + window.Size / 2 - (viewport.WorkPos + viewport.WorkSize / 2);
                Require(!window.IsNull && window.Active && !window.Hidden && !window.Collapsed &&
                    ImGui.GetCurrentContext().NavWindow == window, "did not appear in front after restoring the game");
                Require(CenterOffset().Length() <= 3, $"not centered after opening with a 1x1 viewport (offset {CenterOffset()})");
                Require(window.ViewportId == viewport.ID && window.DockId == 0 && window.Size.X >= 260 && window.Size.Y >= 90,
                    $"unusable bounds on the game viewport: {window.Pos}, {window.Size}");

                var dragged = Vector2.Min(new(530, 300), viewport.WorkSize - window.Size - new Vector2(15));
                var grab = new Vector2(35, ImGui.GetFrameHeight() / 2);
                io.AddMousePosEvent(window.Pos.X + grab.X, window.Pos.Y + grab.Y); Frame();
                io.AddMouseButtonEvent(0, true); Frame();
                io.AddMousePosEvent(dragged.X + grab.X, dragged.Y + grab.Y); Frame();
                io.AddMouseButtonEvent(0, false); Frame(); Frame();
                Require(window.Pos == dragged, "valid custom position was overridden");

                io.DisplaySize = new(260, 120);
                io.FontGlobalScale = 1.5f;
                Frame(); Frame(); Frame();
                var end = window.Pos + window.Size;
                Require(window.Pos.X >= viewport.WorkPos.X && window.Pos.Y >= viewport.WorkPos.Y &&
                    end.X <= viewport.WorkPos.X + viewport.WorkSize.X && end.Y <= viewport.WorkPos.Y + viewport.WorkSize.Y &&
                    window.Size.X >= 220, $"after shrinking the game the dialog extends off-screen: {window.Pos}, {window.Size}");
                Require(window.ScrollbarY && window.ScrollMax.Y > 0, "controls could not scroll in a short window");

                io.DisplaySize = new(960, 540);
                io.FontGlobalScale = fontScale;
                Frame(() => viewport.Flags |= ImGuiViewportFlags.Minimized);
                Require(!window.Active, "laid out a minimized viewport that still reported its old resolution");
                Frame(() => viewport.Flags &= ~ImGuiViewportFlags.Minimized);
                Frame(); Frame();
                Require(window.Active && CenterOffset().Length() <= 3, "the open dialog did not recover after minimizing");
                Frame(() =>
                {
                    ImGui.SetWindowCollapsed(title, true, ImGuiCond.Always);
                    ImGui.SetWindowPos(title, new(-700, -500), ImGuiCond.Always);
                    ImGui.Begin("Export focus test", ImGuiWindowFlags.NoSavedSettings);
                    ImGui.SetWindowFocus();
                    ImGui.End();
                    toggle();
                });
                Frame();
                Require(!window.Active && !(testBackups ? backups.IsOpen : export.IsOpen),
                    "second toolbar click did not close the dialog");
                toggle();
                Frame(); Frame();
                Require(!window.Collapsed && CenterOffset().Length() <= 3 && ImGui.GetCurrentContext().NavWindow == window,
                    $"reopen left collapsed={window.Collapsed}, offset={CenterOffset()}, focused={ImGui.GetCurrentContext().NavWindow == window}, size={window.Size}");
                Console.WriteLine($"PASS {title} stays readable after minimize/resize, permits dragging and can always be brought back");
            }
        }
        finally
        {
            io.DisplaySize = display;
            io.FontGlobalScale = fontScale;
            io.ConfigFlags = config;
        }
    }
}
