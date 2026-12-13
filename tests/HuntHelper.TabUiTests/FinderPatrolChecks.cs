using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using HuntHelper;
using HuntHelper.Gui;
using HuntHelper.Gui.Native;
using HuntHelper.Managers.Automation;

internal static class FinderPatrolChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    public static void Run()
    {
        var host = new HuntAutomationManager { CoverageDataError = "DR unavailable" };
        var config = new Configuration { HuntFinderMultiWorld = true, HuntFinderWorlds = [9999] };
        var finder = new HuntFinderUI(host, config) { NativePresentation = true };
        finder.Open();
        finder.NativeDispatch(new("version", "5"));
        finder.NativeDispatch(new("maps-clear"));
        finder.NativeDispatch(new("start"));
        var before = finder.NativeSnapshot();
        Check(before.Status == "DR unavailable", "Ordinary start must still validate the selected mode");
        Check(before.Toolbar.Select(b => b.Label).SequenceEqual(["开始找怪", "巡逻", "设置"]),
            "Native finder must put patrol between the search and settings buttons");
        finder.NativeDispatch(new(before.Toolbar[1].Id));
        var running = finder.NativeSnapshot();
        Check(host.QuickCalls == 1 && host.Session.Starts == 0 && !running.Toolbar[0].Enabled &&
            running.Toolbar[1] is { Enabled: true, Label: "停止巡逻" } &&
            running.Status.Contains("已核对 2/3") && running.Status.Contains("巡逻中"),
            "One-click patrol must ignore ordinary map, world, expansion and DR checks and show current status");
        foreach (var view in new[] { before, running })
        {
            Check(view.PrimaryAction == null, "There must be no duplicate native action in the footer");
            var bounds = NativeFormLayout.Arrange(new(380, 380), new(20, 42), 1);
            // Worst case at this size uses all-Chinese button text and two gaps.
            var width = view.Toolbar.Sum(b => Math.Max(88, 48 + b.Label.Length * 15)) + (view.Toolbar.Count - 1) * 4;
            Check(width <= bounds.Body.X && bounds.ScrollTop >= 28 &&
                bounds.ScrollTop + bounds.ScrollHeight <= bounds.FooterY && bounds.FooterY + 36 <= bounds.Body.Y,
                "Finder actions and status must stay outside the settings viewport at minimum native size");
        }
        finder.NativeDispatch(new(before.Toolbar[0].Id));
        finder.NativeDispatch(new(before.Toolbar[1].Id));
        Check(host.Session.Active && host.QuickCalls == 1, "A stale Start must not interrupt or duplicate patrol");
        finder.NativeDispatch(new(running.Toolbar[1].Id));
        finder.NativeDispatch(new(running.Toolbar[1].Id));
        var after = finder.NativeSnapshot();
        Check(!host.Session.Active && host.QuickCalls == 1 &&
            after.Rows.Single(r => r.Key == "version").Value == "5" &&
            after.Rows.Single(r => r.Key == "map").Choices!.All(c => !c.Selected) &&
            config.HuntFinderWorlds.SequenceEqual([9999u]) && config.Saves == 0,
            "Stopping must not restart patrol or change the finder selection");
        Console.WriteLine("PASS Native one-click A patrol ignores filters, preserves selections and has one fixed toolbar at minimum size");

        var io = ImGui.GetIO();
        var oldSize = io.DisplaySize;
        var oldScale = ImGuiHelpers.GlobalScale;
        try
        {
            io.DisplaySize = new(900, 700);
            foreach (var scale in new[] { 1f, 1.5f }) CheckCompact(scale);
        }
        finally { io.DisplaySize = oldSize; ImGuiHelpers.GlobalScale = oldScale; }
        Console.WriteLine("PASS One-click patrol and regular finder stay mutually exclusive and stoppable at compact minimum, 100% and 150%");
    }

    private static void CheckCompact(float scale)
    {
        const string title = "A 怪找怪##HuntFinder";
        var host = new HuntAutomationManager();
        var finder = new HuntFinderUI(host, new Configuration());
        ImGuiHelpers.GlobalScale = scale;
        finder.Open();
        var io = ImGui.GetIO();
        void Frame()
        {
            ImGui.NewFrame();
            finder.Draw();
            ImGui.Render();
        }
        Frame();
        ImGui.SetWindowPos(title, new(8, 8));
        ImGui.SetWindowSize(title, new Vector2(360, 300) * scale);
        Frame(); Frame();
        var window = ImGuiP.FindWindowByName(title);
        var row = window.Pos + new Vector2(14, 26) * scale + new Vector2(0, ImGui.GetFrameHeight());
        void Click(float x)
        {
            io.AddMousePosEvent(row.X + x * scale, row.Y); Frame();
            io.AddMouseButtonEvent(0, true); Frame();
            io.AddMouseButtonEvent(0, false); Frame(); Frame();
        }
        Click(142);
        Check(host.Session.Active && host.QuickCalls == 1, "Middle button must start recorded patrol");
        Click(48);
        Check(host.Session.Active && host.Session.Starts == 0, "Search button interrupted patrol");
        Click(142);
        Check(!host.Session.Active, "The same compact patrol button must stop");
        Click(48); Click(142);
        Check(host.Session.Active && host.Session.Starts == 1 && host.QuickCalls == 1,
            "The patrol button must be disabled during normal search");
        Click(48);
        Check(!host.Session.Active, "Regular search must retain its original stop button");
    }
}
