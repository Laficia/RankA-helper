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
        var config = new Configuration { HuntFinderWorlds = [9999] };
        var finder = new HuntFinderUI(host, config) { NativePresentation = true };
        finder.Open();
        var defaults = finder.NativeSnapshot().Rows;
        Check(defaults.Single(r => r.Key == "mode").Value == "dr" &&
              defaults.Single(r => r.Key == "multi").Value == "True" &&
              defaults.Single(r => r.Key == "travel-provider").Value == "Lifestream",
            "The native finder must open with DR coverage, multi-world and Lifestream");
        finder.NativeDispatch(new("version", "5"));
        finder.NativeDispatch(new("maps-clear"));
        finder.NativeDispatch(new("start"));
        var before = finder.NativeSnapshot();
        Check(before.Status == "DR unavailable", "Ordinary start must still validate the selected mode");
        Check(before.Toolbar.Select(b => b.Label).SequenceEqual(["开始找怪", "巡逻列表", "设置"]),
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
        finder.NativeDispatch(new("travel-provider", "DR"));
        Check(config.HuntFinderTravelProvider == HuntWorldTravelProvider.DR && config.Saves == 1,
            "An idle switch to DR must be saved");
        finder.NativeDispatch(new("travel-provider", "Lifestream"));
        var switched = finder.NativeSnapshot();
        Check(config.HuntFinderTravelProvider == HuntWorldTravelProvider.Lifestream && config.Saves == 2 &&
            switched.Rows.Single(r => r.Key == "travel-provider").Value == "Lifestream" &&
            switched.Status.Contains("Lifestream") && !switched.Status.Contains("DR") &&
            switched.Rows.Single(r => r.Key == "mode").Value == "dr", "Travel changes must not change navigation");
        Console.WriteLine("PASS Finder switches back to Lifestream independently of DR navigation and clears previous travel feedback");
        CheckRecordingEntry();
        CheckNativeRecording();
        CheckUnopenedWorld();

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
        Console.WriteLine("PASS Compact recording requires local server, explicit version and confirmation, without travel at 100% and 150%");
    }

    private static void CheckUnopenedWorld()
    {
        var config = new Configuration { HuntFinderWorlds = [1200, 1700, 1183] };
        var finder = new HuntFinderUI(new HuntAutomationManager(), config) { NativePresentation = true };
        finder.Open();
        var rows = finder.NativeSnapshot().Rows;
        Check(config.HuntFinderWorlds.SequenceEqual([1200u, 1183u]) && config.Saves == 1 &&
            rows.Single(r => r.Key == "queue").Label.EndsWith("幻影群岛 → 银泪湖"),
            "An old queue should drop only the confirmed unopened destination");
        finder.OpenRecording((_, _) => throw new Exception("Unexpected recording"));
        finder.NativeDispatch(new("record-version", "6"));
        finder.NativeDispatch(new("record-world", "1700"));
        var recording = finder.NativeSnapshot();
        Check(!recording.Toolbar[0].Enabled && config.Saves == 1 &&
            recording.Rows.Single(r => r.Key == "record-world").Choices!.All(c => c.Id != "1700"),
            "Unopened world must be absent from recording and reject stale clicks");
        Console.WriteLine("PASS Old finder queues drop only the unopened world and recording rejects stale selections");
    }

    private static void CheckRecordingEntry()
    {
        var host = new HuntAutomationManager();
        var config = new Configuration { HuntFinderWorlds = [1200] };
        var finder = new HuntFinderUI(host, config) { NativePresentation = true };
        var calls = new List<(IReadOnlyList<uint> Worlds, int Version)>();
        void Start(IReadOnlyList<uint> ids, int version) => calls.Add((ids, version));
        foreach (var territory in new uint[] { 999, 10000 })
        {
            host.Context = host.Context with { Territory = territory };
            finder.OpenRecording(Start);
            var picker = finder.NativeSnapshot();
            Check(picker.Visible && picker.Toolbar[0].Id == "record-start" && !picker.Toolbar[0].Enabled &&
                picker.Rows.Single(r => r.Key == "record-version").Value == "0" &&
                picker.Rows.Single(r => r.Key == "record-world").Choices!.All(c => !c.Selected),
                "Known and unknown maps both require explicit selection");
            finder.NativeDispatch(new("record-version", "6"));
            finder.NativeDispatch(new("record-start"));
            finder.NativeDispatch(new("record-cancel"));
            Check(!finder.NativeSnapshot().Visible && calls.Count == 0, "An incomplete selection or cancellation must not record");
        }
        host.Context = host.Context with { Territory = 999 };
        finder.OpenRecording(Start);
        var firstFocus = finder.NativeSnapshot().FocusRequest;
        Check(firstFocus != 0 && firstFocus == finder.NativeSnapshot().FocusRequest, "Refresh must not repeatedly focus the picker");
        finder.NativeDispatch(new("record-dc", "陆行鸟"));
        finder.NativeDispatch(new("record-world", "1200"));
        finder.NativeDispatch(new("record-start"));
        finder.OpenRecording(Start);
        Check(firstFocus != finder.NativeSnapshot().FocusRequest, "A second toolbar click should bring the picker forward");
        finder.NativeDispatch(new("record-version", "6"));
        Check(calls.Count == 0 && finder.NativeSnapshot().Toolbar[0].Enabled,
            "A repeated click must preserve the pending choice without starting intake");
        finder.NativeDispatch(new("record-start"));
        Check(calls.Count == 1 && calls[0].Version == 6 && calls[0].Worlds.SequenceEqual([1200u]) &&
            config.HuntFinderWorlds.SequenceEqual([1200u]) && config.Saves == 0,
            "Confirmation must use the selected world and version even on a different hunt map");
        Console.WriteLine("PASS A recording always requires an explicit server, version and confirmation on every map");
    }

    private static void CheckNativeRecording()
    {
        var host = new HuntAutomationManager();
        var config = new Configuration { HuntFinderWorlds = [1200] };
        var finder = new HuntFinderUI(host, config) { NativePresentation = true };
        var calls = new List<(IReadOnlyList<uint> Worlds, int Version)>();
        void Start(IReadOnlyList<uint> ids, int version) => calls.Add((ids, version));
        finder.Open();
        finder.NativeDispatch(new("version", "3"));
        finder.OpenRecording(Start);
        var initial = finder.NativeSnapshot();
        Check(!initial.Toolbar.First().Enabled && initial.Rows.Single(r => r.Key == "record-version").Value == "0" &&
            initial.Rows.Single(r => r.Key == "record-world").Choices!.All(c => !c.Selected),
            "Manual intake must not inherit the finder's version or server queue");
        finder.NativeDispatch(new("start"));
        finder.NativeDispatch(new("quick-patrol"));
        finder.NativeDispatch(new("record-world", "9999"));
        finder.NativeDispatch(new("record-version", "7"));
        finder.NativeDispatch(new("record-start"));
        finder.NativeDispatch(new("record-local"));
        finder.NativeDispatch(new("record-version", "8"));
        finder.NativeDispatch(new("record-start"));
        finder.NativeDispatch(new("record-version", "6"));
        finder.NativeDispatch(new("record-dc", "陆行鸟"));
        finder.NativeDispatch(new("record-world", "1200"));
        Check(calls.Count == 0 && finder.NativeSnapshot().Toolbar.First().Enabled, "Invalid or incomplete input started recording");
        finder.NativeDispatch(new("record-start"));
        finder.NativeDispatch(new("record-start"));
        finder.NativeDispatch(new("start"));
        Check(!finder.NativeSnapshot().Visible && calls.Count == 1 && calls[0].Version == 6 &&
            calls[0].Worlds.SequenceEqual([1183u,1200u]), "Confirm must return the chosen servers and version once");
        foreach (var cancel in new[] { "close", "record-cancel" })
        {
            finder.OpenRecording(Start);
            Check(!finder.NativeSnapshot().Toolbar[0].Enabled, "A new recording must require a fresh selection");
            finder.NativeDispatch(new("record-version", "5"));
            finder.NativeDispatch(new("record-local"));
            finder.NativeDispatch(new(cancel));
            finder.NativeDispatch(new("record-start"));
        }
        finder.Open();
        finder.NativeDispatch(new("record-clear"));
        Check(finder.NativeSnapshot().Rows.Single(r => r.Key == "version").Value == "3" &&
            config.HuntFinderWorlds.SequenceEqual([1200u]) && config.Saves == 0 && calls.Count == 1 &&
            host.QuickCalls == 0 && host.Session.Starts == 0, "Recording must not change finder preferences or start a route");
        host.Session.Active = true;
        finder.OpenRecording(Start);
        Check(finder.NativeSnapshot().Toolbar[0].Id == "stop", "Recording must not hide a running search");
        Console.WriteLine("PASS Native manual recording validates worlds/version, ignores stale clicks, and preserves search settings");
    }

    private static void CheckCompact(float scale)
    {
        const string title = "A 怪找怪##HuntFinder";
        var host = new HuntAutomationManager();
        var config = new Configuration();
        var finder = new HuntFinderUI(host, config);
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
        void Click(float x, float offsetY = 0)
        {
            io.AddMousePosEvent(row.X + x * scale, row.Y + offsetY); Frame();
            io.AddMouseButtonEvent(0, true); Frame();
            io.AddMouseButtonEvent(0, false); Frame(); Frame();
        }
        Click(142);
        Check(host.Session.Active && host.QuickCalls == 1, "Middle button must start recorded patrol");
        Click(48);
        Check(host.Session.Active && host.Session.Starts == 0, "Search button interrupted patrol");
        Click(142);
        Check(!host.Session.Active, "The same compact patrol button must stop");
        Click(48);
        Check(!host.Session.Active && host.Session.Starts == 0, "An empty multi-world queue must not start travel");
        config.HuntFinderMultiWorld = false;
        Frame();
        Click(48); Click(142);
        Check(host.Session.Active && host.Session.Starts == 1 && host.QuickCalls == 1,
            "The patrol button must be disabled during normal search");
        Click(48);
        Check(!host.Session.Active, "Regular search must retain its original stop button");
        var calls = 0;
        void Start(IReadOnlyList<uint> worlds, int version)
        {
            Check(worlds.SequenceEqual([1183u]) && version == 7, "Compact manual recording returned a wrong scope");
            calls++;
        }
        finder.OpenRecording(Start); Frame(); Frame();
        Click(48); Click(142); Click(48);
        Check(calls == 0, "Recording started before choosing a version");
        Click(24, 45 * scale + ImGui.GetTextLineHeight());
        Check(calls == 0, "Choosing a version must not start recording");
        Click(48);
        Check(calls == 1 && host.QuickCalls == 1 && host.Session.Starts == 1 && !host.Session.Active,
            $"Compact confirmation failed at {scale}");
        finder.OpenRecording(Start); Frame(); Frame();
        Click(216); Click(48);
        Check(calls == 1 && !host.Session.Active, "Cancelling manual recording must not trigger search or recording");
    }
}
