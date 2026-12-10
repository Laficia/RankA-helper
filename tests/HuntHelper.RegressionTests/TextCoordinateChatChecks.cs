using HuntHelper.Managers;
using HuntHelper.Utilities;

internal static class TextCoordinateChatChecks
{
    internal static (string Name, Action Run)[] Tests =>
    [
        ("typed and HHT chat lines produce the native flag command once", Channels),
        ("tell conversion keeps the intended recipient", Tells),
        ("other game commands and existing location links pass through", Passthrough),
    ];

    private static readonly TextCoordinateChat Chat = new(new ChatCoordinateMaps());

    private static void Expect(string input, string output)
    {
        if (!Chat.TryConvert(input, out var actual, out var point) || actual != output ||
            point != new HuntPointChatFlag(613, 371, 15f, 14.5f))
            throw new Exception($"Expected {output}, got {actual} and {point}");
        if (Chat.TryConvert(actual, out _, out _)) throw new Exception("The rewritten line was converted a second time.");
    }

    private static void Channels()
    {
        Expect("红玉海（15，14.5）集合", "<flag>集合");
        Expect("/sh 红玉海②（15，14.5）集合", "/sh <flag> ②集合");
        Expect("/party (15,14.5)", "/party <flag>");
        Expect("/echo 坐标 15,14.5", "/echo 坐标 <flag>");
        Expect("/喊话频道 红玉海（15，14.5）", "/喊话频道 <flag>");
        Expect("/跨7 红玉海（15，14.5）", "/跨7 <flag>");
        Expect("/默 (15,14.5)", "/默 <flag>");
    }

    private static void Tells()
    {
        Expect("/t 红玉海 (15,14.5)", "/t 红玉海 <flag>");
        Expect("/悄 红玉海 (15,14.5)", "/悄 红玉海 <flag>");
        Expect("/tell First Last@World 红玉海 (15,14.5)", "/tell First Last@World <flag>");
        Expect("/tell \"First Last@World\" (15,14.5)", "/tell \"First Last@World\" <flag>");
        Expect("/tell <t> 红玉海 (15,14.5)", "/tell <t> <flag>");
    }

    private static void Passthrough()
    {
        foreach (var input in new[] { "/vnav moveto 15,14.5", "/hht 红玉海 (15,14.5)", "/t 红玉海", "/tell \"foo (15,14.5)",
                  "/p <FlAg> 红玉海 (15,14.5)", "/p <pos> 红玉海 (15,14.5)", "/p 未知 (15,14.5)",
                  "/sh 红玉海 (15,14.5) 红玉海 (16,15.5)", "/echo 红玉海 (99,99)",
                  "/跨服贝命令 红玉海 (15,14.5)", "/通讯贝命令 红玉海 (15,14.5)", "/跨9 红玉海 (15,14.5)" })
            if (Chat.TryConvert(input, out var text, out _) || text != input)
                throw new Exception("Unexpected conversion of " + input);
    }
}

namespace HuntHelper.Utilities
{
    // Real map row bounds and offsets are covered using the local CN game sheets.
    internal sealed class ChatCoordinateMaps
    {
        internal IReadOnlyCollection<string> Names => ["红玉海"];
        internal bool TryGetMap(string? name, float x, float y, out uint territory, out uint map)
        {
            territory = 613;
            map = 371;
            return (name == null || name == "红玉海") && x <= 42 && y <= 42;
        }
    }
}
