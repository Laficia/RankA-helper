using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HuntHelper.Utilities;

internal readonly record struct TextMapCoordinate(int Start, int Length, string? MapName, float X, float Y, string Instance);

internal static partial class ChatCoordinateParser
{
    private const string Spaces = @"[\p{Zs}\t]*";
    private const string Number = @"[0-9]{1,3}(?:\.[0-9]{1,6})?";
    private const string Pair = "(?<x>" + Number + ")(?:" + Spaces + "," + Spaces + @"|[\p{Zs}\t]+)" +
                                "(?:(?<yLabel>[Yy])" + Spaces + ":" + Spaces + ")?(?<y>" + Number + ")";
    private static readonly string[] CoordinateCues = ["当前位置", "当前坐标", "集合点位", "集合坐标", "坐标", "点位", "位置"];

    [GeneratedRegex(@"(?<![A-Za-z0-9_./+\-])(?:(?<open>\()" + Spaces + @")?(?:(?<xLabel>[Xx])" +
                    Spaces + ":" + Spaces + ")?" + Pair + "(?:" + Spaces + @"(?<close>\)))?(?![A-Za-z0-9_:/]|\.[0-9])",
                    RegexOptions.CultureInvariant)]
    private static partial Regex PairPattern();

    [GeneratedRegex(@"(?:分线\s*[1-9]|第?\s*[1-9]\s*线|[Ii][1-9]|[①-⑨\uE0B1-\uE0B9])\z",
                    RegexOptions.CultureInvariant)]
    private static partial Regex InstanceSuffix();

    internal static bool TryFind(string body, IReadOnlyCollection<string> mapNames, out TextMapCoordinate coordinate)
    {
        coordinate = default;
        if (string.IsNullOrEmpty(body) || !body.AsSpan().ContainsAnyInRange('0', '9') && !body.AsSpan().ContainsAnyInRange('０', '９'))
            return false;

        // Fold only full-width ASCII. Each input character still corresponds to the same offset,
        // including the game's private-use icons and text on either side of the replacement.
        var text = body;
        if (body.AsSpan().ContainsAnyInRange('！', '～'))
            text = string.Create(body.Length, body, static (output, input) =>
            {
                for (var i = 0; i < input.Length; i++)
                    output[i] = input[i] is >= '！' and <= '～' ? (char)(input[i] - 0xFEE0) : input[i];
            });

        int pairCount = 0;
        foreach (Match pair in PairPattern().Matches(text))
        {
            if (pair.Groups["open"].Success != pair.Groups["close"].Success ||
                pair.Groups["xLabel"].Success != pair.Groups["yLabel"].Success)
                continue;
            int end = pair.Index + pair.Length;
            var before = text.AsSpan(0, pair.Index).TrimEnd();
            var after = text.AsSpan(end).TrimStart();
            // Reject fragments of malformed parentheses, 3-D coordinates or longer number lists.
            if (before.EndsWith("(") || after.StartsWith(")") ||
                after.StartsWith(",") && after[1..].TrimStart() is [>= '0' and <= '9', ..])
                continue;
            if (!float.TryParse(pair.Groups["x"].ValueSpan, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var x) ||
                !float.TryParse(pair.Groups["y"].ValueSpan, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var y) ||
                x < 1 || y < 1)
                continue;
            if (++pairCount > 1)
            {
                coordinate = default;
                return false; // One game chat entry has one <flag> target.
            }

            int nameEnd = before.Length;
            if (nameEnd > 0 && text[nameEnd - 1] == ':')
                nameEnd = text.AsSpan(0, nameEnd - 1).TrimEnd().Length;
            var cueLength = CoordinateCueLength(text.AsSpan(0, nameEnd));
            if (cueLength > 0) nameEnd = text.AsSpan(0, nameEnd - cueLength).TrimEnd().Length;
            var instance = InstanceSuffix().Match(text, 0, nameEnd);
            if (instance.Success) nameEnd = text.AsSpan(0, instance.Index).TrimEnd().Length;
            var namePrefix = text.AsSpan(0, nameEnd);
            bool wrapped = namePrefix.EndsWith("】") || namePrefix.EndsWith("]");
            if (wrapped) namePrefix = namePrefix[..^1];
            var mapName = LongestMapName(namePrefix, mapNames);

            int start = pair.Index;
            string line = string.Empty;
            if (mapName != null)
            {
                start = namePrefix.Length - mapName.Length;
                if (wrapped)
                {
                    if (start == 0 || text[start - 1] != (text[nameEnd - 1] == '】' ? '【' : '[')) continue;
                    start--;
                }
                if (start > 0 && text[start - 1] == '\uE0BB') start--; // pasted game map-marker glyph
                if (start > 0 && char.IsLetterOrDigit(text[start - 1]) && !EndsInMapLeadIn(text.AsSpan(0, start)))
                    continue;
                if (instance.Success) line = body.Substring(instance.Index, instance.Length).Trim();
            }
            else
            {
                // Unqualified coordinates select the current map. Never silently turn an unknown
                // explicit map name (or incidental prose containing a tuple) into a current-map link.
                if (instance.Success || nameEnd != 0)
                    continue;
                // A bare current-map pair must stand alone. "12,13 号维护" is ordinary chat.
                if (!pair.Groups["open"].Success && !pair.Groups["xLabel"].Success && cueLength == 0 &&
                    (!pair.ValueSpan.Contains(',') || !after.IsEmpty))
                    continue;
            }
            coordinate = new(start, end - start, mapName, x, y, line);
        }
        return coordinate.Length > 0;
    }

    private static bool EndsInMapLeadIn(ReadOnlySpan<char> prefix) =>
        prefix.EndsWith("下一站") || prefix.EndsWith("集合") || prefix.EndsWith("前往") ||
        prefix.EndsWith("在") || prefix.EndsWith("去") || prefix.EndsWith("到");

    private static string? LongestMapName(ReadOnlySpan<char> prefix, IReadOnlyCollection<string> mapNames)
    {
        if (prefix.IsEmpty) return null;
        string? result = null;
        foreach (var name in mapNames)
        {
            if (!string.IsNullOrEmpty(name) && (result == null || name.Length > result.Length) &&
                prefix.EndsWith(name, StringComparison.OrdinalIgnoreCase))
                result = name;
        }
        return result;
    }

    private static int CoordinateCueLength(ReadOnlySpan<char> prefix)
    {
        foreach (var cue in CoordinateCues)
            if (prefix.EndsWith(cue)) return cue.Length;
        return 0;
    }
}
