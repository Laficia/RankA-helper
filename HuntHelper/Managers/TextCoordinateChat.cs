using Dalamud.Game.Text.SeStringHandling.Payloads;
using HuntHelper.Utilities;
using System;
using System.Text;

namespace HuntHelper.Managers;

internal sealed class TextCoordinateChat(ChatCoordinateMaps maps)
{
    internal bool TryConvert(string input, out string rewritten, out HuntPointChatFlag target)
    {
        rewritten = input;
        target = default;
        if (input.Contains("<flag>", StringComparison.OrdinalIgnoreCase) ||
            input.Contains("<pos>", StringComparison.OrdinalIgnoreCase)) return false;

        var start = GetMessageStart(input);
        if (start < 0 || start >= input.Length) return false;
        var body = input[start..];
        if (!body.AsSpan().ContainsAnyInRange('0', '9') && !body.AsSpan().ContainsAnyInRange('０', '９')) return false;
        if (!ChatCoordinateParser.TryFind(body, maps.Names, out var point) ||
            !maps.TryGetMap(point.MapName, point.X, point.Y, out var territory, out var map)) return false;

        var link = new MapLinkPayload(territory, map, point.X, point.Y);
        var first = start + point.Start;
        var token = point.Instance.Length == 0 ? "<flag>" : "<flag> " + point.Instance;
        rewritten = string.Concat(input.AsSpan(0, first), token, input.AsSpan(first + point.Length));
        if (Encoding.UTF8.GetByteCount(rewritten) > 500) return false;
        target = new(territory, map, link.RawX / 1000f, link.RawY / 1000f);
        return true;
    }

    // Explicit channel commands have a message body. Other slash commands may accept
    // numbers or map names as arguments, and must always reach the game unchanged.
    internal static int GetMessageStart(string input)
    {
        int start = 0;
        while (start < input.Length && input[start] == ' ') start++;
        if (start >= input.Length || input[start] != '/') return start;
        var split = input.IndexOf(' ', start);
        if (split < 0) return -1;
        var command = input[start..split].ToLowerInvariant();
        start = split + 1;
        while (start < input.Length && input[start] == ' ') start++;
        if (command is "/tell" or "/t" or "/悄悄话频道" or "/悄") return AfterTellRecipient(input, start);
        if (HuntPointMacro.IsChatCommand(command)) return start;
        // TextCommand's CN aliases include numbered linkshell and cross-world linkshell channels.
        var linkshell = command[^1] is >= '1' and <= '8' ? command[..^1] : command;
        if (linkshell is "/跨服贝频道" or "/跨" or "/通讯贝频道" or "/讯") return start;
        return command is "/r" or "/reply" or "/b" or "/beginner" or "/pt" or "/pvpteam" or "/em" or "/emote"
                or "/说话频道" or "/说" or "/喊话频道" or "/喊" or "/呼喊频道" or "/呼"
                or "/小队频道" or "/队" or "/团队频道" or "/团" or "/部队频道" or "/部"
                or "/默语" or "/默" or "/回答" or "/回" or "/新人频道" or "/新"
                or "/战队频道" or "/战" or "/感情表现" ? start : -1;
    }

    private static int AfterTellRecipient(string input, int start)
    {
        if (start >= input.Length) return -1;
        if (input[start] == '"')
        {
            var end = input.IndexOf('"', start + 1);
            return end >= 0 && end + 1 < input.Length && input[end + 1] == ' ' ? end + 2 : -1;
        }
        var firstSpace = input.IndexOf(' ', start);
        if (firstSpace < 0) return -1;
        var name = input.AsSpan(start, firstSpace - start);
        if (name.Contains('@') || name.StartsWith("<") || name.ContainsAnyInRange('\u3400', '\u9fff')) return firstSpace + 1;
        // A western character name has a second word. Never rewrite any part of the recipient.
        var lastStart = firstSpace + 1;
        while (lastStart < input.Length && input[lastStart] == ' ') lastStart++;
        var secondSpace = input.IndexOf(' ', lastStart);
        return secondSpace < 0 ? -1 : secondSpace + 1;
    }
}
