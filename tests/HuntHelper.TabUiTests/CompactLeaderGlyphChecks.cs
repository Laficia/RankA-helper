using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;
using HuntHelper.Gui.Native;

// Run last. The normal test font replaces CJK characters with identical, narrow fallback glyphs.
internal static unsafe class CompactLeaderGlyphChecks
{
    internal static void Run()
    {
        var font = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msyhbd.ttc");
        if (!File.Exists(font)) font = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msyh.ttc");
        if (!File.Exists(font))
        {
            Console.WriteLine("SKIP S leader Chinese glyph check requires Microsoft YaHei");
            return;
        }
        var io = ImGui.GetIO();
        io.DisplaySize = new(900, 850);
        io.AddMousePosEvent(-100, -100);
        io.Fonts.Clear();
        io.Fonts.AddFontFromFileTTF(font, 18, default, io.Fonts.GetGlyphRangesChineseFull());
        io.Fonts.Build();
        var view = new TrainLeaderView(true, "1", "银泪湖 · 狭缝", "水晶塔 · 伊努索奇",
            "ET 18:00 → 本地 20:42", "01:24", "已击杀 1 · 剩余 4", false, "", true, CanNext: true);
        foreach (var (width, scale) in new[] { (280, 1f), (360, 2f), (427, 1f), (427, 1.2f), (427, 1.5f), (590, 1f) })
        {
            io.FontGlobalScale = scale;
            Vector2 min = default, max = default;
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(new(10, 10));
            ImGui.SetNextWindowSize(new(width, 810));
            ImGui.Begin("CopyGlyphTest", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings);
            CompactTrainLeader.Draw(view, scale, (id, start, end) =>
            {
                if (id == NativeTrainAction.LeaderCopy) (min, max) = (start, end);
            });
            // Compare the actual rendered atlas coordinates with an unclipped reference on the same frame.
            ImGui.GetWindowDrawList().AddText(new(30, 720), 0xffffffff, "复制车序");
            ImGui.End();
            ImGui.Render();
            var reference = TextVertices(new(20, 700), new(260, 800));
            var actual = TextVertices(min, max);
            var context = $"S leader 复制车序 at {width}px, scale {scale}";
            if (reference.Count != 24 || reference.Select(v => v.Uv).Distinct().Count() != 16 ||
                !actual.Select(v => v.Uv).SequenceEqual(reference.Select(v => v.Uv)))
                throw new Exception($"{context}: missing, substituted, or clipped glyphs ({actual.Count}/24 vertices)");
            var left = actual.Min(v => v.Pos.X) - min.X;
            var right = max.X - actual.Max(v => v.Pos.X);
            if (left < 1 || right < 1 || Math.Abs(left - right) > 3 ||
                actual.Any(v => v.Pos.Y < min.Y || v.Pos.Y > max.Y))
                throw new Exception($"{context}: text escaped the button or was off-center (margins {left}, {right})");
        }
        Console.WriteLine("PASS S leader 复制车序 preserves all four Chinese glyphs with inset margins at 280–590px including 427px");
    }

    private static List<ImDrawVert> TextVertices(Vector2 min, Vector2 max)
    {
        var vertices = new List<ImDrawVert>();
        var data = ImGui.GetDrawData();
        for (var n = 0; n < data.CmdListsCount; n++)
        {
            var list = new ImDrawListPtr(data.CmdLists[n]);
            for (var c = 0; c < list.CmdBuffer.Size; c++)
            {
                var cmd = list.CmdBuffer.Data[c];
                var clip = cmd.ClipRect;
                for (var i = 0u; i < cmd.ElemCount; i += 3)
                {
                    var a = list.VtxBuffer.Data[list.IdxBuffer.Data[cmd.IdxOffset + i] + cmd.VtxOffset];
                    var b = list.VtxBuffer.Data[list.IdxBuffer.Data[cmd.IdxOffset + i + 1] + cmd.VtxOffset];
                    var d = list.VtxBuffer.Data[list.IdxBuffer.Data[cmd.IdxOffset + i + 2] + cmd.VtxOffset];
                    if (a.Uv == b.Uv && b.Uv == d.Uv) continue; // solid backgrounds
                    var center = (a.Pos + b.Pos + d.Pos) / 3;
                    if (center.X < min.X || center.X > max.X || center.Y < min.Y || center.Y > max.Y) continue;
                    foreach (var v in new[] { a, b, d })
                    {
                        if (v.Pos.X < clip.X || v.Pos.X > clip.Z || v.Pos.Y < clip.Y || v.Pos.Y > clip.W)
                            throw new Exception("Chinese text was clipped by an ImGui scissor rectangle");
                        vertices.Add(v);
                    }
                }
            }
        }
        return vertices;
    }
}
