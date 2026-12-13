using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;

internal static class TrainTabStripChecks
{
    private readonly record struct Strip(float Height, float ButtonHeight, float ScrollX, float MaxX, float MaxY);

    public static void Run()
    {
        string[] servers = ["Server One (7)", "Server Two (12)", "Server Three (11)"];
        string[] versions = ["All (7)", "7A (7)"];
        var serverTabs = new TrainTabStrip<uint>(i => i, i => servers[(int)i]);
        var versionTabs = new TrainTabStrip<uint>(i => i, i => versions[(int)i]);
        List<uint> serverOrder = [], versionOrder = [];
        Strip server = default, version = default;
        float width = 610;
        bool scrollServer = false;
        const float scale = 1.17f;
        ImGui.GetIO().AddMousePosEvent(-100, -100);

        void Frame()
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(new(12, 20));
            ImGui.SetNextWindowSize(new(width, 220));
            ImGui.Begin("CompactTabsLayout", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings);
            server = Draw("ServerStrip", serverTabs, serverOrder, servers.Length, scale, scrollServer);
            version = Draw("VersionStrip", versionTabs, versionOrder, versions.Length, scale, false);
            ImGui.End();
            ImGui.Render();
        }

        Frame(); Frame();
        Check(server.MaxX == 0 && version.MaxX == 0 && server.Height == server.ButtonHeight && version.Height == version.ButtonHeight,
            "tabs that fit reserve exactly one button-height each");

        width = 220;
        Frame(); Frame(); Frame();
        Check(server.MaxX > 0 && server.MaxY == 0 && server.Height > server.ButtonHeight &&
            version.MaxX == 0 && version.MaxY == 0 && version.Height == version.ButtonHeight,
            "only the overflowing row gets a horizontal scrollbar");
        scrollServer = true;
        Frame(); Frame();
        Check(server.ScrollX > 0 && version.ScrollX == 0, "rows have independent horizontal scroll offsets");

        scrollServer = false;
        width = 610;
        Frame(); Frame(); Frame();
        Check(server.MaxX == 0 && server.ScrollX == 0 && server.Height == server.ButtonHeight,
            "widening resets the horizontal offset and removes its extra height");
        Console.WriteLine("PASS Compact server and version strips allocate horizontal scroll only on overflow");

        var before = serverTabs.Tabs[0].Width;
        (serverOrder[0], serverOrder[1]) = (serverOrder[1], serverOrder[0]);
        servers[0] = "Server One (1234)";
        Frame(); Frame();
        Check(serverTabs.Tabs.Count == 3 && serverTabs.Tabs[1].Id == 0 &&
            serverTabs.Tabs[1].Label == servers[0] && serverTabs.Tabs[1].Width > before,
            "reused tabs follow the saved order and remeasure changed counts");
        servers = [servers[0]];
        Frame(); Frame();
        Check(serverTabs.Tabs.Count == 1 && serverOrder.SequenceEqual(new uint[] { 0 }) &&
            versionTabs.Tabs.Count == 2, "deleted servers leave no stale bounds or labels");
        Console.WriteLine("PASS Reused tab strips refresh label widths and retain independent order after deletion");
    }

    private static Strip Draw(string id, TrainTabStrip<uint> tabs, List<uint> order, int count, float scale, bool scroll)
    {
        Strip strip = default;
        var keys = Enumerable.Range(0, count).Select(i => (uint)i).ToArray();
        tabs.Synchronize(keys, order);
        if (tabs.Begin(id, order, scale, out var buttonHeight))
        {
            foreach (var (key, _, label, width) in tabs.Tabs)
            {
                if (key != order[0]) ImGui.SameLine();
                ImGui.Button(label, new(width, buttonHeight));
            }
            if (scroll) ImGui.SetScrollX(ImGui.GetScrollMaxX());
            strip = new(ImGui.GetWindowSize().Y, buttonHeight, ImGui.GetScrollX(), ImGui.GetScrollMaxX(), ImGui.GetScrollMaxY());
        }
        tabs.End();
        return strip;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Tab strip: " + message);
    }
}
