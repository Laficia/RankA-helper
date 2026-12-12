using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;
using HuntHelper.Gui.Native;
using static HuntHelper.Gui.Native.NativeTrainAction;

internal static class CompactLeaderChecks
{
    public static void Run()
    {
        var sample = new TrainLeaderView(true, "1", "银泪湖 · 狭缝 · 天外天垓", "水晶塔 · 伊努索奇 · 克扎玛乌卡湿地",
            "ET 18:00 → 本地 20:42", "01:24", "已击杀 1 · 剩余 4", false, false, "", true);
        var view = sample with { Enabled = false };
        var bounds = new Dictionary<NativeTrainAction, (Vector2 Min, Vector2 Max)>();
        var fired = new List<NativeTrainAction>();
        float width = 590, scale = 1;
        var io = ImGui.GetIO();
        var original = io.DisplaySize;
        io.DisplaySize = new(900, 860);
        io.AddMousePosEvent(-100, -100);

        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("S leader: " + message);
        }

        void Frame()
        {
            bounds.Clear();
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(new(12, 12));
            ImGui.SetNextWindowSize(new(width, 800));
            ImGui.Begin("TestLeader", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings);
            float left = ImGui.GetCursorScreenPos().X, right = left + ImGui.GetContentRegionAvail().X;
            if (CompactTrainLeader.Toggle(view.Enabled, scale, new(CompactTrainLeader.ToggleWidth(scale), 28 * scale)))
                fired.Add(LeaderToggle);
            bounds[LeaderToggle] = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            var clicked = CompactTrainLeader.Draw(view, scale, (id, min, max) => bounds[id] = (min, max));
            if (clicked is { } action) fired.Add(action);
            var bottom = ImGui.GetCursorScreenPos().Y;
            ImGui.End();
            ImGui.Render();
            foreach (var (id, box) in bounds)
            {
                Check(box.Min.X >= left - 1 && box.Max.X <= right + 1 && box.Max.Y <= bottom + 1,
                    $"{id} escaped the panel at width {width} from {left} to {right} (box {box})");
                foreach (var (other, b) in bounds)
                    Check(other == id || box.Min.X >= b.Max.X || b.Min.X >= box.Max.X || box.Min.Y >= b.Max.Y || b.Min.Y >= box.Max.Y,
                        $"{id} overlaps {other}");
            }
        }

        void Click(NativeTrainAction id, bool enabled = true)
        {
            var box = bounds[id];
            var center = (box.Min + box.Max) / 2;
            fired.Clear();
            io.AddMousePosEvent(center.X, center.Y); Frame();
            io.AddMouseButtonEvent(0, true); Frame();
            io.AddMouseButtonEvent(0, false); Frame();
            Check(enabled ? fired.Count == 1 && fired[0] == id : fired.Count == 0, $"incorrect action {id}");
        }

        Frame(); Frame();
        Check(bounds.Count == 1, "closed mode still draws actions");
        var initial = new Vector2(520, 300);
        var nearBottom = new Vector2(200, 530);
        var expanded = CompactTrainLeader.ExpandedBounds(initial, nearBottom, 1);
        Check(expanded is { } target && target.Size.X == initial.X && target.Size.Y > initial.Y &&
            target.Position.Y + target.Size.Y <= io.DisplaySize.Y - 8, "expanded window exceeds the game viewport");
        Check(CompactTrainLeader.ExpandedBounds(new(520, 375), nearBottom, 1) == null &&
            CompactTrainLeader.ExpandedBounds(new(440, 300), nearBottom, 1) == null, "a user-sized S window should never auto-resize");
        Console.WriteLine("PASS S leader expands only the default window and keeps its bottom edge inside the game viewport");
        Click(LeaderToggle);
        view = sample; Frame(); Frame();
        Check(bounds[LeaderTime].Min.Y == bounds[LeaderAdvance].Min.Y, "wide mode should use one button row");
        foreach (var id in new[] { LeaderTime, LeaderCopy, LeaderReport, LeaderSkip, LeaderAdvance }) Click(id);
        Console.WriteLine("PASS Closed S leader hides the panel and wide mode dispatches each action exactly once");

        var advance = bounds[LeaderAdvance];
        var center = (advance.Min + advance.Max) / 2;
        fired.Clear();
        io.AddMousePosEvent(center.X, center.Y); Frame();
        io.AddMouseButtonEvent(0, true); Frame();
        view = sample with { CurrentKey = "2", Current = sample.Next, Next = "—" };
        io.AddMouseButtonEvent(0, false); Frame();
        Check(bounds[LeaderAdvance] == advance, "regression fixture must release over the same button");
        Check(fired.Count == 0, "a Sonar kill during the click advanced the next stop");
        Click(LeaderAdvance);
        Console.WriteLine("PASS S leader cancels a held advance when Sonar changes the stop before mouse release");

        width = 280; scale = 1.25f;
        view = sample with { CanReport = false, Feedback = "暂跳银泪湖 · 狭缝，保留存活标记。", CanUndo = true };
        Frame(); Frame();
        Check(bounds[LeaderTime].Max.Y <= bounds[LeaderAdvance].Min.Y, "time and actions should reflow on a narrow window");
        Click(LeaderReport, false); Click(LeaderSkip); Click(LeaderAdvance); Click(LeaderUndo);
        view = sample with { CurrentKey = "", Current = "本轮已结束", HasLater = true };
        Frame(); Frame();
        Check(bounds.Count == 2, "finished route must hide live actions");
        Click(LeaderResume);
        view = view with { HasLater = false };
        Frame(); Frame();
        Check(bounds.Count == 1, "no later stops should hide resume");
        io.DisplaySize = original;
        io.AddMousePosEvent(-100, -100);
        Console.WriteLine("PASS Narrow S leader keeps disabled reports, undo, resume and completed state independent");
    }
}
