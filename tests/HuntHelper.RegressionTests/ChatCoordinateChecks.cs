using HuntHelper.Utilities;

internal static class ChatCoordinateChecks
{
    private static readonly string[] Maps = ["海", "红玉海", "厄尔庇斯", "The Ruby Sea"];

    internal static (string Name, Action Run)[] Tests =>
    [
        ("text map links select the full map name and preserve surrounding chat", ExplicitMap),
        ("text map links accept current-map coordinates and full-width axis labels", CurrentMap),
        ("text map links preserve pre- and post-coordinate instance markers", Instance),
        ("text map links reject unknown maps, ambiguous tuples and malformed numbers", Invalid),
        ("multiple text coordinates are left intact rather than sharing one flag", Multiple),
    ];

    private static void Check(string body, string? mapName, string matched, float x, float y, string instance = "")
    {
        if (!ChatCoordinateParser.TryFind(body, Maps, out var result) ||
            result.MapName != mapName || result.X != x || result.Y != y || result.Instance != instance ||
            body.Substring(result.Start, result.Length) != matched)
            throw new Exception($"Unexpected coordinates in '{body}': {result}");
    }

    private static void ExplicitMap()
    {
        Check("下一站红玉海 ( 14.4 , 13.9 )，集合", "红玉海", "红玉海 ( 14.4 , 13.9 )", 14.4f, 13.9f);
        Check("请等倒计时！红玉海 (X: 15, Y: 14.5)", "红玉海", "红玉海 (X: 15, Y: 14.5)", 15, 14.5f);
        Check("下一站【厄尔庇斯】（12，34）", "厄尔庇斯", "【厄尔庇斯】（12，34）", 12, 34);
        Check("meet at the ruby sea 14.4 13.9 today", "The Ruby Sea", "the ruby sea 14.4 13.9", 14.4f, 13.9f);
        Check("红玉海 (17, 20)", "红玉海", "红玉海 (17, 20)", 17, 20);
        Check("红玉海 坐标： (17,20)", "红玉海", "红玉海 坐标： (17,20)", 17, 20);
    }

    private static void CurrentMap()
    {
        Check("(15,14.5)", null, "(15,14.5)", 15, 14.5f);
        Check("  21,26  ", null, "21,26", 21, 26);
        Check("坐标 21,26 集合", null, "21,26", 21, 26);
        Check("当前位置：ｘ：２５．５　ｙ：１６．０", null, "ｘ：２５．５　ｙ：１６．０", 25.5f, 16);
        Check("集合点位 (X:2.00,Y:3.50)，请等待", null, "(X:2.00,Y:3.50)", 2, 3.5f);
    }

    private static void Instance()
    {
        foreach (var label in new[] { "①", "2线", "第3线", "分线 2", "i2", "\uE0B1" })
            Check($"集合 红玉海 {label} (14.4, 13.9)", "红玉海", $"红玉海 {label} (14.4, 13.9)", 14.4f, 13.9f, label);
        Check("红玉海 (15,16) ②", "红玉海", "红玉海 (15,16)", 15, 16);
    }

    private static void Invalid()
    {
        foreach (var input in new[] {
            "", "出发 ET 12:00", "ET 12:00, 14:30", "买 12,34 份", "12,13 号维护", "数量 (1, 2)", "未知图 (15, 16)",
            "未知图: X:15,Y:16", "未知图 坐标：(15,16)", "【假红玉海】 (1,2)", "假红玉海 (12,13)", "红玉海 i0 (2,3)",
            "红玉海 (-12,3)", "红玉海 (2,0)", "红玉海 (,3)", "红玉海 (12,34", "红玉海 12,34)",
            "红玉海 (X:12,34)", "红玉海 (12,Y:34)", "红玉海 (12,34,56)", "红玉海 12,34,56",
            "版本 1.2.3.4", "https://example.org/12,13", "红玉海 12,13.4.5", "12 16", "红玉海 1234,2"
        })
            if (ChatCoordinateParser.TryFind(input, Maps, out var found))
                throw new Exception($"Converted invalid message '{input}': {found}");
    }

    private static void Multiple()
    {
        foreach (var input in new[] { "红玉海 (1,2) 或 厄尔庇斯 (3,4)", "(1,2) 与 红玉海 (3,4)", "(1,2) (3,4)" })
            if (ChatCoordinateParser.TryFind(input, Maps, out _))
                throw new Exception("Multiple coordinates in one message: " + input);
    }
}
